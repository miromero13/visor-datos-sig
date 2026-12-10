using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// Overpass API + Nominatim sync preview, manual-edit protection, proximity deduplication,
/// Nominatim cache, sanitized upstream failures and RBAC.
/// </summary>
public sealed class SincronizacionServiciosTests
{
    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public int Llamadas;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Llamadas);
            return Task.FromResult(responder(request));
        }
    }

    private sealed class FakeOverpass(IReadOnlyList<CandidatoOsm> candidatos, Exception? error = null) : IOverpassClient
    {
        public Task<IReadOnlyList<CandidatoOsm>> ConsultarAsync(
            IReadOnlyList<TipoServicioCatalogo> tipos,
            BboxRequest bbox,
            CancellationToken cancellationToken)
        {
            if (error is not null) throw error;
            return Task.FromResult(candidatos);
        }
    }

    private sealed class FakeNominatim(DireccionGeocodificada? res, Exception? error = null) : INominatimClient
    {
        public Task<DireccionGeocodificada?> GeocodificarInversaAsync(double lat, double lon, CancellationToken cancellationToken)
        {
            if (error is not null) throw error;
            return Task.FromResult(res);
        }
    }

    [Fact]
    public async Task Overpass_client_builds_single_consolidated_query_and_parses_nodes_and_ways()
    {
        string? capturedForm = null;
        var handler = new StubHttpMessageHandler(req =>
        {
            capturedForm = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            var json = """
                {
                  "elements": [
                    {
                      "type": "node",
                      "id": 9001,
                      "lat": -17.7834,
                      "lon": -63.1821,
                      "tags": {
                        "emergency": "fire_hydrant",
                        "name": "Hidrante Plaza 24",
                        "addr:street": "Calle Libertad",
                        "addr:housenumber": "120",
                        "addr:suburb": "Casco Viejo",
                        "fire_hydrant:type": "pillar",
                        "fire_hydrant:diameter": "100"
                      }
                    },
                    {
                      "type": "way",
                      "id": 9002,
                      "center": { "lat": -17.7751, "lon": -63.1765 },
                      "tags": {
                        "amenity": "school",
                        "name": "Colegio Nacional Florida",
                        "addr:street": "Av. Irala"
                      }
                    }
                  ]
                }
                """;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        });

        var options = new CatalogoExternoOptions();
        var client = new OverpassHttpClient(new HttpClient(handler), options, NullLogger<OverpassHttpClient>.Instance);
        var tipos = TiposServicio.CatalogoPorDefecto.Where(t => t.Codigo is "Hidrante" or "Colegio").ToList();

        var items = await client.ConsultarAsync(tipos, new BboxRequest(-17.86, -63.24, -17.72, -63.10), default);

        Assert.Equal(1, handler.Llamadas);
        Assert.NotNull(capturedForm);
        Assert.Contains("fire_hydrant", capturedForm!);
        Assert.Contains("school", capturedForm!);
        Assert.Equal(2, items.Count);

        var hidrante = items.Single(i => i.OsmId == 9001);
        Assert.Equal(("N", "Hidrante", "Calle Libertad #120", "Casco Viejo"), (hidrante.OsmTipo, hidrante.Tipo, hidrante.Direccion, hidrante.ReferenciaZona));
        Assert.Contains("fire_hydrant:diameter", hidrante.MetadatosJson);

        var colegio = items.Single(i => i.OsmId == 9002);
        Assert.Equal(("W", "Colegio", "Colegio Nacional Florida", "Av. Irala"), (colegio.OsmTipo, colegio.Tipo, colegio.Nombre, colegio.Direccion));
    }

    [Fact]
    public async Task Nominatim_client_extracts_address_and_caches_nearby_coordinates()
    {
        var handler = new StubHttpMessageHandler(_ =>
        {
            var json = """
                {
                  "display_name": "Av. Cristo Redentor, Equipetrol, Santa Cruz de la Sierra, Bolivia",
                  "address": {
                    "road": "Av. Cristo Redentor",
                    "house_number": "450",
                    "neighbourhood": "Equipetrol"
                  }
                }
                """;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        });

        var client = new NominatimHttpClient(new HttpClient(handler), new CatalogoExternoOptions(), NullLogger<NominatimHttpClient>.Instance);
        var r1 = await client.GeocodificarInversaAsync(-17.76811, -63.19201, default);
        var r2 = await client.GeocodificarInversaAsync(-17.76812, -63.19202, default);

        Assert.NotNull(r1);
        Assert.Equal("Av. Cristo Redentor #450", r1!.Direccion);
        Assert.Equal("Equipetrol", r1.ReferenciaZona);
        Assert.False(r1.EnCache);
        Assert.True(r2!.EnCache);
        Assert.Equal(1, handler.Llamadas);
    }

    [Fact]
    public async Task Preview_and_apply_protect_verified_manual_records_and_deduplicate_by_proximity()
    {
        var tiposRepo = new InMemoryTiposServicio();
        var serviciosRepo = new InMemoryServicios();
        // 1. Existing OSM record manually verified -> MUST be protected.
        serviciosRepo.Filas.Add(new ServicioEmergencia(
            1, "Hospital", "Hospital San Juan Verificado", -17.7834, -63.1821,
            "Equipo SCZ", DateTimeOffset.UtcNow, "N", 1001,
            Direccion: "Calle Cuéllar #55 (corregida)", EstadoOperativo: EstadosOperativosServicio.Operativo,
            Origen: OrigenesServicio.OsmPbf, VerificadoManual: true));
        // 2. Existing OSM record NOT verified -> updatable.
        serviciosRepo.Filas.Add(new ServicioEmergencia(
            2, "Bomberos", "Estación Central", -17.7900, -63.1800,
            "OSM", DateTimeOffset.UtcNow, "N", 2001,
            Direccion: null, Origen: OrigenesServicio.OsmPbf, VerificadoManual: false));
        // 3. Pure manual record (no OsmId) at (-17.7700, -63.1850) -> candidate 10m away must be protected.
        serviciosRepo.Filas.Add(new ServicioEmergencia(
            3, "Hidrante", "Hidrante Manual 2do Anillo", -17.7700, -63.1850,
            "Registro manual", DateTimeOffset.UtcNow, null, null,
            Direccion: "2.º Anillo Norte", EstadoOperativo: EstadosOperativosServicio.Operativo,
            Origen: OrigenesServicio.Manual, VerificadoManual: true));

        var candidatos = new List<CandidatoOsm>
        {
            new("N", 1001, "Hospital", "Nombre Viejo OSM", -17.7834, -63.1821, "Dirección OSM", null, null, null, null),
            new("N", 2001, "Bomberos", "Estación Central", -17.7900, -63.1800, "Av. Santos Dumont #100", "Zona Sur", null, null, null),
            new("N", 3001, "Hidrante", "Hidrante OSM cercano", -17.77005, -63.18502, null, null, null, null, null),
            new("W", 4001, "Colegio", "Colegio Santa Cruz", -17.7650, -63.1750, "Av. Banzer Km 4", "Zona Norte", null, null, null)
        };

        var config = new ConfigurationBuilder().Build();
        await using var ruteo = await RuteoHost.StartAsync("grilla", extraServices: s =>
        {
            s.AddSingleton<ITiposServicioRepository>(tiposRepo);
            s.AddSingleton<IServiciosRepository>(serviciosRepo);
            s.AddSingleton<IHexagonosRepository>(new InMemoryHexagonos());
            s.AddSingleton<ISusceptibilidadRepository>(new InMemorySusceptibilidad());
            s.AddSingleton<IConteoReportesSource>(new FakeConteoReportes());
            s.AddSingleton<IEscenarioRepository>(new InMemoryEscenarios());
            s.AddSingleton<IOverpassClient>(new FakeOverpass(candidatos));
            s.AddSingleton<INominatimClient>(new FakeNominatim(new DireccionGeocodificada("Av. Monseñor Rivero", "Equipetrol", "Av. Monseñor Rivero, SCZ", false)));
            s.AddAlertaAnalisis(config);
        }, extraMap: app => app.MapAlertaAnalisis());

        var validador = await ruteo.ConRoles(RolesAlerta.Validador);
        var admin = await ruteo.ConRoles(RolesAlerta.Administrador);

        // Only Admin can preview/apply OSM sync; Validator can reverse-geocode for manual editing.
        Assert.Equal(HttpStatusCode.Forbidden,
            (await ruteo.Host.Send(HttpMethod.Post, "/api/admin/servicios/sincronizar/previsualizar", validador, new { preset = "santa-cruz" })).StatusCode);

        var geo = await ruteo.Host.Send(HttpMethod.Post, "/api/admin/servicios/geocodificar-inversa", validador, new { lat = -17.77, lon = -63.18 });
        Assert.Equal(HttpStatusCode.OK, geo.StatusCode);
        Assert.Equal("Av. Monseñor Rivero", (await AnalisisHost.Data(geo)).GetProperty("direccion").GetString());

        var prevRes = await ruteo.Host.Send(HttpMethod.Post, "/api/admin/servicios/sincronizar/previsualizar", admin, new
        {
            tipos = new[] { "Hospital", "Bomberos", "Hidrante", "Colegio" },
            preset = "santa-cruz"
        });
        Assert.Equal(HttpStatusCode.OK, prevRes.StatusCode);
        var prev = await AnalisisHost.Data(prevRes);
        var resumen = prev.GetProperty("resumen");
        Assert.Equal(1, resumen.GetProperty("nuevos").GetInt32());
        Assert.Equal(1, resumen.GetProperty("actualizables").GetInt32());
        Assert.Equal(2, resumen.GetProperty("protegidosManuales").GetInt32());

        // Even if someone posts duplicate (OsmTipo, OsmId) items or verified N1001, duplicates are deduplicated and N1001 stays protected.
        var applyRes = await ruteo.Host.Send(HttpMethod.Post, "/api/admin/servicios/sincronizar/aplicar", admin, new
        {
            items = new[]
            {
                new { osmTipo = "N", osmId = 1001L, tipo = "Hospital", nombre = "OverwriteAttempt", lat = -17.7834, lon = -63.1821, direccion = "Wrong" },
                new { osmTipo = "N", osmId = 2001L, tipo = "Bomberos", nombre = "Estación Central", lat = -17.7900, lon = -63.1800, direccion = "Av. Santos Dumont #100" },
                new { osmTipo = "W", osmId = 4001L, tipo = "Colegio", nombre = "Colegio Santa Cruz (old)", lat = -17.7650, lon = -63.1750, direccion = "Av. Banzer Km 3" },
                new { osmTipo = "W", osmId = 4001L, tipo = "Colegio", nombre = "Colegio Santa Cruz", lat = -17.7650, lon = -63.1750, direccion = "Av. Banzer Km 4" }
            }
        });
        Assert.Equal(HttpStatusCode.OK, applyRes.StatusCode);
        var aplicado = await AnalisisHost.Data(applyRes);
        Assert.Equal(1, aplicado.GetProperty("insertados").GetInt32());
        Assert.Equal(1, aplicado.GetProperty("actualizados").GetInt32());
        Assert.Equal(1, aplicado.GetProperty("omitidosProtegidos").GetInt32());

        // Verify verified manual address remained untouched and new school is immediately visible publicly.
        Assert.Equal("Calle Cuéllar #55 (corregida)", serviciosRepo.Filas.Single(f => f.IdServicio == 1).Direccion);
        Assert.Equal("Av. Santos Dumont #100", serviciosRepo.Filas.Single(f => f.IdServicio == 2).Direccion);
        var publicSchools = await AnalisisHost.Data(await ruteo.Host.Send(HttpMethod.Get, "/api/public/servicios?tipos=Colegio", null));
        Assert.Single(publicSchools.GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task Upstream_overpass_failure_returns_sanitized_502()
    {
        var config = new ConfigurationBuilder().Build();
        await using var ruteo = await RuteoHost.StartAsync("grilla", extraServices: s =>
        {
            s.AddSingleton<ITiposServicioRepository>(new InMemoryTiposServicio());
            s.AddSingleton<IServiciosRepository>(new InMemoryServicios());
            s.AddSingleton<IHexagonosRepository>(new InMemoryHexagonos());
            s.AddSingleton<ISusceptibilidadRepository>(new InMemorySusceptibilidad());
            s.AddSingleton<IConteoReportesSource>(new FakeConteoReportes());
            s.AddSingleton<IEscenarioRepository>(new InMemoryEscenarios());
            s.AddSingleton<IOverpassClient>(new FakeOverpass([], new HttpRequestException("secret internal detail 504")));
            s.AddSingleton<INominatimClient>(new FakeNominatim(null));
            s.AddAlertaAnalisis(config);
        }, extraMap: app => app.MapAlertaAnalisis());

        var admin = await ruteo.ConRoles(RolesAlerta.Administrador);
        var res = await ruteo.Host.Send(HttpMethod.Post, "/api/admin/servicios/sincronizar/previsualizar", admin, new { preset = "santa-cruz" });
        Assert.Equal(HttpStatusCode.BadGateway, res.StatusCode);
        var body = await res.Content.ReadAsStringAsync();
        Assert.DoesNotContain("secret internal detail", body);
    }
}
