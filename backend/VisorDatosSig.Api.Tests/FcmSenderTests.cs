using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// Stand-in for Google OAuth and FCM HTTP v1: answers the token exchange and <c>messages:send</c>. Nothing leaves the process.
/// </summary>
internal sealed class FakeFcm : HttpMessageHandler
{
    public const string TokenUri = "https://oauth2.googleapis.com/token";
    public ConcurrentQueue<(string Url, string? Authorization, JsonElement Body)> Requests { get; } = new();
    public ConcurrentQueue<string> Assertions { get; } = new();
    public ConcurrentDictionary<string, int> Intentos { get; } = new();
    /// <summary>Answer for a message: (token, attempt starting at 1) → status and JSON body.</summary>
    public Func<string, int, (HttpStatusCode Status, string Body)> Respuesta { get; set; } = (_, _) => (HttpStatusCode.OK, "{\"name\":\"projects/p/messages/1\"}");
    public TimeSpan Demora { get; set; }
    public int AccessTokens;
    private int enCurso;
    public int MaxEnCurso;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var url = request.RequestUri!.ToString();
        var text = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        if (url == TokenUri)
        {
            var form = text.Split('&').Select(p => p.Split('=', 2)).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
            Assert.Equal("urn:ietf:params:oauth:grant-type:jwt-bearer", form["grant_type"]);
            Assertions.Enqueue(form["assertion"]);
            var n = Interlocked.Increment(ref AccessTokens);
            return Json(HttpStatusCode.OK, $"{{\"access_token\":\"ya29.prueba-{n}\",\"expires_in\":3600,\"token_type\":\"Bearer\"}}");
        }
        var actual = Interlocked.Increment(ref enCurso);
        lock (this) MaxEnCurso = Math.Max(MaxEnCurso, actual);
        try
        {
            using var doc = JsonDocument.Parse(text);
            Requests.Enqueue((url, request.Headers.Authorization?.ToString(), doc.RootElement.Clone()));
            var token = doc.RootElement.GetProperty("message").GetProperty("token").GetString()!;
            var intento = Intentos.AddOrUpdate(token, 1, (_, v) => v + 1);
            if (Demora > TimeSpan.Zero) await Task.Delay(Demora, cancellationToken);
            var (status, body) = Respuesta(token, intento);
            return Json(status, body);
        }
        finally
        {
            Interlocked.Decrement(ref enCurso);
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    public static string Unregistered => """
        {"error":{"code":404,"message":"Requested entity was not found.","status":"NOT_FOUND",
         "details":[{"@type":"type.googleapis.com/google.firebase.fcm.v1.FcmError","errorCode":"UNREGISTERED"}]}}
        """;
}

/// <summary>FCM HTTP v1 sender (Etapa 8): configuration, OAuth with a service-account file, batches, timeout, retries, UNREGISTERED.</summary>
public sealed class FcmSenderTests : IDisposable
{
    private const string ClientEmail = "alerta-push@proyecto-prueba.iam.gserviceaccount.com";
    private readonly RSA key = RSA.Create(2048);
    private readonly string directory = Directory.CreateTempSubdirectory("alerta-fcm-").FullName;
    private readonly FakeFcm fcm = new();
    private readonly ManualTime time = new(DateTimeOffset.FromUnixTimeSeconds(1_800_000_000));
    private static readonly MensajePush Mensaje = new("Título", "Cuerpo", new Dictionary<string, string> { ["tipo"] = "IncidenteCerca", ["idIncidente"] = "abc" });

    public void Dispose()
    {
        key.Dispose();
        try { Directory.Delete(directory, recursive: true); } catch (IOException) { }
    }

    /// <summary>A service-account file with a key generated for this test (never a real credential).</summary>
    private string CredentialFile()
    {
        var path = Path.Combine(directory, "service-account.json");
        File.WriteAllText(path, JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["type"] = "service_account",
            ["project_id"] = "proyecto-prueba",
            ["private_key_id"] = "kid-prueba",
            ["private_key"] = key.ExportPkcs8PrivateKeyPem(),
            ["client_email"] = ClientEmail,
            ["token_uri"] = FakeFcm.TokenUri
        }));
        return path;
    }

    private FcmHttpV1Sender Sender(Func<FcmOptions, FcmOptions>? ajustar = null)
    {
        var options = new FcmOptions { CredentialsFile = CredentialFile(), ProjectId = "proyecto-prueba", RetrasoBase = TimeSpan.FromMilliseconds(1) };
        return new FcmHttpV1Sender(ajustar?.Invoke(options) ?? options, new HttpClient(fcm), time, NullLogger<FcmHttpV1Sender>.Instance);
    }

    [Fact]
    public void Options_come_from_the_documented_configuration_names()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Fcm:CredentialsFile"] = " /run/secrets/fcm.json ",
            ["Fcm:ProjectId"] = "alerta-crucena",
            ["Fcm:TimeoutSegundos"] = "5",
            ["Fcm:Reintentos"] = "3",
            ["Fcm:MaxParalelo"] = "4",
            ["Fcm:TamanoLote"] = "50",
            ["Fcm:RetrasoBaseMilisegundos"] = "250"
        }).Build();

        var options = FcmOptions.From(configuration);

        Assert.Equal(("/run/secrets/fcm.json", "alerta-crucena", TimeSpan.FromSeconds(5), 3, 4, 50, TimeSpan.FromMilliseconds(250), true),
            (options.CredentialsFile, options.ProjectId, options.Timeout, options.Reintentos, options.MaxParalelo, options.TamanoLote, options.RetrasoBase, options.Configurado));
        var defaults = FcmOptions.From(new ConfigurationBuilder().Build());
        Assert.Equal((null, null, TimeSpan.FromSeconds(10), 2, 10, 500, TimeSpan.FromSeconds(1), false),
            (defaults.CredentialsFile, defaults.ProjectId, defaults.Timeout, defaults.Reintentos, defaults.MaxParalelo, defaults.TamanoLote, defaults.RetrasoBase, defaults.Configurado));
    }

    [Fact]
    public async Task Without_configuration_nothing_is_sent_and_every_token_is_NoConfigurado()
    {
        var sender = new FcmHttpV1Sender(new FcmOptions { ProjectId = "solo-proyecto" }, new HttpClient(fcm), time, NullLogger<FcmHttpV1Sender>.Instance);

        var resultados = await sender.EnviarAsync(["a", "b"], Mensaje, CancellationToken.None);

        Assert.False(sender.Configurado);
        Assert.Equal([EstadoEnvioPush.NoConfigurado, EstadoEnvioPush.NoConfigurado], resultados);
        Assert.Empty(fcm.Requests);
        Assert.Equal(0, fcm.AccessTokens);
    }

    [Fact]
    public async Task A_message_goes_to_FCM_HTTP_v1_with_an_OAuth_token_signed_by_the_service_account_and_the_token_is_reused()
    {
        var sender = Sender();

        var primero = await sender.EnviarAsync(["token-1"], Mensaje with { Urgente = true }, CancellationToken.None);
        var segundo = await sender.EnviarAsync(["token-2"], Mensaje, CancellationToken.None);

        Assert.Equal([EstadoEnvioPush.Enviado], primero);
        Assert.Equal([EstadoEnvioPush.Enviado], segundo);
        Assert.Equal(1, fcm.AccessTokens);
        var assertion = Assert.Single(fcm.Assertions).Split('.');
        var header = JsonDocument.Parse(Base64UrlEncoder.Decode(assertion[0])).RootElement;
        Assert.Equal(("RS256", "JWT"), (header.GetProperty("alg").GetString(), header.GetProperty("typ").GetString()));
        var claims = JsonDocument.Parse(Base64UrlEncoder.Decode(assertion[1])).RootElement;
        Assert.Equal((ClientEmail, "https://www.googleapis.com/auth/firebase.messaging", FakeFcm.TokenUri, 1_800_000_000L, 1_800_003_600L),
            (claims.GetProperty("iss").GetString(), claims.GetProperty("scope").GetString(), claims.GetProperty("aud").GetString(), claims.GetProperty("iat").GetInt64(), claims.GetProperty("exp").GetInt64()));
        Assert.True(key.VerifyData(Encoding.ASCII.GetBytes(assertion[0] + "." + assertion[1]), Base64UrlEncoder.DecodeBytes(assertion[2]), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));

        var requests = fcm.Requests.ToArray();
        Assert.Equal(2, requests.Length);
        Assert.All(requests, r => Assert.Equal(("https://fcm.googleapis.com/v1/projects/proyecto-prueba/messages:send", "Bearer ya29.prueba-1"), (r.Url, r.Authorization)));
        var message = requests[0].Body.GetProperty("message");
        Assert.Equal("token-1", message.GetProperty("token").GetString());
        Assert.Equal(("Título", "Cuerpo"), (message.GetProperty("notification").GetProperty("title").GetString(), message.GetProperty("notification").GetProperty("body").GetString()));
        Assert.Equal(("IncidenteCerca", "abc"), (message.GetProperty("data").GetProperty("tipo").GetString(), message.GetProperty("data").GetProperty("idIncidente").GetString()));
        Assert.Equal("HIGH", message.GetProperty("android").GetProperty("priority").GetString());
        Assert.Equal("NORMAL", requests[1].Body.GetProperty("message").GetProperty("android").GetProperty("priority").GetString());
    }

    [Fact]
    public async Task The_OAuth_token_is_renewed_when_it_expires()
    {
        var sender = Sender();
        await sender.EnviarAsync(["token-1"], Mensaje, CancellationToken.None);
        time.Now = time.Now.AddMinutes(56); // inside the last 5 minutes of the hour

        await sender.EnviarAsync(["token-2"], Mensaje, CancellationToken.None);

        Assert.Equal(2, fcm.AccessTokens);
        Assert.Equal("Bearer ya29.prueba-2", fcm.Requests.Last().Authorization);
    }

    [Fact]
    public async Task A_transient_error_is_retried_and_then_succeeds()
    {
        fcm.Respuesta = (_, intento) => intento == 1 ? (HttpStatusCode.ServiceUnavailable, "{}") : (HttpStatusCode.OK, "{}");

        var resultados = await Sender().EnviarAsync(["token-1"], Mensaje, CancellationToken.None);

        Assert.Equal([EstadoEnvioPush.Enviado], resultados);
        Assert.Equal(2, fcm.Intentos["token-1"]);
    }

    [Fact]
    public async Task Retries_stop_at_the_configured_count()
    {
        fcm.Respuesta = (_, _) => (HttpStatusCode.TooManyRequests, "{}");

        var resultados = await Sender(o => new FcmOptions { CredentialsFile = o.CredentialsFile, ProjectId = o.ProjectId, RetrasoBase = o.RetrasoBase, Reintentos = 2 })
            .EnviarAsync(["token-1"], Mensaje, CancellationToken.None);

        Assert.Equal([EstadoEnvioPush.Fallido], resultados);
        Assert.Equal(3, fcm.Intentos["token-1"]);
    }

    [Fact]
    public async Task An_unregistered_token_is_reported_without_retrying()
    {
        fcm.Respuesta = (token, _) => token == "viejo" ? (HttpStatusCode.NotFound, FakeFcm.Unregistered) : (HttpStatusCode.OK, "{}");

        var resultados = await Sender().EnviarAsync(["viejo", "nuevo"], Mensaje, CancellationToken.None);

        Assert.Equal([EstadoEnvioPush.TokenInvalido, EstadoEnvioPush.Enviado], resultados);
        Assert.Equal(1, fcm.Intentos["viejo"]);
    }

    [Fact]
    public async Task A_rejected_message_fails_without_retrying_and_without_invalidating_the_token()
    {
        fcm.Respuesta = (_, _) => (HttpStatusCode.BadRequest, "{\"error\":{\"code\":400,\"status\":\"INVALID_ARGUMENT\",\"details\":[{\"errorCode\":\"INVALID_ARGUMENT\"}]}}");

        var resultados = await Sender().EnviarAsync(["token-1"], Mensaje, CancellationToken.None);

        Assert.Equal([EstadoEnvioPush.Fallido], resultados);
        Assert.Equal(1, fcm.Intentos["token-1"]);
    }

    [Fact]
    public async Task A_request_that_exceeds_the_timeout_is_retried_and_then_fails()
    {
        fcm.Demora = TimeSpan.FromSeconds(5);

        var resultados = await Sender(o => new FcmOptions { CredentialsFile = o.CredentialsFile, ProjectId = o.ProjectId, RetrasoBase = o.RetrasoBase, Reintentos = 1, Timeout = TimeSpan.FromMilliseconds(100) })
            .EnviarAsync(["token-1"], Mensaje, CancellationToken.None);

        Assert.Equal([EstadoEnvioPush.Fallido], resultados);
        Assert.Equal(2, fcm.Intentos["token-1"]);
    }

    [Fact]
    public async Task A_401_from_FCM_renews_the_OAuth_token_and_retries()
    {
        fcm.Respuesta = (_, intento) => intento == 1 ? (HttpStatusCode.Unauthorized, "{}") : (HttpStatusCode.OK, "{}");

        var resultados = await Sender().EnviarAsync(["token-1"], Mensaje, CancellationToken.None);

        Assert.Equal([EstadoEnvioPush.Enviado], resultados);
        Assert.Equal(2, fcm.AccessTokens);
        Assert.Equal("Bearer ya29.prueba-2", fcm.Requests.Last().Authorization);
    }

    [Fact]
    public async Task Tokens_go_in_batches_with_bounded_parallelism_and_results_keep_the_order()
    {
        fcm.Demora = TimeSpan.FromMilliseconds(30);
        fcm.Respuesta = (token, _) => token.EndsWith('3') ? (HttpStatusCode.NotFound, FakeFcm.Unregistered) : (HttpStatusCode.OK, "{}");
        var tokens = Enumerable.Range(1, 7).Select(i => "token-" + i).ToArray();

        var resultados = await Sender(o => new FcmOptions { CredentialsFile = o.CredentialsFile, ProjectId = o.ProjectId, RetrasoBase = o.RetrasoBase, TamanoLote = 3, MaxParalelo = 2 })
            .EnviarAsync(tokens, Mensaje, CancellationToken.None);

        Assert.Equal(tokens.Select(t => t == "token-3" ? EstadoEnvioPush.TokenInvalido : EstadoEnvioPush.Enviado), resultados);
        Assert.Equal(7, fcm.Requests.Count);
        Assert.InRange(fcm.MaxEnCurso, 1, 2);
    }

    [Fact]
    public async Task A_missing_credentials_file_fails_every_token_without_calling_FCM()
    {
        var sender = new FcmHttpV1Sender(new FcmOptions { CredentialsFile = Path.Combine(directory, "no-existe.json"), ProjectId = "proyecto-prueba" }, new HttpClient(fcm), time, NullLogger<FcmHttpV1Sender>.Instance);

        var resultados = await sender.EnviarAsync(["a"], Mensaje, CancellationToken.None);

        Assert.True(sender.Configurado);
        Assert.Equal([EstadoEnvioPush.Fallido], resultados);
        Assert.Empty(fcm.Requests);
    }

    [Fact]
    public async Task An_empty_list_sends_nothing()
    {
        Assert.Empty(await Sender().EnviarAsync([], Mensaje, CancellationToken.None));
        Assert.Equal(0, fcm.AccessTokens);
    }
}
