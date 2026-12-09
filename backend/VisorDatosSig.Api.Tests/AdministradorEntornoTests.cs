using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// T35 (S12): the first administrator from <c>ADMIN_EMAIL</c> + <c>ADMIN_PASSWORD</c> (or <c>ADMIN_PASSWORD_FILE</c>) at
/// API startup. In-memory storage with the semantics of <see cref="SqlAdministradorEntornoStore"/> (proven in CI).
/// </summary>
public sealed class AdministradorEntornoTests
{
    private const string Email = "admin.inicial@example.com";
    private const string Clave = "Fixture-Only-Admin!2026";

    private static async Task<(AlertaHost Host, InMemoryAdministradorEntorno Store, CapturedLogs Logs)> Start(IReadOnlyDictionary<string, string?> settings)
    {
        var host = await AlertaHost.StartAsync(
            configure: c => { foreach (var (k, v) in settings) c[k] = v; },
            services: s =>
            {
                s.AddSingleton(sp => new InMemoryAdministradorEntorno((InMemoryCuentas)sp.GetRequiredService<ICuentaRepository>(), (FakeLocalCredentials)sp.GetRequiredService<ILocalUserDirectory>()));
                s.AddSingleton<IAdministradorEntornoStore>(sp => sp.GetRequiredService<InMemoryAdministradorEntorno>());
                s.AddAdministradorEntorno();
            });
        var logs = new CapturedLogs();
        host.App.Services.GetRequiredService<ILoggerFactory>().AddProvider(logs);
        return (host, host.App.Services.GetRequiredService<InMemoryAdministradorEntorno>(), logs);
    }

    private static Dictionary<string, string?> Ambos(string? email = Email, string? clave = Clave) => new() { ["ADMIN_EMAIL"] = email, ["ADMIN_PASSWORD"] = clave };

    private static async Task<(bool Ok, string Error)> Aplicar(AlertaHost host)
    {
        var error = new StringWriter();
        var ok = await AdministradorEntorno.AplicarAsync(host.App.Services, error);
        return (ok, error.ToString());
    }

    private static Task<HttpResponseMessage> LoginPanel(AlertaHost host, string login, string password) =>
        host.Client.PostAsJsonAsync("/api/auth/alerta/local", new { login, password });

    private static Task<HttpResponseMessage> LoginAgua(AlertaHost host, string login, string password) =>
        host.Client.PostAsJsonAsync("/api/auth/login", new { login, password, rememberMe = false });

    [Fact]
    public async Task Creates_one_account_with_both_administrator_roles_that_signs_in_to_the_panel_and_the_water_module()
    {
        var (host, store, logs) = await Start(Ambos());
        await using var _ = host;

        Assert.Equal((true, ""), await Aplicar(host));
        Assert.Equal(1, store.Creaciones);
        var cuenta = Assert.Single(host.Store.Cuentas.Values);
        Assert.Equal((Email, (string?)null, EstadosCuenta.Activa), (cuenta.Email, cuenta.GoogleSub, cuenta.Estado));
        Assert.Equal([RolesAlerta.Administrador], cuenta.Roles);
        Assert.Equal([new CambioRol(RolesAlerta.Administrador, AccionesRol.Asignado, OrigenesRol.Configuracion, cuenta.FechaAlta)], host.Store.HistorialDe(cuenta.Id));
        Assert.Equal(["Administrador"], host.Local.Users[Email].User.Roles);
        Assert.Equal(cuenta.IdUsuarioLocal, host.Local.Users[Email].User.Id);

        var panel = await LoginPanel(host, Email, Clave);
        Assert.Equal(HttpStatusCode.OK, panel.StatusCode);
        var data = (await panel.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("cuenta");
        Assert.Equal(cuenta.Id.ToString(), data.GetProperty("id").GetString());
        Assert.Equal(["Administrador"], data.GetProperty("roles").EnumerateArray().Select(r => r.GetString()));
        Assert.Equal(HttpStatusCode.OK, (await LoginAgua(host, Email, Clave)).StatusCode);

        Assert.Matches($"AdministradorInicialCreado; userId=[^;]*; login=cuenta:{cuenta.Id}; reason=usuario:{cuenta.IdUsuarioLocal}", logs.Output);
        Assert.DoesNotContain(Clave, logs.Output);
    }

    [Fact]
    public async Task A_restart_changes_nothing_and_logs_one_line_without_secrets()
    {
        var (host, store, logs) = await Start(Ambos());
        await using var _ = host;
        Assert.True((await Aplicar(host)).Ok);
        var antes = host.Store.Cuentas.Values.Single();

        Assert.Equal((true, ""), await Aplicar(host));
        Assert.Equal(1, store.Creaciones);
        Assert.Equal(antes, host.Store.Cuentas.Values.Single());
        Assert.Single(logs.Messages, m => m.Contains("Administrador inicial: ya existe una cuenta con ADMIN_EMAIL; no se modificó."));
        Assert.DoesNotContain(Clave, logs.Output);
    }

    [Fact]
    public async Task An_existing_account_with_that_email_keeps_its_password_roles_and_state()
    {
        var (host, store, _) = await Start(Ambos());
        await using var __ = host;
        host.Local.Add(7, Email, "Otra-Clave-Existente!99", "Cortador");

        Assert.Equal((true, ""), await Aplicar(host));
        Assert.Equal(0, store.Creaciones);
        Assert.Empty(host.Store.Cuentas);
        Assert.Equal(["Cortador"], host.Local.Users[Email].User.Roles);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAgua(host, Email, Clave)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAgua(host, Email, "Otra-Clave-Existente!99")).StatusCode);

        // Same for an Alerta account that already has the email (any letter case), e.g. created by Google.
        var (host2, store2, _) = await Start(Ambos());
        await using var ___ = host2;
        var google = host2.Store.Add("Ana", "ADMIN.Inicial@example.com");
        Assert.Equal((true, ""), await Aplicar(host2));
        Assert.Equal(0, store2.Creaciones);
        Assert.Equal([RolesAlerta.Ciudadano], host2.Store.Cuentas[google.Id].Roles);
        Assert.Empty(host2.Local.Users);
    }

    [Fact]
    public async Task A_later_Google_sign_in_with_the_same_email_reaches_the_same_account()
    {
        var (host, _, _) = await Start(Ambos());
        await using var __ = host;
        Assert.True((await Aplicar(host)).Ok);
        var creada = host.Store.Cuentas.Values.Single();

        var (_, id, body) = await host.SignInAsync(sub: "google-sub-admin", email: Email, name: "Admin Inicial");
        Assert.Equal(creada.Id, id);
        Assert.Equal(["Administrador"], body.GetProperty("data").GetProperty("cuenta").GetProperty("roles").EnumerateArray().Select(r => r.GetString()));
        Assert.Single(host.Store.Cuentas.Values);
        Assert.Equal("google-sub-admin", host.Store.Cuentas[creada.Id].GoogleSub);
        Assert.Equal(creada.IdUsuarioLocal, host.Store.Cuentas[creada.Id].IdUsuarioLocal);
    }

    [Fact]
    public async Task Google_never_claims_an_account_with_that_email_unless_it_is_linked_to_a_local_user()
    {
        // Defense in depth (T35 verify advisory): only the ADMIN_EMAIL account (email + local user, no Google
        // identity) may take a Google identity by email. Any other account with an email stays untouched.
        var (host, _, _) = await Start(new Dictionary<string, string?>());
        await using var __ = host;
        var sinVinculo = host.Store.Add("Ana", "ana@example.com");
        host.Store.Cuentas[sinVinculo.Id] = host.Store.Cuentas[sinVinculo.Id] with { GoogleSub = null, IdUsuarioLocal = null };

        var (_, id, _) = await host.SignInAsync(sub: "google-sub-otra", email: "ana@example.com", name: "Otra persona");

        Assert.NotEqual(sinVinculo.Id, id);
        Assert.Null(host.Store.Cuentas[sinVinculo.Id].GoogleSub);
        Assert.Equal(2, host.Store.Cuentas.Count);
    }

    [Theory]
    [InlineData(Email, null, "Falta ADMIN_PASSWORD (o ADMIN_PASSWORD_FILE): para crear el administrador inicial hacen falta ADMIN_EMAIL y su contraseña.")]
    [InlineData(Email, "   ", "Falta ADMIN_PASSWORD (o ADMIN_PASSWORD_FILE): para crear el administrador inicial hacen falta ADMIN_EMAIL y su contraseña.")]
    [InlineData(null, Clave, "Falta ADMIN_EMAIL: para crear el administrador inicial hacen falta ADMIN_EMAIL y ADMIN_PASSWORD (o ADMIN_PASSWORD_FILE).")]
    [InlineData("", Clave, "Falta ADMIN_EMAIL: para crear el administrador inicial hacen falta ADMIN_EMAIL y ADMIN_PASSWORD (o ADMIN_PASSWORD_FILE).")]
    [InlineData("no-es-un-correo", Clave, "ADMIN_EMAIL debe ser un correo válido de hasta 50 caracteres.")]
    [InlineData("una.direccion.de.correo.demasiado.larga.para.login@example.com", Clave, "ADMIN_EMAIL debe ser un correo válido de hasta 50 caracteres.")]
    [InlineData(Email, "Corta!1a", "ADMIN_PASSWORD no cumple la política de contraseñas: al menos 16 caracteres, con mayúscula, minúscula, dígito y símbolo.")]
    [InlineData(Email, "solominusculasperolarga", "ADMIN_PASSWORD no cumple la política de contraseñas: al menos 16 caracteres, con mayúscula, minúscula, dígito y símbolo.")]
    public async Task Partial_or_invalid_configuration_stops_startup_without_touching_storage_or_echoing_the_password(string? email, string? clave, string mensaje)
    {
        var (host, store, logs) = await Start(Ambos(email, clave));
        await using var _ = host;
        var (ok, error) = await Aplicar(host);
        Assert.False(ok);
        Assert.Equal(mensaje + Environment.NewLine, error);
        Assert.Equal(0, store.Creaciones + store.Consultas);
        if (!string.IsNullOrWhiteSpace(clave)) { Assert.DoesNotContain(clave, error); Assert.DoesNotContain(clave, logs.Output); }
    }

    [Fact]
    public async Task The_password_file_wins_over_the_variable()
    {
        var archivo = Path.Combine(Directory.CreateTempSubdirectory("admin-entorno-").FullName, "password");
        try
        {
            await File.WriteAllTextAsync(archivo, Clave + "\n");
            var (host, store, logs) = await Start(new Dictionary<string, string?> { ["ADMIN_EMAIL"] = Email, ["ADMIN_PASSWORD"] = "debil", ["ADMIN_PASSWORD_FILE"] = archivo });
            await using var _ = host;
            Assert.Equal((true, ""), await Aplicar(host));
            Assert.Equal(1, store.Creaciones);
            Assert.Equal(HttpStatusCode.OK, (await LoginAgua(host, Email, Clave)).StatusCode);
            Assert.DoesNotContain(Clave, logs.Output);

            var (host2, store2, _) = await Start(new Dictionary<string, string?> { ["ADMIN_EMAIL"] = Email, ["ADMIN_PASSWORD_FILE"] = archivo + ".no-existe" });
            await using var __ = host2;
            Assert.Equal((false, "No se pudo leer el archivo indicado en ADMIN_PASSWORD_FILE." + Environment.NewLine), await Aplicar(host2));
            Assert.Equal(0, store2.Creaciones);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(archivo)!, recursive: true);
        }
    }

    [Fact]
    public async Task Without_configuration_nothing_is_created_and_startup_warns_when_there_is_no_active_administrator()
    {
        var (host, store, logs) = await Start(new Dictionary<string, string?>());
        await using var _ = host;
        Assert.Equal((true, ""), await Aplicar(host));
        Assert.Equal(0, store.Creaciones);
        Assert.Contains(logs.Messages, m => m.Contains("No hay administrador inicial configurado (ADMIN_EMAIL y ADMIN_PASSWORD) y la base no tiene una cuenta administradora activa."));

        var (host2, _, logs2) = await Start(new Dictionary<string, string?> { ["ADMIN_EMAIL"] = "", ["ADMIN_PASSWORD"] = "" });
        await using var __ = host2;
        host2.Store.Add("Admin", "otra@example.com", roles: [RolesAlerta.Administrador]);
        Assert.Equal((true, ""), await Aplicar(host2));
        Assert.DoesNotContain(logs2.Messages, m => m.Contains("No hay administrador inicial configurado"));
    }

    [Fact]
    public async Task A_storage_failure_stops_startup_with_a_fixed_message()
    {
        var (host, store, logs) = await Start(Ambos());
        await using var _ = host;
        store.Falla = new InvalidOperationException("private detail");
        var (ok, error) = await Aplicar(host);
        Assert.False(ok);
        Assert.Equal("No se pudo crear el administrador inicial: revisá la conexión a la base de datos y que los scripts estén aplicados." + Environment.NewLine, error);
        Assert.DoesNotContain("private", error);
        Assert.DoesNotContain(Clave, logs.Output);
    }
}

/// <summary>In-memory counterpart of <see cref="SqlAdministradorEntornoStore"/> over the test account store and local users.</summary>
internal sealed class InMemoryAdministradorEntorno(InMemoryCuentas cuentas, FakeLocalCredentials local) : IAdministradorEntornoStore
{
    private readonly object sync = new();
    public int Creaciones, Consultas;
    public Exception? Falla;

    public Task<AdministradorEntornoCreado?> CrearSiNoExisteAsync(string email, string clave, DateTimeOffset ahora, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            Consultas++;
            if (Falla is not null) throw Falla;
            if (local.Users.Keys.Any(l => string.Equals(l, email, StringComparison.OrdinalIgnoreCase)) ||
                cuentas.Cuentas.Values.Any(c => string.Equals(c.Email, email, StringComparison.OrdinalIgnoreCase)))
                return Task.FromResult<AdministradorEntornoCreado?>(null);
            var idUsuario = 1000 + local.Users.Count;
            local.Add(idUsuario, email, clave, "Administrador");
            var cuenta = cuentas.AddAdministradorEntorno(idUsuario, email, ahora);
            Creaciones++;
            return Task.FromResult<AdministradorEntornoCreado?>(new(cuenta.Id, idUsuario));
        }
    }

    public Task<bool> HayAdministradorActivoAsync(CancellationToken cancellationToken)
    {
        lock (sync)
        {
            Consultas++;
            return Task.FromResult(
                cuentas.Cuentas.Values.Any(c => c.Estado == EstadosCuenta.Activa && c.Roles.Contains(RolesAlerta.Administrador)) ||
                local.Users.Values.Any(u => u.User.Roles.Contains("Administrador")));
        }
    }
}
