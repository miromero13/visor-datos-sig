using N = AlertaCore.Native;

namespace AlertaCore;

/// <summary>Índices H3 calculados con el mismo <c>h3o</c> que el motor (no necesita un grafo).</summary>
public static unsafe class AlertaH3
{
    private const double CoordScale = 1e7;
    private const double MaxLatE7 = 900_000_000;
    private const double MaxLonE7 = 1_800_000_000;

    /// <summary>
    /// Celda H3 de <paramref name="resolution"/> (0..15) que contiene el punto WGS84. Los
    /// grados se redondean al entero más cercano de 10⁻⁷ grados (mitades lejos de cero),
    /// igual que <c>Coord::from_degrees</c> de <c>alerta-core</c>.
    /// </summary>
    /// <exception cref="AlertaException">
    /// <see cref="AlertaErrorCode.InvalidCoord"/> si la latitud sale de ±90°, la longitud
    /// de ±180° o alguna no es finita; <see cref="AlertaErrorCode.InvalidArgument"/> si la
    /// resolución es inválida.
    /// </exception>
    public static ulong Cell(double lat, double lon, byte resolution)
    {
        var latE7 = ToE7(lat, MaxLatE7, "latitud");
        var lonE7 = ToE7(lon, MaxLonE7, "longitud");
        ulong cell;
        Interop.Check(N.NativeMethods.alerta_h3_cell(latE7, lonE7, resolution, &cell));
        return cell;
    }

    private static int ToE7(double degrees, double maxE7, string name)
    {
        if (!double.IsFinite(degrees))
        {
            throw new AlertaException(AlertaErrorCode.InvalidCoord, $"coordenada inválida: {name} no finita");
        }

        var e7 = Math.Round(degrees * CoordScale, MidpointRounding.AwayFromZero);
        if (Math.Abs(e7) > maxE7)
        {
            throw new AlertaException(AlertaErrorCode.InvalidCoord, $"coordenada inválida: {name} {degrees} fuera de rango");
        }

        return (int)e7;
    }
}
