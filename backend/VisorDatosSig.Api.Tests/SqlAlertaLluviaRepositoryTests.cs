using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Testcontainers.MsSql;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// ScriptDatabase/19_Alerta_Lluvia.sql (after 11..18, each run twice) with <see cref="SqlAlertaLluviaRepository"/>,
/// <see cref="SqlRedDrenajeRepository"/> and <see cref="SqlNotificacionRepository.ReclamarSinIncidenteAsync"/> against
/// real SQL Server. CI only (<see cref="SqlServerContainerFactAttribute"/>); skipped locally without Docker.
/// </summary>
public sealed class SqlAlertaLluviaRepositoryTests : IAsyncLifetime
{
    private MsSqlContainer? container;
    private IConfiguration configuration = null!;
    private string database = null!;
    private readonly Guid admin = Guid.NewGuid();
    private readonly Guid ana = Guid.NewGuid();
    private static readonly DateTimeOffset T0 = DateTimeOffset.Parse("2026-12-09T15:00:00Z");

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
            foreach (var script in new[] { "11_Red_Vial.sql", "12_Ruteo.sql", "13_cuentas.sql", "14_Incidentes.sql", "15_Notificaciones.sql", "16_Idempotencia_Incidentes.sql", "17_Cuadrillas.sql", "18_Analisis.sql", "19_Alerta_Lluvia.sql" })
            {
                var result = await new DatabaseScriptRunner(configuration).RunAsync(scripts, script);
                Assert.True(result.Succeeded, result.Message);
            }
        await Execute(database, $"""
            INSERT dbo.Cuentas (IdCuenta, GoogleSub, Email, EmailVerificado, Nombre) VALUES
                ('{admin}', N'sub-admin', N'admin@example.com', 1, N'Admin'),
                ('{ana}', N'sub-ana', N'ana@example.com', 1, N'Ana');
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

    private async Task<object?> Scalar(string sql)
    {
        await using var connection = new SqlConnection(database);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync();
    }

    [SqlServerContainerFact]
    public async Task Thresholds_seed_null_require_source_and_alerts_round_trip()
    {
        var repo = new SqlAlertaLluviaRepository(configuration);
        var iniciales = await repo.ListarUmbralesAsync(CancellationToken.None);
        Assert.Equal(["Amarilla", "Naranja", "Roja"], iniciales.Select(u => u.Nivel));
        Assert.All(iniciales, u => { Assert.Null(u.UmbralMm); Assert.Null(u.Fuente); Assert.False(u.Calibrado); });

        // DB CHECK constraint rejects a threshold without a source.
        await Assert.ThrowsAsync<SqlException>(() =>
            Execute(database, "UPDATE dbo.UmbralesAlertaLluvia SET UmbralMm = 30, Fuente = NULL WHERE Nivel = 'Amarilla';"));

        var actualizados = new[]
        {
            iniciales[0] with { UmbralMm = 30m, Fuente = "Registro histórico tormentas SCZ", FechaCalibracion = new DateOnly(2026, 12, 1), ActualizadoPor = admin, FechaActualizacion = T0 },
            iniciales[1],
            iniciales[2]
        };
        await repo.GuardarUmbralesAsync(actualizados, CancellationToken.None);
        var leidos = await repo.ListarUmbralesAsync(CancellationToken.None);
        Assert.True(leidos[0].Calibrado);
        Assert.Equal(30m, leidos[0].UmbralMm);
        Assert.Equal("Registro histórico tormentas SCZ", leidos[0].Fuente);

        var guardada = await repo.InsertarAlertaAsync(
            new AlertaLluvia(0, T0, AlertaLluviaOptions.FuenteOpenMeteo, 12.5m, 35.2m, 14.1m, NivelesAlertaLluvia.Amarilla, 30m, "Registro histórico tormentas SCZ", T0, T0.AddHours(24)),
            CancellationToken.None);
        Assert.True(guardada.IdAlerta > 0);
        var ultima = await repo.ObtenerUltimaAsync(CancellationToken.None);
        Assert.Equal(guardada, ultima);
    }

    [SqlServerContainerFact]
    public async Task Drainage_lines_and_rain_alert_notification_deduplication_work_with_account_deletion()
    {
        await Execute(database, """
            INSERT dbo.RedDrenaje (IdDrenaje, OsmWayId, Tipo, Nombre, Geom)
            VALUES (50001, 5, 'Canal', N'Canal Isuto', geometry::STGeomFromText('LINESTRING(-63.19 -17.78, -63.18 -17.78, -63.17 -17.78)', 4326));
            """);
        var drenajes = await new SqlRedDrenajeRepository(configuration).ListarAsync(CancellationToken.None);
        var canal = Assert.Single(drenajes);
        Assert.Equal((50001L, "Canal", "Canal Isuto"), (canal.IdDrenaje, canal.Tipo, canal.Nombre));
        Assert.Equal(-17.78, canal.Lat, 4);
        Assert.Equal(-63.18, canal.Lon, 4);

        var notif = new SqlNotificacionRepository(configuration);
        var id1 = await notif.ReclamarSinIncidenteAsync("AlertaLluvia:7", ana, T0, CancellationToken.None);
        var dup = await notif.ReclamarSinIncidenteAsync("AlertaLluvia:7", ana, T0.AddMinutes(1), CancellationToken.None);
        var otra = await notif.ReclamarSinIncidenteAsync("AlertaLluvia:8", ana, T0.AddMinutes(2), CancellationToken.None);
        Assert.NotNull(id1);
        Assert.Null(dup);
        Assert.NotNull(otra);

        await new SqlDatosDeCuenta(configuration).EliminarAsync(ana, T0.AddMinutes(3), CancellationToken.None);
        Assert.Equal(0, await Scalar($"SELECT COUNT(*) FROM dbo.NotificacionesEnviadas WHERE IdCuenta = '{ana}'"));
    }
}
