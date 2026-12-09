using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace VisorDatosSig.Api;

/// <summary>
/// Request log without query strings (T30). The SignalR hub <c>/hubs/operacion</c> accepts the session as
/// <c>?access_token=</c>, and the ASP.NET Core request lines (category <c>Microsoft.AspNetCore.Hosting.Diagnostics</c>)
/// write the full query string at Information. That category is cut below Warning in code, after the configuration
/// rules, so <c>Logging__LogLevel__*</c> cannot turn it back on. The API writes its own line instead, category
/// <c>VisorDatosSig.Api.RegistroSolicitudes</c>: «HTTP {método} {ruta} respondió {estado} en {ms} ms», with the path only.
/// The access log of the proxy (Traefik) is outside the API: see <c>backend/docs/seguridad.md</c>.
/// </summary>
public static class RegistroSolicitudes
{
    public const string CategoriaAspNetCore = "Microsoft.AspNetCore.Hosting.Diagnostics";

    public static IServiceCollection AddRegistroSolicitudes(this IServiceCollection services)
    {
        services.Configure<LoggerFilterOptions>(options => options.AddFilter(CategoriaAspNetCore, LogLevel.Warning));
        return services;
    }

    public static IApplicationBuilder UseRegistroSolicitudes(this IApplicationBuilder app)
    {
        var logger = app.ApplicationServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(RegistroSolicitudes).FullName!);
        return app.Use(async (context, next) =>
        {
            var inicio = Stopwatch.GetTimestamp();
            var fallo = false;
            try
            {
                await next(context);
            }
            catch
            {
                fallo = true;
                throw;
            }
            finally
            {
                if (logger.IsEnabled(LogLevel.Information))
                    logger.LogInformation("HTTP {Metodo} {Ruta} respondió {Estado} en {Ms:0} ms",
                        context.Request.Method, (context.Request.PathBase + context.Request.Path).ToString(),
                        fallo && !context.Response.HasStarted ? StatusCodes.Status500InternalServerError : context.Response.StatusCode,
                        Stopwatch.GetElapsedTime(inicio).TotalMilliseconds);
            }
        });
    }
}
