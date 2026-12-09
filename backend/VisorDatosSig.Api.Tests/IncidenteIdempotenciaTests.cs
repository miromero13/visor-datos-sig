using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// <c>Idempotency-Key</c> on <c>POST /api/incidentes</c> (T12c): the Android app retries a queued report with the same
/// key; a retry of the same account and payload returns the original incident and creates nothing new.
/// </summary>
public sealed class IncidenteIdempotenciaTests
{
    private const int Bache = 6;
    private static readonly (double Lat, double Lon) Punto = (-17.7801, -63.179);
    private const string OtroReporte = "Esta clave de idempotencia ya se usó con otro reporte. Generá una clave nueva para un reporte nuevo.";
    private const string ClaveInvalida = "Idempotency-Key debe tener de 1 a 100 caracteres visibles, sin espacios.";

    private static Task<HttpResponseMessage> Reportar(IncidentesHost host, string bearer, string? clave, (double Lat, double Lon)? punto = null, string? descripcion = "Pozo grande", byte[]? foto = null, int idTipo = Bache)
    {
        var p = punto ?? Punto;
        var form = new MultipartFormDataContent
        {
            { new StringContent(idTipo.ToString(CultureInfo.InvariantCulture)), "idTipo" },
            { new StringContent(p.Lat.ToString(CultureInfo.InvariantCulture)), "lat" },
            { new StringContent(p.Lon.ToString(CultureInfo.InvariantCulture)), "lon" }
        };
        if (descripcion is not null) form.Add(new StringContent(descripcion), "descripcion");
        if (foto is not null) form.Add(new ByteArrayContent(foto) { Headers = { ContentType = new MediaTypeHeaderValue("image/jpeg") } }, "foto", "foto.jpg");
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/incidentes") { Content = form };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        if (clave is not null) request.Headers.TryAddWithoutValidation("Idempotency-Key", clave);
        return host.Host.Client.SendAsync(request);
    }

    private static async Task<JsonElement> Data(HttpResponseMessage response) => await IncidentesHost.Data(response);

    private static string Replayed(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Idempotent-Replayed", out var values) ? string.Join(",", values) : "";

    [Fact]
    public async Task A_retry_with_the_same_key_returns_the_original_incident_and_creates_nothing()
    {
        var logs = new CapturedLogs();
        await using var host = await IncidentesHost.StartAsync(grafo: null);
        host.Host.App.Services.GetRequiredService<Microsoft.Extensions.Logging.ILoggerFactory>().AddProvider(logs);
        var (ana, _) = await host.Ciudadano();
        var clave = Guid.NewGuid().ToString();

        var primero = await Reportar(host, ana, clave, foto: TestImages.Jpeg());
        host.Reloj.Now = host.Reloj.Now.AddMinutes(10);
        var repetido = await Reportar(host, ana, clave, foto: TestImages.Jpeg());

        Assert.Equal(HttpStatusCode.Created, primero.StatusCode);
        Assert.Equal(HttpStatusCode.OK, repetido.StatusCode);
        Assert.Equal(("", "true"), (Replayed(primero), Replayed(repetido)));
        var (a, b) = (await Data(primero), await Data(repetido));
        Assert.Equal(a.EnumerateObject().Select(p => p.Name), b.EnumerateObject().Select(p => p.Name));
        foreach (var propiedad in a.EnumerateObject()) Assert.Equal(propiedad.Value.GetRawText(), b.GetProperty(propiedad.Name).GetRawText());
        Assert.Single(host.Incidentes.Filas);
        Assert.Single(Directory.GetFiles(host.FotosPath)); // the retry's photo is not kept
        Assert.Single(logs.Messages, m => m.Contains("AlertaIncidenteReportado", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_retry_after_the_incident_changed_returns_its_current_state()
    {
        await using var host = await IncidentesHost.StartAsync(grafo: null);
        var (ana, _) = await host.Ciudadano();
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var clave = Guid.NewGuid().ToString();
        var id = (await Data(await Reportar(host, ana, clave))).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await host.Accion(validador, id, "validar")).StatusCode);

        var repetido = await Reportar(host, ana, clave);

        Assert.Equal(HttpStatusCode.OK, repetido.StatusCode);
        var data = await Data(repetido);
        Assert.Equal((id, "Validado"), (data.GetProperty("id").GetGuid(), data.GetProperty("estado").GetString()));
        Assert.Single(host.Incidentes.Filas);
    }

    [Theory]
    [InlineData(-17.7802, -63.179, "Pozo grande", Bache)]
    [InlineData(-17.7801, -63.179, "Otro texto", Bache)]
    [InlineData(-17.7801, -63.179, null, Bache)]
    [InlineData(-17.7801, -63.179, "Pozo grande", 9)]
    public async Task The_same_key_with_another_payload_is_422_and_creates_nothing(double lat, double lon, string? descripcion, int idTipo)
    {
        await using var host = await IncidentesHost.StartAsync(grafo: null);
        var (ana, _) = await host.Ciudadano();
        var clave = Guid.NewGuid().ToString();
        var original = await Data(await Reportar(host, ana, clave));

        var otro = await Reportar(host, ana, clave, (lat, lon), descripcion, idTipo: idTipo);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, otro.StatusCode);
        Assert.Equal(OtroReporte, await AlertaHost.Detail(otro));
        Assert.Equal(original.GetProperty("id").GetGuid(), Assert.Single(host.Incidentes.Filas).Key);
    }

    [Fact]
    public async Task Another_photo_with_the_same_key_is_another_payload()
    {
        await using var host = await IncidentesHost.StartAsync(grafo: null);
        var (ana, _) = await host.Ciudadano();
        var clave = Guid.NewGuid().ToString();
        Assert.Equal(HttpStatusCode.Created, (await Reportar(host, ana, clave, foto: TestImages.Jpeg())).StatusCode);

        var otraFoto = await Reportar(host, ana, clave, foto: TestImages.Jpeg(orientation: 3));
        var sinFoto = await Reportar(host, ana, clave);

        Assert.Equal((HttpStatusCode.UnprocessableEntity, HttpStatusCode.UnprocessableEntity), (otraFoto.StatusCode, sinFoto.StatusCode));
        Assert.Single(host.Incidentes.Filas);
        Assert.Single(Directory.GetFiles(host.FotosPath));
    }

    [Fact]
    public async Task The_same_key_from_another_account_is_independent()
    {
        await using var host = await IncidentesHost.StartAsync(grafo: null);
        var (ana, idAna) = await host.Ciudadano();
        var (bob, idBob) = await host.Ciudadano();
        var clave = Guid.NewGuid().ToString();

        var deAna = await Reportar(host, ana, clave);
        var deBob = await Reportar(host, bob, clave, descripcion: "Otro texto");

        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.Created), (deAna.StatusCode, deBob.StatusCode));
        Assert.Equal(new[] { idAna, idBob }.Order(), host.Incidentes.Filas.Values.Select(i => i.IdCuentaReportante!.Value).Order());
    }

    [Fact]
    public async Task Without_a_key_every_report_creates_an_incident_as_before()
    {
        await using var host = await IncidentesHost.StartAsync(grafo: null);
        var (ana, _) = await host.Ciudadano();

        var uno = await Reportar(host, ana, null);
        var dos = await Reportar(host, ana, null);

        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.Created), (uno.StatusCode, dos.StatusCode));
        Assert.Equal("/api/incidentes/mios", uno.Headers.Location?.OriginalString);
        Assert.Equal(2, host.Incidentes.Filas.Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("con espacio")]
    [InlineData("con\ttab")]
    public async Task An_invalid_key_is_rejected_and_creates_nothing(string clave)
    {
        await using var host = await IncidentesHost.StartAsync(grafo: null);
        var (ana, _) = await host.Ciudadano();

        var response = await Reportar(host, ana, clave);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ClaveInvalida, await AlertaHost.Detail(response));
        Assert.Empty(host.Incidentes.Filas);
    }

    [Fact]
    public async Task A_key_longer_than_100_characters_is_rejected_and_100_are_accepted()
    {
        await using var host = await IncidentesHost.StartAsync(grafo: null);
        var (ana, _) = await host.Ciudadano();

        var larga = await Reportar(host, ana, new string('a', 101));
        var justa = await Reportar(host, ana, new string('a', 100));

        Assert.Equal(HttpStatusCode.BadRequest, larga.StatusCode);
        Assert.Equal(ClaveInvalida, await AlertaHost.Detail(larga));
        Assert.Equal(HttpStatusCode.Created, justa.StatusCode);
    }

    [Fact]
    public async Task Keys_are_kept_for_the_configured_days_at_least_seven()
    {
        await using var host = await IncidentesHost.StartAsync(grafo: null);
        var (ana, _) = await host.Ciudadano();
        var clave = Guid.NewGuid().ToString();
        var inicio = host.Reloj.Now;
        var original = (await Data(await Reportar(host, ana, clave))).GetProperty("id").GetGuid();

        host.Reloj.Now = inicio.AddDays(7).AddSeconds(-1);
        var dentro = await Reportar(host, ana, clave);
        host.Reloj.Now = inicio.AddDays(7).AddSeconds(1);
        var vencida = await Reportar(host, ana, clave, descripcion: "Otro reporte, otra semana");

        Assert.Equal((HttpStatusCode.OK, original), (dentro.StatusCode, (await Data(dentro)).GetProperty("id").GetGuid()));
        Assert.Equal(HttpStatusCode.Created, vencida.StatusCode);
        Assert.Equal(2, host.Incidentes.Filas.Count);
        Assert.Equal(7, IncidenteOptions.From(Config("Incidentes:IdempotenciaDias", "3")).IdempotenciaDias);
        Assert.Equal(30, IncidenteOptions.From(Config("Incidentes:IdempotenciaDias", "30")).IdempotenciaDias);
        Assert.Equal(7, IncidenteOptions.From(Config("Incidentes:IdempotenciaDias", null)).IdempotenciaDias);
    }

    private static IConfiguration Config(string key, string? value) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [key] = value }).Build();

    [Fact]
    public async Task Simultaneous_requests_with_the_same_key_create_one_incident()
    {
        await using var host = await IncidentesHost.StartAsync(grafo: null);
        // One session per request (the same account signed in 8 times): concurrent requests on one session race on its
        // activity timestamp, which is not what this test is about.
        var sesiones = new List<string>();
        for (var i = 0; i < 8; i++) sesiones.Add((await host.Host.SignInAsync("sub-simultaneo", "simultaneo@example.com", "Ana")).AccessToken);
        var clave = Guid.NewGuid().ToString();

        var respuestas = await Task.WhenAll(sesiones.Select(sesion => Reportar(host, sesion, clave, foto: TestImages.Jpeg())));

        Assert.Equal([HttpStatusCode.Created, .. Enumerable.Repeat(HttpStatusCode.OK, 7)], respuestas.Select(r => r.StatusCode).OrderBy(c => c == HttpStatusCode.Created ? 0 : 1));
        var ids = await Task.WhenAll(respuestas.Select(async r => (await Data(r)).GetProperty("id").GetGuid()));
        Assert.Single(ids.Distinct());
        Assert.Single(host.Incidentes.Filas);
        Assert.Single(host.Incidentes.Claves);
        Assert.Single(Directory.GetFiles(host.FotosPath));
    }
}
