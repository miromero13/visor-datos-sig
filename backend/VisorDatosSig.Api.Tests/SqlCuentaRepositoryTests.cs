using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Testcontainers.MsSql;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// Runs only where Docker is guaranteed: CI (GitHub Actions sets <c>CI=true</c>) or when <c>VISOR_SQL_CONTAINER_TESTS=1</c>.
/// Locally the tests are reported as skipped; Docker is never required on a developer machine (S7).
/// </summary>
public sealed class SqlServerContainerFactAttribute : FactAttribute
{
    public static bool Enabled =>
        string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase) ||
        Environment.GetEnvironmentVariable("VISOR_SQL_CONTAINER_TESTS") == "1";

    public SqlServerContainerFactAttribute()
    {
        if (!Enabled) Skip = "SQL Server container tests run only in CI (CI=true) or with VISOR_SQL_CONTAINER_TESTS=1; Docker is not required locally.";
    }
}

/// <summary>ScriptDatabase/13_cuentas.sql and <see cref="SqlCuentaRepository"/> against a real SQL Server.</summary>
public sealed class SqlCuentaRepositoryTests : IAsyncLifetime
{
    private MsSqlContainer? container;
    private IConfiguration configuration = null!;

    public async Task InitializeAsync()
    {
        if (!SqlServerContainerFactAttribute.Enabled) return;
        container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();
        await container.StartAsync();
        var master = new SqlConnectionStringBuilder(container.GetConnectionString()) { InitialCatalog = "master" }.ConnectionString;
        await Execute(master, "CREATE DATABASE VisorDatosSIG;");
        var database = new SqlConnectionStringBuilder(master) { InitialCatalog = "VisorDatosSIG" }.ConnectionString;
        // Minimal dbo.Usuarios (script 01) so that the local-account foreign key can be created.
        await Execute(database, """
            CREATE TABLE dbo.Usuarios(
                IdUsuario INT IDENTITY PRIMARY KEY, Login NVARCHAR(50) NOT NULL UNIQUE, Nombre NVARCHAR(120) NOT NULL,
                PasswordHash VARBINARY(32) NOT NULL, PasswordSalt VARBINARY(32) NOT NULL, Iteraciones INT NOT NULL, Activo BIT NOT NULL);
            INSERT dbo.Usuarios (Login, Nombre, PasswordHash, PasswordSalt, Iteraciones, Activo)
            VALUES (N'luis', N'Luis', 0x00, 0x00, 1, 1), (N'ana', N'Ana', 0x00, 0x00, 1, 1);
            """);
        configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:MigrationDb"] = database }).Build();
        var scripts = DatabaseScriptPath.Find() ?? throw new InvalidOperationException("ScriptDatabase not found.");
        for (var run = 0; run < 2; run++)
        {
            var result = await new DatabaseScriptRunner(configuration).RunAsync(scripts, "13_cuentas.sql");
            Assert.True(result.Succeeded, result.Message);
        }
    }

    public async Task DisposeAsync()
    {
        if (container is not null) await container.DisposeAsync();
    }

    private static async Task Execute(string connectionString, string sql)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private async Task<int> Count(string sql, Guid id)
    {
        await using var connection = new SqlConnection(configuration.GetConnectionString("MigrationDb"));
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("@id", id);
        return (int)(await command.ExecuteScalarAsync())!;
    }

    private async Task AddOwnedData(Guid cuenta)
    {
        await using var connection = new SqlConnection(configuration.GetConnectionString("MigrationDb"));
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            DECLARE @lugar UNIQUEIDENTIFIER = NEWID();
            INSERT dbo.LugaresGuardados (IdLugar, IdCuenta, Nombre, Geom, CeldaH3) VALUES (@lugar, @id, N'Casa', geometry::Point(-63.18, -17.78, 4326), 613196570331971583);
            INSERT dbo.SuscripcionesZona (IdSuscripcion, IdCuenta, CeldaH3, IdLugar, Tipo) VALUES (NEWID(), @id, 613196570331971583, @lugar, 'Lluvia');
            INSERT dbo.DispositivosPush (IdDispositivo, IdCuenta, TokenFcm) VALUES (NEWID(), @id, CONVERT(NVARCHAR(36), NEWID()));
            INSERT dbo.NotificacionesEnviadas (Tipo, IdCuenta, Resultado) VALUES ('Lluvia', @id, 'Enviada');
            """;
        command.Parameters.AddWithValue("@id", cuenta);
        await command.ExecuteNonQueryAsync();
    }

    [SqlServerContainerFact]
    public async Task Google_accounts_are_created_once_per_sub_with_the_citizen_role()
    {
        var repository = new SqlCuentaRepository(configuration);
        var now = DateTimeOffset.UtcNow;
        var first = await repository.UpsertGoogleAsync(new GoogleIdentity("sub-ana", "ana@example.com", true, "Ana"), now, default);
        var second = await repository.UpsertGoogleAsync(new GoogleIdentity("sub-ana", "ana.nueva@example.com", true, "Ana P."), now.AddMinutes(1), default);

        Assert.Equal(first.Id, second.Id);
        Assert.Equal("ana.nueva@example.com", second.Email);
        Assert.Equal([RolesAlerta.Ciudadano], second.Roles);
        Assert.Equal(EstadosCuenta.Activa, second.Estado);
        Assert.Equal(1, await Count("SELECT COUNT(*) FROM dbo.Cuentas WHERE GoogleSub = 'sub-ana' AND IdCuenta = @id", first.Id));
    }

    [SqlServerContainerFact]
    public async Task Roles_keep_their_original_assigner_and_local_links_are_unique()
    {
        var repository = new SqlCuentaRepository(configuration);
        var now = DateTimeOffset.UtcNow;
        var admin = await repository.UpsertGoogleAsync(new GoogleIdentity("sub-admin", "admin@example.com", true, "Admin"), now, default);
        var luis = await repository.UpsertGoogleAsync(new GoogleIdentity("sub-luis", "luis@example.com", true, "Luis"), now, default);
        var otra = await repository.UpsertGoogleAsync(new GoogleIdentity("sub-otra", "otra@example.com", true, "Otra"), now, default);

        var updated = await repository.SetRolesAsync(luis.Id, [RolesAlerta.Ciudadano, RolesAlerta.Validador], admin.Id, now, default);
        Assert.Equal([RolesAlerta.Ciudadano, RolesAlerta.Validador], updated!.Roles);
        Assert.Equal(1, await Count("SELECT COUNT(*) FROM dbo.CuentaRoles WHERE IdCuenta = @id AND Rol = 'Ciudadano' AND AsignadoPor IS NULL", luis.Id));
        Assert.Equal(1, await Count($"SELECT COUNT(*) FROM dbo.CuentaRoles WHERE IdCuenta = @id AND Rol = 'Validador' AND AsignadoPor = '{admin.Id}'", luis.Id));
        Assert.Null(await repository.SetRolesAsync(Guid.NewGuid(), [RolesAlerta.Validador], admin.Id, now, default));

        Assert.Equal(VinculoLocalResultado.Vinculada, await repository.VincularLocalAsync(luis.Id, 1, default));
        Assert.Equal(VinculoLocalResultado.Vinculada, await repository.VincularLocalAsync(luis.Id, 1, default));
        Assert.Equal(VinculoLocalResultado.CuentaVinculadaAOtroLocal, await repository.VincularLocalAsync(luis.Id, 2, default));
        Assert.Equal(VinculoLocalResultado.LocalVinculadaAOtraCuenta, await repository.VincularLocalAsync(otra.Id, 1, default));
        Assert.Equal(luis.Id, (await repository.FindByUsuarioLocalAsync(1, default))!.Id);

        var page = await repository.ListAsync("luis", null, 1, 10, default);
        Assert.Equal(1, page.Total);
        Assert.Equal(luis.Id, Assert.Single(page.Items).Id);
    }

    private async Task<string> Scalar(string sql)
    {
        await using var connection = new SqlConnection(configuration.GetConnectionString("MigrationDb"));
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToString(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture)!;
    }

    [SqlServerContainerFact]
    public async Task Every_role_change_writes_the_history_including_the_configuration_bootstrap_and_deletion()
    {
        var repository = new SqlCuentaRepository(configuration);
        var now = DateTimeOffset.UtcNow;
        var admin = await repository.UpsertGoogleAsync(new GoogleIdentity("sub-h-admin", "h-admin@example.com", true, "Admin"), now, default);
        var carla = await repository.UpsertGoogleAsync(new GoogleIdentity("sub-h-carla", "h-carla@example.com", true, "Carla"), now, default);

        var bootstrapped = await repository.AsignarRolPorConfiguracionAsync(admin.Id, RolesAlerta.Administrador, now, default);
        Assert.Equal([RolesAlerta.Ciudadano, RolesAlerta.Administrador], bootstrapped!.Roles);
        await repository.AsignarRolPorConfiguracionAsync(admin.Id, RolesAlerta.Administrador, now, default); // no second row
        await repository.SetRolesAsync(carla.Id, [RolesAlerta.Ciudadano, RolesAlerta.Validador], admin.Id, now, default);
        await repository.SetRolesAsync(carla.Id, [RolesAlerta.Validador, RolesAlerta.Cuadrilla], admin.Id, now, default);
        await repository.MarcarEliminadaAsync(carla.Id, now, default);

        var adminText = admin.Id.ToString();
        Assert.Equal(
            [("Ciudadano", "Asignado", "sistema"), ("Administrador", "Asignado", "configuracion")],
            (await repository.HistorialRolesAsync(admin.Id, default))!.Select(h => (h.Rol, h.Accion, h.AsignadoPor)).ToArray());
        Assert.Equal(
            [("Ciudadano", "Asignado", "sistema"), ("Validador", "Asignado", adminText), ("Ciudadano", "Retirado", adminText), ("Cuadrilla", "Asignado", adminText),
             ("Validador", "Retirado", "sistema"), ("Cuadrilla", "Retirado", "sistema")],
            (await repository.HistorialRolesAsync(carla.Id, default))!.Select(h => (h.Rol, h.Accion, h.AsignadoPor)).ToArray());
        Assert.Null(await repository.HistorialRolesAsync(Guid.NewGuid(), default));
    }

    [SqlServerContainerFact]
    public async Task An_administrator_creates_a_local_team_account_once_per_local_user()
    {
        var repository = new SqlCuentaRepository(configuration);
        var now = DateTimeOffset.UtcNow;
        var admin = await repository.UpsertGoogleAsync(new GoogleIdentity("sub-l-admin", "l-admin@example.com", true, "Admin"), now, default);

        var (resultado, cuenta) = await repository.CrearCuentaLocalAsync(new AuthUser(2, "ana", "Ana", []), [RolesAlerta.Cuadrilla], admin.Id, now, default);
        var (again, none) = await repository.CrearCuentaLocalAsync(new AuthUser(2, "ana", "Ana", []), [RolesAlerta.Validador], admin.Id, now, default);

        Assert.Equal(VinculoLocalResultado.Vinculada, resultado);
        Assert.Null(cuenta!.GoogleSub);
        Assert.Null(cuenta.Email);
        Assert.Equal("Ana", cuenta.Nombre);
        Assert.Equal(2, cuenta.IdUsuarioLocal);
        Assert.Equal([RolesAlerta.Cuadrilla], cuenta.Roles);
        Assert.Equal(VinculoLocalResultado.LocalVinculadaAOtraCuenta, again);
        Assert.Null(none);
        Assert.Equal(cuenta.Id, (await repository.FindByUsuarioLocalAsync(2, default))!.Id);
    }

    [SqlServerContainerFact]
    public async Task An_administrator_creates_a_team_member_with_local_user_and_account_in_one_step_and_google_claims_it_by_email()
    {
        var repository = new SqlCuentaRepository(configuration);
        var now = DateTimeOffset.UtcNow;
        var admin = await repository.UpsertGoogleAsync(new GoogleIdentity("sub-i-admin", "i-admin@example.com", true, "Admin"), now, default);
        var integrante = new NuevoIntegrante("marta.rios@example.com", "Marta Ríos", "marta.rios@example.com", "Cuadrilla-Segura-2026!");

        var (resultado, cuenta, idUsuario) = await repository.CrearIntegranteAsync(integrante, [RolesAlerta.Cuadrilla], admin.Id, now, default);

        Assert.Equal(ResultadoIntegrante.Creado, resultado);
        Assert.Equal(("marta.rios@example.com", "Marta Ríos", (int?)idUsuario, (string?)null), (cuenta!.Email, cuenta.Nombre, cuenta.IdUsuarioLocal, cuenta.GoogleSub));
        Assert.Equal([RolesAlerta.Cuadrilla], cuenta.Roles);
        Assert.Equal(1, await Count($"SELECT COUNT(*) FROM dbo.CuentaRolesHistorial WHERE IdCuenta = @id AND Rol = 'Cuadrilla' AND Accion = 'Asignado' AND AsignadoPor = '{admin.Id.ToString().ToLowerInvariant()}'", cuenta.Id));
        Assert.Equal("1", await Scalar($"SELECT COUNT(*) FROM dbo.Usuarios WHERE IdUsuario = {idUsuario} AND Login = N'marta.rios@example.com' AND Nombre = N'Marta Ríos' AND Activo = 1 AND Iteraciones = {UserManagementService.PasswordIterations}"));

        // Duplicates change nothing.
        var usuarios = await Scalar("SELECT COUNT(*) FROM dbo.Usuarios");
        Assert.Equal(ResultadoIntegrante.LoginExistente, (await repository.CrearIntegranteAsync(integrante with { Email = "otra@example.com", Login = "MARTA.RIOS@example.com" }, [RolesAlerta.Cuadrilla], admin.Id, now, default)).Resultado);
        Assert.Equal(ResultadoIntegrante.EmailExistente, (await repository.CrearIntegranteAsync(integrante with { Email = "I-ADMIN@example.com", Login = "otro.login" }, [RolesAlerta.Cuadrilla], admin.Id, now, default)).Resultado);
        Assert.Equal(usuarios, await Scalar("SELECT COUNT(*) FROM dbo.Usuarios"));

        var cuadrillas = await repository.ListAsync(null, RolesAlerta.Cuadrilla, 1, 10, default);
        Assert.Equal(cuenta.Id, Assert.Single(cuadrillas.Items).Id);

        var google = await repository.UpsertGoogleAsync(new GoogleIdentity("sub-marta", "Marta.Rios@example.com", true, "Marta"), now, default);
        Assert.Equal(cuenta.Id, google.Id);
        Assert.Equal([RolesAlerta.Cuadrilla], google.Roles);
    }

    [SqlServerContainerFact]
    public async Task The_last_active_administrator_keeps_the_role_and_the_account()
    {
        var repository = new SqlCuentaRepository(configuration);
        var now = DateTimeOffset.UtcNow;
        var ilse = await repository.UpsertGoogleAsync(new GoogleIdentity("sub-u-ilse", "u-ilse@example.com", true, "Ilse"), now, default);
        var bruno = await repository.UpsertGoogleAsync(new GoogleIdentity("sub-u-bruno", "u-bruno@example.com", true, "Bruno"), now, default);
        await repository.AsignarRolPorConfiguracionAsync(ilse.Id, RolesAlerta.Administrador, now, default);

        Assert.True(await repository.EsUltimoAdministradorActivoAsync(ilse.Id, default));
        await Assert.ThrowsAsync<UltimoAdministradorException>(() => repository.SetRolesAsync(ilse.Id, [RolesAlerta.Ciudadano], bruno.Id, now, default));
        await Assert.ThrowsAsync<UltimoAdministradorException>(() => repository.MarcarEliminadaAsync(ilse.Id, now, default));
        Assert.Equal([RolesAlerta.Ciudadano, RolesAlerta.Administrador], (await repository.FindAsync(ilse.Id, default))!.Roles);
        Assert.Equal(EstadosCuenta.Activa, (await repository.FindAsync(ilse.Id, default))!.Estado);
        Assert.Equal(2, (await repository.HistorialRolesAsync(ilse.Id, default))!.Count);

        await repository.SetRolesAsync(bruno.Id, [RolesAlerta.Administrador], ilse.Id, now, default);
        Assert.False(await repository.EsUltimoAdministradorActivoAsync(ilse.Id, default));
        Assert.Equal([RolesAlerta.Ciudadano], (await repository.SetRolesAsync(ilse.Id, [RolesAlerta.Ciudadano], bruno.Id, now, default))!.Roles);
        Assert.True(await repository.EsUltimoAdministradorActivoAsync(bruno.Id, default));
    }

    [SqlServerContainerFact]
    public async Task A_geography_column_from_the_first_script_version_is_converted_to_geometry_keeping_the_points()
    {
        var repository = new SqlCuentaRepository(configuration);
        var cuenta = await repository.UpsertGoogleAsync(new GoogleIdentity("sub-geo", "geo@example.com", true, "Geo"), DateTimeOffset.UtcNow, default);
        Assert.Equal("geometry", await Scalar("SELECT t.name FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id WHERE c.object_id = OBJECT_ID(N'dbo.LugaresGuardados') AND c.name = N'Geom'"));

        // Recreate the table as the first version of the script did (geography), with one saved place.
        await Execute(configuration.GetConnectionString("MigrationDb")!, $"""
            ALTER TABLE dbo.SuscripcionesZona DROP CONSTRAINT FK_SuscripcionesZona_Lugares;
            DROP TABLE dbo.LugaresGuardados;
            CREATE TABLE dbo.LugaresGuardados (
                IdLugar UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_LugaresGuardados PRIMARY KEY,
                IdCuenta UNIQUEIDENTIFIER NOT NULL,
                Nombre NVARCHAR(100) NOT NULL,
                Geom geography NOT NULL,
                CeldaH3 BIGINT NOT NULL,
                RecibirAvisos BIT NOT NULL CONSTRAINT DF_LugaresGuardados_RecibirAvisos DEFAULT (1),
                FechaAlta DATETIME2 NOT NULL CONSTRAINT DF_LugaresGuardados_FechaAlta DEFAULT (SYSUTCDATETIME()),
                CONSTRAINT FK_LugaresGuardados_Cuentas FOREIGN KEY (IdCuenta) REFERENCES dbo.Cuentas(IdCuenta));
            INSERT dbo.LugaresGuardados (IdLugar, IdCuenta, Nombre, Geom, CeldaH3) VALUES (NEWID(), '{cuenta.Id}', N'Casa', geography::Point(-17.78, -63.18, 4326), 613196570331971583);
            ALTER TABLE dbo.SuscripcionesZona ADD CONSTRAINT FK_SuscripcionesZona_Lugares FOREIGN KEY (IdLugar) REFERENCES dbo.LugaresGuardados(IdLugar);
            """);

        var scripts = DatabaseScriptPath.Find() ?? throw new InvalidOperationException("ScriptDatabase not found.");
        for (var run = 0; run < 2; run++)
        {
            var result = await new DatabaseScriptRunner(configuration).RunAsync(scripts, "13_cuentas.sql");
            Assert.True(result.Succeeded, result.Message);
        }

        Assert.Equal("geometry", await Scalar("SELECT t.name FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id WHERE c.object_id = OBJECT_ID(N'dbo.LugaresGuardados') AND c.name = N'Geom'"));
        Assert.Equal("0", await Scalar("SELECT CAST(c.is_nullable AS INT) FROM sys.columns c WHERE c.object_id = OBJECT_ID(N'dbo.LugaresGuardados') AND c.name = N'Geom'"));
        Assert.Equal("4326 -63.18 -17.78", await Scalar("SELECT CONCAT(Geom.STSrid, ' ', Geom.STX, ' ', Geom.STY) FROM dbo.LugaresGuardados WHERE Nombre = N'Casa'"));
        Assert.Equal("1", await Scalar("SELECT COUNT(*) FROM sys.check_constraints WHERE name = N'CK_LugaresGuardados_Srid'"));
    }

    [SqlServerContainerFact]
    public async Task Deleting_an_account_removes_its_data_and_personal_data_but_keeps_other_accounts()
    {
        var repository = new SqlCuentaRepository(configuration);
        var step = new SqlDatosDeCuenta(configuration);
        var now = DateTimeOffset.UtcNow;
        var luis = await repository.UpsertGoogleAsync(new GoogleIdentity("sub-luis", "luis@example.com", true, "Luis"), now, default);
        var otra = await repository.UpsertGoogleAsync(new GoogleIdentity("sub-otra", "otra@example.com", true, "Otra"), now, default);
        await repository.VincularLocalAsync(luis.Id, 1, default);
        await AddOwnedData(luis.Id);
        await AddOwnedData(otra.Id);

        await step.EliminarAsync(luis.Id, now, default);
        await step.EliminarAsync(luis.Id, now, default); // idempotent
        Assert.True(await repository.MarcarEliminadaAsync(luis.Id, now, default));
        Assert.False(await repository.MarcarEliminadaAsync(luis.Id, now, default));

        foreach (var table in new[] { "LugaresGuardados", "SuscripcionesZona", "DispositivosPush", "NotificacionesEnviadas", "CuentaRoles" })
        {
            Assert.Equal(0, await Count($"SELECT COUNT(*) FROM dbo.{table} WHERE IdCuenta = @id", luis.Id));
            if (table != "CuentaRoles") Assert.Equal(1, await Count($"SELECT COUNT(*) FROM dbo.{table} WHERE IdCuenta = @id", otra.Id));
        }
        var deleted = await repository.FindAsync(luis.Id, default);
        Assert.Equal(EstadosCuenta.Eliminada, deleted!.Estado);
        Assert.Null(deleted.Email);
        Assert.Null(deleted.Nombre);
        Assert.Null(deleted.GoogleSub);
        Assert.Null(deleted.IdUsuarioLocal);
        Assert.NotNull(deleted.FechaEliminacion);
        Assert.Empty(deleted.Roles);
        Assert.Null(await repository.FindByUsuarioLocalAsync(1, default));

        var again = await repository.UpsertGoogleAsync(new GoogleIdentity("sub-luis", "luis@example.com", true, "Luis"), now, default);
        Assert.NotEqual(luis.Id, again.Id);
        Assert.Equal(VinculoLocalResultado.Vinculada, await repository.VincularLocalAsync(again.Id, 1, default));
    }
}
