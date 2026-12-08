using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;

namespace VisorDatosSig.Api;

public sealed record GoogleLoginRequest(string? IdToken, bool RememberMe = false);
public sealed record AlertaLocalLoginRequest(string? Login, string? Password, bool RememberMe = false);
public sealed record VincularLocalRequest(string? Login, string? Password);
public sealed record AsignarRolesRequest(string[]? Roles);

/// <summary>
/// Alerta Cruceña accounts (plan §5.3, §8, Etapa 3): Google sign-in, sessions, the team link to a local account (D30),
/// own data, account deletion (D19, §14) and role administration.
/// </summary>
public static class CuentaEndpoints
{
    private const string InvalidGoogleToken = "No pudimos validar tu inicio de sesión con Google. Volvé a intentar.";
    private const string Suspended = "Tu cuenta de Alerta Cruceña está suspendida.";
    private const string Unavailable = "El servicio de cuentas no está disponible. Volvé a intentar en unos minutos.";

    public static IServiceCollection AddAlertaCuentas(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton(GoogleAuthOptions.From(configuration));
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IGoogleSigningKeys>(sp => new GoogleJwksSigningKeys(
            new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(15) }) { Timeout = TimeSpan.FromSeconds(10) },
            sp.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton<GoogleIdTokenValidator>();
        if (!services.Any(descriptor => descriptor.ServiceType == typeof(ICuentaRepository)))
        {
            // SQL Server storage (script 13). Tests register in-memory implementations before calling this method.
            services.AddSingleton<ICuentaRepository, SqlCuentaRepository>();
            services.AddSingleton<ICuentaDatosEliminables, SqlDatosDeCuenta>();
        }
        services.TryAddScoped<CuentaEliminacionService>();
        return services;
    }

    private static object CuentaDto(Cuenta cuenta) => new
    {
        id = cuenta.Id,
        email = cuenta.Email,
        nombre = cuenta.Nombre,
        roles = cuenta.Roles,
        estado = cuenta.Estado,
        vinculadaLocal = cuenta.IdUsuarioLocal is not null,
        fechaAlta = cuenta.FechaAlta,
        ultimoAcceso = cuenta.UltimoAcceso
    };

    private static object Envelope(Cuenta cuenta, IssuedTokens? issued = null) => issued is null
        ? new { data = new { cuenta = CuentaDto(cuenta) }, meta = new { } }
        : new
        {
            data = new { cuenta = CuentaDto(cuenta), accessToken = issued.AccessToken, refreshToken = issued.RefreshToken, expiresAt = issued.AccessExpiresAt },
            meta = new { }
        };

    private static IResult Problem(int status, string detail, string? title = null) =>
        Results.Problem(statusCode: status, title: title ?? ReasonPhrase(status), detail: detail);

    private static string ReasonPhrase(int status) => status switch
    {
        400 => "Bad Request", 401 => "Unauthorized", 403 => "Forbidden", 404 => "Not Found", 409 => "Conflict", 503 => "Service Unavailable",
        _ => ((HttpStatusCode)status).ToString()
    };

    private static IResult StartSession(HttpContext context, Cuenta cuenta, bool rememberMe, JwtTokenService tokens, SessionRegistry sessions)
    {
        var sid = sessions.Create(SessionRegistry.CuentaSubject(cuenta.Id));
        var issued = tokens.IssueForCuenta(cuenta.Sesion(), rememberMe, sid);
        AuthCookies.WriteAlerta(context, issued, rememberMe);
        return Results.Ok(Envelope(cuenta, issued));
    }

    public static IEndpointRouteBuilder MapAlertaCuentas(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/auth/google", async (GoogleLoginRequest request, GoogleIdTokenValidator validator, ICuentaRepository cuentas, JwtTokenService tokens, SessionRegistry sessions, AuthAuditService audit, TimeProvider time, HttpContext context, ILogger<GoogleIdTokenValidator> logger, CancellationToken cancellationToken) =>
        {
            if (string.IsNullOrWhiteSpace(request.IdToken)) return Problem(400, "Falta el token de inicio de sesión de Google.");
            var result = await validator.ValidateAsync(request.IdToken, cancellationToken);
            switch (result.Error)
            {
                case GoogleTokenError.NotConfigured:
                    logger.LogWarning("Google sign-in requested but GoogleAuth:ClientIds is empty.");
                    return Problem(503, "El inicio de sesión con Google no está disponible.");
                case GoogleTokenError.KeysUnavailable:
                    return Problem(503, "No pudimos contactar a Google para validar tu inicio de sesión. Volvé a intentar en unos minutos.");
                case GoogleTokenError.EmailNotVerified:
                    audit.Record("AlertaGoogleLoginFailed", reason: result.Reason);
                    return Problem(401, "Tu correo de Google no está verificado. Verificalo en tu cuenta de Google y volvé a intentar.");
                case GoogleTokenError.Invalid:
                    audit.Record("AlertaGoogleLoginFailed", reason: result.Reason);
                    return Problem(401, InvalidGoogleToken);
            }
            try
            {
                var cuenta = await cuentas.UpsertGoogleAsync(result.Identity!, time.GetUtcNow(), cancellationToken);
                if (cuenta.Estado != EstadosCuenta.Activa) { audit.Record("AlertaLoginRejected", login: "cuenta:" + cuenta.Id, reason: cuenta.Estado); return Problem(403, Suspended); }
                audit.Record("AlertaGoogleLoginSucceeded", login: "cuenta:" + cuenta.Id);
                return StartSession(context, cuenta, request.RememberMe, tokens, sessions);
            }
            catch (SqlException exception)
            {
                logger.LogError(exception, "Google sign-in failed in SQL Server.");
                return Problem(503, Unavailable);
            }
        }).AllowAnonymous();

        app.MapPost("/api/auth/alerta/local", async (AlertaLocalLoginRequest request, ILocalCredentialVerifier local, ICuentaRepository cuentas, JwtTokenService tokens, SessionRegistry sessions, AuthAuditService audit, TimeProvider time, HttpContext context, ILogger<GoogleIdTokenValidator> logger, CancellationToken cancellationToken) =>
        {
            if (string.IsNullOrWhiteSpace(request.Login) || string.IsNullOrEmpty(request.Password)) return LocalAuthEndpoints.AuthProblem("Debe ingresar su usuario y contraseña.");
            try
            {
                var user = await local.AuthenticateAsync(request.Login, request.Password, cancellationToken);
                if (user is null) { audit.Record("AlertaLocalLoginFailed", login: request.Login, reason: "invalid_credentials_or_inactive"); return LocalAuthEndpoints.AuthProblem(); }
                var cuenta = await cuentas.FindByUsuarioLocalAsync(user.Id, cancellationToken);
                if (cuenta is null || cuenta.Estado == EstadosCuenta.Eliminada)
                    return Problem(403, "Tu cuenta local no está vinculada a Alerta Cruceña. Ingresá con Google y vinculala desde tu cuenta.");
                if (cuenta.Estado != EstadosCuenta.Activa) return Problem(403, Suspended);
                await cuentas.TouchAsync(cuenta.Id, time.GetUtcNow(), cancellationToken);
                audit.Record("AlertaLocalLoginSucceeded", user.Id, user.Login, reason: "cuenta:" + cuenta.Id);
                return StartSession(context, cuenta, request.RememberMe, tokens, sessions);
            }
            catch (AuthenticationInfrastructureException) { return Problem(503, Unavailable); }
            catch (SqlException exception)
            {
                logger.LogError(exception, "Local sign-in to Alerta failed in SQL Server.");
                return Problem(503, Unavailable);
            }
        }).AllowAnonymous();

        app.MapPost("/api/auth/alerta/refresh", async (HttpContext context, JwtTokenService tokens, SessionRegistry sessions, ICuentaRepository cuentas, CancellationToken cancellationToken) =>
        {
            var raw = context.Request.Cookies[JwtTokenService.AlertaRefreshCookie] ?? await RefreshTokenFromBody(context.Request, cancellationToken);
            if (string.IsNullOrWhiteSpace(raw)) return Problem(401, "Tu sesión venció. Ingresá de nuevo.");
            ClaimsPrincipal principal;
            try { principal = new JwtSecurityTokenHandler { MapInboundClaims = false }.ValidateToken(raw, tokens.AlertaValidationParameters, out _); }
            catch (Exception exception) when (exception is SecurityTokenException or ArgumentException) { return Problem(401, "Tu sesión venció. Ingresá de nuevo."); }
            if (principal.FindFirstValue("token_type") != "refresh" || principal.FindFirstValue(JwtTokenService.PrincipalTypeClaim) != JwtTokenService.CuentaPrincipalType ||
                !Guid.TryParse(principal.FindFirstValue(JwtRegisteredClaimNames.Sub), out var id))
                return Problem(401, "Tu sesión venció. Ingresá de nuevo.");
            var sid = principal.FindFirstValue("sid");
            if (!sessions.ValidateAndTouch(sid, SessionRegistry.CuentaSubject(id), out _)) return Problem(401, "Tu sesión venció. Ingresá de nuevo.");
            try
            {
                var cuenta = await cuentas.FindAsync(id, cancellationToken);
                if (cuenta is null || cuenta.Estado != EstadosCuenta.Activa) { sessions.Revoke(sid); return Problem(401, "Tu sesión venció. Ingresá de nuevo."); }
                var persistent = principal.FindFirstValue("remember_me") == "true";
                var issued = tokens.IssueForCuenta(cuenta.Sesion(), persistent, sid!);
                AuthCookies.WriteAlerta(context, issued, persistent);
                return Results.Ok(Envelope(cuenta, issued));
            }
            catch (SqlException) { return Problem(503, Unavailable); }
        }).AllowAnonymous();

        app.MapPost("/api/auth/alerta/logout", async (HttpContext context, JwtTokenService tokens, SessionRegistry sessions, AuthAuditService audit, CancellationToken cancellationToken) =>
        {
            var header = context.Request.Headers.Authorization.ToString();
            var candidates = new[]
            {
                context.Request.Cookies[JwtTokenService.AlertaAccessCookie],
                context.Request.Cookies[JwtTokenService.AlertaRefreshCookie],
                header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header["Bearer ".Length..].Trim() : null,
                await RefreshTokenFromBody(context.Request, cancellationToken)
            };
            foreach (var raw in candidates.Where(t => !string.IsNullOrWhiteSpace(t)))
            {
                try
                {
                    var principal = new JwtSecurityTokenHandler { MapInboundClaims = false }.ValidateToken(raw, tokens.AlertaValidationParameters, out _);
                    if (sessions.Revoke(principal.FindFirstValue("sid"))) audit.Record("AlertaLogout", login: "cuenta:" + principal.FindFirstValue(JwtRegisteredClaimNames.Sub));
                }
                catch (Exception exception) when (exception is SecurityTokenException or ArgumentException) { }
            }
            AuthCookies.DeleteAlerta(context);
            return Results.NoContent();
        }).AllowAnonymous();

        app.MapGet("/api/cuentas/yo", async (ClaimsPrincipal principal, ICuentaRepository cuentas, CancellationToken cancellationToken) =>
        {
            try
            {
                var cuenta = await cuentas.FindAsync(JwtTokenService.CuentaIdFromPrincipal(principal), cancellationToken);
                if (cuenta is null || cuenta.Estado == EstadosCuenta.Eliminada) return Problem(401, "Tu sesión venció. Ingresá de nuevo.");
                if (cuenta.Estado != EstadosCuenta.Activa) return Problem(403, Suspended);
                return Results.Ok(Envelope(cuenta));
            }
            catch (SqlException) { return Problem(503, Unavailable); }
        }).RequireAuthorization(ApiAuthentication.AlertaCuentaPolicy);

        app.MapDelete("/api/cuentas/yo", async (ClaimsPrincipal principal, CuentaEliminacionService eliminacion, AuthAuditService audit, TimeProvider time, HttpContext context, ILogger<CuentaEliminacionService> logger, CancellationToken cancellationToken) =>
        {
            var id = JwtTokenService.CuentaIdFromPrincipal(principal);
            try
            {
                await eliminacion.EliminarAsync(id, time.GetUtcNow(), cancellationToken);
            }
            catch (Exception exception) when (exception is SqlException or InvalidOperationException or IOException)
            {
                logger.LogError(exception, "Account deletion failed for account {IdCuenta}; it stays active and can be retried.", id);
                return Problem(503, "No pudimos eliminar tu cuenta. Volvé a intentar en unos minutos.");
            }
            audit.Record("AlertaAccountDeleted", login: "cuenta:" + id);
            AuthCookies.DeleteAlerta(context);
            return Results.NoContent();
        }).RequireAuthorization(ApiAuthentication.AlertaCuentaPolicy);

        app.MapPost("/api/cuentas/yo/vincular-local", async (VincularLocalRequest request, ClaimsPrincipal principal, ILocalCredentialVerifier local, ICuentaRepository cuentas, AuthAuditService audit, CancellationToken cancellationToken) =>
        {
            var id = JwtTokenService.CuentaIdFromPrincipal(principal);
            if (string.IsNullOrWhiteSpace(request.Login) || string.IsNullOrEmpty(request.Password)) return Problem(400, "Ingresá el usuario y la contraseña de tu cuenta local.");
            try
            {
                var user = await local.AuthenticateAsync(request.Login, request.Password, cancellationToken);
                if (user is null) { audit.Record("AlertaLocalLinkFailed", login: request.Login, reason: "cuenta:" + id); return Problem(400, "Usuario o contraseña de la cuenta local incorrectos."); }
                var result = await cuentas.VincularLocalAsync(id, user.Id, cancellationToken);
                switch (result)
                {
                    case VinculoLocalResultado.LocalVinculadaAOtraCuenta: return Problem(409, "Esa cuenta local ya está vinculada a otra cuenta de Alerta Cruceña.");
                    case VinculoLocalResultado.CuentaVinculadaAOtroLocal: return Problem(409, "Tu cuenta ya está vinculada a otra cuenta local.");
                    case VinculoLocalResultado.CuentaNoEncontrada: return Problem(401, "Tu sesión venció. Ingresá de nuevo.");
                }
                audit.Record("AlertaLocalLinked", user.Id, user.Login, reason: "cuenta:" + id);
                var cuenta = await cuentas.FindAsync(id, cancellationToken);
                return Results.Ok(Envelope(cuenta!));
            }
            catch (AuthenticationInfrastructureException) { return Problem(503, Unavailable); }
            catch (SqlException) { return Problem(503, Unavailable); }
        }).RequireAuthorization(ApiAuthentication.AlertaEquipoPolicy).RequireRateLimiting(AccountRateLimits.PorCuenta);

        app.MapGet("/api/admin/cuentas", async (string? q, int? page, int? pageSize, ICuentaRepository cuentas, CancellationToken cancellationToken) =>
        {
            var currentPage = Math.Max(page ?? 1, 1);
            var size = Math.Clamp(pageSize ?? 50, 1, 200);
            try
            {
                var result = await cuentas.ListAsync(string.IsNullOrWhiteSpace(q) ? null : q.Trim(), currentPage, size, cancellationToken);
                return Results.Ok(new { data = new { items = result.Items.Select(CuentaDto), total = result.Total, page = result.Page, pageSize = result.PageSize }, meta = new { } });
            }
            catch (SqlException) { return Problem(503, Unavailable); }
        }).RequireAuthorization(ApiAuthentication.AlertaAdministradorPolicy);

        app.MapPut("/api/admin/cuentas/{id:guid}/roles", async (Guid id, AsignarRolesRequest request, ClaimsPrincipal principal, ICuentaRepository cuentas, AuthAuditService audit, TimeProvider time, CancellationToken cancellationToken) =>
        {
            var admin = JwtTokenService.CuentaIdFromPrincipal(principal);
            if (request.Roles is not { Length: > 0 }) return Problem(400, "Indicá al menos un rol.");
            var roles = new List<string>();
            foreach (var requested in request.Roles)
            {
                var rol = RolesAlerta.Normalizar(requested);
                if (rol is null) return Problem(400, $"Rol no válido: {requested}. Roles permitidos: {string.Join(", ", RolesAlerta.Todos)}.");
                if (!roles.Contains(rol)) roles.Add(rol);
            }
            if (id == admin && !roles.Contains(RolesAlerta.Administrador))
                return Problem(409, "No podés quitarte el rol Administrador. Pedíselo a otra persona administradora.");
            try
            {
                var updated = await cuentas.SetRolesAsync(id, RolesAlerta.Todos.Where(roles.Contains).ToArray(), admin, time.GetUtcNow(), cancellationToken);
                if (updated is null) return Problem(404, "La cuenta no existe.");
                audit.Record("AlertaRolesAssigned", login: "cuenta:" + admin, reason: $"cuenta:{id};roles:{string.Join(',', updated.Roles)}");
                return Results.Ok(Envelope(updated));
            }
            catch (SqlException) { return Problem(503, Unavailable); }
        }).RequireAuthorization(ApiAuthentication.AlertaAdministradorPolicy);

        return app;
    }

    /// <summary><c>{ "refreshToken": "..." }</c> from the Android app; null for an empty or non-JSON body.</summary>
    private static async Task<string?> RefreshTokenFromBody(HttpRequest request, CancellationToken cancellationToken)
    {
        const int limit = 16_384;
        if (request.ContentLength is 0 or > limit || request.ContentType?.StartsWith("application/json", StringComparison.OrdinalIgnoreCase) != true) return null;
        var buffer = new MemoryStream();
        var chunk = new byte[4096];
        int read;
        while ((read = await request.Body.ReadAsync(chunk, cancellationToken)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > limit) return null;
        }
        if (buffer.Length == 0) return null;
        try
        {
            using var document = JsonDocument.Parse(buffer.ToArray());
            return document.RootElement.ValueKind == JsonValueKind.Object &&
                   document.RootElement.TryGetProperty("refreshToken", out var token) && token.ValueKind == JsonValueKind.String
                ? token.GetString()
                : null;
        }
        catch (JsonException) { return null; }
    }
}
