using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using BackupRestore.Api.Services;

namespace BackupRestore.Api.Backup;

/// <summary>
/// The encrypted envelope around a backup zip.
///
/// Header (all integers big-endian):
///   "ATBACKUP" magic (8) | format version u16 | KDF id u8 (1 = PBKDF2-SHA256) |
///   iterations u32 | salt (16) | nonce prefix (8) | chunk size u32 | passphrase check (16)
///
/// The key is 64 bytes of PBKDF2-SHA256 over the passphrase: the first 32 are the
/// AES-256-GCM key, the last 32 key an HMAC whose first 16 bytes are stored as the
/// passphrase check, so a wrong passphrase is told apart from a damaged file.
///
/// The body is a sequence of chunks, each [u32 length][ciphertext][16-byte tag],
/// encrypted with nonce = prefix || chunk counter (u32) and authenticated data =
/// header || counter (u64) || final flag. Reordering, dropping or truncating chunks
/// therefore fails, and so does changing a single header byte.
/// </summary>
internal static class BackupCrypto
{
    public const ushort FormatVersion = 1;
    public const int MinIterations = 600_000;
    private const int MaxIterations = 10_000_000;
    private const int ChunkSize = 1 << 20;
    private const int TagSize = 16;
    private static readonly byte[] Magic = "ATBACKUP"u8.ToArray();
    private const int HeaderSize = 8 + 2 + 1 + 4 + 16 + 8 + 4 + 16;

    private static (byte[] EncKey, byte[] Check) Derive(string passphrase, byte[] salt, int iterations)
    {
        var bytes = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(passphrase), salt, iterations, HashAlgorithmName.SHA256, 64);
        var check = HMACSHA256.HashData(bytes.AsSpan(32, 32), "atrium-backup-passphrase-check"u8)[..16];
        return (bytes[..32], check);
    }

    /// <summary>A write-only stream that encrypts everything written to it into <paramref name="output"/>.</summary>
    public static Stream Encrypt(Stream output, string passphrase, int iterations = MinIterations)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var prefix = RandomNumberGenerator.GetBytes(8);
        var (key, check) = Derive(passphrase, salt, iterations);

        var header = new byte[HeaderSize];
        var span = header.AsSpan();
        Magic.CopyTo(span);
        BinaryPrimitives.WriteUInt16BigEndian(span[8..], FormatVersion);
        span[10] = 1;
        BinaryPrimitives.WriteUInt32BigEndian(span[11..], (uint)iterations);
        salt.CopyTo(span[15..]);
        prefix.CopyTo(span[31..]);
        BinaryPrimitives.WriteUInt32BigEndian(span[39..], ChunkSize);
        check.CopyTo(span[43..]);
        output.Write(header);
        return new EncryptingStream(output, key, header, prefix);
    }

    /// <summary>
    /// Decrypt <paramref name="input"/> into <paramref name="output"/>. Throws a
    /// <see cref="UserFacingException"/> for a wrong passphrase, an unknown format
    /// or a damaged/tampered file.
    /// </summary>
    public static async Task DecryptAsync(Stream input, Stream output, string passphrase, CancellationToken ct = default)
    {
        var header = new byte[HeaderSize];
        if (await ReadFullAsync(input, header, ct) != HeaderSize || !header.AsSpan(0, 8).SequenceEqual(Magic))
            throw new UserFacingException("This is not an Atrium backup file.");
        var version = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(8));
        if (version > FormatVersion)
            throw new UserFacingException($"This backup uses format version {version}, which is newer than this app understands ({FormatVersion}). Update the app first.");
        if (header[10] != 1) throw new UserFacingException("This backup uses an unknown key derivation.");
        var iterations = (int)BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(11));
        if (iterations is < MinIterations or > MaxIterations) throw new UserFacingException("This backup file is damaged (bad header).");
        var salt = header.AsSpan(15, 16).ToArray();
        var prefix = header.AsSpan(31, 8).ToArray();
        var chunkSize = (int)BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(39));
        if (chunkSize is <= 0 or > 64 << 20) throw new UserFacingException("This backup file is damaged (bad header).");
        var (key, check) = Derive(passphrase, salt, iterations);
        if (!CryptographicOperations.FixedTimeEquals(check, header.AsSpan(43, 16)))
            throw new UserFacingException("The passphrase is wrong for this backup.");

        using var aes = new AesGcm(key, TagSize);
        var lenBuf = new byte[4];
        var cipher = new byte[chunkSize];
        var plain = new byte[chunkSize];
        var tag = new byte[TagSize];
        ulong counter = 0;
        var sawFinal = false;
        while (true)
        {
            var n = await ReadFullAsync(input, lenBuf, ct);
            if (n == 0) break;
            if (sawFinal || n != 4) throw Damaged();
            var raw = BinaryPrimitives.ReadUInt32BigEndian(lenBuf);
            var final = (raw & 0x8000_0000) != 0;
            var len = (int)(raw & 0x7FFF_FFFF);
            if (len > chunkSize) throw Damaged();
            if (await ReadFullAsync(input, cipher.AsMemory(0, len), ct) != len) throw Damaged();
            if (await ReadFullAsync(input, tag, ct) != TagSize) throw Damaged();
            try
            {
                aes.Decrypt(Nonce(prefix, counter), cipher.AsSpan(0, len), tag, plain.AsSpan(0, len), Aad(header, counter, final));
            }
            catch (CryptographicException)
            {
                throw Damaged();
            }
            await output.WriteAsync(plain.AsMemory(0, len), ct);
            counter++;
            sawFinal = final;
        }
        if (!sawFinal) throw Damaged();
    }

    private static UserFacingException Damaged() =>
        new("This backup file is damaged or has been altered, so it was not used.");

    private static async Task<int> ReadFullAsync(Stream s, Memory<byte> buffer, CancellationToken ct)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var n = await s.ReadAsync(buffer[total..], ct);
            if (n == 0) break;
            total += n;
        }
        return total;
    }

    private static byte[] Nonce(byte[] prefix, ulong counter)
    {
        if (counter > uint.MaxValue) throw new InvalidOperationException("Backup too large.");
        var nonce = new byte[12];
        prefix.CopyTo(nonce, 0);
        BinaryPrimitives.WriteUInt32BigEndian(nonce.AsSpan(8), (uint)counter);
        return nonce;
    }

    private static byte[] Aad(byte[] header, ulong counter, bool final)
    {
        var aad = new byte[header.Length + 9];
        header.CopyTo(aad, 0);
        BinaryPrimitives.WriteUInt64BigEndian(aad.AsSpan(header.Length), counter);
        aad[^1] = final ? (byte)1 : (byte)0;
        return aad;
    }

    private sealed class EncryptingStream : Stream
    {
        private readonly Stream _out;
        private readonly AesGcm _aes;
        private readonly byte[] _header;
        private readonly byte[] _prefix;
        private readonly byte[] _buffer = new byte[ChunkSize];
        private int _filled;
        private ulong _counter;
        private bool _closed;

        public EncryptingStream(Stream output, byte[] key, byte[] header, byte[] prefix)
        {
            _out = output;
            _aes = new AesGcm(key, TagSize);
            _header = header;
            _prefix = prefix;
        }

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => !_closed;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> data)
        {
            ObjectDisposedException.ThrowIf(_closed, this);
            while (data.Length > 0)
            {
                // A full buffer is only written once more data arrives, so the
                // last chunk is always the one marked final.
                if (_filled == ChunkSize) EmitChunk(final: false);
                var n = Math.Min(ChunkSize - _filled, data.Length);
                data[..n].CopyTo(_buffer.AsSpan(_filled));
                _filled += n;
                data = data[n..];
            }
        }

        private void EmitChunk(bool final)
        {
            var cipher = new byte[_filled];
            var tag = new byte[TagSize];
            _aes.Encrypt(Nonce(_prefix, _counter), _buffer.AsSpan(0, _filled), cipher, tag, Aad(_header, _counter, final));
            var len = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(len, (uint)_filled | (final ? 0x8000_0000u : 0u));
            _out.Write(len);
            _out.Write(cipher);
            _out.Write(tag);
            _counter++;
            _filled = 0;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_closed)
            {
                EmitChunk(final: true);
                _out.Flush();
                _aes.Dispose();
                _closed = true;
            }
            base.Dispose(disposing);
        }
    }
}
