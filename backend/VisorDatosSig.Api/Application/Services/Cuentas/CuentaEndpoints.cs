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
public sealed record VincularUsuarioLocalRequest(string? Login);
public sealed record CrearCuentaLocalRequest(string? Login, string[]? Roles);
/// <summary><c>POST /api/admin/cuentas/equipo</c> (T51): without <c>Login</c> the email is the local user; without roles, Cuadrilla.</summary>
public sealed record CrearIntegranteRequest(string? Email, string? Nombre, string? Login, string? Password, string[]? Roles);

/// <summary>
/// Alerta Cruceña accounts (plan §5.3, §8, Etapa 3): Google sign-in, sessions, the team link to a local account (D30),
/// own data, account deletion (D19, §14) and role administration.
/// </summary>
public static class CuentaEndpoints
{
    private const string InvalidGoogleToken = "No pudimos validar tu inicio de sesión con Google. Volvé a intentar.";
    private const string Suspended = "Tu cuenta de Alerta Cruceña está suspendida.";
    private const string Unavailable = "El servicio de cuentas no está disponible. Volvé a intentar en unos minutos.";
    private const string NotFound = "La cuenta no existe.";
    private const string LastAdmin = "No puede quedar Alerta Cruceña sin una persona administradora activa. Asigná el rol Administrador a otra cuenta antes de quitarlo.";
    private const string LocalLinkedElsewhere = "Esa cuenta local ya está vinculada a otra cuenta de Alerta Cruceña.";
    internal const string LocalNotLinked = "Tu cuenta local todavía no está vinculada a Alerta Cruceña. Ingresá con Google y vinculala desde tu cuenta, o pedile a una persona administradora que la vincule.";
    private static readonly string[] RolesDelEquipo = [RolesAlerta.Validador, RolesAlerta.Cuadrilla, RolesAlerta.Administrador];
    private const string SinRolDelEquipo = "Una cuenta local del equipo necesita un rol del equipo: Validador, Cuadrilla o Administrador.";
    internal const string EmailInvalido = "Indicá un correo válido.";
    internal const string NombreInvalido = "Indicá el nombre de la persona (hasta 120 caracteres).";
    internal const string LoginInvalido = "El usuario local debe tener de 1 a 50 caracteres y no puede ser admin, Juan ni Pedro. Si lo dejás vacío se usa el correo.";
    internal const string ClaveInvalida = "La contraseña inicial necesita al menos 16 caracteres, con mayúscula, minúscula, número y símbolo.";
    internal const string LoginExistente = "Ya existe un usuario local con ese nombre de usuario. Elegí otro o vinculá ese usuario a una cuenta existente.";
    internal const string EmailExistente = "Ya existe una cuenta de Alerta Cruceña con ese correo. Buscala en la lista y asignale los roles desde ahí.";
    internal const string CodigoCuadrillaInvalido = "El código de cuadrilla va de 1 a 8 caracteres: letras sin tilde, números o guion (por ejemplo C-02). Mandá null para quitarlo.";
    internal const string CodigoCuadrillaDuplicado = "Ese código de cuadrilla ya lo usa otra cuenta. Elegí otro.";
    internal const string SinRolCuadrilla = "La cuenta no tiene el rol Cuadrilla. Asignale el rol Cuadrilla antes de cargar su código.";
    /// <summary><c>dbo.Cuentas.Email</c> is NVARCHAR(320).</summary>
    private const int MaxEmailCuenta = 320;
    /// <summary><c>dbo.Usuarios.Nombre</c> is NVARCHAR(120).</summary>
    private const int MaxNombreIntegrante = 120;

    public static IServiceCollection AddAlertaCuentas(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton(GoogleAuthOptions.From(configuration));
        services.TryAddSingleton(AdministradoresIniciales.From(configuration));
        // Administrator linking (D30) looks local users up in dbo.Usuarios through AuthService.
        services.TryAddSingleton<ILocalUserDirectory>(sp => sp.GetRequiredService<AuthService>());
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
        codigoCuadrilla = cuenta.CodigoCuadrilla,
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

    /// <summary>The roles in canonical order, or the 400 problem for an empty list or an unknown role.</summary>
    private static (string[]? Roles, IResult? Problem) ParseRoles(string[]? requested)
    {
        if (requested is not { Length: > 0 }) return (null, Problem(400, "Indicá al menos un rol."));
        var roles = new List<string>();
        foreach (var value in requested)
        {
            var rol = RolesAlerta.Normalizar(value);
            if (rol is null) return (null, Problem(400, $"Rol no válido: {value}. Roles permitidos: {string.Join(", ", RolesAlerta.Todos)}."));
            if (!roles.Contains(rol)) roles.Add(rol);
        }
        return (RolesAlerta.Todos.Where(roles.Contains).ToArray(), null);
    }

    private static object HistorialDto(CambioRol cambio) => new { rol = cambio.Rol, accion = cambio.Accion, asignadoPor = cambio.AsignadoPor, fecha = cambio.Fecha };

    private static IResult StartSession(HttpContext context, Cuenta cuenta, bool rememberMe, JwtTokenService tokens, SessionRegistry sessions)
    {
        var sid = sessions.Create(SessionRegistry.CuentaSubject(cuenta.Id));
        var issued = tokens.IssueForCuenta(cuenta.Sesion(), rememberMe, sid);
        AuthCookies.WriteAlerta(context, issued, rememberMe);
        return Results.Ok(Envelope(cuenta, issued));
    }

    public static IEndpointRouteBuilder MapAlertaCuentas(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/auth/google", async (GoogleLoginRequest request, GoogleIdTokenValidator validator, ICuentaRepository cuentas, AdministradoresIniciales administradoresIniciales, JwtTokenService tokens, SessionRegistry sessions, AuthAuditService audit, TimeProvider time, HttpContext context, ILogger<GoogleIdTokenValidator> logger, CancellationToken cancellationToken) =>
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
                if (administradoresIniciales.Incluye(result.Identity!) && !cuenta.Roles.Contains(RolesAlerta.Administrador))
                {
                    // First administrator from configuration; recorded in the history as assigned by "configuracion".
                    cuenta = await cuentas.AsignarRolPorConfiguracionAsync(cuenta.Id, RolesAlerta.Administrador, time.GetUtcNow(), cancellationToken) ?? cuenta;
                    audit.Record("AlertaRolesAssigned", login: OrigenesRol.Configuracion, reason: $"cuenta:{cuenta.Id};roles:{string.Join(',', cuenta.Roles)}");
                }
                audit.Record("AlertaGoogleLoginSucceeded", login: "cuenta:" + cuenta.Id);
                return StartSession(context, cuenta, request.RememberMe, tokens, sessions);
            }
            catch (SqlException exception)
            {
                logger.LogError(exception, "Google sign-in failed in SQL Server.");
                return Problem(503, Unavailable);
            }
        }).AllowAnonymous();

        app.MapPost("/api/auth/alerta/local", async (AlertaLocalLoginRequest request, ILocalCredentialVerifier local, LoginAttemptThrottle throttle, ICuentaRepository cuentas, JwtTokenService tokens, SessionRegistry sessions, AuthAuditService audit, TimeProvider time, HttpContext context, ILogger<GoogleIdTokenValidator> logger, CancellationToken cancellationToken) =>
        {
            if (string.IsNullOrWhiteSpace(request.Login) || string.IsNullOrEmpty(request.Password)) return LocalAuthEndpoints.AuthProblem("Debe ingresar su usuario y contraseña.");
            if (throttle.Rejection(context, request.Login) is { } throttled) { audit.Record("AlertaLocalLoginThrottled", login: request.Login, reason: "too_many_failures"); return throttled; }
            try
            {
                var user = await local.AuthenticateAsync(request.Login, request.Password, cancellationToken);
                if (user is null) { throttle.RecordFailure(context, request.Login); audit.Record("AlertaLocalLoginFailed", login: request.Login, reason: "invalid_credentials_or_inactive"); return LocalAuthEndpoints.AuthProblem(); }
                throttle.RecordSuccess(request.Login);
                var cuenta = await cuentas.FindByUsuarioLocalAsync(user.Id, cancellationToken);
                if (cuenta is null || cuenta.Estado == EstadosCuenta.Eliminada)
                    return Problem(403, LocalNotLinked);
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

        // Optional { "idDispositivo": "<id>" } (with the Android { "refreshToken" }): the push device is deactivated only when
        // it belongs to an account whose session this call ended. Any other id is ignored and the answer is always 204.
        app.MapPost("/api/auth/alerta/logout", async (HttpContext context, JwtTokenService tokens, SessionRegistry sessions, AuthAuditService audit, ILoggerFactory loggers, CancellationToken cancellationToken) =>
        {
            var header = context.Request.Headers.Authorization.ToString();
            var body = await JsonBody(context.Request, cancellationToken);
            var candidates = new[]
            {
                context.Request.Cookies[JwtTokenService.AlertaAccessCookie],
                context.Request.Cookies[JwtTokenService.AlertaRefreshCookie],
                header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header["Bearer ".Length..].Trim() : null,
                Texto(body, "refreshToken")
            };
            var cuentas = new List<Guid>();
            foreach (var raw in candidates.Where(t => !string.IsNullOrWhiteSpace(t)))
            {
                try
                {
                    var principal = new JwtSecurityTokenHandler { MapInboundClaims = false }.ValidateToken(raw, tokens.AlertaValidationParameters, out _);
                    if (!sessions.Revoke(principal.FindFirstValue("sid"))) continue;
                    var sub = principal.FindFirstValue(JwtRegisteredClaimNames.Sub);
                    audit.Record("AlertaLogout", login: "cuenta:" + sub);
                    if (Guid.TryParse(sub, out var idCuenta) && !cuentas.Contains(idCuenta)) cuentas.Add(idCuenta);
                }
                catch (Exception exception) when (exception is SecurityTokenException or ArgumentException) { }
            }
            if (cuentas.Count > 0 && Guid.TryParse(Texto(body, "idDispositivo"), out var idDispositivo) &&
                context.RequestServices.GetService<IDispositivoPushRepository>() is { } dispositivos)
            {
                try
                {
                    foreach (var idCuenta in cuentas)
                        if (await dispositivos.DesactivarDeCuentaAsync(idCuenta, idDispositivo, cancellationToken)) break;
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    // The session is already revoked; the device stays as it was (the app can still DELETE it).
                    loggers.CreateLogger("AlertaLogout").LogWarning("AlertaLogout: no se pudo desactivar el dispositivo push ({Error}).", exception.GetType().Name);
                }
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
            catch (UltimoAdministradorException)
            {
                return Problem(409, "Sos la única persona administradora activa. Asigná el rol Administrador a otra cuenta antes de eliminar la tuya.");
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

        app.MapPost("/api/cuentas/yo/vincular-local", async (VincularLocalRequest request, ClaimsPrincipal principal, ILocalCredentialVerifier local, LoginAttemptThrottle throttle, ICuentaRepository cuentas, AuthAuditService audit, HttpContext context, CancellationToken cancellationToken) =>
        {
            var id = JwtTokenService.CuentaIdFromPrincipal(principal);
            if (string.IsNullOrWhiteSpace(request.Login) || string.IsNullOrEmpty(request.Password)) return Problem(400, "Ingresá el usuario y la contraseña de tu cuenta local.");
            if (throttle.Rejection(context, request.Login) is { } throttled) { audit.Record("AlertaLocalLinkThrottled", login: request.Login, reason: "cuenta:" + id); return throttled; }
            try
            {
                var user = await local.AuthenticateAsync(request.Login, request.Password, cancellationToken);
                if (user is null) { throttle.RecordFailure(context, request.Login); audit.Record("AlertaLocalLinkFailed", login: request.Login, reason: "cuenta:" + id); return Problem(400, "Usuario o contraseña de la cuenta local incorrectos."); }
                throttle.RecordSuccess(request.Login);
                var result = await cuentas.VincularLocalAsync(id, user.Id, cancellationToken);
                switch (result)
                {
                    case VinculoLocalResultado.LocalVinculadaAOtraCuenta: return Problem(409, LocalLinkedElsewhere);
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

        app.MapGet("/api/admin/cuentas", async (string? q, string? rol, int? page, int? pageSize, ICuentaRepository cuentas, CancellationToken cancellationToken) =>
        {
            var currentPage = Math.Max(page ?? 1, 1);
            var size = Math.Clamp(pageSize ?? 50, 1, 200);
            string? filtroRol = null;
            if (!string.IsNullOrWhiteSpace(rol))
            {
                var (roles, invalid) = ParseRoles([rol]);
                if (invalid is not null) return invalid;
                filtroRol = roles![0];
            }
            try
            {
                var result = await cuentas.ListAsync(string.IsNullOrWhiteSpace(q) ? null : q.Trim(), filtroRol, currentPage, size, cancellationToken);
                return Results.Ok(new { data = new { items = result.Items.Select(CuentaDto), total = result.Total, page = result.Page, pageSize = result.PageSize }, meta = new { } });
            }
            catch (SqlException) { return Problem(503, Unavailable); }
        }).RequireAuthorization(ApiAuthentication.AlertaAdministradorPolicy);

        app.MapPatch("/api/admin/cuentas/{id:guid}", async (Guid id, HttpContext context, ClaimsPrincipal principal, ICuentaRepository cuentas, AuthAuditService audit, CancellationToken cancellationToken) =>
        {
            var body = await JsonBody(context.Request, cancellationToken);
            if (body is not { ValueKind: JsonValueKind.Object } obj)
                return Problem(400, "Indicá un objeto JSON con los campos a actualizar.");
            var admin = JwtTokenService.CuentaIdFromPrincipal(principal);
            if (!obj.TryGetProperty("codigoCuadrilla", out var prop))
            {
                try
                {
                    var actual = await cuentas.FindAsync(id, cancellationToken);
                    return actual is null || actual.Estado == EstadosCuenta.Eliminada ? Problem(404, NotFound) : Results.Ok(Envelope(actual));
                }
                catch (SqlException) { return Problem(503, Unavailable); }
            }
            string? codigo;
            if (prop.ValueKind == JsonValueKind.Null) codigo = null;
            else if (prop.ValueKind == JsonValueKind.String)
            {
                codigo = CodigosCuadrilla.Normalizar(prop.GetString());
                if (codigo is null) return Problem(400, CodigoCuadrillaInvalido);
            }
            else return Problem(400, CodigoCuadrillaInvalido);

            try
            {
                var (resultado, cuenta) = await cuentas.SetCodigoCuadrillaAsync(id, codigo, cancellationToken);
                switch (resultado)
                {
                    case ResultadoCodigoCuadrilla.CuentaNoEncontrada: return Problem(404, NotFound);
                    case ResultadoCodigoCuadrilla.SinRolCuadrilla: return Problem(409, SinRolCuadrilla);
                    case ResultadoCodigoCuadrilla.Duplicado: return Problem(409, CodigoCuadrillaDuplicado);
                    case ResultadoCodigoCuadrilla.SinCambios: return Results.Ok(Envelope(cuenta!));
                }
                audit.Record("AlertaCodigoCuadrillaAssigned", login: "cuenta:" + admin, reason: $"cuenta:{id};codigoCuadrilla:{cuenta!.CodigoCuadrilla ?? "null"}");
                return Results.Ok(Envelope(cuenta));
            }
            catch (SqlException) { return Problem(503, Unavailable); }
        }).RequireAuthorization(ApiAuthentication.AlertaAdministradorPolicy);

        app.MapPut("/api/admin/cuentas/{id:guid}/roles", async (Guid id, AsignarRolesRequest request, ClaimsPrincipal principal, ICuentaRepository cuentas, AuthAuditService audit, TimeProvider time, CancellationToken cancellationToken) =>
        {
            var admin = JwtTokenService.CuentaIdFromPrincipal(principal);
            var (roles, invalid) = ParseRoles(request.Roles);
            if (invalid is not null) return invalid;
            if (id == admin && !roles!.Contains(RolesAlerta.Administrador))
                return Problem(409, "No podés quitarte el rol Administrador. Pedíselo a otra persona administradora.");
            try
            {
                var updated = await cuentas.SetRolesAsync(id, roles!, admin, time.GetUtcNow(), cancellationToken);
                if (updated is null) return Problem(404, NotFound);
                audit.Record("AlertaRolesAssigned", login: "cuenta:" + admin, reason: $"cuenta:{id};roles:{string.Join(',', updated.Roles)}");
                return Results.Ok(Envelope(updated));
            }
            catch (UltimoAdministradorException) { return Problem(409, LastAdmin); }
            catch (SqlException) { return Problem(503, Unavailable); }
        }).RequireAuthorization(ApiAuthentication.AlertaAdministradorPolicy);

        app.MapGet("/api/admin/cuentas/{id:guid}/historial-roles", async (Guid id, ICuentaRepository cuentas, CancellationToken cancellationToken) =>
        {
            try
            {
                var historial = await cuentas.HistorialRolesAsync(id, cancellationToken);
                if (historial is null) return Problem(404, NotFound);
                return Results.Ok(new { data = new { items = historial.Select(HistorialDto) }, meta = new { } });
            }
            catch (SqlException) { return Problem(503, Unavailable); }
        }).RequireAuthorization(ApiAuthentication.AlertaAdministradorPolicy);

        // D30: a team member without Google enters /panel with the local account an administrator linked.
        app.MapPut("/api/admin/cuentas/{id:guid}/usuario-local", async (Guid id, VincularUsuarioLocalRequest request, ClaimsPrincipal principal, ILocalUserDirectory directory, ICuentaRepository cuentas, AuthAuditService audit, CancellationToken cancellationToken) =>
        {
            var admin = JwtTokenService.CuentaIdFromPrincipal(principal);
            if (string.IsNullOrWhiteSpace(request.Login)) return Problem(400, "Indicá el usuario local.");
            try
            {
                var user = await directory.FindActiveByLoginAsync(request.Login.Trim(), cancellationToken);
                if (user is null) return Problem(404, "No existe un usuario local activo con ese nombre.");
                var cuenta = await cuentas.FindAsync(id, cancellationToken);
                if (cuenta is null || cuenta.Estado == EstadosCuenta.Eliminada) return Problem(404, NotFound);
                if (!cuenta.Roles.Any(RolesDelEquipo.Contains))
                    return Problem(409, "La cuenta no tiene un rol del equipo. Asignale un rol del equipo antes de vincular su cuenta local.");
                switch (await cuentas.VincularLocalAsync(id, user.Id, cancellationToken))
                {
                    case VinculoLocalResultado.LocalVinculadaAOtraCuenta: return Problem(409, LocalLinkedElsewhere);
                    case VinculoLocalResultado.CuentaVinculadaAOtroLocal: return Problem(409, "La cuenta ya está vinculada a otra cuenta local.");
                    case VinculoLocalResultado.CuentaNoEncontrada: return Problem(404, NotFound);
                }
                audit.Record("AlertaLocalLinkedByAdmin", user.Id, user.Login, reason: $"admin:{admin};cuenta:{id}");
                return Results.Ok(Envelope((await cuentas.FindAsync(id, cancellationToken))!));
            }
            catch (AuthenticationInfrastructureException) { return Problem(503, Unavailable); }
            catch (SqlException) { return Problem(503, Unavailable); }
        }).RequireAuthorization(ApiAuthentication.AlertaAdministradorPolicy);

        app.MapPost("/api/admin/cuentas/local", async (CrearCuentaLocalRequest request, ClaimsPrincipal principal, ILocalUserDirectory directory, ICuentaRepository cuentas, AuthAuditService audit, TimeProvider time, CancellationToken cancellationToken) =>
        {
            var admin = JwtTokenService.CuentaIdFromPrincipal(principal);
            if (string.IsNullOrWhiteSpace(request.Login)) return Problem(400, "Indicá el usuario local.");
            var (roles, invalid) = ParseRoles(request.Roles);
            if (invalid is not null) return invalid;
            if (!roles!.Any(RolesDelEquipo.Contains))
                return Problem(400, SinRolDelEquipo);
            try
            {
                var user = await directory.FindActiveByLoginAsync(request.Login.Trim(), cancellationToken);
                if (user is null) return Problem(404, "No existe un usuario local activo con ese nombre.");
                var (resultado, cuenta) = await cuentas.CrearCuentaLocalAsync(user, roles, admin, time.GetUtcNow(), cancellationToken);
                if (resultado != VinculoLocalResultado.Vinculada || cuenta is null) return Problem(409, LocalLinkedElsewhere);
                audit.Record("AlertaLocalAccountCreated", user.Id, user.Login, reason: $"admin:{admin};cuenta:{cuenta.Id};roles:{string.Join(',', cuenta.Roles)}");
                return Results.Json(Envelope(cuenta), statusCode: StatusCodes.Status201Created);
            }
            catch (AuthenticationInfrastructureException) { return Problem(503, Unavailable); }
            catch (SqlException) { return Problem(503, Unavailable); }
        }).RequireAuthorization(ApiAuthentication.AlertaAdministradorPolicy);

        // T51 (S27): a new team member in one step: the local user with its initial password and the Alerta account
        // linked to it, with email, name and roles. The person enters with that user and password, or with Google using
        // the same verified email (Google takes an account by email only when it is linked to a local user).
        app.MapPost("/api/admin/cuentas/equipo", async (CrearIntegranteRequest request, ClaimsPrincipal principal, ICuentaRepository cuentas, AuthAuditService audit, TimeProvider time, ILogger<GoogleIdTokenValidator> logger, CancellationToken cancellationToken) =>
        {
            var admin = JwtTokenService.CuentaIdFromPrincipal(principal);
            var email = request.Email?.Trim().ToLowerInvariant() ?? "";
            if (email.Length == 0 || !AdministradorEntorno.EmailValido(email, MaxEmailCuenta)) return Problem(400, EmailInvalido);
            var nombre = request.Nombre?.Trim() ?? "";
            if (nombre.Length is 0 or > MaxNombreIntegrante) return Problem(400, NombreInvalido);
            var login = string.IsNullOrWhiteSpace(request.Login) ? email : request.Login.Trim();
            if (!AdministradorInicial.LoginValido(login)) return Problem(400, LoginInvalido);
            if (!AdministradorInicial.ClaveRobusta(request.Password)) return Problem(400, ClaveInvalida);
            string[]? roles = [RolesAlerta.Cuadrilla];
            if (request.Roles is { Length: > 0 })
            {
                (roles, var invalid) = ParseRoles(request.Roles);
                if (invalid is not null) return invalid;
            }
            if (!roles!.Any(RolesDelEquipo.Contains)) return Problem(400, SinRolDelEquipo);
            try
            {
                var (resultado, cuenta, idUsuario) = await cuentas.CrearIntegranteAsync(new NuevoIntegrante(email, nombre, login, request.Password!), roles, admin, time.GetUtcNow(), cancellationToken);
                switch (resultado)
                {
                    case ResultadoIntegrante.LoginExistente: return Problem(409, LoginExistente);
                    case ResultadoIntegrante.EmailExistente: return Problem(409, EmailExistente);
                }
                audit.Record("AlertaTeamMemberCreated", idUsuario, login, reason: $"admin:{admin};cuenta:{cuenta!.Id};roles:{string.Join(',', cuenta.Roles)}");
                return Results.Json(Envelope(cuenta), statusCode: StatusCodes.Status201Created);
            }
            catch (SqlException exception)
            {
                // The exception type only: nothing may carry the password.
                logger.LogError("Team member creation failed in SQL Server ({Tipo}).", exception.GetType().Name);
                return Problem(503, Unavailable);
            }
        }).RequireAuthorization(ApiAuthentication.AlertaAdministradorPolicy);

        return app;
    }

    /// <summary><c>{ "refreshToken": "..." }</c> from the Android app; null for an empty or non-JSON body.</summary>
    private static async Task<string?> RefreshTokenFromBody(HttpRequest request, CancellationToken cancellationToken) =>
        Texto(await JsonBody(request, cancellationToken), "refreshToken");

    /// <summary>A string property of a JSON object; null when absent or not a string.</summary>
    private static string? Texto(JsonElement? body, string name) =>
        body is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>A small JSON body (up to 16 KB); null for an empty, oversized or non-JSON body.</summary>
    private static async Task<JsonElement?> JsonBody(HttpRequest request, CancellationToken cancellationToken)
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
            return document.RootElement.Clone();
        }
        catch (JsonException) { return null; }
    }
}
