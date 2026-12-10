using AlertaCore;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Testcontainers.MsSql;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// ScriptDatabase/18_Analisis.sql (after 11, 12, 13 and 14, each run twice) with the SQL repositories of the analysis
/// API (T25), against a real SQL Server. CI only (see <see cref="SqlServerContainerFactAttribute"/>); locally they are
/// reported as skipped and need no Docker.
/// </summary>
public sealed class SqlAnalisisRepositoryTests : IAsyncLifetime
{
    private MsSqlContainer? container;
    private IConfiguration configuration = null!;
    private string database = null!;
    private static readonly DateTimeOffset T0 = DateTimeOffset.Parse("2026-12-09T12:00:00Z");
    private const long Celda = 0x0898_b221_a42f_ffffL;

    public async Task InitializeAsync()
    {
        if (!SqlServerContainerFactAttribute.Enabled) return;
        container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();
        await container.StartAsync();
        var master = new SqlConnectionStringBuilder(container.GetConnectionString()) { InitialCatalog = "master" }.ConnectionString;
        await Execute(master, "CREATE DATABASE VisorDatosSIG;");
        database = new SqlConnectionStringBuilder(master) { InitialCatalog = "VisorDatosSIG" }.ConnectionString;
        configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:MigrationDb"] = database }).Build();
        var scripts = DatabaseScriptPath.Find() ?? throw new InvalidOperationException("ScriptDatabase not found.");
        for (var run = 0; run < 2; run++)
            foreach (var script in new[] { "11_Red_Vial.sql", "12_Ruteo.sql", "13_cuentas.sql", "14_Incidentes.sql", "18_Analisis.sql", "22_Catalogo_Servicios_Y_Hexagonos.sql", "25_Prioridad_Tipos_Incidente.sql", "29_Tipos_Generan_Orden.sql" })
            {
                var result = await new DatabaseScriptRunner(configuration).RunAsync(scripts, script);
                Assert.True(result.Succeeded, result.Message);
            }
        await Execute(database, $"""
            INSERT dbo.InstantaneasOsm (Fuente, FechaExtracto, Suma, UsadoPor) VALUES (N'prueba', '2025-12-08T00:00:00', REPLICATE('a', 64), 'Grafo');
            INSERT dbo.RedVialNodos (IdNodo, Geom) VALUES (50, geometry::Point(-63.18, -17.78, 4326)), (51, geometry::Point(-63.178, -17.78, 4326));
            INSERT dbo.RedVialTramos (IdTramo, OsmWayId, IdNodoOrigen, IdNodoDestino, Clase, SentidoUnico, LongitudM, VelocidadKmh, IdInstantanea, Geom)
            VALUES (60, 6, 50, 51, 'residential', 0, 211.99, 30, 1, geometry::STGeomFromText('LINESTRING (-63.18 -17.78, -63.178 -17.78)', 4326));
            INSERT dbo.ArchivosGrafo (IdInstantanea, VersionFormato, VersionMotor, Ruta, TamanoBytes, Suma, CantidadNodos, CantidadAristas, Vigente)
            VALUES (1, 1, '0.1.0', 'grafo.graph', 100, REPLICATE('b', 64), 2, 2, 1);
            INSERT dbo.Servicios (OsmId, OsmTipo, Tipo, Nombre, Geom, Fuente, FechaFuente) VALUES
                (1, 'N', 'Hospital', N'Hospital Ñ', geometry::Point(-63.1821, -17.7834, 4326), N'© colaboradores de OpenStreetMap (ODbL), prueba', '2026-12-07T21:21:35'),
                (2, 'W', 'Bomberos', NULL, geometry::Point(-63.17, -17.80, 4326), N'© colaboradores de OpenStreetMap (ODbL), prueba', '2026-12-07T21:21:35'),
                (3, 'N', 'Clinica', N'Clínica', geometry::Point(-63.17, -17.80, 4326), NULL, NULL);
            INSERT dbo.Hexagonos (IdHex, Resolucion, Poblacion, FuentePoblacion, FechaFuente, Geom) VALUES
                ({Celda}, 9, 120.50, N'WorldPop R2025A', '2025-09-01', geometry::STGeomFromText('POLYGON ((-63.18 -17.78, -63.17 -17.78, -63.17 -17.77, -63.18 -17.78))', 4326)),
                (1, 7, 1, N'otra resolución', '2025-09-01', geometry::STGeomFromText('POLYGON ((-63.18 -17.78, -63.17 -17.78, -63.17 -17.77, -63.18 -17.78))', 4326));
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
    public async Task Services_population_and_susceptibility_are_read_with_source_and_date()
    {
        var servicios = await new SqlServiciosRepository(configuration).ListarAsync(default);
        Assert.Equal(["Hospital", "Clinica", "Bomberos"], servicios.Select(s => s.Tipo));
        var h = servicios[0];
        Assert.Equal(("Hospital Ñ", -17.7834, -63.1821, "N", 1L), (h.Nombre, h.Lat, h.Lon, h.OsmTipo, h.OsmId));
        Assert.Equal(DateTimeOffset.Parse("2026-12-07T21:21:35Z"), h.FechaFuente);
        Assert.StartsWith("© colaboradores de OpenStreetMap", h.Fuente);

        var hex = Assert.Single(await new SqlHexagonosRepository(configuration).ListarAsync(default));
        Assert.Equal(new PoblacionHex(Celda, 120.50m, "WorldPop R2025A", new DateOnly(2025, 9, 1)), hex);

        var sus = Assert.Single(await new SqlSusceptibilidadRepository(configuration).ListarAsync(1, default));
        Assert.Equal(new SusceptibilidadFila(60, "ahp-1", 0.6543m, "Alta", "OSM + Sentinel-2 + GLO-30", new DateOnly(2026, 12, 9)), sus);
        Assert.Empty(await new SqlSusceptibilidadRepository(configuration).ListarAsync(2, default));
    }

    [SqlServerContainerFact]
    public async Task Report_counts_by_cell_follow_window_category_and_type_and_skip_rejected()
    {
        var cuenta = Guid.NewGuid();
        await Execute(database, $"INSERT dbo.Cuentas (IdCuenta, GoogleSub, Email, EmailVerificado, Nombre) VALUES ('{cuenta}', N'sub', N'a@example.com', 1, N'A');");
        var repo = new SqlIncidenteRepository(configuration);
        var tipos = await repo.ListarTiposAsync(default);
        var agua = tipos.First(t => t.Categoria == CategoriasIncidente.AguaDrenaje);
        var transito = tipos.First(t => t.Categoria == CategoriasIncidente.TransitoVias);
        var n = 0;
        async Task Nuevo(int idTipo, DateTimeOffset fecha, long celda, string estado = EstadosIncidente.Pendiente)
        {
            var i = new Incidente(Guid.NewGuid(), $"AC-00000-{++n:D5}", idTipo, EstadosIncidente.Pendiente, -17.78, -63.18, celda, null, null, null, OrigenesIncidente.Ciudadano, cuenta, null, fecha);
            await repo.InsertarAsync(i, default);
            if (estado != EstadosIncidente.Pendiente)
                await Execute(database, $"UPDATE dbo.Incidentes SET Estado = '{estado}' WHERE IdIncidente = '{i.IdIncidente}';");
        }
        await Nuevo(agua.IdTipo, T0, Celda);
        await Nuevo(agua.IdTipo, T0.AddHours(1), Celda);
        await Nuevo(transito.IdTipo, T0, Celda + 1);
        await Nuevo(agua.IdTipo, T0, Celda, EstadosIncidente.Rechazado);
        await Nuevo(agua.IdTipo, T0.AddDays(-10), Celda);
        var fuente = new SqlConteoReportesSource(configuration);
        var todos = await fuente.ContarAsync(new FiltroConcentracion(T0.AddDays(-1), T0.AddDays(1), null, null), default);
        Assert.Equal([new ConteoCelda(Celda, 2), new ConteoCelda(Celda + 1, 1)], todos);
        Assert.Equal([new ConteoCelda(Celda, 2)], await fuente.ContarAsync(new FiltroConcentracion(T0.AddDays(-1), T0.AddDays(1), CategoriasIncidente.AguaDrenaje, null), default));
        Assert.Equal([new ConteoCelda(Celda + 1, 1)], await fuente.ContarAsync(new FiltroConcentracion(T0.AddDays(-1), T0.AddDays(1), null, transito.IdTipo), default));
        Assert.Equal([new ConteoCelda(Celda, 1)], await fuente.ContarAsync(new FiltroConcentracion(T0, T0.AddMinutes(30), null, null), default));
    }

    [SqlServerContainerFact]
    public async Task Scenarios_and_their_results_round_trip()
    {
        var repo = new SqlEscenarioRepository(configuration);
        IReadOnlyList<TramoEscenario> tramos =
        [
            new(60, RestrictionKind.Bloqueo, null, null, null),
            new(60, RestrictionKind.Penalizacion, 5000, T0, T0.AddHours(2))
        ];
        var nuevo = new NuevoEscenario("Simulado", "Corte Ñ", T0, T0, 1, 1, new string('b', 64), new string('c', 64), 250, tramos,
            """{"Hospital":{"serviciosEnRed":1,"serviciosFueraDeRed":[]},"Bomberos":{"serviciosEnRed":0,"serviciosFueraDeRed":[2]}}""", 3,
            new Dictionary<string, IReadOnlyList<ResultadoCelda>>
            {
                ["Hospital"] = [new ResultadoCelda(Celda, 61_000), new ResultadoCelda(Celda + 1, null)],
                ["Bomberos"] = [new ResultadoCelda(Celda, null)]
            });
        var guardado = await repo.GuardarAsync(nuevo, default);
        Assert.Equal(("Simulado", "Corte Ñ", T0, 250.0, 3), (guardado.Tipo, guardado.Nombre, guardado.Instante, guardado.MaxAjusteM, guardado.DuracionCalculoMs));
        Assert.Equal(tramos, guardado.Tramos);
        Assert.Equal([new ResultadoCelda(Celda, 61_000), new ResultadoCelda(Celda + 1, null)], await repo.ResultadosAsync(guardado.IdEscenario, "Hospital", default));
        Assert.Equal(2, (await repo.ResultadosAsync(guardado.IdEscenario, "Hospital", default))[0].Minutos);
        Assert.Equal([guardado.IdEscenario], (await repo.ListarAsync(10, default)).Select(e => e.IdEscenario));
        Assert.Null(await repo.ObtenerAsync(guardado.IdEscenario + 1, default));
        // A result of an unknown service type is refused and nothing is stored.
        await Assert.ThrowsAnyAsync<Exception>(() => repo.GuardarAsync(nuevo with
        {
            Resultados = new Dictionary<string, IReadOnlyList<ResultadoCelda>> { ["Inexistente"] = [new ResultadoCelda(Celda, 1)] }
        }, default));
        Assert.Single(await repo.ListarAsync(10, default));
    }
}
