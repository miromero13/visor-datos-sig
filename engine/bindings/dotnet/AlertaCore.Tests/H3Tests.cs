using Xunit;

namespace AlertaCore.Tests;

/// <summary>
/// <see cref="AlertaH3.Cell"/> y <see cref="AlertaH3.GridDisk"/>: mismos resultados que <c>h3o</c>
/// en el motor, sin grafo cargado.
/// </summary>
public sealed class H3Tests
{
    // Plaza 24 de Septiembre (−17.7834, −63.1821). Mismos valores que la prueba de Rust
    // `h3_cell_reference_values_for_plaza_24_de_septiembre` en `engine/alerta-ffi/src/lib.rs`.
    private const double PlazaLat = -17.7834;
    private const double PlazaLon = -63.1821;

    [Theory]
    [InlineData((byte)7, 0x0878_b221_a4ff_ffffUL)]
    [InlineData((byte)9, 0x0898_b221_a42f_ffffUL)]
    public void PlazaCellsMatchRustReference(byte resolution, ulong expected)
    {
        Assert.Equal(expected, AlertaH3.Cell(PlazaLat, PlazaLon, resolution));
    }

    [Fact]
    public void InvalidResolutionThrowsInvalidArgument()
    {
        var e = Assert.Throws<AlertaException>(() => AlertaH3.Cell(PlazaLat, PlazaLon, 16));
        Assert.Equal(AlertaErrorCode.InvalidArgument, e.Code);
        Assert.Contains("resolución", e.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(90.0000001, 0.0)]
    [InlineData(-91.0, 0.0)]
    [InlineData(0.0, 180.0000001)]
    [InlineData(0.0, -300.0)]
    [InlineData(double.NaN, 0.0)]
    [InlineData(0.0, double.PositiveInfinity)]
    public void OutOfRangeCoordinatesThrowInvalidCoord(double lat, double lon)
    {
        var e = Assert.Throws<AlertaException>(() => AlertaH3.Cell(lat, lon, 9));
        Assert.Equal(AlertaErrorCode.InvalidCoord, e.Code);
    }

    [Fact]
    public void RangeLimitsAreValid()
    {
        Assert.NotEqual(0UL, AlertaH3.Cell(90.0, 180.0, 0));
        Assert.NotEqual(0UL, AlertaH3.Cell(-90.0, -180.0, 15));
    }

    // Celda de la Plaza en resolución 9 y sus discos ordenados. Mismos valores que
    // `PLAZA_DISK_K1`/`PLAZA_DISK_K2` en `engine/alerta-ffi/src/lib.rs` (comprobados
    // allí contra `h3o`).
    private const ulong PlazaRes9 = 0x0898_b221_a42f_ffffUL;

    private static readonly ulong[] PlazaDiskK1 =
    [
        0x0898_b221_a093_ffffUL, 0x0898_b221_a097_ffffUL, 0x0898_b221_a423_ffffUL,
        0x0898_b221_a427_ffffUL, 0x0898_b221_a42b_ffffUL, 0x0898_b221_a42f_ffffUL,
        0x0898_b221_a55b_ffffUL,
    ];

    private static readonly ulong[] PlazaDiskK2 =
    [
        0x0898_b221_a083_ffffUL, 0x0898_b221_a087_ffffUL, 0x0898_b221_a093_ffffUL,
        0x0898_b221_a097_ffffUL, 0x0898_b221_a09b_ffffUL, 0x0898_b221_a423_ffffUL,
        0x0898_b221_a427_ffffUL, 0x0898_b221_a42b_ffffUL, 0x0898_b221_a42f_ffffUL,
        0x0898_b221_a433_ffffUL, 0x0898_b221_a437_ffffUL, 0x0898_b221_a43b_ffffUL,
        0x0898_b221_a467_ffffUL, 0x0898_b221_a477_ffffUL, 0x0898_b221_a543_ffffUL,
        0x0898_b221_a54b_ffffUL, 0x0898_b221_a553_ffffUL, 0x0898_b221_a55b_ffffUL,
        0x0898_b221_a5cb_ffffUL,
    ];

    [Fact]
    public void GridDiskK0IsOnlyTheCell()
    {
        Assert.Equal([PlazaRes9], AlertaH3.GridDisk(PlazaRes9, 0));
    }

    [Fact]
    public void PlazaGridDiskMatchesRustReference()
    {
        var k1 = AlertaH3.GridDisk(PlazaRes9, 1);
        var k2 = AlertaH3.GridDisk(PlazaRes9, 2);
        Assert.Equal(7, k1.Count);
        Assert.Equal(19, k2.Count);
        Assert.Equal(PlazaDiskK1, k1);
        Assert.Equal(PlazaDiskK2, k2);
        Assert.Equal(PlazaRes9, AlertaH3.Cell(PlazaLat, PlazaLon, 9));
    }

    [Fact]
    public void GridDiskAtMaximumKHas331Cells()
    {
        var disk = AlertaH3.GridDisk(PlazaRes9, AlertaH3.GridDiskMaxK);
        Assert.Equal(10, AlertaH3.GridDiskMaxK);
        Assert.Equal(331, disk.Count);
        Assert.Equal(disk.Order(), disk);
    }

    [Theory]
    [InlineData(0UL)]
    [InlineData(ulong.MaxValue)]
    [InlineData(0x8898_b221_a42f_ffffUL)]
    public void InvalidCellThrowsInvalidCell(ulong cell)
    {
        var e = Assert.Throws<AlertaException>(() => AlertaH3.GridDisk(cell, 1));
        Assert.Equal(AlertaErrorCode.InvalidCell, e.Code);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(11)]
    [InlineData(int.MaxValue)]
    public void OutOfRangeKThrowsInvalidArgument(int k)
    {
        var e = Assert.Throws<AlertaException>(() => AlertaH3.GridDisk(PlazaRes9, k));
        Assert.Equal(AlertaErrorCode.InvalidArgument, e.Code);
        Assert.Contains("k", e.Message, StringComparison.Ordinal);
    }
}
