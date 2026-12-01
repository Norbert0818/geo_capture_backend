using GeoCapture.Api.Data;
using GeoCapture.Api.FieldWork;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;

namespace GeoCapture.Api.Hosting;

public static class HostingSetup
{
    public static IServiceCollection AddGeoCaptureHosting(this IServiceCollection services, IConfiguration config)
    {
        services.AddDataProtection().SetApplicationName("GeoCapture.Api")
            .PersistKeysToDbContext<AppDbContext>();

        if (config.GetValue<bool>("Hosting:RenderProxy"))
        {
            // Explicit opt-in for a Render service reachable through its managed
            // ingress only. Self-hosted Kestrel never trusts arbitrary proxies.
            if (!config.GetValue<bool>("RENDER"))
                throw new InvalidOperationException("Hosting:RenderProxy requires the Render runtime.");
            services.Configure<ForwardedHeadersOptions>(options =>
            {
                options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
                options.ForwardLimit = 1;
                options.KnownIPNetworks.Clear();
                options.KnownProxies.Clear();
            });
        }
        return services;
    }

    public static void MapGeoCaptureReadiness(this WebApplication app) =>
        app.MapGet("/health/ready", async Task<IResult> (AppDbContext users, WorkDbContext works,
            ILoggerFactory logs, CancellationToken token) =>
        {
            try
            {
                _ = await users.Users.AsNoTracking().AnyAsync(token);
                _ = await users.DataProtectionKeys.AsNoTracking().AnyAsync(token);
                _ = await works.Records.AsNoTracking().AnyAsync(token);
                return Results.Ok(new { status = "ok" });
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception error)
            {
                logs.CreateLogger("GeoCapture.Readiness").LogWarning(error, "Readiness check failed.");
                return Results.Json(new { status = "unavailable" }, statusCode: 503);
            }
        }).AllowAnonymous();
}