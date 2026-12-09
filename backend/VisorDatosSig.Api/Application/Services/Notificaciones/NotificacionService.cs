using System.Threading.Channels;

namespace VisorDatosSig.Api;

/// <summary>Work queued by <see cref="NotificacionObservador"/> for <see cref="NotificacionHostedService"/>. <see cref="Orden"/> only for <see cref="TiposNotificacion.OrdenAsignada"/>.</summary>
public sealed record TrabajoNotificacion(string Tipo, Incidente Incidente, TipoIncidente? TipoIncidente, OrdenCuadrilla? Orden = null);

/// <summary>
/// In-memory queue between the incident hook and the background sender, so that a report or a validation never waits
/// for FCM. Bounded (10 000); when full, new work is dropped and logged. Work still queued when the API stops is lost
/// (no outbox yet).
/// </summary>
public sealed class ColaNotificaciones(ILogger<ColaNotificaciones> logger)
{
    public const int Capacidad = 10_000;
    private readonly Channel<TrabajoNotificacion> canal = Channel.CreateBounded<TrabajoNotificacion>(new BoundedChannelOptions(Capacidad)
    {
        SingleReader = true,
        FullMode = BoundedChannelFullMode.Wait
    });
    private long procesados;

    /// <summary>Jobs fully processed (successfully or not) by the background sender.</summary>
    public long Procesados => Interlocked.Read(ref procesados);

    public bool Encolar(TrabajoNotificacion trabajo)
    {
        if (canal.Writer.TryWrite(trabajo)) return true;
        logger.LogWarning("Notificaciones: la cola está llena; se descarta el aviso {Tipo} del incidente {IdIncidente}.", trabajo.Tipo, trabajo.Incidente.IdIncidente);
        return false;
    }

    internal IAsyncEnumerable<TrabajoNotificacion> LeerAsync(CancellationToken cancellationToken) => canal.Reader.ReadAllAsync(cancellationToken);

    internal void MarcarProcesado() => Interlocked.Increment(ref procesados);
}

/// <summary>
/// The incident hook of Etapa 8: a new report (Pendiente) queues the push to validators (PT-47); an incident that becomes
/// Validado or Derivado queues the zone notice (PT-28); an incident that becomes Validado, Rechazado, Fusionado, Derivado
/// or Resuelto queues the state-change push to the reporting account (T29). The crew hook (Etapa 7): an order assigned to
/// a crew account queues the push to that account's devices.
/// </summary>
public sealed class NotificacionObservador(ColaNotificaciones cola) : IIncidenteObservador, IOrdenCuadrillaObservador
{
    public Task OrdenAsignadaAsync(OrdenCuadrilla orden, Incidente? incidente, TipoIncidente? tipo, CancellationToken cancellationToken)
    {
        // Preventive orders without an incident (rain alert, T26) are not notified yet: the deduplication key needs the incident.
        if (orden.IdCuenta is not null && incidente is not null) cola.Encolar(new TrabajoNotificacion(TiposNotificacion.OrdenAsignada, incidente, tipo, orden));
        return Task.CompletedTask;
    }

    public Task ReportadoAsync(Incidente incidente, TipoIncidente tipo, CancellationToken cancellationToken)
    {
        if (incidente.Estado == EstadosIncidente.Pendiente) cola.Encolar(new TrabajoNotificacion(TiposNotificacion.ReportePendiente, incidente, tipo));
        return Task.CompletedTask;
    }

    public Task EstadoCambiadoAsync(Incidente antes, Incidente despues, TipoIncidente? tipo, CancellationToken cancellationToken)
    {
        if (EstadosIncidente.Publicos.Contains(despues.Estado)) cola.Encolar(new TrabajoNotificacion(TiposNotificacion.IncidenteCerca, despues, tipo));
        if (despues.Estado != antes.Estado && despues.IdCuentaReportante is not null && TiposNotificacion.PorCambioEstado(despues.Estado) is { } tipoCambio)
            cola.Encolar(new TrabajoNotificacion(tipoCambio, despues, tipo));
        return Task.CompletedTask;
    }
}

/// <summary>Drains <see cref="ColaNotificaciones"/> one job at a time. A failing job is logged and never stops the loop.</summary>
internal sealed class NotificacionHostedService(ColaNotificaciones cola, NotificacionService servicio, ILogger<NotificacionHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var trabajo in cola.LeerAsync(stoppingToken))
            {
                try
                {
                    _ = trabajo.Tipo switch
                    {
                        TiposNotificacion.ReportePendiente => await servicio.AvisarReportePendienteAsync(trabajo.Incidente, trabajo.TipoIncidente, stoppingToken),
                        TiposNotificacion.OrdenAsignada => await servicio.AvisarOrdenAsignadaAsync(trabajo.Orden!, trabajo.Incidente, trabajo.TipoIncidente, stoppingToken),
                        var t when TiposNotificacion.EsCambioEstado(t) => await servicio.AvisarCambioEstadoReporteAsync(trabajo.Incidente, trabajo.TipoIncidente, stoppingToken),
                        _ => await servicio.AvisarIncidenteCercaAsync(trabajo.Incidente, trabajo.TipoIncidente, stoppingToken)
                    };
                }
                catch (Exception exception) when (exception is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                {
                    logger.LogError(exception, "Notificaciones: falló el aviso {Tipo} del incidente {IdIncidente}.", trabajo.Tipo, trabajo.Incidente.IdIncidente);
                }
                finally
                {
                    cola.MarcarProcesado();
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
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
    public static MensajePush MensajeAlertaLluvia(AlertaLluvia alerta) => new(
        TituloAlertaLluvia,
        $"Alerta {alerta.Nivel.ToLowerInvariant()} por lluvia en Santa Cruz ({alerta.PrecipitacionMm.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)} mm pronosticados). Si podés, evitá zonas anegables.",
        new Dictionary<string, string>
        {
            ["tipo"] = TiposNotificacion.AlertaLluvia,
            ["idAlerta"] = alerta.IdAlerta.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["nivel"] = alerta.Nivel,
            ["categoria"] = CategoriasIncidente.AguaDrenaje
        },
        Urgente: alerta.Nivel is NivelesAlertaLluvia.Naranja or NivelesAlertaLluvia.Roja);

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
    public async Task<int> AvisarIncidenteCercaAsync(Incidente incidente, TipoIncidente? tipo, CancellationToken cancellationToken)
    {
        var zona = Zona(incidente);
        if (zona is null)
        {
            logger.LogWarning("Notificaciones: el incidente {IdIncidente} no tiene celda H3; no se avisa a la zona.", incidente.IdIncidente);
            return 0;
        }
        var cuentas = await lugares.ListarCuentasConAvisosEnCeldasAsync(zona, cancellationToken);
        var mensaje = MensajeIncidenteCerca(incidente, tipo);
        var avisadas = 0;
        foreach (var lote in cuentas.Chunk(options.LoteCuentas))
        {
            var activos = await dispositivos.ListarActivosDeCuentasAsync(lote, cancellationToken);
            var porCuenta = lote.ToDictionary(c => c, c => (IReadOnlyList<DispositivoPush>)activos.Where(d => d.IdCuenta == c).ToList());
            avisadas += await EnviarAsync(TiposNotificacion.IncidenteCerca, incidente.IdIncidente, porCuenta, mensaje, cancellationToken);
        }
        logger.LogInformation("Notificaciones: incidente {IdIncidente} ({Estado}) avisado a {Cuentas} cuentas de la zona ({Celdas} celdas).", incidente.IdIncidente, incidente.Estado, avisadas, zona.Count);
        return avisadas;
    }

    /// <summary>Validators (role Validador, active account) with a device that opted in (<c>AvisosPendientes</c>). Returns the accounts claimed.</summary>
    public async Task<int> AvisarReportePendienteAsync(Incidente incidente, TipoIncidente? tipo, CancellationToken cancellationToken)
    {
        var porCuenta = (await dispositivos.ListarActivosDeValidadoresAsync(cancellationToken))
            .GroupBy(d => d.IdCuenta)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<DispositivoPush>)g.ToList());
        if (porCuenta.Count == 0) return 0;
        var avisadas = await EnviarAsync(TiposNotificacion.ReportePendiente, incidente.IdIncidente, porCuenta, MensajeReportePendiente(incidente, tipo), cancellationToken);
        logger.LogInformation("Notificaciones: reporte pendiente {IdIncidente} avisado a {Cuentas} validadores.", incidente.IdIncidente, avisadas);
        return avisadas;
    }

    /// <summary>
    /// The crew account of the order (Etapa 7), on every active device. At most once per (account, incident), like the other
    /// notices; a no-op without FCM configuration (the row keeps <see cref="ResultadosNotificacion.NoConfigurado"/>). Returns the accounts claimed.
    /// </summary>
    public async Task<int> AvisarOrdenAsignadaAsync(OrdenCuadrilla orden, Incidente incidente, TipoIncidente? tipo, CancellationToken cancellationToken)
    {
        if (orden.IdCuenta is not { } cuenta) return 0;
        var propios = await dispositivos.ListarActivosDeCuentasAsync([cuenta], cancellationToken);
        var porCuenta = new Dictionary<Guid, IReadOnlyList<DispositivoPush>> { [cuenta] = propios.Where(d => d.IdCuenta == cuenta).ToList() };
        var avisadas = await EnviarAsync(TiposNotificacion.OrdenAsignada, incidente.IdIncidente, porCuenta, MensajeOrdenAsignada(orden, incidente, tipo), cancellationToken);
        logger.LogInformation("Notificaciones: orden {IdOrden} avisada a {Cuentas} cuadrillas.", orden.IdOrden, avisadas);
        return avisadas;
    }

    /// <summary>
    /// The reporting account when its report becomes Validado, Rechazado, Fusionado, Derivado or Resuelto (Etapa 8).
    /// No push and no <c>NotificacionesEnviadas</c> row when the account was anonymized/deleted/suspended or has no active device.
    /// Deduplicated per (state type, account, incident). Returns the accounts claimed (0 or 1).
    /// </summary>
    public async Task<int> AvisarCambioEstadoReporteAsync(Incidente incidente, TipoIncidente? tipo, CancellationToken cancellationToken)
    {
        if (incidente.IdCuentaReportante is not { } cuenta || TiposNotificacion.PorCambioEstado(incidente.Estado) is not { } tipoNotificacion) return 0;
        var activos = (await dispositivos.ListarActivosDeCuentasAsync([cuenta], cancellationToken))
            .Where(d => d.IdCuenta == cuenta)
            .ToList();
        if (activos.Count == 0) return 0;
        var porCuenta = new Dictionary<Guid, IReadOnlyList<DispositivoPush>> { [cuenta] = activos };
        var avisadas = await EnviarAsync(tipoNotificacion, incidente.IdIncidente, porCuenta, MensajeCambioEstadoReporte(incidente, tipo), cancellationToken);
        logger.LogInformation("Notificaciones: cambio de estado {Estado} del incidente {IdIncidente} avisado a {Cuentas} cuenta reportante.", incidente.Estado, incidente.IdIncidente, avisadas);
        return avisadas;
    }

    /// <summary>
    /// Rain alert push (Etapa 8 &amp; E9.4, T26): accounts with saved places (<c>RecibirAvisos</c>) in <paramref name="celdasAfectadas"/>.
    /// Deduplicated per <c>AlertaLluvia:&lt;idAlerta&gt;</c> and account in <c>NotificacionesEnviadas</c>. Returns accounts claimed.
    /// </summary>
    public async Task<int> AvisarAlertaLluviaAsync(AlertaLluvia alerta, IReadOnlyCollection<long> celdasAfectadas, CancellationToken cancellationToken)
    {
        if (celdasAfectadas.Count == 0) return 0;
        var cuentas = await lugares.ListarCuentasConAvisosEnCeldasAsync(celdasAfectadas, cancellationToken);
        if (cuentas.Count == 0) return 0;
        var tipoRegistro = $"{TiposNotificacion.AlertaLluvia}:{alerta.IdAlerta}";
        var mensaje = MensajeAlertaLluvia(alerta);
        var avisadas = 0;
        foreach (var lote in cuentas.Chunk(options.LoteCuentas))
        {
            var activos = await dispositivos.ListarActivosDeCuentasAsync(lote, cancellationToken);
            var porCuenta = lote.ToDictionary(c => c, c => (IReadOnlyList<DispositivoPush>)activos.Where(d => d.IdCuenta == c).ToList());
            avisadas += await EnviarAsync(tipoRegistro, null, porCuenta, mensaje, cancellationToken);
        }
        logger.LogInformation("Notificaciones: alerta de lluvia {IdAlerta} ({Nivel}) avisada a {Cuentas} cuentas ({Celdas} celdas).", alerta.IdAlerta, alerta.Nivel, avisadas, celdasAfectadas.Count);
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

    private async Task<int> EnviarAsync(string tipo, Guid? idIncidente, IReadOnlyDictionary<Guid, IReadOnlyList<DispositivoPush>> porCuenta, MensajePush mensaje, CancellationToken cancellationToken)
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
        if (reclamadas.Count == 0) return 0;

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

        foreach (var (_, id, propios) in reclamadas)
        {
            var resultados = propios.Select(d => porDispositivo[d.IdDispositivo]).ToList();
            var resultado = resultados.Count == 0 ? ResultadosNotificacion.SinDispositivos
                : resultados.Contains(EstadoEnvioPush.Enviado) ? ResultadosNotificacion.Enviado
                : resultados.All(r => r == EstadoEnvioPush.NoConfigurado) ? ResultadosNotificacion.NoConfigurado
                : ResultadosNotificacion.Fallido;
            await notificaciones.RegistrarResultadoAsync(id, resultado, cancellationToken);
        }
        return reclamadas.Count;
    }
}
