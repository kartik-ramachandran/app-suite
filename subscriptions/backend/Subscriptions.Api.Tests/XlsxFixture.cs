using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace Subscriptions.Api.Tests;

/// <summary>A one-sheet workbook with inline-string cells, made in memory.</summary>
public static class XlsxFixture
{
    public static byte[] Make(IEnumerable<string[]> rows)
    {
        using var ms = new MemoryStream();
        using (var doc = SpreadsheetDocument.Create(ms, SpreadsheetDocumentType.Workbook))
        {
            var wb = doc.AddWorkbookPart();
            wb.Workbook = new Workbook();
            var ws = wb.AddNewPart<WorksheetPart>();
            var data = new SheetData();
            uint r = 1;
            foreach (var row in rows)
            {
                var xr = new Row { RowIndex = r };
                for (var c = 0; c < row.Length; c++)
                    xr.Append(new Cell { CellReference = $"{(char)('A' + c)}{r}", DataType = CellValues.InlineString, InlineString = new InlineString(new Text(row[c])) });
                data.Append(xr);
                r++;
            }
            ws.Worksheet = new Worksheet(data);
            var sheets = wb.Workbook.AppendChild(new Sheets());
            sheets.Append(new Sheet { Id = wb.GetIdOfPart(ws), SheetId = 1, Name = "Statement" });
            wb.Workbook.Save();
        }
        return ms.ToArray();
    }
}
