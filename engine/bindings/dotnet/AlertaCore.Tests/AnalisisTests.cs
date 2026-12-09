using Xunit;

namespace AlertaCore.Tests;

/// <summary>
/// <see cref="AlertaH3.CellBoundary"/> y <see cref="AlertaStats.GiStar"/> (T25): mismos resultados que las
/// pruebas de Rust de <c>engine/alerta-ffi/src/lib.rs</c>.
/// </summary>
public sealed class AnalisisTests
{
    private const ulong PlazaRes9 = 0x0898_b221_a42f_ffffUL;

    [Fact]
    public void CellBoundaryOfPlazaHasSixVerticesAroundItsCenter()
    {
        var (center, vertices) = AlertaH3.CellBoundary(PlazaRes9);
        Assert.Equal(6, vertices.Count);
        // El centro vuelve a caer en la celda y cada vértice está a menos de ~250 m del centro.
        Assert.Equal(PlazaRes9, AlertaH3.Cell(center.LatE7 / 1e7, center.LonE7 / 1e7, 9));
        Assert.All(vertices, v =>
        {
            Assert.InRange(Math.Abs(v.LatE7 - center.LatE7), 1, 30_000);
            Assert.InRange(Math.Abs(v.LonE7 - center.LonE7), 0, 30_000);
        });
    }

    [Fact]
    public void CellBoundaryRejectsAnInvalidCell()
    {
        var e = Assert.Throws<AlertaException>(() => AlertaH3.CellBoundary(0));
        Assert.Equal(AlertaErrorCode.InvalidCell, e.Code);
    }

    [Fact]
    public void GiStarHandComputedSevenCellsSortedByCell()
    {
        // Centro con 10 reportes y su primer anillo en 0: centro sin z (todas vecinas), anillo z = √3/2.
        var disk = AlertaH3.GridDisk(PlazaRes9, 1).Reverse().ToArray();
        var values = disk.Select(c => (c, c == PlazaRes9 ? 10.0 : 0.0)).ToArray();
        var result = AlertaStats.GiStar(values, 1);
        Assert.Equal(7, result.Count);
        Assert.Equal(result.Select(r => r.Cell).Order(), result.Select(r => r.Cell));
        var center = Assert.Single(result, r => r.Cell == PlazaRes9);
        Assert.Equal(7u, center.Neighbors);
        Assert.Null(center.Z);
        Assert.Null(center.P);
        Assert.All(result.Where(r => r.Cell != PlazaRes9), r =>
        {
            Assert.Equal(4u, r.Neighbors);
            Assert.Equal(0.0, r.Value);
            Assert.InRange(Math.Abs(r.Z!.Value - Math.Sqrt(3) / 2), 0, 1e-12);
            Assert.InRange(Math.Abs(r.P!.Value - 0.3864760), 0, 1e-6);
        });
    }

    [Fact]
    public void GiStarRejectsInvalidInput()
    {
        Assert.Equal(AlertaErrorCode.InvalidArgument, Assert.Throws<AlertaException>(() => AlertaStats.GiStar([(PlazaRes9, 1.0)], 1)).Code);
        Assert.Equal(AlertaErrorCode.InvalidCell, Assert.Throws<AlertaException>(() => AlertaStats.GiStar([(PlazaRes9, 1.0), (0UL, 2.0)], 1)).Code);
        Assert.Equal(AlertaErrorCode.InvalidArgument, Assert.Throws<AlertaException>(() => AlertaStats.GiStar([(PlazaRes9, 1.0), (PlazaRes9, 2.0)], 1)).Code);
        Assert.Equal(AlertaErrorCode.InvalidArgument, Assert.Throws<AlertaException>(() => AlertaStats.GiStar(AlertaH3.GridDisk(PlazaRes9, 1).Select(c => (c, 1.0)).ToArray(), 11)).Code);
        Assert.Equal(AlertaErrorCode.InvalidArgument, Assert.Throws<AlertaException>(() => AlertaStats.GiStar(AlertaH3.GridDisk(PlazaRes9, 1).Select(c => (c, 1.0)).ToArray(), -1)).Code);
    }
}
