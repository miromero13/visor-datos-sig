using System.Net;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>S30 C3: <c>GET /api/incidentes/duplicados</c>: pending pairs of the same type within 400 m and 60 min.</summary>
public sealed class IncidentesDuplicadosTests
{
    private static readonly DateTimeOffset T0 = DateTimeOffset.Parse("2026-12-10T12:00:00Z");
    private static readonly (double Lat, double Lon) Punto = IncidentesHost.SobreTramo60;

    private static Incidente Pendiente(int idTipo, double lat, double lon, DateTimeOffset fecha, string estado = EstadosIncidente.Pendiente) =>
        new(Guid.NewGuid(), IncidenteService.NuevoCodigo(), idTipo, estado, lat, lon, null, null, null, null, OrigenesIncidente.Ciudadano, null, null, fecha);

    // ---- Pair rule (no host) ----

    [Fact]
    public void A_pair_is_two_pending_reports_of_the_same_type_within_400_m_and_60_min_newest_first()
    {
        var viejo = Pendiente(1, -17.78, -63.18, T0);
        var nuevo = Pendiente(1, -17.7830, -63.18, T0.AddMinutes(60));    // ~333.6 m, exactly 60 min
        var lejos = Pendiente(1, -17.7900, -63.18, T0.AddMinutes(10));    // over 700 m from every other report
        var tarde = Pendiente(1, -17.78, -63.18, T0.AddMinutes(61));      // same place, 61 min after viejo
        var otroTipo = Pendiente(2, -17.78, -63.18, T0.AddMinutes(5));
        var validado = Pendiente(1, -17.78, -63.18, T0.AddMinutes(5), EstadosIncidente.Validado);

        var pares = ReglaDuplicados.Pares([viejo, nuevo, lejos, tarde, otroTipo, validado]);

        // nuevo–viejo (333.6 m, 60 min) and tarde–nuevo (333.6 m, 1 min); lejos is too far, tarde–viejo is 61 min apart.
        Assert.Equal(2, pares.Count);
        Assert.Equal((tarde.IdIncidente, nuevo.IdIncidente, 1.0), (pares[0].A.IdIncidente, pares[0].B.IdIncidente, pares[0].MinutosDiferencia));
        Assert.Equal((nuevo.IdIncidente, viejo.IdIncidente, 60.0), (pares[1].A.IdIncidente, pares[1].B.IdIncidente, pares[1].MinutosDiferencia));
        Assert.Equal(Math.Round(IncidenteService.DistanciaM(nuevo.Lat, nuevo.Lon, viejo.Lat, viejo.Lon), 1), pares[1].DistanciaM);
        Assert.InRange(pares[1].DistanciaM, 300, 400);
    }

    [Fact]
    public void The_same_predicate_drives_the_fusion_suggestion_with_its_own_limits()
    {
        var viejo = Pendiente(1, -17.78, -63.18, T0);
        var nuevo = Pendiente(1, -17.7830, -63.18, T0.AddMinutes(30));
        Assert.True(ReglaDuplicados.EsPar(nuevo, viejo, 400, TimeSpan.FromMinutes(60), out var d));
        Assert.False(ReglaDuplicados.EsPar(nuevo, viejo, 100, TimeSpan.FromMinutes(180), out _));
        Assert.False(ReglaDuplicados.EsPar(viejo, nuevo, 400, TimeSpan.FromMinutes(60), out _)); // the second must not be newer
        Assert.Equal(Math.Round(IncidenteService.DistanciaM(nuevo.Lat, nuevo.Lon, viejo.Lat, viejo.Lon), 1), d);
    }

    // ---- Endpoint ----

    [Fact]
    public async Task The_team_gets_the_pending_pairs_with_both_reports()
    {
        await using var host = await IncidentesHost.StartAsync();
        var (ciudadano, _) = await host.Ciudadano();
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var primero = await host.ReportarOk(ciudadano, 1, Punto);
        host.Reloj.Now = host.Reloj.Now.AddMinutes(20);
        var segundo = await host.ReportarOk(ciudadano, 1, (Punto.Lat - 0.002, Punto.Lon)); // ~222 m
        await host.ReportarOk(ciudadano, 6, Punto); // another type: never a pair

        var response = await host.Get(validador, "/api/incidentes/duplicados");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var par = Assert.Single((await IncidentesHost.Data(response)).GetProperty("items").EnumerateArray());
        Assert.Equal(segundo.ToString(), par.GetProperty("a").GetProperty("id").GetString());
        Assert.Equal(primero.ToString(), par.GetProperty("b").GetProperty("id").GetString());
        Assert.Equal("Pendiente", par.GetProperty("a").GetProperty("estado").GetString());
        Assert.Equal("Calle anegada", par.GetProperty("b").GetProperty("tipo").GetString());
        Assert.InRange(par.GetProperty("distanciaM").GetDouble(), 200, 250);
        Assert.Equal(20.0, par.GetProperty("minutosDiferencia").GetDouble());

        // Validating one of them ends the pair.
        Assert.Equal(HttpStatusCode.OK, (await host.Accion(validador, primero, "rechazar", new { motivo = "duplicado" })).StatusCode);
        Assert.Empty((await IncidentesHost.Data(await host.Get(validador, "/api/incidentes/duplicados"))).GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task Only_validators_and_administrators_see_the_pairs()
    {
        await using var host = await IncidentesHost.StartAsync();
        var (ciudadano, _) = await host.Ciudadano();
        var (cuadrilla, _) = await host.ConRoles(RolesAlerta.Cuadrilla);
        var (admin, _) = await host.ConRoles(RolesAlerta.Administrador);

        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Get(null, "/api/incidentes/duplicados")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Get(ciudadano, "/api/incidentes/duplicados")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Get(cuadrilla, "/api/incidentes/duplicados")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Get(admin, "/api/incidentes/duplicados")).StatusCode);
    }
}
