using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// Stand-in for Google: serves a JWKS for <c>https://www.googleapis.com/oauth2/v3/certs</c> and mints ID tokens signed
/// with its RSA keys. Nothing leaves the process.
/// </summary>
internal sealed class FakeGoogle : HttpMessageHandler
{
    public const string AndroidClient = "android-client.apps.googleusercontent.com";
    public const string WebClient = "web-client.apps.googleusercontent.com";
    public readonly List<(string Kid, RSA Key)> Published = [("kid-1", RSA.Create(2048))];
    public int JwksRequests;
    public bool Fail;

    public RSA Key => Published[0].Key;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri?.ToString() != GoogleJwksSigningKeys.JwksUri) throw new InvalidOperationException("Unexpected request " + request.RequestUri);
        Interlocked.Increment(ref JwksRequests);
        if (Fail) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var keys = Published.Select(p =>
        {
            var parameters = p.Key.ExportParameters(false);
            return new { kty = "RSA", alg = "RS256", use = "sig", kid = p.Kid, n = Base64UrlEncoder.Encode(parameters.Modulus), e = Base64UrlEncoder.Encode(parameters.Exponent) };
        });
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new { keys }), Encoding.UTF8, "application/json") };
        response.Headers.CacheControl = new CacheControlHeaderValue { Public = true, MaxAge = TimeSpan.FromHours(6) };
        return Task.FromResult(response);
    }

    public string Token(
        string sub = "google-sub-ana",
        string email = "ana@example.com",
        string? name = "Ana Pérez",
        string audience = AndroidClient,
        string issuer = "https://accounts.google.com",
        DateTime? expires = null,
        object? emailVerified = null,
        RSA? signWith = null,
        string kid = "kid-1")
    {
        var exp = expires ?? DateTime.UtcNow.AddMinutes(30);
        var claims = new Dictionary<string, object> { ["sub"] = sub, ["email"] = email, ["email_verified"] = emailVerified ?? true };
        if (name is not null) claims["name"] = name;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            IssuedAt = exp.AddHours(-1),
            NotBefore = exp.AddHours(-1),
            Expires = exp,
            Claims = claims,
            SigningCredentials = new SigningCredentials(new RsaSecurityKey(signWith ?? Key) { KeyId = kid }, SecurityAlgorithms.RsaSha256)
        });
    }
}

/// <summary>In-memory dbo.Cuentas / dbo.CuentaRoles plus the account-owned tables, with the semantics of SqlCuentaRepository.</summary>
internal sealed class InMemoryCuentas : ICuentaRepository
{
    private readonly object sync = new();
    public Dictionary<Guid, Cuenta> Cuentas { get; } = new();
    public Dictionary<(Guid Cuenta, string Rol), (Guid? AsignadoPor, DateTimeOffset Fecha)> Asignaciones { get; } = new();
    public List<(Guid Id, Guid Cuenta)> Lugares { get; } = new();
    public List<(Guid Id, Guid Cuenta)> Dispositivos { get; } = new();
    public List<(Guid Id, Guid Cuenta)> Suscripciones { get; } = new();
    public List<(long Id, Guid? Cuenta)> Notificaciones { get; } = new();

    public Cuenta Add(string nombre, string email, string? googleSub = null, int? idUsuarioLocal = null, string estado = EstadosCuenta.Activa, params string[] roles)
    {
        lock (sync)
        {
            var asignados = roles.Length == 0 ? [RolesAlerta.Ciudadano] : roles;
            var cuenta = new Cuenta(Guid.NewGuid(), googleSub ?? "sub-" + Guid.NewGuid().ToString("N"), idUsuarioLocal, email, true, nombre, estado, DateTimeOffset.UtcNow.AddDays(-Cuentas.Count - 1), null, null, asignados);
            Cuentas[cuenta.Id] = cuenta;
            foreach (var rol in asignados) Asignaciones[(cuenta.Id, rol)] = (null, cuenta.FechaAlta);
            return cuenta;
        }
    }

    public void AddOwnedData(Guid cuenta)
    {
        lock (sync)
        {
            Lugares.Add((Guid.NewGuid(), cuenta));
            Lugares.Add((Guid.NewGuid(), cuenta));
            Dispositivos.Add((Guid.NewGuid(), cuenta));
            Suscripciones.Add((Guid.NewGuid(), cuenta));
            Notificaciones.Add((Notificaciones.Count + 1, cuenta));
        }
    }

    public Task<Cuenta> UpsertGoogleAsync(GoogleIdentity identity, DateTimeOffset now, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            var existing = Cuentas.Values.FirstOrDefault(c => c.GoogleSub == identity.Subject);
            if (existing is null)
            {
                existing = new Cuenta(Guid.NewGuid(), identity.Subject, null, identity.Email, identity.EmailVerified, identity.Name, EstadosCuenta.Activa, now, now, null, [RolesAlerta.Ciudadano]);
                Asignaciones[(existing.Id, RolesAlerta.Ciudadano)] = (null, now);
            }
            else if (existing.Estado == EstadosCuenta.Activa)
                existing = existing with { Email = identity.Email, EmailVerificado = identity.EmailVerified, Nombre = identity.Name, UltimoAcceso = now };
            Cuentas[existing.Id] = existing;
            return Task.FromResult(existing);
        }
    }

    public Task<Cuenta?> FindAsync(Guid id, CancellationToken cancellationToken)
    {
        lock (sync) return Task.FromResult(Cuentas.GetValueOrDefault(id));
    }

    public Task<Cuenta?> FindByUsuarioLocalAsync(int idUsuarioLocal, CancellationToken cancellationToken)
    {
        lock (sync) return Task.FromResult(Cuentas.Values.FirstOrDefault(c => c.IdUsuarioLocal == idUsuarioLocal));
    }

    public Task TouchAsync(Guid id, DateTimeOffset now, CancellationToken cancellationToken)
    {
        lock (sync) if (Cuentas.TryGetValue(id, out var c) && c.Estado == EstadosCuenta.Activa) Cuentas[id] = c with { UltimoAcceso = now };
        return Task.CompletedTask;
    }

    public Task<VinculoLocalResultado> VincularLocalAsync(Guid id, int idUsuarioLocal, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            if (!Cuentas.TryGetValue(id, out var cuenta) || cuenta.Estado == EstadosCuenta.Eliminada) return Task.FromResult(VinculoLocalResultado.CuentaNoEncontrada);
            if (cuenta.IdUsuarioLocal == idUsuarioLocal) return Task.FromResult(VinculoLocalResultado.Vinculada);
            if (cuenta.IdUsuarioLocal is not null) return Task.FromResult(VinculoLocalResultado.CuentaVinculadaAOtroLocal);
            if (Cuentas.Values.Any(c => c.IdUsuarioLocal == idUsuarioLocal)) return Task.FromResult(VinculoLocalResultado.LocalVinculadaAOtraCuenta);
            Cuentas[id] = cuenta with { IdUsuarioLocal = idUsuarioLocal };
            return Task.FromResult(VinculoLocalResultado.Vinculada);
        }
    }

    public Task<PaginaCuentas> ListAsync(string? buscar, int page, int pageSize, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            var query = Cuentas.Values.Where(c => c.Estado != EstadosCuenta.Eliminada);
            if (!string.IsNullOrWhiteSpace(buscar))
                query = query.Where(c => (c.Email?.Contains(buscar, StringComparison.OrdinalIgnoreCase) ?? false) || (c.Nombre?.Contains(buscar, StringComparison.OrdinalIgnoreCase) ?? false));
            var all = query.OrderByDescending(c => c.FechaAlta).ToList();
            return Task.FromResult(new PaginaCuentas(all.Skip((page - 1) * pageSize).Take(pageSize).ToList(), all.Count, page, pageSize));
        }
    }

    public Task<Cuenta?> SetRolesAsync(Guid id, IReadOnlyCollection<string> roles, Guid asignadoPor, DateTimeOffset now, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            if (!Cuentas.TryGetValue(id, out var cuenta) || cuenta.Estado == EstadosCuenta.Eliminada) return Task.FromResult<Cuenta?>(null);
            foreach (var removed in cuenta.Roles.Except(roles).ToList()) Asignaciones.Remove((id, removed));
            foreach (var added in roles.Except(cuenta.Roles)) Asignaciones[(id, added)] = (asignadoPor, now);
            var updated = cuenta with { Roles = RolesAlerta.Todos.Where(roles.Contains).ToArray() };
            Cuentas[id] = updated;
            return Task.FromResult<Cuenta?>(updated);
        }
    }

    public Task<bool> MarcarEliminadaAsync(Guid id, DateTimeOffset now, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            if (!Cuentas.TryGetValue(id, out var cuenta) || cuenta.Estado == EstadosCuenta.Eliminada) return Task.FromResult(false);
            foreach (var key in Asignaciones.Keys.Where(k => k.Cuenta == id).ToList()) Asignaciones.Remove(key);
            Cuentas[id] = cuenta with { GoogleSub = null, IdUsuarioLocal = null, Email = null, EmailVerificado = false, Nombre = null, Estado = EstadosCuenta.Eliminada, FechaEliminacion = now, Roles = [] };
            return Task.FromResult(true);
        }
    }

    /// <summary>The in-memory counterpart of SqlDatosDeCuenta.</summary>
    public sealed class DatosPropios(InMemoryCuentas store) : ICuentaDatosEliminables
    {
        public string Nombre => "lugares-dispositivos-suscripciones-notificaciones";
        public Task EliminarAsync(Guid idCuenta, DateTimeOffset now, CancellationToken cancellationToken)
        {
            lock (store.sync)
            {
                store.Suscripciones.RemoveAll(s => s.Cuenta == idCuenta);
                store.Lugares.RemoveAll(l => l.Cuenta == idCuenta);
                store.Dispositivos.RemoveAll(d => d.Cuenta == idCuenta);
                store.Notificaciones.RemoveAll(n => n.Cuenta == idCuenta);
            }
            return Task.CompletedTask;
        }
    }
}

/// <summary>Records each deletion step call; optionally fails (to prove deletion can be retried).</summary>
internal sealed class SpyDeletionStep : ICuentaDatosEliminables
{
    public ConcurrentQueue<Guid> Calls { get; } = new();
    public Exception? Throw { get; set; }
    public string Nombre => "incidentes (prueba)";
    public Task EliminarAsync(Guid idCuenta, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (Throw is not null) throw Throw;
        Calls.Enqueue(idCuenta);
        return Task.CompletedTask;
    }
}

internal sealed class FakeLocalCredentials : ILocalCredentialVerifier
{
    public Dictionary<string, (string Password, AuthUser User)> Users { get; } = new(StringComparer.Ordinal);
    public bool Unavailable { get; set; }

    public FakeLocalCredentials Add(int id, string login, string password, params string[] roles)
    {
        Users[login] = (password, new AuthUser(id, login, "Persona " + login, roles));
        return this;
    }

    public Task<AuthUser?> AuthenticateAsync(string login, string password, CancellationToken cancellationToken)
    {
        if (Unavailable) throw new AuthenticationInfrastructureException();
        return Task.FromResult(Users.TryGetValue(login, out var entry) && entry.Password == password ? entry.User : null);
    }
}

internal sealed class AlertaHost : IAsyncDisposable
{
    public const string WebOrigin = "https://alerta.devhooh.com";
    public required WebApplication App { get; init; }
    public required HttpClient Client { get; init; }
    public required InMemoryCuentas Store { get; init; }
    public required FakeGoogle Google { get; init; }
    public required FakeLocalCredentials Local { get; init; }
    public required SpyDeletionStep Spy { get; init; }

    public static async Task<AlertaHost> StartAsync(Action<Microsoft.Extensions.Configuration.IConfiguration>? configure = null, string clientIds = FakeGoogle.AndroidClient + ", " + FakeGoogle.WebClient)
    {
        var store = new InMemoryCuentas();
        var google = new FakeGoogle();
        var local = new FakeLocalCredentials();
        var spy = new SpyDeletionStep();
        var (app, client) = await SecurityTestHost.StartAsync(builder =>
        {
            builder.Configuration["Jwt:SigningKey"] = "clave-de-prueba-de-al-menos-32-bytes-para-hmac";
            builder.Configuration["GoogleAuth:ClientIds"] = clientIds;
            builder.Configuration["CORS_ALLOWED_ORIGINS"] = WebOrigin;
            configure?.Invoke(builder.Configuration);
            builder.Services.AddApiCors(builder.Configuration, builder.Environment);
            builder.Services.AddSingleton<ICuentaRepository>(store);
            builder.Services.AddSingleton<ICuentaDatosEliminables>(new InMemoryCuentas.DatosPropios(store));
            builder.Services.AddSingleton<ICuentaDatosEliminables>(spy);
            builder.Services.AddSingleton<ILocalCredentialVerifier>(local);
            builder.Services.AddSingleton<AuthService>();
            builder.Services.AddSingleton<IGoogleSigningKeys>(new GoogleJwksSigningKeys(new HttpClient(google), TimeProvider.System));
            builder.Services.AddApiAuthentication(builder.Configuration);
            builder.Services.AddAlertaCuentas(builder.Configuration);
            builder.Services.AddAccountRateLimiting(builder.Configuration);
        }, app =>
        {
            app.UseCors(ApiOrigins.CorsPolicy);
            app.UseCrossSiteRequestGuard();
            app.UseAuthentication();
            app.UseAuthorization();
            app.UseRateLimiter();
            app.MapLocalAuth();
            app.MapAlertaCuentas();
        }, authentication: false);
        var manualCookies = new HttpClient(new HttpClientHandler { UseCookies = false }) { BaseAddress = client.BaseAddress };
        client.Dispose();
        return new AlertaHost { App = app, Client = manualCookies, Store = store, Google = google, Local = local, Spy = spy };
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await App.DisposeAsync();
    }

    public Task<HttpResponseMessage> GoogleLogin(string idToken, bool rememberMe = false) =>
        Client.PostAsJsonAsync("/api/auth/google", new { idToken, rememberMe });

    /// <summary>Signs in with Google and returns the Bearer access token (the Android flow).</summary>
    public async Task<(string AccessToken, Guid Id, JsonElement Body)> SignInAsync(string sub = "google-sub-ana", string email = "ana@example.com", string name = "Ana Pérez")
    {
        var response = await GoogleLogin(Google.Token(sub: sub, email: email, name: name));
        if (response.StatusCode != HttpStatusCode.OK) throw new InvalidOperationException("Sign-in failed: " + response.StatusCode + " " + await response.Content.ReadAsStringAsync());
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var data = body.GetProperty("data");
        return (data.GetProperty("accessToken").GetString()!, Guid.Parse(data.GetProperty("cuenta").GetProperty("id").GetString()!), body);
    }

    /// <summary>Signs in a seeded account (roles already set) and returns its Bearer token.</summary>
    public async Task<string> SignInAs(Cuenta cuenta) =>
        (await SignInAsync(cuenta.GoogleSub!, cuenta.Email!, cuenta.Nombre!)).AccessToken;

    public Task<HttpResponseMessage> Send(HttpMethod method, string path, string? bearer = null, object? json = null, string? cookie = null, string? origin = null)
    {
        var request = new HttpRequestMessage(method, path);
        if (bearer is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        if (cookie is not null) request.Headers.Add("Cookie", cookie);
        if (origin is not null) request.Headers.Add("Origin", origin);
        if (json is not null) request.Content = JsonContent.Create(json);
        return Client.SendAsync(request);
    }

    public static string[] SetCookies(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var values) ? values.ToArray() : [];

    /// <summary>Cookie header ("name=value; ...") built from the Set-Cookie headers of a response.</summary>
    public static string CookieHeader(HttpResponseMessage response) =>
        string.Join("; ", SetCookies(response).Select(c => c.Split(';')[0]));

    public static async Task<string?> Detail(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString();
}
