namespace VisorDatosSig.Api;

/// <summary>
/// Session cookies are HttpOnly and <c>SameSite=Strict</c>: the web (alerta.devhooh.com) and the API
/// (api-alerta.devhooh.com) are the same site, so browsers still send them on the app's own requests while
/// cross-site requests carry no session. Only an origin listed in <c>CORS_ALLOWED_ORIGINS</c> that is on another
/// site gets <c>SameSite=None</c> (always Secure), and those requests stay behind <see cref="CrossSiteRequestGuard"/>.
/// Cookies are Secure except in Development over plain HTTP.
/// </summary>
public static class AuthCookies
{
    public static CookieOptions Options(HttpContext context)
    {
        var origin = context.Request.Headers.Origin.ToString();
        var origins = context.RequestServices.GetService<ApiOrigins>();
        var development = context.RequestServices.GetService<IHostEnvironment>()?.IsDevelopment() == true;
        var crossSite = origins?.IsAllowed(origin) == true && ApiOrigins.IsCrossSite(origin, context.Request.Host.Host);
        var secure = crossSite || !development || context.Request.IsHttps || origin.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        return new CookieOptions
        {
            HttpOnly = true,
            SameSite = crossSite ? SameSiteMode.None : SameSiteMode.Strict,
            Secure = secure,
            Path = "/"
        };
    }

    public static void Write(HttpContext context, IssuedTokens issued, bool persistent) =>
        Write(context, issued, persistent, JwtTokenService.AccessCookie, JwtTokenService.RefreshCookie);

    /// <summary>Alerta Cruceña account session cookies (same options, own names so both sessions can coexist).</summary>
    public static void WriteAlerta(HttpContext context, IssuedTokens issued, bool persistent) =>
        Write(context, issued, persistent, JwtTokenService.AlertaAccessCookie, JwtTokenService.AlertaRefreshCookie);

    public static void DeleteAlerta(HttpContext context) => Delete(context, JwtTokenService.AlertaAccessCookie, JwtTokenService.AlertaRefreshCookie);

    private static void Write(HttpContext context, IssuedTokens issued, bool persistent, string accessCookie, string refreshCookie)
    {
        var accessOptions = Options(context);
        var refreshOptions = Options(context);
        if (persistent)
        {
            accessOptions.Expires = issued.AccessExpiresAt;
            refreshOptions.Expires = issued.RefreshExpiresAt;
        }
        context.Response.Cookies.Append(accessCookie, issued.AccessToken, accessOptions);
        context.Response.Cookies.Append(refreshCookie, issued.RefreshToken, refreshOptions);
    }

    public static void Delete(HttpContext context) => Delete(context, JwtTokenService.AccessCookie, JwtTokenService.RefreshCookie);

    private static void Delete(HttpContext context, string accessCookie, string refreshCookie)
    {
        var options = Options(context);
        context.Response.Cookies.Delete(accessCookie, options);
        context.Response.Cookies.Delete(refreshCookie, options);
    }
}
