using System.Net;
using System.Net.Http.Json;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// <c>POST /api/auth/alerta/logout</c> with an optional push device (T12c, L30): the device of the session's account is
/// deactivated; a device of another account is ignored and the answer says nothing about it.
/// </summary>
public sealed class LogoutDispositivoTests
{
    private static Task<HttpResponseMessage> Logout(NotificacionesHost host, string? bearer, object? body) =>
        host.Host.Send(HttpMethod.Post, "/api/auth/alerta/logout", bearer, body);

    private static bool Activo(NotificacionesHost host, Guid id) => host.Datos.DispositivosSnapshot().Single(d => d.IdDispositivo == id).Activo;

    [Fact]
    public async Task Logging_out_with_the_own_device_deactivates_it_and_revokes_the_session()
    {
        await using var host = await NotificacionesHost.StartAsync();
        var (ana, _) = await host.Incidentes.Ciudadano();
        var (bob, _) = await host.Incidentes.Ciudadano();
        var deAna = await host.RegistrarDispositivoOk(ana, "token-ana");
        var otroDeAna = await host.RegistrarDispositivoOk(ana, "token-ana-tablet");
        var deBob = await host.RegistrarDispositivoOk(bob, "token-bob");

        var response = await Logout(host, ana, new { idDispositivo = deAna });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("", await response.Content.ReadAsStringAsync());
        Assert.False(Activo(host, deAna));
        Assert.True(Activo(host, otroDeAna));
        Assert.True(Activo(host, deBob));
        Assert.Equal(3, host.Datos.DispositivosSnapshot().Length); // deactivated, not deleted
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Host.Send(HttpMethod.Get, "/api/cuentas/yo", ana)).StatusCode);
        // Registering the token again (next sign-in) reactivates it, as before.
        var (anaOtraVez, _) = await host.Incidentes.Ciudadano();
        Assert.Equal(deAna, await host.RegistrarDispositivoOk(anaOtraVez, "token-ana"));
        Assert.True(Activo(host, deAna));
    }

    [Fact]
    public async Task A_device_of_another_account_is_ignored_and_the_answer_is_the_same()
    {
        await using var host = await NotificacionesHost.StartAsync();
        var (ana, _) = await host.Incidentes.Ciudadano();
        var (bob, _) = await host.Incidentes.Ciudadano();
        var deBob = await host.RegistrarDispositivoOk(bob, "token-bob");

        var ajeno = await Logout(host, ana, new { idDispositivo = deBob });

        Assert.Equal(HttpStatusCode.NoContent, ajeno.StatusCode);
        Assert.Equal("", await ajeno.Content.ReadAsStringAsync());
        Assert.True(Activo(host, deBob));
        Assert.Equal(deBob, host.Datos.DispositivosSnapshot().Single().IdDispositivo);
        Assert.Equal(HttpStatusCode.OK, (await host.Host.Send(HttpMethod.Get, "/api/cuentas/yo", bob)).StatusCode);
    }

    [Fact]
    public async Task Without_a_valid_session_the_device_is_not_touched()
    {
        await using var host = await NotificacionesHost.StartAsync();
        var (ana, _) = await host.Incidentes.Ciudadano();
        var deAna = await host.RegistrarDispositivoOk(ana, "token-ana");
        Assert.Equal(HttpStatusCode.NoContent, (await Logout(host, ana, null)).StatusCode);

        // The session is already revoked: replaying its token cannot deactivate anything.
        var repetido = await Logout(host, ana, new { idDispositivo = deAna });
        var anonimo = await Logout(host, null, new { idDispositivo = deAna });
        var invalido = await Logout(host, "no-es-un-token", new { idDispositivo = deAna });

        Assert.All(new[] { repetido, anonimo, invalido }, r => Assert.Equal(HttpStatusCode.NoContent, r.StatusCode));
        Assert.True(Activo(host, deAna));
    }

    [Fact]
    public async Task The_refresh_token_in_the_body_still_ends_the_session_and_carries_the_device()
    {
        await using var host = await NotificacionesHost.StartAsync();
        var login = await host.Host.GoogleLogin(host.Host.Google.Token(sub: "sub-ana", email: "ana@example.com", name: "Ana"));
        var data = (await login.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("data");
        var (access, refresh) = (data.GetProperty("accessToken").GetString()!, data.GetProperty("refreshToken").GetString()!);
        var deAna = await host.RegistrarDispositivoOk(access, "token-ana");

        var response = await Logout(host, null, new { refreshToken = refresh, idDispositivo = deAna });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.False(Activo(host, deAna));
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Host.Send(HttpMethod.Get, "/api/cuentas/yo", access)).StatusCode);
    }

    [Theory]
    [InlineData("{\"idDispositivo\":\"no-es-un-guid\"}")]
    [InlineData("{\"idDispositivo\":42}")]
    [InlineData("{}")]
    public async Task A_missing_or_malformed_device_id_keeps_the_previous_logout(string json)
    {
        await using var host = await NotificacionesHost.StartAsync();
        var (ana, _) = await host.Incidentes.Ciudadano();
        var deAna = await host.RegistrarDispositivoOk(ana, "token-ana");
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/alerta/logout") { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", ana);

        var response = await host.Host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.True(Activo(host, deAna));
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Host.Send(HttpMethod.Get, "/api/cuentas/yo", ana)).StatusCode);
    }
}
