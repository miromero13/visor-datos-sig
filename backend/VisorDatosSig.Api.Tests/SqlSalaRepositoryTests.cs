using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Testcontainers.MsSql;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// ScriptDatabase/23_Sala_Eventos_Y_Lluvia_Horaria.sql (after 11..22, each run twice) with the Sala repositories
/// (events C5, hourly rain C4, timeline C6) and the street search of C2 against real SQL Server. CI only
/// (<see cref="SqlServerContainerFactAttribute"/>); skipped locally without Docker.
/// </summary>
public sealed class SqlSalaRepositoryTests : IAsyncLifetime
{
    private MsSqlContainer? container;
    private IConfiguration configuration = null!;
    private string database = null!;
    private static readonly DateTimeOffset T0 = DateTimeOffset.Parse("2026-12-10T16:00:00Z");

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
            foreach (var script in DatabaseScriptRunner.ScriptsIdempotentes)
            {
                var result = await new DatabaseScriptRunner(configuration).RunAsync(scripts, script);
                Assert.True(result.Succeeded, script + ": " + result.Message);
            }
        await Execute(database, """
            INSERT dbo.InstantaneasOsm (Fuente, FechaExtracto, Suma, UsadoPor) VALUES (N'prueba', '2025-12-08T00:00:00', REPLICATE('a', 64), 'Grafo');
            INSERT dbo.RedVialNodos (IdNodo, Geom) VALUES (50, geometry::Point(-63.18, -17.78, 4326)), (51, geometry::Point(-63.178, -17.78, 4326)),
                (52, geometry::Point(-63.179, -17.781, 4326));
            INSERT dbo.RedVialTramos (IdTramo, OsmWayId, IdNodoOrigen, IdNodoDestino, Clase, SentidoUnico, Nombre, LongitudM, VelocidadKmh, IdInstantanea, Geom) VALUES
                (60, 6, 50, 51, 'primary', 0, N'Avenida Ñuflo de Chávez', 211.99, 50, 1, geometry::STGeomFromText('LINESTRING (-63.18 -17.78, -63.178 -17.78)', 4326)),
                (61, 7, 50, 52, 'primary', 0, N'Avenida Nuflo de Chavez', 150.00, 50, 1, geometry::STGeomFromText('LINESTRING (-63.18 -17.78, -63.179 -17.781)', 4326)),
                (62, 8, 52, 51, 'residential', 0, N'Calle 10%_Sucre', 150.00, 30, 1, geometry::STGeomFromText('LINESTRING (-63.179 -17.781, -63.178 -17.78)', 4326)),
                (63, 9, 52, 51, 'residential', 0, NULL, 150.00, 30, 1, geometry::STGeomFromText('LINESTRING (-63.179 -17.781, -63.178 -17.78)', 4326));
            INSERT dbo.ArchivosGrafo (IdInstantanea, VersionFormato, VersionMotor, Ruta, TamanoBytes, Suma, CantidadNodos, CantidadAristas, Vigente)
            VALUES (1, 1, '0.1.0', 'grafo.graph', 100, REPLICATE('b', 64), 3, 4, 1);
            INSERT dbo.SusceptibilidadTramo (IdInstantanea, IdTramo, VersionModelo, Indice, Clase, CriteriosFaltantes, LongitudM, Fuente, FechaModelo, FechaCarga)
            VALUES (1, 60, 'ahp-0', 0.1, N'Muy baja', 0, 211.99, N'versión vieja', '2026-12-01', '2026-12-01T00:00:00'),
                   (1, 60, 'ahp-1', 0.6543, N'Alta', 0, 211.99, N'OSM + Sentinel-2 + GLO-30', '2026-12-09', '2026-12-09T00:00:00');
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

    [SqlServerContainerFact]
    public async Task Events_are_stored_listed_by_audience_newest_first_and_purged()
    {
        var repo = new SqlEventosOperacionRepository(configuration);
        var yo = Guid.NewGuid();
        await repo.InsertarAsync(new NuevoEventoOperacion(T0.AddHours(-7), "IncidenteReportado", """{"n":1}""", EventosOperacion.Revisores, null), default);
        await repo.InsertarAsync(new NuevoEventoOperacion(T0.AddHours(-1), "IncidenteValidado", """{"n":2,"texto":"Ñandú"}""", EventosOperacion.Equipo, null), default);
        await repo.InsertarAsync(new NuevoEventoOperacion(T0, "OrdenCuadrillaAsignada", """{"n":3}""", EventosOperacion.Cuadrillas, Guid.NewGuid()), default);
        await repo.InsertarAsync(new NuevoEventoOperacion(T0, "OrdenCuadrillaAsignada", """{"n":4}""", EventosOperacion.Cuadrillas, yo), default);

        var validador = await repo.ListarAsync(T0.AddHours(-6), 200, [RolesAlerta.Validador], Guid.NewGuid(), default);
        Assert.Equal(["IncidenteValidado"], validador.Select(e => e.Tipo));
        Assert.Equal(("""{"n":2,"texto":"Ñandú"}""", T0.AddHours(-1)), (validador[0].Datos, validador[0].OcurridoEn));

        var crewValidador = await repo.ListarAsync(T0.AddHours(-8), 200, [RolesAlerta.Validador, RolesAlerta.Cuadrilla], yo, default);
        Assert.Equal(["""{"n":4}""", """{"n":2,"texto":"Ñandú"}""", """{"n":1}"""], crewValidador.Select(e => e.Datos));
        Assert.Single(await repo.ListarAsync(T0.AddHours(-8), 1, [RolesAlerta.Administrador], yo, default));

        Assert.Equal(1, await repo.BorrarAnterioresAsync(T0.AddHours(-2), default));
        Assert.Equal(3, Convert.ToInt32(await Scalar("SELECT COUNT(*) FROM dbo.EventosOperacion;")));
    }

    [SqlServerContainerFact]
    public async Task The_hourly_rain_keeps_one_row_per_hour_and_the_last_poll_wins()
    {
        var repo = new SqlLluviaHorariaRepository(configuration);
        var vacia = await repo.ListarAsync(T0.AddHours(-6), T0.AddHours(12), default);
        Assert.Null(vacia.UltimaLectura);
        Assert.Empty(vacia.Horas);

        await repo.GuardarAsync(T0.AddHours(-1), [new HoraLluvia(T0.AddHours(-1), 1.25m, true), new HoraLluvia(T0, 3m, false)], default);
        await repo.GuardarAsync(T0, [new HoraLluvia(T0, 2.5m, true), new HoraLluvia(T0.AddHours(1), 0m, false)], default);

        var serie = await repo.ListarAsync(T0.AddHours(-6), T0.AddHours(12), default);
        Assert.Equal(T0, serie.UltimaLectura);
        Assert.Equal([new HoraLluvia(T0.AddHours(-1), 1.25m, true), new HoraLluvia(T0, 2.5m, true), new HoraLluvia(T0.AddHours(1), 0m, false)], serie.Horas);
        Assert.Equal([new HoraLluvia(T0, 2.5m, true)], (await repo.ListarAsync(T0, T0, default)).Horas);
    }

    [SqlServerContainerFact]
    public async Task The_hourly_rain_retention_deletes_only_the_hours_before_the_cutoff()
    {
        var repo = new SqlLluviaHorariaRepository(configuration);
        await repo.GuardarAsync(T0, [
            new HoraLluvia(T0.AddDays(-31), 4m, true),
            new HoraLluvia(T0.AddDays(-30), 3m, true),
            new HoraLluvia(T0.AddHours(-5), 2m, true),
            new HoraLluvia(T0.AddHours(11), 1m, false)
        ], default);

        Assert.Equal(1, await repo.BorrarAnterioresAsync(T0.AddDays(-30), default));
        Assert.Equal(0, await repo.BorrarAnterioresAsync(T0.AddDays(-30), default));

        var serie = await repo.ListarAsync(T0.AddDays(-60), T0.AddDays(1), default);
        Assert.Equal([T0.AddDays(-30), T0.AddHours(-5), T0.AddHours(11)], serie.Horas.Select(h => h.Hora));
        Assert.Equal(T0, serie.UltimaLectura);
    }

    [SqlServerContainerFact]
    public async Task The_timeline_reads_incidents_and_restriction_intervals_of_the_window()
    {
        var incidentes = new SqlIncidenteRepository(configuration);
        var tipo = (await incidentes.ListarTiposAsync(default)).First(t => t.IdTipo == 1);
        Incidente Nuevo(string codigo, DateTimeOffset fecha) =>
            new(Guid.NewGuid(), codigo, tipo.IdTipo, EstadosIncidente.Pendiente, -17.7801, -63.179, null, null, null, null, OrigenesIncidente.Ciudadano, null, null, fecha);
        var dentro = Nuevo("AC-00000-00001", T0.AddHours(-2));
        var cerradoAntes = Nuevo("AC-00000-00002", T0.AddHours(-10));
        var abiertoViejo = Nuevo("AC-00000-00003", T0.AddHours(-30));
        var despues = Nuevo("AC-00000-00004", T0.AddHours(1));
        foreach (var i in new[] { dentro, cerradoAntes, abiertoViejo, despues }) await incidentes.InsertarAsync(i, default);
        Assert.True(await incidentes.ActualizarAsync(dentro with { Estado = EstadosIncidente.Validado, FechaValidacion = T0.AddHours(-1.5), VigenteHasta = T0.AddHours(4) }, EstadosIncidente.Pendiente, default));
        Assert.True(await incidentes.ActualizarAsync(cerradoAntes with { Estado = EstadosIncidente.Rechazado, FechaCierre = T0.AddHours(-9) }, EstadosIncidente.Pendiente, default));

        var restricciones = new SqlRestriccionRepository(configuration);
        var vigente = await restricciones.InsertarAsync(1, new NuevaRestriccion(60, AlertaCore.RestrictionKind.Bloqueo, null, T0.AddHours(-1.5), T0.AddHours(4), dentro.IdIncidente), T0.AddHours(-1.5), default);
        var bajaTemprana = await restricciones.InsertarAsync(1, new NuevaRestriccion(61, AlertaCore.RestrictionKind.Penalizacion, 3000, T0.AddHours(-1.5), null, dentro.IdIncidente), T0.AddHours(-1.5), default);
        Assert.True(await restricciones.ExpirarAsync(bajaTemprana.IdRestriccion, T0.AddHours(-1), default));
        var vieja = await restricciones.InsertarAsync(1, new NuevaRestriccion(62, AlertaCore.RestrictionKind.Bloqueo, null, T0.AddHours(-12), T0.AddHours(-8), null), T0.AddHours(-12), default);

        var repo = new SqlLineaTiempoRepository(configuration);
        var lista = await repo.ListarIncidentesAsync(T0.AddHours(-6), T0, default);
        Assert.Equal([dentro.IdIncidente, abiertoViejo.IdIncidente], lista.Select(i => i.Id));
        Assert.Equal(new IncidenteLinea(dentro.IdIncidente, "AC-00000-00001", 1, EstadosIncidente.Validado, -17.7801, -63.179, T0.AddHours(-2), T0.AddHours(-1.5), null), lista[0]);

        var intervalos = await repo.ListarRestriccionesAsync(T0.AddHours(-6), T0, default);
        Assert.Equal([vigente.IdRestriccion, bajaTemprana.IdRestriccion], intervalos.Select(r => r.Id));
        Assert.Equal(new RestriccionLinea(vigente.IdRestriccion, dentro.IdIncidente, "Bloqueo", 60, 1, T0.AddHours(-1.5), T0.AddHours(4)), intervalos[0]);
        Assert.Equal(T0.AddHours(-1), intervalos[1].Hasta);
        Assert.DoesNotContain(intervalos, r => r.Id == vieja.IdRestriccion);
    }

    [SqlServerContainerFact]
    public async Task The_street_search_ignores_accents_and_case_needs_every_word_and_orders_by_distance()
    {
        var repo = new SqlTramoBusquedaRepository(configuration);

        var cerca = await repo.BuscarAsync(new ConsultaTramos(1, BusquedaTramos.Palabras("NUFLO chávez"), -17.781, -63.179, 8), default);
        Assert.Equal([61L, 60L], cerca.Select(t => t.IdTramo));
        Assert.True(cerca[0].DistanciaM < cerca[1].DistanciaM);
        Assert.Equal(("Alta", 0.6543m), (cerca[1].ClaseSusceptibilidad, cerca[1].IndiceSusceptibilidad));
        Assert.Null(cerca[0].ClaseSusceptibilidad);
        Assert.Equal(("primary", 211.99), (cerca[1].Clase, cerca[1].LongitudM));

        var sinPunto = await repo.BuscarAsync(new ConsultaTramos(1, BusquedaTramos.Palabras("avenida"), null, null, 1), default);
        Assert.Null(Assert.Single(sinPunto).DistanciaM);
        Assert.Empty(await repo.BuscarAsync(new ConsultaTramos(1, BusquedaTramos.Palabras("chavez banzer"), null, null, 8), default));
        Assert.Equal([62L], (await repo.BuscarAsync(new ConsultaTramos(1, BusquedaTramos.Palabras("10%_s"), null, null, 8), default)).Select(t => t.IdTramo));
        Assert.Empty(await repo.BuscarAsync(new ConsultaTramos(1, BusquedaTramos.Palabras("10%x"), null, null, 8), default));
        Assert.Empty(await repo.BuscarAsync(new ConsultaTramos(2, BusquedaTramos.Palabras("nuflo"), null, null, 8), default));
    }

    [SqlServerContainerFact]
    public async Task The_metadata_batch_uses_the_loaded_file_snapshot_and_latest_model_without_stale_fallbacks()
    {
        await Execute(database, """
            INSERT dbo.InstantaneasOsm (Fuente, FechaExtracto, Suma, UsadoPor) VALUES (N'otro extracto', '2026-01-01', REPLICATE('c', 64), 'Grafo');
            INSERT dbo.RedVialTramos (IdTramo, OsmWayId, IdNodoOrigen, IdNodoDestino, Clase, SentidoUnico, Nombre, LongitudM, VelocidadKmh, IdInstantanea, Geom)
            SELECT IdTramo, OsmWayId, IdNodoOrigen, IdNodoDestino, Clase, SentidoUnico, N'otro nombre', 99, VelocidadKmh, 2, Geom
            FROM dbo.RedVialTramos WHERE IdInstantanea = 1 AND IdTramo = 60;
            INSERT dbo.SusceptibilidadTramo (IdInstantanea, IdTramo, VersionModelo, Indice, Clase, CriteriosFaltantes, LongitudM, Fuente, FechaModelo, FechaCarga)
            VALUES (2, 60, 'ahp-2', 0.99, N'Muy alta', 0, 99, N'otro extracto', '2026-12-10', '2026-12-10'),
                   (1, 63, 'ahp-0', 0.2, N'Baja', 0, 150, N'versión vieja', '2026-12-01', '2026-12-01');
            UPDATE dbo.ArchivosGrafo SET Vigente = 0;
            INSERT dbo.ArchivosGrafo (IdInstantanea, VersionFormato, VersionMotor, Ruta, TamanoBytes, Suma, CantidadNodos, CantidadAristas, Vigente)
            VALUES (2, 1, '0.1.0', 'nuevo.graph', 100, REPLICATE('d', 64), 3, 4, 1);
            """);

        // The API still has snapshot 1 in memory while SQL has already published snapshot 2.
        var archivo = Fixtures.Archivo("dos_caminos", id: 1, idInstantanea: 1, suma: new string('b', 64));
        var repo = new SqlTramoMetadatosRepository(configuration);
        var filas = await repo.LeerAsync(archivo, [63, 60, 999], default);
        Assert.Equal([60L, 63L], filas.Keys.Order());
        Assert.Equal(new TramoMetadatos("Avenida Ñuflo de Chávez", "primary", 211.99, 0.6543m, "Alta"), filas[60]);
        Assert.Equal(new TramoMetadatos(null, "residential", 150, null, null), filas[63]);
        Assert.Empty(await repo.LeerAsync(archivo with { Suma = new string('e', 64) }, [60], default));

        // Rebuilding the same extract can replace its rows while the API still holds its old file.
        await Execute(database, """
            UPDATE dbo.RedVialTramos SET Nombre = N'otro build' WHERE IdInstantanea = 1 AND IdTramo = 60;
            UPDATE dbo.ArchivosGrafo SET Vigente = 0;
            INSERT dbo.ArchivosGrafo (IdInstantanea, VersionFormato, VersionMotor, Ruta, TamanoBytes, Suma, CantidadNodos, CantidadAristas, Vigente)
            VALUES (1, 1, '0.1.0', 'rebuild.graph', 100, REPLICATE('e', 64), 3, 4, 1);
            """);
        Assert.Empty(await repo.LeerAsync(archivo, [60], default));
        var reconstruido = await repo.LeerAsync(archivo with { IdArchivoGrafo = 3, Suma = new string('e', 64) }, [60], default);
        Assert.Equal("otro build", reconstruido[60].Nombre);
    }

    private const string CargaBarrios = """
        INSERT dbo.BarriosOsmCarga (IdInstantanea, SumaGrafo, OesteE7, SurE7, EsteE7, NorteE7)
        VALUES (1, REPLICATE('b', 64), -632000000, -178000000, -631000000, -177000000);
        -- Centro: ~110 m north of segment 60; Norte: ~330 m north (farther); Lejano: ~8.5 km east.
        INSERT dbo.BarriosOsm (IdInstantanea, OsmId, Place, Nombre, Geom) VALUES
            (1, 100, 'suburb', N'Centro', geometry::Point(-63.179, -17.779, 4326)),
            (1, 101, 'neighbourhood', N'Norte', geometry::Point(-63.179, -17.777, 4326)),
            (1, 102, 'quarter', N'Lejano', geometry::Point(-63.10, -17.78, 4326));
        """;

    [SqlServerContainerFact]
    public async Task The_metadata_batch_names_the_nearest_neighbourhood_within_1500_m_of_the_same_snapshot()
    {
        var archivo = Fixtures.Archivo("dos_caminos", id: 1, idInstantanea: 1, suma: new string('b', 64));
        var repo = new SqlTramoMetadatosRepository(configuration);
        Assert.Null((await repo.LeerAsync(archivo, [60], default))[60].Barrio); // no load for the snapshot

        await Execute(database, CargaBarrios + """
            INSERT dbo.RedVialTramos (IdTramo, OsmWayId, IdNodoOrigen, IdNodoDestino, Clase, SentidoUnico, Nombre, LongitudM, VelocidadKmh, IdInstantanea, Geom)
            VALUES (64, 10, 50, 51, 'residential', 0, N'Calle lejana', 100, 30, 1, geometry::STGeomFromText('LINESTRING (-63.15 -17.70, -63.149 -17.70)', 4326));
            """);
        var filas = await repo.LeerAsync(archivo, [60, 64], default);
        Assert.Equal(new TramoMetadatos("Avenida Ñuflo de Chávez", "primary", 211.99, 0.6543m, "Alta", "Centro"), filas[60]);
        Assert.Null(filas[64].Barrio); // every place is farther than 1500 m

        var busqueda = await new SqlTramoBusquedaRepository(configuration).BuscarAsync(new ConsultaTramos(1, BusquedaTramos.Palabras("nuflo"), null, null, 8), default);
        Assert.All(busqueda, t => Assert.Equal("Centro", t.Barrio));
    }

    [SqlServerContainerFact]
    public async Task The_point_batch_returns_one_neighbourhood_per_point_in_order_or_null()
    {
        var archivo = Fixtures.Archivo("dos_caminos", id: 1, idInstantanea: 1, suma: new string('b', 64));
        var repo = new SqlBarrioOsmRepository(configuration);
        Assert.Equal([null], await repo.LeerAsync(archivo, [(-17.7801, -63.179)], default));

        await Execute(database, CargaBarrios);
        var nombres = await repo.LeerAsync(archivo, [(-17.7801, -63.179), (-17.60, -63.30), (-17.7771, -63.179), (-17.7801, -63.179)], default);
        Assert.Equal(["Centro", null, "Norte", "Centro"], nombres);
        // Another file of the snapshot (stale build) reads nothing.
        Assert.Equal([null], await repo.LeerAsync(archivo with { Suma = new string('e', 64) }, [(-17.7801, -63.179)], default));
        Assert.Empty(await repo.LeerAsync(archivo, [], default));
    }

    private async Task<object?> Scalar(string sql)
    {
        await using var connection = new SqlConnection(database);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync();
    }
}
