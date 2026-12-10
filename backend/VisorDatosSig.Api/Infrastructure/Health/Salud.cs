using Microsoft.Extensions.DependencyInjection.Extensions;

namespace VisorDatosSig.Api;

public sealed record SaludOptions(TimeSpan LimiteBaseDatos);

/// <summary>
/// <c>GET /healthz</c> (T35, anonymous): the process answers (liveness, always 200 while it runs) plus readiness flags,
/// <c>baseDatos</c> (SQL Server opens a connection within the limit), <c>grafo</c> (a current road graph is loaded) and
/// <c>almacenamiento</c> (the photo store answers: always true on disk; with S3 one listing of at most one key within the
/// limit, T47); <c>listo</c> is all three. No message, version, server name or exception is returned. <c>--healthcheck</c> is the command
/// the API image uses for a Compose healthcheck (the image has no curl or wget). See <c>backend/docs/seguridad.md</c>.
/// </summary>
public static class Salud
{
    public const string Ruta = "/healthz";
    public const string UrlPorDefecto = "http://127.0.0.1:8080/healthz";
    public const string Comando = "--healthcheck";
    public const string Fallo = "Health check failed.";
    public static readonly TimeSpan LimitePorDefecto = TimeSpan.FromSeconds(3);

    public static IServiceCollection AddSalud(this IServiceCollection services, TimeSpan? limiteBaseDatos = null)
    {
        services.TryAddSingleton(new SaludOptions(limiteBaseDatos ?? LimitePorDefecto));
        return services;
    }

    public static IEndpointRouteBuilder MapSalud(this IEndpointRouteBuilder app)
    {
        app.MapGet(Ruta, async (HttpContext context, ISqlConnectionProbe probe, SaludOptions options, IServiceProvider services, CancellationToken cancellationToken) =>
        {
            var baseDatos = await BaseDatosAsync(probe, options.LimiteBaseDatos, cancellationToken);
            var grafo = services.GetService<GrafoVigenteService>()?.Estado is not null;
            var almacenamiento = await AlmacenamientoAsync(services.GetService<IAlmacenArchivos>(), options.LimiteBaseDatos, cancellationToken);
            context.Response.Headers.CacheControl = "no-store";
            return Results.Json(new { estado = "ok", listo = baseDatos && grafo && almacenamiento, baseDatos, grafo, almacenamiento });
        }).AllowAnonymous();
        return app;
    }

    private static async Task<bool> BaseDatosAsync(ISqlConnectionProbe probe, TimeSpan limite, CancellationToken cancellationToken)
    {
        using var corte = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        corte.CancelAfter(limite);
        try
        {
            return (await probe.TestAsync(corte.Token).WaitAsync(limite, cancellationToken)).Succeeded;
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Timeout, missing configuration or any failure: not ready. The probe already logs provider metadata.
            return false;
        }
    }

    private static async Task<bool> AlmacenamientoAsync(IAlmacenArchivos? almacen, TimeSpan limite, CancellationToken cancellationToken)
    {
        if (almacen is null) return true;
        using var corte = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        corte.CancelAfter(limite);
        try
        {
            return await almacen.ListoAsync(corte.Token).WaitAsync(limite, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    /// <summary>The <c>--healthcheck [url]</c> command: exit 0 when <c>/healthz</c> answers 200 within 5 seconds, else 1.</summary>
    public static async Task<int> ComprobarAsync(string url, TextWriter error)
    {
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            using var response = await client.GetAsync(new Uri(url, UriKind.Absolute));
            if (response.IsSuccessStatusCode) return 0;
        }
        catch (Exception)
        {
            // Never print the exception: only the outcome matters to the container runtime.
        }
        await error.WriteLineAsync(Fallo);
        return 1;
    }
}
