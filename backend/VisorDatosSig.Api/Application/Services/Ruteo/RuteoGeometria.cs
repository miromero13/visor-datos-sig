using System.Buffers.Binary;
using System.Text.Json;
using AlertaCore;

namespace VisorDatosSig.Api;

/// <summary>
/// Geometry of each segment (<c>IdTramo</c>) read from the graph file v1 (<c>engine/alerta-core/FORMAT.md</c>). The
/// native library validates the file first (<see cref="AlertaGraph.Load(ReadOnlySpan{byte})"/>); this reader only
/// walks the documented sections to get, per segment, the full polyline of its first edge:
/// <c>coord(u), intermediate points, coord(v)</c>. Used to check whether an OSRM route runs along a restricted segment.
/// </summary>
public static class GrafoGeometria
{
    private const int HeaderBytes = 104;

    public static IReadOnlyDictionary<long, Coord[]> Leer(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < HeaderBytes) throw new InvalidDataException("Archivo de grafo truncado.");
        var n = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(bytes[16..]));
        var m = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(bytes[20..]));
        var g = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(bytes[24..]));
        long expected = HeaderBytes + 16L * n + 4L * (n + 1) + 20L * m + 4L * (m + 1) + 8L * g;
        if (bytes.Length != expected) throw new InvalidDataException("El tamaño del archivo de grafo no coincide con su encabezado.");

        var offset = HeaderBytes;
        var nodeIds = offset; offset += 8 * n;
        var nodeLat = offset; offset += 4 * n;
        var nodeLon = offset; offset += 4 * n;
        var offsets = offset; offset += 4 * (n + 1);
        var targets = offset; offset += 4 * m;
        offset += 4 * m; // cost_ms
        offset += 4 * m; // length_cm
        var segments = offset; offset += 8 * m;
        var geomOffsets = offset; offset += 4 * (m + 1);
        var geomLat = offset; offset += 4 * g;
        var geomLon = offset;
        _ = nodeIds;

        static int I32(ReadOnlySpan<byte> b, int start, int index) => BinaryPrimitives.ReadInt32LittleEndian(b.Slice(start + 4 * index, 4));
        static uint U32(ReadOnlySpan<byte> b, int start, int index) => BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(start + 4 * index, 4));
        static Coord Node(ReadOnlySpan<byte> b, int lat, int lon, int index) => new(I32(b, lat, index), I32(b, lon, index));

        var result = new Dictionary<long, Coord[]>();
        for (var u = 0; u < n; u++)
        {
            var first = (int)U32(bytes, offsets, u);
            var last = (int)U32(bytes, offsets, u + 1);
            for (var e = first; e < last; e++)
            {
                var segment = BinaryPrimitives.ReadInt64LittleEndian(bytes.Slice(segments + 8 * e, 8));
                if (result.ContainsKey(segment)) continue;
                var g0 = (int)U32(bytes, geomOffsets, e);
                var g1 = (int)U32(bytes, geomOffsets, e + 1);
                var points = new Coord[g1 - g0 + 2];
                points[0] = Node(bytes, nodeLat, nodeLon, u);
                for (var k = g0; k < g1; k++) points[k - g0 + 1] = new Coord(I32(bytes, geomLat, k), I32(bytes, geomLon, k));
                points[^1] = Node(bytes, nodeLat, nodeLon, (int)U32(bytes, targets, e));
                result[segment] = points;
            }
        }
        return result;
    }
}

/// <summary>WGS84 → UTM zone 20 south (EPSG:32720), Krüger series (Karney 2011, order n⁴); meters.</summary>
public static class Utm20S
{
    private const double A = 6378137.0;
    private const double F = 1 / 298.257223563;
    private const double K0 = 0.9996;
    private const double FalseEasting = 500000.0;
    private const double FalseNorthing = 10000000.0;
    private static readonly double Lambda0 = -63.0 * Math.PI / 180.0;
    private static readonly double N = F / (2 - F);
    private static readonly double Rectifying = A / (1 + N) * (1 + N * N / 4 + Math.Pow(N, 4) / 64);
    private static readonly double[] Alpha =
    [
        N / 2 - 2 * N * N / 3 + 5 * Math.Pow(N, 3) / 16 + 41 * Math.Pow(N, 4) / 180,
        13 * N * N / 48 - 3 * Math.Pow(N, 3) / 5 + 557 * Math.Pow(N, 4) / 1440,
        61 * Math.Pow(N, 3) / 240 - 103 * Math.Pow(N, 4) / 140,
        49561 * Math.Pow(N, 4) / 161280
    ];
    private static readonly double E2n = 2 * Math.Sqrt(N) / (1 + N);

    public static (double X, double Y) Proyectar(double lat, double lon)
    {
        var phi = lat * Math.PI / 180.0;
        var dl = lon * Math.PI / 180.0 - Lambda0;
        var sinPhi = Math.Sin(phi);
        var t = Math.Sinh(Math.Atanh(sinPhi) - E2n * Math.Atanh(E2n * sinPhi));
        var xi = Math.Atan2(t, Math.Cos(dl));
        var eta = Math.Atanh(Math.Sin(dl) / Math.Sqrt(1 + t * t));
        double x = eta, y = xi;
        for (var j = 1; j <= 4; j++)
        {
            x += Alpha[j - 1] * Math.Cos(2 * j * xi) * Math.Sinh(2 * j * eta);
            y += Alpha[j - 1] * Math.Sin(2 * j * xi) * Math.Cosh(2 * j * eta);
        }
        return (FalseEasting + K0 * Rectifying * x, FalseNorthing + K0 * Rectifying * y);
    }

    public static (double X, double Y) Proyectar(Coord c) => Proyectar(c.LatE7 / 1e7, c.LonE7 / 1e7);
}

/// <summary>The OSRM geometry sent by the client: an encoded polyline (precision 5 or 6) or a GeoJSON LineString.</summary>
public static class GeometriaOsrm
{
    /// <summary>Points as (lat, lon), or null if the value is not a valid geometry.</summary>
    public static IReadOnlyList<(double Lat, double Lon)>? Leer(JsonElement value, int precision)
    {
        try
        {
            return value.ValueKind switch
            {
                JsonValueKind.String => Decodificar(value.GetString()!, precision),
                JsonValueKind.Object => LeerGeoJson(value),
                _ => null
            };
        }
        catch (Exception exception) when (exception is FormatException or InvalidOperationException or OverflowException or IndexOutOfRangeException or KeyNotFoundException)
        {
            return null;
        }
    }

    private static IReadOnlyList<(double Lat, double Lon)>? LeerGeoJson(JsonElement value)
    {
        if (value.TryGetProperty("type", out var type) && type.GetString() == "Feature" && value.TryGetProperty("geometry", out var geometry))
            value = geometry;
        if (!value.TryGetProperty("type", out type) || type.GetString() != "LineString") return null;
        if (!value.TryGetProperty("coordinates", out var coordinates) || coordinates.ValueKind != JsonValueKind.Array) return null;
        var points = new List<(double Lat, double Lon)>();
        foreach (var position in coordinates.EnumerateArray())
        {
            if (position.ValueKind != JsonValueKind.Array || position.GetArrayLength() < 2) return null;
            points.Add((position[1].GetDouble(), position[0].GetDouble()));
        }
        return points;
    }

    /// <summary>Google encoded polyline algorithm (OSRM <c>polyline</c> = precision 5, <c>polyline6</c> = 6).</summary>
    public static IReadOnlyList<(double Lat, double Lon)> Decodificar(string encoded, int precision)
    {
        var factor = Math.Pow(10, precision);
        var points = new List<(double, double)>();
        int index = 0, lat = 0, lon = 0;
        while (index < encoded.Length)
        {
            lat += Next(encoded, ref index);
            if (index >= encoded.Length) throw new FormatException("Polilínea incompleta.");
            lon += Next(encoded, ref index);
            points.Add((lat / factor, lon / factor));
        }
        return points;
    }

    private static int Next(string encoded, ref int index)
    {
        int result = 0, shift = 0, b;
        do
        {
            if (index >= encoded.Length) throw new FormatException("Polilínea incompleta.");
            b = encoded[index++] - 63;
            if (b < 0 || b > 63) throw new FormatException("Carácter inválido en la polilínea.");
            result |= (b & 0x1f) << shift;
            shift += 5;
            if (shift > 30) throw new FormatException("Polilínea inválida.");
        } while (b >= 0x20);
        return (result & 1) != 0 ? ~(result >> 1) : result >> 1;
    }
}

/// <summary>
/// Does a route geometry run along or cross any of the given segments? Measured in UTM 20S. A segment counts as crossed
/// when: (a) any piece of the route intersects the interior of the segment (trimmed 1 m at each end so merely sharing an
/// endpoint node does not trigger), OR (b) an interior sample of the segment lies within the tolerance of a piece of the
/// route running in the same direction (within 30°, either way). A route that only touches an end node at an angle does
/// not count; crossing through the interior or entering the segment does.
/// </summary>
public static class CruceRestricciones
{
    private const double RecorteInterseccionM = 1.0;

    public static bool Cruza(IReadOnlyList<(double Lat, double Lon)> ruta, IEnumerable<long> tramos, IReadOnlyDictionary<long, Coord[]> geometria, double toleranciaM)
    {
        if (ruta.Count == 0) return false;
        var linea = ruta.Select(p => Utm20S.Proyectar(p.Lat, p.Lon)).ToArray();
        double minX = linea.Min(p => p.X) - toleranciaM, maxX = linea.Max(p => p.X) + toleranciaM;
        double minY = linea.Min(p => p.Y) - toleranciaM, maxY = linea.Max(p => p.Y) + toleranciaM;
        foreach (var tramo in tramos.Distinct())
        {
            if (!geometria.TryGetValue(tramo, out var coords)) continue;
            var puntos = coords.Select(Utm20S.Proyectar).ToArray();
            if (puntos.Max(p => p.X) < minX || puntos.Min(p => p.X) > maxX || puntos.Max(p => p.Y) < minY || puntos.Min(p => p.Y) > maxY) continue;
            if (CruzaInterior(puntos, linea)) return true;
            foreach (var (muestra, direccion) in Muestras(puntos, toleranciaM))
                if (CercaYParalela(muestra, direccion, linea, toleranciaM)) return true;
        }
        return false;
    }

    private static readonly double Cos30 = Math.Cos(Math.PI / 6);

    /// <summary>True when any segment of <paramref name="linea"/> intersects the interior of <paramref name="puntos"/> (trimmed by 1 m at each end).</summary>
    private static bool CruzaInterior((double X, double Y)[] puntos, (double X, double Y)[] linea)
    {
        if (puntos.Length < 2 || linea.Length < 2) return false;
        var recortada = RecortarExtremos(puntos, RecorteInterseccionM);
        if (recortada.Length < 2) return false;
        for (var i = 1; i < recortada.Length; i++)
        {
            var a = recortada[i - 1];
            var b = recortada[i];
            for (var j = 1; j < linea.Length; j++)
                if (SegmentosSeCruzan(a, b, linea[j - 1], linea[j])) return true;
        }
        return false;
    }

    private static (double X, double Y)[] RecortarExtremos((double X, double Y)[] puntos, double recorteM)
    {
        var acumulado = new double[puntos.Length];
        for (var i = 1; i < puntos.Length; i++) acumulado[i] = acumulado[i - 1] + Distancia(puntos[i - 1], puntos[i]);
        var largo = acumulado[^1];
        if (largo <= 0) return [];
        var inicio = Math.Min(recorteM, largo * 0.25);
        var fin = Math.Max(largo - recorteM, largo * 0.75);
        if (fin <= inicio) return [];

        var result = new List<(double X, double Y)> { PuntoA(puntos, acumulado, inicio).Punto };
        for (var i = 1; i < puntos.Length - 1; i++)
            if (acumulado[i] > inicio && acumulado[i] < fin) result.Add(puntos[i]);
        result.Add(PuntoA(puntos, acumulado, fin).Punto);
        return result.ToArray();
    }

    private static bool SegmentosSeCruzan((double X, double Y) a, (double X, double Y) b, (double X, double Y) c, (double X, double Y) d)
    {
        const double eps = 1e-9;
        static double Cross((double X, double Y) o, (double X, double Y) p, (double X, double Y) q) =>
            (p.X - o.X) * (q.Y - o.Y) - (p.Y - o.Y) * (q.X - o.X);
        static bool EnCaja((double X, double Y) p, (double X, double Y) q, (double X, double Y) r) =>
            r.X >= Math.Min(p.X, q.X) - eps && r.X <= Math.Max(p.X, q.X) + eps &&
            r.Y >= Math.Min(p.Y, q.Y) - eps && r.Y <= Math.Max(p.Y, q.Y) + eps;

        var d1 = Cross(a, b, c);
        var d2 = Cross(a, b, d);
        var d3 = Cross(c, d, a);
        var d4 = Cross(c, d, b);

        if (((d1 > eps && d2 < -eps) || (d1 < -eps && d2 > eps)) &&
            ((d3 > eps && d4 < -eps) || (d3 < -eps && d4 > eps)))
            return true;
        if (Math.Abs(d1) <= eps && EnCaja(a, b, c)) return true;
        if (Math.Abs(d2) <= eps && EnCaja(a, b, d)) return true;
        if (Math.Abs(d3) <= eps && EnCaja(c, d, a)) return true;
        if (Math.Abs(d4) <= eps && EnCaja(c, d, b)) return true;
        return false;
    }

    /// <summary>Some piece of the route is within the tolerance of <paramref name="p"/> and runs within 30° of <paramref name="direccion"/>.</summary>
    private static bool CercaYParalela((double X, double Y) p, (double X, double Y) direccion, (double X, double Y)[] linea, double toleranciaM)
    {
        if (linea.Length == 1) return false;
        var largoDireccion = Math.Sqrt(direccion.X * direccion.X + direccion.Y * direccion.Y);
        for (var i = 1; i < linea.Length; i++)
        {
            var a = linea[i - 1];
            var b = linea[i];
            double dx = b.X - a.X, dy = b.Y - a.Y;
            var largo2 = dx * dx + dy * dy;
            if (largo2 <= 0) continue;
            var t = Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / largo2, 0, 1);
            if (Distancia(p, (a.X + t * dx, a.Y + t * dy)) > toleranciaM) continue;
            if (largoDireccion <= 0) return true;
            var cos = Math.Abs(dx * direccion.X + dy * direccion.Y) / (Math.Sqrt(largo2) * largoDireccion);
            if (cos >= Cos30) return true;
        }
        return false;
    }

    /// <summary>Sample points of the segment interior with the direction of the piece they lie on.</summary>
    internal static IEnumerable<((double X, double Y) Punto, (double X, double Y) Direccion)> Muestras((double X, double Y)[] puntos, double toleranciaM)
    {
        var acumulado = new double[puntos.Length];
        for (var i = 1; i < puntos.Length; i++) acumulado[i] = acumulado[i - 1] + Distancia(puntos[i - 1], puntos[i]);
        var largo = acumulado[^1];
        var margen = Math.Min(toleranciaM / 3.0, 4.0);
        if (largo <= 2 * margen)
        {
            yield return PuntoA(puntos, acumulado, largo / 2);
            yield break;
        }
        var paso = Math.Max(1.0, toleranciaM / 3.0);
        for (var s = margen; s < largo - margen; s += paso) yield return PuntoA(puntos, acumulado, s);
        yield return PuntoA(puntos, acumulado, largo - margen);
    }

    private static ((double X, double Y) Punto, (double X, double Y) Direccion) PuntoA((double X, double Y)[] puntos, double[] acumulado, double s)
    {
        if (puntos.Length == 1) return (puntos[0], (0, 0));
        for (var i = 1; i < puntos.Length; i++)
        {
            if (acumulado[i] < s && i < puntos.Length - 1) continue;
            var tramo = acumulado[i] - acumulado[i - 1];
            var f = tramo <= 0 ? 0 : Math.Clamp((s - acumulado[i - 1]) / tramo, 0, 1);
            var direccion = (puntos[i].X - puntos[i - 1].X, puntos[i].Y - puntos[i - 1].Y);
            return ((puntos[i - 1].X + f * direccion.Item1, puntos[i - 1].Y + f * direccion.Item2), direccion);
        }
        return (puntos[^1], (0, 0));
    }

    private static double Distancia((double X, double Y) a, (double X, double Y) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
}
