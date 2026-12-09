using System.Data;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.SqlClient;

namespace VisorDatosSig.Api;

/// <summary>Values of <c>dbo.NotificacionesPendientes.Estado</c> (script 20).</summary>
public static class EstadosTrabajoNotificacion
{
    /// <summary>Waiting for <c>ProximoIntento</c> (new, retrying, or taken by a dispatcher until its lease ends).</summary>
    public const string Pendiente = "Pendiente";
    public const string Completado = "Completado";
    /// <summary>Failed <c>Notificaciones:Outbox:MaxIntentos</c> times; never taken again.</summary>
    public const string Fallido = "Fallido";
    /// <summary>FCM is not configured: processed once (rows <c>NoConfigurado</c> in NotificacionesEnviadas), never retried.</summary>
    public const string NoConfigurado = "NoConfigurado";
    /// <summary>What it refers to no longer exists (incident or order deleted): nothing to send.</summary>
    public const string Descartado = "Descartado";
}

/// <summary>
/// A notification to send, as stored in the outbox (<c>Datos</c>, JSON). It holds references only: the incident id and,
/// for the reporter notice, the state it reached; the order id; the rain alert level, amount and cells. Never an account,
/// a token, a description or coordinates (§14.1): the dispatcher reads the current data when it sends, so an account
/// deleted in between is not notified.
/// </summary>
public sealed record SolicitudNotificacion(
    string Tipo,
    Guid? IdIncidente = null,
    string? EstadoIncidente = null,
    Guid? IdOrden = null,
    int? IdAlerta = null,
    string? Nivel = null,
    decimal? PrecipitacionMm = null,
    IReadOnlyList<long>? Celdas = null)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    /// <summary><see cref="TiposNotificacion.ReportePendiente"/> or <see cref="TiposNotificacion.IncidenteCerca"/>.</summary>
    public static SolicitudNotificacion DeIncidente(string tipo, Guid idIncidente) => new(tipo, idIncidente);

    /// <summary>The reporter notice for the state <paramref name="estado"/> (Validado, Rechazado, Fusionado, Derivado or Resuelto).</summary>
    public static SolicitudNotificacion CambioEstado(Guid idIncidente, string estado) =>
        new(TiposNotificacion.PorCambioEstado(estado) ?? throw new ArgumentException($"El estado {estado} no avisa a la cuenta reportante."), idIncidente, estado);

    public static SolicitudNotificacion DeOrden(Guid idOrden) => new(TiposNotificacion.OrdenAsignada, IdOrden: idOrden);

    public static SolicitudNotificacion DeAlertaLluvia(int idAlerta, string nivel, decimal precipitacionMm, IReadOnlyList<long> celdas) =>
        new(TiposNotificacion.AlertaLluvia, IdAlerta: idAlerta, Nivel: nivel, PrecipitacionMm: precipitacionMm, Celdas: celdas);

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static SolicitudNotificacion FromJson(string json) =>
        JsonSerializer.Deserialize<SolicitudNotificacion>(json, Json) ?? throw new InvalidDataException("Datos de notificación vacíos.");
}

/// <summary>A row taken from the outbox; <see cref="Intentos"/> already counts this attempt.</summary>
public sealed record TrabajoNotificacion(long IdTrabajo, SolicitudNotificacion Solicitud, int Intentos);

/// <summary>
/// Durable outbox of notifications (<c>dbo.NotificacionesPendientes</c>, script 20). A row is stored before anything is
/// sent; a dispatcher takes due rows with a lease (a process that stops while sending leaves the row to be taken again
/// when the lease ends), then finishes or reschedules it.
/// </summary>
public interface IBandejaNotificaciones
{
    /// <summary>Stores a <see cref="EstadosTrabajoNotificacion.Pendiente"/> row due now. Returns its id.</summary>
    Task<long> AgregarAsync(SolicitudNotificacion solicitud, DateTimeOffset ahora, CancellationToken cancellationToken);

    /// <summary>
    /// Takes up to <paramref name="maximo"/> pending rows with <c>ProximoIntento &lt;= ahora</c>, oldest first: adds one
    /// attempt and moves <c>ProximoIntento</c> to <paramref name="bloqueadoHasta"/> (the lease). Atomic: two dispatchers
    /// never take the same row.
    /// </summary>
    Task<IReadOnlyList<TrabajoNotificacion>> TomarAsync(DateTimeOffset ahora, DateTimeOffset bloqueadoHasta, int maximo, CancellationToken cancellationToken);

    /// <summary>A failed attempt: the row stays pending until <paramref name="proximoIntento"/>.</summary>
    Task ReprogramarAsync(long idTrabajo, DateTimeOffset proximoIntento, string error, CancellationToken cancellationToken);

    /// <summary>Final state (<see cref="EstadosTrabajoNotificacion"/> other than Pendiente); the row is never taken again.</summary>
    Task FinalizarAsync(long idTrabajo, string estado, DateTimeOffset ahora, string? error, CancellationToken cancellationToken);

    /// <summary>Deletes finished rows whose <c>FechaFin</c> is before <paramref name="finalizadosAntesDe"/>. Returns how many.</summary>
    Task<int> PurgarAsync(DateTimeOffset finalizadosAntesDe, CancellationToken cancellationToken);
}

/// <summary>The outbox in SQL Server (<c>ConnectionStrings:MigrationDb</c>, script 20).</summary>
public sealed class SqlBandejaNotificaciones(IConfiguration configuration) : IBandejaNotificaciones
{
    public async Task<long> AgregarAsync(SolicitudNotificacion solicitud, DateTimeOffset ahora, CancellationToken cancellationToken)
    {
        await using var connection = await SqlNotificaciones.AbrirAsync(configuration, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT dbo.NotificacionesPendientes (Tipo, Datos, Estado, Intentos, ProximoIntento, FechaCreacion)
            OUTPUT INSERTED.IdTrabajo
            VALUES (@tipo, @datos, 'Pendiente', 0, @ahora, @ahora);
            """;
        command.Parameters.Add("@tipo", SqlDbType.VarChar, 30).Value = solicitud.Tipo;
        command.Parameters.Add("@datos", SqlDbType.NVarChar, -1).Value = solicitud.ToJson();
        command.Parameters.Add("@ahora", SqlDbType.DateTime2).Value = ahora.UtcDateTime;
        return (long)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    public async Task<IReadOnlyList<TrabajoNotificacion>> TomarAsync(DateTimeOffset ahora, DateTimeOffset bloqueadoHasta, int maximo, CancellationToken cancellationToken)
    {
        await using var connection = await SqlNotificaciones.AbrirAsync(configuration, cancellationToken);
        await using var command = connection.CreateCommand();
        // READPAST: rows another dispatcher is taking right now are skipped instead of waited for.
        command.CommandText = """
            WITH Proximos AS (
                SELECT TOP (@maximo) IdTrabajo, Intentos, ProximoIntento
                FROM dbo.NotificacionesPendientes WITH (UPDLOCK, READPAST, ROWLOCK)
                WHERE Estado = 'Pendiente' AND ProximoIntento <= @ahora
                ORDER BY ProximoIntento, IdTrabajo)
            UPDATE Proximos SET Intentos = Intentos + 1, ProximoIntento = @bloqueo
            OUTPUT INSERTED.IdTrabajo, INSERTED.Intentos;
            """;
        command.Parameters.Add("@maximo", SqlDbType.Int).Value = maximo;
        command.Parameters.Add("@ahora", SqlDbType.DateTime2).Value = ahora.UtcDateTime;
        command.Parameters.Add("@bloqueo", SqlDbType.DateTime2).Value = bloqueadoHasta.UtcDateTime;
        var tomados = new List<(long Id, int Intentos)>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            while (await reader.ReadAsync(cancellationToken)) tomados.Add((reader.GetInt64(0), reader.GetInt32(1)));
        if (tomados.Count == 0) return [];

        await using var datos = connection.CreateCommand();
        var lista = SqlNotificaciones.Lista(datos, "t", tomados.Select(t => t.Id), SqlDbType.BigInt);
        datos.CommandText = $"SELECT IdTrabajo, Datos FROM dbo.NotificacionesPendientes WHERE IdTrabajo IN ({lista});";
        var porId = new Dictionary<long, string>();
        await using (var reader = await datos.ExecuteReaderAsync(cancellationToken))
            while (await reader.ReadAsync(cancellationToken)) porId[reader.GetInt64(0)] = reader.GetString(1);
        return tomados.OrderBy(t => t.Id).Select(t => new TrabajoNotificacion(t.Id, SolicitudNotificacion.FromJson(porId[t.Id]), t.Intentos)).ToList();
    }

    public async Task ReprogramarAsync(long idTrabajo, DateTimeOffset proximoIntento, string error, CancellationToken cancellationToken)
    {
        await using var connection = await SqlNotificaciones.AbrirAsync(configuration, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE dbo.NotificacionesPendientes SET ProximoIntento = @proximo, UltimoError = @error WHERE IdTrabajo = @id AND Estado = 'Pendiente';";
        command.Parameters.Add("@id", SqlDbType.BigInt).Value = idTrabajo;
        command.Parameters.Add("@proximo", SqlDbType.DateTime2).Value = proximoIntento.UtcDateTime;
        command.Parameters.Add("@error", SqlDbType.VarChar, 200).Value = Recortar(error);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task FinalizarAsync(long idTrabajo, string estado, DateTimeOffset ahora, string? error, CancellationToken cancellationToken)
    {
        await using var connection = await SqlNotificaciones.AbrirAsync(configuration, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE dbo.NotificacionesPendientes SET Estado = @estado, FechaFin = @ahora, UltimoError = @error WHERE IdTrabajo = @id AND Estado = 'Pendiente';";
        command.Parameters.Add("@id", SqlDbType.BigInt).Value = idTrabajo;
        command.Parameters.Add("@estado", SqlDbType.VarChar, 20).Value = estado;
        command.Parameters.Add("@ahora", SqlDbType.DateTime2).Value = ahora.UtcDateTime;
        command.Parameters.Add("@error", SqlDbType.VarChar, 200).Value = error is null ? DBNull.Value : Recortar(error);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<int> PurgarAsync(DateTimeOffset finalizadosAntesDe, CancellationToken cancellationToken)
    {
        await using var connection = await SqlNotificaciones.AbrirAsync(configuration, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM dbo.NotificacionesPendientes WHERE Estado <> 'Pendiente' AND FechaFin < @limite;";
        command.Parameters.Add("@limite", SqlDbType.DateTime2).Value = finalizadosAntesDe.UtcDateTime;
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static string Recortar(string error) => error.Length <= 200 ? error : error[..200];
}

/// <summary>
/// Sends one outbox row with <see cref="NotificacionService"/>, reading the incident, its type and the order as they are
/// now (the row stores references only). The reporter notice uses the state stored in the row. Repositories are resolved
/// when needed, so a host without crews or incidents only discards rows of those kinds.
/// </summary>
public sealed class DespachadorNotificaciones(NotificacionService servicio, IServiceProvider services, ILogger<DespachadorNotificaciones> logger)
{
    /// <summary>The send summary, or null when the row refers to something that no longer exists (discarded).</summary>
    public async Task<ResumenEnvio?> EnviarAsync(SolicitudNotificacion solicitud, CancellationToken cancellationToken)
    {
        if (solicitud.Tipo == TiposNotificacion.AlertaLluvia)
            return solicitud is { IdAlerta: { } idAlerta, Nivel: { } nivel, PrecipitacionMm: { } mm }
                ? await servicio.EnviarAlertaLluviaAsync(idAlerta, nivel, mm, solicitud.Celdas ?? [], cancellationToken)
                : Descartar(solicitud, "faltan los datos de la alerta");

        var incidentes = services.GetService<IIncidenteRepository>();
        if (incidentes is null) return Descartar(solicitud, "no hay repositorio de incidentes");

        OrdenCuadrilla? orden = null;
        var idIncidente = solicitud.IdIncidente;
        if (solicitud.Tipo == TiposNotificacion.OrdenAsignada)
        {
            if (services.GetService<ICuadrillaRepository>() is not { } cuadrillas || solicitud.IdOrden is not { } idOrden) return Descartar(solicitud, "no hay repositorio de cuadrillas");
            orden = await cuadrillas.ObtenerOrdenAsync(idOrden, cancellationToken);
            if (orden is null) return Descartar(solicitud, "la orden ya no existe");
            idIncidente = orden.IdIncidente;
        }
        if (idIncidente is not { } id || await incidentes.ObtenerAsync(id, cancellationToken) is not { } incidente)
            return Descartar(solicitud, "el incidente ya no existe");
        var tipo = (await incidentes.ListarTiposAsync(cancellationToken)).FirstOrDefault(t => t.IdTipo == incidente.IdTipo);

        return solicitud.Tipo switch
        {
            TiposNotificacion.ReportePendiente => await servicio.EnviarReportePendienteAsync(incidente, tipo, cancellationToken),
            TiposNotificacion.IncidenteCerca => await servicio.EnviarIncidenteCercaAsync(incidente, tipo, cancellationToken),
            TiposNotificacion.OrdenAsignada => await servicio.EnviarOrdenAsignadaAsync(orden!, incidente, tipo, cancellationToken),
            var t when TiposNotificacion.EsCambioEstado(t) && solicitud.EstadoIncidente is { } estado =>
                await servicio.EnviarCambioEstadoReporteAsync(incidente with { Estado = estado }, tipo, cancellationToken),
            _ => Descartar(solicitud, "tipo desconocido")
        };
    }

    private ResumenEnvio? Descartar(SolicitudNotificacion solicitud, string motivo)
    {
        logger.LogWarning("Notificaciones: se descarta el aviso {Tipo} (incidente {IdIncidente}, orden {IdOrden}): {Motivo}.", solicitud.Tipo, solicitud.IdIncidente, solicitud.IdOrden, motivo);
        return null;
    }
}
