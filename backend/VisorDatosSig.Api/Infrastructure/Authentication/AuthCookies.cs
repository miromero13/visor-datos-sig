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

    public static void Write(HttpContext context, IssuedTokens issued, bool persistent)
    {
        var accessOptions = Options(context);
        var refreshOptions = Options(context);
        if (persistent)
        {
            accessOptions.Expires = issued.AccessExpiresAt;
            refreshOptions.Expires = issued.RefreshExpiresAt;
        }
        context.Response.Cookies.Append(JwtTokenService.AccessCookie, issued.AccessToken, accessOptions);
        context.Response.Cookies.Append(JwtTokenService.RefreshCookie, issued.RefreshToken, refreshOptions);
    }

    public static void Delete(HttpContext context)
    {
        var options = Options(context);
        context.Response.Cookies.Delete(JwtTokenService.AccessCookie, options);
        context.Response.Cookies.Delete(JwtTokenService.RefreshCookie, options);
    }
}
