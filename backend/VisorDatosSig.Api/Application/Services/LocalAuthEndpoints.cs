using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.IdentityModel.Tokens;

namespace VisorDatosSig.Api;

/// <summary>Verifies a local (water module) login and password. Implemented by <see cref="AuthService"/>.</summary>
public interface ILocalCredentialVerifier
{
    /// <summary>The active local user, or null for unknown login, wrong password or inactive user.</summary>
    /// <exception cref="AuthenticationInfrastructureException">The user store is unavailable.</exception>
    Task<AuthUser?> AuthenticateAsync(string login, string password, CancellationToken cancellationToken);
}

/// <summary>Looks up an active local (water module) user by login, without a password (administrator linking, D30).</summary>
public interface ILocalUserDirectory
{
    /// <exception cref="AuthenticationInfrastructureException">The user store is unavailable.</exception>
    Task<AuthUser?> FindActiveByLoginAsync(string login, CancellationToken cancellationToken);
}

/// <summary>Session endpoints of the local (water module) accounts. Moved out of Program.cs unchanged.</summary>
public static class LocalAuthEndpoints
{
    internal static object Envelope(AuthUser user, IssuedTokens? issued = null) =>
        issued is null
            ? new { data = new { user = new { id = user.Id, login = user.Login, name = user.Name, roles = user.Roles } }, meta = new { } }
            : new
            {
                data = new
                {
                    user = new { id = user.Id, login = user.Login, name = user.Name, roles = user.Roles },
                    accessToken = issued.AccessToken,
                    refreshToken = issued.RefreshToken,
                    expiresAt = issued.AccessExpiresAt
                },
                meta = new { }
            };

    internal const string InvalidCredentialsDetail = "Usuario o contraseña incorrectos, o la cuenta se encuentra inactiva.";

    internal static IResult AuthProblem(string detail = InvalidCredentialsDetail) =>
        Results.Problem(statusCode: 401, title: "Error de autenticación", detail: detail);

    public static IEndpointRouteBuilder MapLocalAuth(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/auth/login", async (LoginRequest request, ILocalCredentialVerifier auth, LoginAttemptThrottle throttle, JwtTokenService tokens, SessionRegistry sessions, AuthAuditService audit, HttpContext context, CancellationToken cancellationToken) =>
        {
            if (string.IsNullOrWhiteSpace(request.Login) || string.IsNullOrEmpty(request.Password)) { audit.Record("LoginFailed", login: request.Login, reason: "invalid_credentials"); return AuthProblem("Debe ingresar su usuario y contraseña."); }
            if (throttle.Rejection(context, request.Login) is { } throttled) { audit.Record("LoginThrottled", login: request.Login, reason: "too_many_failures"); return throttled; }
            AuthUser? user;
            try
            {
                user = await auth.AuthenticateAsync(request.Login, request.Password, cancellationToken);
            }
            catch (AuthenticationInfrastructureException)
            {
                return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Service Unavailable", detail: "Authentication service unavailable.");
            }
            if (user is null) { throttle.RecordFailure(context, request.Login); audit.Record("LoginFailed", login: request.Login, reason: "invalid_credentials_or_inactive"); return AuthProblem(); }
            throttle.RecordSuccess(request.Login);
            var sid = sessions.Create(user.Id);
            audit.Record("LoginSucceeded", user.Id, user.Login);
            var issued = tokens.Issue(user, request.RememberMe, sid);
            AuthCookies.Write(context, issued, request.RememberMe);
            return Results.Ok(Envelope(user, issued));
        }).AllowAnonymous();

        app.MapPost("/api/auth/refresh", (HttpContext context, JwtTokenService tokens, SessionRegistry sessions, AuthAuditService audit) =>
        {
            var raw = context.Request.Cookies[JwtTokenService.RefreshCookie];
            if (string.IsNullOrWhiteSpace(raw)) return AuthProblem();
            try
            {
                var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
                var principal = handler.ValidateToken(raw, tokens.ValidationParameters, out _);
                if (principal.FindFirstValue("token_type") != "refresh") return AuthProblem();
                var user = JwtTokenService.UserFromPrincipal(principal);
                var sid = principal.FindFirstValue("sid");
                if (!sessions.ValidateAndTouch(sid, user.Id, out var expired)) { if (expired) audit.Record("SessionExpired", user.Id); return AuthProblem(); }
                var persistent = principal.FindFirstValue("remember_me") == "true";
                var issued = tokens.Issue(user, persistent, sid!);
                AuthCookies.Write(context, issued, persistent);
                return Results.Ok(Envelope(user, issued));
            }
            catch (SecurityTokenException) { return AuthProblem(); }
            catch (ArgumentException) { return AuthProblem(); }
        }).AllowAnonymous();

        app.MapGet("/api/auth/session", (ClaimsPrincipal principal) => Results.Ok(Envelope(JwtTokenService.UserFromPrincipal(principal)))).RequireAuthorization();
        app.MapGet("/api/auth/me", (ClaimsPrincipal principal) => Results.Ok(Envelope(JwtTokenService.UserFromPrincipal(principal)))).RequireAuthorization();
        app.MapPost("/api/auth/change-password", async (ChangePasswordRequest request, ClaimsPrincipal principal, AuthService auth, AuthAuditService audit, CancellationToken cancellationToken) =>
        {
            if (string.IsNullOrEmpty(request.NewPassword) || request.NewPassword.Length < 8) return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Invalid request", detail: "La nueva contraseña debe tener al menos 8 caracteres.");
            try
            {
                var changed = await auth.ChangePasswordAsync(JwtTokenService.UserFromPrincipal(principal), request.CurrentPassword ?? "", request.NewPassword, cancellationToken);
                if (changed) audit.Record("PasswordChanged", JwtTokenService.UserFromPrincipal(principal).Id);
                return changed ? Results.NoContent() : Results.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Unauthorized", detail: "No se pudo validar la contraseña actual.");
            }
            catch (AuthenticationInfrastructureException)
            {
                return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Service Unavailable", detail: "El servicio de autenticación no está disponible.");
            }
        }).RequireAuthorization();

        app.MapPost("/api/auth/logout", (HttpContext context, SessionRegistry sessions, AuthAuditService audit) =>
        {
            var raw = context.Request.Cookies[JwtTokenService.AccessCookie] ?? context.Request.Cookies[JwtTokenService.RefreshCookie];
            if (!string.IsNullOrWhiteSpace(raw)) { try { var principal = new JwtSecurityTokenHandler { MapInboundClaims = false }.ValidateToken(raw, context.RequestServices.GetRequiredService<JwtTokenService>().ValidationParameters, out _); sessions.Revoke(principal.FindFirstValue("sid")); audit.Record("Logout", int.TryParse(principal.FindFirstValue(JwtRegisteredClaimNames.Sub), out var id) ? id : null); } catch (SecurityTokenException) { } }
            AuthCookies.Delete(context);
            return Results.NoContent();
        }).AllowAnonymous();
        return app;
    }
}
