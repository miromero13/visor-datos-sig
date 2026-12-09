using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Testcontainers.MsSql;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// ScriptDatabase/20_Notificaciones_Outbox.sql (after 11..19, each run twice) with <see cref="SqlBandejaNotificaciones"/>
/// and the retry claim of <see cref="SqlNotificacionRepository"/> against real SQL Server. CI only
/// (<see cref="SqlServerContainerFactAttribute"/>); skipped locally without Docker.
/// </summary>
public sealed class SqlBandejaNotificacionesTests : IAsyncLifetime
{
    private MsSqlContainer? container;
    private IConfiguration configuration = null!;
    private string database = null!;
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
            foreach (var script in new[] { "11_Red_Vial.sql", "12_Ruteo.sql", "13_cuentas.sql", "14_Incidentes.sql", "15_Notificaciones.sql", "16_Idempotencia_Incidentes.sql", "17_Cuadrillas.sql", "18_Analisis.sql", "19_Alerta_Lluvia.sql", "20_Notificaciones_Outbox.sql" })
            {
                var result = await new DatabaseScriptRunner(configuration).RunAsync(scripts, script);
                Assert.True(result.Succeeded, result.Message);
            }
        await Execute(database, $"INSERT dbo.Cuentas (IdCuenta, GoogleSub, Email, EmailVerificado, Nombre) VALUES ('{ana}', N'sub-ana', N'ana@example.com', 1, N'Ana');");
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
    public async Task Rows_survive_in_SQL_are_leased_retried_finished_and_purged()
    {
        var bandeja = new SqlBandejaNotificaciones(configuration);
        var incidente = Guid.NewGuid();
        var id = await bandeja.AgregarAsync(SolicitudNotificacion.DeIncidente(TiposNotificacion.ReportePendiente, incidente), T0, CancellationToken.None);

        // A new instance (a restarted API) reads the same row.
        var otra = new SqlBandejaNotificaciones(configuration);
        Assert.Empty(await otra.TomarAsync(T0.AddSeconds(-1), T0.AddMinutes(10), 10, CancellationToken.None));
        var tomado = Assert.Single(await otra.TomarAsync(T0, T0.AddMinutes(10), 10, CancellationToken.None));
        Assert.Equal((id, 1, TiposNotificacion.ReportePendiente, (Guid?)incidente), (tomado.IdTrabajo, tomado.Intentos, tomado.Solicitud.Tipo, tomado.Solicitud.IdIncidente));
        // Leased: nobody else takes it until the lease ends.
        Assert.Empty(await bandeja.TomarAsync(T0.AddMinutes(9), T0.AddMinutes(20), 10, CancellationToken.None));
        Assert.Equal(2, Assert.Single(await bandeja.TomarAsync(T0.AddMinutes(10), T0.AddMinutes(20), 10, CancellationToken.None)).Intentos);

        await bandeja.ReprogramarAsync(id, T0.AddMinutes(30), "Fallido", CancellationToken.None);
        Assert.Equal("Fallido", await Scalar($"SELECT UltimoError FROM dbo.NotificacionesPendientes WHERE IdTrabajo = {id};"));
        Assert.Empty(await bandeja.TomarAsync(T0.AddMinutes(29), T0.AddMinutes(40), 10, CancellationToken.None));
        Assert.Equal(3, Assert.Single(await bandeja.TomarAsync(T0.AddMinutes(30), T0.AddMinutes(40), 10, CancellationToken.None)).Intentos);

        await bandeja.FinalizarAsync(id, EstadosTrabajoNotificacion.Completado, T0.AddMinutes(31), null, CancellationToken.None);
        Assert.Equal(EstadosTrabajoNotificacion.Completado, await Scalar($"SELECT Estado FROM dbo.NotificacionesPendientes WHERE IdTrabajo = {id};"));
        Assert.Empty(await bandeja.TomarAsync(T0.AddDays(1), T0.AddDays(2), 10, CancellationToken.None));

        Assert.Equal(0, await bandeja.PurgarAsync(T0.AddMinutes(31), CancellationToken.None));
        Assert.Equal(1, await bandeja.PurgarAsync(T0.AddMinutes(32), CancellationToken.None));
        Assert.Equal(0, Convert.ToInt32(await Scalar("SELECT COUNT(*) FROM dbo.NotificacionesPendientes;")));
    }

    [SqlServerContainerFact]
    public async Task The_rain_alert_payload_round_trips_and_invalid_json_is_rejected()
    {
        var bandeja = new SqlBandejaNotificaciones(configuration);
        var alerta = SolicitudNotificacion.DeAlertaLluvia(7, NivelesAlertaLluvia.Naranja, 42.5m, [617700000000000001L, 617700000000000002L]);
        await bandeja.AgregarAsync(alerta, T0, CancellationToken.None);
        var tomado = Assert.Single(await bandeja.TomarAsync(T0, T0.AddMinutes(10), 10, CancellationToken.None)).Solicitud;
        Assert.Equal((TiposNotificacion.AlertaLluvia, 7, NivelesAlertaLluvia.Naranja, 42.5m), (tomado.Tipo, tomado.IdAlerta, tomado.Nivel, tomado.PrecipitacionMm));
        Assert.Equal([617700000000000001L, 617700000000000002L], tomado.Celdas);

        await Assert.ThrowsAsync<SqlException>(() => Execute(database,
            "INSERT dbo.NotificacionesPendientes (Tipo, Datos, ProximoIntento, FechaCreacion) VALUES ('X', N'no es json', SYSUTCDATETIME(), SYSUTCDATETIME());"));
    }

    [SqlServerContainerFact]
    public async Task A_failed_claim_can_be_claimed_again_but_any_other_result_cannot()
    {
        var repo = new SqlNotificacionRepository(configuration);
        var incidente = Guid.NewGuid();
        var id = await repo.ReclamarAsync(TiposNotificacion.ReportePendiente, ana, incidente, T0, CancellationToken.None);
        Assert.NotNull(id);
        Assert.Null(await repo.ReclamarAsync(TiposNotificacion.ReportePendiente, ana, incidente, T0, CancellationToken.None)); // Pendiente: never twice

        await repo.RegistrarResultadoAsync(id!.Value, ResultadosNotificacion.Fallido, CancellationToken.None);
        Assert.Equal(id, await repo.ReclamarAsync(TiposNotificacion.ReportePendiente, ana, incidente, T0.AddMinutes(1), CancellationToken.None));
        Assert.Equal(ResultadosNotificacion.Pendiente, await Scalar($"SELECT Resultado FROM dbo.NotificacionesEnviadas WHERE IdNotificacion = {id};"));

        await repo.RegistrarResultadoAsync(id.Value, ResultadosNotificacion.Enviado, CancellationToken.None);
        Assert.Null(await repo.ReclamarAsync(TiposNotificacion.ReportePendiente, ana, incidente, T0.AddMinutes(2), CancellationToken.None));

        var alerta = await repo.ReclamarSinIncidenteAsync("AlertaLluvia:7", ana, T0, CancellationToken.None);
        await repo.RegistrarResultadoAsync(alerta!.Value, ResultadosNotificacion.Fallido, CancellationToken.None);
        Assert.Equal(alerta, await repo.ReclamarSinIncidenteAsync("AlertaLluvia:7", ana, T0.AddMinutes(1), CancellationToken.None));
        Assert.Equal(1, Convert.ToInt32(await Scalar("SELECT COUNT(*) FROM dbo.NotificacionesEnviadas WHERE Tipo = 'AlertaLluvia:7';")));
    }
}
