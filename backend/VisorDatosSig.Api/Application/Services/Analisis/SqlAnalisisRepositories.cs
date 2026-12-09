using System.Data;
using System.Text.Json;
using AlertaCore;
using Microsoft.Data.SqlClient;

namespace VisorDatosSig.Api;

/// <summary>Hospital and Bomberos rows of <c>dbo.Servicios</c> (scripts 11 and 18).</summary>
public sealed class SqlServiciosRepository(IConfiguration configuration) : IServiciosRepository
{
    public async Task<IReadOnlyList<ServicioEmergencia>> ListarAsync(CancellationToken cancellationToken)
    {
        if (!SqlRuteo.Configurado(configuration)) return [];
        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT IdServicio, Tipo, Nombre, Geom.STY, Geom.STX, Fuente, FechaFuente, OsmTipo, OsmId
            FROM dbo.Servicios
            WHERE Tipo IN ('Hospital', 'Bomberos')
            ORDER BY Tipo DESC, IdServicio;
            """;
        var result = new List<ServicioEmergencia>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            result.Add(new ServicioEmergencia(
                reader.GetInt32(0),
                reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetString(2),
                reader.GetDouble(3),
                reader.GetDouble(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.IsDBNull(6) ? null : SqlRuteo.Utc(reader.GetDateTime(6)),
                reader.GetString(7),
                reader.GetInt64(8)));
        return result;
    }
}

/// <summary><c>dbo.Hexagonos</c> of resolution 9 (script 18).</summary>
public sealed class SqlHexagonosRepository(IConfiguration configuration) : IHexagonosRepository
{
    public async Task<IReadOnlyList<PoblacionHex>> ListarAsync(CancellationToken cancellationToken)
    {
        if (!SqlRuteo.Configurado(configuration)) return [];
        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT IdHex, Poblacion, FuentePoblacion, FechaFuente FROM dbo.Hexagonos WHERE Resolucion = 9 ORDER BY IdHex;";
        var result = new List<PoblacionHex>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            result.Add(new PoblacionHex(reader.GetInt64(0), reader.GetDecimal(1), reader.GetString(2), DateOnly.FromDateTime(reader.GetDateTime(3))));
        return result;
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
        command.Parameters.Add("@tipo", SqlDbType.VarChar, 20).Value = tipoServicio;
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
