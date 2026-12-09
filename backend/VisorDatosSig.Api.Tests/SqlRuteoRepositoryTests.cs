using AlertaCore;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Testcontainers.MsSql;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// ScriptDatabase/11_Red_Vial.sql (versioned segments, migration of the first version) and 12_Ruteo.sql with the SQL
/// repositories of the routing API, against a real SQL Server. CI only (see <see cref="SqlServerContainerFactAttribute"/>).
/// </summary>
public sealed class SqlRuteoRepositoryTests : IAsyncLifetime
{
    private MsSqlContainer? container;
    private IConfiguration configuration = null!;
    private string database = null!;

    public async Task InitializeAsync()
    {
        if (!SqlServerContainerFactAttribute.Enabled) return;
        container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();
        await container.StartAsync();
        var master = new SqlConnectionStringBuilder(container.GetConnectionString()) { InitialCatalog = "master" }.ConnectionString;
        await Execute(master, "CREATE DATABASE VisorDatosSIG;");
        database = new SqlConnectionStringBuilder(master) { InitialCatalog = "VisorDatosSIG" }.ConnectionString;
        // The first version of script 11: RedVialTramos keyed by IdTramo only, with one loaded segment.
        await Execute(database, """
            CREATE TABLE dbo.InstantaneasOsm (
                IdInstantanea INT IDENTITY(1,1) CONSTRAINT PK_InstantaneasOsm PRIMARY KEY,
                Fuente NVARCHAR(300) NOT NULL, FechaExtracto DATETIME2(0) NOT NULL, Suma VARCHAR(64) NULL,
                UsadoPor VARCHAR(10) NOT NULL,
                FechaRegistro DATETIME2 NOT NULL CONSTRAINT DF_InstantaneasOsm_FechaRegistro DEFAULT (SYSDATETIME()),
                CONSTRAINT CK_InstantaneasOsm_UsadoPor CHECK (UsadoPor IN ('Grafo', 'OSRM', 'MapaBase')));
            CREATE TABLE dbo.RedVialNodos (IdNodo BIGINT NOT NULL CONSTRAINT PK_RedVialNodos PRIMARY KEY, Geom GEOMETRY NOT NULL);
            CREATE TABLE dbo.RedVialTramos (
                IdTramo BIGINT NOT NULL CONSTRAINT PK_RedVialTramos PRIMARY KEY,
                OsmWayId BIGINT NOT NULL, IdNodoOrigen BIGINT NOT NULL, IdNodoDestino BIGINT NOT NULL, Clase VARCHAR(20) NOT NULL,
                SentidoUnico BIT NOT NULL, Nombre NVARCHAR(255) NULL, LongitudM DECIMAL(12, 2) NOT NULL, VelocidadKmh SMALLINT NOT NULL,
                EsPuente BIT NOT NULL CONSTRAINT DF_RedVialTramos_EsPuente DEFAULT (0),
                EsTunel BIT NOT NULL CONSTRAINT DF_RedVialTramos_EsTunel DEFAULT (0),
                Capa SMALLINT NOT NULL CONSTRAINT DF_RedVialTramos_Capa DEFAULT (0),
                IdInstantanea INT NOT NULL, Geom GEOMETRY NOT NULL,
                CONSTRAINT FK_RedVialTramos_NodoOrigen FOREIGN KEY (IdNodoOrigen) REFERENCES dbo.RedVialNodos(IdNodo),
                CONSTRAINT FK_RedVialTramos_NodoDestino FOREIGN KEY (IdNodoDestino) REFERENCES dbo.RedVialNodos(IdNodo),
                CONSTRAINT FK_RedVialTramos_Instantanea FOREIGN KEY (IdInstantanea) REFERENCES dbo.InstantaneasOsm(IdInstantanea));
            CREATE SPATIAL INDEX SIX_RedVialTramos_Geom ON dbo.RedVialTramos(Geom) USING GEOMETRY_AUTO_GRID WITH (BOUNDING_BOX = (-70, -23, -57, -9));
            INSERT dbo.InstantaneasOsm (Fuente, FechaExtracto, Suma, UsadoPor) VALUES (N'Geofabrik prueba', '2025-12-08T00:00:00', REPLICATE('a', 64), 'Grafo');
            INSERT dbo.RedVialNodos (IdNodo, Geom) VALUES
                (50, geometry::Point(-63.18, -17.78, 4326)), (51, geometry::Point(-63.178, -17.78, 4326)), (52, geometry::Point(-63.179, -17.781, 4326));
            INSERT dbo.RedVialTramos (IdTramo, OsmWayId, IdNodoOrigen, IdNodoDestino, Clase, SentidoUnico, LongitudM, VelocidadKmh, IdInstantanea, Geom)
            VALUES (60, 6, 50, 51, 'residential', 0, 211.99, 30, 1, geometry::STGeomFromText('LINESTRING (-63.18 -17.78, -63.178 -17.78)', 4326));
            """);
        configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:MigrationDb"] = database }).Build();
        var scripts = DatabaseScriptPath.Find() ?? throw new InvalidOperationException("ScriptDatabase not found.");
        for (var run = 0; run < 2; run++)
            foreach (var script in new[] { "11_Red_Vial.sql", "12_Ruteo.sql" })
            {
                var result = await new DatabaseScriptRunner(configuration).RunAsync(scripts, script);
                Assert.True(result.Succeeded, result.Message);
            }
        await Execute(database, """
            INSERT dbo.RedVialTramos (IdTramo, OsmWayId, IdNodoOrigen, IdNodoDestino, Clase, SentidoUnico, LongitudM, VelocidadKmh, IdInstantanea, Geom)
            VALUES (61, 6, 50, 52, 'residential', 0, 153.21, 30, 1, geometry::STGeomFromText('LINESTRING (-63.18 -17.78, -63.179 -17.781)', 4326));
            INSERT dbo.ArchivosGrafo (IdInstantanea, VersionFormato, VersionMotor, Ruta, TamanoBytes, Suma, CantidadNodos, CantidadAristas, Vigente)
            VALUES (1, 1, '0.1.0', 'santa-cruz.graph', 316, REPLICATE('b', 64), 3, 6, 1);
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
    public async Task The_first_version_of_the_segments_table_is_migrated_to_the_snapshot_key_keeping_its_rows()
    {
        Assert.Equal(2, await Scalar("""
            SELECT COUNT(*) FROM sys.index_columns ic
            JOIN sys.key_constraints kc ON kc.parent_object_id = ic.object_id AND kc.unique_index_id = ic.index_id
            WHERE kc.name = 'PK_RedVialTramos'
            """));
        Assert.Equal(1, await Scalar("SELECT COUNT(*) FROM dbo.RedVialTramos WHERE IdTramo = 60 AND IdInstantanea = 1"));
        Assert.Equal(1, await Scalar("SELECT COUNT(*) FROM sys.indexes WHERE name = 'SIX_RedVialTramos_Geom'"));
        Assert.Equal(2, await Scalar("SELECT COUNT(*) FROM dbo.RedVialTramosVigentes"));
    }

    [SqlServerContainerFact]
    public async Task The_current_graph_file_is_read_with_its_osm_date()
    {
        var archivo = await new SqlArchivoGrafoVigenteSource(configuration).ObtenerAsync(default);
        Assert.NotNull(archivo);
        Assert.Equal((1, "santa-cruz.graph", 316L, new string('b', 64)), (archivo!.IdInstantanea, archivo.Ruta, archivo.TamanoBytes, archivo.Suma));
        Assert.Equal(DateTimeOffset.Parse("2025-12-08T00:00:00Z"), archivo.FechaInstantaneaOsm);
    }

    [SqlServerContainerFact]
    public async Task Restrictions_are_added_listed_and_expired_against_a_segment_of_a_snapshot()
    {
        var repo = new SqlRestriccionRepository(configuration);
        var ahora = DateTimeOffset.UtcNow;
        var incidente = Guid.NewGuid();
        var bloqueo = await repo.InsertarAsync(1, new NuevaRestriccion(60, RestrictionKind.Bloqueo, null, ahora.AddHours(-1), ahora.AddHours(1), incidente), ahora, default);
        var penal = await repo.InsertarAsync(1, new NuevaRestriccion(61, RestrictionKind.Penalizacion, 2500, ahora.AddHours(-1), null), ahora, default);
        await repo.InsertarAsync(1, new NuevaRestriccion(61, RestrictionKind.Bloqueo, null, ahora.AddHours(-3), ahora.AddHours(-2)), ahora, default);

        Assert.Equal((60L, 1, (Guid?)incidente, RestrictionKind.Bloqueo, (uint?)null, true), (bloqueo.IdTramo, bloqueo.IdInstantanea, bloqueo.IdIncidente, bloqueo.Tipo, bloqueo.Factor, bloqueo.Activa));
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(ahora.AddHours(-1).ToUnixTimeSeconds()), bloqueo.Desde);
        Assert.Equal((uint?)2500, penal.Factor);
        Assert.Null(penal.Hasta);
        Assert.Equal([bloqueo.IdRestriccion, penal.IdRestriccion], (await repo.ListarActivasAsync(1, ahora, default)).Select(r => r.IdRestriccion).ToArray());
        Assert.Empty(await repo.ListarActivasAsync(2, ahora, default));

        Assert.True(await repo.ExpirarAsync(bloqueo.IdRestriccion, ahora, default));
        Assert.False(await repo.ExpirarAsync(bloqueo.IdRestriccion, ahora, default));
        Assert.Equal([penal.IdRestriccion], (await repo.ListarActivasAsync(1, ahora, default)).Select(r => r.IdRestriccion).ToArray());

        // The table enforces the contract even if a caller skips RestriccionService.
        await Assert.ThrowsAsync<SqlException>(() => repo.InsertarAsync(1, new NuevaRestriccion(60, RestrictionKind.Penalizacion, 999, ahora, null), ahora, default));
        await Assert.ThrowsAsync<SqlException>(() => repo.InsertarAsync(1, new NuevaRestriccion(60, RestrictionKind.Bloqueo, 2000, ahora, null), ahora, default));
        await Assert.ThrowsAsync<SqlException>(() => repo.InsertarAsync(1, new NuevaRestriccion(60, RestrictionKind.Bloqueo, null, ahora, ahora.AddHours(-1)), ahora, default));
        await Assert.ThrowsAsync<SqlException>(() => repo.InsertarAsync(99, new NuevaRestriccion(60, RestrictionKind.Bloqueo, null, ahora, null), ahora, default));
        await Assert.ThrowsAsync<SqlException>(() => repo.InsertarAsync(1, new NuevaRestriccion(999, RestrictionKind.Bloqueo, null, ahora, null), ahora, default));
    }

    [SqlServerContainerFact]
    public async Task Requested_routes_are_stored_without_account_or_coordinates()
    {
        var repo = new SqlRutasSolicitadasRepository(configuration);
        var fecha = DateTimeOffset.Parse("2026-12-09T12:00:00Z");
        await repo.RegistrarAsync(new RutaSolicitada(fecha, "Web", "grafo", "SinRuta", 608_533_827_635_118_079), default);
        await repo.RegistrarAsync(new RutaSolicitada(fecha, "App", "osrm", "Ruta", null), default);
        Assert.Equal(2, await Scalar("SELECT COUNT(*) FROM dbo.RutasSolicitadas"));
        Assert.Equal(1, await Scalar("SELECT COUNT(*) FROM dbo.RutasSolicitadas WHERE Canal = 'Web' AND Motor = 'grafo' AND Resultado = 'SinRuta' AND CeldaH3Origen = 608533827635118079 AND Fecha = '2026-12-09T12:00:00'"));
        Assert.Equal(1, await Scalar("SELECT COUNT(*) FROM dbo.RutasSolicitadas WHERE Canal = 'App' AND Motor = 'osrm' AND CeldaH3Origen IS NULL"));
        await Assert.ThrowsAsync<SqlException>(() => repo.RegistrarAsync(new RutaSolicitada(fecha, "Tel", "grafo", "Ruta", null), default));
    }
}
