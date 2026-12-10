using N = AlertaCore.Native;

namespace AlertaCore;

/// <summary>Índices y discos H3 calculados con el mismo <c>h3o</c> que el motor (no necesita un grafo).</summary>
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

    /// <summary><c>k</c> máximo de <see cref="GridDisk"/> (331 celdas como mucho).</summary>
    public const int GridDiskMaxK = (int)N.NativeMethods.ALERTA_H3_GRID_DISK_MAX_K;

    /// <summary>
    /// Disco H3 de radio <paramref name="k"/> (0..<see cref="GridDiskMaxK"/>) alrededor de
    /// <paramref name="cell"/>: la celda y todas las que están a <paramref name="k"/> pasos
    /// o menos, en orden ascendente de índice (igual en toda plataforma). Para
    /// <paramref name="k"/> = 1 son 7 celdas (6 si la celda es un pentágono).
    /// </summary>
    /// <exception cref="AlertaException">
    /// <see cref="AlertaErrorCode.InvalidCell"/> si <paramref name="cell"/> no es un índice H3
    /// válido; <see cref="AlertaErrorCode.InvalidArgument"/> si <paramref name="k"/> es
    /// negativo o mayor que <see cref="GridDiskMaxK"/>.
    /// </exception>
    public static IReadOnlyList<ulong> GridDisk(ulong cell, int k)
    {
        if (k < 0)
        {
            throw new AlertaException(AlertaErrorCode.InvalidArgument, $"k inválido: {k} (mínimo 0)");
        }

        // Primera llamada con capacidad 0: devuelve BufferTooSmall con la cantidad necesaria
        // (o el error de la celda o de k).
        nuint len;
        var status = N.NativeMethods.alerta_h3_grid_disk(cell, (uint)k, null, 0, &len);
        if (status != N.AlertaStatus.BufferTooSmall)
        {
            Interop.Check(status);
        }

        var cells = new ulong[checked((int)len)];
        nuint written;
        fixed (ulong* buf = cells)
        {
            Interop.Check(N.NativeMethods.alerta_h3_grid_disk(cell, (uint)k, buf, (nuint)cells.Length, &written));
        }

        if (written != len)
        {
            throw new AlertaException(AlertaErrorCode.Panic, $"alerta_h3_grid_disk: {written} celdas, se esperaban {len}");
        }

        return cells.AsReadOnly();
    }

    /// <summary>
    /// Centro y contorno (5 a 10 vértices, sin repetir el primero) de una celda H3, en grados × 10⁷,
    /// calculados con el mismo <c>h3o</c> que el motor.
    /// </summary>
    /// <exception cref="AlertaException"><see cref="AlertaErrorCode.InvalidCell"/> si <paramref name="cell"/> no es un índice H3 válido.</exception>
    public static (Coord Center, IReadOnlyList<Coord> Vertices) CellBoundary(ulong cell)
    {
        var buffer = new N.AlertaCoord[(int)N.NativeMethods.ALERTA_H3_MAX_BOUNDARY];
        N.AlertaCoord center;
        nuint len;
        fixed (N.AlertaCoord* p = buffer)
        {
            Interop.Check(N.NativeMethods.alerta_h3_cell_boundary(cell, &center, p, (nuint)buffer.Length, &len));
        }

        var vertices = new Coord[checked((int)len)];
        for (var i = 0; i < vertices.Length; i++)
        {
            vertices[i] = new Coord(buffer[i].lat_e7, buffer[i].lon_e7);
        }

        return (new Coord(center.lat_e7, center.lon_e7), vertices);
    }

    /// <summary>Cantidad máxima de celdas H3 permitida por <see cref="CellsInBBox"/>.</summary>
    public const int BBoxMaxCells = (int)N.NativeMethods.ALERTA_H3_BBOX_MAX_CELLS;

    /// <summary>
    /// Celdas H3 de <paramref name="resolution"/> (0..15) cuyo centro cae dentro del rectángulo
    /// WGS84 <c>[south, north] × [west, east]</c>, ordenadas ascendentemente.
    /// </summary>
    public static IReadOnlyList<ulong> CellsInBBox(
        double south,
        double west,
        double north,
        double east,
        byte resolution,
        int maxCells = 10_000)
    {
        if (maxCells <= 0 || maxCells > BBoxMaxCells)
        {
            throw new AlertaException(
                AlertaErrorCode.InvalidArgument,
                $"maxCells inválido: {maxCells} (rango 1..{BBoxMaxCells})");
        }

        var southE7 = ToE7(south, MaxLatE7, "sur");
        var westE7 = ToE7(west, MaxLonE7, "oeste");
        var northE7 = ToE7(north, MaxLatE7, "norte");
        var eastE7 = ToE7(east, MaxLonE7, "este");

        nuint len;
        var status = N.NativeMethods.alerta_h3_cells_in_bbox(
            southE7, westE7, northE7, eastE7, resolution, (nuint)maxCells, null, 0, &len);
        if (status != N.AlertaStatus.BufferTooSmall)
        {
            Interop.Check(status);
        }

        var cells = new ulong[checked((int)len)];
        nuint written;
        fixed (ulong* buf = cells)
        {
            Interop.Check(N.NativeMethods.alerta_h3_cells_in_bbox(
                southE7, westE7, northE7, eastE7, resolution, (nuint)maxCells, buf, (nuint)cells.Length, &written));
        }

        if (written != len)
        {
            throw new AlertaException(
                AlertaErrorCode.Panic,
                $"alerta_h3_cells_in_bbox: {written} celdas, se esperaban {len}");
        }

        return cells.AsReadOnly();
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
