using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>V10/V31: the water-module login keeps its contract after Alerta Cruceña accounts were added.</summary>
public sealed class LocalLoginRegressionTests
{
    [Fact]
    public async Task Local_login_returns_the_same_envelope_cookies_and_session()
    {
        await using var host = await AlertaHost.StartAsync();
        host.Local.Add(7, "operador", "clave-local", "Cortador", "Reconexion");
        // A linked Alerta account must not change what the water module sees.
        host.Store.Add("Operador", "operador@example.com", idUsuarioLocal: 7, roles: [RolesAlerta.Ciudadano, RolesAlerta.Administrador]);

        var response = await host.Client.PostAsJsonAsync("/api/auth/login", new { login = "operador", password = "clave-local", rememberMe = true });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(["data", "meta"], body.EnumerateObject().Select(p => p.Name).ToArray());
        var data = body.GetProperty("data");
        Assert.Equal(["user", "accessToken", "refreshToken", "expiresAt"], data.EnumerateObject().Select(p => p.Name).ToArray());
        var user = data.GetProperty("user");
        Assert.Equal(["id", "login", "name", "roles"], user.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal(7, user.GetProperty("id").GetInt32());
        Assert.Equal("operador", user.GetProperty("login").GetString());
        Assert.Equal("Persona operador", user.GetProperty("name").GetString());
        Assert.Equal(["Cortador", "Reconexion"], user.GetProperty("roles").EnumerateArray().Select(r => r.GetString()!).ToArray());

        var cookies = AlertaHost.SetCookies(response);
        Assert.Equal(2, cookies.Length);
        Assert.Contains(cookies, c => c.StartsWith(JwtTokenService.AccessCookie + "=", StringComparison.Ordinal));
        Assert.Contains(cookies, c => c.StartsWith(JwtTokenService.RefreshCookie + "=", StringComparison.Ordinal));

        var session = await host.Send(HttpMethod.Get, "/api/auth/session", cookie: AlertaHost.CookieHeader(response));
        Assert.Equal(HttpStatusCode.OK, session.StatusCode);
        Assert.Equal(7, (await session.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("user").GetProperty("id").GetInt32());

        var bearer = await host.Send(HttpMethod.Get, "/api/auth/me", bearer: data.GetProperty("accessToken").GetString());
        Assert.Equal(HttpStatusCode.OK, bearer.StatusCode);

        var refresh = await host.Send(HttpMethod.Post, "/api/auth/refresh", cookie: AlertaHost.CookieHeader(response), origin: AlertaHost.WebOrigin);
        Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);

        var logout = await host.Send(HttpMethod.Post, "/api/auth/logout", cookie: AlertaHost.CookieHeader(response), origin: AlertaHost.WebOrigin);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Send(HttpMethod.Get, "/api/auth/session", cookie: AlertaHost.CookieHeader(response))).StatusCode);
    }

    [Theory]
    [InlineData("operador", "mala", "Usuario o contraseña incorrectos, o la cuenta se encuentra inactiva.")]
    [InlineData("nadie", "clave-local", "Usuario o contraseña incorrectos, o la cuenta se encuentra inactiva.")]
    [InlineData("", "clave-local", "Debe ingresar su usuario y contraseña.")]
    [InlineData("operador", "", "Debe ingresar su usuario y contraseña.")]
    public async Task Local_login_failures_keep_their_messages(string login, string password, string detail)
    {
        await using var host = await AlertaHost.StartAsync();
        host.Local.Add(7, "operador", "clave-local", "Cortador");

        var response = await host.Client.PostAsJsonAsync("/api/auth/login", new { login, password, rememberMe = false });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Error de autenticación", problem.GetProperty("title").GetString());
        Assert.Equal(detail, problem.GetProperty("detail").GetString());
        Assert.Empty(AlertaHost.SetCookies(response));
    }

    [Fact]
    public async Task Local_login_reports_an_unavailable_user_store_as_503()
    {
        await using var host = await AlertaHost.StartAsync();
        host.Local.Unavailable = true;
        var response = await host.Client.PostAsJsonAsync("/api/auth/login", new { login = "operador", password = "clave-local", rememberMe = false });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("Authentication service unavailable.", await AlertaHost.Detail(response));
    }
}
