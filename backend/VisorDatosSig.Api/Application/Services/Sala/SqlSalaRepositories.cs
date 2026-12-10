using System.Data;
using Microsoft.Data.SqlClient;

namespace VisorDatosSig.Api;

/// <summary>
/// SQL Server storage of <c>dbo.EventosOperacion</c> (script 23, S30 C5). Without a connection string nothing is stored
/// and nothing is read, so a host without the database (local development, tests) keeps publishing over the hub.
/// </summary>
public sealed class SqlEventosOperacionRepository(IConfiguration configuration) : IEventosOperacionRepository
{
    /// <summary>The roles a reader can hold; the audience filter only needs these.</summary>
    private static readonly string[] RolesEquipo = [RolesAlerta.Validador, RolesAlerta.Cuadrilla, RolesAlerta.Administrador];

    public async Task InsertarAsync(NuevoEventoOperacion evento, CancellationToken cancellationToken)
    {
        if (!SqlRuteo.Configurado(configuration)) return;
        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT dbo.EventosOperacion (OcurridoEn, Tipo, Datos, Roles, IdCuenta) VALUES (@ocurrido, @tipo, @datos, @roles, @cuenta);
            """;
        command.Parameters.Add("@ocurrido", SqlDbType.DateTime2).Value = evento.OcurridoEn.UtcDateTime;
        command.Parameters.Add("@tipo", SqlDbType.VarChar, 60).Value = evento.Tipo;
        command.Parameters.Add("@datos", SqlDbType.NVarChar, -1).Value = evento.Datos;
        command.Parameters.Add("@roles", SqlDbType.VarChar, 100).Value = AudienciaEvento.Codificar(evento.Roles);
        command.Parameters.Add("@cuenta", SqlDbType.UniqueIdentifier).Value = evento.IdCuenta is { } cuenta ? cuenta : DBNull.Value;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<EventoOperacionGuardado>> ListarAsync(DateTimeOffset desde, int maximo, IReadOnlyCollection<string> roles, Guid idCuenta, CancellationToken cancellationToken)
    {
        var propios = RolesEquipo.Where(roles.Contains).ToList();
        if (!SqlRuteo.Configurado(configuration) || propios.Count == 0 || maximo <= 0) return [];
        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        var audiencia = string.Join(" OR ", propios.Select((_, i) => $"e.Roles LIKE @rol{i}"));
        command.CommandText = $"""
            SELECT TOP (@maximo) e.IdEvento, e.OcurridoEn, e.Tipo, e.Datos
            FROM dbo.EventosOperacion e
            WHERE e.OcurridoEn >= @desde AND ({audiencia}) AND (e.IdCuenta IS NULL OR e.IdCuenta = @cuenta)
            ORDER BY e.OcurridoEn DESC, e.IdEvento DESC;
            """;
        command.Parameters.Add("@maximo", SqlDbType.Int).Value = maximo;
        command.Parameters.Add("@desde", SqlDbType.DateTime2).Value = desde.UtcDateTime;
        command.Parameters.Add("@cuenta", SqlDbType.UniqueIdentifier).Value = idCuenta;
        for (var i = 0; i < propios.Count; i++)
            command.Parameters.Add($"@rol{i}", SqlDbType.VarChar, 100).Value = "%," + propios[i] + ",%";
        var result = new List<EventoOperacionGuardado>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            result.Add(new EventoOperacionGuardado(reader.GetInt64(0), SqlRuteo.Utc(reader.GetDateTime(1)), reader.GetString(2), reader.GetString(3)));
        return result;
    }

    public async Task<int> BorrarAnterioresAsync(DateTimeOffset antes, CancellationToken cancellationToken)
    {
        if (!SqlRuteo.Configurado(configuration)) return 0;
        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM dbo.EventosOperacion WHERE OcurridoEn < @antes;";
        command.Parameters.Add("@antes", SqlDbType.DateTime2).Value = antes.UtcDateTime;
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }
}

/// <summary>SQL Server reads of the timeline (S30 C6) over <c>dbo.Incidentes</c> and <c>dbo.RestriccionesTramo</c>.</summary>
public sealed class SqlLineaTiempoRepository(IConfiguration configuration) : ILineaTiempoRepository
{
    /// <summary>Most incidents a timeline returns (newest reports first).</summary>
    public const int MaxIncidentes = 5000;

    public async Task<IReadOnlyList<IncidenteLinea>> ListarIncidentesAsync(DateTimeOffset desde, DateTimeOffset hasta, CancellationToken cancellationToken)
    {
        if (!SqlRuteo.Configurado(configuration)) return [];
        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT TOP (@maximo) i.IdIncidente, i.CodigoSeguimiento, i.IdTipo, i.Estado, i.Geom.STY, i.Geom.STX,
                   i.FechaReporte, i.FechaValidacion, i.FechaCierre
            FROM dbo.Incidentes i
            WHERE i.FechaReporte <= @hasta AND (i.FechaCierre IS NULL OR i.FechaCierre >= @desde)
            ORDER BY i.FechaReporte DESC, i.IdIncidente;
            """;
        command.Parameters.Add("@maximo", SqlDbType.Int).Value = MaxIncidentes;
        command.Parameters.Add("@desde", SqlDbType.DateTime2).Value = desde.UtcDateTime;
        command.Parameters.Add("@hasta", SqlDbType.DateTime2).Value = hasta.UtcDateTime;
        var result = new List<IncidenteLinea>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            result.Add(new IncidenteLinea(
                reader.GetGuid(0),
                reader.GetString(1),
                reader.GetInt32(2),
                reader.GetString(3),
                reader.GetDouble(4),
                reader.GetDouble(5),
                SqlRuteo.Utc(reader.GetDateTime(6)),
                reader.IsDBNull(7) ? null : SqlRuteo.Utc(reader.GetDateTime(7)),
                reader.IsDBNull(8) ? null : SqlRuteo.Utc(reader.GetDateTime(8))));
        return result;
    }

    public async Task<IReadOnlyList<RestriccionLinea>> ListarRestriccionesAsync(DateTimeOffset desde, DateTimeOffset hasta, CancellationToken cancellationToken)
    {
        if (!SqlRuteo.Configurado(configuration)) return [];
        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        // The real end: the planned Hasta or, when it was taken out of service earlier, FechaBaja.
        command.CommandText = """
            SELECT r.IdRestriccion, r.IdIncidente, r.Tipo, r.IdTramo, r.IdInstantanea, r.Desde, f.Fin
            FROM dbo.RestriccionesTramo r
            CROSS APPLY (SELECT CASE WHEN r.Activa = 0 AND r.FechaBaja IS NOT NULL AND (r.Hasta IS NULL OR r.FechaBaja < r.Hasta)
                                     THEN r.FechaBaja ELSE r.Hasta END AS Fin) f
            WHERE r.Desde <= @hasta AND (f.Fin IS NULL OR f.Fin >= @desde) AND (f.Fin IS NULL OR f.Fin > r.Desde)
            ORDER BY r.Desde, r.IdRestriccion;
            """;
        command.Parameters.Add("@desde", SqlDbType.DateTime2).Value = desde.UtcDateTime;
        command.Parameters.Add("@hasta", SqlDbType.DateTime2).Value = hasta.UtcDateTime;
        var result = new List<RestriccionLinea>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            result.Add(new RestriccionLinea(
                reader.GetInt64(0),
                reader.IsDBNull(1) ? null : reader.GetGuid(1),
                reader.GetString(2),
                reader.GetInt64(3),
                reader.GetInt32(4),
                SqlRuteo.Utc(reader.GetDateTime(5)),
                reader.IsDBNull(6) ? null : SqlRuteo.Utc(reader.GetDateTime(6))));
        return result;
    }
}
