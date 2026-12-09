using Microsoft.Extensions.Configuration;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// The TEMPORARY distance approximation of the H3 k-ring disk (until the native gridDisk is wired), over the real h3o
/// cells of <see cref="NativeH3Indexer"/>, and the notification options.
/// </summary>
public sealed class VecindadH3Tests
{
    private static readonly (double Lat, double Lon) Plaza = (-17.78365, -63.18215);
    private static readonly NativeH3Indexer H3 = new();

    private static ulong Celda((double Lat, double Lon) p) => H3.Cell(p.Lat, p.Lon, 9)!.Value;
    private static (double, double) AlEste((double Lat, double Lon) p, double metros) => (p.Lat, p.Lon + metros / (111_320 * Math.Cos(p.Lat * Math.PI / 180)));

    [Fact]
    public void With_zero_rings_the_zone_is_only_the_own_cell()
    {
        var vecindad = new VecindadH3AproximadaTemporal(H3);

        Assert.Equal([Celda(Plaza)], vecindad.Disk(Plaza.Lat, Plaza.Lon, 0));
        Assert.Equal([Celda(Plaza)], vecindad.Disk(Celda(Plaza), 0));
        Assert.Throws<NotSupportedException>(() => vecindad.Disk(Celda(Plaza), 1));
    }

    [Fact]
    public void One_ring_reaches_the_neighbouring_cells_and_not_a_kilometre_away()
    {
        var vecindad = new VecindadH3AproximadaTemporal(H3);

        var zona = vecindad.Disk(Plaza.Lat, Plaza.Lon, 1);

        Assert.Contains(Celda(Plaza), zona);
        Assert.Contains(Celda(AlEste(Plaza, 300)), zona);
        Assert.DoesNotContain(Celda(AlEste(Plaza, 1000)), zona);
        Assert.InRange(zona.Count, 4, 13); // about the 7 cells of an exact 1-ring disk
        Assert.Contains(Celda(AlEste(Plaza, 1000)), vecindad.Disk(Plaza.Lat, Plaza.Lon, 3));
    }

    [Fact]
    public void Options_come_from_the_documented_configuration_names_and_out_of_range_values_fall_back()
    {
        var options = NotificacionOptions.From(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Lugares:MaxPorCuenta"] = "3",
            ["Notificaciones:AnillosH3"] = "2",
            ["Notificaciones:LoteCuentas"] = "100"
        }).Build());
        var fuera = NotificacionOptions.From(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Lugares:MaxPorCuenta"] = "0",
            ["Notificaciones:AnillosH3"] = "9",
            ["Notificaciones:LoteCuentas"] = "x"
        }).Build());

        Assert.Equal((3, 2, 100), (options.MaxLugaresPorCuenta, options.AnillosH3, options.LoteCuentas));
        Assert.Equal((10, 1, 500), (fuera.MaxLugaresPorCuenta, fuera.AnillosH3, fuera.LoteCuentas));
        Assert.Equal(0, NotificacionOptions.From(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Notificaciones:AnillosH3"] = "0" }).Build()).AnillosH3);
    }
}
