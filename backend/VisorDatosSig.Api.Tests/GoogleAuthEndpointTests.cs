using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>V13: POST /api/auth/google validates Google ID tokens against a fake JWKS (plan §5.3, Etapa 3).</summary>
public sealed class GoogleAuthEndpointTests
{
    private const string InvalidTokenDetail = "No pudimos validar tu inicio de sesión con Google. Volvé a intentar.";

    [Theory]
    [InlineData(FakeGoogle.AndroidClient)]
    [InlineData(FakeGoogle.WebClient)]
    public async Task A_valid_token_for_a_configured_client_creates_a_citizen_account_and_a_session(string audience)
    {
        await using var host = await AlertaHost.StartAsync();

        var response = await host.GoogleLogin(host.Google.Token(audience: audience));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        var cuenta = data.GetProperty("cuenta");
        Assert.Equal("ana@example.com", cuenta.GetProperty("email").GetString());
        Assert.Equal("Ana Pérez", cuenta.GetProperty("nombre").GetString());
        Assert.Equal(["Ciudadano"], cuenta.GetProperty("roles").EnumerateArray().Select(r => r.GetString()!).ToArray());
        Assert.False(cuenta.GetProperty("vinculadaLocal").GetBoolean());
        Assert.False(cuenta.TryGetProperty("googleSub", out _));
        Assert.False(string.IsNullOrEmpty(data.GetProperty("accessToken").GetString()));
        Assert.False(string.IsNullOrEmpty(data.GetProperty("refreshToken").GetString()));

        var stored = Assert.Single(host.Store.Cuentas.Values);
        Assert.Equal("google-sub-ana", stored.GoogleSub);
        Assert.Equal(stored.Id.ToString(), cuenta.GetProperty("id").GetString());

        var cookies = AlertaHost.SetCookies(response);
        Assert.Contains(cookies, c => c.StartsWith(JwtTokenService.AlertaAccessCookie + "=", StringComparison.Ordinal) && c.Contains("httponly", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(cookies, c => c.StartsWith(JwtTokenService.AlertaRefreshCookie + "=", StringComparison.Ordinal));
        Assert.DoesNotContain(cookies, c => c.StartsWith(JwtTokenService.AccessCookie + "=", StringComparison.Ordinal));

        // Android: Bearer. Web: cookie.
        var bearer = await host.Send(HttpMethod.Get, "/api/cuentas/yo", bearer: data.GetProperty("accessToken").GetString());
        Assert.Equal(HttpStatusCode.OK, bearer.StatusCode);
        var viaCookie = await host.Send(HttpMethod.Get, "/api/cuentas/yo", cookie: AlertaHost.CookieHeader(response));
        Assert.Equal(HttpStatusCode.OK, viaCookie.StatusCode);
        Assert.Equal(stored.Id.ToString(), (await viaCookie.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("cuenta").GetProperty("id").GetString());
    }

    private static string Rejected(FakeGoogle g, string caso) => caso switch
    {
        "otra audiencia" => g.Token(audience: "otro-proyecto.apps.googleusercontent.com"),
        "vencido" => g.Token(expires: DateTime.UtcNow.AddMinutes(-10)),
        "firma inválida" => g.Token(signWith: RSA.Create(2048)),
        "emisor ajeno" => g.Token(issuer: "https://accounts.example.com"),
        "clave desconocida" => g.Token(signWith: RSA.Create(2048), kid: "kid-desconocido"),
        "no es un JWT" => "esto-no-es-un-token",
        _ => throw new ArgumentOutOfRangeException(nameof(caso))
    };

    [Theory]
    [InlineData("otra audiencia")]
    [InlineData("vencido")]
    [InlineData("firma inválida")]
    [InlineData("emisor ajeno")]
    [InlineData("clave desconocida")]
    [InlineData("no es un JWT")]
    public async Task Invalid_tokens_are_rejected_without_creating_an_account_or_a_session(string caso)
    {
        await using var host = await AlertaHost.StartAsync();

        var response = await host.GoogleLogin(Rejected(host.Google, caso));

        Assert.True(response.StatusCode == HttpStatusCode.Unauthorized, caso);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(InvalidTokenDetail, await AlertaHost.Detail(response));
        Assert.Empty(host.Store.Cuentas);
        Assert.Empty(AlertaHost.SetCookies(response));
    }

    [Theory]
    [InlineData(false)]
    [InlineData("false")]
    public async Task An_unverified_email_is_rejected(object emailVerified)
    {
        await using var host = await AlertaHost.StartAsync();

        var response = await host.GoogleLogin(host.Google.Token(emailVerified: emailVerified));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Tu correo de Google no está verificado. Verificalo en tu cuenta de Google y volvé a intentar.", await AlertaHost.Detail(response));
        Assert.Empty(host.Store.Cuentas);
        Assert.Empty(AlertaHost.SetCookies(response));
    }

    [Fact]
    public async Task The_issuer_without_scheme_is_also_accepted()
    {
        await using var host = await AlertaHost.StartAsync();
        var response = await host.GoogleLogin(host.Google.Token(issuer: "accounts.google.com"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task A_missing_token_is_a_bad_request()
    {
        await using var host = await AlertaHost.StartAsync();
        var response = await host.Client.PostAsJsonAsync("/api/auth/google", new { idToken = "" });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Falta el token de inicio de sesión de Google.", await AlertaHost.Detail(response));
        Assert.Empty(host.Store.Cuentas);
    }

    [Fact]
    public async Task Without_configured_client_ids_google_sign_in_is_unavailable()
    {
        await using var host = await AlertaHost.StartAsync(clientIds: "");
        var response = await host.GoogleLogin(host.Google.Token());
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("El inicio de sesión con Google no está disponible.", await AlertaHost.Detail(response));
        Assert.Equal(0, host.Google.JwksRequests);
        Assert.Empty(host.Store.Cuentas);
    }

    [Fact]
    public async Task When_google_keys_cannot_be_downloaded_the_api_answers_503()
    {
        await using var host = await AlertaHost.StartAsync();
        host.Google.Fail = true;
        var response = await host.GoogleLogin(host.Google.Token());
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("No pudimos contactar a Google para validar tu inicio de sesión. Volvé a intentar en unos minutos.", await AlertaHost.Detail(response));
        Assert.Empty(host.Store.Cuentas);
    }

    [Fact]
    public async Task Signing_in_again_finds_the_same_account_by_sub_and_refreshes_its_profile()
    {
        await using var host = await AlertaHost.StartAsync();
        var (_, first, _) = await host.SignInAsync();
        var (_, second, body) = await host.SignInAsync(email: "ana.nueva@example.com", name: "Ana P.");

        Assert.Equal(first, second);
        var stored = Assert.Single(host.Store.Cuentas.Values);
        Assert.Equal("ana.nueva@example.com", stored.Email);
        Assert.Equal("Ana P.", body.GetProperty("data").GetProperty("cuenta").GetProperty("nombre").GetString());
    }

    [Fact]
    public async Task A_suspended_account_gets_no_session()
    {
        await using var host = await AlertaHost.StartAsync();
        var cuenta = host.Store.Add("Beto", "beto@example.com", googleSub: "sub-beto", estado: EstadosCuenta.Suspendida);

        var response = await host.GoogleLogin(host.Google.Token(sub: "sub-beto", email: "beto@example.com"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("Tu cuenta de Alerta Cruceña está suspendida.", await AlertaHost.Detail(response));
        Assert.Empty(AlertaHost.SetCookies(response));
        Assert.Equal(cuenta, host.Store.Cuentas[cuenta.Id]);
    }

    [Fact]
    public async Task Google_keys_are_cached_and_refreshed_when_google_rotates_them()
    {
        await using var host = await AlertaHost.StartAsync();
        await host.SignInAsync();
        await host.SignInAsync(sub: "otra-persona", email: "otra@example.com");
        Assert.Equal(1, host.Google.JwksRequests);

        var rotated = RSA.Create(2048);
        host.Google.Published.Add(("kid-2", rotated));
        var response = await host.GoogleLogin(host.Google.Token(sub: "tercera", email: "tercera@example.com", signWith: rotated, kid: "kid-2"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, host.Google.JwksRequests);
    }

    [Fact]
    public async Task Account_tokens_and_water_module_tokens_do_not_cross()
    {
        await using var host = await AlertaHost.StartAsync();
        host.Local.Add(7, "operador", "clave-local", "Cortador");
        var (alertaToken, _, _) = await host.SignInAsync();
        var waterLogin = await host.Client.PostAsJsonAsync("/api/auth/login", new { login = "operador", password = "clave-local", rememberMe = false });
        var waterToken = (await waterLogin.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("accessToken").GetString();

        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Send(HttpMethod.Get, "/api/auth/session", bearer: alertaToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Send(HttpMethod.Get, "/api/cuentas/yo", bearer: waterToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Send(HttpMethod.Get, "/api/cuentas/yo", cookie: AlertaHost.CookieHeader(waterLogin))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Send(HttpMethod.Get, "/api/auth/session", bearer: waterToken)).StatusCode);
    }

    [Fact]
    public async Task Refresh_reissues_the_session_with_the_current_roles_and_logout_ends_it()
    {
        await using var host = await AlertaHost.StartAsync();
        var login = await host.GoogleLogin(host.Google.Token(), rememberMe: true);
        var cookies = AlertaHost.CookieHeader(login);
        var refreshToken = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("refreshToken").GetString();
        var id = Assert.Single(host.Store.Cuentas.Keys);
        await host.Store.SetRolesAsync(id, [RolesAlerta.Ciudadano, RolesAlerta.Validador], Guid.NewGuid(), DateTimeOffset.UtcNow, default);

        var viaBody = await host.Send(HttpMethod.Post, "/api/auth/alerta/refresh", json: new { refreshToken });
        Assert.Equal(HttpStatusCode.OK, viaBody.StatusCode);
        Assert.Equal(["Ciudadano", "Validador"], (await viaBody.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("cuenta").GetProperty("roles").EnumerateArray().Select(r => r.GetString()!).ToArray());

        var viaCookie = await host.Send(HttpMethod.Post, "/api/auth/alerta/refresh", cookie: cookies, origin: AlertaHost.WebOrigin);
        Assert.Equal(HttpStatusCode.OK, viaCookie.StatusCode);
        Assert.Contains(AlertaHost.SetCookies(viaCookie), c => c.StartsWith(JwtTokenService.AlertaAccessCookie + "=", StringComparison.Ordinal) && c.Contains("expires=", StringComparison.OrdinalIgnoreCase));

        var logout = await host.Send(HttpMethod.Post, "/api/auth/alerta/logout", cookie: cookies, origin: AlertaHost.WebOrigin);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Contains(AlertaHost.SetCookies(logout), c => c.StartsWith(JwtTokenService.AlertaAccessCookie + "=;", StringComparison.Ordinal));
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Send(HttpMethod.Post, "/api/auth/alerta/refresh", json: new { refreshToken })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Send(HttpMethod.Get, "/api/cuentas/yo", cookie: cookies)).StatusCode);
    }

    [Fact]
    public async Task A_water_refresh_token_is_not_accepted_by_the_account_refresh()
    {
        await using var host = await AlertaHost.StartAsync();
        host.Local.Add(7, "operador", "clave-local", "Cortador");
        var waterLogin = await host.Client.PostAsJsonAsync("/api/auth/login", new { login = "operador", password = "clave-local", rememberMe = false });
        var refreshToken = (await waterLogin.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("refreshToken").GetString();
        var response = await host.Send(HttpMethod.Post, "/api/auth/alerta/refresh", json: new { refreshToken });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
