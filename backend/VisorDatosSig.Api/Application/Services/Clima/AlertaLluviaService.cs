using System.Globalization;
using AlertaCore;

namespace VisorDatosSig.Api;

public sealed record CambioUmbral(string Nivel, decimal? UmbralMm, int? VentanaHoras, string? Fuente, DateOnly? FechaCalibracion);

public sealed record ResultadoUmbrales(bool Ok, string? Error, IReadOnlyList<UmbralAlertaLluvia> Umbrales);

public sealed record ResultadoPrioridades(AlertaLluvia? Alerta, bool AlertaActiva, string Mensaje, IReadOnlyList<ElementoPriorizado> Items);

/// <summary>
/// Rain alert service (plan E9.4, §7.5, §8; D8, D23, D35, P9; T26):
/// polls Open-Meteo, evaluates calibrated thresholds (never invented; NULL until an administrator sets them with a
/// source), queues the "Alerta de lluvia" zone push in the notification outbox (<see cref="ColaNotificaciones"/>) on level change, builds
/// the prioritized list of sumideros and canales near high-susceptibility segments (<c>SusceptibilidadTramo</c>), and
/// turns them into preventive crew orders through <see cref="CuadrillaService.CrearPreventivaAsync"/>.
/// </summary>
public sealed class AlertaLluviaService(
    IOpenMeteoClient openMeteo,
    IAlertaLluviaRepository repositorio,
    IRedDrenajeRepository drenajes,
    ISusceptibilidadRepository susceptibilidad,
    IIncidenteRepository incidentes,
    GrafoVigenteService grafos,
    IH3Indexer h3,
    IH3Vecindad vecindad,
    ColaNotificaciones notificaciones,
    NotificacionOptions notificacionOptions,
    CuadrillaService cuadrillas,
    IOperacionEventos eventos,
    AuthAuditService audit,
    AlertaLluviaOptions options,
    TimeProvider time,
    ILogger<AlertaLluviaService> logger,
    ILluviaHorariaRepository serieHoraria)
{
    private static readonly HashSet<string> ClasesAltas = new(StringComparer.OrdinalIgnoreCase) { "Alta", "Muy alta" };

    /// <summary>
    /// Drainage types whose open incidents enter the preventive rain list (E9.4, T26). Fixed: independent of the per-type
    /// crew-order switch (T74, S34), which only governs corrective orders.
    /// </summary>
    public static readonly IReadOnlyList<string> CodigosTiposDrenaje = ["SumideroTapado", "CanalDesbordado"];

    public Task<IReadOnlyList<UmbralAlertaLluvia>> ListarUmbralesAsync(CancellationToken cancellationToken) =>
        repositorio.ListarUmbralesAsync(cancellationToken);

    public Task<AlertaLluvia?> ObtenerUltimaAsync(CancellationToken cancellationToken) =>
        repositorio.ObtenerUltimaAsync(cancellationToken);

    /// <summary>Updates calibrated thresholds (admin only). Requires a source whenever <c>UmbralMm</c> is set and Amarilla &lt; Naranja &lt; Roja.</summary>
    public async Task<ResultadoUmbrales> ActualizarUmbralesAsync(IReadOnlyList<CambioUmbral> cambios, Guid idAdmin, CancellationToken cancellationToken)
    {
        if (cambios.Count == 0) return new(false, "Indicá al menos un umbral para actualizar.", []);
        var actuales = (await repositorio.ListarUmbralesAsync(cancellationToken)).ToDictionary(u => u.Nivel, StringComparer.Ordinal);
        var ahora = time.GetUtcNow();

        foreach (var c in cambios)
        {
            if (NivelesAlertaLluvia.NormalizarCalibrable(c.Nivel) is not { } nivel)
                return new(false, $"Nivel no válido: {c.Nivel}. Usá Amarilla, Naranja o Roja.", []);

            var ventana = c.VentanaHoras ?? actuales.GetValueOrDefault(nivel)?.VentanaHoras ?? 24;
            if (ventana < 1 || ventana > 72)
                return new(false, $"La ventana horaria de {nivel} debe estar entre 1 y 72 horas.", []);

            if (c.UmbralMm is null)
            {
                actuales[nivel] = new UmbralAlertaLluvia(nivel, NivelesAlertaLluvia.OrdenCalibrable(nivel), null, (byte)ventana, null, null, idAdmin, ahora);
                continue;
            }

            if (c.UmbralMm <= 0 || c.UmbralMm > 10_000m)
                return new(false, $"El umbral en mm de {nivel} debe ser mayor a 0.", []);

            var fuente = string.IsNullOrWhiteSpace(c.Fuente) ? null : c.Fuente.Trim();
            if (fuente is null)
                return new(false, $"Indicá la fuente histórica del umbral para el nivel {nivel} (no se permiten umbrales sin fuente).", []);
            if (fuente.Length > AlertaLluviaOptions.MaxFuente)
                return new(false, $"La fuente del umbral para {nivel} puede tener hasta {AlertaLluviaOptions.MaxFuente} caracteres.", []);

            actuales[nivel] = new UmbralAlertaLluvia(
                nivel,
                NivelesAlertaLluvia.OrdenCalibrable(nivel),
                Math.Round(c.UmbralMm.Value, 2, MidpointRounding.AwayFromZero),
                (byte)ventana,
                fuente,
                c.FechaCalibracion ?? DateOnly.FromDateTime(ahora.UtcDateTime),
                idAdmin,
                ahora);
        }

        // Enforce strict ascending order among calibrated thresholds: Amarilla < Naranja < Roja.
        var ordenados = NivelesAlertaLluvia.Calibrables
            .Select(n => actuales.GetValueOrDefault(n) ?? new UmbralAlertaLluvia(n, NivelesAlertaLluvia.OrdenCalibrable(n), null, 24, null, null, null, null))
            .ToList();
        decimal? previo = null;
        string? nivelPrevio = null;
        foreach (var u in ordenados)
        {
            if (u.UmbralMm is not { } mm) continue;
            if (previo is { } p && mm <= p)
                return new(false, $"El umbral de {u.Nivel} ({mm.ToString("0.##", CultureInfo.InvariantCulture)} mm) debe ser mayor que el de {nivelPrevio} ({p.ToString("0.##", CultureInfo.InvariantCulture)} mm).", []);
            previo = mm;
            nivelPrevio = u.Nivel;
        }

        await repositorio.GuardarUmbralesAsync(ordenados, cancellationToken);
        audit.Record("AlertaLluviaUmbralesActualizados", login: "cuenta:" + idAdmin,
            reason: string.Join(",", ordenados.Select(u => $"{u.Nivel}:{(u.UmbralMm is { } m ? m.ToString("0.##", CultureInfo.InvariantCulture) : "null")}")));
        return new(true, null, ordenados);
    }

    /// <summary>
    /// Fetches observed + forecast precipitation from Open-Meteo, evaluates calibrated thresholds, stores the reading,
    /// and on level change to an active alert level sends the "Alerta de lluvia" push to accounts in affected H3 cells.
    /// </summary>
    public async Task<AlertaLluvia> SondearAsync(CancellationToken cancellationToken)
    {
        var lectura = await openMeteo.ConsultarAsync(cancellationToken);
        var umbrales = await repositorio.ListarUmbralesAsync(cancellationToken);
        var anterior = await repositorio.ObtenerUltimaAsync(cancellationToken);

        var (nivel, umbralAplicado, fuenteUmbral) = EvaluarNivel(lectura, umbrales);
        var nueva = new AlertaLluvia(
            0,
            lectura.FechaPronostico,
            lectura.Fuente,
            lectura.LluviaObservadaMm,
            lectura.PrecipitacionMm,
            lectura.PrecipitacionMaxHorariaMm,
            nivel,
            umbralAplicado,
            fuenteUmbral,
            lectura.FechaPronostico,
            lectura.FechaPronostico.AddHours(options.HorasPronostico));

        var guardada = await repositorio.InsertarAlertaAsync(nueva, cancellationToken);
        await GuardarSerieAsync(lectura);
        var cambioNivel = !string.Equals(anterior?.Nivel, guardada.Nivel, StringComparison.Ordinal);

        if (cambioNivel)
        {
            logger.LogInformation("AlertaLluvia: cambio de nivel {Anterior} -> {Nuevo} (obs={Obs} mm, pron={Pron} mm).",
                anterior?.Nivel ?? "Ninguno", guardada.Nivel, guardada.LluviaObservadaMm, guardada.PrecipitacionMm);
            try
            {
                await eventos.PublicarAsync("AlertaLluviaActualizada", AlertaDtos.Publica(guardada, options, time.GetUtcNow()), EventosOperacion.Equipo, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(exception, "AlertaLluvia: no se pudo publicar el cambio de nivel en el hub.");
            }

            if (NivelesAlertaLluvia.EsActiva(guardada.Nivel))
            {
                try
                {
                    var celdas = await CeldasAfectadasAsync(cancellationToken);
                    // Through the durable outbox (T30): stored now, sent and retried by the notification dispatcher.
                    await notificaciones.EncolarAsync(SolicitudNotificacion.DeAlertaLluvia(guardada.IdAlerta, guardada.Nivel, guardada.PrecipitacionMm, celdas));
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    logger.LogError(exception, "AlertaLluvia: falló el envío de notificaciones para la alerta {IdAlerta}.", guardada.IdAlerta);
                }
            }
        }

        return guardada;
    }

    /// <summary>
    /// S30 C4: stores the hourly series of the reading (one row per hour). A failure is logged and never fails the poll:
    /// the alert was already stored and evaluated.
    /// </summary>
    private async Task GuardarSerieAsync(LecturaOpenMeteo lectura)
    {
        if (lectura.Horas is not { Count: > 0 } horas) return;
        try
        {
            await serieHoraria.GuardarAsync(lectura.FechaPronostico, horas, CancellationToken.None);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "AlertaLluvia: no se pudo guardar la serie horaria de Open-Meteo; se guarda en el próximo sondeo.");
        }
    }

    /// <summary>S30 C4: the stored last 6 h and next 12 h with the hourly threshold (null when not calibrated with a one-hour window).</summary>
    public async Task<PronosticoLluvia> PronosticoAsync(CancellationToken cancellationToken)
    {
        var ahora = time.GetUtcNow();
        var (desde, hasta) = PronosticoLluvia.Ventana(ahora);
        var serie = await serieHoraria.ListarAsync(desde, hasta, cancellationToken);
        var umbrales = await repositorio.ListarUmbralesAsync(cancellationToken);
        return PronosticoLluvia.Construir(serie, umbrales, ahora);
    }

    internal static (string Nivel, decimal? Umbral, string? Fuente) EvaluarNivel(LecturaOpenMeteo lectura, IReadOnlyList<UmbralAlertaLluvia> umbrales)
    {
        var calibrados = umbrales.Where(u => u.Calibrado).OrderByDescending(u => u.Orden).ToList();
        if (calibrados.Count == 0)
            return (NivelesAlertaLluvia.SinUmbralCalibrado, null, null);

        var evaluada = Math.Max(lectura.LluviaObservadaMm, lectura.PrecipitacionMm);
        foreach (var u in calibrados)
            if (evaluada >= u.UmbralMm!.Value)
                return (u.Nivel, u.UmbralMm, u.Fuente);

        return (NivelesAlertaLluvia.Normal, null, null);
    }

    /// <summary>
    /// H3 resolution-9 cells affected by a rain alert: cells of high-susceptibility segments (<c>Alta</c> / <c>Muy alta</c>)
    /// expanded by <c>Notificaciones:AnillosH3</c>.
    /// </summary>
    public async Task<IReadOnlyList<long>> CeldasAfectadasAsync(CancellationToken cancellationToken)
    {
        if (grafos.Estado is not { } estado) return [];
        var filas = await susceptibilidad.ListarAsync(estado.Grafo.Archivo.IdInstantanea, cancellationToken);
        var celdasBase = new HashSet<ulong>();
        foreach (var f in filas)
        {
            if (!ClasesAltas.Contains(f.Clase)) continue;
            if (!estado.Grafo.Geometria.TryGetValue(f.IdTramo, out var coords) || coords.Length == 0) continue;
            var mid = coords[coords.Length / 2];
            if (h3.Cell(mid.LatE7 / 1e7, mid.LonE7 / 1e7, IncidenteOptions.CeldaH3Resolucion) is { } celda)
                celdasBase.Add(celda);
        }
        if (celdasBase.Count == 0) return [];
        var afectadas = new HashSet<long>();
        foreach (var c in celdasBase)
            foreach (var vecina in vecindad.Disk(c, notificacionOptions.AnillosH3))
                afectadas.Add(unchecked((long)vecina));
        return afectadas.ToList();
    }

    /// <summary>
    /// With an active rain alert: prioritized list of canals/drains (<c>RedDrenaje</c>) and open sumidero/canal incidents
    /// near high-susceptibility segments (<c>SusceptibilidadTramo</c>). Empty when no alert is active.
    /// </summary>
    public async Task<ResultadoPrioridades> PrioridadesAsync(CancellationToken cancellationToken)
    {
        var ahora = time.GetUtcNow();
        var ultima = await repositorio.ObtenerUltimaAsync(cancellationToken);
        if (ultima is null)
            return new(null, false, "Todavía no hay lecturas de Open-Meteo.", []);
        if (ultima.Nivel == NivelesAlertaLluvia.SinUmbralCalibrado)
            return new(ultima, false, "Sin umbral calibrado: configurá los umbrales con fuente antes de activar alertas.", []);
        if (!ultima.EstaActiva(ahora))
            return new(ultima, false, "No hay alerta de lluvia activa en este momento.", []);
        if (grafos.Estado is not { } estado)
            return new(ultima, true, "No hay grafo cargado para cruzar los tramos de alta susceptibilidad.", []);

        var filas = await susceptibilidad.ListarAsync(estado.Grafo.Archivo.IdInstantanea, cancellationToken);
        var tramosAltos = new List<(SusceptibilidadFila Fila, double Lat, double Lon)>();
        foreach (var f in filas)
        {
            if (!ClasesAltas.Contains(f.Clase)) continue;
            if (!estado.Grafo.Geometria.TryGetValue(f.IdTramo, out var coords) || coords.Length == 0) continue;
            var mid = coords[coords.Length / 2];
            tramosAltos.Add((f, mid.LatE7 / 1e7, mid.LonE7 / 1e7));
        }
        if (tramosAltos.Count == 0)
            return new(ultima, true, "No hay tramos de susceptibilidad Alta o Muy alta cargados para el grafo vigente.", []);

        var radio = options.RadioDrenajeMetros;
        var items = new List<ElementoPriorizado>();

        // 1. Canals / drains / ditches from dbo.RedDrenaje
        foreach (var d in await drenajes.ListarAsync(cancellationToken))
        {
            var cercano = TramoMasCercano(d.Lat, d.Lon, tramosAltos, radio);
            if (cercano is not { } c) continue;
            items.Add(new ElementoPriorizado(
                "RedDrenaje",
                d.IdDrenaje.ToString(CultureInfo.InvariantCulture),
                d.Tipo,
                string.IsNullOrWhiteSpace(d.Nombre) ? $"{d.Tipo} #{d.IdDrenaje}" : d.Nombre,
                d.Lat,
                d.Lon,
                c.Fila.IdTramo,
                c.Fila.Indice,
                c.Fila.Clase,
                Math.Round(c.DistanciaM, 1),
                PrioridadSugerida(ultima.Nivel, c.Fila.Clase)));
        }

        // 2. Open sumidero_tapado / canal_desbordado incidents (drainage only, whatever their crew-order switch says)
        var tipos = await incidentes.ListarTiposAsync(cancellationToken);
        var tiposDrenaje = tipos.Where(t => CodigosTiposDrenaje.Contains(t.Codigo)).ToDictionary(t => t.IdTipo);
        if (tiposDrenaje.Count > 0)
        {
            var abiertos = await incidentes.ListarPublicosAsync(null, tiposDrenaje.Keys.ToList(), ahora, 500, cancellationToken);
            foreach (var inc in abiertos)
            {
                var cercano = TramoMasCercano(inc.Lat, inc.Lon, tramosAltos, radio);
                if (cercano is not { } c) continue;
                var tipo = tiposDrenaje[inc.IdTipo];
                items.Add(new ElementoPriorizado(
                    "Incidente",
                    inc.IdIncidente.ToString(),
                    tipo.Nombre,
                    string.IsNullOrWhiteSpace(inc.Descripcion) ? $"{tipo.Nombre} ({inc.CodigoSeguimiento})" : inc.Descripcion,
                    inc.Lat,
                    inc.Lon,
                    c.Fila.IdTramo,
                    c.Fila.Indice,
                    c.Fila.Clase,
                    Math.Round(c.DistanciaM, 1),
                    PrioridadSugerida(ultima.Nivel, c.Fila.Clase)));
            }
        }

        var ordenados = items
            .OrderByDescending(i => i.SusceptibilidadIndice)
            .ThenBy(i => i.DistanciaM)
            .ThenBy(i => i.IdElemento, StringComparer.Ordinal)
            .ToList();
        return new(ultima, true, $"Alerta {ultima.Nivel} activa: {ordenados.Count} elementos priorizados cerca de tramos de alta susceptibilidad.", ordenados);
    }

    /// <summary>Creates a preventive crew order during an active rain alert by delegating to <see cref="CuadrillaService.CrearPreventivaAsync"/>.</summary>
    public async Task<ResultadoOrden> CrearOrdenPreventivaAsync(Guid idCuenta, string prioridad, string? idElemento, string? tipoElemento, string? nombreElemento, string? indicaciones, Guid idValidador, CancellationToken cancellationToken)
    {
        var ultima = await repositorio.ObtenerUltimaAsync(cancellationToken);
        if (ultima is null || !ultima.EstaActiva(time.GetUtcNow()))
            return ResultadoOrden.Falla(409, "No hay una alerta de lluvia activa para crear órdenes preventivas.");

        var partes = new List<string> { $"Preventiva (alerta {ultima.Nivel})" };
        if (!string.IsNullOrWhiteSpace(tipoElemento) || !string.IsNullOrWhiteSpace(nombreElemento))
            partes.Add(string.Join(" ", new[] { tipoElemento?.Trim(), nombreElemento?.Trim() }.Where(s => !string.IsNullOrEmpty(s))));
        if (!string.IsNullOrWhiteSpace(idElemento))
            partes.Add($"ref:{idElemento.Trim()}");
        if (!string.IsNullOrWhiteSpace(indicaciones))
            partes.Add(indicaciones.Trim());

        var texto = string.Join(" — ", partes);
        if (texto.Length > CuadrillaOptions.MaxIndicaciones) texto = texto[..CuadrillaOptions.MaxIndicaciones];

        return await cuadrillas.CrearPreventivaAsync(idCuenta, prioridad, texto, idValidador, cancellationToken);
    }

    private static (SusceptibilidadFila Fila, double DistanciaM)? TramoMasCercano(double lat, double lon, IReadOnlyList<(SusceptibilidadFila Fila, double Lat, double Lon)> tramos, double radioM)
    {
        (SusceptibilidadFila Fila, double DistanciaM)? mejor = null;
        foreach (var t in tramos)
        {
            var dist = IncidenteService.DistanciaM(lat, lon, t.Lat, t.Lon);
            if (dist > radioM) continue;
            if (mejor is null || t.Fila.Indice > mejor.Value.Fila.Indice || (t.Fila.Indice == mejor.Value.Fila.Indice && dist < mejor.Value.DistanciaM))
                mejor = (t.Fila, dist);
        }
        return mejor;
    }

    private static string PrioridadSugerida(string nivelAlerta, string claseSusceptibilidad) =>
        nivelAlerta == NivelesAlertaLluvia.Roja || string.Equals(claseSusceptibilidad, "Muy alta", StringComparison.OrdinalIgnoreCase)
            ? PrioridadesOrden.Alta
            : nivelAlerta == NivelesAlertaLluvia.Naranja
                ? PrioridadesOrden.Media
                : PrioridadesOrden.Baja;
}

/// <summary>Scheduled Open-Meteo polling job (<c>AlertaLluvia__IntervaloSondeoSegundos</c>; 0 disables).</summary>
internal sealed class AlertaLluviaHostedService(AlertaLluviaService servicio, AlertaLluviaOptions options, ILogger<AlertaLluviaHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (options.IntervaloSondeoSegundos <= 0) return;
        var intervalo = TimeSpan.FromSeconds(options.IntervaloSondeoSegundos);
        using var timer = new PeriodicTimer(intervalo);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await servicio.SondearAsync(stoppingToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                {
                    logger.LogError(exception, "AlertaLluvia: falló el sondeo programado de Open-Meteo.");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}

/// <summary>
/// Deletes the hours of <c>dbo.LluviaHoraria</c> older than <c>AlertaLluvia__RetencionHorariaDias</c> every hour; runs even
/// when the scheduled poll is disabled. The first pass runs one hour after start.
/// </summary>
internal sealed class RetencionLluviaHorariaHostedService(RetencionLluviaHoraria retencion, ILogger<RetencionLluviaHorariaHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(AlertaLluviaOptions.IntervaloPurgaHoraria);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    var borradas = await retencion.PurgarAsync(stoppingToken);
                    if (borradas > 0) logger.LogInformation("AlertaLluvia: {Cantidad} horas de lluvia vencidas borradas.", borradas);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    logger.LogError(exception, "AlertaLluvia: falló el borrado de horas de lluvia vencidas; se reintenta en la próxima pasada.");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}

/// <summary>JSON shapes of the rain alert module (D8, D23, D35, P9).</summary>
public static class AlertaDtos
{
    public static object Publica(AlertaLluvia? alerta, AlertaLluviaOptions options, DateTimeOffset ahora)
    {
        if (alerta is null)
        {
            return new
            {
                nivel = "SinDatos",
                alertaActiva = false,
                aplicaA = CategoriasIncidente.AguaDrenaje,
                mensaje = "Todavía no hay lecturas de precipitación disponibles.",
                lluviaObservadaMm = (decimal?)null,
                precipitacionMm = (decimal?)null,
                precipitacionMaxHorariaMm = (decimal?)null,
                umbralMm = (decimal?)null,
                fuenteUmbral = (string?)null,
                fuente = AlertaLluviaOptions.FuenteOpenMeteo,
                fechaPronostico = (DateTimeOffset?)null,
                vigenteDesde = (DateTimeOffset?)null,
                vigenteHasta = (DateTimeOffset?)null,
                desactualizado = true,
                atribucion = AlertaLluviaOptions.AtribucionOpenMeteo
            };
        }

        var desactualizado = ahora - alerta.FechaPronostico > TimeSpan.FromHours(options.DesactualizadoHoras);
        var activa = alerta.EstaActiva(ahora);
        var mensaje = alerta.Nivel switch
        {
            NivelesAlertaLluvia.SinUmbralCalibrado => "Sin umbral calibrado: los umbrales de lluvia todavía no fueron calibrados con eventos históricos.",
            NivelesAlertaLluvia.Normal => "Sin alerta de lluvia activa para anegamientos.",
            _ when !activa => "La última alerta de lluvia ya venció.",
            _ => $"Alerta {alerta.Nivel} por lluvia para zonas anegables (Agua y drenaje)."
        };

        return new
        {
            idAlerta = alerta.IdAlerta,
            nivel = alerta.Nivel,
            alertaActiva = activa,
            aplicaA = CategoriasIncidente.AguaDrenaje,
            mensaje,
            lluviaObservadaMm = alerta.LluviaObservadaMm,
            precipitacionMm = alerta.PrecipitacionMm,
            precipitacionMaxHorariaMm = alerta.PrecipitacionMaxHorariaMm,
            umbralMm = alerta.Umbral,
            fuenteUmbral = alerta.FuenteUmbral,
            fuente = alerta.Fuente,
            fechaPronostico = alerta.FechaPronostico,
            vigenteDesde = alerta.VigenteDesde,
            vigenteHasta = alerta.VigenteHasta,
            desactualizado,
            atribucion = AlertaLluviaOptions.AtribucionOpenMeteo
        };
    }

    public static object Umbral(UmbralAlertaLluvia u) => new
    {
        nivel = u.Nivel,
        orden = u.Orden,
        umbralMm = u.UmbralMm,
        ventanaHoras = u.VentanaHoras,
        fuente = u.Fuente,
        fechaCalibracion = u.FechaCalibracion?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        fechaActualizacion = u.FechaActualizacion,
        calibrado = u.Calibrado
    };
}
