using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace VisorDatosSig.Api;

/// <summary>
/// Authentication for both principal types:
/// <list type="bullet">
/// <item>The default JWT bearer scheme: local users of the water module (cookie <c>visor-datos-sig.access</c> or
/// <c>Authorization: Bearer</c>), integer <c>sub</c>, audience <see cref="JwtTokenService.Audience"/>. Unchanged.</item>
/// <item><see cref="AlertaScheme"/>: Alerta Cruceña accounts (cookie <c>alerta-crucena.access</c> or Bearer), GUID
/// <c>sub</c>, <c>principal_type=cuenta</c>, audience <see cref="JwtTokenService.AlertaAudience"/>. Only endpoints whose
/// policy names this scheme accept it, so an account token never reaches a water-module endpoint and vice versa.</item>
/// </list>
/// </summary>
public static class ApiAuthentication
{
    public const string AlertaScheme = "Alerta";
    public const string AlertaCuentaPolicy = "AlertaCuenta";
    public const string AlertaEquipoPolicy = "AlertaEquipo";
    public const string AlertaAdministradorPolicy = "AlertaAdministrador";
    /// <summary>Validador or Administrador: validate, derive, reject and merge incidents (plan §8).</summary>
    public const string AlertaValidadorPolicy = "AlertaValidador";
    /// <summary>Cuadrilla: the crew's own orders and their execution (plan §8, Etapa 7).</summary>
    public const string AlertaCuadrillaPolicy = "AlertaCuadrilla";

    public static IServiceCollection AddApiAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        var sessionRegistry = new SessionRegistry(configuration);
        services.AddSingleton(sessionRegistry);
        // Constructed eagerly so that a missing or short Jwt:SigningKey stops the API at startup.
        var tokenService = new JwtTokenService(configuration, sessionRegistry);
        services.AddSingleton(tokenService);
        services.TryAddSingleton<AuthAuditService>();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
        {
            options.MapInboundClaims = false;
            options.TokenValidationParameters = tokenService.ValidationParameters;
            options.Events = new JwtBearerEvents
            {
                OnMessageReceived = context =>
                {
                    var authHeader = context.Request.Headers.Authorization.ToString();
                    if (!string.IsNullOrWhiteSpace(authHeader) &&
                        authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                    {
                        context.Token = authHeader["Bearer ".Length..].Trim();
                    }
                    else
                    {
                        context.Token = context.Request.Cookies[JwtTokenService.AccessCookie];
                    }
                    return Task.CompletedTask;
                },
                OnTokenValidated = context =>
                {
                    var principal = context.Principal;
                    if (principal?.FindFirstValue("token_type") != "access") { context.Fail("The cookie does not contain an access token."); return Task.CompletedTask; }
                    var sessions = context.HttpContext.RequestServices.GetRequiredService<SessionRegistry>();
                    var audit = context.HttpContext.RequestServices.GetRequiredService<AuthAuditService>();
                    var sid = principal?.FindFirstValue("sid");
                    var expired = false;
                    if (!int.TryParse(principal?.FindFirstValue(JwtRegisteredClaimNames.Sub), out var userId) || !sessions.ValidateAndTouch(sid, userId, out expired))
                    {
                        if (expired) audit.Record("SessionExpired", userId);
                        context.Fail("The session is invalid or expired.");
                    }
                    return Task.CompletedTask;
                },
                OnForbidden = context =>
                {
                    context.HttpContext.RequestServices.GetRequiredService<AuthAuditService>().Record("AccessDenied");
                    return Task.CompletedTask;
                }
            };
        }).AddJwtBearer(AlertaScheme, options =>
        {
            options.MapInboundClaims = false;
            options.TokenValidationParameters = tokenService.AlertaValidationParameters;
            options.Events = new JwtBearerEvents
            {
                OnMessageReceived = context =>
                {
                    var authHeader = context.Request.Headers.Authorization.ToString();
                    if (!string.IsNullOrWhiteSpace(authHeader) && authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                        context.Token = authHeader["Bearer ".Length..].Trim();
                    // WebSockets cannot send headers from the browser: the hub (and only the hub) accepts ?access_token=.
                    else if (context.Request.Path.StartsWithSegments(OperacionHub.Ruta) && !string.IsNullOrEmpty(context.Request.Query["access_token"]))
                        context.Token = context.Request.Query["access_token"].ToString();
                    else
                        context.Token = context.Request.Cookies[JwtTokenService.AlertaAccessCookie];
                    return Task.CompletedTask;
                },
                OnTokenValidated = context =>
                {
                    var principal = context.Principal!;
                    if (principal.FindFirstValue("token_type") != "access" || principal.FindFirstValue(JwtTokenService.PrincipalTypeClaim) != JwtTokenService.CuentaPrincipalType)
                    {
                        context.Fail("The token is not an Alerta Cruceña access token.");
                        return Task.CompletedTask;
                    }
                    var sessions = context.HttpContext.RequestServices.GetRequiredService<SessionRegistry>();
                    if (!Guid.TryParse(principal.FindFirstValue(JwtRegisteredClaimNames.Sub), out var idCuenta) ||
                        !sessions.ValidateAndTouch(principal.FindFirstValue("sid"), SessionRegistry.CuentaSubject(idCuenta), out var expired))
                    {
                        context.Fail("The session is invalid or expired.");
                    }
                    return Task.CompletedTask;
                },
                OnForbidden = context =>
                {
                    context.HttpContext.RequestServices.GetRequiredService<AuthAuditService>().Record("AlertaAccessDenied", reason: context.Request.Path);
                    return Task.CompletedTask;
                }
            };
        });

        services.AddAuthorization(options =>
        {
            options.AddPolicy("Administrator", policy => policy.RequireRole("Administrador"));
            options.AddPolicy(AlertaCuentaPolicy, policy => policy
                .AddAuthenticationSchemes(AlertaScheme)
                .RequireAuthenticatedUser()
                .RequireClaim(JwtTokenService.PrincipalTypeClaim, JwtTokenService.CuentaPrincipalType));
            options.AddPolicy(AlertaEquipoPolicy, policy => policy
                .AddAuthenticationSchemes(AlertaScheme)
                .RequireAuthenticatedUser()
                .RequireClaim(JwtTokenService.PrincipalTypeClaim, JwtTokenService.CuentaPrincipalType)
                .RequireRole(RolesAlerta.Validador, RolesAlerta.Cuadrilla, RolesAlerta.Administrador));
            options.AddPolicy(AlertaValidadorPolicy, policy => policy
                .AddAuthenticationSchemes(AlertaScheme)
                .RequireAuthenticatedUser()
                .RequireClaim(JwtTokenService.PrincipalTypeClaim, JwtTokenService.CuentaPrincipalType)
                .RequireRole(RolesAlerta.Validador, RolesAlerta.Administrador));
            options.AddPolicy(AlertaCuadrillaPolicy, policy => policy
                .AddAuthenticationSchemes(AlertaScheme)
                .RequireAuthenticatedUser()
                .RequireClaim(JwtTokenService.PrincipalTypeClaim, JwtTokenService.CuentaPrincipalType)
                .RequireRole(RolesAlerta.Cuadrilla));
            options.AddPolicy(AlertaAdministradorPolicy, policy => policy
                .AddAuthenticationSchemes(AlertaScheme)
                .RequireAuthenticatedUser()
                .RequireClaim(JwtTokenService.PrincipalTypeClaim, JwtTokenService.CuentaPrincipalType)
                .RequireRole(RolesAlerta.Administrador));
        });
        return services;
    }
}
