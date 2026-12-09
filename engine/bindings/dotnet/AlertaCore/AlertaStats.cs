using N = AlertaCore.Native;

namespace AlertaCore;

/// <summary>Resultado de Getis-Ord Gi* para una celda H3; <see cref="Z"/> y <see cref="P"/> son null si no están definidos.</summary>
public readonly record struct GiStarResult(ulong Cell, double Value, uint Neighbors, double? Z, double? P);

/// <summary>Estadística espacial de <c>alerta-core</c> (no necesita un grafo).</summary>
public static unsafe class AlertaStats
{
    /// <summary>Anillos máximos de vecindad de <see cref="GiStar"/>.</summary>
    public const int GiStarMaxRings = (int)N.NativeMethods.ALERTA_GI_STAR_MAX_RINGS;

    /// <summary>
    /// Getis-Ord Gi* sobre celdas H3 de la misma resolución con sus valores (las celdas sin reportes van con 0),
    /// con vecindad de <paramref name="rings"/> anillos. Resultado ordenado por índice de celda.
    /// </summary>
    /// <exception cref="AlertaException">
    /// <see cref="AlertaErrorCode.InvalidCell"/> (índice inválido) o <see cref="AlertaErrorCode.InvalidArgument"/>
    /// (menos de dos celdas, celda repetida, resoluciones distintas, valor no finito o anillos fuera de 0..10).
    /// </exception>
    public static IReadOnlyList<GiStarResult> GiStar(IReadOnlyList<(ulong Cell, double Value)> values, int rings)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (rings < 0)
        {
            throw new AlertaException(AlertaErrorCode.InvalidArgument, $"anillos inválidos: {rings} (mínimo 0)");
        }

        var cells = values.Select(v => v.Cell).ToArray();
        var data = values.Select(v => v.Value).ToArray();
        var output = new N.AlertaGiStar[cells.Length];
        fixed (ulong* pc = cells)
        fixed (double* pv = data)
        fixed (N.AlertaGiStar* po = output)
        {
            Interop.Check(N.NativeMethods.alerta_gi_star(pc, pv, (nuint)cells.Length, (uint)rings, po));
        }

        return output.Select(g => new GiStarResult(
            g.cell, g.value, g.neighbors, g.has_z != 0 ? g.z : null, g.has_z != 0 ? g.p : null)).ToArray();
    }
}
