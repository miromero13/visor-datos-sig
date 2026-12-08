using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace VisorDatosSig.Api.Tests;

public sealed class ApiOriginsTests
{
    private static Task<(WebApplication App, HttpClient Client)> StartAsync(string environment, string? corsAllowedOrigins) =>
        SecurityTestHost.StartAsync(builder =>
        {
            if (corsAllowedOrigins is not null) builder.Configuration["CORS_ALLOWED_ORIGINS"] = corsAllowedOrigins;
            builder.Services.AddApiCors(builder.Configuration, builder.Environment);
        }, app =>
        {
            app.UseCors(ApiOrigins.CorsPolicy);
            app.MapGet("/api/ping", () => "pong");
            app.MapPost("/api/cookies", (HttpContext context) =>
            {
                AuthCookies.Write(context, new IssuedTokens("access-token", "refresh-token", DateTimeOffset.UtcNow.AddMinutes(15), DateTimeOffset.UtcNow.AddDays(1)), persistent: false);
                return Results.NoContent();
            });
            app.MapPost("/api/logout", (HttpContext context) =>
            {
                AuthCookies.Delete(context);
                return Results.NoContent();
            });
        }, environment, authentication: false);

    private static async Task<string?> PreflightAllowedOrigin(HttpClient client, string origin)
    {
        var request = new HttpRequestMessage(HttpMethod.Options, "/api/ping");
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "POST");
        var response = await client.SendAsync(request);
        return response.Headers.TryGetValues("Access-Control-Allow-Origin", out var values) ? values.Single() : null;
    }

    [Theory]
    [InlineData("http://localhost:5173")]
    [InlineData("http://127.0.0.1:5173")]
    [InlineData("http://localhost:3000")]
    [InlineData("https://visordatossig.devhooh.com")]
    [InlineData("https://evil.example")]
    public async Task Production_rejects_origins_outside_CORS_ALLOWED_ORIGINS(string origin)
    {
        var (app, client) = await StartAsync("Production", "https://alerta.devhooh.com, https://sig.devhooh.com");
        await using var _ = app;
        Assert.Null(await PreflightAllowedOrigin(client, origin));
    }

    [Theory]
    [InlineData("https://alerta.devhooh.com")]
    [InlineData("https://sig.devhooh.com")]
    public async Task Production_allows_the_configured_origins_with_credentials(string origin)
    {
        var (app, client) = await StartAsync("Production", "https://alerta.devhooh.com, https://sig.devhooh.com/");
        await using var _ = app;
        var request = new HttpRequestMessage(HttpMethod.Options, "/api/ping");
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "POST");
        var response = await client.SendAsync(request);
        Assert.Equal(origin, response.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Equal("true", response.Headers.GetValues("Access-Control-Allow-Credentials").Single());
    }

    [Fact]
    public async Task Production_without_configuration_allows_no_cross_origin_request()
    {
        var (app, client) = await StartAsync("Production", null);
        await using var _ = app;
        Assert.Null(await PreflightAllowedOrigin(client, "http://localhost:5173"));
        Assert.Null(await PreflightAllowedOrigin(client, "https://visordatossig.devhooh.com"));
    }

    [Theory]
    [InlineData("http://localhost:5173")]
    [InlineData("http://127.0.0.1:5174")]
    public async Task Development_still_allows_local_web_servers(string origin)
    {
        var (app, client) = await StartAsync("Development", null);
        await using var _ = app;
        Assert.Equal(origin, await PreflightAllowedOrigin(client, origin));
    }

    private static async Task<string[]> CookiesFor(HttpClient client, string host, string? origin, string path = "/api/cookies")
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Host = host;
        if (origin is not null) request.Headers.Add("Origin", origin);
        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        return response.Headers.GetValues("Set-Cookie").ToArray();
    }

    [Fact]
    public async Task Same_site_production_cookies_are_strict_secure_and_http_only()
    {
        var (app, client) = await StartAsync("Production", "https://alerta.devhooh.com");
        await using var _ = app;
        var cookies = await CookiesFor(client, "api-alerta.devhooh.com", "https://alerta.devhooh.com");
        Assert.Equal(2, cookies.Length);
        Assert.All(cookies, cookie =>
        {
            Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("path=/", cookie, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public async Task The_old_hard_coded_domain_no_longer_relaxes_cookies()
    {
        var (app, client) = await StartAsync("Production", "https://alerta.devhooh.com");
        await using var _ = app;
        var cookies = await CookiesFor(client, "api-visordatossig.devhooh.com", "https://visordatossig.devhooh.com");
        Assert.All(cookies, cookie => Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task A_configured_cross_site_origin_gets_none_and_secure()
    {
        var (app, client) = await StartAsync("Production", "https://panel.ejemplo.org");
        await using var _ = app;
        var cookies = await CookiesFor(client, "api-alerta.devhooh.com", "https://panel.ejemplo.org");
        Assert.All(cookies, cookie =>
        {
            Assert.Contains("samesite=none", cookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public async Task Local_development_over_http_keeps_working_cookies()
    {
        var (app, client) = await StartAsync("Development", null);
        await using var _ = app;
        var cookies = await CookiesFor(client, "localhost:5173", "http://localhost:5173");
        Assert.All(cookies, cookie =>
        {
            Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("secure", cookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public async Task Logout_still_expires_both_session_cookies()
    {
        var (app, client) = await StartAsync("Production", "https://alerta.devhooh.com");
        await using var _ = app;
        var cookies = await CookiesFor(client, "api-alerta.devhooh.com", "https://alerta.devhooh.com", "/api/logout");
        Assert.Contains(cookies, c => c.StartsWith(JwtTokenService.AccessCookie + "=;", StringComparison.Ordinal) && c.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(cookies, c => c.StartsWith(JwtTokenService.RefreshCookie + "=;", StringComparison.Ordinal) && c.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase));
    }
}
