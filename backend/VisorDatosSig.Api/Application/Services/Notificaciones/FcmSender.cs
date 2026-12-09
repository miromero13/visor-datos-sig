using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace VisorDatosSig.Api;

/// <summary>A push message. <see cref="Datos"/> values are strings (FCM data payload).</summary>
public sealed record MensajePush(string Titulo, string Cuerpo, IReadOnlyDictionary<string, string> Datos, bool Urgente = false);

public enum EstadoEnvioPush
{
    Enviado,
    /// <summary>FCM answered UNREGISTERED: the token no longer exists and its device must be deactivated.</summary>
    TokenInvalido,
    Fallido,
    /// <summary>FCM is not configured: nothing was sent (logged no-op).</summary>
    NoConfigurado
}

/// <summary>Sends push messages (FCM HTTP v1 in production).</summary>
public interface IPushSender
{
    bool Configurado { get; }

    /// <summary>One result per token, in the same order. Never throws for a delivery problem.</summary>
    Task<IReadOnlyList<EstadoEnvioPush>> EnviarAsync(IReadOnlyList<string> tokens, MensajePush mensaje, CancellationToken cancellationToken);
}

/// <summary>
/// FCM HTTP v1 configuration. Environment names: <c>Fcm__CredentialsFile</c> (path of the service-account JSON file,
/// mounted as a secret file; never its content in configuration), <c>Fcm__ProjectId</c>, and optional
/// <c>Fcm__TimeoutSegundos</c> (10, per request), <c>Fcm__Reintentos</c> (2), <c>Fcm__MaxParalelo</c> (10),
/// <c>Fcm__TamanoLote</c> (500) and <c>Fcm__RetrasoBaseMilisegundos</c> (1000, exponential backoff).
/// </summary>
public sealed class FcmOptions
{
    public string? CredentialsFile { get; init; }
    public string? ProjectId { get; init; }
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(10);
    public int Reintentos { get; init; } = 2;
    public int MaxParalelo { get; init; } = 10;
    public int TamanoLote { get; init; } = 500;
    public TimeSpan RetrasoBase { get; init; } = TimeSpan.FromSeconds(1);

    public bool Configurado => !string.IsNullOrWhiteSpace(CredentialsFile) && !string.IsNullOrWhiteSpace(ProjectId);

    public static FcmOptions From(IConfiguration configuration) => new()
    {
        CredentialsFile = string.IsNullOrWhiteSpace(configuration["Fcm:CredentialsFile"]) ? null : configuration["Fcm:CredentialsFile"]!.Trim(),
        ProjectId = string.IsNullOrWhiteSpace(configuration["Fcm:ProjectId"]) ? null : configuration["Fcm:ProjectId"]!.Trim(),
        Timeout = TimeSpan.FromSeconds(NotificacionOptions.Entero(configuration, "Fcm:TimeoutSegundos", 10, 1, 120)),
        Reintentos = NotificacionOptions.Entero(configuration, "Fcm:Reintentos", 2, 0, 10),
        MaxParalelo = NotificacionOptions.Entero(configuration, "Fcm:MaxParalelo", 10, 1, 100),
        TamanoLote = NotificacionOptions.Entero(configuration, "Fcm:TamanoLote", 500, 1, 10_000),
        RetrasoBase = TimeSpan.FromMilliseconds(NotificacionOptions.Entero(configuration, "Fcm:RetrasoBaseMilisegundos", 1000, 1, 60_000))
    };
}

/// <summary>
/// FCM HTTP v1 (<c>POST https://fcm.googleapis.com/v1/projects/{ProjectId}/messages:send</c>), one request per token
/// (v1 has no multicast). OAuth 2.0 access token from the service-account file: an RS256 JWT assertion with scope
/// <c>firebase.messaging</c> exchanged at its <c>token_uri</c>, cached until 5 minutes before it expires. Tokens go in
/// batches of <see cref="FcmOptions.TamanoLote"/> with at most <see cref="FcmOptions.MaxParalelo"/> requests at once;
/// each request has <see cref="FcmOptions.Timeout"/>; 429, 5xx, timeouts and network errors are retried
/// <see cref="FcmOptions.Reintentos"/> times with exponential backoff (or <c>Retry-After</c>, at most 30 s); a 401 renews
/// the access token. UNREGISTERED becomes <see cref="EstadoEnvioPush.TokenInvalido"/>. Without configuration it is a
/// logged no-op. Never logs tokens, the credential or message content.
/// </summary>
public sealed class FcmHttpV1Sender(FcmOptions options, HttpClient http, TimeProvider time, ILogger<FcmHttpV1Sender> logger) : IPushSender
{
    public const string Scope = "https://www.googleapis.com/auth/firebase.messaging";
    private static readonly TimeSpan MaxRetryAfter = TimeSpan.FromSeconds(30);
    private readonly SemaphoreSlim tokenLock = new(1, 1);
    private (string Token, DateTimeOffset RenovarEn)? accessToken;
    private int avisoSinConfiguracion;

    public bool Configurado => options.Configurado;

    public async Task<IReadOnlyList<EstadoEnvioPush>> EnviarAsync(IReadOnlyList<string> tokens, MensajePush mensaje, CancellationToken cancellationToken)
    {
        if (tokens.Count == 0) return [];
        if (!options.Configurado)
        {
            if (Interlocked.Exchange(ref avisoSinConfiguracion, 1) == 0)
                logger.LogWarning("Notificaciones: FCM no está configurado (Fcm__CredentialsFile, Fcm__ProjectId); los avisos push se registran sin enviarse.");
            return tokens.Select(_ => EstadoEnvioPush.NoConfigurado).ToArray();
        }
        try
        {
            await AccessTokenAsync(null, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogError("Notificaciones: no se pudo obtener el token de acceso de FCM ({Tipo}); no se envía nada.", exception.GetType().Name);
            return tokens.Select(_ => EstadoEnvioPush.Fallido).ToArray();
        }

        var resultados = new EstadoEnvioPush[tokens.Count];
        using var paralelo = new SemaphoreSlim(options.MaxParalelo);
        for (var inicio = 0; inicio < tokens.Count; inicio += options.TamanoLote)
        {
            var fin = Math.Min(tokens.Count, inicio + options.TamanoLote);
            var tareas = new List<Task>();
            for (var i = inicio; i < fin; i++)
            {
                var indice = i;
                await paralelo.WaitAsync(cancellationToken);
                tareas.Add(Task.Run(async () =>
                {
                    try { resultados[indice] = await EnviarUnoAsync(tokens[indice], mensaje, cancellationToken); }
                    finally { paralelo.Release(); }
                }, CancellationToken.None));
            }
            await Task.WhenAll(tareas);
        }
        var invalidos = resultados.Count(r => r == EstadoEnvioPush.TokenInvalido);
        var fallidos = resultados.Count(r => r == EstadoEnvioPush.Fallido);
        logger.LogInformation("Notificaciones: FCM {Total} envíos, {Invalidos} tokens dados de baja, {Fallidos} fallidos.", tokens.Count, invalidos, fallidos);
        return resultados;
    }

    private async Task<EstadoEnvioPush> EnviarUnoAsync(string token, MensajePush mensaje, CancellationToken cancellationToken)
    {
        var url = $"https://fcm.googleapis.com/v1/projects/{Uri.EscapeDataString(options.ProjectId!)}/messages:send";
        var cuerpo = JsonSerializer.Serialize(new
        {
            message = new
            {
                token,
                notification = new { title = mensaje.Titulo, body = mensaje.Cuerpo },
                data = mensaje.Datos,
                android = new { priority = mensaje.Urgente ? "HIGH" : "NORMAL" }
            }
        });
        string? rechazado = null;
        for (var intento = 0; ; intento++)
        {
            TimeSpan? esperar = null;
            var reintentable = false;
            try
            {
                var bearer = await AccessTokenAsync(rechazado, cancellationToken);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(options.Timeout);
                using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(cuerpo, Encoding.UTF8, "application/json") };
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
                using var response = await http.SendAsync(request, timeout.Token);
                if (response.IsSuccessStatusCode) return EstadoEnvioPush.Enviado;
                var texto = await response.Content.ReadAsStringAsync(timeout.Token);
                if (EsNoRegistrado(response.StatusCode, texto)) return EstadoEnvioPush.TokenInvalido;
                var status = (int)response.StatusCode;
                if (status == 401)
                {
                    rechazado = bearer;
                    reintentable = true;
                }
                else if (status == 429 || status >= 500)
                {
                    reintentable = true;
                    if (response.Headers.RetryAfter?.Delta is { } delta) esperar = delta < MaxRetryAfter ? delta : MaxRetryAfter;
                }
                if (!reintentable) logger.LogWarning("Notificaciones: FCM rechazó un mensaje con {Status}.", status);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                reintentable = true; // per-request timeout
            }
            catch (HttpRequestException)
            {
                reintentable = true;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError("Notificaciones: falló un envío a FCM ({Tipo}).", exception.GetType().Name);
                return EstadoEnvioPush.Fallido;
            }
            if (!reintentable) return EstadoEnvioPush.Fallido;
            if (intento >= options.Reintentos)
            {
                logger.LogWarning("Notificaciones: FCM no respondió después de {Intentos} intentos.", intento + 1);
                return EstadoEnvioPush.Fallido;
            }
            await Task.Delay(esperar ?? options.RetrasoBase * Math.Pow(2, intento), cancellationToken);
        }
    }

    /// <summary>UNREGISTERED (FCM v1 error detail) or 404 for the token: the app was uninstalled or the token rotated.</summary>
    private static bool EsNoRegistrado(HttpStatusCode status, string texto)
    {
        try
        {
            using var doc = JsonDocument.Parse(texto);
            if (doc.RootElement.TryGetProperty("error", out var error) && error.TryGetProperty("details", out var details) && details.ValueKind == JsonValueKind.Array)
                foreach (var detail in details.EnumerateArray())
                    if (detail.TryGetProperty("errorCode", out var code) && code.GetString() == "UNREGISTERED") return true;
        }
        catch (JsonException) { }
        return status == HttpStatusCode.NotFound;
    }

    /// <param name="invalido">A token FCM rejected with 401: renewed even if not expired yet.</param>
    private async Task<string> AccessTokenAsync(string? invalido, CancellationToken cancellationToken)
    {
        if (accessToken is { } a && a.Token != invalido && time.GetUtcNow() < a.RenovarEn) return a.Token;
        await tokenLock.WaitAsync(cancellationToken);
        try
        {
            if (accessToken is { } b && b.Token != invalido && time.GetUtcNow() < b.RenovarEn) return b.Token;
            var credencial = CuentaDeServicio.Leer(options.CredentialsFile!);
            var ahora = time.GetUtcNow();
            var assertion = credencial.Assertion(Scope, ahora);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(options.Timeout);
            using var response = await http.PostAsync(credencial.TokenUri, new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer",
                ["assertion"] = assertion
            }), timeout.Token);
            if (!response.IsSuccessStatusCode) throw new HttpRequestException($"OAuth token endpoint answered {(int)response.StatusCode}.");
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token));
            var token = doc.RootElement.GetProperty("access_token").GetString() ?? throw new InvalidDataException("access_token missing.");
            var segundos = doc.RootElement.TryGetProperty("expires_in", out var e) && e.TryGetInt32(out var s) ? s : 3600;
            accessToken = (token, ahora.AddSeconds(Math.Max(60, segundos - 300)));
            return token;
        }
        finally
        {
            tokenLock.Release();
        }
    }

    /// <summary>The fields of a Google service-account JSON file the sender needs. The key never leaves this object.</summary>
    private sealed class CuentaDeServicio
    {
        public required string ClientEmail { get; init; }
        public required string PrivateKeyPem { get; init; }
        public required string TokenUri { get; init; }

        public static CuentaDeServicio Leer(string path)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var root = doc.RootElement;
            string Campo(string nombre) => root.TryGetProperty(nombre, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString())
                ? v.GetString()!
                : throw new InvalidDataException($"The service-account file has no {nombre}.");
            var tokenUri = root.TryGetProperty("token_uri", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString()! : "https://oauth2.googleapis.com/token";
            if (!Uri.TryCreate(tokenUri, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) throw new InvalidDataException("token_uri must be https.");
            return new CuentaDeServicio { ClientEmail = Campo("client_email"), PrivateKeyPem = Campo("private_key"), TokenUri = tokenUri };
        }

        public string Assertion(string scope, DateTimeOffset ahora)
        {
            static string B64(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            var header = B64(JsonSerializer.SerializeToUtf8Bytes(new { alg = "RS256", typ = "JWT" }));
            var iat = ahora.ToUnixTimeSeconds();
            var claims = B64(JsonSerializer.SerializeToUtf8Bytes(new { iss = ClientEmail, scope, aud = TokenUri, iat, exp = iat + 3600 }));
            using var rsa = RSA.Create();
            rsa.ImportFromPem(PrivateKeyPem);
            var firma = rsa.SignData(Encoding.ASCII.GetBytes(header + "." + claims), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            return header + "." + claims + "." + B64(firma);
        }
    }
}
