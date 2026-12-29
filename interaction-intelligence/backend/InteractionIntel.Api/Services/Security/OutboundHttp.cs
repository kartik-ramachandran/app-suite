using System.Net;
using System.Net.Sockets;

namespace InteractionIntel.Api.Services.Security;

/// <summary>
/// Classifies IP addresses for server-side request forgery protection. Only
/// globally routable unicast addresses are "public"; loopback, RFC 1918,
/// link-local (169.254.0.0/16 — cloud metadata lives at 169.254.169.254),
/// CGNAT, unique-local IPv6, multicast, unspecified, documentation/benchmark
/// ranges and the IPv6 forms that embed one of those (IPv4-mapped, NAT64,
/// 6to4, Teredo) are not.
/// </summary>
public static class NetworkAddressClassifier
{
    public static bool IsPublic(IPAddress address)
    {
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (address.IsIPv4MappedToIPv6) return IsPublicV4(address.MapToIPv4());
            var b = address.GetAddressBytes();

            // NAT64 well-known prefix 64:ff9b::/96 embeds an IPv4 address.
            if (b[0] == 0x00 && b[1] == 0x64 && b[2] == 0xff && b[3] == 0x9b && AllZero(b, 4, 8))
                return IsPublicV4(new IPAddress(b[12..16]));
            // 6to4 2002::/16 embeds an IPv4 address in bytes 2..5.
            if (b[0] == 0x20 && b[1] == 0x02)
                return IsPublicV4(new IPAddress(b[2..6]));
            // Teredo 2001:0::/32 — the embedded client address is obfuscated; refuse.
            if (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x00 && b[3] == 0x00) return false;
            // Documentation 2001:db8::/32.
            if (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0d && b[3] == 0xb8) return false;

            if (b[0] == 0x00) return false;                       // ::/8 — unspecified, loopback, v4-compatible, discard
            if ((b[0] & 0xfe) == 0xfc) return false;              // fc00::/7 unique local
            if (b[0] == 0xfe && (b[1] & 0xc0) == 0x80) return false; // fe80::/10 link-local
            if (b[0] == 0xfe && (b[1] & 0xc0) == 0xc0) return false; // fec0::/10 site-local (deprecated)
            if (b[0] == 0xff) return false;                       // ff00::/8 multicast
            return true;
        }

        return address.AddressFamily == AddressFamily.InterNetwork && IsPublicV4(address);
    }

    private static bool AllZero(byte[] b, int from, int count)
    {
        for (var i = from; i < from + count; i++) if (b[i] != 0) return false;
        return true;
    }

    private static bool IsPublicV4(IPAddress address)
    {
        var b = address.GetAddressBytes();
        if (b.Length != 4) return false;
        return b[0] switch
        {
            0 => false,                                  // 0.0.0.0/8 "this network"
            10 => false,                                 // RFC 1918
            127 => false,                                // loopback
            100 when b[1] >= 64 && b[1] <= 127 => false, // 100.64.0.0/10 CGNAT
            169 when b[1] == 254 => false,               // link-local / cloud metadata
            172 when b[1] >= 16 && b[1] <= 31 => false,  // RFC 1918
            192 when b[1] == 168 => false,               // RFC 1918
            192 when b[1] == 0 && (b[2] == 0 || b[2] == 2) => false, // IETF protocol assignments, TEST-NET-1
            192 when b[1] == 88 && b[2] == 99 => false,  // 6to4 relay anycast
            198 when b[1] == 18 || b[1] == 19 => false,  // benchmarking
            198 when b[1] == 51 && b[2] == 100 => false, // TEST-NET-2
            203 when b[1] == 0 && b[2] == 113 => false,  // TEST-NET-3
            >= 224 => false,                             // multicast, reserved, broadcast
            _ => true,
        };
    }
}

/// <summary>
/// The guarded outbound HTTP path for any URL a user (or a model acting for a
/// user) can influence. Use <c>IHttpClientFactory.CreateClient(OutboundHttp.ClientName)</c>.
///
/// The check lives in the socket ConnectCallback rather than in a pre-flight
/// DNS lookup: the handler resolves the host itself and connects only to the
/// addresses it just vetted, so a DNS-rebinding answer that changes between
/// "check" and "connect" has nothing to slip through. Every redirect hop opens
/// its connection through the same callback, so redirects are re-validated for
/// free. Proxies are disabled (a proxy would make the callback vet the proxy,
/// not the target). Responses are capped in size and time.
///
/// Self-hosters who deliberately want agents/webhooks to reach their LAN can set
/// <c>Security:AllowPrivateNetworkFetch=true</c>.
/// </summary>
public static class OutboundHttp
{
    public const string ClientName = "guarded-outbound";
    public const long MaxResponseBytes = 20 * 1024 * 1024;
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Set from configuration at startup; read by <see cref="Shared"/>.</summary>
    public static bool AllowPrivateNetwork { get; private set; }

    private static readonly Lazy<HttpClient> SharedClient = new(() => new HttpClient(CreateHandler(AllowPrivateNetwork))
    {
        Timeout = DefaultTimeout,
        MaxResponseContentBufferSize = MaxResponseBytes,
    });

    /// <summary>A process-wide guarded client for code that has no IHttpClientFactory to hand.</summary>
    public static HttpClient Shared => SharedClient.Value;

    public static IServiceCollection AddGuardedOutboundHttp(this IServiceCollection services, IConfiguration config)
    {
        var allowPrivate = config.GetValue("Security:AllowPrivateNetworkFetch", false);
        AllowPrivateNetwork = allowPrivate;
        services.AddHttpClient(ClientName, c =>
            {
                c.Timeout = DefaultTimeout;
                c.MaxResponseContentBufferSize = MaxResponseBytes;
                c.DefaultRequestHeaders.UserAgent.ParseAdd("GenPrompt-SelfHosted/1.0");
            })
            .ConfigurePrimaryHttpMessageHandler(() => CreateHandler(allowPrivate));
        return services;
    }

    public static SocketsHttpHandler CreateHandler(bool allowPrivate) => new()
    {
        UseProxy = false,
        AllowAutoRedirect = true,
        MaxAutomaticRedirections = 5,
        AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        ConnectTimeout = TimeSpan.FromSeconds(10),
        ConnectCallback = (ctx, ct) => ConnectAsync(ctx.DnsEndPoint, allowPrivate, ct),
    };

    private static async ValueTask<Stream> ConnectAsync(DnsEndPoint endpoint, bool allowPrivate, CancellationToken ct)
    {
        var addresses = IPAddress.TryParse(endpoint.Host.Trim('[', ']'), out var literal)
            ? new[] { literal }
            : await Dns.GetHostAddressesAsync(endpoint.Host, ct);

        var allowed = allowPrivate ? addresses : addresses.Where(NetworkAddressClassifier.IsPublic).ToArray();
        if (allowed.Length == 0)
            throw new HttpRequestException(
                $"Blocked request to '{endpoint.Host}': it resolves to a private, loopback or reserved address. " +
                "Set Security:AllowPrivateNetworkFetch=true to allow requests to your own network.");

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(allowed, endpoint.Port, ct);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Cheap up-front check for a friendly error: absolute http(s) URL, no
    /// credentials in it. The real enforcement is the connect callback.
    /// </summary>
    public static bool TryValidateUrl(string? url, out Uri? uri, out string error)
    {
        uri = null;
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var parsed))
        {
            error = "A full http:// or https:// URL is required.";
            return false;
        }
        if (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps)
        {
            error = "Only http:// and https:// URLs are allowed.";
            return false;
        }
        if (!string.IsNullOrEmpty(parsed.UserInfo))
        {
            error = "URLs with embedded credentials are not allowed.";
            return false;
        }
        uri = parsed;
        return true;
    }

    /// <summary>Reads a response body as text, refusing to buffer more than <paramref name="maxBytes"/>.</summary>
    public static async Task<string> ReadLimitedStringAsync(HttpResponseMessage response, long maxBytes = MaxResponseBytes, CancellationToken ct = default)
    {
        var bytes = await ReadLimitedBytesAsync(response, maxBytes, ct);
        var charset = response.Content.Headers.ContentType?.CharSet;
        System.Text.Encoding enc;
        try { enc = string.IsNullOrWhiteSpace(charset) ? System.Text.Encoding.UTF8 : System.Text.Encoding.GetEncoding(charset.Trim('"')); }
        catch { enc = System.Text.Encoding.UTF8; }
        return enc.GetString(bytes);
    }

    /// <summary>Reads a response body, refusing to buffer more than <paramref name="maxBytes"/>.</summary>
    public static async Task<byte[]> ReadLimitedBytesAsync(HttpResponseMessage response, long maxBytes = MaxResponseBytes, CancellationToken ct = default)
    {
        var declared = response.Content.Headers.ContentLength;
        if (declared > maxBytes)
            throw new HttpRequestException($"Response is too large ({declared} bytes; limit {maxBytes}).");
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > maxBytes)
                throw new HttpRequestException($"Response is larger than the {maxBytes}-byte limit.");
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }
}
