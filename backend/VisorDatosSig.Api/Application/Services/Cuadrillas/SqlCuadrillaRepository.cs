using System.Data;
using Microsoft.Data.SqlClient;

namespace VisorDatosSig.Api;

/// <summary>Crew orders and executions in SQL Server (<c>ScriptDatabase/17_Cuadrillas.sql</c>).</summary>
public sealed class SqlCuadrillaRepository(IConfiguration configuration) : ICuadrillaRepository
{
    private const string ColumnasOrden = """
        o.IdOrden, o.IdIncidente, o.IdCuenta, o.Tipo, o.Estado, o.Prioridad, o.Indicaciones, o.IdAsignadoPor, o.FechaAsignacion,
        o.FechaCierre, o.UltimoResultado, o.CuentaDesvinculadaEn
        """;
    private const string ColumnasEjecucion = """
        e.IdEjecucion, e.IdOrden, e.IdCuenta, e.ClaveIdempotencia, e.HashSolicitud, e.Resultado, e.Observacion, e.FotoClave, e.FotoEliminadaEn,
        e.Geom.STY, e.Geom.STX, e.FechaDispositivo, e.FechaRecepcion, e.CuentaDesvinculadaEn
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

    private const string InsertOrden = """
        INSERT dbo.OrdenesCuadrilla (IdOrden, IdIncidente, IdCuenta, Tipo, Estado, Prioridad, Indicaciones, IdAsignadoPor, FechaAsignacion, FechaCierre, UltimoResultado, CuentaDesvinculadaEn)
        VALUES (@id, @incidente, @cuenta, @tipo, @estado, @prioridad, @indicaciones, @asignadoPor, @fecha, @cierre, @ultimo, @desvinculada);
        """;

    public async Task<OrdenCuadrilla?> InsertarOrdenAsync(OrdenCuadrilla orden, CancellationToken cancellationToken)
    {
        try
        {
            await using var connection = await AbrirAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            // The open order of the incident is read with UPDLOCK, HOLDLOCK so two simultaneous creations insert one order;
            // the filtered unique index UX_OrdenesCuadrilla_IncidenteAbierta is the last guard.
            command.CommandText = $"""
                SET XACT_ABORT ON;
                BEGIN TRANSACTION;
                DECLARE @abierta UNIQUEIDENTIFIER = NULL;
                IF @incidente IS NOT NULL
                    SELECT TOP (1) @abierta = IdOrden FROM dbo.OrdenesCuadrilla WITH (UPDLOCK, HOLDLOCK)
                    WHERE IdIncidente = @incidente AND Estado IN ('Asignada', 'Observada');
                IF @abierta IS NULL
                BEGIN
                    {InsertOrden}
                END;
                COMMIT TRANSACTION;
                SELECT @abierta;
                """;
            ParametrosOrden(command, orden);
            var abierta = await command.ExecuteScalarAsync(cancellationToken);
            return abierta is Guid id ? await ObtenerOrdenAsync(id, cancellationToken) : null;
        }
        catch (SqlException exception) when (exception.Number is 2627 or 2601 or 1205)
        {
            var abierta = (await ListarOrdenesDeIncidenteAsync(orden.IdIncidente!.Value, cancellationToken)).FirstOrDefault(o => o.Abierta);
            return abierta ?? throw new InvalidOperationException("La orden no se pudo registrar.", exception);
        }
    }

    private static void ParametrosOrden(SqlCommand command, OrdenCuadrilla o)
    {
        command.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = o.IdOrden;
        command.Parameters.Add("@incidente", SqlDbType.UniqueIdentifier).Value = Db(o.IdIncidente);
        command.Parameters.Add("@cuenta", SqlDbType.UniqueIdentifier).Value = Db(o.IdCuenta);
        command.Parameters.Add("@tipo", SqlDbType.VarChar, 10).Value = o.Tipo;
        command.Parameters.Add("@estado", SqlDbType.VarChar, 10).Value = o.Estado;
        command.Parameters.Add("@prioridad", SqlDbType.VarChar, 5).Value = o.Prioridad;
        command.Parameters.Add("@indicaciones", SqlDbType.NVarChar, CuadrillaOptions.MaxIndicaciones).Value = Db(o.Indicaciones);
        command.Parameters.Add("@asignadoPor", SqlDbType.UniqueIdentifier).Value = Db(o.IdAsignadoPor);
        command.Parameters.Add("@fecha", SqlDbType.DateTime2).Value = o.FechaAsignacion.UtcDateTime;
        command.Parameters.Add("@cierre", SqlDbType.DateTime2).Value = Db(o.FechaCierre);
        command.Parameters.Add("@ultimo", SqlDbType.VarChar, 10).Value = Db(o.UltimoResultado);
        command.Parameters.Add("@desvinculada", SqlDbType.DateTime2).Value = Db(o.CuentaDesvinculadaEn);
    }

    private Task<IReadOnlyList<OrdenCuadrilla>> ListarOrdenesDeIncidenteAsync(Guid idIncidente, CancellationToken cancellationToken) =>
        ConsultarOrdenesAsync($"SELECT {ColumnasOrden} FROM dbo.OrdenesCuadrilla o WHERE o.IdIncidente = @incidente ORDER BY o.FechaAsignacion DESC;",
            c => c.Parameters.Add("@incidente", SqlDbType.UniqueIdentifier).Value = idIncidente, cancellationToken);

    public async Task<OrdenCuadrilla?> ObtenerOrdenAsync(Guid idOrden, CancellationToken cancellationToken) =>
        (await ConsultarOrdenesAsync($"SELECT {ColumnasOrden} FROM dbo.OrdenesCuadrilla o WHERE o.IdOrden = @id;",
            c => c.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = idOrden, cancellationToken)).FirstOrDefault();

    public async Task<PaginaOrdenes> ListarOrdenesAsync(FiltroOrdenes filtro, CancellationToken cancellationToken)
    {
        await using var connection = await AbrirAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        var condiciones = new List<string> { "1 = 1" };
        if (filtro.Estados.Count > 0)
            condiciones.Add($"o.Estado IN ({SqlNotificaciones.Lista(command, "estado", filtro.Estados, SqlDbType.VarChar)})");
        if (filtro.IdCuenta is { } cuenta)
        {
            condiciones.Add("o.IdCuenta = @cuenta");
            command.Parameters.Add("@cuenta", SqlDbType.UniqueIdentifier).Value = cuenta;
        }
        if (filtro.Desde is { } desde)
        {
            condiciones.Add("o.FechaAsignacion >= @desde");
            command.Parameters.Add("@desde", SqlDbType.DateTime2).Value = desde.UtcDateTime;
        }
        if (filtro.Hasta is { } hasta)
        {
            condiciones.Add("o.FechaAsignacion < @hasta");
            command.Parameters.Add("@hasta", SqlDbType.DateTime2).Value = hasta.UtcDateTime;
        }
        var where = string.Join(" AND ", condiciones);
        command.CommandText = $"""
            SELECT COUNT(*) FROM dbo.OrdenesCuadrilla o WHERE {where};
            SELECT {ColumnasOrden} FROM dbo.OrdenesCuadrilla o WHERE {where}
            ORDER BY o.FechaAsignacion DESC, o.IdOrden
            OFFSET @offset ROWS FETCH NEXT @size ROWS ONLY;
            """;
        command.Parameters.Add("@offset", SqlDbType.Int).Value = (filtro.Page - 1) * filtro.PageSize;
        command.Parameters.Add("@size", SqlDbType.Int).Value = filtro.PageSize;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        var total = reader.GetInt32(0);
        await reader.NextResultAsync(cancellationToken);
        var items = new List<OrdenCuadrilla>();
        while (await reader.ReadAsync(cancellationToken)) items.Add(LeerOrden(reader, 0));
        return new PaginaOrdenes(items, total, filtro.Page, filtro.PageSize);
    }

    public async Task<IReadOnlyList<CuadrillaDisponible>> ListarCuadrillasAsync(CancellationToken cancellationToken)
    {
        await using var connection = await AbrirAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT c.IdCuenta, c.Nombre,
                (SELECT COUNT(*) FROM dbo.OrdenesCuadrilla o WHERE o.IdCuenta = c.IdCuenta AND o.Estado IN ('Asignada', 'Observada')),
                c.CodigoCuadrilla
            FROM dbo.Cuentas c
            JOIN dbo.CuentaRoles r ON r.IdCuenta = c.IdCuenta AND r.Rol = 'Cuadrilla'
            WHERE c.Estado = 'Activa'
            ORDER BY c.Nombre, c.IdCuenta;
            """;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var items = new List<CuadrillaDisponible>();
        while (await reader.ReadAsync(cancellationToken))
            items.Add(new CuadrillaDisponible(reader.GetGuid(0), reader.IsDBNull(1) ? null : reader.GetString(1), reader.GetInt32(2),
                reader.IsDBNull(3) ? null : reader.GetString(3)));
        return items;
    }

    public Task<IReadOnlyList<OrdenCuadrilla>> ListarDeCuentaAsync(Guid idCuenta, IReadOnlyCollection<string> estados, CancellationToken cancellationToken)
    {
        string? lista = null;
        return ConsultarOrdenesAsync(null, c =>
        {
            c.Parameters.Add("@cuenta", SqlDbType.UniqueIdentifier).Value = idCuenta;
            if (estados.Count > 0) lista = SqlNotificaciones.Lista(c, "estado", estados, SqlDbType.VarChar);
            c.CommandText = $"""
                SELECT {ColumnasOrden} FROM dbo.OrdenesCuadrilla o
                WHERE o.IdCuenta = @cuenta{(lista is null ? "" : $" AND o.Estado IN ({lista})")}
                ORDER BY o.FechaAsignacion DESC, o.IdOrden;
                """;
        }, cancellationToken);
    }

    public async Task<bool> ActualizarOrdenAsync(OrdenCuadrilla orden, string estadoEsperado, Guid? cuentaEsperada, CancellationToken cancellationToken)
    {
        await using var connection = await AbrirAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE dbo.OrdenesCuadrilla
            SET Estado = @estado, IdCuenta = @cuenta, FechaAsignacion = @fecha, FechaCierre = @cierre, Prioridad = @prioridad
            WHERE IdOrden = @id AND Estado = @esperado
              AND ((@cuentaEsperada IS NULL AND IdCuenta IS NULL) OR IdCuenta = @cuentaEsperada);
            """;
        command.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = orden.IdOrden;
        command.Parameters.Add("@estado", SqlDbType.VarChar, 10).Value = orden.Estado;
        command.Parameters.Add("@cuenta", SqlDbType.UniqueIdentifier).Value = Db(orden.IdCuenta);
        command.Parameters.Add("@fecha", SqlDbType.DateTime2).Value = orden.FechaAsignacion.UtcDateTime;
        command.Parameters.Add("@cierre", SqlDbType.DateTime2).Value = Db(orden.FechaCierre);
        command.Parameters.Add("@prioridad", SqlDbType.VarChar, 5).Value = orden.Prioridad;
        command.Parameters.Add("@esperado", SqlDbType.VarChar, 10).Value = estadoEsperado;
        command.Parameters.Add("@cuentaEsperada", SqlDbType.UniqueIdentifier).Value = Db(cuentaEsperada);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    public Task<IReadOnlyList<EjecucionCuadrilla>> ListarEjecucionesAsync(Guid idOrden, CancellationToken cancellationToken) =>
        ConsultarEjecucionesAsync($"SELECT {ColumnasEjecucion} FROM dbo.EjecucionesCuadrilla e WHERE e.IdOrden = @orden ORDER BY e.FechaRecepcion, e.IdEjecucion;",
            c => c.Parameters.Add("@orden", SqlDbType.UniqueIdentifier).Value = idOrden, cancellationToken);

    public async Task<EjecucionCuadrilla?> ObtenerEjecucionAsync(Guid idEjecucion, CancellationToken cancellationToken) =>
        (await ConsultarEjecucionesAsync($"SELECT {ColumnasEjecucion} FROM dbo.EjecucionesCuadrilla e WHERE e.IdEjecucion = @id;",
            c => c.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = idEjecucion, cancellationToken)).FirstOrDefault();

    public async Task<RegistroEjecucion> RegistrarEjecucionAsync(EjecucionCuadrilla e, string estadoOrden, CierreIncidente? cierre, CancellationToken cancellationToken)
    {
        try
        {
            return await RegistrarUnaVezAsync(e, estadoOrden, cierre, cancellationToken);
        }
        catch (SqlException exception) when (exception.Number is 2627 or 2601 or 1205)
        {
            // Duplicate key or deadlock victim against a simultaneous request with the same key: it won; return its execution.
            var previa = await BuscarClaveAsync(e.IdCuenta!.Value, e.ClaveIdempotencia, cancellationToken)
                ?? throw new InvalidOperationException("La ejecución no se pudo registrar.", exception);
            return new RegistroEjecucion(ResultadoRegistroEjecucion.Repetida, previa, await ObtenerOrdenAsync(previa.IdOrden, cancellationToken));
        }
    }

    private async Task<EjecucionCuadrilla?> BuscarClaveAsync(Guid idCuenta, string clave, CancellationToken cancellationToken) =>
        (await ConsultarEjecucionesAsync($"SELECT {ColumnasEjecucion} FROM dbo.EjecucionesCuadrilla e WHERE e.IdCuenta = @cuenta AND e.ClaveIdempotencia = @clave;", c =>
        {
            c.Parameters.Add("@cuenta", SqlDbType.UniqueIdentifier).Value = idCuenta;
            c.Parameters.Add("@clave", SqlDbType.VarChar, IncidenteEndpoints.MaxClaveIdempotencia).Value = clave;
        }, cancellationToken)).FirstOrDefault();

    private async Task<RegistroEjecucion> RegistrarUnaVezAsync(EjecucionCuadrilla e, string estadoOrden, CierreIncidente? cierre, CancellationToken cancellationToken)
    {
        await using var connection = await AbrirAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        var origenes = cierre is null ? "NULL" : SqlNotificaciones.Lista(command, "origen", cierre.EstadosOrigen, SqlDbType.VarChar);
        // One transaction: the key of the account is read with UPDLOCK, HOLDLOCK (a simultaneous request with the same key
        // waits and then finds it), then the order row is locked; the execution, the order, the incident (Resolver) and its
        // restrictions change together or not at all. @resultado: 0 Creada, 1 Repetida, 2 NoEncontrada, 3 Cerrada.
        command.CommandText = $"""
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            DECLARE @codigo INT = 0, @previa UNIQUEIDENTIFIER = NULL, @incidente UNIQUEIDENTIFIER = NULL, @dueno UNIQUEIDENTIFIER = NULL,
                    @estadoActual VARCHAR(10) = NULL, @estadoIncidente VARCHAR(10) = NULL, @anterior VARCHAR(10) = NULL;
            DECLARE @levantadas TABLE (IdRestriccion BIGINT);
            SELECT @previa = IdEjecucion FROM dbo.EjecucionesCuadrilla WITH (UPDLOCK, HOLDLOCK)
            WHERE IdCuenta = @cuenta AND ClaveIdempotencia = @clave;
            IF @previa IS NOT NULL SET @codigo = 1;
            ELSE
            BEGIN
                SELECT @dueno = IdCuenta, @estadoActual = Estado, @incidente = IdIncidente
                FROM dbo.OrdenesCuadrilla WITH (UPDLOCK, HOLDLOCK) WHERE IdOrden = @orden;
                IF @estadoActual IS NULL OR @dueno IS NULL OR @dueno <> @cuenta SET @codigo = 2;
                ELSE IF @estadoActual NOT IN ('Asignada', 'Observada') SET @codigo = 3;
                ELSE
                BEGIN
                    INSERT dbo.EjecucionesCuadrilla (IdEjecucion, IdOrden, IdCuenta, ClaveIdempotencia, HashSolicitud, Resultado, Observacion,
                        FotoClave, FotoEliminadaEn, Geom, FechaDispositivo, FechaRecepcion)
                    VALUES (@id, @orden, @cuenta, @clave, @hash, @resultadoEjecucion, @observacion, @foto, NULL,
                        CASE WHEN @lat IS NULL THEN NULL ELSE geometry::Point(@lon, @lat, 4326) END, @fechaDispositivo, @recepcion);
                    UPDATE dbo.OrdenesCuadrilla
                    SET Estado = @estadoOrden, UltimoResultado = @resultadoEjecucion,
                        FechaCierre = CASE WHEN @estadoOrden IN ('Completada', 'Cancelada') THEN @recepcion ELSE NULL END
                    WHERE IdOrden = @orden;
                    IF @cerrar = 1 AND @incidente IS NOT NULL
                    BEGIN
                        SELECT @estadoIncidente = Estado FROM dbo.Incidentes WITH (UPDLOCK, HOLDLOCK) WHERE IdIncidente = @incidente;
                        IF @estadoIncidente IN ({origenes})
                        BEGIN
                            UPDATE dbo.Incidentes SET Estado = @destino, FechaCierre = @recepcion WHERE IdIncidente = @incidente AND Estado = @estadoIncidente;
                            SET @anterior = @estadoIncidente;
                            UPDATE dbo.RestriccionesTramo SET Activa = 0, FechaBaja = @recepcion
                            OUTPUT INSERTED.IdRestriccion INTO @levantadas
                            WHERE IdIncidente = @incidente AND Activa = 1;
                        END;
                    END;
                END;
            END;
            COMMIT TRANSACTION;
            SELECT @codigo, @previa, @anterior;
            SELECT IdRestriccion FROM @levantadas ORDER BY IdRestriccion;
            """;
        command.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = e.IdEjecucion;
        command.Parameters.Add("@orden", SqlDbType.UniqueIdentifier).Value = e.IdOrden;
        command.Parameters.Add("@cuenta", SqlDbType.UniqueIdentifier).Value = e.IdCuenta!.Value;
        command.Parameters.Add("@clave", SqlDbType.VarChar, IncidenteEndpoints.MaxClaveIdempotencia).Value = e.ClaveIdempotencia;
        command.Parameters.Add("@hash", SqlDbType.Char, 64).Value = e.HashSolicitud;
        command.Parameters.Add("@resultadoEjecucion", SqlDbType.VarChar, 10).Value = e.Resultado;
        command.Parameters.Add("@observacion", SqlDbType.NVarChar, CuadrillaOptions.MaxObservacion).Value = Db(e.Observacion);
        command.Parameters.Add("@foto", SqlDbType.VarChar, 100).Value = Db(e.FotoClave);
        command.Parameters.Add("@lat", SqlDbType.Float).Value = Db(e.Lat);
        command.Parameters.Add("@lon", SqlDbType.Float).Value = Db(e.Lon);
        command.Parameters.Add("@fechaDispositivo", SqlDbType.DateTimeOffset).Value = e.FechaDispositivo;
        command.Parameters.Add("@recepcion", SqlDbType.DateTime2).Value = e.FechaRecepcion.UtcDateTime;
        command.Parameters.Add("@estadoOrden", SqlDbType.VarChar, 10).Value = estadoOrden;
        command.Parameters.Add("@cerrar", SqlDbType.Bit).Value = cierre is not null;
        command.Parameters.Add("@destino", SqlDbType.VarChar, 10).Value = Db(cierre?.EstadoDestino);

        int codigo;
        Guid? previa;
        string? anterior;
        var levantadas = new List<long>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            await reader.ReadAsync(cancellationToken);
            codigo = reader.GetInt32(0);
            previa = reader.IsDBNull(1) ? null : reader.GetGuid(1);
            anterior = reader.IsDBNull(2) ? null : reader.GetString(2);
            await reader.NextResultAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken)) levantadas.Add(reader.GetInt64(0));
        }

        switch (codigo)
        {
            case 1:
                var ejecucion = await ObtenerEjecucionAsync(previa!.Value, cancellationToken);
                return new RegistroEjecucion(ResultadoRegistroEjecucion.Repetida, ejecucion, ejecucion is null ? null : await ObtenerOrdenAsync(ejecucion.IdOrden, cancellationToken));
            case 2:
                return new RegistroEjecucion(ResultadoRegistroEjecucion.NoEncontrada, null, null);
            case 3:
                return new RegistroEjecucion(ResultadoRegistroEjecucion.Cerrada, null, await ObtenerOrdenAsync(e.IdOrden, cancellationToken));
            default:
                return new RegistroEjecucion(ResultadoRegistroEjecucion.Creada, await ObtenerEjecucionAsync(e.IdEjecucion, cancellationToken) ?? e,
                    await ObtenerOrdenAsync(e.IdOrden, cancellationToken), anterior, levantadas);
        }
    }

    public async Task<IReadOnlyList<FotoVencida>> ListarFotosVencidasAsync(DateTimeOffset limite, int maximo, CancellationToken cancellationToken)
    {
        await using var connection = await AbrirAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT TOP (@maximo) IdEjecucion, FotoClave FROM dbo.EjecucionesCuadrilla
            WHERE FotoClave IS NOT NULL AND FotoEliminadaEn IS NULL AND FechaRecepcion <= @limite
            ORDER BY FechaRecepcion, IdEjecucion;
            """;
        command.Parameters.Add("@maximo", SqlDbType.Int).Value = maximo;
        command.Parameters.Add("@limite", SqlDbType.DateTime2).Value = limite.UtcDateTime;
        var result = new List<FotoVencida>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result.Add(new FotoVencida(reader.GetGuid(0), reader.GetString(1)));
        return result;
    }

    public async Task<bool> MarcarFotoEliminadaAsync(Guid idEjecucion, DateTimeOffset ahora, CancellationToken cancellationToken)
    {
        await using var connection = await AbrirAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE dbo.EjecucionesCuadrilla SET FotoEliminadaEn = @ahora WHERE IdEjecucion = @id AND FotoEliminadaEn IS NULL;";
        command.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = idEjecucion;
        command.Parameters.Add("@ahora", SqlDbType.DateTime2).Value = ahora.UtcDateTime;
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    public async Task DesvincularCuentaAsync(Guid idCuenta, DateTimeOffset ahora, CancellationToken cancellationToken)
    {
        await using var connection = await AbrirAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            IF OBJECT_ID(N'dbo.OrdenesCuadrilla', N'U') IS NOT NULL
            BEGIN
                SET XACT_ABORT ON;
                BEGIN TRANSACTION;
                UPDATE dbo.OrdenesCuadrilla
                SET Estado = CASE WHEN Estado IN ('Asignada', 'Observada') THEN 'Cancelada' ELSE Estado END,
                    FechaCierre = CASE WHEN Estado IN ('Asignada', 'Observada') THEN @ahora ELSE FechaCierre END,
                    IdCuenta = NULL, CuentaDesvinculadaEn = @ahora
                WHERE IdCuenta = @cuenta;
                UPDATE dbo.EjecucionesCuadrilla SET IdCuenta = NULL, CuentaDesvinculadaEn = @ahora WHERE IdCuenta = @cuenta;
                COMMIT TRANSACTION;
            END;
            """;
        command.Parameters.Add("@cuenta", SqlDbType.UniqueIdentifier).Value = idCuenta;
        command.Parameters.Add("@ahora", SqlDbType.DateTime2).Value = ahora.UtcDateTime;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task<IReadOnlyList<OrdenCuadrilla>> ConsultarOrdenesAsync(string? sql, Action<SqlCommand> parametros, CancellationToken cancellationToken)
    {
        await using var connection = await AbrirAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        if (sql is not null) command.CommandText = sql;
        parametros(command);
        var result = new List<OrdenCuadrilla>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result.Add(LeerOrden(reader, 0));
        return result;
    }

    private async Task<IReadOnlyList<EjecucionCuadrilla>> ConsultarEjecucionesAsync(string sql, Action<SqlCommand> parametros, CancellationToken cancellationToken)
    {
        await using var connection = await AbrirAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        parametros(command);
        var result = new List<EjecucionCuadrilla>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result.Add(LeerEjecucion(reader));
        return result;
    }

    private static OrdenCuadrilla LeerOrden(SqlDataReader r, int o) => new(
        r.GetGuid(o), r.IsDBNull(o + 1) ? null : r.GetGuid(o + 1), r.IsDBNull(o + 2) ? null : r.GetGuid(o + 2), r.GetString(o + 3), r.GetString(o + 4),
        r.GetString(o + 5), r.IsDBNull(o + 6) ? null : r.GetString(o + 6), r.IsDBNull(o + 7) ? null : r.GetGuid(o + 7), SqlRuteo.Utc(r.GetDateTime(o + 8)),
        Fecha(r, o + 9), r.IsDBNull(o + 10) ? null : r.GetString(o + 10), Fecha(r, o + 11));

    private static EjecucionCuadrilla LeerEjecucion(SqlDataReader r) => new(
        r.GetGuid(0), r.GetGuid(1), r.IsDBNull(2) ? null : r.GetGuid(2), r.GetString(3), r.GetString(4).Trim(), r.GetString(5),
        r.IsDBNull(6) ? null : r.GetString(6), r.IsDBNull(7) ? null : r.GetString(7), Fecha(r, 8),
        r.IsDBNull(9) ? null : r.GetDouble(9), r.IsDBNull(10) ? null : r.GetDouble(10), r.GetDateTimeOffset(11), SqlRuteo.Utc(r.GetDateTime(12)), Fecha(r, 13));
}
