using AlertaCore;

namespace VisorDatosSig.Api;

internal enum EstadoRuteoParcial
{
    /// <summary>No in-network part could be routed: the OSRM line may be answered only if it crosses no active restriction.</summary>
    SoloOsrm,
    Cosida,
    SinRuta,
    /// <summary>S32: an OSRM leg kept outside the graph part runs over blocked network segments; no route can be answered.</summary>
    Insegura
}

internal sealed record ResultadoRuteoParcial(
    EstadoRuteoParcial Estado,
    IReadOnlyList<(double Lat, double Lon)> Geometria,
    double DistanciaM,
    double DuracionS,
    IReadOnlyList<TraversedSegment> Tramos)
{
    public static readonly ResultadoRuteoParcial SoloOsrm = new(EstadoRuteoParcial.SoloOsrm, [], 0, 0, []);
    public static readonly ResultadoRuteoParcial SinRuta = new(EstadoRuteoParcial.SinRuta, [], 0, 0, []);
    public static readonly ResultadoRuteoParcial Insegura = new(EstadoRuteoParcial.Insegura, [], 0, 0, []);
}

/// <summary>
/// Stitched hybrid routing for trips where origin and/or destination lie outside the road graph coverage while the OSRM
/// route passes through the monitored Santa Cruz network: routes the in-coverage segment with Rust <c>alerta-core</c>
/// (respecting every active restriction) and stitches the out-of-coverage OSRM prefix/suffix around it.
/// S32: <see cref="EstadoRuteoParcial.SoloOsrm"/> is never answered as a route by itself — the endpoint answers the OSRM
/// line only if <see cref="CruceRestricciones"/> proves it crosses no active restriction, and 409 SinRutaSegura otherwise.
/// </summary>
internal static class RuteoHibrido
{
    private const double PasoDensificacionM = 150.0;
    private const double VelocidadExternaMps = 40.0 / 3.6;

    public static ResultadoRuteoParcial CalcularParcial(
        GrafoCargado grafo,
        (double Lat, double Lon) origen,
        (double Lat, double Lon) destino,
        bool origenEnRed,
        bool destinoEnRed,
        IReadOnlyList<(double Lat, double Lon)> osrm,
        IReadOnlyList<RestriccionTramo> restriccionesActivas,
        DateTimeOffset ahora,
        uint maxAjusteCm)
    {
        if (osrm.Count < 2) return ResultadoRuteoParcial.SoloOsrm;
        var muestreada = Densificar(osrm, PasoDensificacionM);
        var bloqueados = restriccionesActivas
            .Where(r => r.Tipo == RestrictionKind.Bloqueo && r.VigenteEn(ahora))
            .Select(r => r.IdTramo)
            .ToHashSet();
        var maxAjusteM = maxAjusteCm / 100.0;

        // EnRed: the point snaps onto the network. Libre: where the graph part can start or end (null when the point is
        // off the network, or snapped onto a blocked segment with no unblocked one within maxAjusteM).
        (bool EnRed, (double Lat, double Lon)? Libre) PuntoEnRedLibre((double Lat, double Lon) p)
        {
            var s = grafo.Grafo.Snap(ACoord(p), maxAjusteCm);
            if (s is not { Status: SnapStatus.Ok, Snap: { } snap }) return (false, null);
            if (!bloqueados.Contains(snap.SegmentId)) return (true, p);
            // Point snapped onto a blocked segment (or tied on a shared junction node): project onto the closest
            // unblocked segment within maxAjusteM (nudged slightly into its interior so RoutePoints snaps to it).
            return (true, PuntoEnTramoLibreMasCercano(grafo.Geometria, bloqueados, p, maxAjusteM));
        }

        // S32: the OSRM legs kept outside the graph part are drawn as they are, so none of their points may lie on the
        // network: such a point is on a blocked segment with no free one near it (the leg runs over the block).
        var legSobreBloqueo = false;
        int primeroEnRed = origenEnRed ? 0 : -1;
        (double Lat, double Lon) entrada = origen;
        if (!origenEnRed)
        {
            for (var i = 0; i < muestreada.Count; i++)
            {
                var (enRed, libre) = PuntoEnRedLibre(muestreada[i]);
                if (libre is { } punto)
                {
                    primeroEnRed = i;
                    entrada = punto;
                    break;
                }
                legSobreBloqueo |= enRed;
            }
        }
        if (primeroEnRed < 0) return ResultadoRuteoParcial.SoloOsrm;

        int ultimoEnRed = destinoEnRed ? muestreada.Count - 1 : -1;
        (double Lat, double Lon) salida = destino;
        if (!destinoEnRed)
        {
            for (var i = muestreada.Count - 1; i >= primeroEnRed; i--)
            {
                var (enRed, libre) = PuntoEnRedLibre(muestreada[i]);
                if (libre is { } punto)
                {
                    ultimoEnRed = i;
                    salida = punto;
                    break;
                }
                legSobreBloqueo |= enRed;
            }
        }
        if (ultimoEnRed <= primeroEnRed) return ResultadoRuteoParcial.SoloOsrm;
        if (legSobreBloqueo) return ResultadoRuteoParcial.Insegura;

        RouteResult inner;
        using (var rs = grafo.Grafo.Restrictions(restriccionesActivas.Select(x => x.ParaMotor()).ToList(), ahora.ToUnixTimeSeconds()))
        {
            inner = grafo.Grafo.RoutePoints(ACoord(entrada), ACoord(salida), maxAjusteCm, RoutingAlgorithm.AStar, rs);
        }

        if (inner.Status == RouteStatus.SinRuta) return ResultadoRuteoParcial.SinRuta;
        if (inner.Status != RouteStatus.Ok || inner.Route is null) return ResultadoRuteoParcial.SoloOsrm;

        var prefijo = origenEnRed ? [] : muestreada.Take(primeroEnRed + 1).ToList();
        var sufijo = destinoEnRed ? [] : muestreada.Skip(ultimoEnRed).ToList();
        var centro = inner.Route.Geometry.Select(c => (Lat: c.LatE7 / 1e7, Lon: c.LonE7 / 1e7)).ToList();

        var cosida = new List<(double Lat, double Lon)>(prefijo.Count + centro.Count + sufijo.Count);
        AgregarSinDuplicar(cosida, prefijo);
        AgregarSinDuplicar(cosida, centro);
        AgregarSinDuplicar(cosida, sufijo);
        if (cosida.Count == 1) cosida.Add(cosida[0]);

        var distanciaExternaM = LongitudLineaM(prefijo) + LongitudLineaM(sufijo);
        var distanciaTotalM = Math.Round(distanciaExternaM + inner.Route.LengthCm / 100.0, 2);
        var duracionTotalS = Math.Round(distanciaExternaM / VelocidadExternaMps + inner.Route.CostMs / 1000.0, 1);

        return new ResultadoRuteoParcial(
            EstadoRuteoParcial.Cosida,
            cosida,
            distanciaTotalM,
            duracionTotalS,
            inner.Route.Traversed);
    }

    internal static List<(double Lat, double Lon)> Densificar(IReadOnlyList<(double Lat, double Lon)> linea, double pasoMaximoM)
    {
        var result = new List<(double Lat, double Lon)>(linea.Count);
        if (linea.Count == 0) return result;
        result.Add(linea[0]);
        for (var i = 1; i < linea.Count; i++)
        {
            var a = linea[i - 1];
            var b = linea[i];
            var dist = IncidenteService.DistanciaM(a.Lat, a.Lon, b.Lat, b.Lon);
            if (dist > pasoMaximoM)
            {
                var pasos = (int)Math.Ceiling(dist / pasoMaximoM);
                for (var k = 1; k < pasos; k++)
                {
                    var f = (double)k / pasos;
                    result.Add((a.Lat + (b.Lat - a.Lat) * f, a.Lon + (b.Lon - a.Lon) * f));
                }
            }
            result.Add(b);
        }
        return result;
    }

    private static void AgregarSinDuplicar(List<(double Lat, double Lon)> destino, IReadOnlyList<(double Lat, double Lon)> tramo)
    {
        foreach (var p in tramo)
        {
            if (destino.Count > 0 &&
                Math.Abs(destino[^1].Lat - p.Lat) < 1e-6 &&
                Math.Abs(destino[^1].Lon - p.Lon) < 1e-6)
                continue;
            destino.Add(p);
        }
    }

    private static double LongitudLineaM(IReadOnlyList<(double Lat, double Lon)> puntos)
    {
        var total = 0.0;
        for (var i = 1; i < puntos.Count; i++)
            total += IncidenteService.DistanciaM(puntos[i - 1].Lat, puntos[i - 1].Lon, puntos[i].Lat, puntos[i].Lon);
        return total;
    }

    private static (double Lat, double Lon)? PuntoEnTramoLibreMasCercano(
        IReadOnlyDictionary<long, Coord[]> geometria,
        HashSet<long> bloqueados,
        (double Lat, double Lon) punto,
        double maxDistanciaM)
    {
        var p = Utm20S.Proyectar(punto.Lat, punto.Lon);
        var dLat = maxDistanciaM / 110_000.0 * 1.2;
        var dLon = maxDistanciaM / (111_320.0 * Math.Max(0.1, Math.Cos(punto.Lat * Math.PI / 180.0))) * 1.2;
        var mejorDist = maxDistanciaM;
        (double Lat, double Lon)? mejorPunto = null;

        foreach (var (idTramo, coords) in geometria)
        {
            if (bloqueados.Contains(idTramo) || coords.Length < 2) continue;
            double minLat = double.MaxValue, maxLat = double.MinValue, minLon = double.MaxValue, maxLon = double.MinValue;
            foreach (var c in coords)
            {
                minLat = Math.Min(minLat, c.LatE7 / 1e7); maxLat = Math.Max(maxLat, c.LatE7 / 1e7);
                minLon = Math.Min(minLon, c.LonE7 / 1e7); maxLon = Math.Max(maxLon, c.LonE7 / 1e7);
            }
            if (punto.Lat < minLat - dLat || punto.Lat > maxLat + dLat || punto.Lon < minLon - dLon || punto.Lon > maxLon + dLon)
                continue;

            var utm = coords.Select(Utm20S.Proyectar).ToArray();
            for (var i = 0; i + 1 < utm.Length; i++)
            {
                var a = utm[i];
                var b = utm[i + 1];
                double dx = b.X - a.X, dy = b.Y - a.Y;
                var len2 = dx * dx + dy * dy;
                var t = len2 <= 0 ? 0.5 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2, 0.0, 1.0);
                double px = a.X + t * dx, py = a.Y + t * dy;
                var dist = Math.Sqrt((px - p.X) * (px - p.X) + (py - p.Y) * (py - p.Y));
                if (dist < mejorDist)
                {
                    mejorDist = dist;
                    // Nudge slightly away from exact endpoints (2%) so RoutePoints snaps strictly to this unblocked segment.
                    var tInterior = Math.Clamp(t, 0.02, 0.98);
                    var lat = coords[i].LatE7 / 1e7 + (coords[i + 1].LatE7 - coords[i].LatE7) / 1e7 * tInterior;
                    var lon = coords[i].LonE7 / 1e7 + (coords[i + 1].LonE7 - coords[i].LonE7) / 1e7 * tInterior;
                    mejorPunto = (lat, lon);
                }
            }
        }
        return mejorPunto;
    }

    private static Coord ACoord((double Lat, double Lon) p) =>
        new((int)Math.Round(p.Lat * 1e7), (int)Math.Round(p.Lon * 1e7));
}
