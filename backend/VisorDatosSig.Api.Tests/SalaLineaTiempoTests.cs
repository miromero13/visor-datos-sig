using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>In-memory rows of the timeline queries (the SQL ones run in CI: <see cref="SqlSalaRepositoryTests"/>).</summary>
internal sealed class InMemoryLineaTiempo : ILineaTiempoRepository
{
    public List<IncidenteLinea> Incidentes { get; } = new();
    public List<RestriccionLinea> Restricciones { get; } = new();
    public List<(DateTimeOffset Desde, DateTimeOffset Hasta)> Consultas { get; } = new();

    public Task<IReadOnlyList<IncidenteLinea>> ListarIncidentesAsync(DateTimeOffset desde, DateTimeOffset hasta, CancellationToken cancellationToken)
    {
        Consultas.Add((desde, hasta));
        return Task.FromResult<IReadOnlyList<IncidenteLinea>>(Incidentes
            .Where(i => i.ReportadoEn <= hasta && (i.CerradoEn is null || i.CerradoEn >= desde)).ToList());
    }

    public Task<IReadOnlyList<RestriccionLinea>> ListarRestriccionesAsync(DateTimeOffset desde, DateTimeOffset hasta, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<RestriccionLinea>>(Restricciones
            .Where(r => r.Desde <= hasta && (r.Hasta is null || r.Hasta >= desde)).ToList());
}

/// <summary>S30 C6: <c>GET /api/sala/linea-tiempo?desde=&amp;hasta=</c> (window of at most 6 h).</summary>
public sealed class SalaLineaTiempoTests
{
    private static readonly DateTimeOffset T0 = DateTimeOffset.Parse("2026-12-10T16:00:00Z");

    // ---- Buckets and window (no host) ----

    [Fact]
    public void Six_aligned_hours_give_36_buckets_of_10_minutes_with_the_reports_counted()
    {
        var reportes = new[] { T0.AddHours(-6), T0.AddHours(-6).AddMinutes(9), T0.AddMinutes(-1), T0, T0.AddHours(-7), T0.AddMinutes(1) };

        var cubetas = LineaTiempo.Cubetas(T0.AddHours(-6), T0, reportes);

        Assert.Equal(36, cubetas.Count);
        Assert.Equal(T0.AddHours(-6), cubetas[0].Inicio);
        Assert.Equal(T0.AddMinutes(-10), cubetas[^1].Inicio);
        Assert.Equal(2, cubetas[0].Reportes);
        Assert.Equal(2, cubetas[^1].Reportes); // 15:59 and 16:00 (the end of the window is included)
        Assert.Equal(4, cubetas.Sum(c => c.Reportes));
    }

    [Fact]
    public void Buckets_are_aligned_to_the_clock_when_the_window_is_not()
    {
        var cubetas = LineaTiempo.Cubetas(T0.AddMinutes(-25), T0.AddMinutes(-3), [T0.AddMinutes(-26), T0.AddMinutes(-24)]);

        Assert.Equal([T0.AddMinutes(-30), T0.AddMinutes(-20), T0.AddMinutes(-10)], cubetas.Select(c => c.Inicio));
        Assert.Equal([1, 0, 0], cubetas.Select(c => c.Reportes));
    }

    [Fact]
    public void The_window_defaults_to_the_last_6_hours_and_is_checked()
    {
        Assert.Equal((T0.AddHours(-6), T0), VentanaSala.LineaTiempo(null, null, T0).Ventana);
        Assert.Equal((T0.AddHours(-3), T0.AddHours(-1)), VentanaSala.LineaTiempo("2026-12-10T09:00:00-04:00", "2026-12-10T15:00:00Z", T0).Ventana);
        Assert.Equal((T0.AddHours(-8), T0.AddHours(-2)), VentanaSala.LineaTiempo(null, "2026-12-10T14:00:00Z", T0).Ventana);
        Assert.Equal(VentanaSala.FechaInvalida, VentanaSala.LineaTiempo("x", null, T0).Error);
        Assert.Equal(VentanaSala.FechaInvalida, VentanaSala.LineaTiempo(null, "x", T0).Error);
        Assert.Equal(VentanaSala.DesdeDespuesDeHasta, VentanaSala.LineaTiempo("2026-12-10T15:00:00Z", "2026-12-10T15:00:00Z", T0).Error);
        Assert.Equal(VentanaSala.VentanaLarga, VentanaSala.LineaTiempo("2026-12-10T09:59:59Z", "2026-12-10T16:00:00Z", T0).Error);
        Assert.Null(VentanaSala.LineaTiempo("2026-12-10T10:00:00Z", "2026-12-10T16:00:00Z", T0).Error);
    }

    // ---- Endpoint ----

    [Fact]
    public async Task The_timeline_returns_buckets_incidents_restrictions_with_geometry_and_observed_rain()
    {
        var linea = new InMemoryLineaTiempo();
        var lluvia = new InMemoryLluviaHoraria();
        await using var host = await IncidentesHost.StartAsync(extra: (s, c) =>
        {
            s.AddSingleton<IEventosOperacionRepository>(new InMemoryEventosOperacion());
            s.AddSingleton<ILineaTiempoRepository>(linea);
            s.AddSingleton<ILluviaHorariaRepository>(lluvia);
            s.AddAlertaSala(c);
        }, extraMap: app => app.MapAlertaSala());
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var ahora = host.Reloj.Now;
        var id = Guid.NewGuid();
        linea.Incidentes.Add(new IncidenteLinea(id, "AC-AAAAA-BBBBB", 1, EstadosIncidente.Resuelto, -17.7801, -63.179, ahora.AddHours(-2), ahora.AddHours(-1.5), ahora.AddMinutes(-30)));
        linea.Incidentes.Add(new IncidenteLinea(Guid.NewGuid(), "AC-CCCCC-DDDDD", 6, EstadosIncidente.Pendiente, -17.78, -63.18, ahora.AddMinutes(-5), null, null));
        linea.Restricciones.Add(new RestriccionLinea(7, id, "Bloqueo", 60, 10, ahora.AddHours(-1.5), ahora.AddMinutes(-30)));
        linea.Restricciones.Add(new RestriccionLinea(8, id, "Penalizacion", 60, 9, ahora.AddHours(-1.5), null)); // another snapshot
        await lluvia.GuardarAsync(ahora, [new HoraLluvia(ahora.AddHours(-1), 2.5m, true), new HoraLluvia(ahora.AddHours(1), 9m, false)], CancellationToken.None);

        var response = await host.Get(validador, "/api/sala/linea-tiempo");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = await IncidentesHost.Data(response);
        Assert.Equal((ahora.AddHours(-6), ahora), (data.GetProperty("desde").GetDateTimeOffset(), data.GetProperty("hasta").GetDateTimeOffset()));
        var cubetas = data.GetProperty("cubetas").EnumerateArray().ToList();
        Assert.InRange(cubetas.Count, 36, 37);
        Assert.Equal(2, cubetas.Sum(c => c.GetProperty("reportes").GetInt32()));

        var incidentes = data.GetProperty("incidentes").EnumerateArray().ToList();
        Assert.Equal(2, incidentes.Count);
        var resuelto = incidentes.Single(i => i.GetProperty("id").GetString() == id.ToString());
        Assert.Equal("AC-AAAAA-BBBBB", resuelto.GetProperty("codigo").GetString());
        Assert.Equal((1, "AguaDrenaje", "Resuelto"), (resuelto.GetProperty("idTipo").GetInt32(), resuelto.GetProperty("categoria").GetString(), resuelto.GetProperty("estado").GetString()));
        Assert.Equal((-17.7801, -63.179), (resuelto.GetProperty("lat").GetDouble(), resuelto.GetProperty("lon").GetDouble()));
        Assert.Equal(ahora.AddHours(-2), resuelto.GetProperty("reportadoEn").GetDateTimeOffset());
        Assert.Equal(ahora.AddHours(-1.5), resuelto.GetProperty("validadoEn").GetDateTimeOffset());
        Assert.Equal(ahora.AddMinutes(-30), resuelto.GetProperty("cerradoEn").GetDateTimeOffset());
        var pendiente = incidentes.Single(i => i.GetProperty("estado").GetString() == "Pendiente");
        Assert.Equal(JsonValueKind.Null, pendiente.GetProperty("validadoEn").ValueKind);

        var restricciones = data.GetProperty("restricciones").EnumerateArray().ToList();
        Assert.Equal([7L, 8L], restricciones.Select(r => r.GetProperty("id").GetInt64()));
        Assert.Equal((id.ToString(), "Bloqueo"), (restricciones[0].GetProperty("idIncidente").GetString(), restricciones[0].GetProperty("tipo").GetString()));
        Assert.Equal(ahora.AddMinutes(-30), restricciones[0].GetProperty("hasta").GetDateTimeOffset());
        Assert.Equal("LineString", restricciones[0].GetProperty("geometria").GetProperty("type").GetString());
        Assert.Equal(JsonValueKind.Null, restricciones[1].GetProperty("geometria").ValueKind);
        Assert.Equal(JsonValueKind.Null, restricciones[1].GetProperty("hasta").ValueKind);

        var observada = Assert.Single(data.GetProperty("lluviaObservada").EnumerateArray());
        Assert.Equal((ahora.AddHours(-1), 2.5m), (observada.GetProperty("hora").GetDateTimeOffset(), observada.GetProperty("mm").GetDecimal()));
    }

    [Theory]
    [InlineData("?desde=x", "desde y hasta deben ser fechas ISO 8601 con zona, por ejemplo 2026-12-10T12:00:00-04:00.")]
    [InlineData("?desde=2026-12-10T10:00:00Z&hasta=2026-12-10T09:00:00Z", "desde debe ser anterior a hasta.")]
    [InlineData("?desde=2026-12-10T00:00:00Z&hasta=2026-12-10T09:00:00Z", "La ventana puede ser de hasta 6 horas.")]
    public async Task An_invalid_window_is_400_and_reads_nothing(string query, string detalle)
    {
        var linea = new InMemoryLineaTiempo();
        await using var host = await IncidentesHost.StartAsync(extra: (s, c) =>
        {
            s.AddSingleton<IEventosOperacionRepository>(new InMemoryEventosOperacion());
            s.AddSingleton<ILineaTiempoRepository>(linea);
            s.AddSingleton<ILluviaHorariaRepository>(new InMemoryLluviaHoraria());
            s.AddAlertaSala(c);
        }, extraMap: app => app.MapAlertaSala());
        var (admin, _) = await host.ConRoles(RolesAlerta.Administrador);
        var (cuadrilla, _) = await host.ConRoles(RolesAlerta.Cuadrilla);

        var response = await host.Get(admin, "/api/sala/linea-tiempo" + query);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(detalle, await AlertaHost.Detail(response));
        Assert.Empty(linea.Consultas);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Get(cuadrilla, "/api/sala/linea-tiempo")).StatusCode);
    }
}
