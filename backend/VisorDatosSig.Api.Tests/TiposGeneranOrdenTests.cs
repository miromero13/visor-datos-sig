using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// T74 / S34: the per-type «Genera orden de cuadrilla» switch (ScriptDatabase/29_Tipos_Generan_Orden.sql) replaces the
/// fixed list of types whose validated incidents generate crew orders. Seeded on for Sumidero tapado, Canal desbordado,
/// Calle anegada and Calle bloqueada; an administrator changes it per type.
/// </summary>
public sealed class TiposGeneranOrdenTests
{
    private const string Nombre = "29_Tipos_Generan_Orden.sql";
    private const string Catalogo = "/api/admin/tipos-incidente";
    private const string Actualizacion = "AlertaTipoIncidenteActualizado;";
    private const string Invalido = "Indicá generaOrdenCuadrilla con true o false.";
    private const int CalleBloqueada = 5;
    private const string NoGeneraSembrado = "Solo los incidentes de tipo Calle anegada, Sumidero tapado, Canal desbordado o Calle bloqueada generan órdenes de cuadrilla.";
    private static string ScriptsDirectory => DatabaseScriptPath.Find() ?? throw new InvalidOperationException("ScriptDatabase not found.");
    private static string Script => File.ReadAllText(Path.Combine(ScriptsDirectory, Nombre));

    private static int Auditorias(CapturedLogs logs) => logs.Messages.Count(m => m.Contains(Actualizacion, StringComparison.Ordinal));

    private static async Task<JsonElement> CatalogoAdmin(CuadrillasHost host, string admin)
    {
        var response = await host.Incidentes.Get(admin, Catalogo);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await IncidentesHost.Data(response)).GetProperty("items");
    }

    private static string[] ConOrden(JsonElement tipos) =>
        tipos.EnumerateArray().Where(t => t.GetProperty("generaOrdenCuadrilla").GetBoolean()).Select(t => t.GetProperty("codigo").GetString()!).ToArray();

    // ---- Script 29 (no SQL Server needed) ----

    [Fact]
    public void The_script_runs_last_after_28_and_is_applied_to_existing_databases()
    {
        var scripts = DatabaseScriptRunner.Scripts.ToList();
        Assert.Equal(scripts.IndexOf("28_Rutas_Sin_Ruta_Segura.sql") + 1, scripts.IndexOf(Nombre));
        Assert.Equal(Nombre, scripts[^1]);
        Assert.Equal(scripts.OrderBy(s => s, StringComparer.Ordinal), scripts);
        Assert.Contains(Nombre, DatabaseScriptRunner.ScriptsIdempotentes);
        Assert.True(File.Exists(Path.Combine(ScriptsDirectory, Nombre)));
    }

    [Fact]
    public void The_script_adds_the_switch_once_and_seeds_the_four_types_only_when_the_column_is_new()
    {
        Assert.StartsWith("USE VisorDatosSIG;", Script);
        Assert.DoesNotMatch(new Regex(@"\bDROP\b|\bDELETE\b|\bTRUNCATE\b|\bINSERT\b|\bMERGE\b|\bCREATE TABLE\b", RegexOptions.IgnoreCase), Script);
        Assert.Contains("IF COL_LENGTH(N'dbo.TiposIncidente', N'GeneraOrdenCuadrilla') IS NULL", Script);
        Assert.Contains("ALTER TABLE dbo.TiposIncidente ADD GeneraOrdenCuadrilla BIT NOT NULL", Script);
        Assert.Contains("CONSTRAINT DF_TiposIncidente_GeneraOrdenCuadrilla DEFAULT (0)", Script);
        // The only UPDATE seeds the four types and sits inside the block that adds the column: a re-run keeps admin changes.
        var update = Assert.Single(Regex.Matches(Script, @"\bUPDATE\b", RegexOptions.IgnoreCase));
        var bloque = Script.IndexOf("IF COL_LENGTH(N'dbo.TiposIncidente', N'GeneraOrdenCuadrilla') IS NULL", StringComparison.Ordinal);
        var fin = Script.IndexOf("END;", bloque, StringComparison.Ordinal);
        Assert.InRange(update.Index, bloque, fin);
        Assert.Contains("SET GeneraOrdenCuadrilla = 1", Script);
        Assert.Contains("WHERE Codigo IN (''SumideroTapado'', ''CanalDesbordado'', ''CalleAnegada'', ''CalleBloqueada'')", Script);
        Assert.DoesNotMatch(new Regex(@"dbo\.(Asignaciones|AsignacionDetalles|MonitoreoTracking|CodigosFijos|Lotes|Manzanas|Vias|Usuarios|UsuariosRoles|Roles)\b"), Script);
    }

    // ---- Orders follow the switch ----

    [Theory]
    [InlineData(CuadrillasHost.CalleAnegada)]
    [InlineData(CalleBloqueada)]
    public async Task Seeded_street_types_now_generate_corrective_orders(int idTipo)
    {
        await using var host = await CuadrillasHost.StartAsync();
        var incidente = await host.IncidenteValidado(idTipo);
        var (_, idCuadrilla) = await host.Cuadrilla();

        var response = await host.Crear(await host.Validador(), incidente, idCuadrilla);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var orden = Assert.Single(host.Datos.Ordenes).Value;
        Assert.Equal((incidente, idCuadrilla, TiposOrden.Correctiva, EstadosOrden.Asignada), (orden.IdIncidente!.Value, orden.IdCuenta!.Value, orden.Tipo, orden.Estado));
    }

    [Theory]
    [InlineData(CuadrillasHost.FugaAgua)]
    [InlineData(CuadrillasHost.Bache)]
    public async Task Types_with_the_switch_off_are_refused_naming_the_enabled_types(int idTipo)
    {
        await using var host = await CuadrillasHost.StartAsync();
        var incidente = await host.IncidenteValidado(idTipo);
        var (_, idCuadrilla) = await host.Cuadrilla();

        var response = await host.Crear(await host.Validador(), incidente, idCuadrilla);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal(NoGeneraSembrado, await AlertaHost.Detail(response));
        Assert.Empty(host.Datos.Ordenes);
    }

    [Fact]
    public async Task The_administrator_switch_decides_which_types_generate_orders_and_the_message_follows_it()
    {
        await using var host = await CuadrillasHost.StartAsync();
        var (admin, _) = await host.Incidentes.ConRoles(RolesAlerta.Administrador);
        var (_, idCuadrilla) = await host.Cuadrilla();
        var sumidero = await host.IncidenteValidado(CuadrillasHost.SumideroTapado);
        var bache = await host.IncidenteValidado(CuadrillasHost.Bache);

        Assert.Equal(HttpStatusCode.OK, (await host.Host.Send(HttpMethod.Put, Catalogo + "/2", admin, new { generaOrdenCuadrilla = false })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Host.Send(HttpMethod.Put, Catalogo + "/6", admin, new { generaOrdenCuadrilla = true })).StatusCode);

        var rechazada = await host.Crear(await host.Validador(), sumidero, idCuadrilla);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, rechazada.StatusCode);
        Assert.Equal("Solo los incidentes de tipo Calle anegada, Canal desbordado, Calle bloqueada o Bache generan órdenes de cuadrilla.", await AlertaHost.Detail(rechazada));
        Assert.Empty(host.Datos.Ordenes);
        Assert.Equal(HttpStatusCode.Created, (await host.Crear(await host.Validador(), bache, idCuadrilla)).StatusCode);

        foreach (var id in new[] { 1, 3, 5, 6 })
            Assert.Equal(HttpStatusCode.OK, (await host.Host.Send(HttpMethod.Put, $"{Catalogo}/{id}", admin, new { generaOrdenCuadrilla = false })).StatusCode);
        var ninguno = await host.Crear(await host.Validador(), sumidero, idCuadrilla);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, ninguno.StatusCode);
        Assert.Equal("Ningún tipo de incidente genera órdenes de cuadrilla. Pedile a un administrador que lo habilite en «Tipos de incidente».", await AlertaHost.Detail(ninguno));
        Assert.Single(host.Datos.Ordenes);
    }

    // ---- Administration and payloads ----

    [Fact]
    public async Task Admin_and_public_catalogs_carry_the_switch_seeded_on_four_types()
    {
        await using var host = await CuadrillasHost.StartAsync();
        var (admin, _) = await host.Incidentes.ConRoles(RolesAlerta.Administrador);
        Assert.Equal(["CalleAnegada", "SumideroTapado", "CanalDesbordado", "CalleBloqueada"], ConOrden(await CatalogoAdmin(host, admin)));

        var publico = await host.Incidentes.Get(null, "/api/public/tipos-incidente");
        Assert.Equal(HttpStatusCode.OK, publico.StatusCode);
        var tipos = (await IncidentesHost.Data(publico)).GetProperty("categorias").EnumerateArray().SelectMany(c => c.GetProperty("tipos").EnumerateArray()).ToArray();
        Assert.Equal(15, tipos.Length);
        Assert.Equal(["CalleAnegada", "SumideroTapado", "CanalDesbordado", "CalleBloqueada"],
            tipos.Where(t => t.GetProperty("generaOrdenCuadrilla").GetBoolean()).Select(t => t.GetProperty("codigo").GetString()));
    }

    [Fact]
    public async Task The_switch_is_persisted_audited_once_and_keeps_the_other_values()
    {
        using var logs = new CapturedLogs();
        await using var host = await CuadrillasHost.StartAsync();
        host.Host.App.Services.GetRequiredService<Microsoft.Extensions.Logging.ILoggerFactory>().AddProvider(logs);
        var (admin, _) = await host.Incidentes.ConRoles(RolesAlerta.Administrador);
        var antes = (await CatalogoAdmin(host, admin))[5];

        async Task<JsonElement> Guardar(object body)
        {
            var response = await host.Host.Send(HttpMethod.Put, Catalogo + "/6", admin, body);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var tipo = await IncidentesHost.Data(response);
            Assert.Equal(tipo.GetRawText(), (await CatalogoAdmin(host, admin))[5].GetRawText());
            return tipo;
        }

        var encendido = await Guardar(new { generaOrdenCuadrilla = true });
        Assert.True(encendido.GetProperty("generaOrdenCuadrilla").GetBoolean());
        Assert.Equal((antes.GetProperty("vigenciaPorDefectoHoras").GetInt32(), JsonValueKind.Null),
            (encendido.GetProperty("vigenciaPorDefectoHoras").GetInt32(), encendido.GetProperty("prioridad").ValueKind));
        Assert.Equal(1, Auditorias(logs));
        Assert.Contains(logs.Messages, m => m.Contains(Actualizacion, StringComparison.Ordinal) && m.Contains("tipo:6;", StringComparison.Ordinal) && m.Contains(";generaOrden:true", StringComparison.Ordinal));
        // The same value again changes nothing and is not recorded twice.
        Assert.True((await Guardar(new { generaOrdenCuadrilla = true })).GetProperty("generaOrdenCuadrilla").GetBoolean());
        Assert.Equal(1, Auditorias(logs));
        // Another field leaves the switch as saved; switching it off with a priority records both.
        Assert.True((await Guardar(new { vigenciaPorDefectoHoras = 100 })).GetProperty("generaOrdenCuadrilla").GetBoolean());
        Assert.Equal(2, Auditorias(logs));
        var apagado = await Guardar(new { generaOrdenCuadrilla = false, prioridad = 3 });
        Assert.Equal((false, 3, 100), (apagado.GetProperty("generaOrdenCuadrilla").GetBoolean(), apagado.GetProperty("prioridad").GetInt32(), apagado.GetProperty("vigenciaPorDefectoHoras").GetInt32()));
        Assert.Equal(3, Auditorias(logs));
        Assert.Contains(logs.Messages, m => m.Contains(";prioridad:3;generaOrden:false", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"true\"")]
    [InlineData("1")]
    [InlineData("0")]
    [InlineData("{}")]
    [InlineData("[]")]
    public async Task An_invalid_switch_changes_nothing_and_is_not_audited(string valor)
    {
        using var logs = new CapturedLogs();
        await using var host = await CuadrillasHost.StartAsync();
        host.Host.App.Services.GetRequiredService<Microsoft.Extensions.Logging.ILoggerFactory>().AddProvider(logs);
        var (admin, _) = await host.Incidentes.ConRoles(RolesAlerta.Administrador);
        var antes = (await CatalogoAdmin(host, admin)).GetRawText();
        using var body = JsonDocument.Parse($$"""{"generaOrdenCuadrilla":{{valor}},"prioridad":2,"vigenciaPorDefectoHoras":5}""");

        var response = await host.Host.Send(HttpMethod.Put, Catalogo + "/2", admin, body.RootElement);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(Invalido, await AlertaHost.Detail(response));
        Assert.Equal(antes, (await CatalogoAdmin(host, admin)).GetRawText());
        Assert.Equal(0, Auditorias(logs));
    }

    [Fact]
    public async Task Only_an_administrator_changes_the_switch()
    {
        await using var host = await CuadrillasHost.StartAsync();
        var (admin, _) = await host.Incidentes.ConRoles(RolesAlerta.Administrador);
        var (validador, _) = await host.Incidentes.ConRoles(RolesAlerta.Validador);
        var (cuadrilla, _) = await host.Cuadrilla();
        var (ciudadano, _) = await host.Incidentes.Ciudadano();
        var antes = (await CatalogoAdmin(host, admin)).GetRawText();

        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Host.Send(HttpMethod.Put, Catalogo + "/6", null, new { generaOrdenCuadrilla = true })).StatusCode);
        foreach (var token in new[] { validador, cuadrilla, ciudadano })
            Assert.Equal(HttpStatusCode.Forbidden, (await host.Host.Send(HttpMethod.Put, Catalogo + "/6", token, new { generaOrdenCuadrilla = true })).StatusCode);
        var ausente = await host.Host.Send(HttpMethod.Put, Catalogo + "/99", admin, new { generaOrdenCuadrilla = true });
        Assert.Equal(HttpStatusCode.NotFound, ausente.StatusCode);
        Assert.Equal(antes, (await CatalogoAdmin(host, admin)).GetRawText());
    }
}
