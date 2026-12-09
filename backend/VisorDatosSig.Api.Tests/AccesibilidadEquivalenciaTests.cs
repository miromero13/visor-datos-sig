using System.Net;
using System.Text.Json;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// V40 (API side): a simulated scenario saved through <c>POST /api/analisis/escenarios</c> gives exactly the
/// per-cell costs of alerta-core for the same services, segments and snap distance — the
/// <c>accesibilidad-simulado</c> query of <c>engine/fixtures/equivalence/grilla.json</c>, which .NET (P/Invoke),
/// WebAssembly (the Mesa de escenarios) and Android replay too.
/// </summary>
public sealed class AccesibilidadEquivalenciaTests
{
    [Fact]
    public async Task Api_simulated_scenario_matches_the_engine_fixture()
    {
        using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(Fixtures.Directory, "grilla.json")));
        var query = fixture.RootElement.GetProperty("queries").EnumerateArray().Single(q => q.GetProperty("id").GetString() == "accesibilidad-simulado");
        Assert.Empty(query.GetProperty("origins_osm").EnumerateArray());
        Assert.Equal(25_000, query.GetProperty("max_snap_cm").GetInt32()); // Ruteo__MaxAjusteMetros default (250 m)
        var puntos = query.GetProperty("origin_points").EnumerateArray()
            .Select(p => (Lat: p.GetProperty("lat_e7").GetInt32() / 1e7, Lon: p.GetProperty("lon_e7").GetInt32() / 1e7)).ToArray();
        // Manual segments of the Mesa are always on (desde 0, hasta Number.MAX_SAFE_INTEGER): sent without desde/hasta.
        var tramos = query.GetProperty("restrictions").EnumerateArray().Select(r =>
        {
            Assert.Equal(0, r.GetProperty("desde").GetInt64());
            Assert.Equal(9_007_199_254_740_991, r.GetProperty("hasta").GetInt64());
            return (object)new
            {
                idTramo = r.GetProperty("segment_id").GetInt64(),
                tipo = r.GetProperty("kind").GetString(),
                factor = r.TryGetProperty("factor_permille", out var f) ? f.GetInt32() : (int?)null
            };
        }).ToArray();
        var esperado = query.GetProperty("expected").EnumerateArray()
            .Select(c => (c.GetProperty("cell").GetString()!, c.GetProperty("min_cost_ms").ValueKind == JsonValueKind.Null ? (long?)null : c.GetProperty("min_cost_ms").GetInt64()))
            .ToArray();

        await using var host = await AnalisisHost.StartAsync(servicios: s =>
        {
            for (var i = 0; i < puntos.Length; i++) s.Filas.Add(AnalisisHost.Servicio(i + 1, "Hospital", puntos[i]));
        });
        var response = await host.Post("/api/analisis/escenarios", new { nombre = "V40", tramos }, await host.ConRoles(RolesAlerta.Validador));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var data = await AnalisisHost.Data(response);
        Assert.Equal(esperado, AnalisisHost.Costos(data.GetProperty("resultados").GetProperty("Hospital")));

        // And the stored scenario reads back the same.
        var id = data.GetProperty("escenario").GetProperty("id").GetInt32();
        var leido = await AnalisisHost.Data(await host.Get($"/api/analisis/accesibilidad?escenario={id}&servicio=Hospital", await host.ConRoles(RolesAlerta.Administrador)));
        Assert.Equal(esperado, AnalisisHost.Costos(leido));
    }
}
