using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Testcontainers.MsSql;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// ScriptDatabase/24_Cuadrillas_Posiciones.sql (after 13 and 17, each run twice) with <see cref="SqlPosicionCuadrillaRepository"/>,
/// against a real SQL Server. CI only (see <see cref="SqlServerContainerFactAttribute"/>); locally they are reported as
/// skipped and need no Docker.
/// </summary>
public sealed class SqlPosicionCuadrillaRepositoryTests : IAsyncLifetime
{
    private MsSqlContainer? container;
    private IConfiguration configuration = null!;
    private string database = null!;
    private readonly Guid ana = Guid.NewGuid();
    private readonly Guid beto = Guid.NewGuid();
    private readonly Guid suspendida = Guid.NewGuid();
    private readonly Guid validador = Guid.NewGuid();
    private static readonly DateTimeOffset T0 = DateTimeOffset.Parse("2026-12-10T12:00:00Z");
    private static readonly TimeSpan Cinco = TimeSpan.FromSeconds(5);

    public async Task InitializeAsync()
    {
        if (!SqlServerContainerFactAttribute.Enabled) return;
        container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();
        await container.StartAsync();
        var master = new SqlConnectionStringBuilder(container.GetConnectionString()) { InitialCatalog = "master" }.ConnectionString;
        await Execute(master, "CREATE DATABASE VisorDatosSIG;");
        database = new SqlConnectionStringBuilder(master) { InitialCatalog = "VisorDatosSIG" }.ConnectionString;
        await Execute(database, """
            CREATE TABLE dbo.Usuarios(
                IdUsuario INT IDENTITY PRIMARY KEY, Login NVARCHAR(50) NOT NULL UNIQUE, Nombre NVARCHAR(120) NOT NULL,
                PasswordHash VARBINARY(32) NOT NULL, PasswordSalt VARBINARY(32) NOT NULL, Iteraciones INT NOT NULL, Activo BIT NOT NULL);
            """);
        configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:MigrationDb"] = database }).Build();
        var scripts = DatabaseScriptPath.Find() ?? throw new InvalidOperationException("ScriptDatabase not found.");
        for (var run = 0; run < 2; run++)
            foreach (var script in new[] { "11_Red_Vial.sql", "12_Ruteo.sql", "13_cuentas.sql", "14_Incidentes.sql", "15_Notificaciones.sql", "16_Idempotencia_Incidentes.sql", "17_Cuadrillas.sql", "24_Cuadrillas_Posiciones.sql" })
            {
                var result = await new DatabaseScriptRunner(configuration).RunAsync(scripts, script);
                Assert.True(result.Succeeded, result.Message);
            }
        await Execute(database, $"""
            INSERT dbo.Cuentas (IdCuenta, GoogleSub, Email, EmailVerificado, Nombre) VALUES
                ('{ana}', N'sub-ana', N'ana@example.com', 1, N'Ana'), ('{beto}', N'sub-beto', N'beto@example.com', 1, N'Beto'),
                ('{validador}', N'sub-val', N'val@example.com', 1, N'Val');
            INSERT dbo.Cuentas (IdCuenta, GoogleSub, Email, EmailVerificado, Nombre, Estado) VALUES ('{suspendida}', N'sub-susp', N'susp@example.com', 1, N'Aaron', 'Suspendida');
            INSERT dbo.CuentaRoles (IdCuenta, Rol) VALUES ('{ana}', 'Cuadrilla'), ('{beto}', 'Cuadrilla'), ('{suspendida}', 'Cuadrilla'), ('{validador}', 'Validador');
            """);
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

    private async Task<int> Cantidad(Guid? cuenta = null)
    {
        await using var connection = new SqlConnection(database);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = cuenta is null ? "SELECT COUNT(*) FROM dbo.PosicionesCuadrilla" : $"SELECT COUNT(*) FROM dbo.PosicionesCuadrilla WHERE IdCuenta = '{cuenta}'";
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private static PosicionCuadrilla Punto(Guid cuenta, DateTimeOffset recepcion, string turno = TurnosCuadrilla.Activo, int cola = 0, double lat = -17.78) =>
        new(cuenta, lat, -63.18, 8.5, 90, 4.2, recepcion.ToOffset(TimeSpan.FromHours(-4)), recepcion, cola, turno);

    [SqlServerContainerFact]
    public async Task One_point_per_account_every_5_seconds_except_the_end_of_shift()
    {
        var repo = new SqlPosicionCuadrillaRepository(configuration);

        Assert.True(await repo.RegistrarAsync(Punto(ana, T0), Cinco, CancellationToken.None));
        Assert.True(await repo.RegistrarAsync(Punto(beto, T0), Cinco, CancellationToken.None));
        Assert.False(await repo.RegistrarAsync(Punto(ana, T0.AddMilliseconds(4999)), Cinco, CancellationToken.None));
        Assert.True(await repo.RegistrarAsync(Punto(ana, T0.AddSeconds(5)), Cinco, CancellationToken.None));
        Assert.True(await repo.RegistrarAsync(Punto(ana, T0.AddSeconds(6), TurnosCuadrilla.Fin), Cinco, CancellationToken.None));
        Assert.Equal(3, await Cantidad(ana));

        // Simultaneous points of one account store one.
        var resultados = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => repo.RegistrarAsync(Punto(beto, T0.AddMinutes(1)), Cinco, CancellationToken.None)));
        Assert.Single(resultados, r => r);
        Assert.Equal(2, await Cantidad(beto));
    }

    [SqlServerContainerFact]
    public async Task The_crews_on_shift_are_the_active_ones_with_the_role_whose_last_point_is_recent_and_not_the_end_of_shift()
    {
        var repo = new SqlPosicionCuadrillaRepository(configuration);
        await repo.RegistrarAsync(Punto(ana, T0, cola: 1), Cinco, CancellationToken.None);
        await repo.RegistrarAsync(Punto(ana, T0.AddMinutes(1), cola: 2, lat: -17.79), Cinco, CancellationToken.None);
        await repo.RegistrarAsync(Punto(beto, T0), Cinco, CancellationToken.None);
        await repo.RegistrarAsync(Punto(beto, T0.AddMinutes(2), TurnosCuadrilla.Fin), Cinco, CancellationToken.None);
        await repo.RegistrarAsync(Punto(suspendida, T0), Cinco, CancellationToken.None);
        await repo.RegistrarAsync(Punto(validador, T0), Cinco, CancellationToken.None);

        var esperado = new UltimaPosicionCuadrilla(ana, "Ana", -17.79, -63.18, T0.AddMinutes(1), 2);
        Assert.Equal([esperado], await repo.ListarEnTurnoAsync(T0.AddMinutes(1), null, CancellationToken.None));
        Assert.Equal([esperado], await repo.ListarEnTurnoAsync(T0, ana, CancellationToken.None));
        Assert.Empty(await repo.ListarEnTurnoAsync(T0, beto, CancellationToken.None));
        Assert.Empty(await repo.ListarEnTurnoAsync(T0.AddMinutes(1).AddMilliseconds(1), null, CancellationToken.None));

        // A new shift lists the crew again.
        await repo.RegistrarAsync(Punto(beto, T0.AddMinutes(3)), Cinco, CancellationToken.None);
        Assert.Equal([ana, beto], (await repo.ListarEnTurnoAsync(T0, null, CancellationToken.None)).Select(u => u.IdCuenta));
    }

    [SqlServerContainerFact]
    public async Task The_purge_deletes_points_before_the_cutoff_and_account_deletion_deletes_the_account_points()
    {
        var repo = new SqlPosicionCuadrillaRepository(configuration);
        await repo.RegistrarAsync(Punto(ana, T0.AddMilliseconds(-10)), Cinco, CancellationToken.None);
        await repo.RegistrarAsync(Punto(ana, T0.AddSeconds(10)), Cinco, CancellationToken.None);
        await repo.RegistrarAsync(Punto(beto, T0.AddSeconds(10)), Cinco, CancellationToken.None);

        Assert.Equal(1, await repo.PurgarAsync(T0, CancellationToken.None));
        Assert.Equal(0, await repo.PurgarAsync(T0, CancellationToken.None));
        Assert.Equal(2, await Cantidad());

        await repo.BorrarDeCuentaAsync(ana, CancellationToken.None);
        await repo.BorrarDeCuentaAsync(ana, CancellationToken.None);
        Assert.Equal((0, 1), (await Cantidad(ana), await Cantidad(beto)));
    }
}
