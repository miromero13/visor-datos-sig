using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// Brute-force protection of local credential checks (T10b): failed attempts on <c>/api/auth/login</c>,
/// <c>/api/auth/alerta/local</c> and <c>/api/cuentas/yo/vincular-local</c> are counted per normalized login and per client
/// IP; over the limit the API answers 429 without checking the password.
/// </summary>
public sealed class LoginThrottleTests
{
    private const string Throttled = "Demasiados intentos fallidos de inicio de sesión. Esperá unos minutos y volvé a intentar.";

    private static Task<AlertaHost> Host(ManualTime? time = null, int porUsuario = 3, int porIp = 6) => AlertaHost.StartAsync(configuration =>
    {
        configuration["RateLimits:Login:MaxFallosPorUsuario"] = porUsuario.ToString();
        configuration["RateLimits:Login:MaxFallosPorIp"] = porIp.ToString();
        configuration["RateLimits:Login:VentanaSegundos"] = "900";
    }, services: time is null ? null : s => s.AddSingleton<TimeProvider>(time));

    private static Task<HttpResponseMessage> WaterLogin(AlertaHost host, string login, string password, string ip) =>
        host.Send(HttpMethod.Post, "/api/auth/login", json: new { login, password, rememberMe = false }, remoteIp: ip);

    private static Task<HttpResponseMessage> AlertaLocal(AlertaHost host, string login, string password, string ip) =>
        host.Send(HttpMethod.Post, "/api/auth/alerta/local", json: new { login, password, rememberMe = false }, remoteIp: ip);

    private static async Task AssertThrottled(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal(Throttled, await AlertaHost.Detail(response));
        Assert.True(response.Headers.RetryAfter?.Delta > TimeSpan.Zero);
        Assert.Empty(AlertaHost.SetCookies(response));
    }

    [Fact]
    public async Task Failures_for_one_login_from_different_addresses_lock_that_login_even_with_the_right_password()
    {
        await using var host = await Host();
        host.Local.Add(7, "operador", "clave-local", "Cortador");
        host.Local.Add(8, "otra", "clave-otra");

        Assert.Equal(HttpStatusCode.Unauthorized, (await WaterLogin(host, "operador", "mal-1", "10.0.0.1")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await WaterLogin(host, " OPERADOR ", "mal-2", "10.0.0.2")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await WaterLogin(host, "Operador", "mal-3", "10.0.0.3")).StatusCode);

        await AssertThrottled(await WaterLogin(host, "operador", "clave-local", "10.0.0.4"));
        // Another login from the same addresses is not affected.
        Assert.Equal(HttpStatusCode.OK, (await WaterLogin(host, "otra", "clave-otra", "10.0.0.1")).StatusCode);
    }

    [Fact]
    public async Task Failures_from_one_address_across_logins_lock_that_address()
    {
        await using var host = await Host(porUsuario: 10, porIp: 4);
        host.Local.Add(7, "operador", "clave-local");

        foreach (var login in new[] { "a", "b", "c", "d" })
            Assert.Equal(HttpStatusCode.Unauthorized, (await WaterLogin(host, login, "x", "10.0.0.9")).StatusCode);

        await AssertThrottled(await WaterLogin(host, "operador", "clave-local", "10.0.0.9"));
        Assert.Equal(HttpStatusCode.OK, (await WaterLogin(host, "operador", "clave-local", "10.0.0.10")).StatusCode);
    }

    [Fact]
    public async Task A_correct_login_under_the_limit_keeps_working_and_resets_the_login_counter()
    {
        await using var host = await Host();
        host.Local.Add(7, "operador", "clave-local", "Cortador", "Reconexion");

        Assert.Equal(HttpStatusCode.Unauthorized, (await WaterLogin(host, "operador", "mal", "10.0.0.1")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await WaterLogin(host, "operador", "mal", "10.0.0.2")).StatusCode);
        var ok = await WaterLogin(host, "operador", "clave-local", "10.0.0.3");

        // Same water-module contract as LocalLoginRegressionTests.
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var user = (await ok.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("user");
        Assert.Equal(7, user.GetProperty("id").GetInt32());
        Assert.Equal(["Cortador", "Reconexion"], user.GetProperty("roles").EnumerateArray().Select(r => r.GetString()!).ToArray());
        Assert.Equal(2, AlertaHost.SetCookies(ok).Length);

        Assert.Equal(HttpStatusCode.Unauthorized, (await WaterLogin(host, "operador", "mal", "10.0.0.4")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await WaterLogin(host, "operador", "mal", "10.0.0.5")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await WaterLogin(host, "operador", "clave-local", "10.0.0.6")).StatusCode);
    }

    [Fact]
    public async Task The_three_local_credential_endpoints_share_the_counter()
    {
        await using var host = await Host();
        host.Local.Add(21, "luis", "clave-luis", "Cortador");
        var luis = host.Store.Add("Luis", "luis@example.com", roles: [RolesAlerta.Validador]);
        var token = await host.SignInAs(luis);

        Assert.Equal(HttpStatusCode.Unauthorized, (await AlertaLocal(host, "luis", "mal", "10.0.0.1")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Send(HttpMethod.Post, "/api/cuentas/yo/vincular-local", bearer: token, json: new { login = "luis", password = "mal" }, remoteIp: "10.0.0.2")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await WaterLogin(host, "luis", "mal", "10.0.0.3")).StatusCode);

        await AssertThrottled(await WaterLogin(host, "luis", "clave-luis", "10.0.0.4"));
        await AssertThrottled(await AlertaLocal(host, "luis", "clave-luis", "10.0.0.5"));
        var link = await host.Send(HttpMethod.Post, "/api/cuentas/yo/vincular-local", bearer: token, json: new { login = "luis", password = "clave-luis" }, remoteIp: "10.0.0.6");
        await AssertThrottled(link);
        Assert.Null(host.Store.Cuentas[luis.Id].IdUsuarioLocal);
    }

    [Fact]
    public async Task The_lock_ends_when_the_window_passes()
    {
        var time = new ManualTime(DateTimeOffset.UtcNow);
        await using var host = await Host(time);
        host.Local.Add(7, "operador", "clave-local");
        for (var i = 0; i < 3; i++) await WaterLogin(host, "operador", "mal", "10.0.0.1");
        await AssertThrottled(await WaterLogin(host, "operador", "clave-local", "10.0.0.1"));

        time.Now = time.Now.AddSeconds(901);

        Assert.Equal(HttpStatusCode.OK, (await WaterLogin(host, "operador", "clave-local", "10.0.0.1")).StatusCode);
    }

    [Fact]
    public void Logins_are_normalized_by_trimming_and_ignoring_case()
    {
        Assert.Equal("operador", LoginAttemptThrottle.NormalizeLogin("  OpeRador "));
    }
}
