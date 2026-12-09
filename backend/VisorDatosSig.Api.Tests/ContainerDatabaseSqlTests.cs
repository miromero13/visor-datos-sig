using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Testcontainers.MsSql;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// T35 against a real SQL Server (CI only, S7): the container initialization on a fresh database, on a database marked
/// before the Alerta scripts existed, and a second run that changes nothing. Also proves the metrics queries.
/// </summary>
public sealed class ContainerDatabaseSqlTests : IAsyncLifetime
{
    private const string Login = "sig-admin";
    private const string Clave = "Fixture-Only-Admin!123";
    private MsSqlContainer? container;
    private string database = "";

    public async Task InitializeAsync()
    {
        if (!SqlServerContainerFactAttribute.Enabled) return;
        container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();
        await container.StartAsync();
        database = new SqlConnectionStringBuilder(container.GetConnectionString()) { InitialCatalog = "VisorDatosSIG" }.ConnectionString;
    }

    public async Task DisposeAsync()
    {
        if (container is not null) await container.DisposeAsync();
    }

    private static string Scripts => DatabaseScriptPath.Find() ?? throw new InvalidOperationException("ScriptDatabase not found.");

    private async Task<int> Bootstrap()
    {
        await using var sql = new ContainerDatabaseSql(ContainerDatabaseSettings.ForConnection(database, Login, Clave), Scripts);
        var error = new StringWriter();
        var code = await ContainerDatabaseBootstrap.RunAsync(sql, error);
        Assert.True(code == 0, error.ToString());
        return code;
    }

    private async Task<List<string>> Column(string sql)
    {
        await using var connection = new SqlConnection(database);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        var values = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) values.Add(Convert.ToString(reader.GetValue(0), System.Globalization.CultureInfo.InvariantCulture)!);
        return values;
    }

    private async Task Execute(string sql)
    {
        await using var connection = new SqlConnection(database);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private const string Registro = "SELECT Script + '|' + CONVERT(varchar(30), FechaAplicacion, 126) FROM dbo.ScriptsAplicados ORDER BY Script;";

    [SqlServerContainerFact]
    public async Task A_fresh_database_gets_every_script_only_the_bootstrap_administrator_and_a_second_run_changes_nothing()
    {
        await Bootstrap();

        Assert.Equal(["1"], await Column("SELECT Version FROM dbo.ContainerDatabaseVersion;"));
        Assert.Equal(DatabaseScriptRunner.ScriptsIdempotentes, await Column("SELECT Script FROM dbo.ScriptsAplicados ORDER BY Script;"));
        // S11: the only account is the one created with the generated password; no seeded login exists.
        Assert.Equal([Login + "|True|Administrador"], await Column("""
            SELECT u.Login + '|' + CONVERT(varchar(5), CAST(u.Activo AS bit)) + '|' + r.NombreRol
            FROM dbo.Usuarios u JOIN dbo.UsuariosRoles ur ON ur.IdUsuario = u.IdUsuario JOIN dbo.Roles r ON r.IdRol = ur.IdRol;
            """));
        Assert.Equal(["0"], await Column("SELECT COUNT(*) FROM dbo.Usuarios WHERE Login IN (N'admin', N'Juan', N'Pedro');"));
        Assert.Equal(["5"], await Column("SELECT COUNT(*) FROM dbo.Roles;"));

        var antes = await Column(Registro);
        await Bootstrap();
        Assert.Equal(antes, await Column(Registro));
        Assert.Equal(["1"], await Column("SELECT COUNT(*) FROM dbo.Usuarios;"));

        // The metrics queries (GET /api/admin/metricas) run on the real schema; an empty database gives empty data.
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:MigrationDb"] = database, ["ConnectionStrings:DefaultConnection"] = database }).Build();
        var crudas = await new SqlMetricasRepository(config).LeerAsync(DateTimeOffset.UtcNow.AddDays(-30), DateTimeOffset.UtcNow, default);
        Assert.Empty(crudas.Incidentes);
        Assert.Empty(crudas.Rutas);
        Assert.Empty(crudas.Ordenes);
    }

    [SqlServerContainerFact]
    public async Task The_ADMIN_EMAIL_account_is_created_once_signs_in_locally_and_is_reached_by_Google_S12()
    {
        await Bootstrap();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:MigrationDb"] = database, ["ConnectionStrings:DefaultConnection"] = database }).Build();
        var store = new SqlAdministradorEntornoStore(config);
        const string email = "admin.inicial@example.com";
        const string clave = "Fixture-Only-Admin!2026";

        // Several instances starting together: exactly one creates the account.
        var intentos = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => store.CrearSiNoExisteAsync(email, clave, DateTimeOffset.UtcNow, default)));
        var creado = Assert.Single(intentos, i => i is not null)!;
        Assert.Null(await store.CrearSiNoExisteAsync(email.ToUpperInvariant(), "Otra-Clave-Distinta!77", DateTimeOffset.UtcNow, default));

        var auth = new AuthService(config, Microsoft.Extensions.Logging.Abstractions.NullLogger<AuthService>.Instance);
        var usuario = await auth.AuthenticateAsync(email, clave, default);
        Assert.NotNull(usuario);
        Assert.Equal((creado.IdUsuario, ["Administrador"]), (usuario!.Id, usuario.Roles));
        Assert.Null(await auth.AuthenticateAsync(email, "Otra-Clave-Distinta!77", default));

        var cuentas = new SqlCuentaRepository(config);
        var cuenta = await cuentas.FindByUsuarioLocalAsync(creado.IdUsuario, default);
        Assert.Equal((creado.IdCuenta, email, [RolesAlerta.Administrador]), (cuenta!.Id, cuenta.Email, cuenta.Roles.ToArray()));
        Assert.Equal([OrigenesRol.Configuracion], (await cuentas.HistorialRolesAsync(creado.IdCuenta, default))!.Select(h => h.AsignadoPor));
        var google = await cuentas.UpsertGoogleAsync(new GoogleIdentity("sub-admin-inicial", email, true, "Admin Inicial"), DateTimeOffset.UtcNow, default);
        Assert.Equal((creado.IdCuenta, "sub-admin-inicial", creado.IdUsuario), (google.Id, google.GoogleSub, google.IdUsuarioLocal));
        Assert.True(await store.HayAdministradorActivoAsync(default));
    }

    [SqlServerContainerFact]
    public async Task A_database_marked_before_the_Alerta_scripts_gets_them_without_rerunning_the_water_module_scripts()
    {
        // A production database initialized when the image only had scripts 01–10: water tables, marker, one account.
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:MigrationDb"] = database }).Build();
        foreach (var script in DatabaseScriptRunner.Scripts.TakeWhile(s => s != "11_Red_Vial.sql"))
        {
            var result = await new DatabaseScriptRunner(config).RunAsync(Scripts, script);
            Assert.True(result.Succeeded, result.Message);
        }
        await Execute("""
            CREATE TABLE dbo.ContainerDatabaseVersion (Version int NOT NULL PRIMARY KEY CHECK (Version = 1));
            INSERT dbo.ContainerDatabaseVersion (Version) VALUES (1);
            INSERT dbo.Usuarios (Login, Nombre, PasswordHash, PasswordSalt, Iteraciones, Activo) VALUES (N'operadora', N'Operadora', 0x01, 0x02, 100000, 1);
            INSERT dbo.CodigosFijos (Nombre) VALUES (N'CF-T35');
            """);
        Assert.Equal(["0"], await Column("SELECT CASE WHEN OBJECT_ID(N'dbo.Incidentes', N'U') IS NULL THEN 0 ELSE 1 END;"));

        await Bootstrap();

        foreach (var tabla in new[] { "RedVialTramos", "RutasSolicitadas", "Cuentas", "Incidentes", "OrdenesCuadrilla", "Hexagonos", "UmbralesAlertaLluvia", "NotificacionesPendientes", "ScriptsAplicados" })
            Assert.Equal(["1"], await Column($"SELECT CASE WHEN OBJECT_ID(N'dbo.{tabla}', N'U') IS NULL THEN 0 ELSE 1 END;"));
        Assert.Equal(DatabaseScriptRunner.ScriptsIdempotentes, await Column("SELECT Script FROM dbo.ScriptsAplicados ORDER BY Script;"));
        // Existing data and accounts are untouched; no administrator is created on an existing database.
        Assert.Equal(["operadora|True"], await Column("SELECT Login + '|' + CONVERT(varchar(5), CAST(Activo AS bit)) FROM dbo.Usuarios;"));
        Assert.Equal(["1"], await Column("SELECT COUNT(*) FROM dbo.CodigosFijos WHERE Nombre = N'CF-T35';"));

        var antes = await Column(Registro);
        await Bootstrap();
        Assert.Equal(antes, await Column(Registro));
    }
}
