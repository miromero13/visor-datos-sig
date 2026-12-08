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
            INSERT dbo.LugaresGuardados (IdLugar, IdCuenta, Nombre, Geom, CeldaH3) VALUES (@lugar, @id, N'Casa', geography::Point(-17.78, -63.18, 4326), 613196570331971583);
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

        var page = await repository.ListAsync("luis", 1, 10, default);
        Assert.Equal(1, page.Total);
        Assert.Equal(luis.Id, Assert.Single(page.Items).Id);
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
