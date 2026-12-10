using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// Retention of <c>dbo.LluviaHoraria</c> (T55 follow-up, L137): the hourly job deletes the hours older than
/// <c>AlertaLluvia__RetencionHorariaDias</c> (default 30, from 1 to 3650) and never touches the C4 / C6 windows.
/// </summary>
public sealed class ClimaRetencionTests
{
    private static readonly DateTimeOffset T0 = DateTimeOffset.Parse("2026-12-10T15:00:00Z");

    private static AlertaLluviaOptions Opciones(string? dias) =>
        AlertaLluviaOptions.From(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["AlertaLluvia:RetencionHorariaDias"] = dias }).Build());

    [Theory]
    [InlineData(null, 30)]
    [InlineData("", 30)]
    [InlineData("1", 1)]
    [InlineData("90", 90)]
    [InlineData("3650", 3650)]
    [InlineData("0", 30)]
    [InlineData("-5", 30)]
    [InlineData("3651", 30)]
    [InlineData("x", 30)]
    [InlineData("1.5", 30)]
    public void Retention_is_30_days_by_default_and_from_1_to_3650(string? valor, int dias)
    {
        var options = Opciones(valor);

        Assert.Equal(dias, options.RetencionHorariaDias);
        Assert.Equal(T0.AddDays(-dias), options.CorteRetencionHoraria(T0));
    }

    [Fact]
    public void The_shortest_retention_keeps_the_forecast_and_timeline_windows()
    {
        var corte = Opciones("1").CorteRetencionHoraria(T0);

        // C4 reads after ahora − 6 h; C6 reads at most 6 h back.
        Assert.True(corte < PronosticoLluvia.Ventana(T0).Desde);
        Assert.True(corte < T0 - VentanaSala.Maxima);
    }

    [Fact]
    public async Task The_purge_asks_the_repository_to_delete_the_hours_before_the_cutoff()
    {
        var serie = new InMemoryLluviaHoraria();
        await serie.GuardarAsync(T0, [
            new HoraLluvia(T0.AddDays(-2).AddHours(-1), 4m, true),
            new HoraLluvia(T0.AddDays(-2), 3m, true),
            new HoraLluvia(T0.AddHours(-5), 2m, true),
            new HoraLluvia(T0.AddHours(11), 1m, false)
        ], default);
        var retencion = new RetencionLluviaHoraria(serie, Opciones("2"), new ManualTime(T0));

        var borradas = await retencion.PurgarAsync(CancellationToken.None);

        Assert.Equal([T0.AddDays(-2)], serie.Cortes);
        Assert.Equal(1, borradas);
        // The hour exactly at the cutoff stays, like every hour of the C4 window.
        Assert.Equal([T0.AddDays(-2), T0.AddHours(-5), T0.AddHours(11)], serie.Horas.Keys.Order());
        var pronostico = PronosticoLluvia.Construir(await serie.ListarAsync(T0.AddHours(-6), T0.AddHours(12), default), [], T0);
        Assert.Equal([T0.AddHours(-5), T0.AddHours(11)], pronostico.Horas.Select(h => h.Hora));
    }

    [Fact]
    public async Task The_rain_module_registers_the_retention_with_its_options()
    {
        var serie = new InMemoryLluviaHoraria();
        var host = await CuadrillasHost.StartAsync(services: s =>
        {
            var repo = new AlertaLluviaTests.InMemoryAlertaLluvia();
            s.AddSingleton<IOpenMeteoClient>(new AlertaLluviaTests.FakeOpenMeteo());
            s.AddSingleton<IAlertaLluviaRepository>(repo);
            s.AddSingleton<IRedDrenajeRepository>(repo);
            s.AddSingleton<ILluviaHorariaRepository>(serie);
            s.AddSingleton<ISusceptibilidadRepository>(new AlertaLluviaTests.FakeSusceptibilidad([]));
            s.AddAlertaLluvia(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AlertaLluvia:IntervaloSondeoSegundos"] = "0",
                ["AlertaLluvia:RetencionHorariaDias"] = "7"
            }).Build());
        }, extraMap: app => app.MapAlertaLluvia());
        await using var _h = host;
        var ahora = host.Incidentes.Reloj.Now;

        await host.Incidentes.Host.App.Services.GetRequiredService<RetencionLluviaHoraria>().PurgarAsync(CancellationToken.None);

        Assert.Equal([ahora.AddDays(-7)], serie.Cortes);
    }
}
