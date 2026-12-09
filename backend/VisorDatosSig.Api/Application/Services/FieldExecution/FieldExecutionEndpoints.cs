using System.Security.Claims;
using Microsoft.Data.SqlClient;

namespace VisorDatosSig.Api;

public interface IFieldTaskExecutor
{
    /// <summary>True only when the task detail exists and its assignment belongs to <paramref name="idUsuario"/>.</summary>
    Task<bool> IsAssignedToAsync(int idAsignacionDetalle, int idUsuario, CancellationToken cancellationToken);

    /// <summary>Executes the task for its assigned operator; returns null (and changes nothing) for a missing or foreign task.</summary>
    Task<MobileExecutionResult?> ExecuteTaskAsync(int idUsuario, MobileExecutionRequest request, string? fotoUrl, CancellationToken cancellationToken);
}

public static class FieldExecutionEndpoints
{
    public const long MaxPhotoBytes = 20 * 1024 * 1024;

    public static IServiceCollection AddFieldExecution(this IServiceCollection services)
    {
        services.AddSingleton<EvidenceStore>();
        return services;
    }

    private static IResult TaskNotFound() =>
        Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Task not found", detail: "La tarea no existe o no está asignada a tu usuario.");

    public static IEndpointRouteBuilder MapFieldExecution(this IEndpointRouteBuilder app)
    {
        // Mobile clients authenticate with a Bearer token; browser cookie requests are covered by CrossSiteRequestGuard.
        app.MapPost("/api/mobile/ejecutar-corte", async (HttpRequest httpRequest, ClaimsPrincipal principal, IFieldTaskExecutor executionService, EvidenceStore evidence, ILogger<EvidenceStore> logger, CancellationToken cancellationToken) =>
        {
            string? fotoUrl = null;
            try
            {
                if (ReportEndpoints.UserId(principal) is not { } userId) return Results.Unauthorized();
                if (!httpRequest.HasFormContentType)
                    return Results.Problem(statusCode: 400, title: "Bad request", detail: "Se requiere multipart/form-data.");

                var form = await httpRequest.ReadFormAsync(cancellationToken);
                if (!int.TryParse(form["idAsignacionDetalle"], out var idDetalle) ||
                    !double.TryParse(form["latitudEjecucion"], System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var lat) ||
                    !double.TryParse(form["longitudEjecucion"], System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var lon))
                {
                    return Results.Problem(statusCode: 400, title: "Bad request", detail: "Parámetros obligatorios inválidos (idAsignacionDetalle, latitud, longitud).");
                }

                var estado = form["estado"].ToString();
                if (!estado.Equals("Cortado", StringComparison.OrdinalIgnoreCase) &&
                    !estado.Equals("Reconectado", StringComparison.OrdinalIgnoreCase) &&
                    !estado.Equals("Observado", StringComparison.OrdinalIgnoreCase))
                {
                    return Results.Problem(statusCode: 400, title: "Bad request", detail: "El estado debe ser 'Cortado', 'Reconectado' u 'Observado'.");
                }

                var lecturaMedidor = form["lecturaMedidor"].ToString();
                var observacion = form["observacion"].ToString();
                if (estado.Equals("Observado", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(observacion))
                {
                    return Results.Problem(statusCode: 400, title: "Bad request", detail: "El motivo de observación es obligatorio cuando el estado es 'Observado'.");
                }

                SanitizedEvidenceImage? photo = null;
                var file = form.Files.GetFile("foto");
                if (file is not null && file.Length > 0)
                {
                    if (file.Length > MaxPhotoBytes)
                        return Results.Problem(statusCode: 400, title: "Bad request", detail: "La foto de evidencia supera el tamaño máximo de 20 MB.");
                    using var buffer = new MemoryStream((int)file.Length);
                    await file.CopyToAsync(buffer, cancellationToken);
                    photo = EvidenceImage.Sanitize(buffer.ToArray());
                    if (photo is null)
                        return Results.Problem(statusCode: 400, title: "Bad request", detail: "La foto de evidencia debe ser una imagen JPEG, PNG o WebP.");
                }

                if (!await executionService.IsAssignedToAsync(idDetalle, userId, cancellationToken)) return TaskNotFound();

                if (photo is not null) fotoUrl = await evidence.SaveAsync(idDetalle, photo, cancellationToken);
                var executionRequest = new MobileExecutionRequest(idDetalle, estado, lecturaMedidor, observacion, lat, lon);
                var result = await executionService.ExecuteTaskAsync(userId, executionRequest, fotoUrl, cancellationToken);
                if (result is null)
                {
                    if (fotoUrl is not null) evidence.Delete(fotoUrl);
                    return TaskNotFound();
                }
                return Results.Ok(result);
            }
            catch (ArgumentException ex) { DeleteQuietly(evidence, fotoUrl); return Results.Problem(statusCode: 400, title: "Bad request", detail: ErroresPublicos.Detalle(ex, ErroresPublicos.SolicitudInvalida, logger)); }
            catch (SqlException) { DeleteQuietly(evidence, fotoUrl); return Results.Problem(statusCode: 503, title: "Database unavailable", detail: "Error en base de datos al ejecutar corte."); }
        }).DisableAntiforgery().RequireAuthorization();

        app.MapGet("/api/evidencias/{fileName}", (string fileName, EvidenceStore evidence, HttpContext context) =>
        {
            if (evidence.Find(fileName) is not { } stored)
                return Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Evidence not found", detail: "La evidencia no existe.");
            context.Response.Headers.XContentTypeOptions = "nosniff";
            context.Response.Headers.CacheControl = "private, no-store";
            return Results.File(stored.Path, stored.ContentType);
        }).RequireAuthorization();

        return app;
    }

    private static void DeleteQuietly(EvidenceStore evidence, string? fotoUrl)
    {
        if (fotoUrl is null) return;
        try { evidence.Delete(fotoUrl); } catch (IOException) { }
    }
}
