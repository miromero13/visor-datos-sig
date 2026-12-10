using System.Data.SqlTypes;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace VisorDatosSig.Api.Tests;

public sealed class PrioridadIncidenteEndpointTests
{
    private const string Catalogo = "/api/admin/tipos-incidente";
    private const string Tipo = Catalogo + "/3";
    private const string Bandeja = "/api/incidentes";
    private const string Orden = Bandeja + "?orden=prioridad";
    private const string Actualizacion = "AlertaTipoIncidenteActualizado;";
    private const string PrioridadInvalida = "La prioridad debe ser un entero de 1 a 2147483647 o null.";

    private static Task<HttpResponseMessage> Cambiar(IncidentesHost host, string? token, object body, string path = Tipo) =>
        host.Host.Send(HttpMethod.Put, path, token, body);

    private static async Task<JsonElement> CatalogoGuardado(IncidentesHost host, string admin)
    {
        var response = await host.Get(admin, Catalogo);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await IncidentesHost.Data(response)).GetProperty("items");
    }

    private static int Auditorias(CapturedLogs logs) => logs.Messages.Count(m => m.Contains(Actualizacion, StringComparison.Ordinal));

    [Fact]
    public async Task Admin_priority_is_nullable_persisted_and_not_written_twice()
    {
        using var logs = new CapturedLogs();
        await using var host = await IncidentesHost.StartAsync();
        host.Host.App.Services.GetRequiredService<Microsoft.Extensions.Logging.ILoggerFactory>().AddProvider(logs);
        var (admin, _) = await host.ConRoles(RolesAlerta.Administrador);
        var inicial = await CatalogoGuardado(host, admin);
        Assert.Equal(new[] { ("CanalDesbordado", 1), ("CalleBloqueada", 1) },
            inicial.EnumerateArray().Where(t => t.GetProperty("prioridad").ValueKind != JsonValueKind.Null)
                .Select(t => (t.GetProperty("codigo").GetString()!, t.GetProperty("prioridad").GetInt32())));

        async Task<JsonElement> Guardar(object body)
        {
            var response = await Cambiar(host, admin, body);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var tipo = await IncidentesHost.Data(response);
            Assert.Equal(tipo.GetRawText(), (await CatalogoGuardado(host, admin))[2].GetRawText());
            return tipo;
        }

        Assert.Equal(int.MaxValue, (await Guardar(new { prioridad = int.MaxValue })).GetProperty("prioridad").GetInt32());
        Assert.Equal(1, Auditorias(logs));
        Assert.Equal(int.MaxValue, (await Guardar(new { prioridad = int.MaxValue })).GetProperty("prioridad").GetInt32());
        Assert.Equal(1, Auditorias(logs));

        var legado = await Guardar(new { factorPenalizacion = 2500, radioPenalizacionM = 80, vigenciaPorDefectoHoras = 10 });
        Assert.Equal((int.MaxValue, 2500, 80, 10),
            (legado.GetProperty("prioridad").GetInt32(), legado.GetProperty("factorPenalizacion").GetInt32(),
             legado.GetProperty("radioPenalizacionM").GetInt32(), legado.GetProperty("vigenciaPorDefectoHoras").GetInt32()));
        var limpio = await Guardar(new { prioridad = (int?)null });
        Assert.Equal(JsonValueKind.Null, limpio.GetProperty("prioridad").ValueKind);
        Assert.Equal((2500, 80, 10), (limpio.GetProperty("factorPenalizacion").GetInt32(),
            limpio.GetProperty("radioPenalizacionM").GetInt32(), limpio.GetProperty("vigenciaPorDefectoHoras").GetInt32()));
        Assert.Equal(3, Auditorias(logs));
        Assert.Equal(JsonValueKind.Null, (await Guardar(new { prioridad = (int?)null })).GetProperty("prioridad").ValueKind);
        Assert.Equal(3, Auditorias(logs));
        Assert.Equal(1, (await Guardar(new { prioridad = 1 })).GetProperty("prioridad").GetInt32());
        Assert.Equal(4, Auditorias(logs));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("2147483648")]
    [InlineData("1.5")]
    [InlineData("\"2\"")]
    [InlineData("true")]
    [InlineData("{}")]
    [InlineData("[]")]
    public async Task Invalid_priority_leaves_all_admin_defaults_and_audit_unchanged(string prioridad)
    {
        using var logs = new CapturedLogs();
        await using var host = await IncidentesHost.StartAsync();
        host.Host.App.Services.GetRequiredService<Microsoft.Extensions.Logging.ILoggerFactory>().AddProvider(logs);
        var (admin, _) = await host.ConRoles(RolesAlerta.Administrador);
        var antes = (await CatalogoGuardado(host, admin)).GetRawText();
        using var body = JsonDocument.Parse($$"""{"prioridad":{{prioridad}},"factorPenalizacion":2000,"radioPenalizacionM":100,"vigenciaPorDefectoHoras":5}""");

        var response = await Cambiar(host, admin, body.RootElement);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(PrioridadInvalida, await AlertaHost.Detail(response));
        Assert.Equal(antes, (await CatalogoGuardado(host, admin)).GetRawText());
        Assert.Equal(0, Auditorias(logs));
    }

    [Fact]
    public async Task Priority_does_not_bypass_existing_admin_validation_or_authorization()
    {
        using var logs = new CapturedLogs();
        await using var host = await IncidentesHost.StartAsync();
        host.Host.App.Services.GetRequiredService<Microsoft.Extensions.Logging.ILoggerFactory>().AddProvider(logs);
        var (admin, _) = await host.ConRoles(RolesAlerta.Administrador);
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var (cuadrilla, _) = await host.ConRoles(RolesAlerta.Cuadrilla);
        var (ciudadano, _) = await host.Ciudadano();
        var antes = (await CatalogoGuardado(host, admin)).GetRawText();

        Assert.Equal(HttpStatusCode.Unauthorized, (await Cambiar(host, null, new { prioridad = 2 })).StatusCode);
        foreach (var token in new[] { validador, cuadrilla, ciudadano })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await host.Get(token, Catalogo)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await Cambiar(host, token, new { prioridad = 2 })).StatusCode);
        }

        var casos = new (string Path, object Body, string Detail)[]
        {
            (Tipo, new { prioridad = 2, factorPenalizacion = 999 }, "El factor de penalización va en milésimas y debe ser 1000 o más."),
            (Tipo, new { prioridad = 2, radioPenalizacionM = 5001 }, "El radio de penalización debe ser de 1 a 5000 metros."),
            (Tipo, new { prioridad = 2, vigenciaPorDefectoHoras = 8761 }, "La vigencia por defecto debe ser de 1 a 8760 horas."),
            (Catalogo + "/6", new { prioridad = 2, radioPenalizacionM = 100 }, "El factor y el radio solo se configuran en tipos que penalizan el ruteo.")
        };
        foreach (var (path, body, detail) in casos)
        {
            var response = await Cambiar(host, admin, body, path);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(detail, await AlertaHost.Detail(response));
        }

        var ausente = await Cambiar(host, admin, new { prioridad = 2 }, Catalogo + "/99");
        Assert.Equal(HttpStatusCode.NotFound, ausente.StatusCode);
        Assert.Equal("El tipo de incidente no existe.", await AlertaHost.Detail(ausente));
        Assert.Equal(antes, (await CatalogoGuardado(host, admin)).GetRawText());
        Assert.Equal(0, Auditorias(logs));
    }

    [Fact]
    public async Task Priority_inbox_orders_all_pending_reports_before_paging_and_keeps_the_unflagged_order()
    {
        await using var host = await IncidentesHost.StartAsync();
        var (admin, _) = await host.ConRoles(RolesAlerta.Administrador);
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var (ciudadano, _) = await host.Ciudadano();

        async Task<Guid> Reportar(int tipo, int minutos = 0)
        {
            host.Reloj.Now = host.Reloj.Now.AddMinutes(minutos);
            return await host.ReportarOk(ciudadano, tipo, IncidentesHost.SobreTramo60);
        }

        var sinPrioridadViejo = await Reportar(6);
        var segundaPrioridad = await Reportar(3, 1);
        var rechazado = await Reportar(5, 1);
        Assert.Equal(HttpStatusCode.OK, (await host.Accion(validador, rechazado, "rechazar", new { motivo = "Duplicado" })).StatusCode);
        var altaVieja = await Reportar(5, 1);
        var empateA = await Reportar(5, 1);
        var empateB = await Reportar(5);
        var sinPrioridadNuevo = await Reportar(6, 1);
        Assert.Equal(HttpStatusCode.OK, (await Cambiar(host, admin, new { prioridad = 2 })).StatusCode);

        async Task<Guid[]> Leer(string uri, int pagina, int tamano)
        {
            var response = await host.Get(validador, uri);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var data = await IncidentesHost.Data(response);
            Assert.Equal((6, pagina, tamano), (data.GetProperty("total").GetInt32(),
                data.GetProperty("page").GetInt32(), data.GetProperty("pageSize").GetInt32()));
            return data.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()).ToArray();
        }

        var empate = new[] { empateA, empateB }.OrderBy(id => new SqlGuid(id)).ToArray();
        Assert.Equal([altaVieja, empate[0]], await Leer(Orden + "&pageSize=2", 1, 2));
        Assert.Equal([empate[1], segundaPrioridad], await Leer(Orden + "&estado=Pendiente&page=2&pageSize=2", 2, 2));
        Assert.Equal([sinPrioridadViejo, sinPrioridadNuevo], await Leer(Orden + "&page=3&pageSize=2", 3, 2));
        Assert.Empty(await Leer(Orden + "&page=4&pageSize=2", 4, 2));
        var legado = await Leer(Bandeja, 1, 50);
        Assert.Equal(legado, await Leer(Bandeja + "?orden=", 1, 50));
        Assert.Equal(sinPrioridadNuevo, legado[0]);
        Assert.Equal(empate, legado[1..3].OrderBy(id => new SqlGuid(id)));
        Assert.Equal([altaVieja, segundaPrioridad, sinPrioridadViejo], legado[3..]);
    }

    [Fact]
    public async Task Priority_inbox_rejects_non_team_requests_and_order_on_non_pending_states()
    {
        await using var host = await IncidentesHost.StartAsync();
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var (ciudadano, _) = await host.Ciudadano();
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Get(null, Orden)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Get(ciudadano, Orden)).StatusCode);

        foreach (var estado in new[] { "Validado", "Pendiente,Validado", "," })
        {
            var response = await host.Get(validador, Orden + "&estado=" + estado);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("orden=prioridad solo está disponible para incidentes pendientes.", await AlertaHost.Detail(response));
        }

        var ordenInvalido = await host.Get(validador, Bandeja + "?orden=nuevo");
        Assert.Equal(HttpStatusCode.BadRequest, ordenInvalido.StatusCode);
        Assert.Equal("El único orden admitido es prioridad.", await AlertaHost.Detail(ordenInvalido));
    }
}
