using System.Net;
using System.Text.Json;
using AlertaCore;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// Extensible service catalog CRUD, manual service management with updated address,
/// cache invalidation, and interactive H3 hexagon expansion endpoints.
/// </summary>
public sealed class CatalogoServiciosYHexagonosTests
{
    [Fact]
    public async Task Public_catalog_returns_10_santa_cruz_categories_with_counts()
    {
        await using var host = await AnalisisHost.StartAsync(servicios: s =>
        {
            s.Filas.Add(AnalisisHost.Servicio(1, "Hospital", AnalisisHost.PuntoA, "Hospital San Juan de Dios"));
            s.Filas.Add(AnalisisHost.Servicio(2, "Bomberos", AnalisisHost.PuntoB, "Bomberos UUBR"));
            s.Filas.Add(AnalisisHost.Servicio(3, "Hidrante", AnalisisHost.PuntoA, "Hidrante Plaza 24"));
        });

        var res = await host.Get("/api/public/tipos-servicio");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var items = (await AnalisisHost.Data(res)).GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(10, items.Length);

        var hidrante = items.Single(i => i.GetProperty("codigo").GetString() == "Hidrante");
        Assert.Equal(1, hidrante.GetProperty("cantidad").GetInt32());
        Assert.False(hidrante.GetProperty("enAccesibilidad").GetBoolean());

        var hospital = items.Single(i => i.GetProperty("codigo").GetString() == "Hospital");
        Assert.Equal(1, hospital.GetProperty("cantidad").GetInt32());
        Assert.True(hospital.GetProperty("enAccesibilidad").GetBoolean());
    }

    [Fact]
    public async Task Admin_can_create_new_category_and_validator_cannot()
    {
        await using var host = await AnalisisHost.StartAsync();
        var validador = await host.ConRoles(RolesAlerta.Validador);
        var admin = await host.ConRoles(RolesAlerta.Administrador);

        var payload = new
        {
            codigo = "Helipuerto",
            nombre = "Helipuertos de emergencia",
            descripcion = "Puntos de aterrizaje para evacuación aeromédica.",
            icono = "navigation",
            colorHex = "#0f766e",
            enAccesibilidad = false,
            tagOsmQuery = "[\"aeroway\"=\"helipad\"]",
            orden = 110,
            activo = true
        };

        Assert.Equal(HttpStatusCode.Forbidden, (await host.Post("/api/admin/tipos-servicio", payload, validador)).StatusCode);

        var creado = await host.Post("/api/admin/tipos-servicio", payload, admin);
        Assert.Equal(HttpStatusCode.Created, creado.StatusCode);

        // Cache was invalidated immediately: public catalog now shows 11 types.
        var publico = await AnalisisHost.Data(await host.Get("/api/public/tipos-servicio"));
        Assert.Contains(publico.GetProperty("items").EnumerateArray(),
            t => t.GetProperty("codigo").GetString() == "Helipuerto");
    }

    [Fact]
    public async Task Manual_service_crud_persists_updated_address_and_invalidates_cache_immediately()
    {
        await using var host = await AnalisisHost.StartAsync();
        var validador = await host.ConRoles(RolesAlerta.Validador);
        var admin = await host.ConRoles(RolesAlerta.Administrador);

        var crear = await host.Post("/api/admin/servicios", new
        {
            tipo = "Hidrante",
            nombre = "Hidrante Av. Cristo Redentor 2do Anillo",
            lat = -17.7705,
            lon = -63.1812,
            direccion = "Av. Cristo Redentor esq. 2.º Anillo, lado norte",
            referenciaZona = "Zona Norte / UV-2",
            estadoOperativo = "Operativo",
            notas = "Boca doble 100 mm confirmada por bomberos",
            metadatos = new { presionBar = 4.2, tipoBoca = "Columna" }
        }, validador);
        Assert.Equal(HttpStatusCode.Created, crear.StatusCode);
        var creadoData = await AnalisisHost.Data(crear);
        var id = creadoData.GetProperty("idNumero").GetInt32();
        Assert.Equal("Manual", creadoData.GetProperty("origen").GetString());
        Assert.True(creadoData.GetProperty("verificadoManual").GetBoolean());
        Assert.Equal("Av. Cristo Redentor esq. 2.º Anillo, lado norte", creadoData.GetProperty("direccion").GetString());

        // Visible immediately in public endpoint with search filter.
        var buscado = await AnalisisHost.Data(await host.Get("/api/public/servicios?tipos=Hidrante&q=Cristo%20Redentor"));
        Assert.Single(buscado.GetProperty("items").EnumerateArray());

        // Update address and operational status.
        var editar = await host.Host.Send(HttpMethod.Put, $"/api/admin/servicios/{id}", validador, new
        {
            tipo = "Hidrante",
            nombre = "Hidrante Av. Cristo Redentor 2do Anillo",
            lat = -17.7706,
            lon = -63.1813,
            direccion = "Av. Cristo Redentor #210 esq. 2.º Anillo",
            referenciaZona = "Zona Norte / UV-2",
            estadoOperativo = "Parcial",
            notas = "Válvula requiere llave especial"
        });
        Assert.Equal(HttpStatusCode.OK, editar.StatusCode);
        var editado = await AnalisisHost.Data(editar);
        Assert.Equal("Av. Cristo Redentor #210 esq. 2.º Anillo", editado.GetProperty("direccion").GetString());
        Assert.Equal("Parcial", editado.GetProperty("estadoOperativo").GetString());

        // Only Admin can deactivate.
        Assert.Equal(HttpStatusCode.Forbidden,
            (await host.Host.Send(HttpMethod.Patch, $"/api/admin/servicios/{id}/activo", validador, new { activo = false })).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await host.Host.Send(HttpMethod.Patch, $"/api/admin/servicios/{id}/activo", admin, new { activo = false })).StatusCode);

        var trasBaja = await AnalisisHost.Data(await host.Get("/api/public/servicios?tipos=Hidrante"));
        Assert.Empty(trasBaja.GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task Hexagon_expansion_adds_h3_cells_and_removal_preserves_worldpop_base()
    {
        await using var host = await AnalisisHost.StartAsync();
        var admin = await host.ConRoles(RolesAlerta.Administrador);
        var validador = await host.ConRoles(RolesAlerta.Validador);

        var celdaBase = unchecked((long)AlertaH3.Cell(-17.7833, -63.1821, 9));
        host.Hexagonos.Filas.Add(new PoblacionHex(celdaBase, 250m, "WorldPop 2026", new DateOnly(2026, 1, 1), "WorldPop"));

        // Validator cannot expand, only inspect coverage.
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Post("/api/admin/hexagonos/expandir", new
        {
            modo = "anillos",
            lat = -17.7833,
            lon = -63.1821,
            anillosK = 1
        }, validador)).StatusCode);

        // Expand 1 ring around Plaza 24 de Septiembre (7 cells total: 1 existing + 6 new).
        var exp = await host.Post("/api/admin/hexagonos/expandir", new
        {
            modo = "anillos",
            lat = -17.7833,
            lon = -63.1821,
            anillosK = 1
        }, admin);
        Assert.Equal(HttpStatusCode.OK, exp.StatusCode);
        var expData = await AnalisisHost.Data(exp);
        Assert.Equal(7, expData.GetProperty("solicitados").GetInt32());
        Assert.Equal(6, expData.GetProperty("agregados").GetInt32());
        Assert.Equal(1, expData.GetProperty("yaExistentes").GetInt32());

        // Coverage endpoint reports both DB and road-graph cells filtered by bbox.
        var cob = await AnalisisHost.Data(await host.Get("/api/analisis/hexagonos/cobertura?bbox=-63.20,-17.80,-63.16,-17.76", validador));
        var resumen = cob.GetProperty("resumen");
        Assert.Equal(6, resumen.GetProperty("expansionPanel").GetInt32());
        Assert.Equal(2, cob.GetProperty("presets").GetArrayLength());

        // Removing expansion over the same bbox removes only the 6 ExpansionPanel cells, never WorldPop.
        var quitar = await host.Post("/api/admin/hexagonos/quitar-expansion", new
        {
            bbox = new { sur = -17.80, oeste = -63.20, norte = -17.76, este = -63.16 }
        }, admin);
        Assert.Equal(HttpStatusCode.OK, quitar.StatusCode);
        Assert.Equal(6, (await AnalisisHost.Data(quitar)).GetProperty("eliminados").GetInt32());
        Assert.Single(host.Hexagonos.Filas);
        Assert.Equal("WorldPop", host.Hexagonos.Filas[0].Origen);
    }

    [Fact]
    public async Task Hexagon_expansion_by_bbox_enforces_configured_limit()
    {
        await using var host = await AnalisisHost.StartAsync(settings: new Dictionary<string, string?>
        {
            ["CatalogoExterno:MaxHexagonosPorExpansion"] = "25"
        });
        var admin = await host.ConRoles(RolesAlerta.Administrador);

        var res = await host.Post("/api/admin/hexagonos/expandir", new
        {
            modo = "bbox",
            bbox = new { sur = -17.86, oeste = -63.24, norte = -17.72, este = -63.10 }
        }, admin);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Gran_santa_cruz_preset_succeeds_under_default_limit_and_non_res9_cell_is_rejected()
    {
        await using var host = await AnalisisHost.StartAsync();
        var admin = await host.ConRoles(RolesAlerta.Administrador);

        var presetRes = await host.Post("/api/admin/hexagonos/expandir", new
        {
            modo = "preset",
            preset = "gran-santa-cruz"
        }, admin);
        Assert.Equal(HttpStatusCode.OK, presetRes.StatusCode);
        var data = await AnalisisHost.Data(presetRes);
        Assert.True(data.GetProperty("agregados").GetInt32() > 15_000);

        // H3 resolution-7 cell must be rejected in modo=celdas.
        var res7Hex = AlertaH3.Cell(-17.7833, -63.1821, 7).ToString("x");
        var badRes = await host.Post("/api/admin/hexagonos/expandir", new
        {
            modo = "celdas",
            celdas = new[] { res7Hex }
        }, admin);
        Assert.Equal(HttpStatusCode.BadRequest, badRes.StatusCode);
    }
}
