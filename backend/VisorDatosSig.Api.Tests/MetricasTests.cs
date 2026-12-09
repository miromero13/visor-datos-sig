using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// T35: <c>GET /api/admin/metricas</c> (plan §8, D37, D41): operational metrics from our own data only, no personal data.
/// In-memory storage; the SQL queries are in <see cref="SqlMetricasRepository"/> (proven in CI).
/// </summary>
public sealed class MetricasTests
{
    private sealed class FakeMetricas : IMetricasRepository
    {
        public List<HechoIncidente> Incidentes { get; } = [];
        public List<ConteoRutas> Rutas { get; } = [];
        public List<ConteoOrdenes> Ordenes { get; } = [];
        public List<(DateTimeOffset Desde, DateTimeOffset Hasta)> Periodos { get; } = [];
        public Exception? Falla;

        public Task<MetricasCrudas> LeerAsync(DateTimeOffset desde, DateTimeOffset hasta, CancellationToken cancellationToken)
        {
            Periodos.Add((desde, hasta));
            if (Falla is not null) throw Falla;
            return Task.FromResult(new MetricasCrudas(
                Incidentes.Where(i => i.FechaReporte >= desde && i.FechaReporte < hasta).ToList(), Rutas.ToList(), Ordenes.ToList()));
        }
    }

    private static async Task<(IncidentesHost Host, FakeMetricas Datos, string Admin)> Start()
    {
        var datos = new FakeMetricas();
        var host = await IncidentesHost.StartAsync(extra: (s, _) =>
        {
            s.AddSingleton<IMetricasRepository>(datos);
            s.AddAlertaMetricas();
        }, extraMap: app => app.MapAlertaMetricas());
        var (admin, _) = await host.ConRoles(RolesAlerta.Administrador);
        return (host, datos, admin);
    }

    private static HechoIncidente Hecho(DateTimeOffset reporte, int idTipo, string estado, double? validar = null, double? derivar = null, double? cerrar = null) =>
        new(idTipo, estado, reporte, validar is null ? null : reporte.AddHours(validar.Value), derivar is null ? null : reporte.AddHours(derivar.Value), cerrar is null ? null : reporte.AddHours(cerrar.Value));

    [Fact]
    public async Task Only_administrators_read_the_metrics()
    {
        var (host, datos, _) = await Start();
        await using var _h = host;
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Get(null, "/api/admin/metricas")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Get(validador, "/api/admin/metricas")).StatusCode);
        Assert.Empty(datos.Periodos);
    }

    [Fact]
    public async Task Without_data_every_state_type_and_category_is_zero_and_no_figure_is_invented()
    {
        var (host, datos, admin) = await Start();
        await using var _h = host;
        var response = await host.Get(admin, "/api/admin/metricas");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = await IncidentesHost.Data(response);
        // Default window: the last 30 days up to now.
        Assert.Equal([(host.Reloj.Now.AddDays(-30), host.Reloj.Now)], datos.Periodos);
        Assert.Equal(host.Reloj.Now, data.GetProperty("periodo").GetProperty("hasta").GetDateTimeOffset());
        var incidentes = data.GetProperty("incidentes");
        Assert.Equal(0, incidentes.GetProperty("total").GetInt32());
        Assert.Equal(EstadosIncidente.Todos, incidentes.GetProperty("porEstado").EnumerateObject().Select(p => p.Name));
        Assert.All(incidentes.GetProperty("porEstado").EnumerateObject(), p => Assert.Equal(0, p.Value.GetInt32()));
        Assert.Equal(CategoriasIncidente.Todas, incidentes.GetProperty("porCategoria").EnumerateArray().Select(c => c.GetProperty("categoria").GetString()));
        var tipos = incidentes.GetProperty("porTipo").EnumerateArray().ToArray();
        Assert.Equal(15, tipos.Length);
        foreach (var medida in new[] { "horasHastaValidar", "horasHastaDerivar", "horasHastaResolver" })
        {
            var m = tipos[0].GetProperty(medida);
            Assert.Equal((0, JsonValueKind.Null, JsonValueKind.Null), (m.GetProperty("muestras").GetInt32(), m.GetProperty("p50").ValueKind, m.GetProperty("p90").ValueKind));
        }
        Assert.Equal(0, data.GetProperty("rutas").GetProperty("total").GetInt32());
        Assert.Empty(data.GetProperty("rutas").GetProperty("items").EnumerateArray());
        Assert.Equal(EstadosOrden.Todos, data.GetProperty("ordenesCuadrilla").GetProperty("porEstado").EnumerateObject().Select(p => p.Name));
        Assert.Equal(TiposOrden.Todos, data.GetProperty("ordenesCuadrilla").GetProperty("porTipo").EnumerateObject().Select(p => p.Name));
    }

    [Fact]
    public async Task Counts_and_observed_times_per_type_use_the_requested_window_D37_D41()
    {
        var (host, datos, admin) = await Start();
        await using var _h = host;
        var t = new DateTimeOffset(2026, 11, 10, 12, 0, 0, TimeSpan.Zero);
        datos.Incidentes.AddRange(
        [
            Hecho(t, 2, EstadosIncidente.Resuelto, validar: 1, cerrar: 10),
            Hecho(t.AddHours(1), 2, EstadosIncidente.Resuelto, validar: 2, cerrar: 20),
            Hecho(t.AddHours(2), 2, EstadosIncidente.Derivado, validar: 4, derivar: 5),
            Hecho(t.AddHours(3), 2, EstadosIncidente.Expirado, validar: 0.5, cerrar: 168),
            Hecho(t.AddHours(4), 6, EstadosIncidente.Pendiente),
            Hecho(t.AddHours(5), 13, EstadosIncidente.Rechazado, cerrar: 1),
            // Outside the window: not counted.
            Hecho(t.AddDays(-40), 6, EstadosIncidente.Pendiente),
        ]);
        datos.Rutas.AddRange([new("App", "grafo", "Ruta", 7), new("Web", "osrm", "SinRuta", 2)]);
        datos.Ordenes.AddRange([new("Correctiva", "Completada", 3), new("Preventiva", "Asignada", 1), new("Correctiva", "Asignada", 2)]);

        var response = await host.Get(admin, "/api/admin/metricas?desde=2026-11-01T00:00:00Z&hasta=2026-12-01T00:00:00Z");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = await IncidentesHost.Data(response);
        Assert.Equal([(new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero))], datos.Periodos);

        var incidentes = data.GetProperty("incidentes");
        Assert.Equal(6, incidentes.GetProperty("total").GetInt32());
        var porEstado = incidentes.GetProperty("porEstado");
        Assert.Equal((1, 0, 1, 2, 1, 1, 0), (porEstado.GetProperty("Pendiente").GetInt32(), porEstado.GetProperty("Validado").GetInt32(), porEstado.GetProperty("Derivado").GetInt32(),
            porEstado.GetProperty("Resuelto").GetInt32(), porEstado.GetProperty("Expirado").GetInt32(), porEstado.GetProperty("Rechazado").GetInt32(), porEstado.GetProperty("Fusionado").GetInt32()));
        Assert.Equal([4, 1, 0, 1], incidentes.GetProperty("porCategoria").EnumerateArray().Select(c => c.GetProperty("cantidad").GetInt32()));
        Assert.Equal("Agua y drenaje", incidentes.GetProperty("porCategoria")[0].GetProperty("nombre").GetString());

        var sumidero = incidentes.GetProperty("porTipo").EnumerateArray().Single(x => x.GetProperty("idTipo").GetInt32() == 2);
        Assert.Equal(("SumideroTapado", "Sumidero tapado", "AguaDrenaje", 4, 168),
            (sumidero.GetProperty("codigo").GetString(), sumidero.GetProperty("nombre").GetString(), sumidero.GetProperty("categoria").GetString(), sumidero.GetProperty("cantidad").GetInt32(), sumidero.GetProperty("vigenciaPorDefectoHoras").GetInt32()));
        // Validation times 0.5, 1, 2, 4 h: p50 = 1.5, p90 = 2 + 0.7 × 2 = 3.4 (linear interpolation, as PERCENTILE_CONT).
        Medida(sumidero.GetProperty("horasHastaValidar"), 4, 1.5, 3.4);
        Medida(sumidero.GetProperty("horasHastaDerivar"), 1, 5, 5);
        // Only Resuelto counts as resolved (the expired one is not a resolution): 10 and 20 h.
        Medida(sumidero.GetProperty("horasHastaResolver"), 2, 15, 19);
        var cable = incidentes.GetProperty("porTipo").EnumerateArray().Single(x => x.GetProperty("idTipo").GetInt32() == 13);
        Medida(cable.GetProperty("horasHastaResolver"), 0, null, null);

        var rutas = data.GetProperty("rutas");
        Assert.Equal(9, rutas.GetProperty("total").GetInt32());
        Assert.Equal(["App grafo Ruta 7", "Web osrm SinRuta 2"], rutas.GetProperty("items").EnumerateArray()
            .Select(r => $"{r.GetProperty("canal").GetString()} {r.GetProperty("motor").GetString()} {r.GetProperty("resultado").GetString()} {r.GetProperty("cantidad").GetInt32()}"));

        var ordenes = data.GetProperty("ordenesCuadrilla");
        Assert.Equal(6, ordenes.GetProperty("total").GetInt32());
        Assert.Equal((3, 0, 3, 0), (ordenes.GetProperty("porEstado").GetProperty("Asignada").GetInt32(), ordenes.GetProperty("porEstado").GetProperty("Observada").GetInt32(),
            ordenes.GetProperty("porEstado").GetProperty("Completada").GetInt32(), ordenes.GetProperty("porEstado").GetProperty("Cancelada").GetInt32()));
        Assert.Equal((5, 1), (ordenes.GetProperty("porTipo").GetProperty("Correctiva").GetInt32(), ordenes.GetProperty("porTipo").GetProperty("Preventiva").GetInt32()));

        // No personal data or exact places in the answer (D37).
        var raw = data.GetRawText();
        foreach (var prohibido in new[] { "idCuenta", "IdCuenta", "email", "lat", "lon", "celda", "validador" })
            Assert.DoesNotContain(prohibido, raw, StringComparison.OrdinalIgnoreCase);
    }

    private static void Medida(JsonElement m, int muestras, double? p50, double? p90)
    {
        Assert.Equal(muestras, m.GetProperty("muestras").GetInt32());
        if (p50 is null) Assert.Equal(JsonValueKind.Null, m.GetProperty("p50").ValueKind); else Assert.Equal(p50.Value, m.GetProperty("p50").GetDouble(), 6);
        if (p90 is null) Assert.Equal(JsonValueKind.Null, m.GetProperty("p90").ValueKind); else Assert.Equal(p90.Value, m.GetProperty("p90").GetDouble(), 6);
    }

    [Theory]
    [InlineData("?desde=ayer")]
    [InlineData("?hasta=2026-13-01")]
    [InlineData("?desde=2026-12-01T00:00:00Z&hasta=2026-11-01T00:00:00Z")]
    [InlineData("?desde=2026-11-01T00:00:00Z&hasta=2026-11-01T00:00:00Z")]
    [InlineData("?desde=2025-01-01T00:00:00Z&hasta=2026-12-01T00:00:00Z")]
    public async Task An_invalid_window_is_rejected_without_reading_storage(string query)
    {
        var (host, datos, admin) = await Start();
        await using var _h = host;
        var response = await host.Get(admin, "/api/admin/metricas" + query);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Indicá desde y hasta como fechas ISO 8601, con desde anterior a hasta y un período de hasta 366 días.", await AlertaHost.Detail(response));
        Assert.Empty(datos.Periodos);
    }

    [Fact]
    public async Task A_storage_failure_is_a_fixed_503()
    {
        var (host, datos, admin) = await Start();
        await using var _h = host;
        datos.Falla = new InvalidOperationException("private detail");
        var response = await host.Get(admin, "/api/admin/metricas");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("Las métricas no están disponibles. Volvé a intentar en unos minutos.", await AlertaHost.Detail(response));
    }

    [Fact]
    public void Percentiles_interpolate_linearly_like_PERCENTILE_CONT()
    {
        Assert.Null(MetricasService.Percentil([], 0.5));
        Assert.Equal(3, MetricasService.Percentil([3], 0.9));
        Assert.Equal(2.5, MetricasService.Percentil([4, 1, 2, 3], 0.5));
        Assert.Equal(3.7, MetricasService.Percentil([1, 2, 3, 4], 0.9)!.Value, 6);
    }
}
