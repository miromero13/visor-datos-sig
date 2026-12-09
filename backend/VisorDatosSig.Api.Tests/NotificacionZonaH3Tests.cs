using System.Net;
using AlertaCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// Zone notifications (PT-28, V17) with the real H3 of alerta-ffi: <see cref="NativeH3Indexer"/> for the cells of the
/// incident and of the saved places, and <see cref="NativeH3Vecindad"/> (<c>gridDisk</c>) for the k-ring. Reference cell:
/// Plaza 24 de Septiembre, <c>0x898b221a42fffff</c> at resolution 9 (engine/README.md).
/// </summary>
public sealed class NotificacionZonaH3Tests
{
    private const int Bache = 6;
    private const ulong CeldaPlaza = 0x898b221a42fffffUL;
    private static readonly (double Lat, double Lon) Plaza = (-17.7834, -63.1821);
    private static readonly Lazy<IReadOnlyDictionary<ulong, (double Lat, double Lon)>> Puntos = new(PuntosPorCelda);

    /// <summary>
    /// One point well inside each res-9 cell around the plaza: a 20 m grid of 2.4 km is sampled with the real h3o cells
    /// and, per cell, the sample closest to the mean of its samples is kept.
    /// </summary>
    private static IReadOnlyDictionary<ulong, (double Lat, double Lon)> PuntosPorCelda()
    {
        const double paso = 20, radio = 1200;
        var metrosPorGradoLon = 111_320 * Math.Cos(Plaza.Lat * Math.PI / 180);
        var muestras = new Dictionary<ulong, List<(double Lat, double Lon)>>();
        for (var dy = -radio; dy <= radio; dy += paso)
            for (var dx = -radio; dx <= radio; dx += paso)
            {
                var p = (Lat: Plaza.Lat + dy / 110_574, Lon: Plaza.Lon + dx / metrosPorGradoLon);
                var celda = AlertaH3.Cell(p.Lat, p.Lon, 9);
                if (!muestras.TryGetValue(celda, out var lista)) muestras[celda] = lista = [];
                lista.Add(p);
            }
        return muestras.ToDictionary(m => m.Key, m =>
        {
            var (lat, lon) = (m.Value.Average(p => p.Lat), m.Value.Average(p => p.Lon));
            return m.Value.MinBy(p => Math.Pow(p.Lat - lat, 2) + Math.Pow(p.Lon - lon, 2));
        });
    }

    private static Task<NotificacionesHost> Host(int anillos) => NotificacionesHost.StartAsync(
        new Dictionary<string, string?> { ["Notificaciones:AnillosH3"] = anillos.ToString() },
        s =>
        {
            s.AddSingleton<IH3Indexer, NativeH3Indexer>();
            s.AddSingleton<IH3Vecindad, NativeH3Vecindad>();
        });

    [Fact]
    public async Task One_ring_notifies_the_own_cell_and_its_six_neighbours_and_not_a_place_two_rings_away()
    {
        var anillo1 = AlertaH3.GridDisk(CeldaPlaza, 1).Where(c => c != CeldaPlaza).ToArray();
        var anillo2 = AlertaH3.GridDisk(CeldaPlaza, 2).Except(AlertaH3.GridDisk(CeldaPlaza, 1)).ToArray();
        Assert.Equal(6, anillo1.Length);
        Assert.Equal(12, anillo2.Length);
        await using var host = await Host(1);
        var (reporta, _) = await host.Incidentes.Ciudadano();
        var (validador, _) = await host.Incidentes.ConRoles(RolesAlerta.Validador);
        var esperadas = new List<Guid>();
        var (enLaCelda, idEnLaCelda) = await host.Incidentes.Ciudadano();
        await host.GuardarLugarOk(enLaCelda, "Casa", Puntos.Value[CeldaPlaza]);
        await host.RegistrarDispositivoOk(enLaCelda, "token-celda");
        esperadas.Add(idEnLaCelda);
        foreach (var (celda, i) in anillo1.Select((c, i) => (c, i)))
        {
            var (vecina, idVecina) = await host.Incidentes.Ciudadano();
            await host.GuardarLugarOk(vecina, "Casa", Puntos.Value[celda]);
            await host.RegistrarDispositivoOk(vecina, "token-vecina-" + i);
            esperadas.Add(idVecina);
        }
        var (lejos, idLejos) = await host.Incidentes.Ciudadano();
        await host.GuardarLugarOk(lejos, "Casa", Puntos.Value[anillo2[0]]);
        await host.RegistrarDispositivoOk(lejos, "token-lejos");
        var id = await host.Incidentes.ReportarOk(reporta, Bache, Plaza);
        Assert.Equal(unchecked((long)CeldaPlaza), host.Incidentes.Incidentes.Get(id)!.CeldaH3);
        Assert.All(host.Datos.Lugares, l => Assert.Equal(AlertaH3.Cell(l.Lat, l.Lon, 9), unchecked((ulong)l.CeldaH3)));

        Assert.Equal(HttpStatusCode.OK, (await host.Incidentes.Accion(validador, id, "validar")).StatusCode);
        await host.EsperarProcesados(2);

        var (tokens, _) = Assert.Single(host.Sender.Envios);
        Assert.Equal(new[] { "token-celda" }.Concat(Enumerable.Range(0, 6).Select(i => "token-vecina-" + i)).Order(), tokens.Order());
        Assert.Equal(esperadas.Order(), host.Datos.EnviadasSnapshot().Select(e => e.IdCuenta).Order());
        Assert.DoesNotContain(host.Datos.EnviadasSnapshot(), e => e.IdCuenta == idLejos);
    }

    [Fact]
    public async Task Two_rings_reach_the_place_two_rings_away()
    {
        var anillo2 = AlertaH3.GridDisk(CeldaPlaza, 2).Except(AlertaH3.GridDisk(CeldaPlaza, 1)).ToArray();
        await using var host = await Host(2);
        var (reporta, _) = await host.Incidentes.Ciudadano();
        var (validador, _) = await host.Incidentes.ConRoles(RolesAlerta.Validador);
        var (lejos, idLejos) = await host.Incidentes.Ciudadano();
        await host.GuardarLugarOk(lejos, "Casa", Puntos.Value[anillo2[0]]);
        await host.RegistrarDispositivoOk(lejos, "token-lejos");
        var id = await host.Incidentes.ReportarOk(reporta, Bache, Plaza);

        Assert.Equal(HttpStatusCode.OK, (await host.Incidentes.Accion(validador, id, "validar")).StatusCode);
        await host.EsperarProcesados(2);

        Assert.Equal(["token-lejos"], Assert.Single(host.Sender.Envios).Tokens);
        Assert.Equal(idLejos, Assert.Single(host.Datos.EnviadasSnapshot()).IdCuenta);
    }

    [Fact]
    public async Task An_incident_stored_without_its_cell_gets_it_from_its_point()
    {
        var vecina = AlertaH3.GridDisk(CeldaPlaza, 1).First(c => c != CeldaPlaza);
        await using var host = await Host(1);
        var (reporta, _) = await host.Incidentes.Ciudadano();
        var (cerca, idCerca) = await host.Incidentes.Ciudadano();
        await host.GuardarLugarOk(cerca, "Casa", Puntos.Value[vecina]);
        await host.RegistrarDispositivoOk(cerca, "token-cerca");
        var id = await host.Incidentes.ReportarOk(reporta, Bache, Plaza);
        await host.EsperarProcesados(1);
        var sinCelda = host.Incidentes.Incidentes.Get(id)! with { IdIncidente = Guid.NewGuid(), CeldaH3 = null, Estado = EstadosIncidente.Validado };
        var servicio = host.Host.App.Services.GetRequiredService<NotificacionService>();

        var avisadas = await servicio.AvisarIncidenteCercaAsync(sinCelda, host.Incidentes.Incidentes.Tipos[Bache], CancellationToken.None);

        Assert.Equal(1, avisadas);
        Assert.Equal((idCerca, sinCelda.IdIncidente), (Assert.Single(host.Datos.EnviadasSnapshot()).IdCuenta, host.Datos.EnviadasSnapshot()[0].IdIncidente));
    }
}
