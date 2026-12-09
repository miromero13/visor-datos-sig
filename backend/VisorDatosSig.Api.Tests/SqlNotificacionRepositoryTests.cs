using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Testcontainers.MsSql;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// ScriptDatabase/15_Notificaciones.sql (after 11 to 14, each run twice) with the SQL repositories of Etapa 8 and the
/// account deletion step <see cref="SqlDatosDeCuenta"/>, against a real SQL Server. CI only
/// (see <see cref="SqlServerContainerFactAttribute"/>); locally they are reported as skipped and need no Docker.
/// </summary>
public sealed class SqlNotificacionRepositoryTests : IAsyncLifetime
{
    private MsSqlContainer? container;
    private IConfiguration configuration = null!;
    private string database = null!;
    private readonly Guid ana = Guid.NewGuid();
    private readonly Guid beto = Guid.NewGuid();
    private readonly Guid validador = Guid.NewGuid();
    private readonly Guid suspendida = Guid.NewGuid();
    private static readonly DateTimeOffset T0 = DateTimeOffset.Parse("2026-12-09T12:00:00Z");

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
            foreach (var script in new[] { "11_Red_Vial.sql", "12_Ruteo.sql", "13_cuentas.sql", "14_Incidentes.sql", "15_Notificaciones.sql" })
            {
                var result = await new DatabaseScriptRunner(configuration).RunAsync(scripts, script);
                Assert.True(result.Succeeded, result.Message);
            }
        await Execute(database, $"""
            INSERT dbo.Cuentas (IdCuenta, GoogleSub, Email, EmailVerificado, Nombre) VALUES
                ('{ana}', N'sub-ana', N'ana@example.com', 1, N'Ana'), ('{beto}', N'sub-beto', N'beto@example.com', 1, N'Beto'),
                ('{validador}', N'sub-val', N'val@example.com', 1, N'Val');
            INSERT dbo.Cuentas (IdCuenta, GoogleSub, Email, EmailVerificado, Nombre, Estado) VALUES ('{suspendida}', N'sub-sus', N'sus@example.com', 1, N'Sus', 'Suspendida');
            INSERT dbo.CuentaRoles (IdCuenta, Rol) VALUES ('{ana}', 'Ciudadano'), ('{beto}', 'Ciudadano'), ('{validador}', 'Validador'), ('{suspendida}', 'Validador');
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

    private static LugarGuardado Lugar(Guid cuenta, string nombre, long celda, bool avisos = true, DateTimeOffset? fecha = null) =>
        new(Guid.NewGuid(), cuenta, nombre, -17.7801, -63.179, celda, avisos, fecha ?? T0);

    [SqlServerContainerFact]
    public async Task Places_are_stored_as_geometry_4326_limited_per_account_and_found_by_cell()
    {
        var repo = new SqlLugarRepository(configuration);
        var casa = Lugar(ana, "Casa", 617_733_123_456_789_000);
        Assert.True(await repo.AgregarAsync(casa, 2, CancellationToken.None));
        Assert.True(await repo.AgregarAsync(Lugar(ana, "Trabajo", 2, avisos: false, fecha: T0.AddMinutes(1)), 2, CancellationToken.None));
        Assert.False(await repo.AgregarAsync(Lugar(ana, "Tercero", 3), 2, CancellationToken.None));
        Assert.True(await repo.AgregarAsync(Lugar(beto, "Casa", 617_733_123_456_789_000), 2, CancellationToken.None));
        Assert.True(await repo.AgregarAsync(Lugar(suspendida, "Casa", 617_733_123_456_789_000), 2, CancellationToken.None));

        var propios = await repo.ListarDeCuentaAsync(ana, CancellationToken.None);
        Assert.Equal(["Casa", "Trabajo"], propios.Select(l => l.Nombre));
        Assert.Equal(casa, propios[0]);
        Assert.Equal(4326, Convert.ToInt32(await Scalar($"SELECT Geom.STSrid FROM dbo.LugaresGuardados WHERE IdLugar = '{casa.IdLugar}'")));
        Assert.Equal(-63.179, Convert.ToDouble(await Scalar($"SELECT Geom.STX FROM dbo.LugaresGuardados WHERE IdLugar = '{casa.IdLugar}'")), 6);

        // Active accounts with notices on, once each.
        Assert.Equal(new[] { ana, beto }.Order(), (await repo.ListarCuentasConAvisosEnCeldasAsync([617_733_123_456_789_000, 2], CancellationToken.None)).Order());
        Assert.Empty(await repo.ListarCuentasConAvisosEnCeldasAsync([2], CancellationToken.None));
        Assert.Empty(await repo.ListarCuentasConAvisosEnCeldasAsync([], CancellationToken.None));

        await Execute(database, $"INSERT dbo.SuscripcionesZona (IdSuscripcion, IdCuenta, CeldaH3, IdLugar, Tipo) VALUES (NEWID(), '{ana}', 1, '{casa.IdLugar}', 'Lluvia');");
        Assert.False(await repo.EliminarAsync(beto, casa.IdLugar, CancellationToken.None));
        Assert.True(await repo.EliminarAsync(ana, casa.IdLugar, CancellationToken.None));
        Assert.False(await repo.EliminarAsync(ana, casa.IdLugar, CancellationToken.None));
        Assert.Equal(0, await Scalar($"SELECT COUNT(*) FROM dbo.SuscripcionesZona WHERE IdLugar = '{casa.IdLugar}'"));
    }

    [SqlServerContainerFact]
    public async Task A_token_is_unique_and_registering_it_again_moves_it_to_the_current_account()
    {
        var repo = new SqlDispositivoPushRepository(configuration);
        var (nuevo, creado) = await repo.RegistrarAsync(ana, "token-1", "Android", false, T0, CancellationToken.None);
        Assert.True(creado);
        Assert.Equal((ana, "token-1", "Android", T0, true, false), (nuevo.IdCuenta, nuevo.TokenFcm, nuevo.Plataforma, nuevo.FechaRegistro, nuevo.Activo, nuevo.AvisosPendientes));
        await repo.DesactivarAsync([nuevo.IdDispositivo], CancellationToken.None);

        var (movido, creadoOtraVez) = await repo.RegistrarAsync(beto, "token-1", "Web", true, T0.AddHours(1), CancellationToken.None);

        Assert.False(creadoOtraVez);
        Assert.Equal((nuevo.IdDispositivo, beto, "Web", true, true, (DateTimeOffset?)T0.AddHours(1)), (movido.IdDispositivo, movido.IdCuenta, movido.Plataforma, movido.Activo, movido.AvisosPendientes, movido.UltimoUso));
        Assert.Equal(1, await Scalar("SELECT COUNT(*) FROM dbo.DispositivosPush WHERE TokenFcm = N'token-1'"));
        Assert.Empty(await repo.ListarActivosDeCuentasAsync([ana], CancellationToken.None));
        Assert.Equal([movido.IdDispositivo], (await repo.ListarActivosDeCuentasAsync([beto, ana], CancellationToken.None)).Select(d => d.IdDispositivo));
        Assert.Empty(await repo.ListarActivosDeCuentasAsync([], CancellationToken.None));

        await repo.MarcarUsoAsync([movido.IdDispositivo], T0.AddHours(2), CancellationToken.None);
        Assert.Equal(T0.AddHours(2), (await repo.ListarActivosDeCuentasAsync([beto], CancellationToken.None))[0].UltimoUso);
        Assert.False(await repo.EliminarAsync(ana, movido.IdDispositivo, CancellationToken.None));
        Assert.True(await repo.EliminarAsync(beto, movido.IdDispositivo, CancellationToken.None));
        Assert.Equal(0, await Scalar("SELECT COUNT(*) FROM dbo.DispositivosPush"));
    }

    [SqlServerContainerFact]
    public async Task Only_active_validators_with_the_opt_in_receive_pending_reports()
    {
        var repo = new SqlDispositivoPushRepository(configuration);
        var (conAviso, _) = await repo.RegistrarAsync(validador, "token-val", "Android", true, T0, CancellationToken.None);
        await repo.RegistrarAsync(validador, "token-val-2", "Android", false, T0, CancellationToken.None);
        await repo.RegistrarAsync(ana, "token-ana", "Android", true, T0, CancellationToken.None);
        await repo.RegistrarAsync(suspendida, "token-sus", "Android", true, T0, CancellationToken.None);
        var (inactivo, _) = await repo.RegistrarAsync(validador, "token-val-3", "Android", true, T0, CancellationToken.None);
        await repo.DesactivarAsync([inactivo.IdDispositivo], CancellationToken.None);

        var lista = await repo.ListarActivosDeValidadoresAsync(CancellationToken.None);

        Assert.Equal([conAviso.IdDispositivo], lista.Select(d => d.IdDispositivo));
    }

    [SqlServerContainerFact]
    public async Task A_notification_is_claimed_once_per_type_account_and_incident()
    {
        var incidente = Guid.NewGuid();
        await new SqlIncidenteRepository(configuration).InsertarAsync(new Incidente(incidente, "AC-00000-00009", 6, EstadosIncidente.Validado, -17.78, -63.18, 1, null, null, null, OrigenesIncidente.Ciudadano, beto, null, T0), CancellationToken.None);
        var repo = new SqlNotificacionRepository(configuration);

        var id = await repo.ReclamarAsync(TiposNotificacion.IncidenteCerca, ana, incidente, T0, CancellationToken.None);
        var otraVez = await repo.ReclamarAsync(TiposNotificacion.IncidenteCerca, ana, incidente, T0.AddMinutes(1), CancellationToken.None);
        var otroTipo = await repo.ReclamarAsync(TiposNotificacion.ReportePendiente, ana, incidente, T0, CancellationToken.None);
        await repo.RegistrarResultadoAsync(id!.Value, ResultadosNotificacion.Enviado, CancellationToken.None);

        Assert.Null(otraVez);
        Assert.NotNull(otroTipo);
        Assert.Equal("Enviado", await Scalar($"SELECT Resultado FROM dbo.NotificacionesEnviadas WHERE IdNotificacion = {id}"));
        Assert.Equal(2, await Scalar($"SELECT COUNT(*) FROM dbo.NotificacionesEnviadas WHERE IdIncidente = '{incidente}'"));
    }

    [SqlServerContainerFact]
    public async Task Expired_photos_are_listed_oldest_first_and_marking_touches_only_FotoEliminadaEn()
    {
        var incidentes = new SqlIncidenteRepository(configuration);
        var vieja = new Incidente(Guid.NewGuid(), "AC-00000-00001", 6, EstadosIncidente.Validado, -17.78, -63.18, 1, "texto", "incidente_a.jpg", null, OrigenesIncidente.Ciudadano, ana, null, T0.AddDays(-100));
        var limite = new Incidente(Guid.NewGuid(), "AC-00000-00002", 6, EstadosIncidente.Pendiente, -17.78, -63.18, 1, null, "incidente_b.jpg", null, OrigenesIncidente.Ciudadano, ana, null, T0.AddDays(-90));
        var nueva = new Incidente(Guid.NewGuid(), "AC-00000-00003", 6, EstadosIncidente.Pendiente, -17.78, -63.18, 1, null, "incidente_c.jpg", null, OrigenesIncidente.Ciudadano, ana, null, T0.AddDays(-89));
        var sinFoto = new Incidente(Guid.NewGuid(), "AC-00000-00004", 6, EstadosIncidente.Pendiente, -17.78, -63.18, 1, null, null, null, OrigenesIncidente.Ciudadano, ana, null, T0.AddDays(-200));
        foreach (var i in new[] { vieja, limite, nueva, sinFoto }) await incidentes.InsertarAsync(i, CancellationToken.None);
        var repo = new SqlIncidenteFotosRepository(configuration);

        var vencidas = await repo.ListarVencidasAsync(T0.AddDays(-90), 10, CancellationToken.None);
        Assert.Equal([new FotoVencida(vieja.IdIncidente, "incidente_a.jpg"), new FotoVencida(limite.IdIncidente, "incidente_b.jpg")], vencidas);
        Assert.Single(await repo.ListarVencidasAsync(T0.AddDays(-90), 1, CancellationToken.None));

        Assert.True(await repo.MarcarFotoEliminadaAsync(vieja.IdIncidente, T0, CancellationToken.None));
        Assert.False(await repo.MarcarFotoEliminadaAsync(vieja.IdIncidente, T0.AddDays(1), CancellationToken.None));
        Assert.Equal(vieja with { FotoEliminadaEn = T0 }, await incidentes.ObtenerAsync(vieja.IdIncidente, CancellationToken.None));
        Assert.Equal([limite.IdIncidente], (await repo.ListarVencidasAsync(T0.AddDays(-90), 10, CancellationToken.None)).Select(f => f.Id));
    }

    [SqlServerContainerFact]
    public async Task Account_deletion_removes_places_devices_subscriptions_and_notifications_of_the_account_only_V21()
    {
        var lugares = new SqlLugarRepository(configuration);
        var dispositivos = new SqlDispositivoPushRepository(configuration);
        var notificaciones = new SqlNotificacionRepository(configuration);
        var incidente = Guid.NewGuid();
        await new SqlIncidenteRepository(configuration).InsertarAsync(new Incidente(incidente, "AC-00000-00010", 6, EstadosIncidente.Validado, -17.78, -63.18, 1, null, null, null, OrigenesIncidente.Ciudadano, ana, null, T0), CancellationToken.None);
        var casa = Lugar(ana, "Casa", 1);
        await lugares.AgregarAsync(casa, 10, CancellationToken.None);
        await lugares.AgregarAsync(Lugar(beto, "Casa", 1), 10, CancellationToken.None);
        await Execute(database, $"INSERT dbo.SuscripcionesZona (IdSuscripcion, IdCuenta, CeldaH3, IdLugar, Tipo) VALUES (NEWID(), '{ana}', 1, '{casa.IdLugar}', 'Incidentes');");
        await dispositivos.RegistrarAsync(ana, "token-ana", "Android", true, T0, CancellationToken.None);
        await dispositivos.RegistrarAsync(beto, "token-beto", "Android", false, T0, CancellationToken.None);
        await notificaciones.ReclamarAsync(TiposNotificacion.IncidenteCerca, ana, incidente, T0, CancellationToken.None);
        await notificaciones.ReclamarAsync(TiposNotificacion.IncidenteCerca, beto, incidente, T0, CancellationToken.None);

        await new SqlDatosDeCuenta(configuration).EliminarAsync(ana, T0, CancellationToken.None);
        await new SqlDatosDeCuenta(configuration).EliminarAsync(ana, T0, CancellationToken.None); // idempotent

        foreach (var tabla in new[] { "LugaresGuardados", "DispositivosPush", "SuscripcionesZona", "NotificacionesEnviadas" })
            Assert.Equal(0, await Scalar($"SELECT COUNT(*) FROM dbo.{tabla} WHERE IdCuenta = '{ana}'"));
        Assert.Single(await lugares.ListarDeCuentaAsync(beto, CancellationToken.None));
        Assert.Single(await dispositivos.ListarActivosDeCuentasAsync([beto], CancellationToken.None));
        Assert.Equal(1, await Scalar($"SELECT COUNT(*) FROM dbo.NotificacionesEnviadas WHERE IdCuenta = '{beto}'"));
    }

    [SqlServerContainerFact]
    public async Task Reporter_state_changes_are_claimed_per_state_and_skip_suspended_accounts()
    {
        var dispositivos = new SqlDispositivoPushRepository(configuration);
        var notificaciones = new SqlNotificacionRepository(configuration);
        var incidente = Guid.NewGuid();
        await new SqlIncidenteRepository(configuration).InsertarAsync(new Incidente(incidente, "AC-00000-00011", 6, EstadosIncidente.Validado, -17.78, -63.18, 1, null, null, null, OrigenesIncidente.Ciudadano, ana, null, T0), CancellationToken.None);
        await dispositivos.RegistrarAsync(ana, "token-ana-estado", "Android", false, T0, CancellationToken.None);
        await dispositivos.RegistrarAsync(suspendida, "token-sus-estado", "Android", false, T0, CancellationToken.None);

        // Active-account filter on ListarActivosDeCuentasAsync excludes suspended accounts.
        var activos = await dispositivos.ListarActivosDeCuentasAsync([ana, suspendida], CancellationToken.None);
        Assert.Equal([ana], activos.Select(d => d.IdCuenta));

        // Distinct state-change types for the same (account, incident) each claim once; duplicates return null.
        var val = await notificaciones.ReclamarAsync(TiposNotificacion.ReporteValidado, ana, incidente, T0, CancellationToken.None);
        var der = await notificaciones.ReclamarAsync(TiposNotificacion.ReporteDerivado, ana, incidente, T0.AddMinutes(1), CancellationToken.None);
        var res = await notificaciones.ReclamarAsync(TiposNotificacion.ReporteResuelto, ana, incidente, T0.AddMinutes(2), CancellationToken.None);
        var dup = await notificaciones.ReclamarAsync(TiposNotificacion.ReporteResuelto, ana, incidente, T0.AddMinutes(3), CancellationToken.None);
        Assert.NotNull(val);
        Assert.NotNull(der);
        Assert.NotNull(res);
        Assert.Null(dup);
        Assert.Equal(3, await Scalar($"SELECT COUNT(*) FROM dbo.NotificacionesEnviadas WHERE IdCuenta = '{ana}' AND IdIncidente = '{incidente}'"));

        await new SqlDatosDeCuenta(configuration).EliminarAsync(ana, T0.AddMinutes(4), CancellationToken.None);
        Assert.Equal(0, await Scalar($"SELECT COUNT(*) FROM dbo.NotificacionesEnviadas WHERE IdCuenta = '{ana}'"));
    }
}
