using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace VisorDatosSig.Api;

public sealed record IssuedTokens(string AccessToken, string RefreshToken, DateTimeOffset AccessExpiresAt, DateTimeOffset RefreshExpiresAt);

/// <summary>Identity carried in an Alerta Cruceña session token.</summary>
public sealed record CuentaSesion(Guid Id, string Nombre, string[] Roles);

/// <summary>
/// Issues the API's own tokens. Water-module (local) tokens use <see cref="Audience"/>; Alerta Cruceña account tokens
/// use <see cref="AlertaAudience"/> and the <c>principal_type=cuenta</c> claim, so neither scheme accepts the other's
/// tokens. Both share the signing key, the lifetimes and the <see cref="SessionRegistry"/>.
/// </summary>
public sealed class JwtTokenService
{
    public const string Issuer = "VisorDatosSIG";
    public const string Audience = "VisorDatosSIG.Web";
    public const string AlertaAudience = "AlertaCrucena.Api";
    public const string AccessCookie = "visor-datos-sig.access";
    public const string RefreshCookie = "visor-datos-sig.refresh";
    public const string AlertaAccessCookie = "alerta-crucena.access";
    public const string AlertaRefreshCookie = "alerta-crucena.refresh";
    public const string PrincipalTypeClaim = "principal_type";
    public const string CuentaPrincipalType = "cuenta";
    private readonly SigningCredentials _credentials;
    private readonly SymmetricSecurityKey _key;
    private readonly SessionRegistry sessions;

    public JwtTokenService(IConfiguration configuration, SessionRegistry sessions)
    {
        this.sessions = sessions;
        var configuredKey = configuration["Jwt:SigningKey"];
        if (string.IsNullOrWhiteSpace(configuredKey) || Encoding.UTF8.GetByteCount(configuredKey) < 32)
            throw new InvalidOperationException("Configuration 'Jwt:SigningKey' is required and must be at least 32 bytes (set Jwt__SigningKey).");
        _key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(configuredKey));
        _credentials = new SigningCredentials(_key, SecurityAlgorithms.HmacSha256);
    }

    public TokenValidationParameters ValidationParameters => Parameters(Audience);

    public TokenValidationParameters AlertaValidationParameters => Parameters(AlertaAudience);

    private TokenValidationParameters Parameters(string audience) => new()
    {
        ValidateIssuer = true, ValidIssuer = Issuer,
        ValidateAudience = true, ValidAudience = audience,
        ValidateIssuerSigningKey = true, IssuerSigningKey = _key,
        ValidateLifetime = true, ClockSkew = TimeSpan.FromSeconds(30),
        NameClaimType = "login", RoleClaimType = ClaimTypes.Role
    };

    public IssuedTokens Issue(AuthUser user, bool rememberMe, string sessionId)
    {
        var now = DateTimeOffset.UtcNow;
        var accessExpiry = now.AddMinutes(15);
        var refreshExpiry = sessionsExpiry(sessionId);
        return new IssuedTokens(Create(user, "access", accessExpiry, rememberMe, sessionId), Create(user, "refresh", refreshExpiry, rememberMe, sessionId), accessExpiry, refreshExpiry);
    }

    public IssuedTokens IssueForCuenta(CuentaSesion cuenta, bool rememberMe, string sessionId)
    {
        var now = DateTimeOffset.UtcNow;
        var accessExpiry = now.AddMinutes(15);
        var refreshExpiry = sessionsExpiry(sessionId);
        return new IssuedTokens(CreateForCuenta(cuenta, "access", accessExpiry, rememberMe, sessionId), CreateForCuenta(cuenta, "refresh", refreshExpiry, rememberMe, sessionId), accessExpiry, refreshExpiry);
    }

    private DateTimeOffset sessionsExpiry(string sessionId) => sessions.Expiry(sessionId);

    public static AuthUser UserFromPrincipal(ClaimsPrincipal principal)
    {
        if (!int.TryParse(principal.FindFirstValue(JwtRegisteredClaimNames.Sub), out var id)) throw new SecurityTokenException("JWT subject is invalid.");
        var login = principal.FindFirstValue("login") ?? throw new SecurityTokenException("JWT login is missing.");
        var name = principal.FindFirstValue("display_name") ?? login;
        return new AuthUser(id, login, name, principal.FindAll(ClaimTypes.Role).Select(c => c.Value).ToArray());
    }

    /// <summary>The Alerta Cruceña account id of a validated account principal.</summary>
    public static Guid CuentaIdFromPrincipal(ClaimsPrincipal principal)
    {
        if (principal.FindFirstValue(PrincipalTypeClaim) != CuentaPrincipalType || !Guid.TryParse(principal.FindFirstValue(JwtRegisteredClaimNames.Sub), out var id))
            throw new SecurityTokenException("The principal is not an Alerta Cruceña account.");
        return id;
    }

    private string Create(AuthUser user, string tokenType, DateTimeOffset expiry, bool rememberMe, string sessionId)
    {
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()), new("sid", sessionId), new("login", user.Login),
            new("display_name", user.Name), new("token_type", tokenType), new("remember_me", rememberMe ? "true" : "false")
        };
        claims.AddRange(user.Roles.Select(role => new Claim(ClaimTypes.Role, role)));
        var token = new JwtSecurityToken(Issuer, Audience, claims, DateTime.UtcNow, expiry.UtcDateTime, _credentials);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private string CreateForCuenta(CuentaSesion cuenta, string tokenType, DateTimeOffset expiry, bool rememberMe, string sessionId)
    {
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, cuenta.Id.ToString("D")), new(PrincipalTypeClaim, CuentaPrincipalType), new("sid", sessionId),
            new("display_name", cuenta.Nombre), new("token_type", tokenType), new("remember_me", rememberMe ? "true" : "false")
        };
        claims.AddRange(cuenta.Roles.Select(role => new Claim(ClaimTypes.Role, role)));
        var token = new JwtSecurityToken(Issuer, AlertaAudience, claims, DateTime.UtcNow, expiry.UtcDateTime, _credentials);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
