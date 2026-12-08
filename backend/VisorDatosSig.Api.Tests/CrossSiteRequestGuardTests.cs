using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace VisorDatosSig.Api.Tests;

public sealed class CrossSiteRequestGuardTests
{
    private const string ApiHost = "api-alerta.devhooh.com";
    private const string Session = JwtTokenService.AccessCookie + "=token";

    private sealed class Counter { public int Writes; }

    private static async Task<(WebApplication App, HttpClient Client, Counter Counter)> StartAsync(string environment = "Production")
    {
        var counter = new Counter();
        var (app, client) = await SecurityTestHost.StartAsync(builder =>
        {
            builder.Configuration["CORS_ALLOWED_ORIGINS"] = "https://alerta.devhooh.com";
            builder.Services.AddSingleton(counter);
            builder.Services.AddApiCors(builder.Configuration, builder.Environment);
        }, app =>
        {
            app.UseCors(ApiOrigins.CorsPolicy);
            app.UseCrossSiteRequestGuard();
            app.MapPost("/api/state", () => { counter.Writes++; return Results.NoContent(); });
            app.MapGet("/api/state", () => Results.Ok(counter.Writes));
        }, environment, authentication: false);
        return (app, client, counter);
    }

    private static HttpRequestMessage Post(string? origin = null, string? referer = null, string? cookie = Session, string? bearer = null, string method = "POST")
    {
        var request = new HttpRequestMessage(new HttpMethod(method), "/api/state");
        request.Headers.Host = ApiHost;
        if (origin is not null) request.Headers.Add("Origin", origin);
        if (referer is not null) request.Headers.Add("Referer", referer);
        if (cookie is not null) request.Headers.Add("Cookie", cookie);
        if (bearer is not null) request.Headers.Add("Authorization", "Bearer " + bearer);
        return request;
    }

    public static TheoryData<string?, string?, string?> CrossSite => new()
    {
        { "https://evil.example", null, Session },
        { "null", null, Session },
        { "http://localhost:5173", null, Session },
        { null, "https://evil.example/page", Session },
        { null, null, Session },
        { null, null, JwtTokenService.RefreshCookie + "=token" },
        { null, null, JwtTokenService.AlertaAccessCookie + "=token" },
        { null, "https://evil.example/page", JwtTokenService.AlertaRefreshCookie + "=token" },
        { "https://evil.example", null, null },
    };

    [Theory]
    [MemberData(nameof(CrossSite))]
    public async Task Cross_site_state_changes_are_rejected_without_side_effects(string? origin, string? referer, string? cookie)
    {
        var (app, client, counter) = await StartAsync();
        await using var _ = app;
        var response = await client.SendAsync(Post(origin, referer, cookie));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(0, counter.Writes);
    }

    public static TheoryData<string?, string?, string?, string?> Allowed => new()
    {
        { "https://alerta.devhooh.com", null, Session, null },
        { "https://" + ApiHost, null, Session, null },
        { null, "https://alerta.devhooh.com/asignaciones", Session, null },
        { null, null, null, "mobile-access-token" },
        { null, null, null, null },
    };

    [Theory]
    [MemberData(nameof(Allowed))]
    public async Task Same_site_configured_and_non_browser_requests_still_work(string? origin, string? referer, string? cookie, string? bearer)
    {
        var (app, client, counter) = await StartAsync();
        await using var _ = app;
        var response = await client.SendAsync(Post(origin, referer, cookie, bearer));
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(1, counter.Writes);
    }

    [Theory]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    public async Task Every_unsafe_method_is_guarded(string method)
    {
        var (app, client, _) = await StartAsync();
        await using var __ = app;
        var response = await client.SendAsync(Post("https://evil.example", method: method));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Safe_reads_are_not_blocked()
    {
        var (app, client, _) = await StartAsync();
        await using var __ = app;
        var response = await client.SendAsync(Post("https://evil.example", method: "GET"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Development_accepts_the_local_vite_server()
    {
        var (app, client, counter) = await StartAsync("Development");
        await using var _ = app;
        var response = await client.SendAsync(Post("http://localhost:5173"));
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(1, counter.Writes);
    }
}
