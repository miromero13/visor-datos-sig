using System.Net;
using AlertaCore;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// S30 C1: <c>POST /api/incidentes/{id}/validar</c> accepts an optional <c>tipoRestriccion</c> (Bloqueo | Penalizacion).
/// Absent keeps today's behaviour (the type decides); a Penalizacion uses the type's factor, else 3 (3000 thousandths).
/// <c>GET /api/incidentes/{id}</c> shows <c>tipoRestriccionSugerido</c> and <c>factorPenalizacion</c>.
/// </summary>
public sealed class ValidarTipoRestriccionTests
{
    private static readonly (double Lat, double Lon) Punto = IncidentesHost.SobreTramo60;
    private const int CalleAnegada = 1;
    private const int SumideroTapado = 2;
    private const int CanalDesbordado = 3;
    private const int Bache = 6;

    // ---- Factor rule (no host) ----

    [Fact]
    public void The_factor_is_the_type_factor_or_3_and_the_suggestion_comes_from_the_type()
    {
        var canal = CatalogoIncidentes.Tipos.Single(t => t.IdTipo == CanalDesbordado);
        Assert.Equal(3000u, ReglaRestriccion.FactorPorDefecto);
        Assert.Equal(3000u, ReglaRestriccion.Factor(canal));
        Assert.Equal(1500u, ReglaRestriccion.Factor(canal with { FactorPenalizacion = 1500 }));
        Assert.Equal(RestriccionesRuteo.Penalizacion, ReglaRestriccion.Sugerido(canal));
        Assert.Equal(RestriccionesRuteo.Bloqueo, ReglaRestriccion.Sugerido(CatalogoIncidentes.Tipos.Single(t => t.IdTipo == CalleAnegada)));
        Assert.Null(ReglaRestriccion.Sugerido(CatalogoIncidentes.Tipos.Single(t => t.IdTipo == Bache)));
    }

    [Theory]
    [InlineData("Bloqueo", "Bloqueo")]
    [InlineData("penalizacion", "Penalizacion")]
    [InlineData(" BLOQUEO ", "Bloqueo")]
    [InlineData("Ninguna", null)]
    [InlineData("", null)]
    [InlineData("Penalización", null)]
    public void Only_Bloqueo_and_Penalizacion_are_accepted(string texto, string? esperado) =>
        Assert.Equal(esperado, ReglaRestriccion.Normalizar(texto));

    // ---- Endpoint ----

    [Fact]
    public async Task Without_tipoRestriccion_validation_keeps_todays_behaviour()
    {
        await using var host = await IncidentesHost.StartAsync();
        var (ciudadano, _) = await host.Ciudadano();
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var anegada = await host.ReportarOk(ciudadano, CalleAnegada, Punto);
        var canal = await host.ReportarOk(ciudadano, CanalDesbordado, Punto);
        var bache = await host.ReportarOk(ciudadano, Bache, Punto);

        Assert.Equal(HttpStatusCode.OK, (await host.Accion(validador, anegada, "validar")).StatusCode);
        var bloqueo = Assert.Single(host.Restricciones.Filas);
        Assert.Equal((60L, RestrictionKind.Bloqueo, (uint?)null), (bloqueo.IdTramo, bloqueo.Tipo, bloqueo.Factor));

        // An unconfigured penalizing type still needs factor and radius (409) when the validator does not choose.
        var sinConfigurar = await host.Accion(validador, canal, "validar");
        Assert.Equal(HttpStatusCode.Conflict, sinConfigurar.StatusCode);
        Assert.Equal(EstadosIncidente.Pendiente, host.Incidentes.Get(canal)!.Estado);

        Assert.Equal(HttpStatusCode.OK, (await host.Accion(validador, bache, "validar")).StatusCode);
        Assert.Single(host.Restricciones.Filas);
    }

    [Fact]
    public async Task Choosing_Penalizacion_on_a_blocking_type_penalizes_with_factor_3_by_default()
    {
        await using var host = await IncidentesHost.StartAsync();
        var (ciudadano, _) = await host.Ciudadano();
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var id = await host.ReportarOk(ciudadano, CalleAnegada, Punto);

        var response = await host.Accion(validador, id, "validar", new { tipoRestriccion = "Penalizacion" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var restriccion = Assert.Single(host.Restricciones.Filas);
        Assert.Equal((60L, RestrictionKind.Penalizacion, (uint?)3000, (Guid?)id), (restriccion.IdTramo, restriccion.Tipo, restriccion.Factor, restriccion.IdIncidente));
        var dto = Assert.Single((await IncidentesHost.Data(response)).GetProperty("restricciones").EnumerateArray());
        Assert.Equal(("Penalizacion", 3000), (dto.GetProperty("tipo").GetString(), dto.GetProperty("factor").GetInt32()));
        Assert.Equal(EstadosIncidente.Validado, host.Incidentes.Get(id)!.Estado);
    }

    [Fact]
    public async Task Choosing_Penalizacion_uses_the_configured_factor_of_the_type()
    {
        await using var host = await IncidentesHost.StartAsync();
        var (ciudadano, _) = await host.Ciudadano();
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        await host.ConfigurarPenalizacion(SumideroTapado, factor: 1500, radioM: 40);
        var id = await host.ReportarOk(ciudadano, SumideroTapado, Punto);

        Assert.Equal(HttpStatusCode.OK, (await host.Accion(validador, id, "validar", new { tipoRestriccion = "penalizacion" })).StatusCode);

        var restriccion = Assert.Single(host.Restricciones.Filas);
        Assert.Equal((60L, RestrictionKind.Penalizacion, (uint?)1500), (restriccion.IdTramo, restriccion.Tipo, restriccion.Factor));
    }

    [Fact]
    public async Task Choosing_Penalizacion_on_an_unconfigured_penalizing_type_uses_3_and_the_snapped_segment()
    {
        await using var host = await IncidentesHost.StartAsync();
        var (ciudadano, _) = await host.Ciudadano();
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var id = await host.ReportarOk(ciudadano, CanalDesbordado, Punto);

        Assert.Equal(HttpStatusCode.OK, (await host.Accion(validador, id, "validar", new { tipoRestriccion = "Penalizacion" })).StatusCode);

        var restriccion = Assert.Single(host.Restricciones.Filas);
        Assert.Equal((60L, RestrictionKind.Penalizacion, (uint?)3000), (restriccion.IdTramo, restriccion.Tipo, restriccion.Factor));
    }

    [Fact]
    public async Task Choosing_Bloqueo_on_a_penalizing_type_blocks_without_factor()
    {
        await using var host = await IncidentesHost.StartAsync();
        var (ciudadano, _) = await host.Ciudadano();
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        await host.ConfigurarPenalizacion(CanalDesbordado, factor: 2000, radioM: 500);
        var id = await host.ReportarOk(ciudadano, CanalDesbordado, Punto);

        Assert.Equal(HttpStatusCode.OK, (await host.Accion(validador, id, "validar", new { tipoRestriccion = "Bloqueo", tramos = new[] { 60L } })).StatusCode);

        var restriccion = Assert.Single(host.Restricciones.Filas);
        Assert.Equal((60L, RestrictionKind.Bloqueo, (uint?)null), (restriccion.IdTramo, restriccion.Tipo, restriccion.Factor));
    }

    [Fact]
    public async Task Choosing_a_restriction_on_a_type_without_routing_effect_restricts_the_snapped_segment()
    {
        await using var host = await IncidentesHost.StartAsync();
        var (ciudadano, _) = await host.Ciudadano();
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var id = await host.ReportarOk(ciudadano, Bache, Punto);

        Assert.Equal(HttpStatusCode.OK, (await host.Accion(validador, id, "validar", new { tipoRestriccion = "Bloqueo" })).StatusCode);

        var restriccion = Assert.Single(host.Restricciones.Filas);
        Assert.Equal((60L, RestrictionKind.Bloqueo), (restriccion.IdTramo, restriccion.Tipo));
    }

    [Fact]
    public async Task An_unknown_tipoRestriccion_is_400_and_changes_nothing()
    {
        await using var host = await IncidentesHost.StartAsync();
        var (ciudadano, _) = await host.Ciudadano();
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var id = await host.ReportarOk(ciudadano, CalleAnegada, Punto);

        var response = await host.Accion(validador, id, "validar", new { tipoRestriccion = "Ninguna" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("tipoRestriccion debe ser Bloqueo o Penalizacion.", await AlertaHost.Detail(response));
        Assert.Empty(host.Restricciones.Filas);
        Assert.Equal(EstadosIncidente.Pendiente, host.Incidentes.Get(id)!.Estado);
    }

    [Fact]
    public async Task Choosing_a_restriction_without_a_graph_is_503_and_changes_nothing()
    {
        await using var host = await IncidentesHost.StartAsync(grafo: null);
        var (ciudadano, _) = await host.Ciudadano();
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var id = await host.ReportarOk(ciudadano, Bache, Punto);

        var response = await host.Accion(validador, id, "validar", new { tipoRestriccion = "Penalizacion" });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(EstadosIncidente.Pendiente, host.Incidentes.Get(id)!.Estado);
    }

    [Fact]
    public async Task The_detail_shows_the_suggested_restriction_and_the_penalty_factor()
    {
        await using var host = await IncidentesHost.StartAsync();
        var (ciudadano, _) = await host.Ciudadano();
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        await host.ConfigurarPenalizacion(SumideroTapado, factor: 1500, radioM: 40);
        var anegada = await host.ReportarOk(ciudadano, CalleAnegada, Punto);
        var sumidero = await host.ReportarOk(ciudadano, SumideroTapado, Punto);
        var bache = await host.ReportarOk(ciudadano, Bache, Punto);

        var a = await IncidentesHost.Data(await host.Get(validador, $"/api/incidentes/{anegada}"));
        var s = await IncidentesHost.Data(await host.Get(validador, $"/api/incidentes/{sumidero}"));
        var b = await IncidentesHost.Data(await host.Get(validador, $"/api/incidentes/{bache}"));

        Assert.Equal(("Bloqueo", 3000), (a.GetProperty("tipoRestriccionSugerido").GetString(), a.GetProperty("factorPenalizacion").GetInt32()));
        Assert.Equal(("Penalizacion", 1500), (s.GetProperty("tipoRestriccionSugerido").GetString(), s.GetProperty("factorPenalizacion").GetInt32()));
        Assert.Equal(System.Text.Json.JsonValueKind.Null, b.GetProperty("tipoRestriccionSugerido").ValueKind);
        Assert.Equal(3000, b.GetProperty("factorPenalizacion").GetInt32());
        // Existing fields are unchanged.
        Assert.Equal(new long[] { 60L }, a.GetProperty("tramosSugeridos").EnumerateArray().Select(e => e.GetInt64()));
    }
}
