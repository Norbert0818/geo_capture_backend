using System.Net;
using ClosedXML.Excel;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using GeoCapture.Api.FieldWork;
using Xunit;
using static GeoCapture.Api.Tests.ModernWorkTestData;

namespace GeoCapture.Api.Tests;

public sealed class WorkSpreadsheetTests
{
    private static WorkDetails Work(WorkDocument document, string owner = "worker") => new(
        Guid.NewGuid(), Guid.NewGuid(), owner, 2, Guid.NewGuid(), DateTime.UtcNow.AddDays(-1), DateTime.UtcNow, document);

    [Fact]
    public void WorkbookMatchesTheSuppliedSevenColumnTemplate()
    {
        var data = WorkSpreadsheets.Create([Work(Document("repair")), Work(Document())], "");
        using var workbook = new XLWorkbook(new MemoryStream(data));
        var sheet = Assert.Single(workbook.Worksheets);
        Assert.Equal("Sheet1", sheet.Name);
        Assert.Equal(new[] { "Coordonata X vechi", "Coordonata Y vechi", "S/N vechi",
                "Coordonata X nou", "Coordonata Y nou", "S/N nou", "Stare" },
            sheet.Row(1).Cells(1, 7).Select(x => x.GetString()));
        Assert.Equal(7, sheet.LastColumnUsed()!.ColumnNumber());
        Assert.Equal(3, sheet.LastRowUsed()!.RowNumber());
        Assert.Equal("Calibri", sheet.Cell(1, 1).Style.Font.FontName);
        Assert.Equal(11, sheet.Cell(1, 1).Style.Font.FontSize);
        Assert.False(sheet.Cell(1, 1).Style.Font.Bold);
        Assert.Equal(XLFillPatternValues.None, sheet.Cell(1, 1).Style.Fill.PatternType);
        Assert.Equal(15, sheet.Row(1).Height);
        Assert.True(sheet.ShowGridLines);
        Assert.False(sheet.AutoFilter.IsEnabled);
        Assert.Empty(sheet.Tables);
        Assert.Equal(0, sheet.SheetView.SplitRow);
        Assert.Equal(0, sheet.SheetView.SplitColumn);
        using var document = SpreadsheetDocument.Open(new MemoryStream(data), false);
        var columns = document.WorkbookPart!.WorksheetParts.Single().Worksheet
            .Descendants<DocumentFormat.OpenXml.Spreadsheet.Column>().ToArray();
        double[] widths = [18.28515625, 18.140625, 10.7109375, 16.85546875, 16.7109375, 10.7109375, 10.42578125];
        for (uint column = 1; column <= 7; column++)
            Assert.Equal(widths[column - 1], columns.Single(x => x.Min!.Value <= column && x.Max!.Value >= column).Width!.Value, 5);
    }

    [Fact]
    public void OldAndNewCoordinatesAndSerialsUseTheirOwnTemplateColumns()
    {
        var old = Photo("old") with { Latitude = 46.481077, Longitude = 24.253793 };
        var next = Photo("new") with { Latitude = 46.481089, Longitude = 24.253805 };
        var document = Document() with { Photos = [old, next] };
        using var workbook = new XLWorkbook(new MemoryStream(WorkSpreadsheets.Create([Work(document)], "replacement")));
        var sheet = workbook.Worksheet("Sheet1");
        Assert.Equal(46.481077, sheet.Cell(2, 1).GetDouble(), 6);
        Assert.Equal(24.253793, sheet.Cell(2, 2).GetDouble(), 6);
        Assert.Equal("0002610586", sheet.Cell(2, 3).GetString());
        Assert.Equal(46.481089, sheet.Cell(2, 4).GetDouble(), 6);
        Assert.Equal(24.253805, sheet.Cell(2, 5).GetDouble(), 6);
        Assert.Equal("0002610587", sheet.Cell(2, 6).GetString());
        foreach (var column in new[] { 1, 2, 4, 5 })
        {
            Assert.Equal(XLDataType.Number, sheet.Cell(2, column).DataType);
            Assert.Equal("0.000000", sheet.Cell(2, column).Style.NumberFormat.Format);
        }
        Assert.Equal(XLDataType.Text, sheet.Cell(2, 3).DataType);
        Assert.Equal(XLDataType.Text, sheet.Cell(2, 6).DataType);
        Assert.Equal("Înlocuit", sheet.Cell(2, 7).GetString());
    }

    [Fact]
    public void MissingNewPoleCoordinatesAndSerialAreBlank()
    {
        var doc = Document() with { Progress = "in_progress", NewPole = Pole("", "damaged"), Photos = [Photo("old")] };
        using var workbook = new XLWorkbook(new MemoryStream(WorkSpreadsheets.Create([Work(doc)], "replacement")));
        var sheet = workbook.Worksheet("Sheet1");
        Assert.True(sheet.Cell(2, 4).IsEmpty()); Assert.True(sheet.Cell(2, 5).IsEmpty());
        Assert.True(sheet.Cell(2, 6).IsEmpty());
        Assert.Equal("0002610586", sheet.Cell(2, 3).GetString());
        Assert.Equal("În lucru", sheet.Cell(2, 7).GetString());
    }

    [Theory]
    [InlineData("repair", "Remediat")]
    [InlineData("removal", "Desființat")]
    [InlineData("pit", "Groapă")]
    public void SinglePoleWorkUsesExistingCoordinateColumnsAndLeavesNewPoleBlank(string kind, string status)
    {
        using var workbook = new XLWorkbook(new MemoryStream(WorkSpreadsheets.Create([Work(Document(kind))], kind)));
        var sheet = Assert.Single(workbook.Worksheets);
        Assert.Equal(46.777987, sheet.Cell(2, 1).GetDouble(), 6);
        Assert.Equal(24.309925, sheet.Cell(2, 2).GetDouble(), 6);
        Assert.Equal(kind == "pit" ? "" : "0002610586", sheet.Cell(2, 3).GetString());
        Assert.All(sheet.Range("D2:F2").Cells(), cell => Assert.True(cell.IsEmpty()));
        Assert.Equal(status, sheet.Cell(2, 7).GetString());
    }

    [Fact]
    public void UntrustedSerialNeverBecomesAFormulaAndExtraMetadataIsExcluded()
    {
        const string serial = "=HYPERLINK(\"https://invalid.example\")";
        var work = Work(Document("repair") with { OldPole = Pole(serial), Notes = "Private notes" }, "Private owner");
        using var workbook = new XLWorkbook(new MemoryStream(WorkSpreadsheets.Create([work], "repair")));
        var sheet = Assert.Single(workbook.Worksheets);
        Assert.All(sheet.CellsUsed(), cell => Assert.False(cell.HasFormula));
        Assert.Equal(serial, sheet.Cell(2, 3).GetString());
        Assert.Equal(XLDataType.Text, sheet.Cell(2, 3).DataType);
        Assert.DoesNotContain(sheet.CellsUsed(), cell => cell.GetString() is "Private notes" or "Private owner");
        Assert.Equal(7, sheet.LastColumnUsed()!.ColumnNumber());
    }

    [Fact]
    public void EmptyReportHasOnlyTheTemplateHeaderAndValidOpenXml()
    {
        var bytes = WorkSpreadsheets.Create([], "repair");
        using var workbook = new XLWorkbook(new MemoryStream(bytes));
        var sheet = Assert.Single(workbook.Worksheets);
        Assert.Equal(1, sheet.LastRowUsed()!.RowNumber());
        Assert.Equal(7, sheet.LastColumnUsed()!.ColumnNumber());
        using var document = SpreadsheetDocument.Open(new MemoryStream(bytes), false);
        Assert.Empty(new OpenXmlValidator().Validate(document));
    }

    [Fact]
    public void CancellationStopsWorkbookGeneration()
    {
        using var stop = new CancellationTokenSource(); stop.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => WorkSpreadsheets.Create([], "", stop.Token));
    }

    [Theory]
    [InlineData("/api/field-work/export.xlsx?all=true")]
    [InlineData("/api/field-work/reports.xlsx?kind=repair&all=true")]
    public async Task NonAdminsCannotExportOtherUsers(string route)
    {
        using var factory = new AuthApiFactory(); await factory.SeedAsync(mustChangePassword: false);
        using var client = factory.NewClient(); await UploadApiTests.Login(client);
        using var response = await client.GetAsync(route);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task OwnExportIncludesOnlyOwnWorkAndUsesAnExcelDownload()
    {
        using var factory = new AuthApiFactory(); await factory.SeedAsync(mustChangePassword: false);
        await Seed(factory, Document("repair"));
        await Seed(factory, Document("repair") with { OldPole = Pole("9999999") }, other: true);
        using var client = factory.NewClient(); await UploadApiTests.Login(client);
        using var response = await client.GetAsync("/api/field-work/export.xlsx?lang=ro");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(WorkSpreadsheets.MimeType, response.Content.Headers.ContentType!.MediaType);
        Assert.EndsWith(".xlsx", response.Content.Headers.ContentDisposition!.FileNameStar);
        Assert.Contains("no-store", response.Headers.CacheControl!.ToString());
        using var workbook = new XLWorkbook(new MemoryStream(await response.Content.ReadAsByteArrayAsync()));
        var sheet = Assert.Single(workbook.Worksheets);
        Assert.Equal(2, sheet.LastRowUsed()!.RowNumber());
        Assert.Equal("0002610586", sheet.Cell(2, 3).GetString());
    }

    [Theory]
    [InlineData("en")]
    [InlineData("ro")]
    public async Task AdminReportIncludesAllFilteredRowsInTheSameRomanianTemplate(string language)
    {
        using var factory = new AuthApiFactory(); await factory.SeedAsync(admin: true, mustChangePassword: false);
        await Seed(factory, Document("repair"), count: 25);
        await Seed(factory, Document("repair"), count: 2, other: true);
        await Seed(factory, Document("removal"));
        using var client = factory.NewClient(); await UploadApiTests.Login(client);
        var bytes = await client.GetByteArrayAsync($"/api/field-work/reports.xlsx?all=true&kind=repair&countyCode=12&lang={language}&page=2");
        using var workbook = new XLWorkbook(new MemoryStream(bytes));
        var sheet = Assert.Single(workbook.Worksheets);
        Assert.Equal("Stare", sheet.Cell(1, 7).GetString());
        Assert.Equal(28, sheet.LastRowUsed()!.RowNumber());
        Assert.All(sheet.Range("G2:G28").Cells(), cell => Assert.Equal("Remediat", cell.GetString()));
    }

    [Theory]
    [InlineData("/api/field-work/export.xlsx?lang=xx")]
    [InlineData("/api/field-work/export.xlsx?lang=ro&lang=en")]
    [InlineData("/api/field-work/export.xlsx?countyCode=00")]
    [InlineData("/api/field-work/reports.xlsx?all=true")]
    public async Task InvalidExportFiltersAreRejected(string route)
    {
        using var factory = new AuthApiFactory(); await factory.SeedAsync(admin: true, mustChangePassword: false);
        using var client = factory.NewClient(); await UploadApiTests.Login(client);
        using var response = await client.GetAsync(route);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}