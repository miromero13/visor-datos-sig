using Xunit;

namespace AlertaCore.Tests;

/// <summary><see cref="AlertaH3.Cell"/>: misma celda que <c>h3o</c> en el motor, sin grafo cargado.</summary>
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
}
