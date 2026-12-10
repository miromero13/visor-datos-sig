using AlertaCore;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Testcontainers.MsSql;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// Incident scripts 14, 16, 25 and 29 (after 11, 12 and 13, each run twice) with <see cref="SqlIncidenteRepository"/>,
/// the incident deletion step and the new restriction queries, against a real SQL Server. CI only
/// (see <see cref="SqlServerContainerFactAttribute"/>); locally they are reported as skipped and need no Docker.
/// </summary>
public sealed class SqlIncidenteRepositoryTests : IAsyncLifetime
{
    private MsSqlContainer? container;
    private IConfiguration configuration = null!;
    private string database = null!;
    private readonly Guid ana = Guid.NewGuid();
    private readonly Guid validador = Guid.NewGuid();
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
            foreach (var script in new[] { "11_Red_Vial.sql", "12_Ruteo.sql", "13_cuentas.sql", "14_Incidentes.sql", "16_Idempotencia_Incidentes.sql", "25_Prioridad_Tipos_Incidente.sql", "29_Tipos_Generan_Orden.sql" })
            {
                var result = await new DatabaseScriptRunner(configuration).RunAsync(scripts, script);
                Assert.True(result.Succeeded, result.Message);
            }
        await Execute(database, $"""
            INSERT dbo.Cuentas (IdCuenta, GoogleSub, Email, EmailVerificado, Nombre) VALUES
                ('{ana}', N'sub-ana', N'ana@example.com', 1, N'Ana'), ('{validador}', N'sub-val', N'val@example.com', 1, N'Val');
            INSERT dbo.InstantaneasOsm (Fuente, FechaExtracto, Suma, UsadoPor) VALUES (N'prueba', '2025-12-08T00:00:00', REPLICATE('a', 64), 'Grafo');
            INSERT dbo.InstantaneasOsm (Fuente, FechaExtracto, Suma, UsadoPor) VALUES (N'prueba 2', '2025-12-09T00:00:00', REPLICATE('c', 64), 'Grafo');
            INSERT dbo.RedVialNodos (IdNodo, Geom) VALUES (50, geometry::Point(-63.18, -17.78, 4326)), (51, geometry::Point(-63.178, -17.78, 4326));
            INSERT dbo.RedVialTramos (IdTramo, OsmWayId, IdNodoOrigen, IdNodoDestino, Clase, SentidoUnico, LongitudM, VelocidadKmh, IdInstantanea, Geom)
            VALUES (60, 6, 50, 51, 'residential', 0, 211.99, 30, 1, geometry::STGeomFromText('LINESTRING (-63.18 -17.78, -63.178 -17.78)', 4326)),
                   (60, 6, 50, 51, 'residential', 0, 211.99, 30, 2, geometry::STGeomFromText('LINESTRING (-63.18 -17.78, -63.178 -17.78)', 4326));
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

    private static Incidente Nuevo(Guid? cuenta, int idTipo = 1, string codigo = "AC-00000-00001", double lat = -17.7801, double lon = -63.179, DateTimeOffset? fecha = null) =>
        new(Guid.NewGuid(), codigo, idTipo, EstadosIncidente.Pendiente, lat, lon, 617_733_123_456_789_000, "texto", null, null, OrigenesIncidente.Ciudadano, cuenta, null, fecha ?? T0);

    [SqlServerContainerFact]
    public async Task The_catalog_is_seeded_once_and_entities_start_empty()
    {
        var repo = new SqlIncidenteRepository(configuration);
        Assert.Equal(CatalogoIncidentes.Tipos.ToArray(), (await repo.ListarTiposAsync(default)).Select(t => t with { Prioridad = null, GeneraOrdenCuadrilla = false }).ToArray());
        Assert.Empty(await repo.ListarEntidadesAsync(default));
        Assert.Equal(0, await Scalar("SELECT COUNT(*) FROM dbo.Incidentes"));
        Assert.Equal(0, await Scalar("SELECT COUNT(*) FROM dbo.AnegamientosHistoricos"));
        // An administrator's change survives running the script again.
        await repo.ActualizarTipoAsync(3, new CambioTipoIncidente(2500, 80, 10), T0, default);
        var result = await new DatabaseScriptRunner(configuration).RunAsync(DatabaseScriptPath.Find()!, "14_Incidentes.sql");
        Assert.True(result.Succeeded, result.Message);
        var canal = (await repo.ListarTiposAsync(default)).Single(t => t.IdTipo == 3);
        Assert.Equal((2500, 80, 10), (canal.FactorPenalizacion, canal.RadioPenalizacionM, canal.VigenciaPorDefectoHoras));
        Assert.Equal(1, await Scalar("SELECT COUNT(*) FROM sys.foreign_keys WHERE name = 'FK_RestriccionesTramo_Incidente'"));
        Assert.Equal(1, await Scalar("SELECT COUNT(*) FROM sys.foreign_keys WHERE name = 'FK_NotificacionesEnviadas_Incidente'"));
        // The table refuses a factor on a type that does not penalize.
        await Assert.ThrowsAsync<SqlException>(() => repo.ActualizarTipoAsync(6, new CambioTipoIncidente(2000, null, null), T0, default));
    }

    [SqlServerContainerFact]
    public async Task Priority_migration_seeds_only_two_existing_types_and_never_resets_admin_changes()
    {
        var repo = new SqlIncidenteRepository(configuration);
        var iniciales = await repo.ListarTiposAsync(default);
        Assert.Equal(new[] { ("CanalDesbordado", (int?)1), ("CalleBloqueada", (int?)1) },
            iniciales.Where(t => t.Prioridad.HasValue).Select(t => (t.Codigo, t.Prioridad)));

        var fijar = new CambioTipoIncidente(null, null, null, CambiarPrioridad: true, Prioridad: int.MaxValue);
        var limpiar = new CambioTipoIncidente(null, null, null, CambiarPrioridad: true);
        Assert.Equal(int.MaxValue, (await repo.ActualizarTipoAsync(3, fijar, T0, default))!.Tipo.Prioridad);
        Assert.True((await repo.ActualizarTipoAsync(5, limpiar, T0, default))!.Modificado);
        var repetido = await repo.ActualizarTipoAsync(3, fijar, T0.AddMinutes(1), default);
        Assert.False(repetido!.Modificado);
        Assert.Equal(int.MaxValue, repetido.Tipo.Prioridad);
        Assert.False((await repo.ActualizarTipoAsync(5, limpiar, T0.AddMinutes(1), default))!.Modificado);
        Assert.Equal(T0.UtcDateTime, await Scalar("SELECT FechaActualizacion FROM dbo.TiposIncidente WHERE IdTipo = 3;"));
        Assert.Null(await repo.ActualizarTipoAsync(999, fijar, T0, default));
        await Assert.ThrowsAsync<SqlException>(() => repo.ActualizarTipoAsync(3, fijar with { Prioridad = 0 }, T0, default));

        var result = await new DatabaseScriptRunner(configuration).RunAsync(DatabaseScriptPath.Find()!, "25_Prioridad_Tipos_Incidente.sql");
        Assert.True(result.Succeeded, result.Message);
        Assert.Equal(new[] { ("CanalDesbordado", (int?)int.MaxValue) },
            (await repo.ListarTiposAsync(default)).Where(t => t.Prioridad.HasValue).Select(t => (t.Codigo, t.Prioridad)));
    }

    [SqlServerContainerFact]
    public async Task Order_switch_migration_seeds_four_types_and_never_resets_admin_changes()
    {
        var repo = new SqlIncidenteRepository(configuration);
        Assert.Equal(["CalleAnegada", "SumideroTapado", "CanalDesbordado", "CalleBloqueada"],
            (await repo.ListarTiposAsync(default)).Where(t => t.GeneraOrdenCuadrilla).Select(t => t.Codigo));

        var apagar = new CambioTipoIncidente(null, null, null, GeneraOrdenCuadrilla: false);
        var encender = new CambioTipoIncidente(null, null, null, GeneraOrdenCuadrilla: true);
        var apagado = await repo.ActualizarTipoAsync(2, apagar, T0, default);
        Assert.True(apagado!.Modificado);
        Assert.False(apagado.Tipo.GeneraOrdenCuadrilla);
        Assert.True((await repo.ActualizarTipoAsync(6, encender, T0, default))!.Modificado);
        var repetido = await repo.ActualizarTipoAsync(2, apagar, T0.AddMinutes(1), default);
        Assert.False(repetido!.Modificado);
        Assert.Equal(T0.UtcDateTime, await Scalar("SELECT FechaActualizacion FROM dbo.TiposIncidente WHERE IdTipo = 2;"));
        // A change of another field keeps the switch.
        Assert.True((await repo.ActualizarTipoAsync(6, new CambioTipoIncidente(null, null, 48), T0, default))!.Tipo.GeneraOrdenCuadrilla);

        var result = await new DatabaseScriptRunner(configuration).RunAsync(DatabaseScriptPath.Find()!, "29_Tipos_Generan_Orden.sql");
        Assert.True(result.Succeeded, result.Message);
        Assert.Equal(["CalleAnegada", "CanalDesbordado", "CalleBloqueada", "Bache"],
            (await repo.ListarTiposAsync(default)).Where(t => t.GeneraOrdenCuadrilla).Select(t => t.Codigo));
    }

    [SqlServerContainerFact]
    public async Task Sql_priority_orders_across_pages_before_offset_with_equal_priorities_and_dates()
    {
        var repo = new SqlIncidenteRepository(configuration);
        var cambio = new CambioTipoIncidente(null, null, null, CambiarPrioridad: true, Prioridad: 2);
        await repo.ActualizarTipoAsync(6, cambio, T0, default);
        var sinPrioridadViejo = Nuevo(ana, idTipo: 1, codigo: "AC-00000-00030", fecha: T0.AddMinutes(-3));
        var primero = Nuevo(ana, idTipo: 3, codigo: "AC-00000-00031", fecha: T0.AddMinutes(-2));
        var empateA = Nuevo(ana, idTipo: 5, codigo: "AC-00000-00032") with { IdIncidente = Guid.Parse("00000001-0000-0000-0000-000000000001") };
        var empateB = Nuevo(ana, idTipo: 3, codigo: "AC-00000-00033") with { IdIncidente = Guid.Parse("00000000-0000-0000-0000-000000000002") };
        var prioridadDos = Nuevo(ana, idTipo: 6, codigo: "AC-00000-00034", fecha: T0.AddMinutes(-4));
        var sinPrioridadNuevo = Nuevo(ana, idTipo: 1, codigo: "AC-00000-00035", fecha: T0.AddMinutes(1));
        foreach (var incidente in new[] { empateB, sinPrioridadNuevo, primero, sinPrioridadViejo, prioridadDos, empateA })
            await repo.InsertarAsync(incidente, default);

        var filtro = new FiltroIncidentes([EstadosIncidente.Pendiente], [], null, 1, 2, OrdenarPorPrioridad: true);
        async Task<Guid[]> Pagina(FiltroIncidentes f)
        {
            var pagina = await repo.ListarAsync(f, default);
            Assert.Equal((6, f.Page, f.PageSize), (pagina.Total, pagina.Page, pagina.PageSize));
            return pagina.Items.Select(i => i.IdIncidente).ToArray();
        }

        Assert.Equal([primero.IdIncidente, empateA.IdIncidente], await Pagina(filtro));
        Assert.Equal([empateB.IdIncidente, prioridadDos.IdIncidente], await Pagina(filtro with { Page = 2 }));
        Assert.Equal([sinPrioridadViejo.IdIncidente, sinPrioridadNuevo.IdIncidente], await Pagina(filtro with { Page = 3 }));
        Assert.Empty(await Pagina(filtro with { Page = 4 }));
        Assert.Equal([sinPrioridadNuevo.IdIncidente, empateA.IdIncidente], await Pagina(filtro with { OrdenarPorPrioridad = false }));
    }

    [SqlServerContainerFact]
    public async Task Entities_are_created_and_updated_and_verification_needs_a_source()
    {
        var repo = new SqlIncidenteRepository(configuration);
        var creada = await repo.CrearEntidadAsync(new DatosEntidad("Entidad A", "https://a.example.org", "Web", false, null, true), T0, default);
        Assert.Equal(new EntidadResponsable(creada.IdEntidad, "Entidad A", "https://a.example.org", "Web", false, null, true), creada);
        var actualizada = await repo.ActualizarEntidadAsync(creada.IdEntidad, new DatosEntidad("Entidad A", null, null, true, "Fuente", false), T0, default);
        Assert.Equal(new EntidadResponsable(creada.IdEntidad, "Entidad A", null, null, true, "Fuente", false), actualizada);
        Assert.Null(await repo.ActualizarEntidadAsync(999, new DatosEntidad("X", null, null, false, null, true), T0, default));
        await Assert.ThrowsAsync<SqlException>(() => repo.CrearEntidadAsync(new DatosEntidad("B", null, null, true, null, true), T0, default));
    }

    [SqlServerContainerFact]
    public async Task Incidents_round_trip_and_transitions_check_the_expected_state()
    {
        var repo = new SqlIncidenteRepository(configuration);
        var entidad = await repo.CrearEntidadAsync(new DatosEntidad("Entidad A", null, null, false, null, true), T0, default);
        var incidente = Nuevo(ana) with { FotoClave = "incidente_x.jpg" };
        await repo.InsertarAsync(incidente, default);
        Assert.Equal(incidente, await repo.ObtenerAsync(incidente.IdIncidente, default));
        await Assert.ThrowsAsync<SqlException>(() => repo.InsertarAsync(Nuevo(ana), default)); // same tracking code

        var validado = incidente with { Estado = EstadosIncidente.Validado, IdValidador = validador, FechaValidacion = T0.AddMinutes(5), VigenteHasta = T0.AddHours(6) };
        Assert.True(await repo.ActualizarAsync(validado, EstadosIncidente.Pendiente, default));
        Assert.False(await repo.ActualizarAsync(validado with { Estado = EstadosIncidente.Rechazado }, EstadosIncidente.Pendiente, default));
        var derivado = validado with { Estado = EstadosIncidente.Derivado, IdEntidadDerivada = entidad.IdEntidad, FechaDerivacion = T0.AddMinutes(10) };
        Assert.True(await repo.ActualizarAsync(derivado, EstadosIncidente.Validado, default));
        Assert.Equal(derivado, await repo.ObtenerAsync(incidente.IdIncidente, default));
        // The table refuses a Derivado without entity and a Fusionado without target.
        Assert.False(await Rechaza(() => repo.ActualizarAsync(derivado with { IdEntidadDerivada = null }, EstadosIncidente.Derivado, default)));

        Assert.Single(await repo.ListarPublicosAsync(new Bbox(-63.19, -17.79, -63.17, -17.77), [], T0, 10, default));
        Assert.Empty(await repo.ListarPublicosAsync(new Bbox(-64, -18, -63.5, -17.9), [], T0, 10, default));
        Assert.Empty(await repo.ListarPublicosAsync(null, [6], T0, 10, default));
        Assert.Empty(await repo.ListarPublicosAsync(null, [], T0.AddHours(6), 10, default));
        Assert.Equal([incidente.IdIncidente], (await repo.ListarVencidosAsync(T0.AddHours(6), default)).Select(i => i.IdIncidente));
        Assert.Empty(await repo.ListarVencidosAsync(T0.AddHours(5), default));

        var pendiente = Nuevo(ana, codigo: "AC-00000-00002", fecha: T0.AddMinutes(1));
        await repo.InsertarAsync(pendiente, default);
        Assert.Equal([pendiente.IdIncidente], (await repo.ListarPendientesAsync(1, T0, default)).Select(i => i.IdIncidente));
        Assert.Empty(await repo.ListarPendientesAsync(1, T0.AddMinutes(2), default));
        var pagina = await repo.ListarAsync(new FiltroIncidentes([EstadosIncidente.Pendiente, EstadosIncidente.Derivado], [1], new Bbox(-63.19, -17.79, -63.17, -17.77), 1, 1), default);
        Assert.Equal((2, pendiente.IdIncidente), (pagina.Total, pagina.Items.Single().IdIncidente));
        Assert.Equal([pendiente.IdIncidente, incidente.IdIncidente], (await repo.ListarDeCuentaAsync(ana, default)).Select(i => i.IdIncidente));

        var fusionado = pendiente with { Estado = EstadosIncidente.Fusionado, IdIncidenteFusion = incidente.IdIncidente, FechaCierre = T0.AddMinutes(3) };
        Assert.True(await repo.ActualizarAsync(fusionado, EstadosIncidente.Pendiente, default));
        Assert.Equal(fusionado, await repo.ObtenerAsync(pendiente.IdIncidente, default));
    }

    [SqlServerContainerFact]
    public async Task Deleting_the_account_unlinks_its_incidents_and_keeps_them()
    {
        var repo = new SqlIncidenteRepository(configuration);
        var propio = Nuevo(ana, codigo: "AC-00000-00010");
        var otro = Nuevo(validador, codigo: "AC-00000-00011");
        await repo.InsertarAsync(propio, default);
        await repo.InsertarAsync(otro, default);

        await new IncidentesDeCuenta(repo).EliminarAsync(ana, T0.AddDays(1), default);
        await new IncidentesDeCuenta(repo).EliminarAsync(ana, T0.AddDays(2), default); // idempotent

        var anonimo = await repo.ObtenerAsync(propio.IdIncidente, default);
        Assert.Equal(((Guid?)null, (DateTimeOffset?)T0.AddDays(1)), (anonimo!.IdCuentaReportante, anonimo.CuentaDesvinculadaEn));
        Assert.Equal(validador, (await repo.ObtenerAsync(otro.IdIncidente, default))!.IdCuentaReportante);
        Assert.Equal(2, await Scalar("SELECT COUNT(*) FROM dbo.Incidentes"));
    }

    [SqlServerContainerFact]
    public async Task Restrictions_are_listed_by_incident_and_unmapped_ones_by_snapshot()
    {
        var incidentes = new SqlIncidenteRepository(configuration);
        var incidente = Nuevo(ana, codigo: "AC-00000-00020");
        await incidentes.InsertarAsync(incidente, default);
        var repo = new SqlRestriccionRepository(configuration);
        var vieja = await repo.InsertarAsync(1, new NuevaRestriccion(60, RestrictionKind.Bloqueo, null, T0, T0.AddHours(6), incidente.IdIncidente), T0, default);
        var nueva = await repo.InsertarAsync(2, new NuevaRestriccion(60, RestrictionKind.Bloqueo, null, T0, null), T0, default);
        await repo.InsertarAsync(1, new NuevaRestriccion(60, RestrictionKind.Bloqueo, null, T0.AddHours(-3), T0.AddHours(-1)), T0, default);

        Assert.Equal([vieja.IdRestriccion], (await repo.ListarDeIncidenteAsync(incidente.IdIncidente, default)).Select(r => r.IdRestriccion));
        Assert.Equal([vieja.IdRestriccion], (await repo.ListarSinRemapearAsync(2, T0, default)).Select(r => r.IdRestriccion));
        Assert.Equal([nueva.IdRestriccion], (await repo.ListarSinRemapearAsync(1, T0, default)).Select(r => r.IdRestriccion));
        // The foreign key now refuses an unknown incident.
        await Assert.ThrowsAsync<SqlException>(() => repo.InsertarAsync(1, new NuevaRestriccion(60, RestrictionKind.Bloqueo, null, T0, null, Guid.NewGuid()), T0, default));
    }

    [SqlServerContainerFact]
    public async Task An_idempotency_key_is_unique_per_account_and_a_simultaneous_retry_inserts_one_incident()
    {
        var repo = new SqlIncidenteRepository(configuration);
        var desde = T0.AddDays(-7);
        var hash = new string('a', 64);
        var codigos = Enumerable.Range(0, 8).Select(i => $"AC-00000-0010{i}").ToArray();

        // Eight simultaneous inserts with the same key of the same account: exactly one incident and one key.
        var resultados = await Task.WhenAll(codigos.Select(codigo => Task.Run(async () =>
        {
            var incidente = Nuevo(ana, codigo: codigo);
            return (incidente.IdIncidente, Previo: await repo.InsertarConIdempotenciaAsync(incidente, new RegistroIdempotencia(ana, "clave-1", hash, incidente.IdIncidente, T0), desde, default));
        })));
        var ganador = Assert.Single(resultados, r => r.Previo is null).IdIncidente;
        Assert.All(resultados.Where(r => r.Previo is not null), r => Assert.Equal((ganador, hash), (r.Previo!.IdIncidente, r.Previo.Hash)));
        Assert.Equal(1, await Scalar("SELECT COUNT(*) FROM dbo.Incidentes WHERE CodigoSeguimiento LIKE 'AC-00000-0010%'"));
        Assert.Equal(ganador, (await repo.BuscarIdempotenciaAsync(ana, "clave-1", desde, default))!.IdIncidente);

        // Exact comparison (binary collation) and per account: another case or another account is another key.
        Assert.Null(await repo.BuscarIdempotenciaAsync(ana, "CLAVE-1", desde, default));
        var deVal = Nuevo(validador, codigo: "AC-00000-00110");
        Assert.Null(await repo.InsertarConIdempotenciaAsync(deVal, new RegistroIdempotencia(validador, "clave-1", hash, deVal.IdIncidente, T0), desde, default));

        // An expired key is replaced by a new report; the cleanup deletes only expired keys.
        var otraSemana = Nuevo(ana, codigo: "AC-00000-00111", fecha: T0.AddDays(8));
        Assert.Null(await repo.InsertarConIdempotenciaAsync(otraSemana, new RegistroIdempotencia(ana, "clave-1", new string('b', 64), otraSemana.IdIncidente, T0.AddDays(8)), T0.AddDays(1), default));
        Assert.Equal(otraSemana.IdIncidente, (await repo.BuscarIdempotenciaAsync(ana, "clave-1", T0.AddDays(1), default))!.IdIncidente);
        Assert.Equal(1, await repo.BorrarIdempotenciaVencidaAsync(T0.AddDays(1), default)); // the validator's key of T0
        Assert.Equal(1, await Scalar("SELECT COUNT(*) FROM dbo.IncidentesIdempotencia"));

        // Deleting the account deletes its keys and keeps its incidents.
        await repo.DesvincularCuentaAsync(ana, T0.AddDays(9), default);
        Assert.Equal(0, await Scalar("SELECT COUNT(*) FROM dbo.IncidentesIdempotencia"));
        Assert.NotNull(await repo.ObtenerAsync(otraSemana.IdIncidente, default));
    }

    private static async Task<bool> Rechaza(Func<Task<bool>> action)
    {
        try { return await action(); }
        catch (SqlException) { return false; }
    }
}
