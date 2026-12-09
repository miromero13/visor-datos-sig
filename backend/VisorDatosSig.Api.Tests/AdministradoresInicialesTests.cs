using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// First administrator from configuration (T10b): <c>AlertaCrucena__AdministradoresIniciales</c> lists verified Google
/// emails that get the role Administrador at sign-in, recorded as assigned by "configuracion".
/// </summary>
public sealed class AdministradoresInicialesTests
{
    private const string Key = "AlertaCrucena:AdministradoresIniciales";

    private static string[] Roles(JsonElement cuenta) => cuenta.GetProperty("roles").EnumerateArray().Select(r => r.GetString()!).ToArray();

    private static Task<AlertaHost> Host(string? lista) => AlertaHost.StartAsync(configuration => configuration[Key] = lista);

    [Fact]
    public async Task A_listed_verified_email_gets_administrator_at_its_first_sign_in_recorded_as_configuration()
    {
        await using var host = await Host(" Otra@Example.com , ILSE@example.com ");

        var response = await host.GoogleLogin(host.Google.Token(sub: "sub-ilse", email: "ilse@example.com", name: "Ilse"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.Equal(["Ciudadano", "Administrador"], Roles(data.GetProperty("cuenta")));
        var stored = Assert.Single(host.Store.Cuentas.Values);
        Assert.Equal(["Ciudadano", "Administrador"], stored.Roles);
        Assert.Null(host.Store.Asignaciones[(stored.Id, RolesAlerta.Administrador)].AsignadoPor);
        Assert.Equal(
            [(RolesAlerta.Ciudadano, AccionesRol.Asignado, OrigenesRol.Sistema), (RolesAlerta.Administrador, AccionesRol.Asignado, "configuracion")],
            host.Store.HistorialDe(stored.Id).Select(h => (h.Rol, h.Accion, h.AsignadoPor)).ToArray());

        // The session already carries the role: the admin endpoints answer.
        var list = await host.Send(HttpMethod.Get, "/api/admin/cuentas", bearer: data.GetProperty("accessToken").GetString());
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
    }

    [Fact]
    public async Task An_existing_citizen_account_gets_administrator_once_when_its_email_is_listed()
    {
        await using var host = await Host("carla@example.com");
        var carla = host.Store.Add("Carla", "carla@example.com", googleSub: "sub-carla");

        await host.SignInAsync(sub: "sub-carla", email: "carla@example.com", name: "Carla");
        await host.SignInAsync(sub: "sub-carla", email: "carla@example.com", name: "Carla");

        Assert.Equal(["Ciudadano", "Administrador"], host.Store.Cuentas[carla.Id].Roles);
        var cambio = Assert.Single(host.Store.HistorialDe(carla.Id));
        Assert.Equal((RolesAlerta.Administrador, AccionesRol.Asignado, OrigenesRol.Configuracion), (cambio.Rol, cambio.Accion, cambio.AsignadoPor));
    }

    [Theory]
    [InlineData(false)]
    [InlineData("false")]
    public async Task An_unverified_email_never_gets_administrator(object emailVerified)
    {
        await using var host = await Host("ilse@example.com");

        var response = await host.GoogleLogin(host.Google.Token(sub: "sub-ilse", email: "ilse@example.com", emailVerified: emailVerified));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(host.Store.Cuentas);
        Assert.Empty(host.Store.Historial);
        Assert.Empty(AlertaHost.SetCookies(response));
    }

    [Fact]
    public void The_list_never_includes_an_unverified_identity_and_ignores_case_and_blanks()
    {
        var options = AdministradoresIniciales.From(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [Key] = " ilse@example.com ,, " }).Build());

        Assert.True(options.Incluye(new GoogleIdentity("s", "ILSE@example.com", true, null)));
        Assert.False(options.Incluye(new GoogleIdentity("s", "ilse@example.com", false, null)));
        Assert.False(options.Incluye(new GoogleIdentity("s", "", true, null)));
        Assert.False(options.Incluye(new GoogleIdentity("s", "otra@example.com", true, null)));
        Assert.Equal(["ilse@example.com"], options.Emails.ToArray());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("otra@example.com")]
    public async Task Without_the_setting_or_with_an_unlisted_email_the_account_stays_a_citizen(string? lista)
    {
        await using var host = await Host(lista);

        var (_, id, body) = await host.SignInAsync();

        Assert.Equal(["Ciudadano"], Roles(body.GetProperty("data").GetProperty("cuenta")));
        Assert.Equal(["Ciudadano"], host.Store.Cuentas[id].Roles);
        Assert.DoesNotContain(host.Store.HistorialDe(id), h => h.Rol == RolesAlerta.Administrador);
    }

    [Fact]
    public async Task Removing_an_email_from_the_list_does_not_revoke_the_role()
    {
        // The account became administrator by configuration; the setting no longer lists it.
        await using var host = await Host("");
        var ilse = host.Store.Add("Ilse", "ilse@example.com", googleSub: "sub-ilse", roles: [RolesAlerta.Ciudadano, RolesAlerta.Administrador]);

        var (_, id, body) = await host.SignInAsync(sub: "sub-ilse", email: "ilse@example.com", name: "Ilse");

        Assert.Equal(ilse.Id, id);
        Assert.Equal(["Ciudadano", "Administrador"], Roles(body.GetProperty("data").GetProperty("cuenta")));
        Assert.Empty(host.Store.HistorialDe(id));
    }

    [Fact]
    public async Task A_suspended_listed_account_gets_no_session_and_no_role()
    {
        await using var host = await Host("ilse@example.com");
        var ilse = host.Store.Add("Ilse", "ilse@example.com", googleSub: "sub-ilse", estado: EstadosCuenta.Suspendida);

        var response = await host.GoogleLogin(host.Google.Token(sub: "sub-ilse", email: "ilse@example.com"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(["Ciudadano"], host.Store.Cuentas[ilse.Id].Roles);
        Assert.Empty(host.Store.HistorialDe(ilse.Id));
    }
}
