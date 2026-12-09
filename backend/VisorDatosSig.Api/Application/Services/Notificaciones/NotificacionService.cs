using System.Threading.Channels;

namespace VisorDatosSig.Api;

/// <summary>
/// Entry of the durable outbox (T30): stores each notification in <see cref="IBandejaNotificaciones"/> and wakes the
/// dispatcher, so a report or a validation never waits for FCM and nothing is lost if the API stops. A failing insert is
/// logged and never fails the caller (the incident change is already saved; that notification is lost).
/// </summary>
public sealed class ColaNotificaciones(IBandejaNotificaciones bandeja, TimeProvider time, ILogger<ColaNotificaciones> logger)
{
    private readonly Channel<bool> senal = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
    {
        SingleReader = true,
        FullMode = BoundedChannelFullMode.DropWrite
    });
    private long procesados;

    /// <summary>Send attempts finished by the dispatcher (completed, rescheduled, failed or discarded).</summary>
    public long Procesados => Interlocked.Read(ref procesados);

    public async Task<bool> EncolarAsync(SolicitudNotificacion solicitud)
    {
        try
        {
            // Not the request token: once the incident change is saved its notification must be stored even if the client leaves.
            await bandeja.AgregarAsync(solicitud, time.GetUtcNow(), CancellationToken.None);
            Despertar();
            return true;
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Notificaciones: no se pudo guardar el aviso {Tipo} (incidente {IdIncidente}, orden {IdOrden}) en la bandeja.", solicitud.Tipo, solicitud.IdIncidente, solicitud.IdOrden);
            return false;
        }
    }

    /// <summary>Makes the dispatcher look at the outbox now instead of at its next interval.</summary>
    public void Despertar() => senal.Writer.TryWrite(true);

    internal async Task EsperarAsync(TimeSpan maximo, CancellationToken cancellationToken)
    {
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limite.CancelAfter(maximo);
        try
        {
            await senal.Reader.ReadAsync(limite.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
        }
    }

    internal void MarcarProcesado() => Interlocked.Increment(ref procesados);
}

/// <summary>
/// The incident hook of Etapa 8: a new report (Pendiente) queues the push to validators (PT-47); an incident that becomes
/// Validado or Derivado queues the zone notice (PT-28); an incident that becomes Validado, Rechazado, Fusionado, Derivado
/// or Resuelto queues the state-change push to the reporting account (T29). The crew hook (Etapa 7): an order assigned to
/// a crew account queues the push to that account's devices. Everything goes through the outbox (T30).
/// </summary>
public sealed class NotificacionObservador(ColaNotificaciones cola) : IIncidenteObservador, IOrdenCuadrillaObservador
{
    public async Task OrdenAsignadaAsync(OrdenCuadrilla orden, Incidente? incidente, TipoIncidente? tipo, CancellationToken cancellationToken)
    {
        // Preventive orders without an incident (rain alert, T26) are not notified yet: the deduplication key needs the incident.
        if (orden.IdCuenta is not null && incidente is not null) await cola.EncolarAsync(SolicitudNotificacion.DeOrden(orden.IdOrden));
    }

    public async Task ReportadoAsync(Incidente incidente, TipoIncidente tipo, CancellationToken cancellationToken)
    {
        if (incidente.Estado == EstadosIncidente.Pendiente) await cola.EncolarAsync(SolicitudNotificacion.DeIncidente(TiposNotificacion.ReportePendiente, incidente.IdIncidente));
    }

    public async Task EstadoCambiadoAsync(Incidente antes, Incidente despues, TipoIncidente? tipo, CancellationToken cancellationToken)
    {
        if (EstadosIncidente.Publicos.Contains(despues.Estado)) await cola.EncolarAsync(SolicitudNotificacion.DeIncidente(TiposNotificacion.IncidenteCerca, despues.IdIncidente));
        if (despues.Estado != antes.Estado && despues.IdCuentaReportante is not null && TiposNotificacion.PorCambioEstado(despues.Estado) is not null)
            await cola.EncolarAsync(SolicitudNotificacion.CambioEstado(despues.IdIncidente, despues.Estado));
    }
}

/// <summary>
/// The outbox dispatcher (T30). Wakes when a notification is stored or every <c>Notificaciones:Outbox:IntervaloSegundos</c>,
/// takes due rows with a lease of <see cref="Bloqueo"/> and sends each one with <see cref="DespachadorNotificaciones"/>.
/// <list type="bullet">
/// <item>Sent (or nobody to notify): <c>Completado</c>. FCM not configured: <c>NoConfigurado</c>, never retried.</item>
/// <item>An account whose send failed (<c>Fallido</c>) or an error (storage, network): retried after
/// <c>RetrasoBaseSegundos</c> × 2^(attempt − 1), at most one hour; only the failed accounts are claimed again, the others
/// are never sent twice. After <c>MaxIntentos</c> attempts: <c>Fallido</c>.</item>
/// <item>Finished rows are deleted after <c>DiasConservacion</c> days.</item>
/// </list>
/// A failing row is logged and never stops the loop.
/// </summary>
internal sealed class NotificacionHostedService(
    ColaNotificaciones cola,
    IBandejaNotificaciones bandeja,
    DespachadorNotificaciones despachador,
    IPushSender sender,
    NotificacionOptions options,
    TimeProvider time,
    ILogger<NotificacionHostedService> logger) : BackgroundService
{
    public static readonly TimeSpan Bloqueo = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan RetrasoMaximo = TimeSpan.FromHours(1);
    private static readonly TimeSpan IntervaloPurga = TimeSpan.FromHours(1);
    private const int Lote = 20;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var proximaPurga = DateTimeOffset.MinValue;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var ahora = time.GetUtcNow();
                if (ahora >= proximaPurga)
                {
                    var borradas = await bandeja.PurgarAsync(ahora - options.OutboxConservacion, stoppingToken);
                    if (borradas > 0) logger.LogInformation("Notificaciones: se borraron {Filas} avisos terminados de la bandeja.", borradas);
                    proximaPurga = ahora + IntervaloPurga;
                }
                IReadOnlyList<TrabajoNotificacion> lote;
                do
                {
                    ahora = time.GetUtcNow();
                    lote = await bandeja.TomarAsync(ahora, ahora + Bloqueo, Lote, stoppingToken);
                    foreach (var trabajo in lote) await ProcesarAsync(trabajo, stoppingToken);
                } while (lote.Count == Lote && !stoppingToken.IsCancellationRequested);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Notificaciones: no se pudo leer la bandeja; se reintenta en el próximo ciclo.");
            }
            await cola.EsperarAsync(options.OutboxIntervalo, stoppingToken);
        }
    }

    private async Task ProcesarAsync(TrabajoNotificacion trabajo, CancellationToken stoppingToken)
    {
        string? error;
        try
        {
            var resumen = await despachador.EnviarAsync(trabajo.Solicitud, stoppingToken);
            error = resumen is { Fallidas: > 0 } ? ResultadosNotificacion.Fallido : null;
            if (error is null)
            {
                var estado = resumen is null ? EstadosTrabajoNotificacion.Descartado
                    : sender.Configurado ? EstadosTrabajoNotificacion.Completado
                    : EstadosTrabajoNotificacion.NoConfigurado;
                await bandeja.FinalizarAsync(trabajo.IdTrabajo, estado, time.GetUtcNow(), null, stoppingToken);
                cola.MarcarProcesado();
                return;
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            throw; // the lease ends and the next start takes the row again
        }
        catch (Exception exception)
        {
            // Only the type: messages may carry server names or data.
            logger.LogError(exception, "Notificaciones: falló el aviso {Tipo} (trabajo {IdTrabajo}, intento {Intento}).", trabajo.Solicitud.Tipo, trabajo.IdTrabajo, trabajo.Intentos);
            error = exception.GetType().Name;
        }

        try
        {
            var ahora = time.GetUtcNow();
            if (trabajo.Intentos >= options.OutboxMaxIntentos)
            {
                await bandeja.FinalizarAsync(trabajo.IdTrabajo, EstadosTrabajoNotificacion.Fallido, ahora, error, stoppingToken);
                logger.LogWarning("Notificaciones: el aviso {Tipo} (trabajo {IdTrabajo}) falló {Intentos} veces; no se reintenta.", trabajo.Solicitud.Tipo, trabajo.IdTrabajo, trabajo.Intentos);
            }
            else
                await bandeja.ReprogramarAsync(trabajo.IdTrabajo, ahora + Espera(trabajo.Intentos), error, stoppingToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
        {
            logger.LogError(exception, "Notificaciones: no se pudo reprogramar el trabajo {IdTrabajo}; se retoma al vencer su bloqueo.", trabajo.IdTrabajo);
        }
        finally
        {
            cola.MarcarProcesado();
        }
    }

    /// <summary>Base × 2^(attempt − 1), at most <see cref="RetrasoMaximo"/>.</summary>
    private TimeSpan Espera(int intento)
    {
        var segundos = options.OutboxRetrasoBase.TotalSeconds * Math.Pow(2, Math.Min(intento - 1, 20));
        return TimeSpan.FromSeconds(Math.Min(segundos, RetrasoMaximo.TotalSeconds));
    }
}

/// <summary>Accounts claimed by a send and how many of them ended <see cref="ResultadosNotificacion.Fallido"/> (retried by the outbox).</summary>
public readonly record struct ResumenEnvio(int Reclamadas, int Fallidas)
{
    public static ResumenEnvio operator +(ResumenEnvio a, ResumenEnvio b) => new(a.Reclamadas + b.Reclamadas, a.Fallidas + b.Fallidas);
}

/// <summary>
/// Zone notifications (PT-28, V17) and the push to validators (PT-47, V27). Each (type, account, incident) is claimed in
/// <c>NotificacionesEnviadas</c> before sending, so an account is notified at most once per incident; the row then keeps
/// the result. Copy in voseo (D21); the payload carries only the type, the incident id and, for zone notices, its type
/// and category: no coordinates (with the recipient they would reveal where the saved place is), description, account
/// or tracking code.
/// </summary>
public sealed class NotificacionService(
    ILugarRepository lugares,
    IDispositivoPushRepository dispositivos,
    INotificacionRepository notificaciones,
    IPushSender sender,
    IH3Vecindad vecindad,
    IH3Indexer h3,
    NotificacionOptions options,
    TimeProvider time,
    ILogger<NotificacionService> logger)
{
    public const string TituloIncidenteCerca = "Aviso cerca de tu lugar guardado";
    public const string TituloReportePendiente = "Nuevo reporte para revisar";
    public const string TituloOrdenAsignada = "Nueva orden de cuadrilla";
    public const string TituloCambioEstadoReporte = "Cambio de estado de tu reporte";
    public const string TituloAlertaLluvia = "Alerta de lluvia";

    /// <summary>Rain alert level-change push (Etapa 8 &amp; E9.4, D23, D35): applies only to Agua y drenaje / anegamiento.</summary>
    public static MensajePush MensajeAlertaLluvia(AlertaLluvia alerta) => MensajeAlertaLluvia(alerta.IdAlerta, alerta.Nivel, alerta.PrecipitacionMm);

    public static MensajePush MensajeAlertaLluvia(int idAlerta, string nivel, decimal precipitacionMm) => new(
        TituloAlertaLluvia,
        $"Alerta {nivel.ToLowerInvariant()} por lluvia en Santa Cruz ({precipitacionMm.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)} mm pronosticados). Si podés, evitá zonas anegables.",
        new Dictionary<string, string>
        {
            ["tipo"] = TiposNotificacion.AlertaLluvia,
            ["idAlerta"] = idAlerta.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["nivel"] = nivel,
            ["categoria"] = CategoriasIncidente.AguaDrenaje
        },
        Urgente: nivel is NivelesAlertaLluvia.Naranja or NivelesAlertaLluvia.Roja);

    /// <summary>To the reporting account when its report becomes Validado, Rechazado, Fusionado, Derivado or Resuelto (Etapa 8).</summary>
    public static MensajePush MensajeCambioEstadoReporte(Incidente incidente, TipoIncidente? tipo)
    {
        var etiqueta = tipo is null ? "Tu reporte" : $"Tu reporte de {tipo.Nombre}";
        var cuerpo = incidente.Estado switch
        {
            EstadosIncidente.Validado => $"{etiqueta} fue validado. Podés seguirlo en Mis reportes.",
            EstadosIncidente.Rechazado => $"{etiqueta} fue rechazado. Revisá el detalle en Mis reportes.",
            EstadosIncidente.Fusionado => $"{etiqueta} se fusionó con otro reporte cercano. Seguí su estado en Mis reportes.",
            EstadosIncidente.Derivado => $"{etiqueta} fue derivado a la entidad responsable. Mirá el canal oficial en Mis reportes.",
            EstadosIncidente.Resuelto => $"{etiqueta} fue marcado como resuelto. Gracias por avisar.",
            _ => $"{etiqueta} cambió a estado {incidente.Estado}. Revisalo en Mis reportes."
        };
        return new(
            TituloCambioEstadoReporte,
            cuerpo,
            new Dictionary<string, string>
            {
                ["tipo"] = TiposNotificacion.CambioEstadoReporte,
                ["idIncidente"] = incidente.IdIncidente.ToString(),
                ["estado"] = incidente.Estado
            });
    }

    /// <summary>To the crew: no coordinates or description in the payload; the app reads the order from <c>/api/cuadrillas/mis-ordenes</c>.</summary>
    public static MensajePush MensajeOrdenAsignada(OrdenCuadrilla orden, Incidente incidente, TipoIncidente? tipo) => new(
        TituloOrdenAsignada,
        $"{tipo?.Nombre ?? "Orden"}, prioridad {orden.Prioridad.ToLowerInvariant()}. Abrí Alerta Cruceña para ver el detalle y la ruta.",
        new Dictionary<string, string>
        {
            ["tipo"] = TiposNotificacion.OrdenAsignada,
            ["idOrden"] = orden.IdOrden.ToString(),
            ["idIncidente"] = incidente.IdIncidente.ToString(),
            ["prioridad"] = orden.Prioridad
        },
        Urgente: true);

    public static MensajePush MensajeIncidenteCerca(Incidente incidente, TipoIncidente? tipo) => new(
        TituloIncidenteCerca,
        $"{tipo?.Nombre ?? "Incidente"} confirmado cerca de un lugar que guardaste. Mirá el mapa y, si podés, evitá la zona.",
        new Dictionary<string, string>
        {
            ["tipo"] = TiposNotificacion.IncidenteCerca,
            ["idIncidente"] = incidente.IdIncidente.ToString(),
            ["idTipo"] = incidente.IdTipo.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["categoria"] = tipo?.Categoria ?? ""
        });

    public static MensajePush MensajeReportePendiente(Incidente incidente, TipoIncidente? tipo) => new(
        TituloReportePendiente,
        $"{tipo?.Nombre ?? "Reporte"}: revisalo en la bandeja de Alerta Cruceña.",
        new Dictionary<string, string>
        {
            ["tipo"] = TiposNotificacion.ReportePendiente,
            ["idIncidente"] = incidente.IdIncidente.ToString()
        },
        Urgente: true);

    /// <summary>Accounts with a saved place (RecibirAvisos) within <c>Notificaciones:AnillosH3</c> rings of the incident cell. Returns the accounts claimed.</summary>
    public async Task<int> AvisarIncidenteCercaAsync(Incidente incidente, TipoIncidente? tipo, CancellationToken cancellationToken) =>
        (await EnviarIncidenteCercaAsync(incidente, tipo, cancellationToken)).Reclamadas;

    internal async Task<ResumenEnvio> EnviarIncidenteCercaAsync(Incidente incidente, TipoIncidente? tipo, CancellationToken cancellationToken)
    {
        var zona = Zona(incidente);
        if (zona is null)
        {
            logger.LogWarning("Notificaciones: el incidente {IdIncidente} no tiene celda H3; no se avisa a la zona.", incidente.IdIncidente);
            return default;
        }
        var cuentas = await lugares.ListarCuentasConAvisosEnCeldasAsync(zona, cancellationToken);
        var mensaje = MensajeIncidenteCerca(incidente, tipo);
        var avisadas = new ResumenEnvio();
        foreach (var lote in cuentas.Chunk(options.LoteCuentas))
        {
            var activos = await dispositivos.ListarActivosDeCuentasAsync(lote, cancellationToken);
            var porCuenta = lote.ToDictionary(c => c, c => (IReadOnlyList<DispositivoPush>)activos.Where(d => d.IdCuenta == c).ToList());
            avisadas += await EnviarAsync(TiposNotificacion.IncidenteCerca, incidente.IdIncidente, porCuenta, mensaje, cancellationToken);
        }
        logger.LogInformation("Notificaciones: incidente {IdIncidente} ({Estado}) avisado a {Cuentas} cuentas de la zona ({Celdas} celdas).", incidente.IdIncidente, incidente.Estado, avisadas.Reclamadas, zona.Count);
        return avisadas;
    }

    /// <summary>Validators (role Validador, active account) with a device that opted in (<c>AvisosPendientes</c>). Returns the accounts claimed.</summary>
    public async Task<int> AvisarReportePendienteAsync(Incidente incidente, TipoIncidente? tipo, CancellationToken cancellationToken) =>
        (await EnviarReportePendienteAsync(incidente, tipo, cancellationToken)).Reclamadas;

    internal async Task<ResumenEnvio> EnviarReportePendienteAsync(Incidente incidente, TipoIncidente? tipo, CancellationToken cancellationToken)
    {
        var porCuenta = (await dispositivos.ListarActivosDeValidadoresAsync(cancellationToken))
            .GroupBy(d => d.IdCuenta)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<DispositivoPush>)g.ToList());
        if (porCuenta.Count == 0) return default;
        var avisadas = await EnviarAsync(TiposNotificacion.ReportePendiente, incidente.IdIncidente, porCuenta, MensajeReportePendiente(incidente, tipo), cancellationToken);
        logger.LogInformation("Notificaciones: reporte pendiente {IdIncidente} avisado a {Cuentas} validadores.", incidente.IdIncidente, avisadas.Reclamadas);
        return avisadas;
    }

    /// <summary>
    /// The crew account of the order (Etapa 7), on every active device. At most once per (account, incident), like the other
    /// notices; a no-op without FCM configuration (the row keeps <see cref="ResultadosNotificacion.NoConfigurado"/>). Returns the accounts claimed.
    /// </summary>
    public async Task<int> AvisarOrdenAsignadaAsync(OrdenCuadrilla orden, Incidente incidente, TipoIncidente? tipo, CancellationToken cancellationToken) =>
        (await EnviarOrdenAsignadaAsync(orden, incidente, tipo, cancellationToken)).Reclamadas;

    internal async Task<ResumenEnvio> EnviarOrdenAsignadaAsync(OrdenCuadrilla orden, Incidente incidente, TipoIncidente? tipo, CancellationToken cancellationToken)
    {
        if (orden.IdCuenta is not { } cuenta) return default;
        var propios = await dispositivos.ListarActivosDeCuentasAsync([cuenta], cancellationToken);
        var porCuenta = new Dictionary<Guid, IReadOnlyList<DispositivoPush>> { [cuenta] = propios.Where(d => d.IdCuenta == cuenta).ToList() };
        var avisadas = await EnviarAsync(TiposNotificacion.OrdenAsignada, incidente.IdIncidente, porCuenta, MensajeOrdenAsignada(orden, incidente, tipo), cancellationToken);
        logger.LogInformation("Notificaciones: orden {IdOrden} avisada a {Cuentas} cuadrillas.", orden.IdOrden, avisadas.Reclamadas);
        return avisadas;
    }

    /// <summary>
    /// The reporting account when its report becomes Validado, Rechazado, Fusionado, Derivado or Resuelto (Etapa 8).
    /// No push and no <c>NotificacionesEnviadas</c> row when the account was anonymized/deleted/suspended or has no active device.
    /// Deduplicated per (state type, account, incident). Returns the accounts claimed (0 or 1).
    /// </summary>
    public async Task<int> AvisarCambioEstadoReporteAsync(Incidente incidente, TipoIncidente? tipo, CancellationToken cancellationToken) =>
        (await EnviarCambioEstadoReporteAsync(incidente, tipo, cancellationToken)).Reclamadas;

    internal async Task<ResumenEnvio> EnviarCambioEstadoReporteAsync(Incidente incidente, TipoIncidente? tipo, CancellationToken cancellationToken)
    {
        if (incidente.IdCuentaReportante is not { } cuenta || TiposNotificacion.PorCambioEstado(incidente.Estado) is not { } tipoNotificacion) return default;
        var activos = (await dispositivos.ListarActivosDeCuentasAsync([cuenta], cancellationToken))
            .Where(d => d.IdCuenta == cuenta)
            .ToList();
        if (activos.Count == 0) return default;
        var porCuenta = new Dictionary<Guid, IReadOnlyList<DispositivoPush>> { [cuenta] = activos };
        var avisadas = await EnviarAsync(tipoNotificacion, incidente.IdIncidente, porCuenta, MensajeCambioEstadoReporte(incidente, tipo), cancellationToken);
        logger.LogInformation("Notificaciones: cambio de estado {Estado} del incidente {IdIncidente} avisado a {Cuentas} cuenta reportante.", incidente.Estado, incidente.IdIncidente, avisadas.Reclamadas);
        return avisadas;
    }

    /// <summary>
    /// Rain alert push (Etapa 8 &amp; E9.4, T26): accounts with saved places (<c>RecibirAvisos</c>) in <paramref name="celdasAfectadas"/>.
    /// Deduplicated per <c>AlertaLluvia:&lt;idAlerta&gt;</c> and account in <c>NotificacionesEnviadas</c>. Returns accounts claimed.
    /// </summary>
    public async Task<int> AvisarAlertaLluviaAsync(AlertaLluvia alerta, IReadOnlyCollection<long> celdasAfectadas, CancellationToken cancellationToken) =>
        (await EnviarAlertaLluviaAsync(alerta.IdAlerta, alerta.Nivel, alerta.PrecipitacionMm, celdasAfectadas, cancellationToken)).Reclamadas;

    internal async Task<ResumenEnvio> EnviarAlertaLluviaAsync(int idAlerta, string nivel, decimal precipitacionMm, IReadOnlyCollection<long> celdasAfectadas, CancellationToken cancellationToken)
    {
        if (celdasAfectadas.Count == 0) return default;
        var cuentas = await lugares.ListarCuentasConAvisosEnCeldasAsync(celdasAfectadas, cancellationToken);
        if (cuentas.Count == 0) return default;
        var tipoRegistro = $"{TiposNotificacion.AlertaLluvia}:{idAlerta}";
        var mensaje = MensajeAlertaLluvia(idAlerta, nivel, precipitacionMm);
        var avisadas = new ResumenEnvio();
        foreach (var lote in cuentas.Chunk(options.LoteCuentas))
        {
            var activos = await dispositivos.ListarActivosDeCuentasAsync(lote, cancellationToken);
            var porCuenta = lote.ToDictionary(c => c, c => (IReadOnlyList<DispositivoPush>)activos.Where(d => d.IdCuenta == c).ToList());
            avisadas += await EnviarAsync(tipoRegistro, null, porCuenta, mensaje, cancellationToken);
        }
        logger.LogInformation("Notificaciones: alerta de lluvia {IdAlerta} ({Nivel}) avisada a {Cuentas} cuentas ({Celdas} celdas).", idAlerta, nivel, avisadas.Reclamadas, celdasAfectadas.Count);
        return avisadas;
    }

    /// <summary>The k-ring of the incident's res-9 cell; an incident stored without its cell gets it from its point.</summary>
    private IReadOnlyCollection<long>? Zona(Incidente incidente)
    {
        var celda = incidente.CeldaH3 is { } guardada ? unchecked((ulong)guardada) : h3.Cell(incidente.Lat, incidente.Lon, IncidenteOptions.CeldaH3Resolucion);
        if (celda is not { } c) return null;
        var celdas = vecindad.Disk(c, options.AnillosH3);
        return celdas.Count == 0 ? null : celdas.Select(x => unchecked((long)x)).ToList();
    }

    private async Task<ResumenEnvio> EnviarAsync(string tipo, Guid? idIncidente, IReadOnlyDictionary<Guid, IReadOnlyList<DispositivoPush>> porCuenta, MensajePush mensaje, CancellationToken cancellationToken)
    {
        var ahora = time.GetUtcNow();
        var reclamadas = new List<(Guid Cuenta, long IdNotificacion, IReadOnlyList<DispositivoPush> Dispositivos)>();
        foreach (var (cuenta, propios) in porCuenta)
        {
            var id = idIncidente is { } inc
                ? await notificaciones.ReclamarAsync(tipo, cuenta, inc, ahora, cancellationToken)
                : await notificaciones.ReclamarSinIncidenteAsync(tipo, cuenta, ahora, cancellationToken);
            if (id is { } reclamada)
                reclamadas.Add((cuenta, reclamada, propios));
        }
        if (reclamadas.Count == 0) return default;

        var envios = reclamadas.SelectMany(r => r.Dispositivos).ToList();
        IReadOnlyList<EstadoEnvioPush> estados;
        try
        {
            estados = envios.Count == 0 ? [] : await sender.EnviarAsync(envios.Select(d => d.TokenFcm).ToList(), mensaje, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogError(exception, "Notificaciones: falló el envío de {Tipo} del incidente {IdIncidente}.", tipo, idIncidente);
            estados = envios.Select(_ => EstadoEnvioPush.Fallido).ToList();
        }
        var porDispositivo = envios.Select((d, i) => (d.IdDispositivo, Estado: i < estados.Count ? estados[i] : EstadoEnvioPush.Fallido)).ToDictionary(x => x.IdDispositivo, x => x.Estado);

        // §14.2: tokens FCM reports as unregistered are deactivated as soon as they are detected.
        var invalidos = porDispositivo.Where(p => p.Value == EstadoEnvioPush.TokenInvalido).Select(p => p.Key).ToList();
        if (invalidos.Count > 0) await dispositivos.DesactivarAsync(invalidos, cancellationToken);
        var usados = porDispositivo.Where(p => p.Value == EstadoEnvioPush.Enviado).Select(p => p.Key).ToList();
        if (usados.Count > 0) await dispositivos.MarcarUsoAsync(usados, time.GetUtcNow(), cancellationToken);

        var fallidas = 0;
        foreach (var (_, id, propios) in reclamadas)
        {
            var resultados = propios.Select(d => porDispositivo[d.IdDispositivo]).ToList();
            var resultado = resultados.Count == 0 ? ResultadosNotificacion.SinDispositivos
                : resultados.Contains(EstadoEnvioPush.Enviado) ? ResultadosNotificacion.Enviado
                : resultados.All(r => r == EstadoEnvioPush.NoConfigurado) ? ResultadosNotificacion.NoConfigurado
                : ResultadosNotificacion.Fallido;
            await notificaciones.RegistrarResultadoAsync(id, resultado, cancellationToken);
            // Retried by the outbox only when a device failed for a transient reason; an invalid token is deactivated, not retried.
            if (resultado == ResultadosNotificacion.Fallido && resultados.Contains(EstadoEnvioPush.Fallido)) fallidas++;
        }
        return new ResumenEnvio(reclamadas.Count, fallidas);
    }
}
