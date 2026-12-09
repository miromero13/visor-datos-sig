using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;

namespace VisorDatosSig.Api;

/// <summary>
/// Real-time hub of the team (plan Etapa 5, PT-20): <c>/hubs/operacion</c>, Alerta scheme, policy
/// <see cref="ApiAuthentication.AlertaEquipoPolicy"/> (Validador, Cuadrilla, Administrador). Browsers and Android send
/// the session as <c>?access_token=</c> on the WebSocket (or the <c>alerta-crucena.access</c> cookie). Each connection
/// joins one group per team role (<c>rol:Validador</c>, <c>rol:Cuadrilla</c>, <c>rol:Administrador</c>). Citizens cannot
/// connect, so they are never told about anybody's pending report (D25). Clients only listen; the hub has no methods.
/// The connection also remembers its account, so crew events (Etapa 7) reach only the crew they concern.
/// </summary>
public sealed class OperacionHub(OperacionConexiones conexiones) : Hub
{
    public const string Ruta = "/hubs/operacion";

    public static string Grupo(string rol) => "rol:" + rol;

    public override async Task OnConnectedAsync()
    {
        var roles = EventosOperacion.Equipo.Where(r => Context.User?.IsInRole(r) == true).ToArray();
        foreach (var rol in roles) await Groups.AddToGroupAsync(Context.ConnectionId, Grupo(rol));
        Guid? cuenta = Guid.TryParse(Context.User?.FindFirst(System.IdentityModel.Tokens.Jwt.JwtRegisteredClaimNames.Sub)?.Value, out var id) ? id : null;
        conexiones.Agregar(Context.ConnectionId, roles, cuenta);
        await base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        conexiones.Quitar(Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }
}

/// <summary>Roles and account of each open hub connection, so an event reaches a person with two roles only once.</summary>
public sealed class OperacionConexiones
{
    private readonly ConcurrentDictionary<string, (string[] Roles, Guid? Cuenta)> conexiones = new();

    public void Agregar(string connectionId, string[] rolesConexion, Guid? cuenta = null) => conexiones[connectionId] = (rolesConexion, cuenta);
    public void Quitar(string connectionId) => conexiones.TryRemove(connectionId, out _);

    public IReadOnlyList<string> De(IReadOnlyCollection<string> destino) =>
        conexiones.Where(c => c.Value.Roles.Any(destino.Contains)).Select(c => c.Key).ToList();

    /// <summary>Connections of <paramref name="cuenta"/> that hold one of the <paramref name="destino"/> roles.</summary>
    public IReadOnlyList<string> DeCuenta(Guid cuenta, IReadOnlyCollection<string> destino) =>
        conexiones.Where(c => c.Value.Cuenta == cuenta && c.Value.Roles.Any(destino.Contains)).Select(c => c.Key).ToList();
}

/// <summary>Publishes through SignalR to the connections whose role is in the audience. A failure is logged, never thrown.</summary>
internal sealed class SignalROperacionEventos(IHubContext<OperacionHub> hub, OperacionConexiones conexiones, ILogger<SignalROperacionEventos> logger) : IOperacionEventos
{
    public Task PublicarAsync(string evento, object payload, IReadOnlyCollection<string> roles, CancellationToken cancellationToken = default) =>
        EnviarAsync(conexiones.De(roles), evento, payload, cancellationToken);

    public Task PublicarACuentaAsync(string evento, object payload, Guid idCuenta, IReadOnlyCollection<string> roles, CancellationToken cancellationToken = default) =>
        EnviarAsync(conexiones.DeCuenta(idCuenta, roles), evento, payload, cancellationToken);

    private async Task EnviarAsync(IReadOnlyList<string> ids, string evento, object payload, CancellationToken cancellationToken)
    {
        if (ids.Count == 0) return;
        try
        {
            await hub.Clients.Clients(ids).SendAsync(evento, payload, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "AlertaOperacion: no se pudo enviar {Evento} por el hub.", evento);
        }
    }
}

/// <summary>Expires incidents and their restrictions at VigenteHasta every <c>Incidentes:IntervaloExpiracionSegundos</c> (V4).</summary>
internal sealed class IncidenteExpiracionHostedService(IncidenteService servicio, IncidenteOptions options, ILogger<IncidenteExpiracionHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.IntervaloExpiracion);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    var expirados = await servicio.ExpirarVencidosAsync(stoppingToken);
                    if (expirados > 0) logger.LogInformation("AlertaIncidentes: {Cantidad} incidentes vencidos pasaron a Expirado.", expirados);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    logger.LogError(exception, "AlertaIncidentes: falló la expiración de incidentes; se reintenta en la próxima pasada.");
                }
                try
                {
                    var claves = await servicio.BorrarIdempotenciaVencidaAsync(stoppingToken);
                    if (claves > 0) logger.LogInformation("AlertaIncidentes: {Cantidad} claves de idempotencia vencidas borradas.", claves);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    logger.LogError(exception, "AlertaIncidentes: falló el borrado de claves de idempotencia vencidas; se reintenta en la próxima pasada.");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}

/// <summary>Account deletion step (D19, V21): unlinks the account's incidents and keeps them, anonymous. Idempotent.</summary>
public sealed class IncidentesDeCuenta(IIncidenteRepository repositorio) : ICuentaDatosEliminables
{
    public string Nombre => "incidentes-desvinculados";

    public Task EliminarAsync(Guid idCuenta, DateTimeOffset now, CancellationToken cancellationToken) =>
        repositorio.DesvincularCuentaAsync(idCuenta, now, cancellationToken);
}
