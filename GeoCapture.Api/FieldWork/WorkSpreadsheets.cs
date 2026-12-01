using ClosedXML.Excel;

namespace GeoCapture.Api.FieldWork;

public static class WorkSpreadsheets
{
    public const string MimeType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public const int HeaderRow = 1;
    private static readonly string[] Kinds = ["replacement", "repair", "removal", "pit"];
    private static readonly string[] Headers =
    [
        "Coordonata X vechi", "Coordonata Y vechi", "S/N vechi",
        "Coordonata X nou", "Coordonata Y nou", "S/N nou", "Stare"
    ];
    private static readonly double[] Widths =
        [18.28515625, 18.140625, 10.7109375, 16.85546875, 16.7109375, 10.7109375, 10.42578125];

    private static void Serial(IXLCell cell, string? value)
    {
        cell.Style.NumberFormat.Format = "@";
        if (string.IsNullOrEmpty(value)) return;
        var cleaned = new string(value.Where(c => c >= ' ' || c is '\t' or '\n' or '\r').ToArray());
        // Explicit text keeps leading zeroes and never executes as a formula.
        cell.Value = cleaned.Length <= 32767 ? cleaned : cleaned[..32767];
    }

    private static void Coordinate(IXLCell cell, double? value)
    {
        cell.Style.NumberFormat.Format = "0.000000";
        if (value.HasValue) cell.Value = value.Value;
    }

    public static byte[] Create(IReadOnlyList<WorkDetails> works, string kind,
        CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        if (works.Count > WorkExports.MaxCsvWorks) throw new WorkException("work_export_too_many");
        if (kind.Length != 0 && !Kinds.Contains(kind)) throw new WorkException("work_invalid_filters");
        using var book = new XLWorkbook();
        var sheet = book.AddWorksheet("Sheet1");
        sheet.Style.Font.FontName = "Calibri";
        sheet.Style.Font.FontSize = 11;
        sheet.RowHeight = 15;
        sheet.ShowGridLines = true;
        for (var column = 1; column <= Headers.Length; column++)
        {
            sheet.Cell(HeaderRow, column).Value = Headers[column - 1];
            // ClosedXML adds cell padding when writing native XLSX widths.
            sheet.Column(column).Width = Widths[column - 1] - 0.710625;
        }

        var row = HeaderRow;
        foreach (var work in works)
        {
            cancellation.ThrowIfCancellationRequested();
            var doc = work.Document;
            if (kind.Length != 0 && doc.Kind != kind) continue;
            var report = WorkReports.Data(work.Id, doc);
            row++;
            var replacement = doc.Kind == "replacement";
            Coordinate(sheet.Cell(row, 1), replacement ? report.OldX : report.X);
            Coordinate(sheet.Cell(row, 2), replacement ? report.OldY : report.Y);
            Serial(sheet.Cell(row, 3), doc.Kind == "pit" ? null : doc.OldPole?.SerialNumber);
            Coordinate(sheet.Cell(row, 4), replacement ? report.NewX : null);
            Coordinate(sheet.Cell(row, 5), replacement ? report.NewY : null);
            Serial(sheet.Cell(row, 6), replacement ? doc.NewPole?.SerialNumber : null);
            // The report follows the supplied Romanian template in either UI language.
            sheet.Cell(row, 7).Value = WorkReports.StatusLabel(report.Status, romanian: true);
        }

        cancellation.ThrowIfCancellationRequested();
        using var output = new MemoryStream();
        book.SaveAs(output);
        cancellation.ThrowIfCancellationRequested();
        return output.ToArray();
    }
}