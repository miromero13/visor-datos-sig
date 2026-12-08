using System.Net.Http.Headers;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace VisorDatosSig.Api;

/// <summary>
/// Google OAuth client IDs accepted as the ID token audience: the Android client and the web client of the same
/// Google Cloud project (§5.3, D40). Read from <c>GoogleAuth:ClientIds</c> as a list or as one comma-separated value
/// (environment variable <c>GoogleAuth__ClientIds</c>). Empty: Google sign-in is disabled (503), the rest of the API works.
/// </summary>
public sealed class GoogleAuthOptions
{
    public IReadOnlyList<string> ClientIds { get; }

    public GoogleAuthOptions(IEnumerable<string> clientIds) =>
        ClientIds = clientIds.Select(id => id.Trim()).Where(id => id.Length > 0).Distinct(StringComparer.Ordinal).ToArray();

    public bool Configured => ClientIds.Count > 0;

    public static GoogleAuthOptions From(IConfiguration configuration)
    {
        var section = configuration.GetSection("GoogleAuth:ClientIds");
        var values = section.GetChildren().Select(child => child.Value).OfType<string>().ToList();
        if (!string.IsNullOrWhiteSpace(section.Value)) values.Add(section.Value);
        return new GoogleAuthOptions(values.SelectMany(value => value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)));
    }
}

/// <summary>Google's token signing keys (JWKS).</summary>
public interface IGoogleSigningKeys
{
    /// <summary>The cached keys; <paramref name="forceRefresh"/> asks for a new download (key rotation), throttled.</summary>
    /// <exception cref="GoogleKeysUnavailableException">The keys could not be downloaded and none are cached.</exception>
    Task<IReadOnlyCollection<SecurityKey>> GetAsync(bool forceRefresh, CancellationToken cancellationToken);
}

public sealed class GoogleKeysUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Downloads Google's JWKS from <see cref="JwksUri"/> and caches it for the <c>Cache-Control: max-age</c> of the response
/// (1 hour without it, between 1 minute and 24 hours). A forced refresh for an unknown <c>kid</c> happens at most once
/// per <see cref="MinimumRefreshInterval"/>, so forged tokens cannot make the API hammer Google; if a download fails the
/// previous keys stay in use.
/// </summary>
public sealed class GoogleJwksSigningKeys(HttpClient http, TimeProvider time) : IGoogleSigningKeys
{
    public const string JwksUri = "https://www.googleapis.com/oauth2/v3/certs";
    public static readonly TimeSpan MinimumRefreshInterval = TimeSpan.FromMinutes(1);
    private readonly SemaphoreSlim gate = new(1, 1);
    private IReadOnlyCollection<SecurityKey> keys = [];
    private DateTimeOffset expiresAt = DateTimeOffset.MinValue;
    private DateTimeOffset lastForcedRefresh = DateTimeOffset.MinValue;

    public async Task<IReadOnlyCollection<SecurityKey>> GetAsync(bool forceRefresh, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        if (keys.Count > 0 && now < expiresAt && !(forceRefresh && now - lastForcedRefresh >= MinimumRefreshInterval)) return keys;
        await gate.WaitAsync(cancellationToken);
        try
        {
            now = time.GetUtcNow();
            var stale = keys.Count == 0 || now >= expiresAt;
            var forced = !stale && forceRefresh && now - lastForcedRefresh >= MinimumRefreshInterval;
            if (!stale && !forced) return keys;
            if (forced) lastForcedRefresh = now;
            try
            {
                using var response = await http.GetAsync(JwksUri, cancellationToken);
                response.EnsureSuccessStatusCode();
                var json = await response.Content.ReadAsStringAsync(cancellationToken);
                var downloaded = new JsonWebKeySet(json).GetSigningKeys();
                if (downloaded.Count == 0) throw new GoogleKeysUnavailableException("Google JWKS has no signing keys.");
                keys = downloaded.ToArray();
                expiresAt = now + CacheLifetime(response.Headers.CacheControl);
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or ArgumentException or GoogleKeysUnavailableException && !cancellationToken.IsCancellationRequested)
            {
                if (keys.Count == 0) throw new GoogleKeysUnavailableException("Google signing keys are unavailable.", exception);
            }
            return keys;
        }
        finally { gate.Release(); }
    }

    private static TimeSpan CacheLifetime(CacheControlHeaderValue? cacheControl)
    {
        var maxAge = cacheControl?.MaxAge ?? TimeSpan.FromHours(1);
        return maxAge < TimeSpan.FromMinutes(1) ? TimeSpan.FromMinutes(1) : maxAge > TimeSpan.FromHours(24) ? TimeSpan.FromHours(24) : maxAge;
    }
}

public enum GoogleTokenError { None, NotConfigured, Invalid, EmailNotVerified, KeysUnavailable }

public sealed record GoogleTokenResult(GoogleIdentity? Identity, GoogleTokenError Error, string? Reason = null);

/// <summary>
/// Validates a Google ID token: RS256 signature against Google's JWKS, issuer <c>accounts.google.com</c> or
/// <c>https://accounts.google.com</c>, audience in <see cref="GoogleAuthOptions.ClientIds"/>, expiry (2 minutes of clock
/// skew), a <c>sub</c>, and <c>email_verified = true</c> with an email.
/// </summary>
public sealed class GoogleIdTokenValidator(IGoogleSigningKeys signingKeys, GoogleAuthOptions options)
{
    public static readonly string[] Issuers = ["accounts.google.com", "https://accounts.google.com"];
    private readonly JsonWebTokenHandler handler = new() { MapInboundClaims = false };

    public async Task<GoogleTokenResult> ValidateAsync(string? idToken, CancellationToken cancellationToken)
    {
        if (!options.Configured) return new(null, GoogleTokenError.NotConfigured);
        if (string.IsNullOrWhiteSpace(idToken) || idToken.Length > 16_384) return new(null, GoogleTokenError.Invalid, "missing_token");

        TokenValidationResult result;
        try
        {
            result = await handler.ValidateTokenAsync(idToken, Parameters(await signingKeys.GetAsync(false, cancellationToken)));
            if (!result.IsValid && result.Exception is SecurityTokenSignatureKeyNotFoundException)
                result = await handler.ValidateTokenAsync(idToken, Parameters(await signingKeys.GetAsync(true, cancellationToken)));
        }
        catch (GoogleKeysUnavailableException) { return new(null, GoogleTokenError.KeysUnavailable); }

        if (!result.IsValid) return new(null, GoogleTokenError.Invalid, result.Exception?.GetType().Name ?? "invalid_token");
        var claims = result.Claims;
        var subject = claims.TryGetValue("sub", out var sub) ? sub?.ToString() : null;
        if (string.IsNullOrWhiteSpace(subject)) return new(null, GoogleTokenError.Invalid, "missing_sub");
        var email = claims.TryGetValue("email", out var emailValue) ? emailValue?.ToString() : null;
        var verified = claims.TryGetValue("email_verified", out var verifiedValue) && verifiedValue switch
        {
            bool flag => flag,
            string text => bool.TryParse(text, out var parsed) && parsed,
            _ => false
        };
        if (!verified || string.IsNullOrWhiteSpace(email)) return new(null, GoogleTokenError.EmailNotVerified, "email_not_verified");
        var name = claims.TryGetValue("name", out var nameValue) ? nameValue?.ToString() : null;
        return new(new GoogleIdentity(subject, email, true, string.IsNullOrWhiteSpace(name) ? null : name), GoogleTokenError.None);
    }

    private TokenValidationParameters Parameters(IReadOnlyCollection<SecurityKey> keys) => new()
    {
        ValidateIssuer = true, ValidIssuers = Issuers,
        ValidateAudience = true, ValidAudiences = options.ClientIds,
        ValidateIssuerSigningKey = true, IssuerSigningKeys = keys,
        RequireSignedTokens = true, RequireExpirationTime = true,
        ValidateLifetime = true, ClockSkew = TimeSpan.FromMinutes(2),
        ValidAlgorithms = [SecurityAlgorithms.RsaSha256]
    };
}
