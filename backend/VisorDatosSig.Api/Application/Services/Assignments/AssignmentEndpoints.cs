using Microsoft.Data.SqlClient;

namespace VisorDatosSig.Api;

public interface IAssignmentService
{
    Task<IReadOnlyList<OperatorWorkloadDto>> GetOperatorsAsync(CancellationToken cancellationToken);
    Task<CalculateRouteResult> CalculateRouteAsync(CalculateRouteRequest request, CancellationToken cancellationToken);
    Task<int> SaveAssignmentAsync(SaveAssignmentRequest request, CancellationToken cancellationToken);
    Task<IReadOnlyList<AssignmentSummaryDto>> GetAssignmentsAsync(string? tipo, CancellationToken cancellationToken);
    Task<IReadOnlyList<AssignmentDetailItemDto>> GetAssignmentDetailsAsync(int idAsignacion, CancellationToken cancellationToken);
}

public static class AssignmentEndpoints
{
    public static IEndpointRouteBuilder MapAssignmentEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/asignaciones/operadores", async (IAssignmentService assignmentService, ILogger<AssignmentService> logger, CancellationToken cancellationToken) =>
        {
            try { return Results.Ok(await assignmentService.GetOperatorsAsync(cancellationToken)); }
            catch (SqlException ex)
            {
                logger.LogError(ex, "Error al consultar operadores.");
                return DatabaseUnavailable("No se pudieron consultar los operadores.");
            }
        }).RequireAuthorization();

        app.MapPost("/api/asignaciones/calcular-ruta", async (CalculateRouteRequest request, IAssignmentService assignmentService, ILogger<AssignmentService> logger, CancellationToken cancellationToken) =>
        {
            try { return Results.Ok(await assignmentService.CalculateRouteAsync(request, cancellationToken)); }
            catch (ArgumentException ex) { return Results.Problem(statusCode: 400, title: "Bad request", detail: ErroresPublicos.Detalle(ex, ErroresPublicos.SolicitudInvalida, logger)); }
            catch (SqlException ex)
            {
                logger.LogError(ex, "Error al calcular la ruta.");
                return DatabaseUnavailable("No se pudo calcular la ruta.");
            }
        }).RequireAuthorization();

        app.MapPost("/api/asignaciones/guardar", async (SaveAssignmentRequest request, IAssignmentService assignmentService, ILogger<AssignmentService> logger, CancellationToken cancellationToken) =>
        {
            try
            {
                var id = await assignmentService.SaveAssignmentAsync(request, cancellationToken);
                return Results.Created($"/api/asignaciones/{id}", new { idAsignacion = id, message = "Asignación guardada exitosamente." });
            }
            catch (ArgumentException ex) { return Results.Problem(statusCode: 400, title: "Bad request", detail: ErroresPublicos.Detalle(ex, ErroresPublicos.SolicitudInvalida, logger)); }
            catch (SqlException ex)
            {
                logger.LogError(ex, "Error al guardar la asignación.");
                return DatabaseUnavailable("No se pudo guardar la asignación.");
            }
        }).RequireAuthorization();

        app.MapGet("/api/asignaciones", async (string? tipo, IAssignmentService assignmentService, ILogger<AssignmentService> logger, CancellationToken cancellationToken) =>
        {
            try { return Results.Ok(await assignmentService.GetAssignmentsAsync(tipo, cancellationToken)); }
            catch (SqlException ex)
            {
                logger.LogError(ex, "Error al consultar asignaciones.");
                return DatabaseUnavailable("No se pudieron consultar las asignaciones.");
            }
        }).RequireAuthorization();

        app.MapGet("/api/asignaciones/{id:int}/detalles", async (int id, IAssignmentService assignmentService, ILogger<AssignmentService> logger, CancellationToken cancellationToken) =>
        {
            try { return Results.Ok(await assignmentService.GetAssignmentDetailsAsync(id, cancellationToken)); }
            catch (SqlException ex)
            {
                logger.LogError(ex, "Error al consultar los detalles de la asignación.");
                return DatabaseUnavailable("No se pudieron consultar los detalles de la asignación.");
            }
        }).RequireAuthorization();

        return app;
    }

    // SQL Server details (object names, statements, server messages) stay in the log; clients get a fixed message.
    private static IResult DatabaseUnavailable(string detail) =>
        Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Database unavailable", detail: detail);
}
