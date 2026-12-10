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
    /// <summary>dbo.CuentaRolesHistorial, oldest first.</summary>
    public List<(Guid Cuenta, CambioRol Cambio)> Historial { get; } = new();
    /// <summary>The local users (dbo.Usuarios) that <see cref="CrearIntegranteAsync"/> writes to, like the SQL transaction.</summary>
    public FakeLocalCredentials? Local { get; set; }

    public CambioRol[] HistorialDe(Guid cuenta)
    {
        lock (sync) return Historial.Where(h => h.Cuenta == cuenta).Select(h => h.Cambio).ToArray();
    }

    private void Registrar(Guid cuenta, string rol, string accion, string asignadoPor, DateTimeOffset fecha) =>
        Historial.Add((cuenta, new CambioRol(rol, accion, asignadoPor, fecha)));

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

    /// <summary>The account of <c>ADMIN_EMAIL</c> (T35): local user link, email, no Google identity, Administrador by configuration.</summary>
    public Cuenta AddAdministradorEntorno(int idUsuarioLocal, string email, DateTimeOffset now)
    {
        lock (sync)
        {
            var cuenta = new Cuenta(Guid.NewGuid(), null, idUsuarioLocal, email, false, null, EstadosCuenta.Activa, now, null, null, [RolesAlerta.Administrador]);
            Cuentas[cuenta.Id] = cuenta;
            Asignaciones[(cuenta.Id, RolesAlerta.Administrador)] = (null, now);
            Registrar(cuenta.Id, RolesAlerta.Administrador, AccionesRol.Asignado, OrigenesRol.Configuracion, now);
            return cuenta;
        }
    }

    public Task<Cuenta> UpsertGoogleAsync(GoogleIdentity identity, DateTimeOffset now, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            var existing = Cuentas.Values.FirstOrDefault(c => c.GoogleSub == identity.Subject);
            // Same rule as SqlCuentaRepository: an active account without Google identity whose email matches (the
            // ADMIN_EMAIL account) takes this Google identity.
            if (existing is null && identity.EmailVerified &&
                Cuentas.Values.FirstOrDefault(c => c.GoogleSub is null && c.IdUsuarioLocal is not null && c.Estado == EstadosCuenta.Activa && string.Equals(c.Email, identity.Email, StringComparison.OrdinalIgnoreCase)) is { } porCorreo)
            {
                existing = porCorreo with { GoogleSub = identity.Subject };
                Cuentas[existing.Id] = existing;
            }
            if (existing is null)
            {
                existing = new Cuenta(Guid.NewGuid(), identity.Subject, null, identity.Email, identity.EmailVerified, identity.Name, EstadosCuenta.Activa, now, now, null, [RolesAlerta.Ciudadano]);
                Asignaciones[(existing.Id, RolesAlerta.Ciudadano)] = (null, now);
                Registrar(existing.Id, RolesAlerta.Ciudadano, AccionesRol.Asignado, OrigenesRol.Sistema, now);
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

    public Task<PaginaCuentas> ListAsync(string? buscar, string? rol, int page, int pageSize, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            var query = Cuentas.Values.Where(c => c.Estado != EstadosCuenta.Eliminada && (rol is null || c.Roles.Contains(rol)));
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
            if (!roles.Contains(RolesAlerta.Administrador) && EsUltimoAdministradorActivo(id)) throw new UltimoAdministradorException();
            foreach (var removed in cuenta.Roles.Except(roles).ToList()) { Asignaciones.Remove((id, removed)); Registrar(id, removed, AccionesRol.Retirado, asignadoPor.ToString(), now); }
            foreach (var added in roles.Except(cuenta.Roles)) { Asignaciones[(id, added)] = (asignadoPor, now); Registrar(id, added, AccionesRol.Asignado, asignadoPor.ToString(), now); }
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
            if (EsUltimoAdministradorActivo(id)) throw new UltimoAdministradorException();
            foreach (var key in Asignaciones.Keys.Where(k => k.Cuenta == id).ToList()) { Asignaciones.Remove(key); Registrar(id, key.Rol, AccionesRol.Retirado, OrigenesRol.Sistema, now); }
            Cuentas[id] = cuenta with { GoogleSub = null, IdUsuarioLocal = null, Email = null, EmailVerificado = false, Nombre = null, Estado = EstadosCuenta.Eliminada, FechaEliminacion = now, Roles = [], CodigoCuadrilla = null };
            return Task.FromResult(true);
        }
    }

    private bool EsUltimoAdministradorActivo(Guid id) =>
        Cuentas.TryGetValue(id, out var cuenta) && cuenta.Estado == EstadosCuenta.Activa && cuenta.Roles.Contains(RolesAlerta.Administrador) &&
        !Cuentas.Values.Any(c => c.Id != id && c.Estado == EstadosCuenta.Activa && c.Roles.Contains(RolesAlerta.Administrador));

    public Task<bool> EsUltimoAdministradorActivoAsync(Guid id, CancellationToken cancellationToken)
    {
        lock (sync) return Task.FromResult(EsUltimoAdministradorActivo(id));
    }

    public Task<Cuenta?> AsignarRolPorConfiguracionAsync(Guid id, string rol, DateTimeOffset now, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            if (!Cuentas.TryGetValue(id, out var cuenta) || cuenta.Estado != EstadosCuenta.Activa) return Task.FromResult<Cuenta?>(null);
            if (cuenta.Roles.Contains(rol)) return Task.FromResult<Cuenta?>(cuenta);
            Asignaciones[(id, rol)] = (null, now);
            Registrar(id, rol, AccionesRol.Asignado, OrigenesRol.Configuracion, now);
            var updated = cuenta with { Roles = RolesAlerta.Todos.Where(r => r == rol || cuenta.Roles.Contains(r)).ToArray() };
            Cuentas[id] = updated;
            return Task.FromResult<Cuenta?>(updated);
        }
    }

    public Task<(VinculoLocalResultado Resultado, Cuenta? Cuenta)> CrearCuentaLocalAsync(AuthUser usuarioLocal, IReadOnlyCollection<string> roles, Guid asignadoPor, DateTimeOffset now, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            if (Cuentas.Values.Any(c => c.IdUsuarioLocal == usuarioLocal.Id)) return Task.FromResult<(VinculoLocalResultado, Cuenta?)>((VinculoLocalResultado.LocalVinculadaAOtraCuenta, null));
            var cuenta = new Cuenta(Guid.NewGuid(), null, usuarioLocal.Id, null, false, usuarioLocal.Name, EstadosCuenta.Activa, now, null, null, RolesAlerta.Todos.Where(roles.Contains).ToArray());
            Cuentas[cuenta.Id] = cuenta;
            foreach (var rol in cuenta.Roles) { Asignaciones[(cuenta.Id, rol)] = (asignadoPor, now); Registrar(cuenta.Id, rol, AccionesRol.Asignado, asignadoPor.ToString(), now); }
            return Task.FromResult<(VinculoLocalResultado, Cuenta?)>((VinculoLocalResultado.Vinculada, cuenta));
        }
    }

    public Task<(ResultadoIntegrante Resultado, Cuenta? Cuenta, int? IdUsuario)> CrearIntegranteAsync(NuevoIntegrante integrante, IReadOnlyCollection<string> roles, Guid asignadoPor, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var local = Local ?? throw new InvalidOperationException("InMemoryCuentas.Local is not set.");
        lock (sync)
        {
            if (local.Users.Keys.Any(k => string.Equals(k, integrante.Login, StringComparison.OrdinalIgnoreCase)))
                return Task.FromResult<(ResultadoIntegrante, Cuenta?, int?)>((ResultadoIntegrante.LoginExistente, null, null));
            if (Cuentas.Values.Any(c => c.Estado != EstadosCuenta.Eliminada && string.Equals(c.Email, integrante.Email, StringComparison.OrdinalIgnoreCase)))
                return Task.FromResult<(ResultadoIntegrante, Cuenta?, int?)>((ResultadoIntegrante.EmailExistente, null, null));
            var idUsuario = local.Users.Values.Select(u => u.User.Id).DefaultIfEmpty(1000).Max() + 1;
            local.Users[integrante.Login] = (integrante.Clave, new AuthUser(idUsuario, integrante.Login, integrante.Nombre, []));
            var cuenta = new Cuenta(Guid.NewGuid(), null, idUsuario, integrante.Email.ToLowerInvariant(), false, integrante.Nombre, EstadosCuenta.Activa, now, null, null, RolesAlerta.Todos.Where(roles.Contains).ToArray());
            Cuentas[cuenta.Id] = cuenta;
            foreach (var rol in cuenta.Roles) { Asignaciones[(cuenta.Id, rol)] = (asignadoPor, now); Registrar(cuenta.Id, rol, AccionesRol.Asignado, asignadoPor.ToString(), now); }
            return Task.FromResult<(ResultadoIntegrante, Cuenta?, int?)>((ResultadoIntegrante.Creado, cuenta, idUsuario));
        }
    }

    public Task<(ResultadoCodigoCuadrilla Resultado, Cuenta? Cuenta)> SetCodigoCuadrillaAsync(Guid id, string? codigo, CancellationToken cancellationToken)
    {
        // Same order of checks as SqlCuentaRepository, under one lock (the SQL transaction with UPDLOCK, HOLDLOCK).
        lock (sync)
        {
            if (!Cuentas.TryGetValue(id, out var cuenta) || cuenta.Estado == EstadosCuenta.Eliminada)
                return Task.FromResult<(ResultadoCodigoCuadrilla, Cuenta?)>((ResultadoCodigoCuadrilla.CuentaNoEncontrada, null));
            if (cuenta.CodigoCuadrilla == codigo) return Task.FromResult<(ResultadoCodigoCuadrilla, Cuenta?)>((ResultadoCodigoCuadrilla.SinCambios, cuenta));
            if (codigo is not null && !cuenta.Roles.Contains(RolesAlerta.Cuadrilla))
                return Task.FromResult<(ResultadoCodigoCuadrilla, Cuenta?)>((ResultadoCodigoCuadrilla.SinRolCuadrilla, cuenta));
            if (codigo is not null && Cuentas.Values.Any(c => c.Id != id && c.CodigoCuadrilla == codigo))
                return Task.FromResult<(ResultadoCodigoCuadrilla, Cuenta?)>((ResultadoCodigoCuadrilla.Duplicado, cuenta));
            var actualizada = cuenta with { CodigoCuadrilla = codigo };
            Cuentas[id] = actualizada;
            return Task.FromResult<(ResultadoCodigoCuadrilla, Cuenta?)>((ResultadoCodigoCuadrilla.Guardado, actualizada));
        }
    }

    public Task<IReadOnlyList<CambioRol>?> HistorialRolesAsync(Guid id, CancellationToken cancellationToken)
    {
        lock (sync) return Task.FromResult<IReadOnlyList<CambioRol>?>(Cuentas.ContainsKey(id) ? HistorialDe(id) : null);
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

internal sealed class FakeLocalCredentials : ILocalCredentialVerifier, ILocalUserDirectory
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

    public Task<AuthUser?> FindActiveByLoginAsync(string login, CancellationToken cancellationToken)
    {
        if (Unavailable) throw new AuthenticationInfrastructureException();
        return Task.FromResult(Users.TryGetValue(login, out var entry) ? entry.User : null);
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

    /// <summary>Test-only header: the middleware of this host uses it as <c>Connection.RemoteIpAddress</c>.</summary>
    public const string TestRemoteIpHeader = "X-Test-Remote-Ip";

    public static async Task<AlertaHost> StartAsync(Action<Microsoft.Extensions.Configuration.IConfiguration>? configure = null, string clientIds = FakeGoogle.AndroidClient + ", " + FakeGoogle.WebClient, Action<IServiceCollection>? services = null, Action<WebApplication>? map = null)
    {
        var local = new FakeLocalCredentials();
        var store = new InMemoryCuentas { Local = local };
        var google = new FakeGoogle();
        var spy = new SpyDeletionStep();
        var (app, client) = await SecurityTestHost.StartAsync(builder =>
        {
            builder.Configuration["Jwt:SigningKey"] = "clave-de-prueba-de-al-menos-32-bytes-para-hmac";
            builder.Configuration["GoogleAuth:ClientIds"] = clientIds;
            builder.Configuration["CORS_ALLOWED_ORIGINS"] = WebOrigin;
            configure?.Invoke(builder.Configuration);
            services?.Invoke(builder.Services);
            builder.Services.AddApiCors(builder.Configuration, builder.Environment);
            builder.Services.AddSingleton<ICuentaRepository>(store);
            builder.Services.AddSingleton<ICuentaDatosEliminables>(new InMemoryCuentas.DatosPropios(store));
            builder.Services.AddSingleton<ICuentaDatosEliminables>(spy);
            builder.Services.AddSingleton<ILocalCredentialVerifier>(local);
            builder.Services.AddSingleton<ILocalUserDirectory>(local);
            builder.Services.AddSingleton<AuthService>();
            builder.Services.AddSingleton<IGoogleSigningKeys>(new GoogleJwksSigningKeys(new HttpClient(google), TimeProvider.System));
            builder.Services.AddApiAuthentication(builder.Configuration);
            builder.Services.AddAlertaCuentas(builder.Configuration);
            builder.Services.AddAccountRateLimiting(builder.Configuration);
            // Same order as Program.cs (T30): trusted proxies and the request log without query strings.
            builder.Services.AddProxyForwardedHeaders(builder.Configuration);
            builder.Services.AddRegistroSolicitudes();
        }, app =>
        {
            app.Use((context, next) =>
            {
                if (IPAddress.TryParse(context.Request.Headers[TestRemoteIpHeader].ToString(), out var ip)) context.Connection.RemoteIpAddress = ip;
                return next(context);
            });
            app.UseProxyForwardedHeaders();
            app.UseRegistroSolicitudes();
            app.UseCors(ApiOrigins.CorsPolicy);
            app.UseCrossSiteRequestGuard();
            app.UseAuthentication();
            app.UseAuthorization();
            app.UseRateLimiter();
            app.MapLocalAuth();
            app.MapAlertaCuentas();
            map?.Invoke(app);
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

    public Task<HttpResponseMessage> Send(HttpMethod method, string path, string? bearer = null, object? json = null, string? cookie = null, string? origin = null, string? remoteIp = null)
    {
        var request = new HttpRequestMessage(method, path);
        if (remoteIp is not null) request.Headers.Add(TestRemoteIpHeader, remoteIp);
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

/// <summary>A clock the test moves by hand.</summary>
internal sealed class ManualTime(DateTimeOffset start) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = start;
    public override DateTimeOffset GetUtcNow() => Now;
}
