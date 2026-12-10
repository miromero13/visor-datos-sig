using Microsoft.AspNetCore.SignalR;

namespace VisorDatosSig.Api;

/// <summary>
/// Crew GPS during the shift (contract C7, decision D1): stores at most one point per account every
/// <see cref="PosicionCuadrillaOptions.IntervaloMinimo"/>, lists the crews on shift with their state and publishes
/// <see cref="EventosPosicionCuadrilla"/> only to the Validador and Administrador groups of <see cref="OperacionHub"/>.
/// The events go straight through the hub, not through <see cref="IOperacionEventos"/>, so positions (personal data) are
/// never copied to another store with a longer retention. See <c>backend/docs/cuadrillas-posicion.md</c>.
/// </summary>
public sealed class PosicionCuadrillaService(
    IPosicionCuadrillaRepository posiciones,
    ICuadrillaRepository ordenes,
    IHubContext<OperacionHub> hub,
    OperacionConexiones conexiones,
    PosicionCuadrillaOptions options,
    TimeProvider time,
    ILogger<PosicionCuadrillaService> logger)
{

    /// <summary>Stores the point and publishes it; returns false when the 5 s throttle ignored it (nothing published).</summary>
    public async Task<bool> RegistrarAsync(PosicionCuadrilla posicion, CancellationToken cancellationToken)
    {
        if (!await posiciones.RegistrarAsync(posicion, PosicionCuadrillaOptions.IntervaloMinimo, cancellationToken)) return false;
        if (posicion.Turno == TurnosCuadrilla.Fin)
        {
            await PublicarAsync(EventosPosicionCuadrilla.TurnoCuadrillaTerminado, new { idCuenta = posicion.IdCuenta }, cancellationToken);
        }
        else if ((await EnTurnoAsync(posicion.IdCuenta, cancellationToken)).FirstOrDefault() is { } item)
        {
            await PublicarAsync(EventosPosicionCuadrilla.PosicionCuadrillaActualizada, item, cancellationToken);
        }
        return true;
    }

    /// <summary>
    /// Crews whose last point is at most <see cref="PosicionCuadrillaOptions.VentanaEnTurno"/> old and whose shift did not
    /// end (of <paramref name="idCuenta"/> only, when given). The order in progress is the first open order of
    /// «mis órdenes» (newest assignment first).
    /// </summary>
    public async Task<IReadOnlyList<CuadrillaEnTurno>> EnTurnoAsync(Guid? idCuenta = null, CancellationToken cancellationToken = default)
    {
        var ahora = time.GetUtcNow();
        var ultimas = await posiciones.ListarEnTurnoAsync(ahora - PosicionCuadrillaOptions.VentanaEnTurno, idCuenta, cancellationToken);
        var items = new List<CuadrillaEnTurno>(ultimas.Count);
        foreach (var u in ultimas)
        {
            var abiertas = await ordenes.ListarDeCuentaAsync(u.IdCuenta, EstadosOrden.Abiertos, cancellationToken);
            var estado = ahora - u.FechaRecepcion > PosicionCuadrillaOptions.SinConexionTras ? EstadosCuadrillaEnTurno.SinConexion
                : abiertas.Count > 0 ? EstadosCuadrillaEnTurno.EnRuta
                : EstadosCuadrillaEnTurno.EnTurno;
            items.Add(new CuadrillaEnTurno(u.IdCuenta, u.Nombre, u.Lat, u.Lon, u.FechaRecepcion, u.EjecucionesEnCola, estado, abiertas.Count, abiertas.FirstOrDefault()?.IdOrden, u.Codigo));
        }
        return items;
    }

    /// <summary>Deletes the points older than <c>Cuadrillas:RetencionPosicionesHoras</c>; the point exactly at the cutoff stays.</summary>
    public Task<int> PurgarAsync(CancellationToken cancellationToken = default) =>
        posiciones.PurgarAsync(time.GetUtcNow() - options.Retencion, cancellationToken);

    private async Task PublicarAsync(string evento, object payload, CancellationToken cancellationToken)
    {
        try
        {
            // Group rol:Validador, then group rol:Administrador without the connections that also hold Validador, so a
            // person with both roles gets the event once (SignalR does not deduplicate across groups).
            await hub.Clients.Group(OperacionHub.Grupo(RolesAlerta.Validador)).SendAsync(evento, payload, cancellationToken);
            await hub.Clients.GroupExcept(OperacionHub.Grupo(RolesAlerta.Administrador), conexiones.De([RolesAlerta.Validador]))
                .SendAsync(evento, payload, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "AlertaCuadrillas: no se pudo enviar {Evento} por el hub.", evento);
        }
    }
}

/// <summary>Runs <see cref="PosicionCuadrillaService.PurgarAsync"/> every <see cref="PosicionCuadrillaOptions.IntervaloPurga"/>; the first pass runs one interval after start.</summary>
internal sealed class PosicionesCuadrillaPurgaHostedService(PosicionCuadrillaService servicio, ILogger<PosicionesCuadrillaPurgaHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(PosicionCuadrillaOptions.IntervaloPurga);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    var borradas = await servicio.PurgarAsync(stoppingToken);
                    if (borradas > 0) logger.LogInformation("AlertaCuadrillas: {Cantidad} posiciones de cuadrilla vencidas borradas.", borradas);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    logger.LogError(exception, "AlertaCuadrillas: falló el borrado de posiciones vencidas; se reintenta en la próxima pasada.");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}

/// <summary>Account deletion step (D19): the crew's positions are deleted, not kept anonymous. Idempotent.</summary>
public sealed class PosicionesDeCuenta(IPosicionCuadrillaRepository repositorio) : ICuentaDatosEliminables
{
    public string Nombre => "posiciones-cuadrilla-borradas";

    public Task EliminarAsync(Guid idCuenta, DateTimeOffset now, CancellationToken cancellationToken) =>
        repositorio.BorrarDeCuentaAsync(idCuenta, cancellationToken);
}
