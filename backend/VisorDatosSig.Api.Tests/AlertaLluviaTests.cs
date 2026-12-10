using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// E9.4 rain alert (T26; plan §6 E9.4, §7.5, §8, D8, D23, D35, P9): Open-Meteo polling (faked), NULL uncalibrated
/// thresholds until an admin configures them with a source, level-change zone push via <see cref="NotificacionService"/>,
/// prioritized sumideros/canales near high-susceptibility segments, preventive crew orders via <see cref="CuadrillaService"/>,
/// and the public endpoint with source and date.
/// </summary>
public sealed class AlertaLluviaTests
{
    private static readonly (double Lat, double Lon) SobreTramo60 = IncidentesHost.SobreTramo60;
    private static readonly (double Lat, double Lon) Lejos = (-17.70, -63.10);

    internal sealed class FakeOpenMeteo : IOpenMeteoClient
    {
        public LecturaOpenMeteo? Siguiente { get; set; }
        public Exception? Throw { get; set; }
        public int Llamadas { get; private set; }

        public Task<LecturaOpenMeteo> ConsultarAsync(CancellationToken cancellationToken)
        {
            Llamadas++;
            if (Throw is not null) throw Throw;
            return Task.FromResult(Siguiente ?? throw new InvalidOperationException("FakeOpenMeteo sin lectura."));
        }
    }

    internal sealed class InMemoryAlertaLluvia : IAlertaLluviaRepository, IRedDrenajeRepository
    {
        private readonly object sync = new();
        private int nextId = 1;
        public Dictionary<string, UmbralAlertaLluvia> Umbrales { get; } = new(StringComparer.Ordinal)
        {
            [NivelesAlertaLluvia.Amarilla] = new(NivelesAlertaLluvia.Amarilla, 1, null, 24, null, null, null, null),
            [NivelesAlertaLluvia.Naranja] = new(NivelesAlertaLluvia.Naranja, 2, null, 24, null, null, null, null),
            [NivelesAlertaLluvia.Roja] = new(NivelesAlertaLluvia.Roja, 3, null, 24, null, null, null, null),
        };
        public List<AlertaLluvia> Alertas { get; } = new();
        public List<ElementoDrenaje> Drenajes { get; } = new();

        public Task<IReadOnlyList<UmbralAlertaLluvia>> ListarUmbralesAsync(CancellationToken cancellationToken)
        {
            lock (sync) return Task.FromResult<IReadOnlyList<UmbralAlertaLluvia>>(Umbrales.Values.OrderBy(u => u.Orden).ToList());
        }

        public Task GuardarUmbralesAsync(IReadOnlyList<UmbralAlertaLluvia> umbrales, CancellationToken cancellationToken)
        {
            lock (sync)
            {
                foreach (var u in umbrales) Umbrales[u.Nivel] = u;
            }
            return Task.CompletedTask;
        }

        public Task<AlertaLluvia?> ObtenerUltimaAsync(CancellationToken cancellationToken)
        {
            lock (sync) return Task.FromResult(Alertas.OrderByDescending(a => a.FechaPronostico).ThenByDescending(a => a.IdAlerta).FirstOrDefault());
        }

        public Task<AlertaLluvia> InsertarAlertaAsync(AlertaLluvia alerta, CancellationToken cancellationToken)
        {
            lock (sync)
            {
                var guardada = alerta with { IdAlerta = nextId++ };
                Alertas.Add(guardada);
                return Task.FromResult(guardada);
            }
        }

        public Task<IReadOnlyList<ElementoDrenaje>> ListarAsync(CancellationToken cancellationToken)
        {
            lock (sync) return Task.FromResult<IReadOnlyList<ElementoDrenaje>>(Drenajes.ToList());
        }
    }

    internal sealed class FakeSusceptibilidad(IReadOnlyList<SusceptibilidadFila> filas) : ISusceptibilidadRepository
    {
        public Task<IReadOnlyList<SusceptibilidadFila>> ListarAsync(int idInstantanea, CancellationToken cancellationToken) =>
            Task.FromResult(filas);
    }

    private sealed class FakeHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public List<Uri?> Requests { get; } = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri);
            return Task.FromResult(responder(request));
        }
    }

    private static async Task<(CuadrillasHost Host, FakeOpenMeteo Meteo, InMemoryAlertaLluvia Repo)> StartHostAsync(
        IReadOnlyList<SusceptibilidadFila>? susceptibilidad = null,
        IReadOnlyList<ElementoDrenaje>? drenajes = null)
    {
        var meteo = new FakeOpenMeteo();
        var repo = new InMemoryAlertaLluvia();
        if (drenajes is not null) repo.Drenajes.AddRange(drenajes);
        var sus = new FakeSusceptibilidad(susceptibilidad ?? []);

        var host = await CuadrillasHost.StartAsync(services: s =>
        {
            s.AddSingleton<IOpenMeteoClient>(meteo);
            s.AddSingleton<IAlertaLluviaRepository>(repo);
            s.AddSingleton<IRedDrenajeRepository>(repo);
            s.AddSingleton<ISusceptibilidadRepository>(sus);
            s.AddAlertaLluvia(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AlertaLluvia:IntervaloSondeoSegundos"] = "0", // manual polling in tests
                ["AlertaLluvia:DesactualizadoHoras"] = "3",
                ["AlertaLluvia:RadioDrenajeMetros"] = "150"
            }).Build());
        }, extraMap: app => app.MapAlertaLluvia());
        return (host, meteo, repo);
    }

    [Fact]
    public async Task OpenMeteo_http_client_parses_observed_and_forecast_precipitation_from_json()
    {
        var reloj = new ManualTime(DateTimeOffset.Parse("2026-12-09T15:00:00Z"));
        var json = """
            {
              "latitude": -17.82, "longitude": -63.20, "utc_offset_seconds": 0, "timezone": "GMT",
              "hourly_units": { "time": "iso8601", "precipitation": "mm" },
              "hourly": {
                "time": ["2026-12-09T13:00", "2026-12-09T14:00", "2026-12-09T15:00", "2026-12-09T16:00", "2026-12-09T17:00"],
                "precipitation": [1.5, 2.5, 0.0, 12.4, 3.6]
              }
            }
            """;
        var handler = new FakeHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        var options = new AlertaLluviaOptions { HorasObservadas = 3, HorasPronostico = 2 };
        var client = new OpenMeteoHttpClient(new HttpClient(handler), options, reloj, NullLogger<OpenMeteoHttpClient>.Instance);

        var lectura = await client.ConsultarAsync(CancellationToken.None);

        Assert.Equal(4.0m, lectura.LluviaObservadaMm);
        Assert.Equal(16.0m, lectura.PrecipitacionMm);
        Assert.Equal(12.4m, lectura.PrecipitacionMaxHorariaMm);
        Assert.Equal(AlertaLluviaOptions.FuenteOpenMeteo, lectura.Fuente);
        Assert.Equal(reloj.Now, lectura.FechaPronostico);
        var url = Assert.Single(handler.Requests)!.ToString();
        Assert.Contains("past_hours=3", url);
        Assert.Contains("forecast_hours=2", url);
        Assert.Contains("hourly=precipitation", url);
    }

    [Fact]
    public async Task Without_calibrated_thresholds_heavy_rain_stays_SinUmbralCalibrado_and_sends_no_push()
    {
        var (host, meteo, repo) = await StartHostAsync(susceptibilidad: [new SusceptibilidadFila(60, "v1", 0.85m, "Muy alta", "AHP", new DateOnly(2026, 12, 1))]);
        await using var _ = host;
        var (ciudadana, _) = await host.Incidentes.Ciudadano();
        await host.Notificaciones.GuardarLugarOk(ciudadana, "Casa", SobreTramo60);
        await host.Notificaciones.RegistrarDispositivoOk(ciudadana, "token-casa");

        meteo.Siguiente = new LecturaOpenMeteo(host.Reloj.Now, AlertaLluviaOptions.FuenteOpenMeteo, 50m, 120m, 40m);
        var servicio = host.Host.App.Services.GetRequiredService<AlertaLluviaService>();
        var alerta = await servicio.SondearAsync(CancellationToken.None);

        Assert.Equal(NivelesAlertaLluvia.SinUmbralCalibrado, alerta.Nivel);
        Assert.Null(alerta.Umbral);
        Assert.Null(alerta.FuenteUmbral);
        Assert.Empty(host.Notificaciones.Sender.Envios);

        // Public endpoint honestly exposes SinUmbralCalibrado with source and date (D8, D23, D35, P9).
        var response = await host.Host.Client.GetAsync("/api/public/clima/alerta");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.Equal(NivelesAlertaLluvia.SinUmbralCalibrado, data.GetProperty("nivel").GetString());
        Assert.False(data.GetProperty("alertaActiva").GetBoolean());
        Assert.Equal(CategoriasIncidente.AguaDrenaje, data.GetProperty("aplicaA").GetString());
        Assert.Equal(AlertaLluviaOptions.FuenteOpenMeteo, data.GetProperty("fuente").GetString());
        Assert.False(data.GetProperty("desactualizado").GetBoolean());
        Assert.Contains("sin umbral calibrado", data.GetProperty("mensaje").GetString()!, StringComparison.OrdinalIgnoreCase);

        // After 4 hours (> DesactualizadoHoras = 3), public endpoint flags desactualizado = true.
        host.Reloj.Now = host.Reloj.Now.AddHours(4);
        var stale = (await (await host.Host.Client.GetAsync("/api/public/clima/alerta")).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.True(stale.GetProperty("desactualizado").GetBoolean());
        Assert.Single(repo.Alertas);
    }

    [Fact]
    public async Task Admin_threshold_calibration_requires_source_and_monotonic_order()
    {
        var (host, _, _) = await StartHostAsync();
        await using var _ = host;
        var (admin, _) = await host.Incidentes.ConRoles(RolesAlerta.Administrador);
        var (validador, _) = await host.Incidentes.ConRoles(RolesAlerta.Validador);

        // Non-admin cannot update thresholds.
        var forbidden = await host.Host.Send(HttpMethod.Put, "/api/admin/clima/umbrales", validador, new { umbrales = new[] { new { nivel = "Amarilla", umbralMm = 30m, fuente = "SENAMHI" } } });
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        // Missing source -> 400.
        var sinFuente = await host.Host.Send(HttpMethod.Put, "/api/admin/clima/umbrales", admin, new { umbrales = new[] { new { nivel = "Amarilla", umbralMm = 30m, fuente = "" } } });
        Assert.Equal(HttpStatusCode.BadRequest, sinFuente.StatusCode);

        // Non-monotonic (Amarilla >= Naranja) -> 400.
        var invertido = await host.Host.Send(HttpMethod.Put, "/api/admin/clima/umbrales", admin, new
        {
            umbrales = new[]
            {
                new { nivel = "Amarilla", umbralMm = 60m, fuente = "Estudio histórico Santa Cruz" },
                new { nivel = "Naranja", umbralMm = 50m, fuente = "Estudio histórico Santa Cruz" }
            }
        });
        Assert.Equal(HttpStatusCode.BadRequest, invertido.StatusCode);

        // Valid calibration -> 200.
        var ok = await host.Host.Send(HttpMethod.Put, "/api/admin/clima/umbrales", admin, new
        {
            umbrales = new[]
            {
                new { nivel = "Amarilla", umbralMm = 30m, ventanaHoras = 24, fuente = "Registro histórico tormentas SCZ", fechaCalibracion = "2026-12-01" },
                new { nivel = "Naranja", umbralMm = 60m, ventanaHoras = 24, fuente = "Registro histórico tormentas SCZ", fechaCalibracion = "2026-12-01" },
                new { nivel = "Roja", umbralMm = 100m, ventanaHoras = 24, fuente = "Registro histórico tormentas SCZ", fechaCalibracion = "2026-12-01" }
            }
        });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var list = (await (await host.Host.Send(HttpMethod.Get, "/api/admin/clima/umbrales", admin)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.True(list.GetProperty("calibrado").GetBoolean());
        Assert.Equal(3, list.GetProperty("umbrales").GetArrayLength());
    }

    [Fact]
    public async Task Level_change_pushes_AlertaLluvia_only_to_accounts_in_affected_H3_cells_and_never_repeats_same_level()
    {
        var (host, meteo, _) = await StartHostAsync(susceptibilidad: [new SusceptibilidadFila(60, "v1", 0.85m, "Muy alta", "AHP", new DateOnly(2026, 12, 1))]);
        await using var _ = host;
        var (admin, _) = await host.Incidentes.ConRoles(RolesAlerta.Administrador);
        var (enZona, idEnZona) = await host.Incidentes.Ciudadano();
        var (fueraZona, idFueraZona) = await host.Incidentes.Ciudadano();
        var (sinAvisos, _) = await host.Incidentes.Ciudadano();

        await host.Notificaciones.GuardarLugarOk(enZona, "Casa", SobreTramo60, recibirAvisos: true);
        await host.Notificaciones.GuardarLugarOk(fueraZona, "Casa", Lejos, recibirAvisos: true);
        await host.Notificaciones.GuardarLugarOk(sinAvisos, "Casa", SobreTramo60, recibirAvisos: false);
        await host.Notificaciones.RegistrarDispositivoOk(enZona, "token-zona");
        await host.Notificaciones.RegistrarDispositivoOk(fueraZona, "token-fuera");
        await host.Notificaciones.RegistrarDispositivoOk(sinAvisos, "token-sin-avisos");

        Assert.Equal(HttpStatusCode.OK, (await host.Host.Send(HttpMethod.Put, "/api/admin/clima/umbrales", admin, new
        {
            umbrales = new[]
            {
                new { nivel = "Amarilla", umbralMm = 25m, fuente = "Eventos históricos SCZ" },
                new { nivel = "Naranja", umbralMm = 50m, fuente = "Eventos históricos SCZ" }
            }
        })).StatusCode);

        var servicio = host.Host.App.Services.GetRequiredService<AlertaLluviaService>();

        // 1. Poll below threshold -> Normal, no push.
        meteo.Siguiente = new LecturaOpenMeteo(host.Reloj.Now, AlertaLluviaOptions.FuenteOpenMeteo, 5m, 10m, 4m);
        Assert.Equal(NivelesAlertaLluvia.Normal, (await servicio.SondearAsync(CancellationToken.None)).Nivel);
        Assert.Empty(host.Notificaciones.Sender.Envios);

        // 2. Poll crosses Amarilla -> level changes Normal -> Amarilla -> push to enZona only.
        host.Reloj.Now = host.Reloj.Now.AddMinutes(30);
        meteo.Siguiente = new LecturaOpenMeteo(host.Reloj.Now, AlertaLluviaOptions.FuenteOpenMeteo, 10m, 35m, 15m);
        var amarilla = await servicio.SondearAsync(CancellationToken.None);
        Assert.Equal(NivelesAlertaLluvia.Amarilla, amarilla.Nivel);
        Assert.Equal(25m, amarilla.Umbral);
        Assert.Equal("Eventos históricos SCZ", amarilla.FuenteUmbral);

        // Sent by the outbox dispatcher (T30): the level change stores the notice, the dispatcher sends it.
        await host.Notificaciones.EsperarProcesados(1);
        var fila = Assert.Single(host.Notificaciones.Bandeja.Snapshot());
        Assert.Equal((TiposNotificacion.AlertaLluvia, EstadosTrabajoNotificacion.Completado), (fila.Tipo, fila.Estado));
        var envio1 = Assert.Single(host.Notificaciones.Sender.Envios);
        Assert.Equal(["token-zona"], envio1.Tokens);
        Assert.Equal(NotificacionService.TituloAlertaLluvia, envio1.Mensaje.Titulo);
        Assert.Equal(TiposNotificacion.AlertaLluvia, envio1.Mensaje.Datos["tipo"]);
        Assert.Equal(NivelesAlertaLluvia.Amarilla, envio1.Mensaje.Datos["nivel"]);
        Assert.Equal(CategoriasIncidente.AguaDrenaje, envio1.Mensaje.Datos["categoria"]);
        Assert.DoesNotContain(host.Notificaciones.Datos.EnviadasSnapshot(), e => e.IdCuenta == idFueraZona);
        Assert.Contains(host.Notificaciones.Datos.EnviadasSnapshot(), e => e.Tipo == $"AlertaLluvia:{amarilla.IdAlerta}" && e.IdCuenta == idEnZona && e.Resultado == ResultadosNotificacion.Enviado);

        // 3. Poll again still Amarilla -> NO duplicate push.
        host.Reloj.Now = host.Reloj.Now.AddMinutes(30);
        meteo.Siguiente = new LecturaOpenMeteo(host.Reloj.Now, AlertaLluviaOptions.FuenteOpenMeteo, 12m, 40m, 16m);
        Assert.Equal(NivelesAlertaLluvia.Amarilla, (await servicio.SondearAsync(CancellationToken.None)).Nivel);
        Assert.Single(host.Notificaciones.Sender.Envios);

        // 4. Escalate to Naranja -> new push!
        host.Reloj.Now = host.Reloj.Now.AddMinutes(30);
        meteo.Siguiente = new LecturaOpenMeteo(host.Reloj.Now, AlertaLluviaOptions.FuenteOpenMeteo, 20m, 65m, 25m);
        var naranja = await servicio.SondearAsync(CancellationToken.None);
        Assert.Equal(NivelesAlertaLluvia.Naranja, naranja.Nivel);
        await host.Notificaciones.EsperarProcesados(2);
        Assert.Equal(2, host.Notificaciones.Sender.Envios.Count);
    }

    [Fact]
    public async Task Active_alert_exposes_prioritized_drainage_list_and_creates_preventive_crew_orders_through_CuadrillaService()
    {
        var drenajes = new[]
        {
            new ElementoDrenaje(101, "Canal", "Canal 4to Anillo", SobreTramo60.Lat + 0.0002, SobreTramo60.Lon),
            new ElementoDrenaje(102, "Drenaje", "Canal lejano", Lejos.Lat, Lejos.Lon)
        };
        var sus = new[]
        {
            new SusceptibilidadFila(60, "v1", 0.91m, "Muy alta", "AHP", new DateOnly(2026, 12, 1))
        };
        var (host, meteo, _) = await StartHostAsync(susceptibilidad: sus, drenajes: drenajes);
        await using var _ = host;
        var (admin, _) = await host.Incidentes.ConRoles(RolesAlerta.Administrador);
        var validador = await host.Validador();
        var (cuadrilla, idCuadrilla) = await host.Cuadrilla();

        // Without active alert: priorities empty and preventive order returns 409.
        var sinAlerta = await host.Host.Send(HttpMethod.Get, "/api/clima/alerta/prioridades", validador);
        Assert.Equal(HttpStatusCode.OK, sinAlerta.StatusCode);
        var sinData = (await sinAlerta.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.False(sinData.GetProperty("alertaActiva").GetBoolean());
        Assert.Empty(sinData.GetProperty("items").EnumerateArray());

        var rechazada = await host.Host.Send(HttpMethod.Post, "/api/clima/alerta/ordenes-preventivas", validador, new { idCuenta = idCuadrilla, prioridad = "Alta", indicaciones = "Limpiar canal" });
        Assert.Equal(HttpStatusCode.Conflict, rechazada.StatusCode);

        // Calibrate threshold and trigger Roja alert via admin sondear endpoint.
        Assert.Equal(HttpStatusCode.OK, (await host.Host.Send(HttpMethod.Put, "/api/admin/clima/umbrales", admin, new
        {
            umbrales = new[] { new { nivel = "Roja", umbralMm = 80m, fuente = "Histórico SCZ" } }
        })).StatusCode);
        meteo.Siguiente = new LecturaOpenMeteo(host.Reloj.Now, AlertaLluviaOptions.FuenteOpenMeteo, 30m, 95m, 30m);
        Assert.Equal(HttpStatusCode.OK, (await host.Host.Send(HttpMethod.Post, "/api/admin/clima/sondear", admin)).StatusCode);

        // Prioritized list includes Canal 4to Anillo (near segment 60 Muy alta), excludes Canal lejano.
        var prioResp = await host.Host.Send(HttpMethod.Get, "/api/clima/alerta/prioridades", validador);
        Assert.Equal(HttpStatusCode.OK, prioResp.StatusCode);
        var prioData = (await prioResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.True(prioData.GetProperty("alertaActiva").GetBoolean());
        var item = Assert.Single(prioData.GetProperty("items").EnumerateArray());
        Assert.Equal("RedDrenaje", item.GetProperty("origen").GetString());
        Assert.Equal("101", item.GetProperty("idElemento").GetString());
        Assert.Equal("Canal 4to Anillo", item.GetProperty("nombre").GetString());
        Assert.Equal("Alta", item.GetProperty("prioridadSugerida").GetString());

        // Validator converts the prioritized item into a preventive crew order via CuadrillaService.
        var crearResp = await host.Host.Send(HttpMethod.Post, "/api/clima/alerta/ordenes-preventivas", validador, new
        {
            idCuenta = idCuadrilla,
            prioridad = "Alta",
            idElemento = "101",
            tipoElemento = "Canal",
            nombreElemento = "Canal 4to Anillo",
            indicaciones = "Despejar rejillas antes de la tormenta"
        });
        Assert.Equal(HttpStatusCode.Created, crearResp.StatusCode);
        var orden = (await crearResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.Equal(TiposOrden.Preventiva, orden.GetProperty("tipo").GetString());
        Assert.Equal(EstadosOrden.Asignada, orden.GetProperty("estado").GetString());
        Assert.Equal(JsonValueKind.Null, orden.GetProperty("incidente").ValueKind);
        Assert.Contains("Canal 4to Anillo", orden.GetProperty("indicaciones").GetString()!);

        // Crew sees the preventive order in its own /api/cuadrillas/mis-ordenes!
        var misOrdenes = (await (await host.Host.Send(HttpMethod.Get, "/api/cuadrillas/mis-ordenes", cuadrilla)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.Single(misOrdenes.GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task Rain_priorities_list_only_open_drainage_incidents_whatever_the_order_switch_says()
    {
        // T74 / S34: the per-type «Genera orden de cuadrilla» switch does not change the preventive rain list (sumidero and canal only).
        var sus = new[] { new SusceptibilidadFila(60, "v1", 0.91m, "Muy alta", "AHP", new DateOnly(2026, 12, 1)) };
        var (host, meteo, _) = await StartHostAsync(susceptibilidad: sus);
        await using var _ = host;
        var (admin, _) = await host.Incidentes.ConRoles(RolesAlerta.Administrador);
        var validador = await host.Validador();
        var sumidero = await host.IncidenteValidado(CuadrillasHost.SumideroTapado);
        var canal = await host.IncidenteValidado(CuadrillasHost.CanalDesbordado);
        await host.IncidenteValidado(CuadrillasHost.CalleAnegada);
        await host.IncidenteValidado(5); // Calle bloqueada: generates orders, is not drainage.
        await host.IncidenteValidado(CuadrillasHost.Bache);
        Assert.Equal(HttpStatusCode.OK, (await host.Host.Send(HttpMethod.Put, "/api/admin/clima/umbrales", admin, new
        {
            umbrales = new[] { new { nivel = "Roja", umbralMm = 80m, fuente = "Histórico SCZ" } }
        })).StatusCode);
        meteo.Siguiente = new LecturaOpenMeteo(host.Reloj.Now, AlertaLluviaOptions.FuenteOpenMeteo, 30m, 95m, 30m);
        Assert.Equal(HttpStatusCode.OK, (await host.Host.Send(HttpMethod.Post, "/api/admin/clima/sondear", admin)).StatusCode);

        async Task<string[]> Incidentes()
        {
            var response = await host.Host.Send(HttpMethod.Get, "/api/clima/alerta/prioridades", validador);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var data = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
            Assert.True(data.GetProperty("alertaActiva").GetBoolean());
            return data.GetProperty("items").EnumerateArray().Where(i => i.GetProperty("origen").GetString() == "Incidente")
                .Select(i => i.GetProperty("idElemento").GetString()!).Order().ToArray();
        }

        var esperados = new[] { sumidero.ToString(), canal.ToString() }.Order().ToArray();
        Assert.Equal(esperados, await Incidentes());
        Assert.Equal(HttpStatusCode.OK, (await host.Host.Send(HttpMethod.Put, "/api/admin/tipos-incidente/2", admin, new { generaOrdenCuadrilla = false })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Host.Send(HttpMethod.Put, "/api/admin/tipos-incidente/6", admin, new { generaOrdenCuadrilla = true })).StatusCode);
        Assert.Equal(esperados, await Incidentes());
    }
}
