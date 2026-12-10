using System.Security.Cryptography;
using AlertaCore;

namespace VisorDatosSig.Api;

public enum ResultadoAccion
{
    Ok,
    NoEncontrado,
    /// <summary>Illegal transition or a state changed concurrently (409).</summary>
    Conflicto,
    /// <summary>Invalid input (400).</summary>
    Invalido,
    /// <summary>No road graph is loaded and the action needs one (503).</summary>
    SinGrafo
}

public sealed record ResultadoIncidente(ResultadoAccion Estado, string? Mensaje, Incidente? Incidente, IReadOnlyList<RestriccionTramo> Restricciones)
{
    public static ResultadoIncidente Falla(ResultadoAccion estado, string mensaje) => new(estado, mensaje, null, []);
    public static ResultadoIncidente Bien(Incidente incidente, IReadOnlyList<RestriccionTramo>? restricciones = null) => new(ResultadoAccion.Ok, null, incidente, restricciones ?? []);
}

/// <summary>
/// What a validator confirms (D31, D39): type, one duration (or none = the type default), optionally the segments and
/// (S30 C1) the restriction (<c>Bloqueo</c> or <c>Penalizacion</c>; null = the type decides, as before).
/// </summary>
public sealed record SolicitudValidacion(int? IdTipo, double? VigenciaHoras, DateTimeOffset? VigenteHasta, bool HastaResolver, IReadOnlyList<long>? Tramos, string? TipoRestriccion = null);

public enum ResultadoReporte
{
    Creado,
    /// <summary>A retry with the same <c>Idempotency-Key</c> and payload: the original incident, nothing created.</summary>
    Repetido,
    /// <summary>The key was already used by the account with another payload (422).</summary>
    ClaveConOtroReporte
}

/// <summary>Outcome of <see cref="IncidenteService.ReportarAsync"/>. <see cref="Incidente"/> is null only for <see cref="ResultadoReporte.ClaveConOtroReporte"/>.</summary>
public sealed record Reporte(ResultadoReporte Resultado, Incidente? Incidente, SugerenciaFusion? Sugerencia);

/// <summary>A pending incident that looks like the same report (same type, close in space and time). Never merged automatically.</summary>
public sealed record SugerenciaFusion(Guid Id, string CodigoSeguimiento, double DistanciaM, DateTimeOffset FechaReporte);

/// <summary>
/// Incident rules (plan Etapa 5; PT-18, PT-20, PT-41, PT-42, PT-51): reports, the explicit state machine
/// (<see cref="MaquinaEstadosIncidente"/>), restrictions through <see cref="RestriccionService"/> only for types whose
/// <c>RestriccionRuteo</c> is not Ninguna (D29, D39, V22), derivation without email (D27, D28), evidence renewal (V24),
/// expiry (V4) and real-time events.
/// </summary>
public sealed class IncidenteService(
    IIncidenteRepository repositorio,
    IncidenteFotoStore fotos,
    RestriccionService restricciones,
    GrafoVigenteService grafos,
    IH3Indexer h3,
    IOperacionEventos eventos,
    IncidenteOptions options,
    TimeProvider time,
    AuthAuditService audit,
    ILogger<IncidenteService> logger,
    IEnumerable<IIncidenteObservador> observadores)
{
    public const double MaxVigenciaHoras = 8760;
    internal const string Concurrente = "El incidente cambió mientras lo revisabas. Actualizá la bandeja y volvé a intentar.";
    private const string Alfabeto = "0123456789ABCDEFGHJKMNPQRSTVWXYZ"; // Crockford base 32 (no I, L, O, U)

    public async Task<IReadOnlyDictionary<int, TipoIncidente>> TiposAsync(CancellationToken cancellationToken) =>
        (await repositorio.ListarTiposAsync(cancellationToken)).ToDictionary(t => t.IdTipo);

    public async Task<IReadOnlyDictionary<int, EntidadResponsable>> EntidadesAsync(CancellationToken cancellationToken) =>
        (await repositorio.ListarEntidadesAsync(cancellationToken)).ToDictionary(e => e.IdEntidad);

    /// <summary><c>AC-XXXXX-XXXXX</c>: 50 random bits in Crockford base 32, easy to read aloud.</summary>
    public static string NuevoCodigo()
    {
        Span<char> c = stackalloc char[10];
        for (var i = 0; i < c.Length; i++) c[i] = Alfabeto[RandomNumberGenerator.GetInt32(Alfabeto.Length)];
        return $"AC-{c[..5]}-{c[5..]}";
    }

    // ---- Reporte ----

    /// <summary>
    /// Stores a new pending report. With <paramref name="idempotencia"/>, a retry of the same account, key and payload within
    /// <c>Incidentes:IdempotenciaDias</c> returns the original incident (<see cref="ResultadoReporte.Repetido"/>) without
    /// storing, auditing or announcing anything; the same key with another payload gives <see cref="ResultadoReporte.ClaveConOtroReporte"/>.
    /// </summary>
    public async Task<Reporte> ReportarAsync(Guid idCuenta, TipoIncidente tipo, double lat, double lon, string? descripcion, SanitizedEvidenceImage? foto, CancellationToken cancellationToken, ClaveIdempotencia? idempotencia = null)
    {
        var ahora = time.GetUtcNow();
        var desde = ahora.AddDays(-options.IdempotenciaDias);
        if (idempotencia is not null && await repositorio.BuscarIdempotenciaAsync(idCuenta, idempotencia.Clave, desde, cancellationToken) is { } previo)
            return await RepetidoAsync(previo, idempotencia, cancellationToken);
        var id = Guid.NewGuid();
        var celda = h3.Cell(lat, lon, IncidenteOptions.CeldaH3Resolucion);
        string? clave = null;
        if (foto is not null) clave = await fotos.GuardarAsync(id, foto, cancellationToken);
        var incidente = new Incidente(id, NuevoCodigo(), tipo.IdTipo, EstadosIncidente.Pendiente, lat, lon, celda is { } c ? unchecked((long)c) : null,
            descripcion, clave, null, OrigenesIncidente.Ciudadano, idCuenta, null, ahora);
        try
        {
            if (idempotencia is null) await repositorio.InsertarAsync(incidente, cancellationToken);
            else if (await repositorio.InsertarConIdempotenciaAsync(incidente, new RegistroIdempotencia(idCuenta, idempotencia.Clave, idempotencia.Hash, id, ahora), desde, cancellationToken) is { } ganador)
            {
                // A simultaneous request with the same key stored its incident first.
                if (clave is not null) await fotos.BorrarEnSilencioAsync(clave);
                return await RepetidoAsync(ganador, idempotencia, cancellationToken);
            }
        }
        catch
        {
            if (clave is not null) await fotos.BorrarEnSilencioAsync(clave);
            throw;
        }

        var sugerencia = await SugerirFusionAsync(incidente, cancellationToken);
        audit.Record("AlertaIncidenteReportado", login: "cuenta:" + idCuenta, reason: $"incidente:{id};tipo:{tipo.IdTipo}");
        await eventos.PublicarAsync(EventosOperacion.IncidenteReportado, new
        {
            incidente = IncidenteDtos.Equipo(incidente, tipo, null),
            sugerenciaFusion = sugerencia
        }, EventosOperacion.Revisores, cancellationToken);
        await ObservarAsync(o => o.ReportadoAsync(incidente, tipo, cancellationToken));
        return new Reporte(ResultadoReporte.Creado, incidente, sugerencia);
    }

    private async Task<Reporte> RepetidoAsync(RegistroIdempotencia previo, ClaveIdempotencia idempotencia, CancellationToken cancellationToken)
    {
        if (!string.Equals(previo.Hash, idempotencia.Hash, StringComparison.OrdinalIgnoreCase)) return new Reporte(ResultadoReporte.ClaveConOtroReporte, null, null);
        var original = await repositorio.ObtenerAsync(previo.IdIncidente, cancellationToken)
            ?? throw new InvalidOperationException($"La clave de idempotencia apunta a un incidente que no existe ({previo.IdIncidente}).");
        return new Reporte(ResultadoReporte.Repetido, original, null);
    }

    /// <summary>Deletes the idempotency keys older than <c>Incidentes:IdempotenciaDias</c> (run by the expiry job).</summary>
    public Task<int> BorrarIdempotenciaVencidaAsync(CancellationToken cancellationToken = default) =>
        repositorio.BorrarIdempotenciaVencidaAsync(time.GetUtcNow().AddDays(-options.IdempotenciaDias), cancellationToken);

    /// <summary>Runs the <see cref="IIncidenteObservador"/> hook; a failing observer is logged and never fails the caller.</summary>
    private async Task ObservarAsync(Func<IIncidenteObservador, Task> llamada)
    {
        foreach (var observador in observadores)
        {
            try
            {
                await llamada(observador);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(exception, "AlertaIncidentes: falló el observador {Observador}.", observador.GetType().Name);
            }
        }
    }

    /// <summary>The closest pending incident of the same type within <c>Incidentes:FusionDistanciaMetros</c> reported in the last <c>Incidentes:FusionVentanaMinutos</c>.</summary>
    public async Task<SugerenciaFusion?> SugerirFusionAsync(Incidente incidente, CancellationToken cancellationToken)
    {
        var candidatos = await repositorio.ListarPendientesAsync(incidente.IdTipo, incidente.FechaReporte - options.FusionVentana, cancellationToken);
        // Same rule as GET /api/incidentes/duplicados (ReglaDuplicados), with the configured distance and window.
        return candidatos
            .Select(c => ReglaDuplicados.EsPar(incidente, c, options.FusionDistanciaMetros, options.FusionVentana, out var distancia)
                ? new SugerenciaFusion(c.IdIncidente, c.CodigoSeguimiento, distancia, c.FechaReporte)
                : null)
            .OfType<SugerenciaFusion>()
            .OrderBy(s => s.DistanciaM)
            .FirstOrDefault();
    }

    // ---- Tramos ----

    /// <summary>
    /// Segments a validation would restrict: for a Bloqueo the segment the point snaps to (current graph,
    /// <c>Incidentes:MaxAjusteMetros</c>); for a Penalizacion every segment within <c>RadioPenalizacionM</c> (D39,
    /// measured in UTM 20S). Empty for Ninguna, without a graph, or when nothing is close.
    /// </summary>
    public IReadOnlyList<long> TramosSugeridos(Incidente incidente, TipoIncidente tipo)
    {
        if (grafos.Estado is not { } estado) return [];
        return tipo.RestriccionRuteo switch
        {
            RestriccionesRuteo.Bloqueo => Ajustar(estado.Grafo, incidente.Lat, incidente.Lon),
            RestriccionesRuteo.Penalizacion when tipo.RadioPenalizacionM is { } radio => DentroDelRadio(estado.Grafo, incidente.Lat, incidente.Lon, radio),
            _ => []
        };
    }

    /// <summary>
    /// Segments for a restriction the validator chose (S30 C1): a Penalizacion of a type with a radius covers the radius;
    /// any other choice takes the segment the point snaps to (and its twin carriageway), like a Bloqueo.
    /// </summary>
    private IReadOnlyList<long> TramosElegidos(Incidente incidente, TipoIncidente tipo, string restriccion)
    {
        if (grafos.Estado is not { } estado) return [];
        return restriccion == RestriccionesRuteo.Penalizacion && tipo.RadioPenalizacionM is { } radio
            ? DentroDelRadio(estado.Grafo, incidente.Lat, incidente.Lon, radio)
            : Ajustar(estado.Grafo, incidente.Lat, incidente.Lon);
    }

    private static readonly double Cos20 = Math.Cos(20.0 * Math.PI / 180.0);
    private const double RadioCalzadaGemelaM = 25.0;
    private const double RadioInmediatoBloqueoM = 10.0;

    private IReadOnlyList<long> Ajustar(GrafoCargado grafo, double lat, double lon)
    {
        var maxCm = (uint)Math.Clamp(Math.Round(options.MaxAjusteMetros * 100), 0, uint.MaxValue);
        var snap = grafo.Grafo.Snap(new Coord((int)Math.Round(lat * 1e7), (int)Math.Round(lon * 1e7)), maxCm);
        if (snap is not { Status: SnapStatus.Ok, Snap: { } s }) return [];
        var gemelas = ConCalzadasGemelas(grafo.Geometria, s.SegmentId, lat, lon, RadioCalzadaGemelaM);
        var inmediatos = DentroDelRadio(grafo, lat, lon, RadioInmediatoBloqueoM);
        if (inmediatos.Count == 0) return gemelas;
        return gemelas.Concat(inmediatos).Distinct().Order().ToList();
    }

    /// <summary>
    /// Returns <paramref name="principal"/> plus any parallel twin carriageway within <paramref name="maxDistanciaM"/>
    /// (divided avenues modeled as two separate OSM ways: parallel within 20° and not sharing an endpoint with
    /// <paramref name="principal"/>).
    /// </summary>
    internal static IReadOnlyList<long> ConCalzadasGemelas(
        IReadOnlyDictionary<long, Coord[]> geometria,
        long principal,
        double lat,
        double lon,
        double maxDistanciaM = RadioCalzadaGemelaM)
    {
        var result = new List<long> { principal };
        if (!geometria.TryGetValue(principal, out var baseCoords) || baseCoords.Length < 2) return result;
        var basePuntos = baseCoords.Select(Utm20S.Proyectar).ToArray();
        var baseDir = (X: basePuntos[^1].X - basePuntos[0].X, Y: basePuntos[^1].Y - basePuntos[0].Y);
        var baseLen = Math.Sqrt(baseDir.X * baseDir.X + baseDir.Y * baseDir.Y);
        if (baseLen <= 0) return result;

        var p = Utm20S.Proyectar(lat, lon);
        var dLat = maxDistanciaM / 110_000.0 * 1.2;
        var dLon = maxDistanciaM / (111_320.0 * Math.Max(0.1, Math.Cos(lat * Math.PI / 180))) * 1.2;
        var baseStart = baseCoords[0];
        var baseEnd = baseCoords[^1];

        foreach (var (idTramo, coords) in geometria)
        {
            if (idTramo == principal || coords.Length < 2) continue;
            // Exclude consecutive continuations or branches meeting at the same node.
            if (coords[0].Equals(baseStart) || coords[0].Equals(baseEnd) || coords[^1].Equals(baseStart) || coords[^1].Equals(baseEnd))
                continue;

            double minLat = double.MaxValue, maxLat = double.MinValue, minLon = double.MaxValue, maxLon = double.MinValue;
            foreach (var c in coords)
            {
                minLat = Math.Min(minLat, c.LatE7 / 1e7); maxLat = Math.Max(maxLat, c.LatE7 / 1e7);
                minLon = Math.Min(minLon, c.LonE7 / 1e7); maxLon = Math.Max(maxLon, c.LonE7 / 1e7);
            }
            if (lat < minLat - dLat || lat > maxLat + dLat || lon < minLon - dLon || lon > maxLon + dLon) continue;

            var puntos = coords.Select(Utm20S.Proyectar).ToArray();
            var dir = (X: puntos[^1].X - puntos[0].X, Y: puntos[^1].Y - puntos[0].Y);
            var len = Math.Sqrt(dir.X * dir.X + dir.Y * dir.Y);
            if (len <= 0) continue;
            var cos = Math.Abs(dir.X * baseDir.X + dir.Y * baseDir.Y) / (len * baseLen);
            if (cos < Cos20) continue;

            var minima = double.MaxValue;
            for (var i = 0; i + 1 < puntos.Length; i++) minima = Math.Min(minima, DistanciaASegmento(p, puntos[i], puntos[i + 1]));
            if (minima <= maxDistanciaM) result.Add(idTramo);
        }

        result.Sort();
        return result;
    }

    internal static IReadOnlyList<long> DentroDelRadio(GrafoCargado grafo, double lat, double lon, double radioM)
    {
        var p = Utm20S.Proyectar(lat, lon);
        // Cheap prefilter in degrees (10 % margin) before projecting each vertex.
        var dLat = radioM / 110_000.0 * 1.1;
        var dLon = radioM / (111_320.0 * Math.Max(0.1, Math.Cos(lat * Math.PI / 180))) * 1.1;
        var result = new List<long>();
        foreach (var (idTramo, coords) in grafo.Geometria)
        {
            double minLat = double.MaxValue, maxLat = double.MinValue, minLon = double.MaxValue, maxLon = double.MinValue;
            foreach (var c in coords)
            {
                minLat = Math.Min(minLat, c.LatE7 / 1e7); maxLat = Math.Max(maxLat, c.LatE7 / 1e7);
                minLon = Math.Min(minLon, c.LonE7 / 1e7); maxLon = Math.Max(maxLon, c.LonE7 / 1e7);
            }
            if (lat < minLat - dLat || lat > maxLat + dLat || lon < minLon - dLon || lon > maxLon + dLon) continue;
            var puntos = coords.Select(Utm20S.Proyectar).ToArray();
            var minima = double.MaxValue;
            for (var i = 0; i + 1 < puntos.Length; i++) minima = Math.Min(minima, DistanciaASegmento(p, puntos[i], puntos[i + 1]));
            if (puntos.Length == 1) minima = Math.Sqrt(Math.Pow(p.X - puntos[0].X, 2) + Math.Pow(p.Y - puntos[0].Y, 2));
            if (minima <= radioM) result.Add(idTramo);
        }
        result.Sort();
        return result;
    }

    /// <summary>The segment of <paramref name="ids"/> closest to the point (UTM 20S); ties go to the lower id. Null when none has geometry.</summary>
    internal static long? TramoMasCercano(IReadOnlyDictionary<long, Coord[]> geometria, IEnumerable<long> ids, double lat, double lon)
    {
        var p = Utm20S.Proyectar(lat, lon);
        long? mejor = null;
        var minima = double.MaxValue;
        foreach (var id in ids.Order())
        {
            if (!geometria.TryGetValue(id, out var coords) || coords.Length == 0) continue;
            var puntos = coords.Select(Utm20S.Proyectar).ToArray();
            var distancia = puntos.Length == 1
                ? Math.Sqrt(Math.Pow(p.X - puntos[0].X, 2) + Math.Pow(p.Y - puntos[0].Y, 2))
                : Enumerable.Range(0, puntos.Length - 1).Min(i => DistanciaASegmento(p, puntos[i], puntos[i + 1]));
            if (distancia < minima) (minima, mejor) = (distancia, id);
        }
        return mejor;
    }

    private static double DistanciaASegmento((double X, double Y) p, (double X, double Y) a, (double X, double Y) b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        var largo2 = dx * dx + dy * dy;
        var t = largo2 == 0 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / largo2, 0, 1);
        double x = a.X + t * dx - p.X, y = a.Y + t * dy - p.Y;
        return Math.Sqrt(x * x + y * y);
    }

    /// <summary>Great-circle distance in meters (spherical Earth, R = 6 371 008.8 m); enough to compare nearby reports.</summary>
    public static double DistanciaM(double lat1, double lon1, double lat2, double lon2)
    {
        const double R = 6_371_008.8;
        double ToRad(double d) => d * Math.PI / 180;
        var dLat = ToRad(lat2 - lat1);
        var dLon = ToRad(lon2 - lon1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) + Math.Cos(ToRad(lat1)) * Math.Cos(ToRad(lat2)) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * R * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }

    // ---- Transiciones ----

    private static ResultadoIncidente Ilegal(AccionIncidente accion, string estado) =>
        ResultadoIncidente.Falla(ResultadoAccion.Conflicto, $"No se puede {MaquinaEstadosIncidente.Verbo(accion)} un incidente en estado {estado}.");

    private static readonly ResultadoIncidente NoExiste = ResultadoIncidente.Falla(ResultadoAccion.NoEncontrado, "El incidente no existe.");

    public async Task<ResultadoIncidente> ValidarAsync(Guid id, Guid idValidador, SolicitudValidacion solicitud, CancellationToken cancellationToken)
    {
        var incidente = await repositorio.ObtenerAsync(id, cancellationToken);
        if (incidente is null) return NoExiste;
        var destino = MaquinaEstadosIncidente.Destino(incidente.Estado, AccionIncidente.Validar);
        if (destino is null) return Ilegal(AccionIncidente.Validar, incidente.Estado);
        var tipos = await TiposAsync(cancellationToken);
        if (!tipos.TryGetValue(solicitud.IdTipo ?? incidente.IdTipo, out var tipo))
            return ResultadoIncidente.Falla(ResultadoAccion.Invalido, "Elegí un tipo de incidente del catálogo.");

        string? elegida = null;
        if (solicitud.TipoRestriccion is not null && (elegida = ReglaRestriccion.Normalizar(solicitud.TipoRestriccion)) is null)
            return ResultadoIncidente.Falla(ResultadoAccion.Invalido, "tipoRestriccion debe ser Bloqueo o Penalizacion.");

        var ahora = time.GetUtcNow();
        var indicadas = (solicitud.VigenciaHoras is null ? 0 : 1) + (solicitud.VigenteHasta is null ? 0 : 1) + (solicitud.HastaResolver ? 1 : 0);
        if (indicadas > 1) return ResultadoIncidente.Falla(ResultadoAccion.Invalido, "Indicá una sola vigencia: vigenciaHoras, vigenteHasta o hastaResolver.");
        DateTimeOffset? vigenteHasta;
        if (solicitud.HastaResolver)
        {
            if (!tipo.VigenciaHastaResolver)
                return ResultadoIncidente.Falla(ResultadoAccion.Invalido, $"El tipo {tipo.Nombre} no admite vigencia hasta resolver: indicá la vigencia en horas.");
            vigenteHasta = null;
        }
        else if (solicitud.VigenteHasta is { } hasta)
        {
            if (hasta <= ahora) return ResultadoIncidente.Falla(ResultadoAccion.Invalido, "La vigencia debe terminar en el futuro.");
            if (hasta > ahora.AddHours(MaxVigenciaHoras)) return ResultadoIncidente.Falla(ResultadoAccion.Invalido, "La vigencia debe ser de más de 0 horas y hasta 8760 horas (un año).");
            vigenteHasta = hasta;
        }
        else if (solicitud.VigenciaHoras is { } horas)
        {
            if (!double.IsFinite(horas) || horas <= 0 || horas > MaxVigenciaHoras)
                return ResultadoIncidente.Falla(ResultadoAccion.Invalido, "La vigencia debe ser de más de 0 horas y hasta 8760 horas (un año).");
            vigenteHasta = ahora.AddSeconds(Math.Round(horas * 3600));
        }
        else vigenteHasta = ahora.AddHours(tipo.VigenciaPorDefectoHoras);

        // Restrictions only for types that block or penalize (D29, D39, V22), or the one the validator chose (S30 C1).
        var creadas = new List<RestriccionTramo>();
        var efecto = elegida ?? tipo.RestriccionRuteo;
        if (efecto != RestriccionesRuteo.Ninguna)
        {
            if (grafos.Estado is null) return ResultadoIncidente.Falla(ResultadoAccion.SinGrafo, RuteoEndpoints.SinGrafo);
            var penaliza = efecto == RestriccionesRuteo.Penalizacion;
            if (elegida is null && penaliza && (tipo.FactorPenalizacion is null || (solicitud.Tramos is null && tipo.RadioPenalizacionM is null)))
                return ResultadoIncidente.Falla(ResultadoAccion.Conflicto, $"El tipo {tipo.Nombre} todavía no tiene factor y radio de penalización. Pedile a una persona administradora que los configure.");
            // Without a choice the type's factor (checked above); a chosen Penalizacion uses the type's factor or ×3.
            uint? factor = !penaliza ? null : elegida is null ? (uint)tipo.FactorPenalizacion!.Value : ReglaRestriccion.Factor(tipo);
            var tramos = (solicitud.Tramos ?? (elegida is null ? TramosSugeridos(incidente, tipo) : TramosElegidos(incidente, tipo, elegida))).Distinct().ToList();
            if (tramos.Count == 0)
                return ResultadoIncidente.Falla(ResultadoAccion.Invalido, "No hay ningún tramo de la red cerca del incidente: indicá los tramos a mano.");
            try
            {
                foreach (var tramo in tramos)
                    creadas.Add(await restricciones.AgregarAsync(new NuevaRestriccion(
                        tramo,
                        penaliza ? RestrictionKind.Penalizacion : RestrictionKind.Bloqueo,
                        factor,
                        ahora,
                        vigenteHasta,
                        id), cancellationToken));
            }
            catch (Exception exception) when (exception is ArgumentException or GrafoNoDisponibleException)
            {
                await DeshacerAsync(creadas, cancellationToken);
                return exception is GrafoNoDisponibleException
                    ? ResultadoIncidente.Falla(ResultadoAccion.SinGrafo, RuteoEndpoints.SinGrafo)
                    : ResultadoIncidente.Falla(ResultadoAccion.Invalido, ErroresPublicos.Detalle(exception, ErroresPublicos.SolicitudInvalida, logger));
            }
        }

        var validado = incidente with { Estado = destino, IdTipo = tipo.IdTipo, IdValidador = idValidador, FechaValidacion = ahora, VigenteHasta = vigenteHasta };
        if (!await repositorio.ActualizarAsync(validado, incidente.Estado, cancellationToken))
        {
            await DeshacerAsync(creadas, cancellationToken);
            return ResultadoIncidente.Falla(ResultadoAccion.Conflicto, Concurrente);
        }

        audit.Record("AlertaIncidenteValidado", login: "cuenta:" + idValidador, reason: $"incidente:{id};tipo:{tipo.IdTipo};restricciones:{creadas.Count}");
        await CambioDeEstadoAsync(incidente, validado, tipo, cancellationToken);
        await eventos.PublicarAsync(EventosOperacion.IncidenteValidado, new { incidente = IncidenteDtos.Equipo(validado, tipo, null) }, EventosOperacion.Equipo, cancellationToken);
        if (creadas.Count > 0) await RestriccionesActivadasAsync(id, creadas, cancellationToken);
        return ResultadoIncidente.Bien(validado, creadas);
    }

    private async Task DeshacerAsync(IReadOnlyList<RestriccionTramo> creadas, CancellationToken cancellationToken)
    {
        foreach (var r in creadas) await restricciones.ExpirarAsync(r.IdRestriccion, cancellationToken);
    }

    public async Task<ResultadoIncidente> DerivarAsync(Guid id, Guid idValidador, int? idEntidad, CancellationToken cancellationToken)
    {
        var incidente = await repositorio.ObtenerAsync(id, cancellationToken);
        if (incidente is null) return NoExiste;
        var destino = MaquinaEstadosIncidente.Destino(incidente.Estado, AccionIncidente.Derivar);
        if (destino is null) return Ilegal(AccionIncidente.Derivar, incidente.Estado);
        var entidades = await EntidadesAsync(cancellationToken);
        if (idEntidad is not { } idE || !entidades.TryGetValue(idE, out var entidad) || !entidad.Activa)
            return ResultadoIncidente.Falla(ResultadoAccion.Invalido, "La entidad no existe o no está activa.");

        // D28: only the label and the official channel; no email, no integration. Restrictions do not change.
        var derivado = incidente with { Estado = destino, IdEntidadDerivada = entidad.IdEntidad, FechaDerivacion = time.GetUtcNow() };
        if (!await repositorio.ActualizarAsync(derivado, incidente.Estado, cancellationToken)) return ResultadoIncidente.Falla(ResultadoAccion.Conflicto, Concurrente);
        audit.Record("AlertaIncidenteDerivado", login: "cuenta:" + idValidador, reason: $"incidente:{id};entidad:{entidad.IdEntidad}");
        await CambioDeEstadoAsync(incidente, derivado, (await TiposAsync(cancellationToken)).GetValueOrDefault(derivado.IdTipo), cancellationToken, entidad);
        return ResultadoIncidente.Bien(derivado);
    }

    public async Task<ResultadoIncidente> RechazarAsync(Guid id, Guid idValidador, string? motivo, CancellationToken cancellationToken)
    {
        var incidente = await repositorio.ObtenerAsync(id, cancellationToken);
        if (incidente is null) return NoExiste;
        var destino = MaquinaEstadosIncidente.Destino(incidente.Estado, AccionIncidente.Rechazar);
        if (destino is null) return Ilegal(AccionIncidente.Rechazar, incidente.Estado);
        var rechazado = incidente with { Estado = destino, IdValidador = idValidador, FechaCierre = time.GetUtcNow() };
        if (!await repositorio.ActualizarAsync(rechazado, incidente.Estado, cancellationToken)) return ResultadoIncidente.Falla(ResultadoAccion.Conflicto, Concurrente);
        audit.Record("AlertaIncidenteRechazado", login: "cuenta:" + idValidador, reason: $"incidente:{id};motivo:{Recortar(motivo)}");
        await CambioDeEstadoAsync(incidente, rechazado, (await TiposAsync(cancellationToken)).GetValueOrDefault(rechazado.IdTipo), cancellationToken);
        return ResultadoIncidente.Bien(rechazado);
    }

    private static string Recortar(string? texto) =>
        string.IsNullOrWhiteSpace(texto) ? "" : new string(texto.Trim().Take(200).Select(c => char.IsControl(c) || c == ';' ? ' ' : c).ToArray());

    /// <summary>
    /// Merges a pending report into another incident as evidence. If the target is Validado or Derivado its duration
    /// starts again from now with the type default (D27, V24) and its restrictions are renewed to the new end.
    /// </summary>
    public async Task<ResultadoIncidente> FusionarAsync(Guid id, Guid idValidador, Guid? idDestino, CancellationToken cancellationToken)
    {
        if (idDestino is not { } idD) return ResultadoIncidente.Falla(ResultadoAccion.Invalido, "Indicá el incidente con el que se fusiona (idIncidenteDestino).");
        if (idD == id) return ResultadoIncidente.Falla(ResultadoAccion.Invalido, "Un incidente no se puede fusionar consigo mismo.");
        var incidente = await repositorio.ObtenerAsync(id, cancellationToken);
        if (incidente is null) return NoExiste;
        var destino = MaquinaEstadosIncidente.Destino(incidente.Estado, AccionIncidente.Fusionar);
        if (destino is null) return Ilegal(AccionIncidente.Fusionar, incidente.Estado);
        var objetivo = await repositorio.ObtenerAsync(idD, cancellationToken);
        if (objetivo is null) return ResultadoIncidente.Falla(ResultadoAccion.Invalido, "El incidente con el que querés fusionar no existe.");
        var estadoObjetivo = MaquinaEstadosIncidente.Destino(objetivo.Estado, AccionIncidente.Evidencia);
        if (estadoObjetivo is null) return ResultadoIncidente.Falla(ResultadoAccion.Conflicto, $"No se puede fusionar con un incidente en estado {objetivo.Estado}.");

        var ahora = time.GetUtcNow();
        var fusionado = incidente with { Estado = destino, IdIncidenteFusion = idD, IdValidador = idValidador, FechaCierre = ahora };
        if (!await repositorio.ActualizarAsync(fusionado, incidente.Estado, cancellationToken)) return ResultadoIncidente.Falla(ResultadoAccion.Conflicto, Concurrente);

        var tipos = await TiposAsync(cancellationToken);
        var tipoObjetivo = tipos.GetValueOrDefault(objetivo.IdTipo);
        var renovado = objetivo with { UltimaEvidenciaEn = ahora };
        if (objetivo.Estado is EstadosIncidente.Validado or EstadosIncidente.Derivado && objetivo.VigenteHasta is { } hasta && tipoObjetivo is not null)
        {
            var nueva = ahora.AddHours(tipoObjetivo.VigenciaPorDefectoHoras);
            if (nueva > hasta) renovado = renovado with { VigenteHasta = nueva };
        }
        if (!await repositorio.ActualizarAsync(renovado, objetivo.Estado, cancellationToken))
            logger.LogWarning("AlertaIncidentes: el incidente {IdIncidente} cambió antes de sumar la evidencia de {IdFusionado}.", idD, id);
        else if (renovado.VigenteHasta != objetivo.VigenteHasta && renovado.VigenteHasta is { } nuevaHasta)
            await RenovarRestriccionesAsync(idD, nuevaHasta, cancellationToken);

        audit.Record("AlertaIncidenteFusionado", login: "cuenta:" + idValidador, reason: $"incidente:{id};destino:{idD}");
        await CambioDeEstadoAsync(incidente, fusionado, tipos.GetValueOrDefault(fusionado.IdTipo), cancellationToken);
        return ResultadoIncidente.Bien(fusionado);
    }

    private async Task RenovarRestriccionesAsync(Guid idIncidente, DateTimeOffset hasta, CancellationToken cancellationToken)
    {
        var estado = grafos.Estado;
        var activas = (await restricciones.ListarDeIncidenteAsync(idIncidente, cancellationToken))
            .Where(r => r.Activa && estado is not null && r.IdInstantanea == estado.Grafo.Archivo.IdInstantanea).ToList();
        if (activas.Count == 0) return;
        var ahora = time.GetUtcNow();
        var nuevas = new List<RestriccionTramo>();
        try
        {
            foreach (var r in activas)
                nuevas.Add(await restricciones.AgregarAsync(new NuevaRestriccion(r.IdTramo, r.Tipo, r.Factor, ahora, hasta, idIncidente), cancellationToken));
        }
        catch (Exception exception) when (exception is ArgumentException or GrafoNoDisponibleException)
        {
            logger.LogWarning(exception, "AlertaIncidentes: no se pudieron renovar las restricciones del incidente {IdIncidente}; siguen las anteriores.", idIncidente);
            await DeshacerAsync(nuevas, cancellationToken);
            return;
        }
        foreach (var r in activas) await restricciones.ExpirarAsync(r.IdRestriccion, cancellationToken);
        await RestriccionesActivadasAsync(idIncidente, nuevas, cancellationToken);
        await eventos.PublicarAsync(EventosOperacion.RestriccionLevantada, new { idIncidente, idsRestriccion = activas.Select(r => r.IdRestriccion) }, EventosOperacion.Equipo, cancellationToken);
    }

    public async Task<ResultadoIncidente> ResolverAsync(Guid id, Guid quien, CancellationToken cancellationToken)
    {
        var incidente = await repositorio.ObtenerAsync(id, cancellationToken);
        if (incidente is null) return NoExiste;
        return await CerrarAsync(incidente, AccionIncidente.Resolver, "cuenta:" + quien, cancellationToken);
    }

    /// <summary>
    /// After a crew execution Resuelto stored the transition (Resolver, <see cref="MaquinaEstadosIncidente"/>) and lifted the
    /// incident's restrictions in the same transaction (<see cref="ICuadrillaRepository.RegistrarEjecucionAsync"/>): refreshes
    /// the in-memory restrictions of the router, audits <c>AlertaIncidenteResuelto</c> and announces the change exactly like
    /// <see cref="ResolverAsync"/> (events and <see cref="IIncidenteObservador"/>).
    /// </summary>
    public async Task ResueltoPorCuadrillaAsync(Incidente antes, Incidente despues, IReadOnlyList<RestriccionTramo> levantadas, Guid idCuenta, Guid idOrden, CancellationToken cancellationToken)
    {
        if (levantadas.Count > 0)
        {
            try { await grafos.RefrescarRestriccionesAsync(cancellationToken); }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(exception, "AlertaIncidentes: no se pudieron refrescar las restricciones tras resolver {IdIncidente}; se refrescan en la próxima recarga.", despues.IdIncidente);
            }
        }
        audit.Record("AlertaIncidenteResuelto", login: "cuenta:" + idCuenta, reason: $"incidente:{despues.IdIncidente};restricciones:{levantadas.Count};orden:{idOrden}");
        await CambioDeEstadoAsync(antes, despues, (await TiposAsync(cancellationToken)).GetValueOrDefault(despues.IdTipo), cancellationToken);
        if (levantadas.Count > 0)
            await eventos.PublicarAsync(EventosOperacion.RestriccionLevantada, new { idIncidente = despues.IdIncidente, idsRestriccion = levantadas.Select(r => r.IdRestriccion) }, EventosOperacion.Equipo, cancellationToken);
    }

    /// <summary>Background job (V4): every Validado or Derivado incident whose VigenteHasta passed becomes Expirado and its restrictions are lifted.</summary>
    public async Task<int> ExpirarVencidosAsync(CancellationToken cancellationToken = default)
    {
        var expirados = 0;
        foreach (var incidente in await repositorio.ListarVencidosAsync(time.GetUtcNow(), cancellationToken))
        {
            try
            {
                if ((await CerrarAsync(incidente, AccionIncidente.Expirar, "sistema", cancellationToken)).Estado == ResultadoAccion.Ok) expirados++;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(exception, "AlertaIncidentes: no se pudo expirar el incidente {IdIncidente}; se reintenta en la próxima pasada.", incidente.IdIncidente);
            }
        }
        return expirados;
    }

    private async Task<ResultadoIncidente> CerrarAsync(Incidente incidente, AccionIncidente accion, string quien, CancellationToken cancellationToken)
    {
        var destino = MaquinaEstadosIncidente.Destino(incidente.Estado, accion);
        if (destino is null) return Ilegal(accion, incidente.Estado);
        var cerrado = incidente with { Estado = destino, FechaCierre = time.GetUtcNow() };
        if (!await repositorio.ActualizarAsync(cerrado, incidente.Estado, cancellationToken)) return ResultadoIncidente.Falla(ResultadoAccion.Conflicto, Concurrente);
        var levantadas = await restricciones.ExpirarDeIncidenteAsync(incidente.IdIncidente, cancellationToken);
        audit.Record(accion == AccionIncidente.Resolver ? "AlertaIncidenteResuelto" : "AlertaIncidenteExpirado", login: quien, reason: $"incidente:{incidente.IdIncidente};restricciones:{levantadas.Count}");
        await CambioDeEstadoAsync(incidente, cerrado, (await TiposAsync(cancellationToken)).GetValueOrDefault(cerrado.IdTipo), cancellationToken);
        if (levantadas.Count > 0)
            await eventos.PublicarAsync(EventosOperacion.RestriccionLevantada, new { idIncidente = incidente.IdIncidente, idsRestriccion = levantadas.Select(r => r.IdRestriccion) }, EventosOperacion.Equipo, cancellationToken);
        return ResultadoIncidente.Bien(cerrado, levantadas);
    }

    private async Task CambioDeEstadoAsync(Incidente antes, Incidente despues, TipoIncidente? tipo, CancellationToken cancellationToken, EntidadResponsable? entidad = null)
    {
        await eventos.PublicarAsync(EventosOperacion.IncidenteEstadoCambiado, new
        {
            id = despues.IdIncidente,
            codigoSeguimiento = despues.CodigoSeguimiento,
            estadoAnterior = antes.Estado,
            estado = despues.Estado,
            idTipo = despues.IdTipo,
            tipo = tipo?.Nombre,
            categoria = tipo?.Categoria,
            lat = despues.Lat,
            lon = despues.Lon,
            vigenteHasta = despues.VigenteHasta,
            idIncidenteFusion = despues.IdIncidenteFusion,
            derivadoA = entidad is null ? null : IncidenteDtos.Derivacion(entidad)
        }, EventosOperacion.Equipo, cancellationToken);
        await ObservarAsync(o => o.EstadoCambiadoAsync(antes, despues, tipo, cancellationToken));
    }

    private Task RestriccionesActivadasAsync(Guid idIncidente, IReadOnlyList<RestriccionTramo> creadas, CancellationToken cancellationToken) =>
        eventos.PublicarAsync(EventosOperacion.RestriccionActivada, new { idIncidente, restricciones = creadas.Select(IncidenteDtos.Restriccion) }, EventosOperacion.Equipo, cancellationToken);
}

/// <summary>JSON shapes shared by the endpoints and the hub events.</summary>
public static class IncidenteDtos
{
    public static string? FotoUrl(Incidente i) => i.TieneFoto ? $"/api/incidentes/{i.IdIncidente}/foto" : null;

    public static object Derivacion(EntidadResponsable e) => new
    {
        idEntidad = e.IdEntidad,
        nombre = e.Nombre,
        etiqueta = "Derivado a " + e.Nombre,
        canalOficialUrl = e.CanalOficialUrl,
        canalOficialTexto = e.CanalOficialTexto,
        verificado = e.Verificado
    };

    /// <summary>For the team: no account data (§14.1).</summary>
    public static object Equipo(Incidente i, TipoIncidente? tipo, EntidadResponsable? entidad) => new
    {
        id = i.IdIncidente,
        codigoSeguimiento = i.CodigoSeguimiento,
        idTipo = i.IdTipo,
        tipo = tipo?.Nombre,
        categoria = tipo?.Categoria,
        restriccionRuteo = tipo?.RestriccionRuteo,
        estado = i.Estado,
        lat = i.Lat,
        lon = i.Lon,
        descripcion = i.Descripcion,
        origen = i.Origen,
        tieneFoto = i.TieneFoto,
        fotoUrl = FotoUrl(i),
        fechaReporte = i.FechaReporte,
        fechaValidacion = i.FechaValidacion,
        vigenteHasta = i.VigenteHasta,
        derivadoA = entidad is null ? null : Derivacion(entidad),
        fechaDerivacion = i.FechaDerivacion,
        ultimaEvidenciaEn = i.UltimaEvidenciaEn,
        idIncidenteFusion = i.IdIncidenteFusion,
        fechaCierre = i.FechaCierre
    };

    /// <summary>For the reporting account (<c>GET /api/incidentes/mios</c>).</summary>
    public static object Propio(Incidente i, TipoIncidente? tipo, EntidadResponsable? entidad) => new
    {
        id = i.IdIncidente,
        codigoSeguimiento = i.CodigoSeguimiento,
        idTipo = i.IdTipo,
        tipo = tipo?.Nombre,
        categoria = tipo?.Categoria,
        estado = i.Estado,
        lat = i.Lat,
        lon = i.Lon,
        descripcion = i.Descripcion,
        tieneFoto = i.TieneFoto,
        fechaReporte = i.FechaReporte,
        vigenteHasta = i.VigenteHasta,
        derivadoA = entidad is null ? null : Derivacion(entidad)
    };

    /// <summary>For the public map (D24): a GeoJSON Feature without photo, account, description or tracking code.</summary>
    public static object Publico(Incidente i, TipoIncidente? tipo, EntidadResponsable? entidad) => new
    {
        type = "Feature",
        id = i.IdIncidente,
        geometry = new { type = "Point", coordinates = new[] { i.Lon, i.Lat } },
        properties = new
        {
            idTipo = i.IdTipo,
            tipo = tipo?.Nombre,
            categoria = tipo?.Categoria,
            estado = i.Estado,
            fechaValidacion = i.FechaValidacion,
            vigenteHasta = i.VigenteHasta,
            derivadoA = i.Estado == EstadosIncidente.Derivado && entidad is not null ? Derivacion(entidad) : null
        }
    };

    public static object Restriccion(RestriccionTramo r) => new
    {
        idRestriccion = r.IdRestriccion,
        idTramo = r.IdTramo,
        idInstantanea = r.IdInstantanea,
        tipo = r.Tipo.ToString(),
        factor = r.Tipo == RestrictionKind.Penalizacion ? (int?)r.Factor : null,
        desde = r.Desde,
        hasta = r.Hasta,
        activa = r.Activa
    };
}
