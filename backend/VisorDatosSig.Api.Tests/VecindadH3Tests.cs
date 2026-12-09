using AlertaCore;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// The native H3 k-ring disk (<see cref="NativeH3Vecindad"/>, <c>alerta_h3_grid_disk</c> of alerta-ffi) over the
/// reference cells of <c>engine/README.md</c>, and the notification options.
/// </summary>
public sealed class VecindadH3Tests
{
    // engine/README.md: Plaza 24 de Septiembre (−17.7834, −63.1821) at resolution 9.
    private const ulong Plaza = 0x898b221a42fffffUL;

    [Fact]
    public void One_ring_is_the_exact_grid_disk_of_seven_cells_around_the_plaza()
    {
        var zona = new NativeH3Vecindad().Disk(Plaza, 1);

        Assert.Equal(7, zona.Count);
        Assert.Contains(Plaza, zona);
        Assert.Equal(0x898b221a093ffffUL, zona.Min());
        Assert.Equal(0x898b221a55bffffUL, zona.Max());
        Assert.Equal(AlertaH3.GridDisk(Plaza, 1), zona.Order().ToArray());
        Assert.Equal(Plaza, AlertaH3.Cell(-17.7834, -63.1821, 9));
    }

    [Fact]
    public void Two_rings_are_nineteen_cells_and_contain_the_first_ring()
    {
        var vecindad = new NativeH3Vecindad();

        var zona = vecindad.Disk(Plaza, 2);

        Assert.Equal(19, zona.Count);
        Assert.Equal(0x898b221a083ffffUL, zona.Min());
        Assert.Equal(0x898b221a5cbffffUL, zona.Max());
        Assert.True(vecindad.Disk(Plaza, 1).IsSubsetOf(zona));
    }

    [Fact]
    public void Zero_rings_is_only_the_own_cell_and_invalid_input_gives_an_empty_zone()
    {
        var vecindad = new NativeH3Vecindad();

        Assert.Equal([Plaza], vecindad.Disk(Plaza, 0));
        Assert.Empty(vecindad.Disk(0, 1));
        Assert.Empty(vecindad.Disk(Plaza, -1));
        Assert.Empty(vecindad.Disk(Plaza, AlertaH3.GridDiskMaxK + 1));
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
