using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// «Código de cuadrilla» (T68, Sala D10): <c>PATCH /api/admin/cuentas/{id}</c> with <c>codigoCuadrilla</c> (only
/// Administrador; omitted keeps, null clears; 1 to 8 letters, digits or hyphens stored in upper case; unique among the
/// accounts that have one) and the nullable <c>codigo</c> of <c>GET /api/cuadrillas/en-turno</c>, the hub event
/// <c>PosicionCuadrillaActualizada</c> and <c>GET /api/cuadrillas/cuentas</c>. Fixtures are test data only.
/// </summary>
public sealed class CodigoCuadrillaTests
{
    private const string Auditoria = "AlertaCodigoCuadrillaAssigned";
    private const string Invalido = "El código de cuadrilla va de 1 a 8 caracteres: letras sin tilde, números o guion (por ejemplo C-02). Mandá null para quitarlo.";
    private const string Duplicado = "Ese código de cuadrilla ya lo usa otra cuenta. Elegí otro.";
    private const string SinRol = "La cuenta no tiene el rol Cuadrilla. Asignale el rol Cuadrilla antes de cargar su código.";
    private const string NoExiste = "La cuenta no existe.";

    private static string Ruta(Guid id) => $"/api/admin/cuentas/{id}";

    private static async Task<JsonElement> Cuenta(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("cuenta");
    }

    private static string? Codigo(JsonElement cuenta) =>
        cuenta.GetProperty("codigoCuadrilla").ValueKind == JsonValueKind.Null ? null : cuenta.GetProperty("codigoCuadrilla").GetString();

    private static int Auditorias(CapturedLogs logs) => logs.Messages.Count(m => m.Contains(Auditoria, StringComparison.Ordinal));

    private static async Task<(AlertaHost Host, CapturedLogs Logs, string Admin)> Iniciar()
    {
        var host = await AlertaHost.StartAsync();
        var logs = new CapturedLogs();
        host.App.Services.GetRequiredService<Microsoft.Extensions.Logging.ILoggerFactory>().AddProvider(logs);
        var admin = host.Store.Add("Ilse", "ilse@example.com", roles: [RolesAlerta.Administrador]);
        return (host, logs, await host.SignInAs(admin));
    }

    [Fact]
    public async Task An_administrator_sets_keeps_and_clears_the_code_and_each_real_change_is_audited_once()
    {
        var (host, logs, admin) = await Iniciar();
        await using var _ = host;
        var cuadrilla = host.Store.Add("Cuadrilla Norte", "norte@example.com", roles: [RolesAlerta.Cuadrilla]);

        // Trimmed and stored in upper case.
        var puesta = await Cuenta(await host.Send(HttpMethod.Patch, Ruta(cuadrilla.Id), admin, new { codigoCuadrilla = " c-02 " }));
        Assert.Equal("C-02", Codigo(puesta));
        Assert.Equal("C-02", host.Store.Cuentas[cuadrilla.Id].CodigoCuadrilla);
        Assert.Equal(1, Auditorias(logs));
        Assert.Contains(logs.Messages, m => m.Contains(Auditoria) && m.Contains($"cuenta:{cuadrilla.Id};codigoCuadrilla:C-02"));

        // The same code again and an omitted field change nothing and are not audited.
        Assert.Equal("C-02", Codigo(await Cuenta(await host.Send(HttpMethod.Patch, Ruta(cuadrilla.Id), admin, new { codigoCuadrilla = "C-02" }))));
        Assert.Equal("C-02", Codigo(await Cuenta(await host.Send(HttpMethod.Patch, Ruta(cuadrilla.Id), admin, new { }))));
        Assert.Equal(1, Auditorias(logs));

        // Boundaries: 8 characters and 1 character.
        Assert.Equal("ABCDEFGH", Codigo(await Cuenta(await host.Send(HttpMethod.Patch, Ruta(cuadrilla.Id), admin, new { codigoCuadrilla = "abcdefgh" }))));
        Assert.Equal("7", Codigo(await Cuenta(await host.Send(HttpMethod.Patch, Ruta(cuadrilla.Id), admin, new { codigoCuadrilla = "7" }))));
        Assert.Equal(3, Auditorias(logs));

        // The admin list shows the saved code.
        var lista = await host.Send(HttpMethod.Get, "/api/admin/cuentas?rol=Cuadrilla", admin);
        var item = Assert.Single((await lista.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("items").EnumerateArray());
        Assert.Equal("7", Codigo(item));

        var limpia = await Cuenta(await host.Send(HttpMethod.Patch, Ruta(cuadrilla.Id), admin, new { codigoCuadrilla = (string?)null }));
        Assert.Null(Codigo(limpia));
        Assert.Null(host.Store.Cuentas[cuadrilla.Id].CodigoCuadrilla);
        Assert.Contains(logs.Messages, m => m.Contains(Auditoria) && m.Contains($"cuenta:{cuadrilla.Id};codigoCuadrilla:null"));
        Assert.Equal(4, Auditorias(logs));
        Assert.Null(Codigo(await Cuenta(await host.Send(HttpMethod.Patch, Ruta(cuadrilla.Id), admin, new { codigoCuadrilla = (string?)null }))));
        Assert.Equal(4, Auditorias(logs));
        // Roles are untouched by the code.
        Assert.Equal([RolesAlerta.Cuadrilla], host.Store.Cuentas[cuadrilla.Id].Roles);
    }

    public static TheoryData<object> Invalidos() => new()
    {
        new { codigoCuadrilla = "" },
        new { codigoCuadrilla = "   " },
        new { codigoCuadrilla = "ABCDEFGHI" },
        new { codigoCuadrilla = "C 02" },
        new { codigoCuadrilla = "C_02" },
        new { codigoCuadrilla = "CÑ1" },
        new { codigoCuadrilla = "Á1" },
        new { codigoCuadrilla = 12 },
        new { codigoCuadrilla = true },
    };

    [Theory]
    [MemberData(nameof(Invalidos))]
    public async Task An_invalid_code_answers_400_and_changes_nothing(object body)
    {
        var (host, logs, admin) = await Iniciar();
        await using var _ = host;
        var cuadrilla = host.Store.Add("Cuadrilla Sur", "sur@example.com", roles: [RolesAlerta.Cuadrilla]);
        await host.Store.SetCodigoCuadrillaAsync(cuadrilla.Id, "C-01", CancellationToken.None);

        var response = await host.Send(HttpMethod.Patch, Ruta(cuadrilla.Id), admin, body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(Invalido, await AlertaHost.Detail(response));
        Assert.Equal("C-01", host.Store.Cuentas[cuadrilla.Id].CodigoCuadrilla);
        Assert.Equal(0, Auditorias(logs));
    }

    [Fact]
    public async Task A_code_used_by_another_account_is_a_conflict_in_any_letter_case_until_that_account_is_deleted()
    {
        var (host, logs, admin) = await Iniciar();
        await using var _ = host;
        var ana = host.Store.Add("Ana", "ana@example.com", roles: [RolesAlerta.Cuadrilla]);
        var beto = host.Store.Add("Beto", "beto@example.com", roles: [RolesAlerta.Cuadrilla]);
        await host.Store.SetCodigoCuadrillaAsync(ana.Id, "C-02", CancellationToken.None);
        await host.Store.SetCodigoCuadrillaAsync(beto.Id, "C-03", CancellationToken.None);

        var response = await host.Send(HttpMethod.Patch, Ruta(beto.Id), admin, new { codigoCuadrilla = "c-02" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(Duplicado, await AlertaHost.Detail(response));
        Assert.Equal("C-03", host.Store.Cuentas[beto.Id].CodigoCuadrilla);
        Assert.Equal("C-02", host.Store.Cuentas[ana.Id].CodigoCuadrilla);
        Assert.Equal(0, Auditorias(logs));

        // Deleting Ana's account frees the code.
        Assert.True(await host.Store.MarcarEliminadaAsync(ana.Id, DateTimeOffset.UtcNow, CancellationToken.None));
        Assert.Null(host.Store.Cuentas[ana.Id].CodigoCuadrilla);
        Assert.Equal("C-02", Codigo(await Cuenta(await host.Send(HttpMethod.Patch, Ruta(beto.Id), admin, new { codigoCuadrilla = "c-02" }))));
    }

    [Fact]
    public async Task Only_a_crew_account_gets_a_code_but_any_account_can_have_it_cleared()
    {
        var (host, logs, admin) = await Iniciar();
        await using var _ = host;
        var validador = host.Store.Add("Val", "val@example.com", roles: [RolesAlerta.Validador]);

        var response = await host.Send(HttpMethod.Patch, Ruta(validador.Id), admin, new { codigoCuadrilla = "V-01" });
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(SinRol, await AlertaHost.Detail(response));
        Assert.Null(host.Store.Cuentas[validador.Id].CodigoCuadrilla);

        // A crew that lost the role keeps its code until an administrator clears it.
        var exCuadrilla = host.Store.Add("Ex", "ex@example.com", roles: [RolesAlerta.Cuadrilla]);
        await host.Store.SetCodigoCuadrillaAsync(exCuadrilla.Id, "C-09", CancellationToken.None);
        await host.Store.SetRolesAsync(exCuadrilla.Id, [RolesAlerta.Ciudadano], Guid.NewGuid(), DateTimeOffset.UtcNow, CancellationToken.None);
        Assert.Null(Codigo(await Cuenta(await host.Send(HttpMethod.Patch, Ruta(exCuadrilla.Id), admin, new { codigoCuadrilla = (string?)null }))));
        Assert.Equal(1, Auditorias(logs));
    }

    [Fact]
    public async Task A_missing_or_deleted_account_is_not_found()
    {
        var (host, logs, admin) = await Iniciar();
        await using var _ = host;
        var borrada = host.Store.Add("Borrada", "borrada@example.com", roles: [RolesAlerta.Cuadrilla]);
        await host.Store.MarcarEliminadaAsync(borrada.Id, DateTimeOffset.UtcNow, CancellationToken.None);

        foreach (var id in new[] { Guid.NewGuid(), borrada.Id })
        {
            var response = await host.Send(HttpMethod.Patch, Ruta(id), admin, new { codigoCuadrilla = "C-01" });
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal(NoExiste, await AlertaHost.Detail(response));
        }
        Assert.Null(host.Store.Cuentas[borrada.Id].CodigoCuadrilla);
        Assert.Equal(0, Auditorias(logs));
    }

    [Theory]
    [InlineData(RolesAlerta.Ciudadano)]
    [InlineData(RolesAlerta.Validador)]
    [InlineData(RolesAlerta.Cuadrilla)]
    public async Task Only_an_administrator_changes_a_code(string rol)
    {
        await using var host = await AlertaHost.StartAsync();
        var cuadrilla = host.Store.Add("Cuadrilla", "c@example.com", roles: [RolesAlerta.Cuadrilla]);
        var llamador = host.Store.Add("Persona", "p@example.com", roles: [rol]);

        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Send(HttpMethod.Patch, Ruta(cuadrilla.Id), null, new { codigoCuadrilla = "C-01" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Send(HttpMethod.Patch, Ruta(cuadrilla.Id), await host.SignInAs(llamador), new { codigoCuadrilla = "C-01" })).StatusCode);
        Assert.Null(host.Store.Cuentas[cuadrilla.Id].CodigoCuadrilla);
    }

    // ---- Crew lists and hub (additive «codigo») ----

    private static Dictionary<string, object?> Punto(CuadrillasHost host) => new()
    {
        ["lat"] = -17.78, ["lon"] = -63.18, ["fechaDispositivo"] = host.Reloj.Now.ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", System.Globalization.CultureInfo.InvariantCulture),
        ["ejecucionesEnCola"] = 0, ["turno"] = "activo"
    };

    [Fact]
    public async Task The_crews_on_shift_the_position_event_and_the_crew_list_carry_the_code_or_null()
    {
        await using var host = await CuadrillasHost.StartAsync(grafo: null);
        var norte = host.Host.Store.Add("Cuadrilla Norte", "norte@example.com", roles: [RolesAlerta.Cuadrilla]);
        var sur = host.Host.Store.Add("Cuadrilla Sur", "sur@example.com", roles: [RolesAlerta.Cuadrilla]);
        await host.Host.Store.SetCodigoCuadrillaAsync(norte.Id, "C-02", CancellationToken.None);
        var validador = await host.Validador();
        await using var hub = await host.Hub(validador);

        Assert.Equal(HttpStatusCode.NoContent, (await host.Host.Send(HttpMethod.Post, "/api/cuadrillas/posicion", await host.Host.SignInAs(norte), Punto(host))).StatusCode);
        var evento = await hub.EsperarAsync(EventosPosicionCuadrilla.PosicionCuadrillaActualizada);
        Assert.Equal("C-02", evento.GetProperty("codigo").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await host.Host.Send(HttpMethod.Post, "/api/cuadrillas/posicion", await host.Host.SignInAs(sur), Punto(host))).StatusCode);

        var enTurno = (await CuadrillasHost.Data(await host.Host.Send(HttpMethod.Get, "/api/cuadrillas/en-turno", validador))).GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal([("Cuadrilla Norte", "C-02"), ("Cuadrilla Sur", null)],
            enTurno.Select(i => (i.GetProperty("nombre").GetString(), i.GetProperty("codigo").ValueKind == JsonValueKind.Null ? null : i.GetProperty("codigo").GetString())).ToArray());

        var cuentas = (await CuadrillasHost.Data(await host.Host.Send(HttpMethod.Get, "/api/cuadrillas/cuentas", validador))).GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal([("Cuadrilla Norte", "C-02"), ("Cuadrilla Sur", null)],
            cuentas.Select(i => (i.GetProperty("nombre").GetString(), i.GetProperty("codigo").ValueKind == JsonValueKind.Null ? null : i.GetProperty("codigo").GetString())).ToArray());
    }
}
