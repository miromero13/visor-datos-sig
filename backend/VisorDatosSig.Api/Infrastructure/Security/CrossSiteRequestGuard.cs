namespace VisorDatosSig.Api;

/// <summary>
/// CSRF defence for cookie-authenticated, state-changing requests (POST, PUT, PATCH, DELETE), including the
/// endpoints that opt out of token antiforgery with <c>.DisableAntiforgery()</c>:
/// <list type="bullet">
/// <item>An <c>Origin</c> header must be the API's own origin or an allowed origin (<see cref="ApiOrigins"/>).</item>
/// <item>Without <c>Origin</c>, a request carrying session cookies (water module or Alerta Cruceña) and no <c>Authorization</c> header must have an
/// allowed <c>Referer</c>.</item>
/// <item>Requests without cookies and without <c>Origin</c> (the Android app with its Bearer token, scripts) pass:
/// they carry no ambient browser credentials.</item>
/// </list>
/// It complements <c>SameSite=Strict</c> session cookies (<see cref="AuthCookies"/>).
/// </summary>
public static class CrossSiteRequestGuard
{
    public static IApplicationBuilder UseCrossSiteRequestGuard(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        var request = context.Request;
        if (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || HttpMethods.IsOptions(request.Method) || HttpMethods.IsTrace(request.Method))
        {
            await next(context);
            return;
        }

        var origins = context.RequestServices.GetRequiredService<ApiOrigins>();
        var origin = request.Headers.Origin.ToString();
        bool trusted;
        if (origin.Length > 0) trusted = origins.IsTrusted(origin, request);
        else if (HasSessionCookie(request) && string.IsNullOrEmpty(request.Headers.Authorization.ToString())) trusted = origins.IsTrusted(request.Headers.Referer.ToString(), request);
        else trusted = true;

        if (!trusted)
        {
            await Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "Cross-site request rejected", detail: "La solicitud proviene de un origen no permitido.").ExecuteAsync(context);
            return;
        }
        await next(context);
    });

    private static bool HasSessionCookie(HttpRequest request) =>
        request.Cookies.ContainsKey(JwtTokenService.AccessCookie) || request.Cookies.ContainsKey(JwtTokenService.RefreshCookie) ||
        request.Cookies.ContainsKey(JwtTokenService.AlertaAccessCookie) || request.Cookies.ContainsKey(JwtTokenService.AlertaRefreshCookie);
}
