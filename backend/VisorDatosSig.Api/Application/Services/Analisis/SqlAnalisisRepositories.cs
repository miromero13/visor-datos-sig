using System.Data;
using System.Globalization;
using System.Text;
using System.Text.Json;
using AlertaCore;
using Microsoft.Data.SqlClient;

namespace VisorDatosSig.Api;

/// <summary>Catalog of service types (<c>dbo.TiposServicio</c>, script 22).</summary>
public sealed class SqlTiposServicioRepository(IConfiguration configuration) : ITiposServicioRepository
{
    public async Task<IReadOnlyList<TipoServicioCatalogo>> ListarAsync(bool soloActivos, CancellationToken cancellationToken)
    {
        if (!SqlRuteo.Configurado(configuration))
            return soloActivos ? TiposServicio.CatalogoPorDefecto.Where(t => t.Activo).ToList() : TiposServicio.CatalogoPorDefecto;

        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = soloActivos
            ? """
              SELECT Codigo, Nombre, Descripcion, Icono, ColorHex, EnAccesibilidad, TagOsmQuery, Orden, Activo, EsSistema
              FROM dbo.TiposServicio
              WHERE Activo = 1
              ORDER BY Orden, Codigo;
              """
            : """
              SELECT Codigo, Nombre, Descripcion, Icono, ColorHex, EnAccesibilidad, TagOsmQuery, Orden, Activo, EsSistema
              FROM dbo.TiposServicio
              ORDER BY Orden, Codigo;
              """;
        var result = new List<TipoServicioCatalogo>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result.Add(Leer(reader));
        return result;
    }

    public async Task<TipoServicioCatalogo?> ObtenerAsync(string codigo, CancellationToken cancellationToken)
    {
        if (!SqlRuteo.Configurado(configuration))
            return TiposServicio.CatalogoPorDefecto.FirstOrDefault(t => string.Equals(t.Codigo, codigo, StringComparison.OrdinalIgnoreCase));

        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Codigo, Nombre, Descripcion, Icono, ColorHex, EnAccesibilidad, TagOsmQuery, Orden, Activo, EsSistema
            FROM dbo.TiposServicio
            WHERE Codigo = @codigo;
            """;
        command.Parameters.Add("@codigo", SqlDbType.VarChar, 32).Value = codigo;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? Leer(reader) : null;
    }

    public async Task<TipoServicioCatalogo> GuardarAsync(TipoServicioCatalogo tipo, CancellationToken cancellationToken)
    {
        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            MERGE dbo.TiposServicio AS target
            USING (SELECT @codigo AS Codigo) AS src ON target.Codigo = src.Codigo
            WHEN MATCHED THEN
                UPDATE SET Nombre = @nombre, Descripcion = @descripcion, Icono = @icono, ColorHex = @color,
                           EnAccesibilidad = @acc, TagOsmQuery = @osm, Orden = @orden, Activo = @activo,
                           ActualizadoEn = SYSUTCDATETIME()
            WHEN NOT MATCHED THEN
                INSERT (Codigo, Nombre, Descripcion, Icono, ColorHex, EnAccesibilidad, TagOsmQuery, Orden, Activo, EsSistema)
                VALUES (@codigo, @nombre, @descripcion, @icono, @color, @acc, @osm, @orden, @activo, 0);
            SELECT Codigo, Nombre, Descripcion, Icono, ColorHex, EnAccesibilidad, TagOsmQuery, Orden, Activo, EsSistema
            FROM dbo.TiposServicio WHERE Codigo = @codigo;
            """;
        command.Parameters.Add("@codigo", SqlDbType.VarChar, 32).Value = tipo.Codigo;
        command.Parameters.Add("@nombre", SqlDbType.NVarChar, 80).Value = tipo.Nombre;
        command.Parameters.Add("@descripcion", SqlDbType.NVarChar, 250).Value = (object?)tipo.Descripcion ?? DBNull.Value;
        command.Parameters.Add("@icono", SqlDbType.VarChar, 40).Value = tipo.Icono;
        command.Parameters.Add("@color", SqlDbType.Char, 7).Value = tipo.ColorHex;
        command.Parameters.Add("@acc", SqlDbType.Bit).Value = tipo.EnAccesibilidad;
        command.Parameters.Add("@osm", SqlDbType.NVarChar, 300).Value = (object?)tipo.TagOsmQuery ?? DBNull.Value;
        command.Parameters.Add("@orden", SqlDbType.Int).Value = tipo.Orden;
        command.Parameters.Add("@activo", SqlDbType.Bit).Value = tipo.Activo;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        return Leer(reader);
    }

    private static TipoServicioCatalogo Leer(SqlDataReader r) => new(
        r.GetString(0),
        r.GetString(1),
        r.IsDBNull(2) ? null : r.GetString(2),
        r.GetString(3),
        r.GetString(4).Trim(),
        r.GetBoolean(5),
        r.IsDBNull(6) ? null : r.GetString(6),
        r.GetInt32(7),
        r.GetBoolean(8),
        r.GetBoolean(9));
}

/// <summary>Emergency services and infrastructure points (<c>dbo.Servicios</c>, scripts 11, 18 and 22).</summary>
public sealed class SqlServiciosRepository(IConfiguration configuration) : IServiciosRepository
{
    private const string SelectColumns = """
        s.IdServicio, s.Tipo, s.Nombre, s.Geom.STY, s.Geom.STX, s.Fuente, s.FechaFuente, s.OsmTipo, s.OsmId,
        s.Direccion, s.ReferenciaZona, s.Telefono, s.Horario, s.EstadoOperativo, s.Origen, s.VerificadoManual,
        s.Notas, s.MetadatosJson, s.Activo, s.ActualizadoEn
        """;

    public Task<IReadOnlyList<ServicioEmergencia>> ListarAsync(CancellationToken cancellationToken) =>
        ListarAdminAsync(incluirInactivos: false, cancellationToken);

    public async Task<IReadOnlyList<ServicioEmergencia>> ListarAdminAsync(bool incluirInactivos, CancellationToken cancellationToken)
    {
        if (!SqlRuteo.Configurado(configuration)) return [];
        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = incluirInactivos
            ? $"""
              SELECT {SelectColumns}
              FROM dbo.Servicios s
              LEFT JOIN dbo.TiposServicio t ON t.Codigo = s.Tipo
              ORDER BY ISNULL(t.Orden, 999), s.Tipo, s.IdServicio;
              """
            : $"""
              SELECT {SelectColumns}
              FROM dbo.Servicios s
              LEFT JOIN dbo.TiposServicio t ON t.Codigo = s.Tipo
              WHERE s.Activo = 1 AND (t.Codigo IS NULL OR t.Activo = 1)
              ORDER BY ISNULL(t.Orden, 999), s.Tipo, s.IdServicio;
              """;
        var result = new List<ServicioEmergencia>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result.Add(Leer(reader));
        return result;
    }

    public async Task<ServicioEmergencia?> ObtenerAsync(int idServicio, CancellationToken cancellationToken)
    {
        if (!SqlRuteo.Configurado(configuration)) return null;
        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {SelectColumns} FROM dbo.Servicios s WHERE s.IdServicio = @id;";
        command.Parameters.Add("@id", SqlDbType.Int).Value = idServicio;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? Leer(reader) : null;
    }

    public async Task<ServicioEmergencia> CrearAsync(ServicioWriteModel m, string? actor, DateTimeOffset ahora, CancellationToken cancellationToken)
    {
        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            SET QUOTED_IDENTIFIER ON;
            INSERT dbo.Servicios (
                OsmId, OsmTipo, Tipo, Nombre, Geom, Fuente, FechaFuente,
                Direccion, ReferenciaZona, Telefono, Horario, EstadoOperativo,
                Origen, VerificadoManual, Notas, MetadatosJson, Activo,
                CreadoPor, ActualizadoPor, ActualizadoEn
            )
            OUTPUT INSERTED.IdServicio
            VALUES (
                NULL, NULL, @tipo, @nombre, geometry::Point(@lon, @lat, 4326), @fuente, @ahora,
                @direccion, @zona, @telefono, @horario, @estado,
                'Manual', @verificado, @notas, @meta, 1,
                @actor, @actor, @ahora
            );
            """;
        BindWrite(command, m, actor, ahora);
        var id = (int)(await command.ExecuteScalarAsync(cancellationToken))!;
        return (await ObtenerAsync(id, cancellationToken))!;
    }

    public async Task<ServicioEmergencia?> ActualizarAsync(int idServicio, ServicioWriteModel m, string? actor, DateTimeOffset ahora, CancellationToken cancellationToken)
    {
        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SET QUOTED_IDENTIFIER ON;
            UPDATE dbo.Servicios
            SET Tipo = @tipo,
                Nombre = @nombre,
                Geom = geometry::Point(@lon, @lat, 4326),
                Fuente = COALESCE(@fuente, Fuente),
                FechaFuente = @ahora,
                Direccion = @direccion,
                ReferenciaZona = @zona,
                Telefono = @telefono,
                Horario = @horario,
                EstadoOperativo = @estado,
                VerificadoManual = @verificado,
                Notas = @notas,
                MetadatosJson = @meta,
                ActualizadoPor = @actor,
                ActualizadoEn = @ahora
            WHERE IdServicio = @id;
            """;
        command.Parameters.Add("@id", SqlDbType.Int).Value = idServicio;
        BindWrite(command, m, actor, ahora);
        var rows = await command.ExecuteNonQueryAsync(cancellationToken);
        return rows == 0 ? null : await ObtenerAsync(idServicio, cancellationToken);
    }

    public async Task<ServicioEmergencia?> CambiarActivoAsync(int idServicio, bool activo, string? actor, DateTimeOffset ahora, CancellationToken cancellationToken)
    {
        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SET QUOTED_IDENTIFIER ON;
            UPDATE dbo.Servicios
            SET Activo = @activo, ActualizadoPor = @actor, ActualizadoEn = @ahora
            WHERE IdServicio = @id;
            """;
        command.Parameters.Add("@id", SqlDbType.Int).Value = idServicio;
        command.Parameters.Add("@activo", SqlDbType.Bit).Value = activo;
        command.Parameters.Add("@actor", SqlDbType.NVarChar, 120).Value = (object?)actor ?? DBNull.Value;
        command.Parameters.Add("@ahora", SqlDbType.DateTime2).Value = ahora.UtcDateTime;
        var rows = await command.ExecuteNonQueryAsync(cancellationToken);
        return rows == 0 ? null : await ObtenerAsync(idServicio, cancellationToken);
    }

    public async Task<ResultadoSyncAplicada> AplicarSincronizacionAsync(
        IReadOnlyList<ServicioSyncWriteItem> items,
        string? actor,
        DateTimeOffset ahora,
        CancellationToken cancellationToken)
    {
        if (items.Count == 0) return new ResultadoSyncAplicada(0, 0, 0);

        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken);

        await using (var createTemp = connection.CreateCommand())
        {
            createTemp.Transaction = transaction;
            createTemp.CommandText = """
                SET QUOTED_IDENTIFIER ON;
                CREATE TABLE #SyncServicios (
                    OsmTipo CHAR(1) NOT NULL,
                    OsmId BIGINT NOT NULL,
                    Tipo VARCHAR(32) NOT NULL,
                    Nombre NVARCHAR(255) NULL,
                    Lat FLOAT NOT NULL,
                    Lon FLOAT NOT NULL,
                    Direccion NVARCHAR(300) NULL,
                    ReferenciaZona NVARCHAR(150) NULL,
                    Telefono NVARCHAR(80) NULL,
                    Horario NVARCHAR(120) NULL,
                    MetadatosJson NVARCHAR(MAX) NULL,
                    Fuente NVARCHAR(300) NOT NULL,
                    FechaFuente DATETIME2(0) NOT NULL,
                    PRIMARY KEY (OsmTipo, OsmId)
                );
                """;
            await createTemp.ExecuteNonQueryAsync(cancellationToken);
        }

        using (var table = new DataTable())
        {
            table.Columns.Add("OsmTipo", typeof(string));
            table.Columns.Add("OsmId", typeof(long));
            table.Columns.Add("Tipo", typeof(string));
            table.Columns.Add("Nombre", typeof(string));
            table.Columns.Add("Lat", typeof(double));
            table.Columns.Add("Lon", typeof(double));
            table.Columns.Add("Direccion", typeof(string));
            table.Columns.Add("ReferenciaZona", typeof(string));
            table.Columns.Add("Telefono", typeof(string));
            table.Columns.Add("Horario", typeof(string));
            table.Columns.Add("MetadatosJson", typeof(string));
            table.Columns.Add("Fuente", typeof(string));
            table.Columns.Add("FechaFuente", typeof(DateTime));

            foreach (var i in items)
                table.Rows.Add(
                    i.OsmTipo, i.OsmId, i.Tipo,
                    (object?)i.Nombre ?? DBNull.Value,
                    i.Lat, i.Lon,
                    (object?)i.Direccion ?? DBNull.Value,
                    (object?)i.ReferenciaZona ?? DBNull.Value,
                    (object?)i.Telefono ?? DBNull.Value,
                    (object?)i.Horario ?? DBNull.Value,
                    (object?)i.MetadatosJson ?? DBNull.Value,
                    i.Fuente,
                    i.FechaFuente.UtcDateTime);

            using var bulk = new SqlBulkCopy(connection, SqlBulkCopyOptions.Default, transaction)
            {
                DestinationTableName = "#SyncServicios"
            };
            foreach (DataColumn c in table.Columns) bulk.ColumnMappings.Add(c.ColumnName, c.ColumnName);
            await bulk.WriteToServerAsync(table, cancellationToken);
        }

        int insertados = 0, actualizados = 0, omitidos = 0;
        await using (var merge = connection.CreateCommand())
        {
            merge.Transaction = transaction;
            merge.CommandText = """
                SET QUOTED_IDENTIFIER ON;
                DECLARE @omitidos INT = (
                    SELECT COUNT(*)
                    FROM #SyncServicios src
                    INNER JOIN dbo.Servicios dst ON dst.OsmTipo = src.OsmTipo AND dst.OsmId = src.OsmId
                    WHERE dst.VerificadoManual = 1
                );

                UPDATE dst
                SET dst.Tipo = src.Tipo,
                    dst.Nombre = COALESCE(src.Nombre, dst.Nombre),
                    dst.Geom = geometry::Point(src.Lon, src.Lat, 4326),
                    dst.Direccion = COALESCE(src.Direccion, dst.Direccion),
                    dst.ReferenciaZona = COALESCE(src.ReferenciaZona, dst.ReferenciaZona),
                    dst.Telefono = COALESCE(src.Telefono, dst.Telefono),
                    dst.Horario = COALESCE(src.Horario, dst.Horario),
                    dst.MetadatosJson = COALESCE(src.MetadatosJson, dst.MetadatosJson),
                    dst.Fuente = src.Fuente,
                    dst.FechaFuente = src.FechaFuente,
                    dst.Origen = 'Overpass',
                    dst.ActualizadoPor = @actor,
                    dst.ActualizadoEn = @ahora
                FROM dbo.Servicios dst
                INNER JOIN #SyncServicios src ON dst.OsmTipo = src.OsmTipo AND dst.OsmId = src.OsmId
                WHERE dst.VerificadoManual = 0;
                DECLARE @actualizados INT = @@ROWCOUNT;

                INSERT dbo.Servicios (
                    OsmId, OsmTipo, Tipo, Nombre, Geom, Fuente, FechaFuente,
                    Direccion, ReferenciaZona, Telefono, Horario, EstadoOperativo,
                    Origen, VerificadoManual, MetadatosJson, Activo,
                    CreadoPor, ActualizadoPor, ActualizadoEn
                )
                SELECT src.OsmId, src.OsmTipo, src.Tipo, src.Nombre,
                       geometry::Point(src.Lon, src.Lat, 4326), src.Fuente, src.FechaFuente,
                       src.Direccion, src.ReferenciaZona, src.Telefono, src.Horario, 'PorVerificar',
                       'Overpass', 0, src.MetadatosJson, 1,
                       @actor, @actor, @ahora
                FROM #SyncServicios src
                WHERE NOT EXISTS (
                    SELECT 1 FROM dbo.Servicios dst WHERE dst.OsmTipo = src.OsmTipo AND dst.OsmId = src.OsmId
                );
                DECLARE @insertados INT = @@ROWCOUNT;

                DROP TABLE #SyncServicios;
                SELECT @insertados, @actualizados, @omitidos;
                """;
            merge.Parameters.Add("@actor", SqlDbType.NVarChar, 120).Value = (object?)actor ?? DBNull.Value;
            merge.Parameters.Add("@ahora", SqlDbType.DateTime2).Value = ahora.UtcDateTime;
            await using var reader = await merge.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                insertados = reader.GetInt32(0);
                actualizados = reader.GetInt32(1);
                omitidos = reader.GetInt32(2);
            }
        }

        await transaction.CommitAsync(cancellationToken);
        return new ResultadoSyncAplicada(insertados, actualizados, omitidos);
    }

    private static void BindWrite(SqlCommand command, ServicioWriteModel m, string? actor, DateTimeOffset ahora)
    {
        command.Parameters.Add("@tipo", SqlDbType.VarChar, 32).Value = m.Tipo;
        command.Parameters.Add("@nombre", SqlDbType.NVarChar, 255).Value = m.Nombre;
        command.Parameters.Add("@lat", SqlDbType.Float).Value = m.Lat;
        command.Parameters.Add("@lon", SqlDbType.Float).Value = m.Lon;
        command.Parameters.Add("@fuente", SqlDbType.NVarChar, 300).Value = (object?)m.Fuente ?? "Registro manual del equipo";
        command.Parameters.Add("@direccion", SqlDbType.NVarChar, 300).Value = (object?)m.Direccion ?? DBNull.Value;
        command.Parameters.Add("@zona", SqlDbType.NVarChar, 150).Value = (object?)m.ReferenciaZona ?? DBNull.Value;
        command.Parameters.Add("@telefono", SqlDbType.NVarChar, 80).Value = (object?)m.Telefono ?? DBNull.Value;
        command.Parameters.Add("@horario", SqlDbType.NVarChar, 120).Value = (object?)m.Horario ?? DBNull.Value;
        command.Parameters.Add("@estado", SqlDbType.VarChar, 24).Value = m.EstadoOperativo;
        command.Parameters.Add("@verificado", SqlDbType.Bit).Value = m.VerificadoManual;
        command.Parameters.Add("@notas", SqlDbType.NVarChar, 500).Value = (object?)m.Notas ?? DBNull.Value;
        command.Parameters.Add("@meta", SqlDbType.NVarChar, -1).Value = (object?)m.MetadatosJson ?? DBNull.Value;
        command.Parameters.Add("@actor", SqlDbType.NVarChar, 120).Value = (object?)actor ?? DBNull.Value;
        command.Parameters.Add("@ahora", SqlDbType.DateTime2).Value = ahora.UtcDateTime;
    }

    private static ServicioEmergencia Leer(SqlDataReader r) => new(
        r.GetInt32(0),
        r.GetString(1),
        r.IsDBNull(2) ? null : r.GetString(2),
        r.GetDouble(3),
        r.GetDouble(4),
        r.IsDBNull(5) ? null : r.GetString(5),
        r.IsDBNull(6) ? null : SqlRuteo.Utc(r.GetDateTime(6)),
        r.IsDBNull(7) ? null : r.GetString(7),
        r.IsDBNull(8) ? null : r.GetInt64(8),
        r.IsDBNull(9) ? null : r.GetString(9),
        r.IsDBNull(10) ? null : r.GetString(10),
        r.IsDBNull(11) ? null : r.GetString(11),
        r.IsDBNull(12) ? null : r.GetString(12),
        r.IsDBNull(13) ? EstadosOperativosServicio.PorVerificar : r.GetString(13),
        r.IsDBNull(14) ? OrigenesServicio.OsmPbf : r.GetString(14),
        !r.IsDBNull(15) && r.GetBoolean(15),
        r.IsDBNull(16) ? null : r.GetString(16),
        r.IsDBNull(17) ? null : r.GetString(17),
        r.IsDBNull(18) || r.GetBoolean(18),
        r.IsDBNull(19) ? null : SqlRuteo.Utc(r.GetDateTime(19)));
}

/// <summary><c>dbo.Hexagonos</c> of resolution 9 (scripts 18 and 22) with bulk H3 expansion.</summary>
public sealed class SqlHexagonosRepository(IConfiguration configuration) : IHexagonosRepository
{
    public async Task<IReadOnlyList<PoblacionHex>> ListarAsync(CancellationToken cancellationToken)
    {
        if (!SqlRuteo.Configurado(configuration)) return [];
        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT IdHex, Poblacion, FuentePoblacion, FechaFuente, Origen
            FROM dbo.Hexagonos
            WHERE Resolucion = 9 AND Activo = 1
            ORDER BY IdHex;
            """;
        var result = new List<PoblacionHex>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            result.Add(new PoblacionHex(
                reader.GetInt64(0),
                reader.GetDecimal(1),
                reader.GetString(2),
                DateOnly.FromDateTime(reader.GetDateTime(3)),
                reader.IsDBNull(4) ? "WorldPop" : reader.GetString(4)));
        return result;
    }

    public async Task<ResultadoExpansionHexagonos> ExpandirAsync(
        IReadOnlyList<long> celdas,
        string fuente,
        DateOnly fechaFuente,
        CancellationToken cancellationToken)
    {
        var unicas = celdas.Distinct().ToList();
        if (unicas.Count == 0) return new ResultadoExpansionHexagonos(0, 0);

        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken);

        await using (var createTemp = connection.CreateCommand())
        {
            createTemp.Transaction = transaction;
            createTemp.CommandText = """
                CREATE TABLE #ExpHex (
                    IdHex BIGINT NOT NULL PRIMARY KEY,
                    Wkt NVARCHAR(MAX) NOT NULL
                );
                """;
            await createTemp.ExecuteNonQueryAsync(cancellationToken);
        }

        using (var table = new DataTable())
        {
            table.Columns.Add("IdHex", typeof(long));
            table.Columns.Add("Wkt", typeof(string));
            foreach (var idHex in unicas)
            {
                var (_, _, anillo) = GeometriaHex.De(idHex);
                table.Rows.Add(idHex, PoligonoWkt(anillo));
            }
            using var bulk = new SqlBulkCopy(connection, SqlBulkCopyOptions.Default, transaction)
            {
                DestinationTableName = "#ExpHex"
            };
            bulk.ColumnMappings.Add("IdHex", "IdHex");
            bulk.ColumnMappings.Add("Wkt", "Wkt");
            await bulk.WriteToServerAsync(table, cancellationToken);
        }

        int insertados;
        await using (var insert = connection.CreateCommand())
        {
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT dbo.Hexagonos (IdHex, Resolucion, Poblacion, FuentePoblacion, FechaFuente, Geom, Origen, Activo)
                SELECT e.IdHex, 9, 0, @fuente, @fecha, geometry::STGeomFromText(e.Wkt, 4326), 'ExpansionPanel', 1
                FROM #ExpHex e
                WHERE NOT EXISTS (SELECT 1 FROM dbo.Hexagonos h WHERE h.IdHex = e.IdHex);
                DECLARE @ins INT = @@ROWCOUNT;
                UPDATE h
                SET h.Activo = 1
                FROM dbo.Hexagonos h
                INNER JOIN #ExpHex e ON e.IdHex = h.IdHex
                WHERE h.Activo = 0;
                DROP TABLE #ExpHex;
                SELECT @ins;
                """;
            insert.Parameters.Add("@fuente", SqlDbType.NVarChar, 300).Value = fuente;
            insert.Parameters.Add("@fecha", SqlDbType.Date).Value = fechaFuente.ToDateTime(TimeOnly.MinValue);
            insertados = (int)(await insert.ExecuteScalarAsync(cancellationToken))!;
        }

        await transaction.CommitAsync(cancellationToken);
        return new ResultadoExpansionHexagonos(insertados, unicas.Count - insertados);
    }

    public async Task<int> EliminarExpansionAsync(IReadOnlyList<long> celdas, CancellationToken cancellationToken)
    {
        var unicas = celdas.Distinct().ToList();
        if (unicas.Count == 0) return 0;

        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken);

        await using (var createTemp = connection.CreateCommand())
        {
            createTemp.Transaction = transaction;
            createTemp.CommandText = "CREATE TABLE #DelHex (IdHex BIGINT NOT NULL PRIMARY KEY);";
            await createTemp.ExecuteNonQueryAsync(cancellationToken);
        }

        using (var table = new DataTable())
        {
            table.Columns.Add("IdHex", typeof(long));
            foreach (var idHex in unicas) table.Rows.Add(idHex);
            using var bulk = new SqlBulkCopy(connection, SqlBulkCopyOptions.Default, transaction)
            {
                DestinationTableName = "#DelHex"
            };
            bulk.ColumnMappings.Add("IdHex", "IdHex");
            await bulk.WriteToServerAsync(table, cancellationToken);
        }

        int eliminados;
        await using (var del = connection.CreateCommand())
        {
            del.Transaction = transaction;
            del.CommandText = """
                DELETE h
                FROM dbo.Hexagonos h
                INNER JOIN #DelHex d ON d.IdHex = h.IdHex
                WHERE h.Origen = 'ExpansionPanel';
                DECLARE @n INT = @@ROWCOUNT;
                DROP TABLE #DelHex;
                SELECT @n;
                """;
            eliminados = (int)(await del.ExecuteScalarAsync(cancellationToken))!;
        }

        await transaction.CommitAsync(cancellationToken);
        return eliminados;
    }

    private static string PoligonoWkt(double[][] anillo)
    {
        var sb = new StringBuilder("POLYGON ((");
        for (var i = 0; i < anillo.Length; i++)
        {
            if (i > 0) sb.Append(", ");
            sb.Append(anillo[i][0].ToString("0.#######", CultureInfo.InvariantCulture));
            sb.Append(' ');
            sb.Append(anillo[i][1].ToString("0.#######", CultureInfo.InvariantCulture));
        }
        sb.Append("))");
        return sb.ToString();
    }
}

/// <summary><c>dbo.SusceptibilidadTramo</c> (script 18): the model version loaded last for the snapshot.</summary>
public sealed class SqlSusceptibilidadRepository(IConfiguration configuration) : ISusceptibilidadRepository
{
    public async Task<IReadOnlyList<SusceptibilidadFila>> ListarAsync(int idInstantanea, CancellationToken cancellationToken)
    {
        if (!SqlRuteo.Configurado(configuration)) return [];
        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT s.IdTramo, s.VersionModelo, s.Indice, s.Clase, s.Fuente, s.FechaModelo
            FROM dbo.SusceptibilidadTramo s
            WHERE s.IdInstantanea = @instantanea
              AND s.VersionModelo = (SELECT TOP (1) v.VersionModelo FROM dbo.SusceptibilidadTramo v
                                     WHERE v.IdInstantanea = @instantanea ORDER BY v.FechaCarga DESC, v.VersionModelo DESC)
            ORDER BY s.IdTramo;
            """;
        command.Parameters.Add("@instantanea", SqlDbType.Int).Value = idInstantanea;
        var result = new List<SusceptibilidadFila>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            result.Add(new SusceptibilidadFila(reader.GetInt64(0), reader.GetString(1), reader.GetDecimal(2), reader.GetString(3), reader.GetString(4), DateOnly.FromDateTime(reader.GetDateTime(5))));
        return result;
    }
}

/// <summary>Reports per H3 cell from <c>dbo.Incidentes</c> (script 14), without Rechazado and Fusionado.</summary>
public sealed class SqlConteoReportesSource(IConfiguration configuration) : IConteoReportesSource
{
    public async Task<IReadOnlyList<ConteoCelda>> ContarAsync(FiltroConcentracion filtro, CancellationToken cancellationToken)
    {
        if (!SqlRuteo.Configurado(configuration)) return [];
        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT i.CeldaH3, COUNT(*)
            FROM dbo.Incidentes i
            INNER JOIN dbo.TiposIncidente t ON t.IdTipo = i.IdTipo
            WHERE i.FechaReporte >= @desde AND i.FechaReporte < @hasta
              AND i.Estado NOT IN ('Rechazado', 'Fusionado')
              AND i.CeldaH3 IS NOT NULL
              AND (@categoria IS NULL OR t.Categoria = @categoria)
              AND (@tipo IS NULL OR i.IdTipo = @tipo)
            GROUP BY i.CeldaH3
            ORDER BY i.CeldaH3;
            """;
        command.Parameters.Add("@desde", SqlDbType.DateTime2).Value = filtro.Desde.UtcDateTime;
        command.Parameters.Add("@hasta", SqlDbType.DateTime2).Value = filtro.Hasta.UtcDateTime;
        command.Parameters.Add("@categoria", SqlDbType.VarChar, 20).Value = (object?)filtro.Categoria ?? DBNull.Value;
        command.Parameters.Add("@tipo", SqlDbType.Int).Value = (object?)filtro.IdTipo ?? DBNull.Value;
        var result = new List<ConteoCelda>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result.Add(new ConteoCelda(reader.GetInt64(0), reader.GetInt32(1)));
        return result;
    }
}

/// <summary><c>dbo.EscenariosAccesibilidad</c> and <c>dbo.ResultadosAccesibilidad</c> (script 18).</summary>
public sealed class SqlEscenarioRepository(IConfiguration configuration) : IEscenarioRepository
{
    private const string Columnas = "IdEscenario, Tipo, Nombre, Fecha, Instante, IdArchivoGrafo, IdInstantanea, SumaGrafo, SumaServicios, MaxAjusteM, Tramos, Resumen, DuracionCalculoMs";

    private sealed record TramoJson(long IdTramo, string Tipo, uint? Factor, DateTimeOffset? Desde, DateTimeOffset? Hasta);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal static string TramosJson(IReadOnlyList<TramoEscenario> tramos) =>
        JsonSerializer.Serialize(tramos.Select(t => new TramoJson(t.IdTramo, t.Tipo.ToString(), t.Factor, t.Desde, t.Hasta)), Json);

    internal static IReadOnlyList<TramoEscenario> LeerTramos(string json) =>
        (JsonSerializer.Deserialize<List<TramoJson>>(json, Json) ?? [])
            .Select(t => new TramoEscenario(t.IdTramo, Enum.Parse<RestrictionKind>(t.Tipo), t.Factor, t.Desde, t.Hasta)).ToList();

    public async Task<EscenarioGuardado> GuardarAsync(NuevoEscenario e, CancellationToken cancellationToken)
    {
        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"""
            INSERT dbo.EscenariosAccesibilidad (Tipo, Nombre, Fecha, Instante, IdArchivoGrafo, IdInstantanea, SumaGrafo, SumaServicios, MaxAjusteM, Tramos, Resumen, DuracionCalculoMs)
            OUTPUT INSERTED.IdEscenario
            VALUES (@tipo, @nombre, @fecha, @instante, @archivo, @instantanea, @sumaGrafo, @sumaServicios, @ajuste, @tramos, @resumen, @ms);
            """;
        command.Parameters.Add("@tipo", SqlDbType.VarChar, 10).Value = e.Tipo;
        command.Parameters.Add("@nombre", SqlDbType.NVarChar, 120).Value = (object?)e.Nombre ?? DBNull.Value;
        command.Parameters.Add("@fecha", SqlDbType.DateTime2).Value = e.Fecha.UtcDateTime;
        command.Parameters.Add("@instante", SqlDbType.DateTime2).Value = e.Instante.UtcDateTime;
        command.Parameters.Add("@archivo", SqlDbType.Int).Value = e.IdArchivoGrafo;
        command.Parameters.Add("@instantanea", SqlDbType.Int).Value = e.IdInstantanea;
        command.Parameters.Add("@sumaGrafo", SqlDbType.Char, 64).Value = e.SumaGrafo;
        command.Parameters.Add("@sumaServicios", SqlDbType.Char, 64).Value = e.SumaServicios;
        command.Parameters.Add("@ajuste", SqlDbType.Decimal).Value = (decimal)e.MaxAjusteM;
        command.Parameters["@ajuste"].Precision = 9;
        command.Parameters["@ajuste"].Scale = 2;
        command.Parameters.Add("@tramos", SqlDbType.NVarChar, -1).Value = TramosJson(e.Tramos);
        command.Parameters.Add("@resumen", SqlDbType.NVarChar, -1).Value = e.Resumen;
        command.Parameters.Add("@ms", SqlDbType.Int).Value = e.DuracionCalculoMs;
        var id = (int)(await command.ExecuteScalarAsync(cancellationToken))!;

        using var tabla = new DataTable();
        tabla.Columns.Add("IdEscenario", typeof(int));
        tabla.Columns.Add("TipoServicio", typeof(string));
        tabla.Columns.Add("IdHex", typeof(long));
        tabla.Columns.Add("CostoMs", typeof(long));
        tabla.Columns.Add("Minutos", typeof(int));
        foreach (var (tipo, celdas) in e.Resultados)
            foreach (var c in celdas)
                tabla.Rows.Add(id, tipo, c.IdHex, (object?)c.CostoMs ?? DBNull.Value, (object?)c.Minutos ?? DBNull.Value);
        using (var bulk = new SqlBulkCopy(connection, SqlBulkCopyOptions.CheckConstraints, transaction) { DestinationTableName = "dbo.ResultadosAccesibilidad" })
        {
            foreach (DataColumn column in tabla.Columns) bulk.ColumnMappings.Add(column.ColumnName, column.ColumnName);
            await bulk.WriteToServerAsync(tabla, cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
        return (await ObtenerAsync(id, cancellationToken))!;
    }

    public async Task<IReadOnlyList<EscenarioGuardado>> ListarAsync(int maximo, CancellationToken cancellationToken)
    {
        if (!SqlRuteo.Configurado(configuration)) return [];
        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT TOP (@maximo) {Columnas} FROM dbo.EscenariosAccesibilidad ORDER BY IdEscenario DESC;";
        command.Parameters.Add("@maximo", SqlDbType.Int).Value = maximo;
        var result = new List<EscenarioGuardado>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result.Add(Leer(reader));
        return result;
    }

    public async Task<EscenarioGuardado?> ObtenerAsync(int idEscenario, CancellationToken cancellationToken)
    {
        if (!SqlRuteo.Configurado(configuration)) return null;
        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {Columnas} FROM dbo.EscenariosAccesibilidad WHERE IdEscenario = @id;";
        command.Parameters.Add("@id", SqlDbType.Int).Value = idEscenario;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? Leer(reader) : null;
    }

    public async Task<IReadOnlyList<ResultadoCelda>> ResultadosAsync(int idEscenario, string tipoServicio, CancellationToken cancellationToken)
    {
        if (!SqlRuteo.Configurado(configuration)) return [];
        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT IdHex, CostoMs FROM dbo.ResultadosAccesibilidad WHERE IdEscenario = @id AND TipoServicio = @tipo ORDER BY IdHex;";
        command.Parameters.Add("@id", SqlDbType.Int).Value = idEscenario;
        command.Parameters.Add("@tipo", SqlDbType.VarChar, 32).Value = tipoServicio;
        var result = new List<ResultadoCelda>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result.Add(new ResultadoCelda(reader.GetInt64(0), reader.IsDBNull(1) ? null : reader.GetInt64(1)));
        return result;
    }

    private static EscenarioGuardado Leer(SqlDataReader r) => new(
        r.GetInt32(0),
        r.GetString(1),
        r.IsDBNull(2) ? null : r.GetString(2),
        SqlRuteo.Utc(r.GetDateTime(3)),
        SqlRuteo.Utc(r.GetDateTime(4)),
        r.GetInt32(5),
        r.GetInt32(6),
        r.GetString(7).Trim(),
        r.GetString(8).Trim(),
        (double)r.GetDecimal(9),
        LeerTramos(r.GetString(10)),
        r.GetString(11),
        r.GetInt32(12));
}
