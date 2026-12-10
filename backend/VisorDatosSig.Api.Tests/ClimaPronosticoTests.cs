using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>In-memory dbo.LluviaHoraria with the semantics of SqlLluviaHorariaRepository (one row per hour, last poll wins).</summary>
internal sealed class InMemoryLluviaHoraria : ILluviaHorariaRepository
{
    private readonly object sync = new();
    public Dictionary<DateTimeOffset, HoraLluvia> Horas { get; } = new();
    public DateTimeOffset? UltimaLectura { get; set; }
    public Exception? Falla { get; set; }

    public Task GuardarAsync(DateTimeOffset leidaEn, IReadOnlyList<HoraLluvia> horas, CancellationToken cancellationToken)
    {
        if (Falla is not null) throw Falla;
        lock (sync)
        {
            foreach (var h in horas) Horas[h.Hora] = h;
            if (UltimaLectura is null || leidaEn > UltimaLectura) UltimaLectura = leidaEn;
        }
        return Task.CompletedTask;
    }

    public Task<SerieLluvia> ListarAsync(DateTimeOffset desde, DateTimeOffset hasta, CancellationToken cancellationToken)
    {
        lock (sync)
            return Task.FromResult(new SerieLluvia(UltimaLectura, Horas.Values.Where(h => h.Hora >= desde && h.Hora <= hasta).OrderBy(h => h.Hora).ToList()));
    }

    /// <summary>Every cutoff the retention asked for, in order.</summary>
    public List<DateTimeOffset> Cortes { get; } = [];

    public Task<int> BorrarAnterioresAsync(DateTimeOffset antes, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            Cortes.Add(antes);
            var viejas = Horas.Keys.Where(h => h < antes).ToList();
            foreach (var h in viejas) Horas.Remove(h);
            return Task.FromResult(viejas.Count);
        }
    }
}

/// <summary>S30 C4: <c>GET /api/public/clima/pronostico</c> from the hourly Open-Meteo series stored at each poll.</summary>
public sealed class ClimaPronosticoTests
{
    private static readonly DateTimeOffset T0 = DateTimeOffset.Parse("2026-12-10T15:00:00Z");

    // ---- Parsing and building (no host) ----

    [Fact]
    public void The_parser_keeps_every_real_hour_and_skips_missing_values()
    {
        using var doc = JsonDocument.Parse("""
            { "hourly": {
                "time": ["2026-12-10T13:00", "2026-12-10T14:00", "2026-12-10T15:00", "2026-12-10T16:00", "2026-12-10T17:00", "x"],
                "precipitation": [1.5, null, 0.0, 12.4, 3.6, 9] } }
            """);

        var lectura = OpenMeteoHttpClient.Parsear(doc.RootElement, T0);

        Assert.Equal(
            [(T0.AddHours(-2), 1.5m, true), (T0, 0.0m, true), (T0.AddHours(1), 12.4m, false), (T0.AddHours(2), 3.6m, false)],
            lectura.Horas!.Select(h => (h.Hora, h.PrecipitacionMm, h.Observada)));
        // Totals are unchanged.
        Assert.Equal((1.5m, 16.0m, 12.4m), (lectura.LluviaObservadaMm, lectura.PrecipitacionMm, lectura.PrecipitacionMaxHorariaMm));
    }

    [Fact]
    public void The_forecast_keeps_the_last_6_hours_and_the_next_12()
    {
        var horas = Enumerable.Range(-10, 20).Select(i => new HoraLluvia(T0.AddHours(i), i, i <= 0)).ToList();
        var serie = new SerieLluvia(T0.AddMinutes(-5), horas);

        var pronostico = PronosticoLluvia.Construir(serie, [], T0);

        Assert.Equal(T0.AddMinutes(-5), pronostico.GeneradoEn);
        Assert.Equal(Enumerable.Range(-5, 15).Select(i => T0.AddHours(i)), pronostico.Horas.Select(h => h.Hora));
        Assert.Null(pronostico.UmbralMmHora);
        Assert.Equal(PronosticoLluvia.Ventana(T0), (T0.AddHours(-6), T0.AddHours(12)));
    }

    [Fact]
    public void The_hourly_threshold_is_the_lowest_calibrated_level_with_a_one_hour_window()
    {
        var sinCalibrar = new UmbralAlertaLluvia(NivelesAlertaLluvia.Amarilla, 1, null, 1, null, null, null, null);
        var ventana24 = new UmbralAlertaLluvia(NivelesAlertaLluvia.Amarilla, 1, 40m, 24, "Serie SENAMHI 2010-2025", null, null, null);
        var naranja1h = new UmbralAlertaLluvia(NivelesAlertaLluvia.Naranja, 2, 25m, 1, "Serie SENAMHI 2010-2025", null, null, null);
        var roja1h = new UmbralAlertaLluvia(NivelesAlertaLluvia.Roja, 3, 40m, 1, "Serie SENAMHI 2010-2025", null, null, null);

        Assert.Null(PronosticoLluvia.UmbralHorario([sinCalibrar]));
        Assert.Null(PronosticoLluvia.UmbralHorario([ventana24]));
        Assert.Equal(25m, PronosticoLluvia.UmbralHorario([ventana24, roja1h, naranja1h]));
    }

    // ---- Endpoint and poll ----

    private static async Task<(CuadrillasHost Host, AlertaLluviaTests.FakeOpenMeteo Meteo, InMemoryLluviaHoraria Serie)> StartAsync()
    {
        var meteo = new AlertaLluviaTests.FakeOpenMeteo();
        var repo = new AlertaLluviaTests.InMemoryAlertaLluvia();
        var serie = new InMemoryLluviaHoraria();
        var host = await CuadrillasHost.StartAsync(services: s =>
        {
            s.AddSingleton<IOpenMeteoClient>(meteo);
            s.AddSingleton<IAlertaLluviaRepository>(repo);
            s.AddSingleton<IRedDrenajeRepository>(repo);
            s.AddSingleton<ILluviaHorariaRepository>(serie);
            s.AddSingleton<ISusceptibilidadRepository>(new AlertaLluviaTests.FakeSusceptibilidad([]));
            s.AddAlertaLluvia(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["AlertaLluvia:IntervaloSondeoSegundos"] = "0" }).Build());
        }, extraMap: app => app.MapAlertaLluvia());
        return (host, meteo, serie);
    }

    [Fact]
    public async Task Before_any_poll_the_forecast_is_empty_and_public()
    {
        var (host, _, _) = await StartAsync();
        await using var _h = host;

        var response = await host.Incidentes.Get(null, "/api/public/clima/pronostico");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = await IncidentesHost.Data(response);
        Assert.Equal(JsonValueKind.Null, data.GetProperty("generadoEn").ValueKind);
        Assert.Equal("Open-Meteo", data.GetProperty("fuente").GetString());
        Assert.Equal(JsonValueKind.Null, data.GetProperty("umbralMmHora").ValueKind);
        Assert.Empty(data.GetProperty("horas").EnumerateArray());
    }

    [Fact]
    public async Task Each_poll_stores_the_hourly_series_and_the_forecast_serves_it()
    {
        var (host, meteo, serie) = await StartAsync();
        await using var _h = host;
        var (admin, _) = await host.Incidentes.ConRoles(RolesAlerta.Administrador);
        var ahora = host.Incidentes.Reloj.Now;
        var hora = new DateTimeOffset(ahora.Year, ahora.Month, ahora.Day, ahora.Hour, 0, 0, TimeSpan.Zero);
        var horas = Enumerable.Range(-8, 24).Select(i => new HoraLluvia(hora.AddHours(i), i < 0 ? 1.5m : 0.25m, i <= 0)).ToList();
        meteo.Siguiente = new LecturaOpenMeteo(ahora, AlertaLluviaOptions.FuenteOpenMeteo, 10m, 3m, 0.25m, horas);

        Assert.Equal(HttpStatusCode.OK, (await host.Incidentes.Host.Send(HttpMethod.Post, "/api/admin/clima/sondear", admin)).StatusCode);
        Assert.Equal(24, serie.Horas.Count);

        var data = await IncidentesHost.Data(await host.Incidentes.Get(null, "/api/public/clima/pronostico"));
        Assert.Equal(ahora, data.GetProperty("generadoEn").GetDateTimeOffset());
        var servidas = data.GetProperty("horas").EnumerateArray().ToList();
        Assert.All(servidas, h => Assert.InRange(h.GetProperty("hora").GetDateTimeOffset(), ahora.AddHours(-6), ahora.AddHours(12)));
        Assert.Equal(horas.Where(h => h.Hora > ahora.AddHours(-6) && h.Hora <= ahora.AddHours(12)).Select(h => (h.Hora, h.PrecipitacionMm, h.Observada)),
            servidas.Select(h => (h.GetProperty("hora").GetDateTimeOffset(), h.GetProperty("precipitacionMm").GetDecimal(), h.GetProperty("observada").GetBoolean())));
    }

    [Fact]
    public async Task A_failure_storing_the_series_is_logged_and_the_poll_still_succeeds()
    {
        var (host, meteo, serie) = await StartAsync();
        await using var _h = host;
        var (admin, _) = await host.Incidentes.ConRoles(RolesAlerta.Administrador);
        var ahora = host.Incidentes.Reloj.Now;
        serie.Falla = new InvalidOperationException("sin base");
        meteo.Siguiente = new LecturaOpenMeteo(ahora, AlertaLluviaOptions.FuenteOpenMeteo, 1m, 2m, 1m, [new HoraLluvia(ahora.AddHours(1), 2m, false)]);

        var response = await host.Incidentes.Host.Send(HttpMethod.Post, "/api/admin/clima/sondear", admin);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(serie.Horas);
    }
}
