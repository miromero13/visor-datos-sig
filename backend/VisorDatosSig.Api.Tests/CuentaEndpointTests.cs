using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>Roles, administration, team linking (D30, V31), account deletion (V21) and per-account limits.</summary>
public sealed class CuentaEndpointTests
{
    private static string[] Roles(JsonElement cuenta) => cuenta.GetProperty("roles").EnumerateArray().Select(r => r.GetString()!).ToArray();

    private static async Task<JsonElement> Data(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");

    // ---- Administración: solo un administrador asigna roles ----

    [Fact]
    public async Task Anonymous_callers_cannot_reach_account_endpoints()
    {
        await using var host = await AlertaHost.StartAsync();
        var target = host.Store.Add("Carla", "carla@example.com");
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Send(HttpMethod.Get, "/api/cuentas/yo")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Send(HttpMethod.Delete, "/api/cuentas/yo")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Send(HttpMethod.Get, "/api/admin/cuentas")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Send(HttpMethod.Put, $"/api/admin/cuentas/{target.Id}/roles", json: new { roles = new[] { "Administrador" } })).StatusCode);
        Assert.Equal(["Ciudadano"], host.Store.Cuentas[target.Id].Roles);
    }

    [Theory]
    [InlineData("Ciudadano")]
    [InlineData("Ciudadano,Validador")]
    [InlineData("Ciudadano,Cuadrilla")]
    public async Task Only_an_administrator_lists_accounts_and_assigns_roles(string rolesDelLlamador)
    {
        var callerRoles = rolesDelLlamador.Split(',');
        await using var host = await AlertaHost.StartAsync();
        var caller = host.Store.Add("Persona", "persona@example.com", roles: callerRoles);
        var target = host.Store.Add("Carla", "carla@example.com");
        var token = await host.SignInAs(caller);

        var list = await host.Send(HttpMethod.Get, "/api/admin/cuentas", bearer: token);
        var assign = await host.Send(HttpMethod.Put, $"/api/admin/cuentas/{target.Id}/roles", bearer: token, json: new { roles = new[] { "Ciudadano", "Administrador" } });
        var self = await host.Send(HttpMethod.Put, $"/api/admin/cuentas/{caller.Id}/roles", bearer: token, json: new { roles = new[] { "Administrador" } });

        Assert.Equal(HttpStatusCode.Forbidden, list.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, assign.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, self.StatusCode);
        Assert.Equal(["Ciudadano"], host.Store.Cuentas[target.Id].Roles);
        Assert.Equal(callerRoles, host.Store.Cuentas[caller.Id].Roles);
    }

    [Fact]
    public async Task An_administrator_assigns_roles_and_the_assigner_is_recorded()
    {
        await using var host = await AlertaHost.StartAsync();
        var admin = host.Store.Add("Ilse", "ilse@example.com", roles: [RolesAlerta.Ciudadano, RolesAlerta.Administrador]);
        var target = host.Store.Add("Carla", "carla@example.com");
        var token = await host.SignInAs(admin);

        var response = await host.Send(HttpMethod.Put, $"/api/admin/cuentas/{target.Id}/roles", bearer: token, json: new { roles = new[] { "validador", "Ciudadano", "Cuadrilla" } });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var cuenta = (await Data(response)).GetProperty("cuenta");
        Assert.Equal(["Ciudadano", "Validador", "Cuadrilla"], Roles(cuenta));
        Assert.Equal(["Ciudadano", "Validador", "Cuadrilla"], host.Store.Cuentas[target.Id].Roles);
        Assert.Equal(admin.Id, host.Store.Asignaciones[(target.Id, "Validador")].AsignadoPor);
        Assert.Equal(admin.Id, host.Store.Asignaciones[(target.Id, "Cuadrilla")].AsignadoPor);
        Assert.Null(host.Store.Asignaciones[(target.Id, "Ciudadano")].AsignadoPor);

        // The new role reaches the person at their next sign-in.
        var targetToken = await host.SignInAs(host.Store.Cuentas[target.Id]);
        var me = await host.Send(HttpMethod.Get, "/api/cuentas/yo", bearer: targetToken);
        Assert.Equal(["Ciudadano", "Validador", "Cuadrilla"], Roles((await Data(me)).GetProperty("cuenta")));
    }

    public static TheoryData<object, int, string> InvalidRoleRequests => new()
    {
        { new { roles = new[] { "Ciudadano", "Superusuario" } }, 400, "Rol no válido: Superusuario. Roles permitidos: Ciudadano, Validador, Cuadrilla, Administrador." },
        { new { roles = Array.Empty<string>() }, 400, "Indicá al menos un rol." },
        { new { }, 400, "Indicá al menos un rol." },
    };

    [Theory]
    [MemberData(nameof(InvalidRoleRequests))]
    public async Task Invalid_role_requests_change_nothing(object body, int status, string detail)
    {
        await using var host = await AlertaHost.StartAsync();
        var admin = host.Store.Add("Ilse", "ilse@example.com", roles: [RolesAlerta.Administrador]);
        var target = host.Store.Add("Carla", "carla@example.com");
        var token = await host.SignInAs(admin);

        var response = await host.Send(HttpMethod.Put, $"/api/admin/cuentas/{target.Id}/roles", bearer: token, json: body);

        Assert.Equal(status, (int)response.StatusCode);
        Assert.Equal(detail, await AlertaHost.Detail(response));
        Assert.Equal(["Ciudadano"], host.Store.Cuentas[target.Id].Roles);
    }

    [Fact]
    public async Task Roles_of_a_missing_or_deleted_account_are_not_found()
    {
        await using var host = await AlertaHost.StartAsync();
        var admin = host.Store.Add("Ilse", "ilse@example.com", roles: [RolesAlerta.Administrador]);
        var deleted = host.Store.Add("Borrada", "borrada@example.com");
        await host.Store.MarcarEliminadaAsync(deleted.Id, DateTimeOffset.UtcNow, default);
        var token = await host.SignInAs(admin);

        foreach (var id in new[] { Guid.NewGuid(), deleted.Id })
        {
            var response = await host.Send(HttpMethod.Put, $"/api/admin/cuentas/{id}/roles", bearer: token, json: new { roles = new[] { "Validador" } });
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("La cuenta no existe.", await AlertaHost.Detail(response));
        }
        Assert.Empty(host.Store.Cuentas[deleted.Id].Roles);
    }

    [Fact]
    public async Task An_administrator_cannot_remove_their_own_administrator_role()
    {
        await using var host = await AlertaHost.StartAsync();
        var admin = host.Store.Add("Ilse", "ilse@example.com", roles: [RolesAlerta.Ciudadano, RolesAlerta.Administrador]);
        var token = await host.SignInAs(admin);

        var response = await host.Send(HttpMethod.Put, $"/api/admin/cuentas/{admin.Id}/roles", bearer: token, json: new { roles = new[] { "Ciudadano" } });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("No podés quitarte el rol Administrador. Pedíselo a otra persona administradora.", await AlertaHost.Detail(response));
        Assert.Equal(["Ciudadano", "Administrador"], host.Store.Cuentas[admin.Id].Roles);
    }

    [Fact]
    public async Task The_account_list_shows_roles_without_deleted_accounts_and_filters_by_text()
    {
        await using var host = await AlertaHost.StartAsync();
        var admin = host.Store.Add("Ilse", "ilse@example.com", roles: [RolesAlerta.Administrador]);
        host.Store.Add("Carla", "carla@example.com", roles: [RolesAlerta.Ciudadano, RolesAlerta.Validador]);
        var deleted = host.Store.Add("Borrada", "borrada@example.com");
        await host.Store.MarcarEliminadaAsync(deleted.Id, DateTimeOffset.UtcNow, default);
        var token = await host.SignInAs(admin);

        var all = await Data(await host.Send(HttpMethod.Get, "/api/admin/cuentas", bearer: token));
        Assert.Equal(2, all.GetProperty("total").GetInt32());
        Assert.DoesNotContain(all.GetProperty("items").EnumerateArray(), i => i.GetProperty("id").GetString() == deleted.Id.ToString());

        var filtered = await Data(await host.Send(HttpMethod.Get, "/api/admin/cuentas?q=carla&page=1&pageSize=10", bearer: token));
        var item = Assert.Single(filtered.GetProperty("items").EnumerateArray());
        Assert.Equal("carla@example.com", item.GetProperty("email").GetString());
        Assert.Equal(["Ciudadano", "Validador"], Roles(item));
        Assert.Equal("Activa", item.GetProperty("estado").GetString());
        Assert.Equal(1, filtered.GetProperty("page").GetInt32());
        Assert.Equal(10, filtered.GetProperty("pageSize").GetInt32());
    }

    // ---- Vinculación de cuenta local (D30, V31) ----

    [Fact]
    public async Task A_linked_team_member_gets_the_same_roles_with_google_or_the_local_account_and_keeps_the_water_module()
    {
        await using var host = await AlertaHost.StartAsync();
        host.Local.Add(21, "luis", "clave-local-luis", "Cortador");
        var luis = host.Store.Add("Luis", "luis@example.com", roles: [RolesAlerta.Ciudadano, RolesAlerta.Validador]);
        var token = await host.SignInAs(luis);

        var link = await host.Send(HttpMethod.Post, "/api/cuentas/yo/vincular-local", bearer: token, json: new { login = "luis", password = "clave-local-luis" });
        Assert.Equal(HttpStatusCode.OK, link.StatusCode);
        Assert.True((await Data(link)).GetProperty("cuenta").GetProperty("vinculadaLocal").GetBoolean());
        Assert.Equal(21, host.Store.Cuentas[luis.Id].IdUsuarioLocal);

        var google = (await Data(await host.Send(HttpMethod.Get, "/api/cuentas/yo", bearer: token))).GetProperty("cuenta");
        var local = await host.Client.PostAsJsonAsync("/api/auth/alerta/local", new { login = "luis", password = "clave-local-luis", rememberMe = false });
        Assert.Equal(HttpStatusCode.OK, local.StatusCode);
        var localCuenta = (await Data(local)).GetProperty("cuenta");
        Assert.Equal(google.GetProperty("id").GetString(), localCuenta.GetProperty("id").GetString());
        Assert.Equal(Roles(google), Roles(localCuenta));
        Assert.Equal(["Ciudadano", "Validador"], Roles(localCuenta));
        Assert.Contains(AlertaHost.SetCookies(local), c => c.StartsWith(JwtTokenService.AlertaAccessCookie + "=", StringComparison.Ordinal));

        var water = await host.Client.PostAsJsonAsync("/api/auth/login", new { login = "luis", password = "clave-local-luis", rememberMe = false });
        Assert.Equal(HttpStatusCode.OK, water.StatusCode);
        var user = (await Data(water)).GetProperty("user");
        Assert.Equal(21, user.GetProperty("id").GetInt32());
        Assert.Equal(["Cortador"], user.GetProperty("roles").EnumerateArray().Select(r => r.GetString()!).ToArray());
    }

    [Fact]
    public async Task Linking_with_a_wrong_local_password_changes_nothing()
    {
        await using var host = await AlertaHost.StartAsync();
        host.Local.Add(21, "luis", "clave-local-luis");
        var luis = host.Store.Add("Luis", "luis@example.com", roles: [RolesAlerta.Validador]);
        var token = await host.SignInAs(luis);

        var response = await host.Send(HttpMethod.Post, "/api/cuentas/yo/vincular-local", bearer: token, json: new { login = "luis", password = "otra" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Usuario o contraseña de la cuenta local incorrectos.", await AlertaHost.Detail(response));
        Assert.Null(host.Store.Cuentas[luis.Id].IdUsuarioLocal);
    }

    [Fact]
    public async Task A_citizen_cannot_link_a_local_account()
    {
        await using var host = await AlertaHost.StartAsync();
        host.Local.Add(21, "luis", "clave-local-luis");
        var (token, id, _) = await host.SignInAsync();

        var response = await host.Send(HttpMethod.Post, "/api/cuentas/yo/vincular-local", bearer: token, json: new { login = "luis", password = "clave-local-luis" });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Null(host.Store.Cuentas[id].IdUsuarioLocal);
    }

    [Fact]
    public async Task A_local_account_linked_to_another_person_is_a_conflict()
    {
        await using var host = await AlertaHost.StartAsync();
        host.Local.Add(21, "luis", "clave-local-luis");
        host.Store.Add("Luis", "luis@example.com", idUsuarioLocal: 21, roles: [RolesAlerta.Validador]);
        var other = host.Store.Add("Otra", "otra@example.com", roles: [RolesAlerta.Validador]);
        var token = await host.SignInAs(other);

        var response = await host.Send(HttpMethod.Post, "/api/cuentas/yo/vincular-local", bearer: token, json: new { login = "luis", password = "clave-local-luis" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("Esa cuenta local ya está vinculada a otra cuenta de Alerta Cruceña.", await AlertaHost.Detail(response));
        Assert.Null(host.Store.Cuentas[other.Id].IdUsuarioLocal);
    }

    [Fact]
    public async Task Local_sign_in_to_alerta_requires_a_linked_account_and_valid_credentials()
    {
        await using var host = await AlertaHost.StartAsync();
        host.Local.Add(21, "luis", "clave-local-luis");

        var notLinked = await host.Client.PostAsJsonAsync("/api/auth/alerta/local", new { login = "luis", password = "clave-local-luis" });
        Assert.Equal(HttpStatusCode.Forbidden, notLinked.StatusCode);
        Assert.Equal("Tu cuenta local todavía no está vinculada a Alerta Cruceña. Ingresá con Google y vinculala desde tu cuenta, o pedile a una persona administradora que la vincule.", await AlertaHost.Detail(notLinked));
        Assert.Empty(AlertaHost.SetCookies(notLinked));

        var wrong = await host.Client.PostAsJsonAsync("/api/auth/alerta/local", new { login = "luis", password = "otra" });
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal("Usuario o contraseña incorrectos, o la cuenta se encuentra inactiva.", await AlertaHost.Detail(wrong));
        Assert.Empty(host.Store.Cuentas);
    }

    // ---- Eliminación de cuenta (V21) ----

    [Fact]
    public async Task Deleting_the_account_removes_its_data_clears_personal_data_and_ends_its_sessions()
    {
        await using var host = await AlertaHost.StartAsync();
        host.Local.Add(21, "luis", "clave-local-luis", "Cortador");
        var luis = host.Store.Add("Luis", "luis@example.com", googleSub: "sub-luis", idUsuarioLocal: 21, roles: [RolesAlerta.Ciudadano, RolesAlerta.Validador]);
        var other = host.Store.Add("Otra", "otra@example.com");
        host.Store.AddOwnedData(luis.Id);
        host.Store.AddOwnedData(other.Id);
        var login = await host.GoogleLogin(host.Google.Token(sub: "sub-luis", email: "luis@example.com", name: "Luis"));
        var cookies = AlertaHost.CookieHeader(login);
        var token = (await Data(login)).GetProperty("accessToken").GetString();

        var response = await host.Send(HttpMethod.Delete, "/api/cuentas/yo", cookie: cookies, origin: AlertaHost.WebOrigin);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var stored = host.Store.Cuentas[luis.Id];
        Assert.Equal(EstadosCuenta.Eliminada, stored.Estado);
        Assert.NotNull(stored.FechaEliminacion);
        Assert.Null(stored.Email);
        Assert.Null(stored.Nombre);
        Assert.Null(stored.GoogleSub);
        Assert.Null(stored.IdUsuarioLocal);
        Assert.Empty(stored.Roles);
        Assert.DoesNotContain(host.Store.Lugares, l => l.Cuenta == luis.Id);
        Assert.DoesNotContain(host.Store.Dispositivos, d => d.Cuenta == luis.Id);
        Assert.DoesNotContain(host.Store.Suscripciones, s => s.Cuenta == luis.Id);
        Assert.DoesNotContain(host.Store.Notificaciones, n => n.Cuenta == luis.Id);
        Assert.Equal(2, host.Store.Lugares.Count(l => l.Cuenta == other.Id));
        Assert.Single(host.Store.Dispositivos, d => d.Cuenta == other.Id);
        Assert.Single(host.Store.Suscripciones, s => s.Cuenta == other.Id);
        Assert.Equal("otra@example.com", host.Store.Cuentas[other.Id].Email);
        Assert.Equal([luis.Id], host.Spy.Calls.ToArray());
        Assert.Contains(AlertaHost.SetCookies(response), c => c.StartsWith(JwtTokenService.AlertaAccessCookie + "=;", StringComparison.Ordinal));

        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Send(HttpMethod.Get, "/api/cuentas/yo", bearer: token)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Send(HttpMethod.Get, "/api/cuentas/yo", cookie: cookies)).StatusCode);

        // The local account still enters the water module, but is no longer linked to Alerta.
        Assert.Equal(HttpStatusCode.OK, (await host.Client.PostAsJsonAsync("/api/auth/login", new { login = "luis", password = "clave-local-luis", rememberMe = false })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Client.PostAsJsonAsync("/api/auth/alerta/local", new { login = "luis", password = "clave-local-luis" })).StatusCode);

        // Signing in with the same Google account again starts a new, empty citizen account.
        var (_, again, _) = await host.SignInAsync(sub: "sub-luis", email: "luis@example.com", name: "Luis");
        Assert.NotEqual(luis.Id, again);
        Assert.Equal(["Ciudadano"], host.Store.Cuentas[again].Roles);
    }

    [Fact]
    public async Task A_failed_deletion_step_leaves_the_account_active_so_it_can_be_retried()
    {
        await using var host = await AlertaHost.StartAsync();
        var (token, id, _) = await host.SignInAsync();
        host.Store.AddOwnedData(id);
        host.Spy.Throw = SqlExceptionFactory.Create("deadlock", 1205);

        var response = await host.Send(HttpMethod.Delete, "/api/cuentas/yo", bearer: token);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("No pudimos eliminar tu cuenta. Volvé a intentar en unos minutos.", await AlertaHost.Detail(response));
        Assert.Equal(EstadosCuenta.Activa, host.Store.Cuentas[id].Estado);
        Assert.Equal("ana@example.com", host.Store.Cuentas[id].Email);
        Assert.Equal(HttpStatusCode.OK, (await host.Send(HttpMethod.Get, "/api/cuentas/yo", bearer: token)).StatusCode);

        host.Spy.Throw = null;
        Assert.Equal(HttpStatusCode.NoContent, (await host.Send(HttpMethod.Delete, "/api/cuentas/yo", bearer: token)).StatusCode);
        Assert.Equal(EstadosCuenta.Eliminada, host.Store.Cuentas[id].Estado);
    }

    [Fact]
    public async Task A_cookie_deletion_from_another_site_is_rejected()
    {
        await using var host = await AlertaHost.StartAsync();
        var login = await host.GoogleLogin(host.Google.Token());
        var id = Assert.Single(host.Store.Cuentas.Keys);

        var response = await host.Send(HttpMethod.Delete, "/api/cuentas/yo", cookie: AlertaHost.CookieHeader(login), origin: "https://evil.example");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(EstadosCuenta.Activa, host.Store.Cuentas[id].Estado);
    }

    [Fact]
    public async Task My_account_shows_my_own_data_and_roles()
    {
        await using var host = await AlertaHost.StartAsync();
        var (token, id, _) = await host.SignInAsync();

        var cuenta = (await Data(await host.Send(HttpMethod.Get, "/api/cuentas/yo", bearer: token))).GetProperty("cuenta");

        Assert.Equal(id.ToString(), cuenta.GetProperty("id").GetString());
        Assert.Equal("ana@example.com", cuenta.GetProperty("email").GetString());
        Assert.Equal("Ana Pérez", cuenta.GetProperty("nombre").GetString());
        Assert.Equal("Activa", cuenta.GetProperty("estado").GetString());
        Assert.Equal(["Ciudadano"], Roles(cuenta));
        Assert.False(cuenta.GetProperty("vinculadaLocal").GetBoolean());
    }

    // ---- Límite por cuenta ----

    [Fact]
    public async Task The_per_account_limit_applies_to_each_account_separately()
    {
        await using var host = await AlertaHost.StartAsync(configuration =>
        {
            configuration["RateLimits:PorCuenta:PermitLimit"] = "2";
            configuration["RateLimits:PorCuenta:WindowSeconds"] = "3600";
        });
        host.Local.Add(21, "luis", "clave-local-luis");
        var first = host.Store.Add("Uno", "uno@example.com", roles: [RolesAlerta.Validador]);
        var second = host.Store.Add("Dos", "dos@example.com", roles: [RolesAlerta.Validador]);
        var firstToken = await host.SignInAs(first);
        var secondToken = await host.SignInAs(second);
        object attempt = new { login = "luis", password = "adivinanza" };

        Assert.Equal(HttpStatusCode.BadRequest, (await host.Send(HttpMethod.Post, "/api/cuentas/yo/vincular-local", bearer: firstToken, json: attempt)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Send(HttpMethod.Post, "/api/cuentas/yo/vincular-local", bearer: firstToken, json: attempt)).StatusCode);
        var limited = await host.Send(HttpMethod.Post, "/api/cuentas/yo/vincular-local", bearer: firstToken, json: new { login = "luis", password = "clave-local-luis" });

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal(AccountRateLimits.RejectedDetail, await AlertaHost.Detail(limited));
        Assert.True(limited.Headers.RetryAfter is not null);
        Assert.Null(host.Store.Cuentas[first.Id].IdUsuarioLocal);
        Assert.Equal(HttpStatusCode.OK, (await host.Send(HttpMethod.Post, "/api/cuentas/yo/vincular-local", bearer: secondToken, json: new { login = "luis", password = "clave-local-luis" })).StatusCode);
    }
}
