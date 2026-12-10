using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.IdentityModel.Tokens;
using VisorDatosSig.Api;

if (args.Length > 0 && args[0] == Salud.Comando)
{
    // Compose healthcheck of the API image (no curl or wget in it): GET /healthz on the internal port.
    Environment.ExitCode = await Salud.ComprobarAsync(args.Length > 1 ? args[1] : Salud.UrlPorDefecto, Console.Error);
    return;
}

if (args.Length > 0 && args[0] == AdministradorInicial.Comando)
{
    // One-time first water-module administrator on a database prepared with --migrate-database (T35): the password is
    // one line on standard input, read only after the login is accepted.
    var adminBuilder = WebApplication.CreateBuilder(args.Skip(2).ToArray());
    Environment.ExitCode = await AdministradorInicial.RunAsync(new SqlAdministradorInicialStore(adminBuilder.Configuration),
        args.Length > 1 ? args[1] : null, Console.In.ReadLine, Console.Out, Console.Error);
    return;
}

if (args.Length > 0 && args[0] == MigracionFotosS3.Comando)
{
    // T47: one-off copy of the disk photos (Incidentes__FotosPath) to the S3 bucket (Almacenamiento__S3__*). Idempotent;
    // never deletes disk files; prints counts only.
    var migracionBuilder = WebApplication.CreateBuilder(args.Skip(1).ToArray());
    Environment.ExitCode = await MigracionFotosS3.RunAsync(migracionBuilder.Configuration, migracionBuilder.Environment.ContentRootPath, Console.Out, Console.Error);
    return;
}

if (args.Length > 0 && args[0] == "--migrate-database")
{
    string? specificScript = null;
    string? customPath = null;
    int? commandTimeout = null;

    for (var i = 1; i < args.Length; i++)
    {
        var arg = args[i];
        if (arg.Equals("--timeout", StringComparison.OrdinalIgnoreCase) ||
            arg.Equals("--command-timeout", StringComparison.OrdinalIgnoreCase))
        {
            if (i + 1 < args.Length && int.TryParse(args[i + 1], out var parsedTimeout))
            {
                commandTimeout = parsedTimeout;
                i++;
            }
        }
        else if (arg.StartsWith("--timeout=", StringComparison.OrdinalIgnoreCase))
        {
            if (int.TryParse(arg["--timeout=".Length..], out var parsedTimeout))
                commandTimeout = parsedTimeout;
        }
        else if (arg.StartsWith("--command-timeout=", StringComparison.OrdinalIgnoreCase))
        {
            if (int.TryParse(arg["--command-timeout=".Length..], out var parsedTimeout))
                commandTimeout = parsedTimeout;
        }
        else if (arg.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
        {
            specificScript = arg;
        }
        else
        {
            customPath = arg;
        }
    }

    var scriptsPath = DatabaseScriptPath.Find(customPath);
    if (scriptsPath is null)
    {
        Console.Error.WriteLine("Database migration failed: ScriptDatabase directory was not found. Pass its path as the optional argument.");
        Environment.ExitCode = 1;
        return;
    }
    var migrationBuilder = WebApplication.CreateBuilder(args);
    var runner = new DatabaseScriptRunner(migrationBuilder.Configuration);
    var result = await runner.RunAsync(scriptsPath, specificScript, commandTimeout);
    (result.Succeeded ? Console.Out : Console.Error).WriteLine(result.Message);
    if (!result.Succeeded) Environment.ExitCode = 1;
    return;
}

var containerMode = ContainerDatabaseSettings.Mode(args);
ContainerDatabaseSettings? containerSettings = null;
if (containerMode is not null)
{
    if (args.Skip(1).SequenceEqual(new[] { "--help" }))
    {
        Console.WriteLine("--container-api: start API with runtime MSSQL_SA_PASSWORD and Jwt__SigningKey (>=32 UTF-8 bytes).");
        Console.WriteLine("--container-bootstrap: initialize a fresh internal VisorDatosSIG database once; requires MSSQL_SA_PASSWORD and SIG_BOOTSTRAP_ADMIN_PASSWORD (>=16 characters, upper/lower/digit/symbol); optional SIG_BOOTSTRAP_ADMIN_USERNAME (default sig-admin; admin, Juan and Pedro are reserved); refuses unmarked existing databases; on a marked database applies only the pending idempotent scripts (11+) recorded in dbo.ScriptsAplicados.");
        return;
    }
    try
    {
        containerSettings = ContainerDatabaseSettings.Create(Environment.GetEnvironmentVariable, containerMode == "--container-api");
        containerSettings.Apply(Environment.SetEnvironmentVariable);
        if (containerMode == "--container-bootstrap")
        {
            if (args.Length != 1) throw new InvalidOperationException();
            await using var database = new ContainerDatabaseSql(containerSettings);
            Environment.ExitCode = await ContainerDatabaseBootstrap.RunAsync(database, Console.Error);
            return;
        }
        args = args.Skip(1).ToArray();
    }
    catch (Exception)
    {
        Console.Error.WriteLine("Container startup refused or failed.");
        Environment.ExitCode = 1;
        return;
    }
}

try
{
var builder = WebApplication.CreateBuilder(args);
containerSettings?.ApplyConfiguration(builder.Configuration);
// T47: Almacenamiento__Proveedor=S3 with an incomplete or invalid bucket configuration stops the API with one fixed line.
if (!await AlmacenamientoOptions.ValidarInicioAsync(builder.Configuration, Console.Error))
{
    Environment.ExitCode = 1;
    return;
}
builder.Services.AddAntiforgery();
builder.Services.AddMapResponseCompression();
builder.Services.AddApiCors(builder.Configuration, builder.Environment);
builder.Services.AddSingleton<ISqlConnectionProbe, SqlServerConnectionProbe>();
builder.Services.AddSingleton<AuthService>();
builder.Services.AddSingleton<ILocalCredentialVerifier>(sp => sp.GetRequiredService<AuthService>());
builder.Services.AddSingleton<AuthAuditService>();
builder.Services.AddScoped<ShapefileMigrationService>();
builder.Services.AddScoped<LayerQueryService>();
builder.Services.AddScoped<SearchQueryService>();
builder.Services.AddScoped<UserManagementService>();
builder.Services.AddSingleton<RoadNetworkGraphService>();
builder.Services.AddScoped<AssignmentService>();
builder.Services.AddScoped<IAssignmentService>(sp => sp.GetRequiredService<AssignmentService>());
builder.Services.AddScoped<TrackingAndExecutionService>();
builder.Services.AddScoped<IFieldTaskExecutor>(sp => sp.GetRequiredService<TrackingAndExecutionService>());
builder.Services.AddFieldExecution();
builder.Services.AddCustomReports();
builder.Services.AddApiAuthentication(builder.Configuration);
builder.Services.AddAlertaCuentas(builder.Configuration);
builder.Services.AddAccountRateLimiting(builder.Configuration);
// T30: client address/scheme from trusted proxies only (Traefik) and a request log without query strings (hub token).
builder.Services.AddProxyForwardedHeaders(builder.Configuration);
builder.Services.AddRegistroSolicitudes();
builder.Services.AddAlertaRuteo(builder.Configuration);
builder.Services.AddAlertaIncidentes(builder.Configuration);
builder.Services.AddAlertaNotificaciones(builder.Configuration);
builder.Services.AddAlertaCuadrillas();
builder.Services.AddAlertaAnalisis(builder.Configuration);
builder.Services.AddAlertaLluvia(builder.Configuration);
builder.Services.AddAlertaSala(builder.Configuration);
builder.Services.AddAlertaMetricas();
builder.Services.AddSalud();
builder.Services.AddAdministradorEntorno();
var app = builder.Build();
// T35 (S12): first administrator from ADMIN_EMAIL + ADMIN_PASSWORD (or ADMIN_PASSWORD_FILE). An incomplete or weak
// configuration, or a failed creation, stops the API with one fixed line; an existing account is never changed.
if (!await AdministradorEntorno.AplicarAsync(app.Services, Console.Error))
{
    Environment.ExitCode = 1;
    return;
}
// First: everything after it (CORS, the cross-site guard, authentication, login throttling, rate limits, logs) sees the client.
app.UseProxyForwardedHeaders();
app.UseRegistroSolicitudes();
app.UseCors(ApiOrigins.CorsPolicy);
app.UseCrossSiteRequestGuard();
app.UseAntiforgery();
app.UseAuthentication();
app.UseAuthorization();
// After authorization so that endpoints authorized with the Alerta scheme expose the account to the per-account limiter.
app.UseRateLimiter();
app.UseMapResponseCompression();
// WebSockets for the SignalR hub /hubs/operacion (Alerta Cruceña, Etapa 5).
app.UseWebSockets();

app.MapSalud();
app.MapLocalAuth();
app.MapAlertaCuentas();
app.MapAlertaRuteo();
app.MapAlertaIncidentes();
app.MapAlertaNotificaciones();
app.MapAlertaCuadrillas();
app.MapAlertaAnalisis();
app.MapAlertaLluvia();
app.MapAlertaSala();
app.MapAlertaMetricas();

app.MapPost("/api/migrations/validate", async ([FromForm] IFormFileCollection files, ShapefileMigrationService migration, CancellationToken cancellationToken) =>
{
    try
    {
        var result = await migration.ValidateAsync(files, cancellationToken);
        return result.Valid ? Results.Ok(result) : Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Shapefile validation failed", detail: string.Join(" ", result.Errors), extensions: new Dictionary<string, object?> { ["validation"] = result });
    }
    catch (OperationCanceledException) { return Results.Problem(statusCode: 400, title: "Validation cancelled"); }
}).DisableAntiforgery().RequireAuthorization("Administrator");

app.MapPost("/api/migrations/execute", async ([FromForm] IFormFileCollection files, [FromForm] string mode, ShapefileMigrationService migration, RoadNetworkGraphService roadGraphService, ClaimsPrincipal principal, AuthAuditService audit, ILogger<Program> logger, CancellationToken cancellationToken) =>
{
    try
    {
        var user = JwtTokenService.UserFromPrincipal(principal);
        var result = await migration.ExecuteAsync(files, mode, user.Id, cancellationToken);
        roadGraphService.InvalidateCache();
        audit.Record("ShapefileMigrationCompleted", user.Id, reason: mode);
        return Results.Ok(result);
    }
    catch (ArgumentException ex) { return Results.Problem(statusCode: 400, title: "Invalid migration request", detail: ErroresPublicos.Detalle(ex, ErroresPublicos.SolicitudInvalida, logger)); }
    catch (InvalidDataException ex) { return Results.Problem(statusCode: 400, title: "Shapefile validation failed", detail: ErroresPublicos.Detalle(ex, ErroresPublicos.SolicitudInvalida, logger)); }
    catch (OperationCanceledException) { audit.Record("ShapefileMigrationCancelled"); return Results.Problem(statusCode: 400, title: "Migration cancelled"); }
    catch (SqlException exception)
    {
        logger.LogError(exception, "Shapefile migration failed in SQL Server. Mode={Mode}", mode);
        audit.Record("ShapefileMigrationFailed", reason: $"sql:{exception.Number}");
        return Results.Problem(statusCode: StatusCodes.Status502BadGateway, title: "Migration database error", detail: "La base de datos rechazó la migración. Revisá la consola del backend para ver el detalle técnico.");
    }
    catch (Exception exception)
    {
        logger.LogError(exception, "Shapefile migration failed before completion. Mode={Mode}", mode);
        audit.Record("ShapefileMigrationFailed", reason: exception.GetType().Name);
        return Results.Problem(statusCode: 500, title: "Migration failed", detail: "La migración no pudo completarse. Revisá la consola del backend para ver el detalle técnico.");
    }
}).DisableAntiforgery().RequireAuthorization("Administrator");

app.MapGet("/api/layers", (LayerQueryService layers) => Results.Ok(layers.Catalog())).RequireAuthorization();
app.MapGet("/api/search", async (string layer, string? q, int? page, int? pageSize, string? sortBy, string? sortDirection, HttpRequest request, SearchQueryService search, ILogger<Program> logger, CancellationToken cancellationToken) =>
{
    try
    {
        var filters = request.Query.Where(x => !new[] { "layer", "q", "page", "pageSize", "sortBy", "sortDirection" }.Contains(x.Key, StringComparer.OrdinalIgnoreCase)).ToDictionary(x => x.Key, x => (string?)x.Value.ToString(), StringComparer.OrdinalIgnoreCase);
        return Results.Ok(await search.SearchAsync(layer, q, page ?? 1, pageSize, sortBy, sortDirection, filters, cancellationToken));
    }
    catch (KeyNotFoundException) { return Results.Problem(statusCode: 404, title: "Layer not found"); }
    catch (ArgumentException ex) { return Results.Problem(statusCode: 400, title: "Invalid search query", detail: ErroresPublicos.Detalle(ex, ErroresPublicos.SolicitudInvalida, logger)); }
    catch (SqlException exception)
    {
        logger.LogError(exception, "Search query failed in SQL Server. Layer={Layer} Page={Page} PageSize={PageSize}", layer, page ?? 1, pageSize ?? SearchQueryService.DefaultPageSize);
        return Results.Problem(statusCode: 503, title: "Search data unavailable", detail: "No se pudieron consultar los resultados.");
    }
}).RequireAuthorization();
app.MapGet("/api/search/options/via-types", async (SearchQueryService search, CancellationToken cancellationToken) =>
{
    try { return Results.Ok(new { data = new { values = await search.GetViaTypesAsync(cancellationToken) } }); }
    catch (SqlException) { return Results.Problem(statusCode: 503, title: "Search options unavailable", detail: "No se pudieron consultar las opciones de vías."); }
}).RequireAuthorization();
app.MapGet("/api/layers/{layer}/geojson", async (string layer, string? bbox, int? limit, int? estado, string? nombre, int? afterId, bool? minimal, LayerQueryService query, ILogger<Program> logger, CancellationToken cancellationToken) =>
{
    try { return Results.Ok(await query.GeoJsonAsync(layer, bbox, limit, cancellationToken, estado, nombre, afterId, minimal == true)); }
    catch (KeyNotFoundException) { return Results.Problem(statusCode: 404, title: "Layer not found"); }
    catch (ArgumentException ex) { return Results.Problem(statusCode: 400, title: "Invalid layer query", detail: ErroresPublicos.Detalle(ex, ErroresPublicos.SolicitudInvalida, logger)); }
    catch (SqlException) { return Results.Problem(statusCode: 503, title: "Layer data unavailable", detail: "No se pudieron consultar las capas geográficas."); }
}).RequireAuthorization();
app.MapGet("/api/layers/{layer}/extent", async (string layer, LayerQueryService query, CancellationToken cancellationToken) =>
{
    try { var extent = await query.ExtentAsync(layer, cancellationToken); return extent is null ? Results.Problem(statusCode: 404, title: "Layer extent not found") : Results.Ok(extent); }
    catch (KeyNotFoundException) { return Results.Problem(statusCode: 404, title: "Layer not found"); }
    catch (SqlException) { return Results.Problem(statusCode: 503, title: "Layer data unavailable", detail: "No se pudo consultar la extensión de la capa."); }
}).RequireAuthorization();
app.MapGet("/api/layers/{layer}/{id:int}", async (string layer, int id, LayerQueryService query, CancellationToken cancellationToken) =>
{
    try { var feature = await query.DetailAsync(layer, id, cancellationToken); return feature is null ? Results.Problem(statusCode: 404, title: "Feature not found") : Results.Ok(feature); }
    catch (KeyNotFoundException) { return Results.Problem(statusCode: 404, title: "Layer not found"); }
    catch (SqlException) { return Results.Problem(statusCode: 503, title: "Layer data unavailable", detail: "No se pudo consultar el elemento geográfico."); }
}).RequireAuthorization();

app.MapGet("/api/dashboard/summary", async (LayerQueryService query, CancellationToken cancellationToken) =>
{
    try { return Results.Ok(await query.DashboardSummaryAsync(cancellationToken)); }
    catch (SqlException) { return Results.Problem(statusCode: 503, title: "Dashboard data unavailable", detail: "No se pudieron consultar los datos del dashboard."); }
}).RequireAuthorization();

app.MapReportExports();
app.MapCustomReports();

app.MapPost("/api/shapefile-sources/analyze", ([FromForm] IFormFileCollection files) =>
{
    var layers = ShapefileSourceAnalyzer.Analyze(files.Select(file => file.FileName));
    return Results.Ok(new { layers });
}).DisableAntiforgery().RequireAuthorization();

app.MapPost("/api/sql-connection/test", async (ISqlConnectionProbe probe, CancellationToken cancellationToken) =>
{
    var result = await probe.TestAsync(cancellationToken);
    var status = result.Status switch
    {
        ConnectionTestStatus.Connected => StatusCodes.Status200OK,
        ConnectionTestStatus.MissingConfiguration => StatusCodes.Status503ServiceUnavailable,
        _ => StatusCodes.Status502BadGateway
    };
    return Results.Json(new { status = result.Status.ToString(), message = result.Message }, statusCode: status);
}).RequireAuthorization("Administrator");

// Endpoints de Gestión de Usuarios y Roles (Sólo Administrador)
app.MapGet("/api/users", async (UserManagementService userService, CancellationToken cancellationToken) =>
{
    try { return Results.Ok(await userService.GetUsersAsync(cancellationToken)); }
    catch (SqlException) { return Results.Problem(statusCode: 503, title: "Database unavailable", detail: "No se pudieron consultar los usuarios."); }
}).RequireAuthorization("Administrator");

app.MapPost("/api/users", async (CreateUserRequest request, UserManagementService userService, ILogger<Program> logger, CancellationToken cancellationToken) =>
{
    try
    {
        var created = await userService.CreateUserAsync(request, cancellationToken);
        return Results.Created($"/api/users/{created?.Id}", created);
    }
    catch (ArgumentException ex) { return Results.Problem(statusCode: 400, title: "Bad request", detail: ErroresPublicos.Detalle(ex, ErroresPublicos.SolicitudInvalida, logger)); }
    catch (InvalidOperationException ex) { return Results.Problem(statusCode: 409, title: "Conflict", detail: ErroresPublicos.Detalle(ex, ErroresPublicos.Conflicto, logger)); }
    catch (SqlException) { return Results.Problem(statusCode: 503, title: "Database unavailable", detail: "Error al crear el usuario."); }
}).RequireAuthorization("Administrator");

app.MapPut("/api/users/{id:int}", async (int id, UpdateUserRequest request, UserManagementService userService, ILogger<Program> logger, CancellationToken cancellationToken) =>
{
    try
    {
        var updated = await userService.UpdateUserAsync(id, request, cancellationToken);
        return updated ? Results.NoContent() : Results.NotFound();
    }
    catch (ArgumentException ex) { return Results.Problem(statusCode: 400, title: "Bad request", detail: ErroresPublicos.Detalle(ex, ErroresPublicos.SolicitudInvalida, logger)); }
    catch (SqlException) { return Results.Problem(statusCode: 503, title: "Database unavailable", detail: "Error al actualizar el usuario."); }
}).RequireAuthorization("Administrator");

app.MapPatch("/api/users/{id:int}/status", async (int id, UpdateUserStatusRequest request, UserManagementService userService, CancellationToken cancellationToken) =>
{
    try
    {
        var updated = await userService.UpdateUserStatusAsync(id, request.Activo, cancellationToken);
        return updated ? Results.NoContent() : Results.NotFound();
    }
    catch (SqlException) { return Results.Problem(statusCode: 503, title: "Database unavailable", detail: "Error al actualizar el estado del usuario."); }
}).RequireAuthorization("Administrator");

app.MapGet("/api/roles", async (UserManagementService userService, CancellationToken cancellationToken) =>
{
    try { return Results.Ok(await userService.GetRolesAsync(cancellationToken)); }
    catch (SqlException) { return Results.Problem(statusCode: 503, title: "Database unavailable", detail: "No se pudieron consultar los roles."); }
}).RequireAuthorization("Administrator");

app.MapPost("/api/roles", async (CreateRoleRequest request, UserManagementService userService, ILogger<Program> logger, CancellationToken cancellationToken) =>
{
    try
    {
        var created = await userService.CreateRoleAsync(request, cancellationToken);
        return Results.Created($"/api/roles/{created?.Id}", created);
    }
    catch (ArgumentException ex) { return Results.Problem(statusCode: 400, title: "Bad request", detail: ErroresPublicos.Detalle(ex, ErroresPublicos.SolicitudInvalida, logger)); }
    catch (InvalidOperationException ex) { return Results.Problem(statusCode: 409, title: "Conflict", detail: ErroresPublicos.Detalle(ex, ErroresPublicos.Conflicto, logger)); }
    catch (SqlException) { return Results.Problem(statusCode: 503, title: "Database unavailable", detail: "Error al crear el rol."); }
}).RequireAuthorization("Administrator");

app.MapPut("/api/roles/{id:int}", async (int id, UpdateRoleRequest request, UserManagementService userService, ILogger<Program> logger, CancellationToken cancellationToken) =>
{
    try
    {
        var updated = await userService.UpdateRoleAsync(id, request, cancellationToken);
        return updated ? Results.NoContent() : Results.NotFound();
    }
    catch (ArgumentException ex) { return Results.Problem(statusCode: 400, title: "Bad request", detail: ErroresPublicos.Detalle(ex, ErroresPublicos.SolicitudInvalida, logger)); }
    catch (SqlException) { return Results.Problem(statusCode: 503, title: "Database unavailable", detail: "Error al actualizar el rol."); }
}).RequireAuthorization("Administrator");

// Endpoints de Asignaciones y Ruteo con Dijkstra
app.MapAssignmentEndpoints();

app.MapGet("/api/mobile/mis-asignaciones", async (ClaimsPrincipal principal, AssignmentService assignmentService, CancellationToken cancellationToken) =>
{
    try
    {
        var user = JwtTokenService.UserFromPrincipal(principal);
        return Results.Ok(await assignmentService.GetOperatorActiveAssignmentsAsync(user.Id, cancellationToken));
    }
    catch (SqlException) { return Results.Problem(statusCode: 503, title: "Database unavailable", detail: "Error al consultar asignaciones del operador."); }
}).RequireAuthorization();

// Endpoints de Monitoreo y Telemetría
app.MapGet("/api/monitoreo/recorridos", async (int? idUsuario, int? idAsignacion, DateTime? fecha, TrackingAndExecutionService trackingService, CancellationToken cancellationToken) =>
{
    try { return Results.Ok(await trackingService.GetTrackingHistoryAsync(idUsuario, idAsignacion, fecha, cancellationToken)); }
    catch (SqlException) { return Results.Problem(statusCode: 503, title: "Database unavailable", detail: "Error al consultar telemetría."); }
}).RequireAuthorization();

app.MapPost("/api/mobile/tracking", async (HttpRequest request, ClaimsPrincipal principal, TrackingAndExecutionService trackingService, ILogger<Program> logger, CancellationToken cancellationToken) =>
{
    try
    {
        var user = JwtTokenService.UserFromPrincipal(principal);
        using var doc = await System.Text.Json.JsonDocument.ParseAsync(request.Body, cancellationToken: cancellationToken);
        var options = new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true };

        if (doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Array)
        {
            var points = System.Text.Json.JsonSerializer.Deserialize<List<IngestTrackingPointDto>>(doc.RootElement.GetRawText(), options) ?? [];
            await trackingService.IngestTrackingBatchAsync(user.Id, points, cancellationToken);
        }
        else if (doc.RootElement.TryGetProperty("points", out var pointsProp) && pointsProp.ValueKind == System.Text.Json.JsonValueKind.Array)
        {
            var points = System.Text.Json.JsonSerializer.Deserialize<List<IngestTrackingPointDto>>(pointsProp.GetRawText(), options) ?? [];
            await trackingService.IngestTrackingBatchAsync(user.Id, points, cancellationToken);
        }
        else
        {
            var point = System.Text.Json.JsonSerializer.Deserialize<IngestTrackingPointDto>(doc.RootElement.GetRawText(), options)
                ?? throw new ArgumentException("Payload de telemetría inválido.");
            await trackingService.IngestTrackingAsync(user.Id, point, cancellationToken);
        }

        return Results.Accepted();
    }
    catch (System.Text.Json.JsonException) { return Results.Problem(statusCode: 400, title: "Bad request", detail: "JSON de telemetría inválido."); }
    catch (ArgumentException ex) { return Results.Problem(statusCode: 400, title: "Bad request", detail: ErroresPublicos.Detalle(ex, ErroresPublicos.SolicitudInvalida, logger)); }
    catch (SqlException) { return Results.Problem(statusCode: 503, title: "Database unavailable", detail: "Error al registrar posición."); }
}).RequireAuthorization();

app.MapFieldExecution();

app.Run();
}
catch (Exception) when (containerMode is not null)
{
    Console.Error.WriteLine("Container startup refused or failed.");
    Environment.ExitCode = 1;
}

public sealed record LoginRequest(string Login, string Password, bool RememberMe);
public sealed record ChangePasswordRequest(string? CurrentPassword, string? NewPassword);
public partial class Program;
