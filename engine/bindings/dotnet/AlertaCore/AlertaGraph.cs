using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using N = AlertaCore.Native;

namespace AlertaCore;

/// <summary>Handle nativo de un grafo; se libera con <c>alerta_graph_free</c>.</summary>
internal sealed class GraphHandle : SafeHandleZeroOrMinusOneIsInvalid
{
    public GraphHandle()
        : base(ownsHandle: true)
    {
    }

    internal GraphHandle(nint handle)
        : base(ownsHandle: true) => SetHandle(handle);

    protected override unsafe bool ReleaseHandle()
    {
        N.NativeMethods.alerta_graph_free((N.AlertaGraph*)handle);
        return true;
    }
}

/// <summary>Handle nativo de restricciones; se libera con <c>alerta_restrictions_free</c>.</summary>
internal sealed class RestrictionsHandle : SafeHandleZeroOrMinusOneIsInvalid
{
    public RestrictionsHandle()
        : base(ownsHandle: true)
    {
    }

    internal RestrictionsHandle(nint handle)
        : base(ownsHandle: true) => SetHandle(handle);

    protected override unsafe bool ReleaseHandle()
    {
        N.NativeMethods.alerta_restrictions_free((N.AlertaRestrictions*)handle);
        return true;
    }
}

/// <summary>
/// Préstamo de un <see cref="SafeHandle"/> durante una llamada nativa: impide que otro
/// hilo lo libere mientras se usa (lanza <see cref="ObjectDisposedException"/> si ya se liberó).
/// </summary>
internal ref struct Lease
{
    private readonly SafeHandle? _handle;
    private bool _added;

    public Lease(SafeHandle? handle)
    {
        _handle = handle;
        _added = false;
        handle?.DangerousAddRef(ref _added);
    }

    public readonly nint Pointer => _handle?.DangerousGetHandle() ?? 0;

    public void Dispose()
    {
        if (_added)
        {
            _handle!.DangerousRelease();
            _added = false;
        }
    }
}

internal static unsafe class Interop
{
    /// <summary>Lanza <see cref="AlertaException"/> con el mensaje nativo de este hilo.</summary>
    public static AlertaException Error(N.AlertaStatus status)
    {
        var ptr = N.NativeMethods.alerta_last_error_message();
        string message;
        if (ptr == null)
        {
            message = status.ToString();
        }
        else
        {
            try
            {
                message = Marshal.PtrToStringUTF8((nint)ptr) ?? status.ToString();
            }
            finally
            {
                N.NativeMethods.alerta_string_free(ptr);
            }
        }

        return new AlertaException((AlertaErrorCode)(int)status, message);
    }

    public static void Check(N.AlertaStatus status)
    {
        if (status != N.AlertaStatus.Ok)
        {
            throw Error(status);
        }
    }

    public static N.AlertaCoord ToNative(Coord c) => new() { lat_e7 = c.LatE7, lon_e7 = c.LonE7 };
}

/// <summary>
/// Grafo vial de <c>alerta-core</c> cargado desde el archivo de grafo v1
/// (<c>engine/alerta-core/FORMAT.md</c>), con su índice de ajuste a la red.
/// Inmutable y seguro para usar desde varios hilos a la vez.
/// </summary>
public sealed unsafe class AlertaGraph : IDisposable
{
    /// <summary>Resolución H3 de accesibilidad del contrato.</summary>
    public const byte AccessH3Resolution = N.NativeMethods.ALERTA_ACCESS_H3_RESOLUTION;

    private readonly GraphHandle _handle;

    private AlertaGraph(GraphHandle handle) => _handle = handle;

    internal GraphHandle Handle => _handle;

    /// <summary>Versión de la biblioteca nativa <c>alerta_ffi</c>.</summary>
    public static string NativeVersion =>
        Marshal.PtrToStringUTF8((nint)N.NativeMethods.alerta_version()) ?? string.Empty;

    /// <summary>Carga el grafo desde los bytes del archivo (se copian).</summary>
    /// <exception cref="AlertaException">Con <see cref="AlertaErrorCode.FormatError"/> si el archivo es inválido.</exception>
    public static AlertaGraph Load(ReadOnlySpan<byte> bytes)
    {
        N.AlertaGraph* ptr = null;
        N.AlertaStatus status;
        fixed (byte* p = bytes)
        {
            status = N.NativeMethods.alerta_graph_load(p, (nuint)bytes.Length, &ptr);
        }

        Interop.Check(status);
        return new AlertaGraph(new GraphHandle((nint)ptr));
    }

    /// <summary>Carga el grafo desde un archivo.</summary>
    public static AlertaGraph Load(string path) => Load(File.ReadAllBytes(path));

    /// <summary>Metadatos del grafo.</summary>
    public GraphInfo Info
    {
        get
        {
            using var g = new Lease(_handle);
            N.AlertaGraphInfo info;
            Interop.Check(N.NativeMethods.alerta_graph_info((N.AlertaGraph*)g.Pointer, &info));
            var sha = Convert.ToHexStringLower(new ReadOnlySpan<byte>(info.source_sha256, 32));
            var version = new ReadOnlySpan<byte>(info.engine_version, 32);
            var nul = version.IndexOf((byte)0);
            var engineVersion = Encoding.UTF8.GetString(nul < 0 ? version : version[..nul]);
            return new GraphInfo(
                info.format_version,
                info.node_count,
                info.edge_count,
                info.osm_snapshot_unix,
                sha,
                engineVersion);
        }
    }

    /// <summary>Resuelve las restricciones vigentes en <paramref name="t"/> (segundos Unix).</summary>
    /// <exception cref="AlertaException">Con <see cref="AlertaErrorCode.InvalidRestriction"/> si un factor es menor a 1000.</exception>
    public RestrictionSet Restrictions(IReadOnlyList<Restriction> items, long t)
    {
        ArgumentNullException.ThrowIfNull(items);
        var native = new N.AlertaRestriction[items.Count];
        for (var i = 0; i < native.Length; i++)
        {
            var r = items[i];
            native[i] = new N.AlertaRestriction
            {
                segment_id = r.SegmentId,
                kind = (uint)r.Kind,
                factor_permille = r.FactorPermille,
                desde = r.Desde,
                hasta = r.Hasta,
            };
        }

        using var g = new Lease(_handle);
        N.AlertaRestrictions* ptr = null;
        N.AlertaStatus status;
        fixed (N.AlertaRestriction* p = native)
        {
            status = N.NativeMethods.alerta_restrictions_new(
                (N.AlertaGraph*)g.Pointer, p, (nuint)native.Length, t, &ptr);
        }

        Interop.Check(status);
        return new RestrictionSet(this, new RestrictionsHandle((nint)ptr));
    }

    /// <summary>Ruta entre dos nodos por su ID OSM.</summary>
    /// <exception cref="AlertaException">Con <see cref="AlertaErrorCode.UnknownNode"/> si un nodo no está en el grafo.</exception>
    public RouteResult RouteNodes(
        long fromOsm,
        long toOsm,
        RoutingAlgorithm algorithm = RoutingAlgorithm.Dijkstra,
        RestrictionSet? restrictions = null)
    {
        using var g = new Lease(_handle);
        using var r = new Lease(restrictions?.Handle);
        N.AlertaRoute* route = null;
        var status = N.NativeMethods.alerta_route_nodes(
            (N.AlertaGraph*)g.Pointer,
            fromOsm,
            toOsm,
            (N.AlertaRestrictions*)r.Pointer,
            (uint)algorithm,
            &route);
        return TakeRoute(status, route);
    }

    /// <summary>
    /// Ruta entre dos puntos ajustados a la red a <paramref name="maxSnapCm"/> o menos,
    /// con los tramos de acceso. Si un extremo queda fuera de la red,
    /// <see cref="RouteResult.NearestCm"/> da su distancia al tramo más cercano.
    /// </summary>
    public RouteResult RoutePoints(
        Coord from,
        Coord to,
        uint maxSnapCm,
        RoutingAlgorithm algorithm = RoutingAlgorithm.Dijkstra,
        RestrictionSet? restrictions = null)
    {
        using var g = new Lease(_handle);
        using var r = new Lease(restrictions?.Handle);
        N.AlertaRoute* route = null;
        N.AlertaOffNetwork off;
        var status = N.NativeMethods.alerta_route_points(
            (N.AlertaGraph*)g.Pointer,
            Interop.ToNative(from),
            Interop.ToNative(to),
            maxSnapCm,
            (N.AlertaRestrictions*)r.Pointer,
            (uint)algorithm,
            &route,
            &off);
        return TakeRoute(status, route, off.has_nearest != 0 ? off.nearest_cm : null);
    }

    /// <summary>Ajusta <paramref name="point"/> al tramo más cercano a <paramref name="maxDistanceCm"/> o menos.</summary>
    public SnapResult Snap(Coord point, uint maxDistanceCm)
    {
        using var g = new Lease(_handle);
        N.AlertaSnap s;
        var status = N.NativeMethods.alerta_snap(
            (N.AlertaGraph*)g.Pointer, Interop.ToNative(point), maxDistanceCm, &s);
        return status switch
        {
            N.AlertaStatus.Ok => new SnapResult(
                SnapStatus.Ok,
                new Snap(
                    s.segment_id,
                    s.edge_from_osm,
                    s.edge_to_osm,
                    s.offset_cm,
                    s.distance_cm,
                    new Coord(s.snapped_lat_e7, s.snapped_lon_e7)),
                null),
            N.AlertaStatus.FueraDeRed => new SnapResult(
                SnapStatus.FueraDeRed, null, s.has_nearest != 0 ? s.nearest_cm : null),
            _ => throw Interop.Error(status),
        };
    }

    /// <summary>
    /// Costo mínimo (ms) por celda H3 desde nodos (ID OSM) y puntos de origen ajustados a
    /// <paramref name="maxSnapCm"/> o menos, ordenado por celda.
    /// </summary>
    /// <exception cref="AlertaException">Con <see cref="AlertaErrorCode.FueraDeRed"/> si un punto de origen no se ajusta.</exception>
    public IReadOnlyList<CellAccess> Accessibility(
        IReadOnlyList<long> originsOsm,
        IReadOnlyList<Coord> originPoints,
        uint maxSnapCm = 0,
        RestrictionSet? restrictions = null,
        byte resolution = AccessH3Resolution)
    {
        ArgumentNullException.ThrowIfNull(originsOsm);
        ArgumentNullException.ThrowIfNull(originPoints);
        var ids = originsOsm.ToArray();
        var points = originPoints.Select(Interop.ToNative).ToArray();
        using var g = new Lease(_handle);
        using var r = new Lease(restrictions?.Handle);
        N.AlertaCellArray* cells = null;
        N.AlertaStatus status;
        fixed (long* pi = ids)
        fixed (N.AlertaCoord* pp = points)
        {
            status = N.NativeMethods.alerta_accessibility(
                (N.AlertaGraph*)g.Pointer,
                pi,
                (nuint)ids.Length,
                pp,
                (nuint)points.Length,
                maxSnapCm,
                (N.AlertaRestrictions*)r.Pointer,
                resolution,
                &cells);
        }

        Interop.Check(status);
        try
        {
            var result = new CellAccess[checked((int)cells->len)];
            for (var i = 0; i < result.Length; i++)
            {
                var c = cells->items[i];
                result[i] = new CellAccess(c.cell, c.reachable != 0 ? c.min_cost_ms : null);
            }

            return result;
        }
        finally
        {
            N.NativeMethods.alerta_cells_free(cells);
        }
    }

    /// <summary>
    /// DBSCAN sobre puntos WGS84 medidos en UTM 20S: grupo de cada punto o <c>null</c> (ruido).
    /// </summary>
    public static IReadOnlyList<uint?> Dbscan(IReadOnlyList<Coord> points, double epsM, uint minPoints)
    {
        ArgumentNullException.ThrowIfNull(points);
        var native = points.Select(Interop.ToNative).ToArray();
        var labels = new long[native.Length];
        N.AlertaStatus status;
        fixed (N.AlertaCoord* p = native)
        fixed (long* l = labels)
        {
            status = N.NativeMethods.alerta_dbscan(p, (nuint)native.Length, epsM, minPoints, l);
        }

        Interop.Check(status);
        return labels.Select(x => x < 0 ? (uint?)null : (uint)x).ToArray();
    }

    /// <inheritdoc/>
    public void Dispose() => _handle.Dispose();

    private static RouteResult TakeRoute(N.AlertaStatus status, N.AlertaRoute* route, uint? nearestCm = null)
    {
        switch (status)
        {
            case N.AlertaStatus.Ok:
                try
                {
                    return new RouteResult(RouteStatus.Ok, ReadRoute(route));
                }
                finally
                {
                    N.NativeMethods.alerta_route_free(route);
                }

            case N.AlertaStatus.SinRuta:
                return new RouteResult(RouteStatus.SinRuta, null);
            case N.AlertaStatus.OrigenFueraDeRed:
                return new RouteResult(RouteStatus.OrigenFueraDeRed, null, nearestCm);
            case N.AlertaStatus.DestinoFueraDeRed:
                return new RouteResult(RouteStatus.DestinoFueraDeRed, null, nearestCm);
            default:
                throw Interop.Error(status);
        }
    }

    private static Route ReadRoute(N.AlertaRoute* r)
    {
        var nodes = new ReadOnlySpan<long>(r->nodes_osm, checked((int)r->nodes_len)).ToArray();
        var segments = new ReadOnlySpan<long>(r->segments, checked((int)r->segments_len)).ToArray();
        var geometry = new Coord[checked((int)r->geometry_len)];
        for (var i = 0; i < geometry.Length; i++)
        {
            geometry[i] = new Coord(r->geometry[i].lat_e7, r->geometry[i].lon_e7);
        }

        var traversed = new TraversedSegment[checked((int)r->traversed_len)];
        for (var i = 0; i < traversed.Length; i++)
        {
            var t = r->traversed[i];
            traversed[i] = new TraversedSegment(t.segment_id, t.from_osm, t.to_osm);
        }

        return new Route(
            nodes, segments, Leg(r->start), Leg(r->end), r->cost_ms, r->length_cm, geometry, traversed);
    }

    private static AccessLeg? Leg(N.AlertaLeg l) =>
        l.present != 0 ? new AccessLeg(l.segment_id, l.length_cm, l.cost_ms) : null;
}

/// <summary>
/// Restricciones resueltas para un grafo y un instante. Usarlas con otro grafo lanza
/// <see cref="AlertaException"/> con <see cref="AlertaErrorCode.GraphMismatch"/>.
/// </summary>
public sealed unsafe class RestrictionSet : IDisposable
{
    private readonly RestrictionsHandle _handle;

    internal RestrictionSet(AlertaGraph graph, RestrictionsHandle handle)
    {
        Graph = graph;
        _handle = handle;
    }

    /// <summary>Grafo para el que se resolvieron.</summary>
    public AlertaGraph Graph { get; }

    internal RestrictionsHandle Handle => _handle;

    /// <summary><c>IdTramo</c> de restricciones que no están en el grafo (se ignoran).</summary>
    public IReadOnlyList<long> UnknownSegments
    {
        get
        {
            using var r = new Lease(_handle);
            nuint len;
            var ptr = N.NativeMethods.alerta_restrictions_unknown_segments(
                (N.AlertaRestrictions*)r.Pointer, &len);
            if (ptr == null)
            {
                throw Interop.Error(N.AlertaStatus.NullArgument);
            }

            return new ReadOnlySpan<long>(ptr, checked((int)len)).ToArray();
        }
    }

    /// <inheritdoc/>
    public void Dispose() => _handle.Dispose();
}
