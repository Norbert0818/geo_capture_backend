using GeoCapture.Api.Auth;
using Microsoft.EntityFrameworkCore;

namespace GeoCapture.Api.FieldWork;

public static partial class WorkEndpoints
{
    private static readonly SemaphoreSlim ExcelGate = new(1, 1);

    private static Task<IResult> ExportExcel(bool? all, HttpContext context,
        WorkDbContext database, TimeProvider clock, CancellationToken token) =>
        Excel(all, false, context, database, clock, token);

    private static Task<IResult> ExportReportExcel(bool? all, HttpContext context,
        WorkDbContext database, TimeProvider clock, CancellationToken token) =>
        Excel(all, true, context, database, clock, token);

    private static async Task<IResult> Excel(bool? all, bool report, HttpContext context,
        WorkDbContext db, TimeProvider clock, CancellationToken token)
    {
        if (all == true && !context.User.IsInRole(AuthSetup.AdminRole)) return Results.Forbid();
        try
        {
            var filters = ReadPlaceFilters(context);
            if (report && filters.Kind.Length == 0) throw new WorkException("work_report_type_required");
            if (filters.Owner.Length != 0 && !context.User.IsInRole(AuthSetup.AdminRole)) return Results.Forbid();
            if (filters.Owner.Length != 0 && all != true) throw new WorkException("work_invalid_filters");
            var languages = context.Request.Query["lang"];
            if (languages.Count > 1 || languages.Count == 1 && languages[0] is not ("en" or "ro"))
                throw new WorkException("work_invalid_filters");
            if (!await ExcelGate.WaitAsync(0, token))
            {
                context.Response.Headers.RetryAfter = "5";
                return Results.Json(new ApiError("work_export_busy"), statusCode: 429);
            }
            try
            {
                var query = WorkListSearch.Query(db, filters);
                if (all != true) query = query.Where(x => x.OwnerId == UserId(context));
                var snapshots = await (from record in query
                    join revision in db.Revisions.AsNoTracking()
                        on new { record.Id, Number = record.Revision } equals new { Id = revision.WorkId, revision.Number }
                    orderby record.UpdatedAtUtc descending, record.Id
                    select new { Record = record, Revision = revision })
                    .Take(WorkExports.MaxCsvWorks + 1).ToArrayAsync(token);
                if (snapshots.Length > WorkExports.MaxCsvWorks) throw new WorkException("work_export_too_many");
                var works = snapshots.Select(x => Response(x.Record, x.Revision)).ToArray();
                var generated = clock.GetUtcNow().UtcDateTime;
                var bytes = WorkSpreadsheets.Create(works, filters.Kind, token);
                ExportHeaders(context);
                var name = filters.Kind.Length == 0 ? "works" : filters.Kind;
                return Results.File(bytes, WorkSpreadsheets.MimeType, $"geocapture_{name}_{generated:yyyyMMdd_HHmmss}.xlsx");
            }
            finally { ExcelGate.Release(); }
        }
        catch (WorkException error) { return Results.Json(new ApiError(error.Code), statusCode: error.Status); }
    }
}