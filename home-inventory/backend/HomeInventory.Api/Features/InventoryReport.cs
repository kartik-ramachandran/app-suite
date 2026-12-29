using System.Globalization;
using System.Net;
using System.Text;
using HomeInventory.Api.Services;

namespace HomeInventory.Api.Features;

/// <summary>The CSV export and the printable insurance report. Pure.</summary>
internal static class InventoryReport
{
    private static string Money(double v) => v.ToString("#,##0.00", CultureInfo.InvariantCulture);
    private static string H(string? s) => WebUtility.HtmlEncode(s ?? "");

    private static string RoomName(InventoryItemRow i, IReadOnlyDictionary<int, string> rooms) =>
        i.RoomId is { } r && rooms.TryGetValue(r, out var n) ? n : "Unassigned";

    public static string Csv(IEnumerable<InventoryItemRow> items, IReadOnlyDictionary<int, string> rooms, IReadOnlyDictionary<int, ReceiptRef> receipts)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Room,Item,Category,Brand,Model,Serial number,Quantity,Purchase date,Purchase price,Purchase currency,Estimated value,Estimated currency,Value is AI estimate,Linked receipt,Notes");
        foreach (var i in items)
        {
            var receipt = i.ReceiptId is { } rid && receipts.TryGetValue(rid, out var r) ? $"{r.Merchant} {r.PurchaseDate}".Trim() : "";
            sb.AppendLine(string.Join(',', new[]
            {
                RoomName(i, rooms), i.Name, i.Category, i.Brand, i.Model, i.SerialNumber, (i.Quantity ?? 1).ToString(CultureInfo.InvariantCulture),
                i.PurchaseDate, i.PurchasePrice?.ToString("0.00", CultureInfo.InvariantCulture), i.PurchaseCurrency,
                i.EstimatedValue?.ToString("0.00", CultureInfo.InvariantCulture), i.EstimatedCurrency, i.ValueIsEstimate == 1 ? "yes" : "no", receipt, i.Notes,
            }.Select(Cell)));
        }
        return sb.ToString();
    }

    /// <summary>A CSV cell: quoted when needed, and never starting with a formula character.</summary>
    internal static string Cell(string? v)
    {
        var s = v ?? "";
        if (s.Length > 0 && "=+-@\t\r".Contains(s[0])) s = "'" + s;
        return s.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? $"\"{s.Replace("\"", "\"\"")}\"" : s;
    }

    /// <summary>
    /// The insurance report as one self-contained HTML page: photos inline as
    /// data: images (the PDF renderer loads nothing else), totals per room and
    /// overall by currency, serial numbers and linked receipts, dated, with a
    /// note that the policyholder prepared it.
    /// </summary>
    public static string Html(string? owner, DateTime date, IReadOnlyList<InventoryRoomRow> rooms, IReadOnlyList<InventoryItemRow> items,
        IReadOnlyDictionary<int, ReceiptRef> receipts, IReadOnlyDictionary<int, WarrantyRef> warranties, IReadOnlyDictionary<int, string> images)
    {
        var roomNames = rooms.ToDictionary(r => r.Id, r => r.Name ?? "Room");
        var groups = items.GroupBy(i => i.RoomId is { } r && roomNames.ContainsKey(r) ? r : (int?)null)
            .OrderBy(g => g.Key == null).ThenBy(g => g.Key is { } k ? roomNames[k] : "", StringComparer.OrdinalIgnoreCase).ToList();
        var anyEstimate = items.Any(i => i.ValueIsEstimate == 1 && i.EstimatedValue != null);

        var sb = new StringBuilder();
        sb.Append("<!doctype html><html><head><title>Home contents inventory</title><style>")
          .Append("body{font-family:Georgia,'Times New Roman',serif;color:#1f1e1b;margin:28px;font-size:12px}")
          .Append("h1{font-size:22px;margin:0 0 4px}h2{font-size:16px;margin:22px 0 8px;border-bottom:1px solid #aaa;padding-bottom:4px}")
          .Append(".meta{color:#555;margin:0 0 12px}.note{border:1px solid #999;padding:8px 10px;margin:12px 0;background:#f6f5f0}")
          .Append("table{width:100%;border-collapse:collapse}th,td{border-bottom:1px solid #ddd;padding:6px;vertical-align:top;text-align:left}")
          .Append("th{font-size:11px;text-transform:uppercase;color:#555}td.num,th.num{text-align:right;white-space:nowrap}")
          .Append("img{width:90px;height:90px;object-fit:cover;border:1px solid #ccc}.tot td{font-weight:bold;border-top:2px solid #333}")
          .Append(".est{font-size:10px;color:#7a4a00}tr{page-break-inside:avoid}")
          .Append("</style></head><body>");
        sb.Append("<h1>Home contents inventory</h1>");
        sb.Append($"<p class=\"meta\">Prepared {H(date.ToString("d MMMM yyyy", CultureInfo.InvariantCulture))}{(string.IsNullOrWhiteSpace(owner) ? "" : $" by {H(owner)}")} · {items.Count} item{(items.Count == 1 ? "" : "s")} in {groups.Count} room{(groups.Count == 1 ? "" : "s")}</p>");
        sb.Append("<p class=\"note\">This inventory was prepared by the policyholder from their own records and photographs. ")
          .Append("It is not a professional valuation.");
        if (anyEstimate) sb.Append(" Values marked <em>estimate</em> are approximate replacement values suggested by an AI model from a photo.");
        sb.Append(" Where both are known, the estimated value is shown in place of the purchase price.</p>");

        sb.Append("<h2>Totals</h2><table><thead><tr><th>Room</th><th class=\"num\">Items</th><th class=\"num\">Value</th></tr></thead><tbody>");
        foreach (var g in groups)
            sb.Append($"<tr><td>{H(g.Key is { } k ? roomNames[k] : "Unassigned")}</td><td class=\"num\">{g.Sum(i => Math.Max(1, i.Quantity ?? 1))}</td><td class=\"num\">{TotalsText(InventoryMath.Totals(g))}</td></tr>");
        sb.Append($"<tr class=\"tot\"><td>All rooms</td><td class=\"num\">{items.Sum(i => Math.Max(1, i.Quantity ?? 1))}</td><td class=\"num\">{TotalsText(InventoryMath.Totals(items))}</td></tr></tbody></table>");

        foreach (var g in groups)
        {
            sb.Append($"<h2>{H(g.Key is { } k ? roomNames[k] : "Unassigned")}</h2><table><thead><tr><th>Photo</th><th>Item</th><th>Serial number</th><th>Purchased</th><th>Receipt</th><th class=\"num\">Qty</th><th class=\"num\">Value</th></tr></thead><tbody>");
            foreach (var i in g)
            {
                var img = images.TryGetValue(i.Id, out var src) && HomeInput.IsDataImage(src) ? $"<img src=\"{H(src)}\" alt=\"\">" : "";
                var desc = new StringBuilder($"<strong>{H(i.Name)}</strong>");
                var sub = string.Join(" · ", new[] { i.Brand, i.Model, i.Category }.Where(x => !string.IsNullOrWhiteSpace(x)));
                if (sub.Length > 0) desc.Append($"<br>{H(sub)}");
                if (i.WarrantyId is { } wid && warranties.TryGetValue(wid, out var w))
                    desc.Append($"<br>Warranty {(InventoryMath.WarrantyStatus(w.ExpiryDate, date) == "active" ? "until" : "expired")} {H(w.ExpiryDate)}");
                if (!string.IsNullOrWhiteSpace(i.Notes)) desc.Append($"<br>{H(i.Notes)}");
                var purchased = string.Join("<br>", new[]
                {
                    i.PurchaseDate,
                    i.PurchasePrice is { } p ? $"{i.PurchaseCurrency} {Money(p)}".Trim() : null,
                }.Where(x => !string.IsNullOrWhiteSpace(x)).Select(H));
                var receipt = i.ReceiptId is { } rid && receipts.TryGetValue(rid, out var r)
                    ? H(string.Join(" · ", new[] { r.Merchant, r.PurchaseDate, r.Total is { } t ? $"{r.Currency} {Money(t)}".Trim() : null }.Where(x => !string.IsNullOrWhiteSpace(x))))
                    : "";
                var value = InventoryMath.Value(i) is { } v ? $"{H(v.Currency)} {Money(v.Amount)}{(v.Estimate ? "<br><span class=\"est\">estimate</span>" : "")}" : "—";
                sb.Append($"<tr><td>{img}</td><td>{desc}</td><td>{H(i.SerialNumber)}</td><td>{purchased}</td><td>{receipt}</td><td class=\"num\">{Math.Max(1, i.Quantity ?? 1)}</td><td class=\"num\">{value}</td></tr>");
            }
            sb.Append($"<tr class=\"tot\"><td colspan=\"6\">Room total</td><td class=\"num\">{TotalsText(InventoryMath.Totals(g))}</td></tr></tbody></table>");
        }
        sb.Append("</body></html>");
        return sb.ToString();
    }

    private static string TotalsText(List<CurrencyTotal> totals) =>
        totals.Count == 0 ? "—" : string.Join("<br>", totals.Select(t => H($"{t.Currency} {Money(t.Total)}".Trim())));
}
