using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;

namespace VisorDatosSig.Api;

/// <summary>
/// Incidents, types and responsible entities in SQL Server (<c>ScriptDatabase/14_Incidentes.sql</c>) and the idempotency
/// keys of reports (<c>ScriptDatabase/16_Idempotencia_Incidentes.sql</c>).
/// </summary>
public sealed class SqlIncidenteRepository(IConfiguration configuration) : IIncidenteRepository
{
    private const string ColumnasTipo = "IdTipo, Codigo, Categoria, Nombre, RestriccionRuteo, FactorPenalizacion, RadioPenalizacionM, VigenciaPorDefectoHoras, VigenciaHastaResolver, IdEntidadSugerida, MuestraAvisoSeguridad, Prioridad, GeneraOrdenCuadrilla";
    private const string ColumnasEntidad = "IdEntidad, Nombre, CanalOficialUrl, CanalOficialTexto, Verificado, FuenteVerificacion, Activa";
    private const string ColumnasIncidente = """
        i.IdIncidente, i.CodigoSeguimiento, i.IdTipo, i.Estado, i.Geom.STY, i.Geom.STX, i.CeldaH3, i.Descripcion, i.FotoClave, i.FotoEliminadaEn,
        i.Origen, i.IdCuentaReportante, i.CuentaDesvinculadaEn, i.FechaReporte, i.IdValidador, i.FechaValidacion, i.VigenteHasta,
        i.IdEntidadDerivada, i.FechaDerivacion, i.UltimaEvidenciaEn, i.IdIncidenteFusion, i.FechaCierre
        """;

    private async Task<SqlConnection> AbrirAsync(CancellationToken cancellationToken)
    {
        var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    private static object Db(object? value) => value ?? DBNull.Value;
    private static object Db(DateTimeOffset? value) => value is { } v ? v.UtcDateTime : DBNull.Value;
    private static DateTimeOffset? Fecha(SqlDataReader r, int i) => r.IsDBNull(i) ? null : SqlRuteo.Utc(r.GetDateTime(i));

    public async Task<IReadOnlyList<TipoIncidente>> ListarTiposAsync(CancellationToken cancellationToken)
    {
        await using var connection = await AbrirAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {ColumnasTipo} FROM dbo.TiposIncidente ORDER BY IdTipo;";
        var result = new List<TipoIncidente>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result.Add(LeerTipo(reader));
        return result;
    }

    public async Task<ActualizacionTipoIncidente?> ActualizarTipoAsync(int idTipo, CambioTipoIncidente cambio, DateTimeOffset ahora, CancellationToken cancellationToken)
    {
        await using var connection = await AbrirAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            UPDATE dbo.TiposIncidente
            SET FactorPenalizacion = COALESCE(@factor, FactorPenalizacion),
                RadioPenalizacionM = COALESCE(@radio, RadioPenalizacionM),
                VigenciaPorDefectoHoras = COALESCE(@vigencia, VigenciaPorDefectoHoras),
                Prioridad = CASE WHEN @cambiarPrioridad = 1 THEN @prioridad ELSE Prioridad END,
                GeneraOrdenCuadrilla = COALESCE(@generaOrden, GeneraOrdenCuadrilla),
                FechaActualizacion = @ahora
            OUTPUT {string.Join(", ", ColumnasTipo.Split(", ").Select(c => "INSERTED." + c))}
            WHERE IdTipo = @id AND ((@cambiarPrioridad = 0 AND @generaOrden IS NULL) OR EXISTS (
                SELECT CASE WHEN @cambiarPrioridad = 1 THEN @prioridad ELSE Prioridad END, COALESCE(@generaOrden, GeneraOrdenCuadrilla),
                       COALESCE(@factor, FactorPenalizacion), COALESCE(@radio, RadioPenalizacionM), COALESCE(@vigencia, VigenciaPorDefectoHoras)
                EXCEPT
                SELECT Prioridad, GeneraOrdenCuadrilla, FactorPenalizacion, RadioPenalizacionM, VigenciaPorDefectoHoras
            ));
            IF @@ROWCOUNT = 0
                SELECT {ColumnasTipo} FROM dbo.TiposIncidente WHERE IdTipo = @id;
            """;
        command.Parameters.Add("@id", SqlDbType.Int).Value = idTipo;
        command.Parameters.Add("@factor", SqlDbType.Int).Value = Db(cambio.FactorPenalizacion);
        command.Parameters.Add("@radio", SqlDbType.Int).Value = Db(cambio.RadioPenalizacionM);
        command.Parameters.Add("@vigencia", SqlDbType.Int).Value = Db(cambio.VigenciaPorDefectoHoras);
        command.Parameters.Add("@cambiarPrioridad", SqlDbType.Bit).Value = cambio.CambiarPrioridad;
        command.Parameters.Add("@prioridad", SqlDbType.Int).Value = Db(cambio.Prioridad);
        command.Parameters.Add("@generaOrden", SqlDbType.Bit).Value = Db(cambio.GeneraOrdenCuadrilla);
        command.Parameters.Add("@ahora", SqlDbType.DateTime2).Value = ahora.UtcDateTime;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (await reader.ReadAsync(cancellationToken)) return new(LeerTipo(reader), Modificado: true);
        // The UPDATE returned no row; read the current type, if it exists, without updating its timestamp.
        return await reader.NextResultAsync(cancellationToken) && await reader.ReadAsync(cancellationToken)
            ? new(LeerTipo(reader), Modificado: false)
            : null;
    }

    public async Task<IReadOnlyList<EntidadResponsable>> ListarEntidadesAsync(CancellationToken cancellationToken)
    {
        await using var connection = await AbrirAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {ColumnasEntidad} FROM dbo.EntidadesResponsables ORDER BY Nombre, IdEntidad;";
        var result = new List<EntidadResponsable>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result.Add(LeerEntidad(reader));
        return result;
    }

    public async Task<EntidadResponsable> CrearEntidadAsync(DatosEntidad datos, DateTimeOffset ahora, CancellationToken cancellationToken)
    {
        await using var connection = await AbrirAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            INSERT dbo.EntidadesResponsables (Nombre, CanalOficialUrl, CanalOficialTexto, Verificado, FuenteVerificacion, Activa, FechaRegistro)
            OUTPUT {string.Join(", ", ColumnasEntidad.Split(", ").Select(c => "INSERTED." + c))}
            VALUES (@nombre, @url, @texto, @verificado, @fuente, @activa, @ahora);
            """;
        ParametrosEntidad(command, datos, ahora);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) throw new InvalidOperationException("La entidad no se registró.");
        return LeerEntidad(reader);
    }

    public async Task<EntidadResponsable?> ActualizarEntidadAsync(int idEntidad, DatosEntidad datos, DateTimeOffset ahora, CancellationToken cancellationToken)
    {
        await using var connection = await AbrirAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            UPDATE dbo.EntidadesResponsables
            SET Nombre = @nombre, CanalOficialUrl = @url, CanalOficialTexto = @texto, Verificado = @verificado,
                FuenteVerificacion = @fuente, Activa = @activa, FechaActualizacion = @ahora
            OUTPUT {string.Join(", ", ColumnasEntidad.Split(", ").Select(c => "INSERTED." + c))}
            WHERE IdEntidad = @id;
            """;
        command.Parameters.Add("@id", SqlDbType.Int).Value = idEntidad;
        ParametrosEntidad(command, datos, ahora);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? LeerEntidad(reader) : null;
    }

    private static void ParametrosEntidad(SqlCommand command, DatosEntidad datos, DateTimeOffset ahora)
    {
        command.Parameters.Add("@nombre", SqlDbType.NVarChar, 150).Value = datos.Nombre;
        command.Parameters.Add("@url", SqlDbType.NVarChar, 500).Value = Db(datos.CanalOficialUrl);
        command.Parameters.Add("@texto", SqlDbType.NVarChar, 300).Value = Db(datos.CanalOficialTexto);
        command.Parameters.Add("@verificado", SqlDbType.Bit).Value = datos.Verificado;
        command.Parameters.Add("@fuente", SqlDbType.NVarChar, 500).Value = Db(datos.FuenteVerificacion);
        command.Parameters.Add("@activa", SqlDbType.Bit).Value = datos.Activa;
        command.Parameters.Add("@ahora", SqlDbType.DateTime2).Value = ahora.UtcDateTime;
    }

    private const string InsertIncidente = """
            INSERT dbo.Incidentes (IdIncidente, CodigoSeguimiento, IdTipo, Estado, Geom, CeldaH3, Descripcion, FotoClave, FotoEliminadaEn,
                Origen, IdCuentaReportante, CuentaDesvinculadaEn, FechaReporte, IdValidador, FechaValidacion, VigenteHasta,
                IdEntidadDerivada, FechaDerivacion, UltimaEvidenciaEn, IdIncidenteFusion, FechaCierre)
            VALUES (@id, @codigo, @tipo, @estado, geometry::Point(@lon, @lat, 4326), @celda, @descripcion, @foto, @fotoEliminada,
                @origen, @cuenta, @desvinculada, @fecha, @validador, @fechaValidacion, @vigenteHasta,
                @entidad, @fechaDerivacion, @evidencia, @fusion, @cierre);
            """;

    public async Task InsertarAsync(Incidente i, CancellationToken cancellationToken)
    {
        await using var connection = await AbrirAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = InsertIncidente;
        ParametrosInsert(command, i);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static void ParametrosInsert(SqlCommand command, Incidente i)
    {
        command.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = i.IdIncidente;
        command.Parameters.Add("@codigo", SqlDbType.VarChar, 20).Value = i.CodigoSeguimiento;
        command.Parameters.Add("@lat", SqlDbType.Float).Value = i.Lat;
        command.Parameters.Add("@lon", SqlDbType.Float).Value = i.Lon;
        command.Parameters.Add("@celda", SqlDbType.BigInt).Value = Db(i.CeldaH3);
        command.Parameters.Add("@descripcion", SqlDbType.NVarChar, IncidenteOptions.MaxDescripcion).Value = Db(i.Descripcion);
        command.Parameters.Add("@foto", SqlDbType.VarChar, 100).Value = Db(i.FotoClave);
        command.Parameters.Add("@fotoEliminada", SqlDbType.DateTime2).Value = Db(i.FotoEliminadaEn);
        command.Parameters.Add("@origen", SqlDbType.VarChar, 10).Value = i.Origen;
        command.Parameters.Add("@cuenta", SqlDbType.UniqueIdentifier).Value = Db(i.IdCuentaReportante);
        command.Parameters.Add("@desvinculada", SqlDbType.DateTime2).Value = Db(i.CuentaDesvinculadaEn);
        command.Parameters.Add("@fecha", SqlDbType.DateTime2).Value = i.FechaReporte.UtcDateTime;
        ParametrosMutables(command, i);
    }

    public async Task<RegistroIdempotencia?> BuscarIdempotenciaAsync(Guid idCuenta, string clave, DateTimeOffset desde, CancellationToken cancellationToken)
    {
        await using var connection = await AbrirAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT IdCuenta, Clave, HashSolicitud, IdIncidente, FechaRegistro
            FROM dbo.IncidentesIdempotencia
            WHERE IdCuenta = @cuenta AND Clave = @clave AND FechaRegistro >= @desde;
            """;
        ParametrosClave(command, idCuenta, clave, desde);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? LeerRegistro(reader) : null;
    }

    public async Task<RegistroIdempotencia?> InsertarConIdempotenciaAsync(Incidente incidente, RegistroIdempotencia registro, DateTimeOffset desde, CancellationToken cancellationToken)
    {
        try
        {
            await using var connection = await AbrirAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            // The key row is read with UPDLOCK, HOLDLOCK: a simultaneous request with the same key waits here until this
            // transaction commits and then finds the key, so only one incident is inserted.
            command.CommandText = $"""
                SET XACT_ABORT ON;
                BEGIN TRANSACTION;
                DELETE FROM dbo.IncidentesIdempotencia WHERE IdCuenta = @cuenta AND Clave = @clave AND FechaRegistro < @desde;
                DECLARE @previo TABLE (IdCuenta UNIQUEIDENTIFIER, Clave VARCHAR(100), HashSolicitud CHAR(64), IdIncidente UNIQUEIDENTIFIER, FechaRegistro DATETIME2);
                INSERT @previo SELECT IdCuenta, Clave, HashSolicitud, IdIncidente, FechaRegistro
                FROM dbo.IncidentesIdempotencia WITH (UPDLOCK, HOLDLOCK) WHERE IdCuenta = @cuenta AND Clave = @clave;
                IF NOT EXISTS (SELECT 1 FROM @previo)
                BEGIN
                    {InsertIncidente}
                    INSERT dbo.IncidentesIdempotencia (IdCuenta, Clave, HashSolicitud, IdIncidente, FechaRegistro)
                    VALUES (@cuenta, @clave, @hash, @id, @registro);
                END;
                COMMIT TRANSACTION;
                SELECT IdCuenta, Clave, HashSolicitud, IdIncidente, FechaRegistro FROM @previo;
                """;
            ParametrosInsert(command, incidente);
            command.Parameters["@cuenta"].Value = registro.IdCuenta;
            command.Parameters.Add("@clave", SqlDbType.VarChar, IncidenteEndpoints.MaxClaveIdempotencia).Value = registro.Clave;
            command.Parameters.Add("@desde", SqlDbType.DateTime2).Value = desde.UtcDateTime;
            command.Parameters.Add("@hash", SqlDbType.Char, 64).Value = registro.Hash;
            command.Parameters.Add("@registro", SqlDbType.DateTime2).Value = registro.FechaRegistro.UtcDateTime;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            return await reader.ReadAsync(cancellationToken) ? LeerRegistro(reader) : null;
        }
        catch (SqlException exception) when (exception.Number is 2627 or 2601 or 1205)
        {
            // Duplicate key or deadlock victim against a simultaneous request with the same key: it won; return its key.
            return await BuscarIdempotenciaAsync(registro.IdCuenta, registro.Clave, desde, cancellationToken)
                ?? throw new InvalidOperationException("La clave de idempotencia no se pudo registrar.", exception);
        }
    }

    public async Task<int> BorrarIdempotenciaVencidaAsync(DateTimeOffset desde, CancellationToken cancellationToken)
    {
        await using var connection = await AbrirAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM dbo.IncidentesIdempotencia WHERE FechaRegistro < @desde;";
        command.Parameters.Add("@desde", SqlDbType.DateTime2).Value = desde.UtcDateTime;
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static void ParametrosClave(SqlCommand command, Guid idCuenta, string clave, DateTimeOffset desde)
    {
        command.Parameters.Add("@cuenta", SqlDbType.UniqueIdentifier).Value = idCuenta;
        command.Parameters.Add("@clave", SqlDbType.VarChar, IncidenteEndpoints.MaxClaveIdempotencia).Value = clave;
        command.Parameters.Add("@desde", SqlDbType.DateTime2).Value = desde.UtcDateTime;
    }

    private static RegistroIdempotencia LeerRegistro(SqlDataReader r) =>
        new(r.GetGuid(0), r.GetString(1), r.GetString(2).Trim(), r.GetGuid(3), SqlRuteo.Utc(r.GetDateTime(4)));

    /// <summary>The columns a transition may change (everything but identity, location, reporter, report date and photo).</summary>
    private static void ParametrosMutables(SqlCommand command, Incidente i)
    {
        command.Parameters.Add("@tipo", SqlDbType.Int).Value = i.IdTipo;
        command.Parameters.Add("@estado", SqlDbType.VarChar, 10).Value = i.Estado;
        command.Parameters.Add("@validador", SqlDbType.UniqueIdentifier).Value = Db(i.IdValidador);
        command.Parameters.Add("@fechaValidacion", SqlDbType.DateTime2).Value = Db(i.FechaValidacion);
        command.Parameters.Add("@vigenteHasta", SqlDbType.DateTime2).Value = Db(i.VigenteHasta);
        command.Parameters.Add("@entidad", SqlDbType.Int).Value = Db(i.IdEntidadDerivada);
        command.Parameters.Add("@fechaDerivacion", SqlDbType.DateTime2).Value = Db(i.FechaDerivacion);
        command.Parameters.Add("@evidencia", SqlDbType.DateTime2).Value = Db(i.UltimaEvidenciaEn);
        command.Parameters.Add("@fusion", SqlDbType.UniqueIdentifier).Value = Db(i.IdIncidenteFusion);
        command.Parameters.Add("@cierre", SqlDbType.DateTime2).Value = Db(i.FechaCierre);
    }

    public async Task<Incidente?> ObtenerAsync(Guid idIncidente, CancellationToken cancellationToken)
    {
        var lista = await ConsultarAsync($"SELECT {ColumnasIncidente} FROM dbo.Incidentes i WHERE i.IdIncidente = @id;",
            c => c.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = idIncidente, cancellationToken);
        return lista.FirstOrDefault();
    }

    public async Task<PaginaIncidentes> ListarAsync(FiltroIncidentes filtro, CancellationToken cancellationToken)
    {
        var (where, parametros) = Filtro(filtro.Estados, filtro.IdTipos, filtro.Bbox);
        var join = filtro.OrdenarPorPrioridad ? "JOIN dbo.TiposIncidente t ON t.IdTipo = i.IdTipo" : "";
        var orden = filtro.OrdenarPorPrioridad
            ? "CASE WHEN t.Prioridad IS NULL THEN 1 ELSE 0 END, t.Prioridad, i.FechaReporte, i.IdIncidente"
            : "i.FechaReporte DESC, i.IdIncidente";
        await using var connection = await AbrirAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT COUNT(*) FROM dbo.Incidentes i WHERE {where};
            SELECT {ColumnasIncidente} FROM dbo.Incidentes i {join} WHERE {where}
            ORDER BY {orden}
            OFFSET @offset ROWS FETCH NEXT @size ROWS ONLY;
            """;
        parametros(command);
        command.Parameters.Add("@offset", SqlDbType.Int).Value = (filtro.Page - 1) * filtro.PageSize;
        command.Parameters.Add("@size", SqlDbType.Int).Value = filtro.PageSize;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        var total = reader.GetInt32(0);
        await reader.NextResultAsync(cancellationToken);
        var items = new List<Incidente>();
        while (await reader.ReadAsync(cancellationToken)) items.Add(LeerIncidente(reader));
        return new PaginaIncidentes(items, total, filtro.Page, filtro.PageSize);
    }

    public Task<IReadOnlyList<Incidente>> ListarDeCuentaAsync(Guid idCuenta, CancellationToken cancellationToken) =>
        ConsultarAsync($"SELECT {ColumnasIncidente} FROM dbo.Incidentes i WHERE i.IdCuentaReportante = @cuenta ORDER BY i.FechaReporte DESC, i.IdIncidente;",
            c => c.Parameters.Add("@cuenta", SqlDbType.UniqueIdentifier).Value = idCuenta, cancellationToken);

    public Task<IReadOnlyList<Incidente>> ListarPublicosAsync(Bbox? bbox, IReadOnlyCollection<int> idTipos, DateTimeOffset ahora, int maximo, CancellationToken cancellationToken)
    {
        var (where, parametros) = Filtro(EstadosIncidente.Publicos, idTipos, bbox);
        return ConsultarAsync($"""
            SELECT TOP (@maximo) {ColumnasIncidente} FROM dbo.Incidentes i
            WHERE {where} AND (i.VigenteHasta IS NULL OR i.VigenteHasta > @ahora)
            ORDER BY i.FechaReporte DESC, i.IdIncidente;
            """, c =>
        {
            parametros(c);
            c.Parameters.Add("@maximo", SqlDbType.Int).Value = maximo;
            c.Parameters.Add("@ahora", SqlDbType.DateTime2).Value = ahora.UtcDateTime;
        }, cancellationToken);
    }

    public Task<IReadOnlyList<Incidente>> ListarPendientesAsync(int idTipo, DateTimeOffset desde, CancellationToken cancellationToken) =>
        ConsultarAsync($"""
            SELECT {ColumnasIncidente} FROM dbo.Incidentes i
            WHERE i.Estado = 'Pendiente' AND i.IdTipo = @tipo AND i.FechaReporte >= @desde
            ORDER BY i.FechaReporte DESC, i.IdIncidente;
            """, c =>
        {
            c.Parameters.Add("@tipo", SqlDbType.Int).Value = idTipo;
            c.Parameters.Add("@desde", SqlDbType.DateTime2).Value = desde.UtcDateTime;
        }, cancellationToken);

    public Task<IReadOnlyList<Incidente>> ListarVencidosAsync(DateTimeOffset ahora, CancellationToken cancellationToken) =>
        ConsultarAsync($"""
            SELECT {ColumnasIncidente} FROM dbo.Incidentes i
            WHERE i.Estado IN ('Validado', 'Derivado') AND i.VigenteHasta <= @ahora
            ORDER BY i.VigenteHasta;
            """, c => c.Parameters.Add("@ahora", SqlDbType.DateTime2).Value = ahora.UtcDateTime, cancellationToken);

    public async Task<bool> ActualizarAsync(Incidente incidente, string estadoEsperado, CancellationToken cancellationToken)
    {
        await using var connection = await AbrirAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE dbo.Incidentes
            SET IdTipo = @tipo, Estado = @estado, IdValidador = @validador, FechaValidacion = @fechaValidacion, VigenteHasta = @vigenteHasta,
                IdEntidadDerivada = @entidad, FechaDerivacion = @fechaDerivacion, UltimaEvidenciaEn = @evidencia,
                IdIncidenteFusion = @fusion, FechaCierre = @cierre
            WHERE IdIncidente = @id AND Estado = @esperado;
            """;
        command.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = incidente.IdIncidente;
        command.Parameters.Add("@esperado", SqlDbType.VarChar, 10).Value = estadoEsperado;
        ParametrosMutables(command, incidente);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    public async Task DesvincularCuentaAsync(Guid idCuenta, DateTimeOffset ahora, CancellationToken cancellationToken)
    {
        await using var connection = await AbrirAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE dbo.Incidentes SET IdCuentaReportante = NULL, CuentaDesvinculadaEn = @ahora WHERE IdCuentaReportante = @cuenta;
            IF OBJECT_ID(N'dbo.IncidentesIdempotencia', N'U') IS NOT NULL
                DELETE FROM dbo.IncidentesIdempotencia WHERE IdCuenta = @cuenta;
            """;
        command.Parameters.Add("@cuenta", SqlDbType.UniqueIdentifier).Value = idCuenta;
        command.Parameters.Add("@ahora", SqlDbType.DateTime2).Value = ahora.UtcDateTime;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>WHERE clause over alias <c>i</c> for states, types and a WGS 84 box (spatial index on Geom).</summary>
    private static (string Where, Action<SqlCommand> Parametros) Filtro(IReadOnlyCollection<string> estados, IReadOnlyCollection<int> idTipos, Bbox? bbox)
    {
        var condiciones = new List<string> { "1 = 1" };
        var acciones = new List<Action<SqlCommand>>();
        if (estados.Count > 0)
        {
            var nombres = estados.Select((_, k) => "@estado" + k).ToArray();
            condiciones.Add($"i.Estado IN ({string.Join(", ", nombres)})");
            acciones.Add(c => { var k = 0; foreach (var e in estados) c.Parameters.Add("@estado" + k++, SqlDbType.VarChar, 10).Value = e; });
        }
        if (idTipos.Count > 0)
        {
            var nombres = idTipos.Select((_, k) => "@tipoFiltro" + k).ToArray();
            condiciones.Add($"i.IdTipo IN ({string.Join(", ", nombres)})");
            acciones.Add(c => { var k = 0; foreach (var t in idTipos) c.Parameters.Add("@tipoFiltro" + k++, SqlDbType.Int).Value = t; });
        }
        if (bbox is not null)
        {
            condiciones.Add("i.Geom.STIntersects(geometry::STGeomFromText(@caja, 4326)) = 1");
            var wkt = string.Format(CultureInfo.InvariantCulture, "POLYGON (({0} {1}, {2} {1}, {2} {3}, {0} {3}, {0} {1}))", bbox.MinLon, bbox.MinLat, bbox.MaxLon, bbox.MaxLat);
            acciones.Add(c => c.Parameters.Add("@caja", SqlDbType.NVarChar, 400).Value = wkt);
        }
        return (string.Join(" AND ", condiciones), c => { foreach (var a in acciones) a(c); });
    }

    private async Task<IReadOnlyList<Incidente>> ConsultarAsync(string sql, Action<SqlCommand> parametros, CancellationToken cancellationToken)
    {
        await using var connection = await AbrirAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        parametros(command);
        var result = new List<Incidente>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result.Add(LeerIncidente(reader));
        return result;
    }

    private static TipoIncidente LeerTipo(SqlDataReader r) => new(
        r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4),
        r.IsDBNull(5) ? null : r.GetInt32(5), r.IsDBNull(6) ? null : r.GetInt32(6), r.GetInt32(7), r.GetBoolean(8),
        r.IsDBNull(9) ? null : r.GetInt32(9), r.GetBoolean(10), r.IsDBNull(11) ? null : r.GetInt32(11), r.GetBoolean(12));

    private static EntidadResponsable LeerEntidad(SqlDataReader r) => new(
        r.GetInt32(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3),
        r.GetBoolean(4), r.IsDBNull(5) ? null : r.GetString(5), r.GetBoolean(6));

    private static Incidente LeerIncidente(SqlDataReader r) => new(
        r.GetGuid(0), r.GetString(1), r.GetInt32(2), r.GetString(3), r.GetDouble(4), r.GetDouble(5),
        r.IsDBNull(6) ? null : r.GetInt64(6), r.IsDBNull(7) ? null : r.GetString(7), r.IsDBNull(8) ? null : r.GetString(8), Fecha(r, 9),
        r.GetString(10), r.IsDBNull(11) ? null : r.GetGuid(11), Fecha(r, 12), SqlRuteo.Utc(r.GetDateTime(13)),
        r.IsDBNull(14) ? null : r.GetGuid(14), Fecha(r, 15), Fecha(r, 16), r.IsDBNull(17) ? null : r.GetInt32(17),
        Fecha(r, 18), Fecha(r, 19), r.IsDBNull(20) ? null : r.GetGuid(20), Fecha(r, 21));
}
