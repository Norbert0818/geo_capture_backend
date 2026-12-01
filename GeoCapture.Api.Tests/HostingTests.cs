using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GeoCapture.Api.Data;
using GeoCapture.Api.Hosting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace GeoCapture.Api.Tests;

public sealed class HostingTests
{
    private static IConfiguration Config(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.ToDictionary(x => x.Key, x => (string?)x.Value)).Build();

    [Fact]
    public void SelfHostingDoesNotTrustUnconfiguredForwardedHeaders()
    {
        var services = new ServiceCollection(); services.AddLogging();
        services.AddGeoCaptureHosting(Config());
        using var provider = services.BuildServiceProvider();
        Assert.Equal(ForwardedHeaders.None, provider.GetRequiredService<IOptions<ForwardedHeadersOptions>>().Value.ForwardedHeaders);
    }

    [Fact]
    public void RenderProxyOptInRequiresTheRenderRuntime()
    {
        Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddGeoCaptureHosting(Config(("Hosting:RenderProxy", "true"))));
        var services = new ServiceCollection(); services.AddLogging();
        services.AddGeoCaptureHosting(Config(("Hosting:RenderProxy", "true"), ("RENDER", "true")));
        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<ForwardedHeadersOptions>>().Value;
        Assert.Equal(1, options.ForwardLimit);
        Assert.Equal(ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto, options.ForwardedHeaders);
    }

    [Fact]
    public async Task DatabaseKeyRingSurvivesASeparateServiceProvider()
    {
        using var factory = new AuthApiFactory(); await factory.SeedAsync(mustChangePassword: false);
        var protector = factory.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("deployment-test");
        var protectedValue = protector.Protect("saved login material");
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.NotEmpty(await database.DataProtectionKeys.ToArrayAsync());
        var services = new ServiceCollection(); services.AddLogging();
        services.AddDbContext<AppDbContext>(options => options.UseSqlite(database.Database.GetDbConnection()));
        services.AddGeoCaptureHosting(Config());
        using var restarted = services.BuildServiceProvider();
        var next = restarted.GetRequiredService<IDataProtectionProvider>().CreateProtector("deployment-test");
        Assert.Equal("saved login material", next.Unprotect(protectedValue));
    }

    [Fact]
    public async Task ReadinessChecksBothSchemasWithoutRequiringLogin()
    {
        using var factory = new AuthApiFactory();
        using var client = factory.NewClient();
        var result = await client.GetFromJsonAsync<JsonElement>("/health/ready");
        Assert.Equal("ok", result.GetProperty("status").GetString());
    }

    [Fact]
    public async Task ReadinessDoesNotExposeDatabaseFailureDetails()
    {
        using var factory = new AuthApiFactory();
        using var client = factory.NewClient();
        using (var scope = factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.ExecuteSqlRawAsync("DROP TABLE DataProtectionKeys");
        using var response = await client.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("{\"status\":\"unavailable\"}", await response.Content.ReadAsStringAsync());
    }
}