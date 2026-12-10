using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// T51 (S27: "en el panel admin se debería poder crear usuarios o asignar usuarios como cuadrilla"): an administrator
/// creates a team member in one step (local user with an initial password + linked Alerta account with email, name and
/// roles, Cuadrilla by default) and filters the accounts by role. The member enters with that user and password or with
/// Google using the same email; Google still claims an account by email only when it is linked to a local user (a7ea17d).
/// </summary>
public sealed class AdminIntegranteEquipoTests
{
    private const string Ruta = "/api/admin/cuentas/equipo";
    private const string Clave = "Cuadrilla-Segura-2026!";

    private static string[] Roles(JsonElement cuenta) => cuenta.GetProperty("roles").EnumerateArray().Select(r => r.GetString()!).ToArray();

    private static async Task<JsonElement> Data(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");

    private static Task<HttpResponseMessage> LocalSignIn(AlertaHost host, string login, string password) =>
        host.Client.PostAsJsonAsync("/api/auth/alerta/local", new { login, password, rememberMe = false });

    private static async Task<(AlertaHost Host, Cuenta Admin, string Token, CapturedLogs Logs)> Start()
    {
        var host = await AlertaHost.StartAsync();
        var logs = new CapturedLogs();
        host.App.Services.GetRequiredService<ILoggerFactory>().AddProvider(logs);
        var admin = host.Store.Add("Ilse", "ilse@example.com", roles: [RolesAlerta.Administrador]);
        return (host, admin, await host.SignInAs(admin), logs);
    }

    [Fact]
    public async Task An_administrator_creates_a_crew_member_who_enters_with_the_local_user_or_with_google_and_the_same_email()
    {
        var (host, admin, token, logs) = await Start();
        await using var _ = host;

        var created = await host.Send(HttpMethod.Post, Ruta, bearer: token, json: new { email = " Marta.Rios@Example.com ", nombre = " Marta Ríos ", password = Clave });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var cuenta = (await Data(created)).GetProperty("cuenta");
        Assert.Equal(["Cuadrilla"], Roles(cuenta));
        Assert.Equal("marta.rios@example.com", cuenta.GetProperty("email").GetString());
        Assert.Equal("Marta Ríos", cuenta.GetProperty("nombre").GetString());
        Assert.True(cuenta.GetProperty("vinculadaLocal").GetBoolean());
        Assert.Equal(EstadosCuenta.Activa, cuenta.GetProperty("estado").GetString());
        var id = Guid.Parse(cuenta.GetProperty("id").GetString()!);
        var stored = host.Store.Cuentas[id];
        Assert.Null(stored.GoogleSub);
        var local = host.Local.Users["marta.rios@example.com"];
        Assert.Equal((stored.IdUsuarioLocal, "Marta Ríos", Clave), ((int?)local.User.Id, local.User.Name, local.Password));
        Assert.Empty(local.User.Roles); // no water-module role
        var cambio = Assert.Single(host.Store.HistorialDe(id));
        Assert.Equal((RolesAlerta.Cuadrilla, AccionesRol.Asignado, admin.Id.ToString()), (cambio.Rol, cambio.Accion, cambio.AsignadoPor));
        Assert.Matches($"AlertaTeamMemberCreated; userId={local.User.Id}; login=marta.rios@example.com; reason=admin:{admin.Id};cuenta:{id};roles:Cuadrilla", logs.Output);
        Assert.DoesNotContain(Clave, logs.Output);

        // The local user (the email by default) and the initial password open a session of this account.
        var porLocal = await LocalSignIn(host, "marta.rios@example.com", Clave);
        Assert.Equal(HttpStatusCode.OK, porLocal.StatusCode);
        Assert.Equal(id.ToString(), (await Data(porLocal)).GetProperty("cuenta").GetProperty("id").GetString());

        // Google with the same verified email reaches the same account and roles.
        var porGoogle = await host.GoogleLogin(host.Google.Token(sub: "sub-marta", email: "marta.rios@example.com", name: "Marta R."));
        Assert.Equal(HttpStatusCode.OK, porGoogle.StatusCode);
        var conGoogle = (await Data(porGoogle)).GetProperty("cuenta");
        Assert.Equal(id.ToString(), conGoogle.GetProperty("id").GetString());
        Assert.Equal(["Cuadrilla"], Roles(conGoogle));
        Assert.Equal("sub-marta", host.Store.Cuentas[id].GoogleSub);
        Assert.Equal(2, host.Store.Cuentas.Count);
    }

    [Fact]
    public async Task An_explicit_local_user_and_roles_are_kept_in_canonical_order()
    {
        var (host, admin, token, _) = await Start();
        await using var _h = host;

        var created = await host.Send(HttpMethod.Post, Ruta, bearer: token, json: new { email = "beto@example.com", nombre = "Beto Suárez", login = " beto.cuadrilla ", password = Clave, roles = new[] { "cuadrilla", "Validador" } });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var cuenta = (await Data(created)).GetProperty("cuenta");
        Assert.Equal(["Validador", "Cuadrilla"], Roles(cuenta));
        Assert.True(host.Local.Users.ContainsKey("beto.cuadrilla"));
        Assert.False(host.Local.Users.ContainsKey("beto@example.com"));
        var id = Guid.Parse(cuenta.GetProperty("id").GetString()!);
        Assert.Equal([(RolesAlerta.Validador, admin.Id.ToString()), (RolesAlerta.Cuadrilla, admin.Id.ToString())],
            host.Store.HistorialDe(id).Select(c => (c.Rol, c.AsignadoPor)).ToArray());
        Assert.Equal(HttpStatusCode.OK, (await LocalSignIn(host, "beto.cuadrilla", Clave)).StatusCode);
    }

    [Theory]
    [InlineData("Ciudadano")]
    [InlineData("Ciudadano,Validador")]
    [InlineData("Cuadrilla")]
    public async Task Only_an_administrator_creates_team_members(string rolesDelLlamador)
    {
        await using var host = await AlertaHost.StartAsync();
        var caller = host.Store.Add("Persona", "persona@example.com", roles: rolesDelLlamador.Split(','));
        var token = await host.SignInAs(caller);
        var body = new { email = "marta@example.com", nombre = "Marta", password = Clave };

        Assert.Equal(HttpStatusCode.Forbidden, (await host.Send(HttpMethod.Post, Ruta, bearer: token, json: body)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Send(HttpMethod.Post, Ruta, json: body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Send(HttpMethod.Get, "/api/admin/cuentas?rol=Cuadrilla", bearer: token)).StatusCode);
        Assert.Single(host.Store.Cuentas);
        Assert.Empty(host.Local.Users);
    }

    public static TheoryData<object, string> InvalidMembers => new()
    {
        { new { nombre = "Marta", password = Clave }, "Indicá un correo válido." },
        { new { email = "marta-sin-arroba", nombre = "Marta", password = Clave }, "Indicá un correo válido." },
        { new { email = "marta@example.com", nombre = " ", password = Clave }, "Indicá el nombre de la persona (hasta 120 caracteres)." },
        { new { email = "marta@example.com", nombre = new string('M', 121), password = Clave }, "Indicá el nombre de la persona (hasta 120 caracteres)." },
        { new { email = "marta@example.com", nombre = "Marta", login = "admin", password = Clave }, "El usuario local debe tener de 1 a 50 caracteres y no puede ser admin, Juan ni Pedro. Si lo dejás vacío se usa el correo." },
        { new { email = new string('m', 45) + "@example.com", nombre = "Marta", password = Clave }, "El usuario local debe tener de 1 a 50 caracteres y no puede ser admin, Juan ni Pedro. Si lo dejás vacío se usa el correo." },
        { new { email = "marta@example.com", nombre = "Marta", password = "corta" }, "La contraseña inicial necesita al menos 16 caracteres, con mayúscula, minúscula, número y símbolo." },
        { new { email = "marta@example.com", nombre = "Marta" }, "La contraseña inicial necesita al menos 16 caracteres, con mayúscula, minúscula, número y símbolo." },
        { new { email = "marta@example.com", nombre = "Marta", password = Clave, roles = new[] { "Ciudadano" } }, "Una cuenta local del equipo necesita un rol del equipo: Validador, Cuadrilla o Administrador." },
        { new { email = "marta@example.com", nombre = "Marta", password = Clave, roles = new[] { "Jefe" } }, "Rol no válido: Jefe. Roles permitidos: Ciudadano, Validador, Cuadrilla, Administrador." },
    };

    [Theory]
    [MemberData(nameof(InvalidMembers))]
    public async Task Invalid_members_are_rejected_and_nothing_is_created(object body, string detail)
    {
        var (host, _, token, _) = await Start();
        await using var _h = host;

        var response = await host.Send(HttpMethod.Post, Ruta, bearer: token, json: body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(detail, await AlertaHost.Detail(response));
        Assert.Single(host.Store.Cuentas);
        Assert.Empty(host.Local.Users);
    }

    [Fact]
    public async Task A_taken_local_user_or_email_is_a_conflict_and_changes_nothing()
    {
        var (host, _, token, _) = await Start();
        await using var _h = host;
        host.Local.Add(30, "marta.rios@example.com", "otra-clave");
        host.Store.Add("Carla", "carla@example.com");

        var login = await host.Send(HttpMethod.Post, Ruta, bearer: token, json: new { email = "Marta.Rios@example.com", nombre = "Marta", password = Clave });
        var email = await host.Send(HttpMethod.Post, Ruta, bearer: token, json: new { email = "CARLA@example.com", nombre = "Carla", login = "carla.local", password = Clave });

        Assert.Equal(HttpStatusCode.Conflict, login.StatusCode);
        Assert.Equal("Ya existe un usuario local con ese nombre de usuario. Elegí otro o vinculá ese usuario a una cuenta existente.", await AlertaHost.Detail(login));
        Assert.Equal(HttpStatusCode.Conflict, email.StatusCode);
        Assert.Equal("Ya existe una cuenta de Alerta Cruceña con ese correo. Buscala en la lista y asignale los roles desde ahí.", await AlertaHost.Detail(email));
        Assert.Equal(2, host.Store.Cuentas.Count);
        Assert.Equal(["marta.rios@example.com"], host.Local.Users.Keys.ToArray());
        Assert.Equal("otra-clave", host.Local.Users["marta.rios@example.com"].Password);
    }

    [Fact]
    public async Task Google_still_claims_by_email_only_an_account_linked_to_a_local_user()
    {
        var (host, _, token, _) = await Start();
        await using var _h = host;
        // An account with that email but without a local user (and without Google) is never claimed by email.
        var sinLocal = new Cuenta(Guid.NewGuid(), null, null, "sin.local@example.com", false, "Sin local", EstadosCuenta.Activa, DateTimeOffset.UtcNow, null, null, [RolesAlerta.Cuadrilla]);
        host.Store.Cuentas[sinLocal.Id] = sinLocal;

        var google = await host.GoogleLogin(host.Google.Token(sub: "sub-sin-local", email: "sin.local@example.com"));

        Assert.Equal(HttpStatusCode.OK, google.StatusCode);
        var cuenta = (await Data(google)).GetProperty("cuenta");
        Assert.NotEqual(sinLocal.Id.ToString(), cuenta.GetProperty("id").GetString());
        Assert.Equal(["Ciudadano"], Roles(cuenta));
        Assert.Null(host.Store.Cuentas[sinLocal.Id].GoogleSub);

        // A created member is not claimed by an unverified Google email.
        var created = await host.Send(HttpMethod.Post, Ruta, bearer: token, json: new { email = "marta@example.com", nombre = "Marta", password = Clave });
        var id = Guid.Parse((await Data(created)).GetProperty("cuenta").GetProperty("id").GetString()!);
        var noVerificado = await host.GoogleLogin(host.Google.Token(sub: "sub-marta", email: "marta@example.com", emailVerified: false));
        Assert.Equal(HttpStatusCode.Unauthorized, noVerificado.StatusCode);
        Assert.Null(host.Store.Cuentas[id].GoogleSub);
    }

    [Fact]
    public async Task Accounts_are_filtered_by_role()
    {
        var (host, _, token, _) = await Start();
        await using var _h = host;
        var cuadrilla = host.Store.Add("Cuadrilla Norte", "norte@example.com", roles: [RolesAlerta.Ciudadano, RolesAlerta.Cuadrilla]);
        host.Store.Add("Val", "val@example.com", roles: [RolesAlerta.Validador]);
        host.Store.Add("Carla", "carla@example.com");

        var response = await host.Send(HttpMethod.Get, "/api/admin/cuentas?rol=cuadrilla", bearer: token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = await Data(response);
        Assert.Equal(1, data.GetProperty("total").GetInt32());
        Assert.Equal([cuadrilla.Id.ToString()], data.GetProperty("items").EnumerateArray().Select(c => c.GetProperty("id").GetString()!).ToArray());

        var todas = await Data(await host.Send(HttpMethod.Get, "/api/admin/cuentas", bearer: token));
        Assert.Equal(4, todas.GetProperty("total").GetInt32());

        var invalido = await host.Send(HttpMethod.Get, "/api/admin/cuentas?rol=Jefe", bearer: token);
        Assert.Equal(HttpStatusCode.BadRequest, invalido.StatusCode);
        Assert.Equal("Rol no válido: Jefe. Roles permitidos: Ciudadano, Validador, Cuadrilla, Administrador.", await AlertaHost.Detail(invalido));
    }
}
