using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// D30 ("El equipo entra al panel con Google o con su cuenta local"): an administrator links a local (water-module)
/// user to a team account, or creates a team account for a local user without Google; the role audit history.
/// </summary>
public sealed class AdminCuentaLocalTests
{
    private const string NotLinked = "Tu cuenta local todavía no está vinculada a Alerta Cruceña. Ingresá con Google y vinculala desde tu cuenta, o pedile a una persona administradora que la vincule.";

    private static string[] Roles(JsonElement cuenta) => cuenta.GetProperty("roles").EnumerateArray().Select(r => r.GetString()!).ToArray();

    private static async Task<JsonElement> Data(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");

    private static Task<HttpResponseMessage> LocalSignIn(AlertaHost host, string login, string password) =>
        host.Client.PostAsJsonAsync("/api/auth/alerta/local", new { login, password, rememberMe = false });

    // ---- Panel con la cuenta local ----

    [Fact]
    public async Task An_unlinked_local_account_gets_a_clear_message_and_no_session()
    {
        await using var host = await AlertaHost.StartAsync();
        host.Local.Add(30, "marta", "clave-marta", "Cortador");

        var response = await LocalSignIn(host, "marta", "clave-marta");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(NotLinked, await AlertaHost.Detail(response));
        Assert.Empty(AlertaHost.SetCookies(response));
        Assert.Empty(host.Store.Cuentas);
    }

    [Fact]
    public async Task An_administrator_links_a_local_user_to_a_team_account_and_it_enters_the_panel_with_the_same_roles()
    {
        await using var host = await AlertaHost.StartAsync();
        host.Local.Add(30, "marta", "clave-marta", "Cortador");
        var admin = host.Store.Add("Ilse", "ilse@example.com", roles: [RolesAlerta.Ciudadano, RolesAlerta.Administrador]);
        var marta = host.Store.Add("Marta", "marta@example.com", roles: [RolesAlerta.Ciudadano, RolesAlerta.Cuadrilla]);
        var token = await host.SignInAs(admin);

        var link = await host.Send(HttpMethod.Put, $"/api/admin/cuentas/{marta.Id}/usuario-local", bearer: token, json: new { login = "marta" });

        Assert.Equal(HttpStatusCode.OK, link.StatusCode);
        var linked = (await Data(link)).GetProperty("cuenta");
        Assert.True(linked.GetProperty("vinculadaLocal").GetBoolean());
        Assert.Equal(30, host.Store.Cuentas[marta.Id].IdUsuarioLocal);

        var local = await LocalSignIn(host, "marta", "clave-marta");
        Assert.Equal(HttpStatusCode.OK, local.StatusCode);
        var cuenta = (await Data(local)).GetProperty("cuenta");
        Assert.Equal(marta.Id.ToString(), cuenta.GetProperty("id").GetString());
        Assert.Equal(["Ciudadano", "Cuadrilla"], Roles(cuenta));
        Assert.Contains(AlertaHost.SetCookies(local), c => c.StartsWith(JwtTokenService.AlertaAccessCookie + "=", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_administrator_creates_a_team_account_for_a_local_user_without_google()
    {
        await using var host = await AlertaHost.StartAsync();
        host.Local.Add(31, "pedro", "clave-pedro", "Reconexion");
        var admin = host.Store.Add("Ilse", "ilse@example.com", roles: [RolesAlerta.Administrador]);
        var token = await host.SignInAs(admin);

        var created = await host.Send(HttpMethod.Post, "/api/admin/cuentas/local", bearer: token, json: new { login = "pedro", roles = new[] { "cuadrilla" } });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var cuenta = (await Data(created)).GetProperty("cuenta");
        Assert.Equal(["Cuadrilla"], Roles(cuenta));
        Assert.True(cuenta.GetProperty("vinculadaLocal").GetBoolean());
        Assert.Equal(JsonValueKind.Null, cuenta.GetProperty("email").ValueKind);
        Assert.Equal("Persona pedro", cuenta.GetProperty("nombre").GetString());
        var id = Guid.Parse(cuenta.GetProperty("id").GetString()!);
        var stored = host.Store.Cuentas[id];
        Assert.Null(stored.GoogleSub);
        Assert.Equal(31, stored.IdUsuarioLocal);
        var cambio = Assert.Single(host.Store.HistorialDe(id));
        Assert.Equal((RolesAlerta.Cuadrilla, AccionesRol.Asignado, admin.Id.ToString()), (cambio.Rol, cambio.Accion, cambio.AsignadoPor));

        var local = await LocalSignIn(host, "pedro", "clave-pedro");
        Assert.Equal(HttpStatusCode.OK, local.StatusCode);
        Assert.Equal(["Cuadrilla"], Roles((await Data(local)).GetProperty("cuenta")));

        // The water module still sees its own roles.
        var water = await host.Client.PostAsJsonAsync("/api/auth/login", new { login = "pedro", password = "clave-pedro", rememberMe = false });
        Assert.Equal(HttpStatusCode.OK, water.StatusCode);
        Assert.Equal(["Reconexion"], (await Data(water)).GetProperty("user").GetProperty("roles").EnumerateArray().Select(r => r.GetString()!).ToArray());
    }

    [Theory]
    [InlineData("Ciudadano")]
    [InlineData("Ciudadano,Validador")]
    public async Task Only_an_administrator_links_or_creates_local_team_accounts(string rolesDelLlamador)
    {
        await using var host = await AlertaHost.StartAsync();
        host.Local.Add(30, "marta", "clave-marta");
        var caller = host.Store.Add("Persona", "persona@example.com", roles: rolesDelLlamador.Split(','));
        var marta = host.Store.Add("Marta", "marta@example.com", roles: [RolesAlerta.Cuadrilla]);
        var token = await host.SignInAs(caller);

        var link = await host.Send(HttpMethod.Put, $"/api/admin/cuentas/{marta.Id}/usuario-local", bearer: token, json: new { login = "marta" });
        var create = await host.Send(HttpMethod.Post, "/api/admin/cuentas/local", bearer: token, json: new { login = "marta", roles = new[] { "Cuadrilla" } });
        var anonymous = await host.Send(HttpMethod.Post, "/api/admin/cuentas/local", json: new { login = "marta", roles = new[] { "Cuadrilla" } });

        Assert.Equal(HttpStatusCode.Forbidden, link.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Null(host.Store.Cuentas[marta.Id].IdUsuarioLocal);
        Assert.Equal(2, host.Store.Cuentas.Count);
    }

    public static TheoryData<string, int, string> InvalidLinks => new()
    {
        { "nadie", 404, "No existe un usuario local activo con ese nombre." },
        { "", 400, "Indicá el usuario local." },
        { "luis", 409, "Esa cuenta local ya está vinculada a otra cuenta de Alerta Cruceña." },
    };

    [Theory]
    [MemberData(nameof(InvalidLinks))]
    public async Task Invalid_links_change_nothing(string login, int status, string detail)
    {
        await using var host = await AlertaHost.StartAsync();
        host.Local.Add(21, "luis", "clave-luis");
        host.Store.Add("Luis", "luis@example.com", idUsuarioLocal: 21, roles: [RolesAlerta.Validador]);
        var admin = host.Store.Add("Ilse", "ilse@example.com", roles: [RolesAlerta.Administrador]);
        var marta = host.Store.Add("Marta", "marta@example.com", roles: [RolesAlerta.Cuadrilla]);
        var token = await host.SignInAs(admin);

        var link = await host.Send(HttpMethod.Put, $"/api/admin/cuentas/{marta.Id}/usuario-local", bearer: token, json: new { login });
        var create = await host.Send(HttpMethod.Post, "/api/admin/cuentas/local", bearer: token, json: new { login, roles = new[] { "Cuadrilla" } });

        Assert.Equal(status, (int)link.StatusCode);
        Assert.Equal(detail, await AlertaHost.Detail(link));
        Assert.Equal(status, (int)create.StatusCode);
        Assert.Equal(detail, await AlertaHost.Detail(create));
        Assert.Null(host.Store.Cuentas[marta.Id].IdUsuarioLocal);
        Assert.Equal(3, host.Store.Cuentas.Count);
    }

    [Fact]
    public async Task Linking_requires_an_existing_team_account()
    {
        await using var host = await AlertaHost.StartAsync();
        host.Local.Add(30, "marta", "clave-marta");
        var admin = host.Store.Add("Ilse", "ilse@example.com", roles: [RolesAlerta.Administrador]);
        var citizen = host.Store.Add("Carla", "carla@example.com");
        var otherLinked = host.Store.Add("Otra", "otra@example.com", idUsuarioLocal: 99, roles: [RolesAlerta.Validador]);
        var token = await host.SignInAs(admin);

        var missing = await host.Send(HttpMethod.Put, $"/api/admin/cuentas/{Guid.NewGuid()}/usuario-local", bearer: token, json: new { login = "marta" });
        var notTeam = await host.Send(HttpMethod.Put, $"/api/admin/cuentas/{citizen.Id}/usuario-local", bearer: token, json: new { login = "marta" });
        var alreadyLinked = await host.Send(HttpMethod.Put, $"/api/admin/cuentas/{otherLinked.Id}/usuario-local", bearer: token, json: new { login = "marta" });

        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("La cuenta no existe.", await AlertaHost.Detail(missing));
        Assert.Equal(HttpStatusCode.Conflict, notTeam.StatusCode);
        Assert.Equal("La cuenta no tiene un rol del equipo. Asignale un rol del equipo antes de vincular su cuenta local.", await AlertaHost.Detail(notTeam));
        Assert.Equal(HttpStatusCode.Conflict, alreadyLinked.StatusCode);
        Assert.Equal("La cuenta ya está vinculada a otra cuenta local.", await AlertaHost.Detail(alreadyLinked));
        Assert.Null(host.Store.Cuentas[citizen.Id].IdUsuarioLocal);
        Assert.Equal(99, host.Store.Cuentas[otherLinked.Id].IdUsuarioLocal);
    }

    public static TheoryData<object, string> InvalidCreations => new()
    {
        { new { login = "pedro", roles = new[] { "Ciudadano" } }, "Una cuenta local del equipo necesita un rol del equipo: Validador, Cuadrilla o Administrador." },
        { new { login = "pedro" }, "Indicá al menos un rol." },
        { new { login = "pedro", roles = new[] { "Jefe" } }, "Rol no válido: Jefe. Roles permitidos: Ciudadano, Validador, Cuadrilla, Administrador." },
    };

    [Theory]
    [MemberData(nameof(InvalidCreations))]
    public async Task Creating_a_local_team_account_requires_a_valid_team_role(object body, string detail)
    {
        await using var host = await AlertaHost.StartAsync();
        host.Local.Add(31, "pedro", "clave-pedro");
        var admin = host.Store.Add("Ilse", "ilse@example.com", roles: [RolesAlerta.Administrador]);
        var token = await host.SignInAs(admin);

        var response = await host.Send(HttpMethod.Post, "/api/admin/cuentas/local", bearer: token, json: body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(detail, await AlertaHost.Detail(response));
        Assert.Single(host.Store.Cuentas);
        Assert.Equal(HttpStatusCode.Forbidden, (await LocalSignIn(host, "pedro", "clave-pedro")).StatusCode);
    }

    // ---- Historial de roles ----

    [Fact]
    public async Task Every_role_change_is_in_the_history_with_who_made_it()
    {
        await using var host = await AlertaHost.StartAsync();
        var admin = host.Store.Add("Ilse", "ilse@example.com", roles: [RolesAlerta.Administrador]);
        var token = await host.SignInAs(admin);
        var (carlaToken, carla, _) = await host.SignInAsync(sub: "sub-carla", email: "carla@example.com", name: "Carla");

        await host.Send(HttpMethod.Put, $"/api/admin/cuentas/{carla}/roles", bearer: token, json: new { roles = new[] { "Ciudadano", "Validador" } });
        await host.Send(HttpMethod.Put, $"/api/admin/cuentas/{carla}/roles", bearer: token, json: new { roles = new[] { "Validador", "Cuadrilla" } });

        var response = await host.Send(HttpMethod.Get, $"/api/admin/cuentas/{carla}/historial-roles", bearer: token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = (await Data(response)).GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(
            new[]
            {
                ("Ciudadano", "Asignado", "sistema"),
                ("Validador", "Asignado", admin.Id.ToString()),
                ("Ciudadano", "Retirado", admin.Id.ToString()),
                ("Cuadrilla", "Asignado", admin.Id.ToString()),
            },
            items.Select(i => (i.GetProperty("rol").GetString()!, i.GetProperty("accion").GetString()!, i.GetProperty("asignadoPor").GetString()!)).ToArray());
        Assert.All(items, i => Assert.True(i.GetProperty("fecha").GetDateTimeOffset() > DateTimeOffset.UtcNow.AddMinutes(-5)));

        // Deleting the account withdraws its roles; the history keeps it.
        Assert.Equal(HttpStatusCode.NoContent, (await host.Send(HttpMethod.Delete, "/api/cuentas/yo", bearer: carlaToken)).StatusCode);
        var after = (await Data(await host.Send(HttpMethod.Get, $"/api/admin/cuentas/{carla}/historial-roles", bearer: token))).GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(6, after.Length);
        Assert.Equal([("Validador", "Retirado", "sistema"), ("Cuadrilla", "Retirado", "sistema")],
            after[4..].Select(i => (i.GetProperty("rol").GetString()!, i.GetProperty("accion").GetString()!, i.GetProperty("asignadoPor").GetString()!)).OrderByDescending(t => t.Item1).ToArray());
    }

    [Fact]
    public async Task The_history_is_for_administrators_and_a_missing_account_is_not_found()
    {
        await using var host = await AlertaHost.StartAsync();
        var admin = host.Store.Add("Ilse", "ilse@example.com", roles: [RolesAlerta.Administrador]);
        var validador = host.Store.Add("Val", "val@example.com", roles: [RolesAlerta.Validador]);

        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Send(HttpMethod.Get, $"/api/admin/cuentas/{validador.Id}/historial-roles")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Send(HttpMethod.Get, $"/api/admin/cuentas/{validador.Id}/historial-roles", bearer: await host.SignInAs(validador))).StatusCode);
        var missing = await host.Send(HttpMethod.Get, $"/api/admin/cuentas/{Guid.NewGuid()}/historial-roles", bearer: await host.SignInAs(admin));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("La cuenta no existe.", await AlertaHost.Detail(missing));
    }
}
