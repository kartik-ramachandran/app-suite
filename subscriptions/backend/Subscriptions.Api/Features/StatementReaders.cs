using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Subscriptions.Api.Services;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace Subscriptions.Api.Features;

/// <summary>
/// XLSX and PDF statements as a table of cells: the readers from Atrium's Prism
/// app (OpenXML for the first worksheet, PdfPig word positions for a text PDF),
/// copied here so this app stands alone. A scanned PDF has no words and gets a
/// clear message. Nothing is written to disk.
/// </summary>
public static class StatementReaders
{
    private const int MaxColumns = 256;

    public sealed class Table
    {
        public List<string> Headers { get; } = new();
        public List<string[]> Rows { get; } = new();
    }

    public static Table ParseXlsx(Stream stream, int maxRows)
    {
        var table = new Table();
        using var doc = SpreadsheetDocument.Open(stream, false);
        var wbPart = doc.WorkbookPart ?? throw new UserFacingException("Invalid XLSX file.");
        var sheet = wbPart.Workbook?.Sheets?.Elements<Sheet>().FirstOrDefault()
            ?? throw new UserFacingException("The workbook contains no sheets.");
        var wsPart = (WorksheetPart)wbPart.GetPartById(sheet.Id!.Value!);
        var shared = wbPart.SharedStringTablePart?.SharedStringTable;

        var rows = wsPart.Worksheet?.Descendants<Row>().ToList() ?? new List<Row>();
        if (rows.Count == 0) return table;

        string CellText(Cell cell)
        {
            var raw = cell.CellValue?.Text ?? cell.InnerText ?? string.Empty;
            if (cell.DataType?.Value == CellValues.SharedString && shared != null && int.TryParse(raw, out var idx))
                return shared.ElementAtOrDefault(idx)?.InnerText ?? string.Empty;
            if (cell.DataType?.Value == CellValues.InlineString) return cell.InnerText ?? string.Empty;
            return raw;
        }

        List<KeyValuePair<int, string>> ReadRow(Row row)
        {
            // Cells may lack a CellReference (some generators omit it) — fall back
            // to sequential position after the last known column.
            var cells = new List<KeyValuePair<int, string>>();
            var next = 0;
            foreach (var c in row.Elements<Cell>())
            {
                var idx = ColumnIndex(c.CellReference?.Value);
                if (idx < 0) idx = next;
                next = idx + 1;
                if (idx < MaxColumns) cells.Add(new KeyValuePair<int, string>(idx, CellText(c)));
            }
            return cells;
        }

        var headerCells = ReadRow(rows[0]);
        var width = headerCells.Count == 0 ? 0 : headerCells.Max(kv => kv.Key) + 1;
        var headers = new string[width];
        foreach (var kv in headerCells) headers[kv.Key] = kv.Value.Trim();
        table.Headers.AddRange(MakeUniqueHeaders(headers.ToList()));

        foreach (var r in rows.Skip(1))
        {
            var cells = ReadRow(r);
            var row = new string[table.Headers.Count];
            Array.Fill(row, string.Empty);
            foreach (var kv in cells)
                if (kv.Key < row.Length) row[kv.Key] = kv.Value;
            if (row.All(v => v.Length == 0)) continue;
            table.Rows.Add(row);
            if (table.Rows.Count > maxRows) throw new UserFacingException($"File exceeds the {maxRows:N0} row limit.");
        }
        return table;
    }

    private static int ColumnIndex(string? cellReference)
    {
        if (string.IsNullOrEmpty(cellReference)) return -1;
        var index = 0;
        foreach (var c in cellReference)
        {
            if (c >= 'A' && c <= 'Z') index = index * 26 + (c - 'A' + 1);
            else if (c >= 'a' && c <= 'z') index = index * 26 + (c - 'a' + 1);
            else break;
        }
        return index - 1;
    }

    private static List<string> MakeUniqueHeaders(List<string> headers)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < headers.Count; i++)
        {
            var name = string.IsNullOrWhiteSpace(headers[i]) ? $"Column {i + 1}" : headers[i];
            var candidate = name;
            var n = 2;
            while (!seen.Add(candidate)) candidate = $"{name} ({n++})";
            result.Add(candidate);
        }
        return result;
    }

    public static Table ParsePdf(byte[] pdfBytes, int maxRows)
    {
        var table = new Table();

        // Each entry is one visual row: its words already ordered left-to-right.
        var visualRows = new List<List<Word>>();
        double widthSum = 0;
        long charSum = 0;

        using (var doc = PdfDocument.Open(pdfBytes))
        {
            foreach (var page in doc.GetPages())
            {
                var words = page.GetWords()
                    .Where(w => !string.IsNullOrWhiteSpace(w.Text))
                    .ToList();
                if (words.Count == 0) continue;

                foreach (var w in words)
                {
                    widthSum += Math.Abs(w.BoundingBox.Width);
                    charSum += w.Text.Length;
                }

                // Row grouping: walk words top-to-bottom, start a new row when the
                // vertical centre jumps by more than ~60% of the median glyph height.
                var medianHeight = Median(words.Select(w => Math.Abs(w.BoundingBox.Height)));
                var rowTol = Math.Max(1.0, medianHeight * 0.6);

                var sorted = words
                    .OrderByDescending(w => (w.BoundingBox.Top + w.BoundingBox.Bottom) / 2.0)
                    .ToList();

                var current = new List<Word>();
                var currentY = double.NaN;
                foreach (var w in sorted)
                {
                    var y = (w.BoundingBox.Top + w.BoundingBox.Bottom) / 2.0;
                    if (current.Count == 0 || Math.Abs(y - currentY) <= rowTol)
                    {
                        current.Add(w);
                        currentY = double.IsNaN(currentY) ? y : (currentY * (current.Count - 1) + y) / current.Count;
                    }
                    else
                    {
                        visualRows.Add(current.OrderBy(x => x.BoundingBox.Left).ToList());
                        current = new List<Word> { w };
                        currentY = y;
                    }
                }
                if (current.Count > 0)
                    visualRows.Add(current.OrderBy(x => x.BoundingBox.Left).ToList());

                if (visualRows.Count > maxRows)
                    throw new UserFacingException($"PDF exceeds the {maxRows:N0} row limit.");
            }
        }

        if (visualRows.Count == 0)
            throw new UserFacingException(
                "No selectable text was found in this PDF — it looks like a scanned document. " +
                "Use a PDF that contains real text (or OCR it first).");

        var avgChar = charSum > 0 ? widthSum / charSum : 4.0;

        // Stage 1 — segment each visual row into cells. A normal single space
        // between words stays in one cell; a wider whitespace gap (column padding)
        // starts a new cell. Measuring the ACTUAL gap (next.Left − prev.Right),
        // not word left-edges, keeps multi-word cells like "New Zealand" together.
        var cellGapTol = Math.Max(2.0, avgChar * 1.6);
        var rowCells = new List<List<(double Left, string Text)>>();
        foreach (var row in visualRows)
        {
            var cells = new List<(double Left, string Text)>();
            var cell = new StringBuilder();
            double cellLeft = 0, prevRight = double.NaN;
            foreach (var w in row)
            {
                if (cell.Length == 0)
                {
                    cellLeft = w.BoundingBox.Left;
                    cell.Append(w.Text);
                }
                else if (w.BoundingBox.Left - prevRight > cellGapTol)
                {
                    cells.Add((cellLeft, cell.ToString()));
                    cell.Clear();
                    cellLeft = w.BoundingBox.Left;
                    cell.Append(w.Text);
                }
                else
                {
                    cell.Append(' ').Append(w.Text);
                }
                prevRight = w.BoundingBox.Right;
            }
            if (cell.Length > 0) cells.Add((cellLeft, cell.ToString()));
            if (cells.Count > 0) rowCells.Add(cells);
        }

        // Stage 2 — the cell-left positions now cluster tightly at each real
        // column start; align them into a shared set of columns.
        var colTol = Math.Max(2.0, avgChar * 2.5);
        var columnStarts = ClusterColumnStarts(rowCells.SelectMany(cs => cs.Select(c => c.Left)).ToList(), colTol);
        if (columnStarts.Count == 0) columnStarts.Add(0);
        if (columnStarts.Count > MaxColumns) columnStarts = columnStarts.Take(MaxColumns).ToList();

        // Stage 3 — place each cell in its column.
        var snap = avgChar;
        var grid = new List<string[]>();
        foreach (var cells in rowCells)
        {
            var arr = new string[columnStarts.Count];
            for (var i = 0; i < arr.Length; i++) arr[i] = string.Empty;
            foreach (var (left, text) in cells)
            {
                var col = ColumnForLeft(left, columnStarts, snap);
                arr[col] = arr[col].Length == 0 ? text : arr[col] + " " + text;
            }
            if (arr.Any(c => c.Length > 0)) grid.Add(arr);
        }

        if (grid.Count == 0)
            throw new UserFacingException("The PDF text could not be arranged into a table.");

        // Drop trailing columns that are empty in every row.
        var lastUsed = 0;
        foreach (var row in grid)
            for (var c = row.Length - 1; c >= 0; c--)
                if (row[c].Length > 0) { lastUsed = Math.Max(lastUsed, c); break; }
        var width = lastUsed + 1;

        var header = grid[0];
        table.Headers.AddRange(MakeUniqueHeaders(
            Enumerable.Range(0, width).Select(c => c < header.Length ? header[c].Trim() : string.Empty).ToList()));

        foreach (var row in grid.Skip(1))
        {
            var outRow = new string[width];
            for (var c = 0; c < width; c++) outRow[c] = c < row.Length ? row[c] : string.Empty;
            table.Rows.Add(outRow);
        }
        return table;
    }

    private static double Median(IEnumerable<double> values)
    {
        var arr = values.Where(v => v > 0).OrderBy(v => v).ToArray();
        if (arr.Length == 0) return 1.0;
        var mid = arr.Length / 2;
        return arr.Length % 2 == 1 ? arr[mid] : (arr[mid - 1] + arr[mid]) / 2.0;
    }

    private static List<double> ClusterColumnStarts(List<double> lefts, double tol)
    {
        var starts = new List<double>();
        if (lefts.Count == 0) return starts;
        var sorted = lefts.OrderBy(x => x).ToList();

        var clusterMin = sorted[0];
        var prev = sorted[0];
        for (var i = 1; i < sorted.Count; i++)
        {
            if (sorted[i] - prev > tol)
            {
                starts.Add(clusterMin);
                clusterMin = sorted[i];
            }
            prev = sorted[i];
        }
        starts.Add(clusterMin);
        return starts;
    }

    private static int ColumnForLeft(double left, List<double> columnStarts, double snap)
    {
        var idx = 0;
        for (var i = 0; i < columnStarts.Count; i++)
        {
            if (left >= columnStarts[i] - snap) idx = i;
            else break;
        }
        return idx;
    }
}
