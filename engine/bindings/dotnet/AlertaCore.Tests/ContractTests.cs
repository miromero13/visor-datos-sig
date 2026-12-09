using Xunit;

namespace AlertaCore.Tests;

/// <summary>Contrato del enlace: errores explícitos, estados y ciclo de vida de los handles.</summary>
public sealed class ContractTests
{
    private static string Fixture(string name)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "fixtures", "equivalence", name);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(name);
    }

    [Fact]
    public void InvalidGraphBytesThrowFormatError()
    {
        var e = Assert.Throws<AlertaException>(() => AlertaGraph.Load("NO-GRAFO-12345"u8));
        Assert.Equal(AlertaErrorCode.FormatError, e.Code);
        Assert.Contains("mágico", e.Message, StringComparison.Ordinal);

        var empty = Assert.Throws<AlertaException>(() => AlertaGraph.Load(ReadOnlySpan<byte>.Empty));
        Assert.Equal(AlertaErrorCode.FormatError, empty.Code);
    }

    [Fact]
    public void UnknownNodeAndBadPenaltyAreErrors()
    {
        using var g = AlertaGraph.Load(Fixture("dos_caminos.graph"));
        var unknown = Assert.Throws<AlertaException>(() => g.RouteNodes(50, 999_999));
        Assert.Equal(AlertaErrorCode.UnknownNode, unknown.Code);

        var bad = Assert.Throws<AlertaException>(() => g.Restrictions([Restriction.Penalizacion(60, 999, 0, 10)], 5));
        Assert.Equal(AlertaErrorCode.InvalidRestriction, bad.Code);

        var badKind = Assert.Throws<AlertaException>(() => g.Restrictions([new Restriction(60, (RestrictionKind)7, 0, 0, 10)], 5));
        Assert.Equal(AlertaErrorCode.InvalidArgument, badKind.Code);
    }

    [Fact]
    public void RestrictionsReportUnknownSegmentsAndRejectOtherGraph()
    {
        using var a = AlertaGraph.Load(Fixture("dos_caminos.graph"));
        using var b = AlertaGraph.Load(Fixture("dos_caminos.graph"));
        using var rs = a.Restrictions([Restriction.Bloqueo(60, 0, 10), Restriction.Bloqueo(777, 0, 10)], 5);
        Assert.Equal([777L], rs.UnknownSegments);

        var mismatch = Assert.Throws<AlertaException>(() => b.RouteNodes(50, 51, RoutingAlgorithm.Dijkstra, rs));
        Assert.Equal(AlertaErrorCode.GraphMismatch, mismatch.Code);

        var routed = a.RouteNodes(50, 51, RoutingAlgorithm.AStar, rs);
        Assert.Equal(RouteStatus.Ok, routed.Status);
        Assert.DoesNotContain(60L, routed.Route!.Segments);
    }

    [Fact]
    public void PointsOffNetworkAreExplicitStates()
    {
        using var g = AlertaGraph.Load(Fixture("grilla.graph"));
        var far = new Coord(-170_000_000, -630_000_000);
        var near = new Coord(-177_800_200, -631_796_000);
        var origin = g.RoutePoints(far, near, 5_000);
        var destination = g.RoutePoints(near, far, 5_000);
        Assert.Equal(RouteStatus.OrigenFueraDeRed, origin.Status);
        Assert.Equal(RouteStatus.DestinoFueraDeRed, destination.Status);
        var snap = g.Snap(far, 5_000);
        Assert.Equal(SnapStatus.FueraDeRed, snap.Status);
        Assert.NotNull(snap.NearestCm);
        Assert.Equal(snap.NearestCm, origin.NearestCm);
        Assert.Equal(snap.NearestCm, destination.NearestCm);
        var found = g.RoutePoints(near, near, 5_000);
        Assert.Equal(RouteStatus.Ok, found.Status);
        Assert.Null(found.NearestCm);
        Assert.Equal(g.Snap(near, 5_000).Snap!.Value.Snapped, Assert.Single(found.Route!.Geometry));

        var invalid = Assert.Throws<AlertaException>(() => g.Snap(new Coord(950_000_000, 0), 5_000));
        Assert.Equal(AlertaErrorCode.InvalidCoord, invalid.Code);

        var access = Assert.Throws<AlertaException>(() => g.Accessibility([], [far], 5_000));
        Assert.Equal(AlertaErrorCode.FueraDeRed, access.Code);

        var res = Assert.Throws<AlertaException>(() => g.Accessibility([1], [], 0, null, 16));
        Assert.Equal(AlertaErrorCode.InvalidArgument, res.Code);
    }

    [Fact]
    public void DisposedGraphCannotBeUsed()
    {
        var g = AlertaGraph.Load(Fixture("topologia.graph"));
        var rs = g.Restrictions([], 0);
        g.Dispose();
        Assert.Throws<ObjectDisposedException>(() => g.RouteNodes(1, 5));

        // Las restricciones mantienen vivo el grafo nativo hasta liberarse.
        Assert.Empty(rs.UnknownSegments);
        rs.Dispose();
        Assert.Throws<ObjectDisposedException>(() => rs.UnknownSegments);
    }

    [Fact]
    public void ConcurrentQueriesShareOneGraph()
    {
        using var g = AlertaGraph.Load(Fixture("grilla.graph"));
        var expected = g.RouteNodes(1, 36).Route!.CostMs;
        var costs = new ulong[64];
        Parallel.For(0, costs.Length, i => costs[i] = g.RouteNodes(1, 36, (RoutingAlgorithm)(i % 2)).Route!.CostMs);
        Assert.All(costs, c => Assert.Equal(expected, c));
    }

    [Fact]
    public void NativeVersionIsReported() => Assert.False(string.IsNullOrEmpty(AlertaGraph.NativeVersion));
}
