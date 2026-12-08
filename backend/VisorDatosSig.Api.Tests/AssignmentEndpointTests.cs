using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace VisorDatosSig.Api.Tests;

internal sealed class FakeAssignmentService : IAssignmentService
{
    public Exception? Failure { get; init; }
    public string? LastTipo { get; private set; }
    public SaveAssignmentRequest? Saved { get; private set; }

    private T Run<T>(T value) => Failure is null ? value : throw Failure;

    public Task<IReadOnlyList<OperatorWorkloadDto>> GetOperatorsAsync(CancellationToken cancellationToken) =>
        Task.FromResult(Run<IReadOnlyList<OperatorWorkloadDto>>([new OperatorWorkloadDto(3, "op3", "Operadora Tres", "Operador", 2, 5)]));

    public Task<CalculateRouteResult> CalculateRouteAsync(CalculateRouteRequest request, CancellationToken cancellationToken)
    {
        if (Failure is null && request.Cantidad <= 0) throw new ArgumentException("La cantidad debe ser mayor a cero.");
        return Task.FromResult(Run(new CalculateRouteResult(new { type = "FeatureCollection" }, [new SequencedStopDto(1, 40, 1001, "Medidor", 2, -17.78, -63.18, 120.5, 120.5)], 120.5, 1)));
    }

    public Task<int> SaveAssignmentAsync(SaveAssignmentRequest request, CancellationToken cancellationToken)
    {
        Saved = Run(request);
        return Task.FromResult(7);
    }

    public Task<IReadOnlyList<AssignmentSummaryDto>> GetAssignmentsAsync(string? tipo, CancellationToken cancellationToken)
    {
        LastTipo = tipo;
        return Task.FromResult(Run<IReadOnlyList<AssignmentSummaryDto>>([new AssignmentSummaryDto(7, 3, "Operadora Tres", tipo ?? "Corte", new DateTime(2026, 12, 1), -17.7, -63.1, 1, "Asignada", 0, 0, 1)]));
    }

    public Task<IReadOnlyList<AssignmentDetailItemDto>> GetAssignmentDetailsAsync(int idAsignacion, CancellationToken cancellationToken) =>
        Task.FromResult(Run<IReadOnlyList<AssignmentDetailItemDto>>([new AssignmentDetailItemDto(70, idAsignacion, 40, 1001, "Medidor", 1, "Cortado", "123", null, "/api/evidencias/evidencia_70_0123456789abcdef0123456789abcdef.jpg", -17.78, -63.18, new DateTime(2026, 12, 1, 10, 0, 0), 4.5, -17.78, -63.18)]));
}

public sealed class AssignmentEndpointTests
{
    private const string SqlDetail = "Invalid object name 'dbo.AsignacionDetalles'. SELECT d.IdAsignacionDetalle FROM dbo.AsignacionDetalles";

    private static Task<(WebApplication App, HttpClient Client)> StartAsync(FakeAssignmentService service, CapturedLogs? logs = null) =>
        SecurityTestHost.StartAsync(builder =>
        {
            builder.Services.AddSingleton<IAssignmentService>(service);
            if (logs is not null) builder.Logging.AddProvider(logs);
        }, app =>
        {
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapAssignmentEndpoints();
        });

    private static readonly object RouteBody = new { tipo = "Corte", cantidad = 1, puntoPartida = new { lat = -17.78, lon = -63.18 } };
    private static readonly object SaveBody = new { idUsuario = 3, tipo = "Corte", puntoPartida = new { lat = -17.78, lon = -63.18 }, idsCodigosFijos = new[] { 40 } };

    public static TheoryData<string, string, string> Routes => new()
    {
        { "GET", "/api/asignaciones/operadores", "No se pudieron consultar los operadores." },
        { "POST", "/api/asignaciones/calcular-ruta", "No se pudo calcular la ruta." },
        { "POST", "/api/asignaciones/guardar", "No se pudo guardar la asignación." },
        { "GET", "/api/asignaciones?tipo=Corte", "No se pudieron consultar las asignaciones." },
        { "GET", "/api/asignaciones/7/detalles", "No se pudieron consultar los detalles de la asignación." },
    };

    private static HttpRequestMessage Request(string method, string path)
    {
        var message = new HttpRequestMessage(new HttpMethod(method), path);
        if (method == "POST") message.Content = JsonContent.Create(path.EndsWith("guardar") ? SaveBody : RouteBody);
        return message.As(1);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Sql_failures_return_a_generic_message_and_keep_the_detail_in_the_log(string method, string path, string expectedDetail)
    {
        var logs = new CapturedLogs();
        var (app, client) = await StartAsync(new FakeAssignmentService { Failure = SqlExceptionFactory.Create(SqlDetail) }, logs);
        await using var _ = app;

        var response = await client.SendAsync(Request(method, path));
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain("dbo.", body);
        Assert.DoesNotContain("SELECT", body);
        using var problem = JsonDocument.Parse(body);
        Assert.Equal("Database unavailable", problem.RootElement.GetProperty("title").GetString());
        Assert.Equal(expectedDetail, problem.RootElement.GetProperty("detail").GetString());
        Assert.Contains(SqlDetail, logs.Output);
    }

    [Fact]
    public async Task Operators_still_returns_the_workload_list()
    {
        var (app, client) = await StartAsync(new FakeAssignmentService());
        await using var _ = app;
        var response = await client.SendAsync(Request("GET", "/api/asignaciones/operadores"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var operators = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Operadora Tres", operators[0].GetProperty("nombre").GetString());
        Assert.Equal(2, operators[0].GetProperty("tareasPendientesHoy").GetInt32());
    }

    [Fact]
    public async Task Calculate_route_still_returns_the_route_and_keeps_validation_messages()
    {
        var (app, client) = await StartAsync(new FakeAssignmentService());
        await using var _ = app;
        var ok = await client.SendAsync(Request("POST", "/api/asignaciones/calcular-ruta"));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var route = await ok.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, route.GetProperty("totalParadas").GetInt32());

        var invalid = new HttpRequestMessage(HttpMethod.Post, "/api/asignaciones/calcular-ruta") { Content = JsonContent.Create(new { tipo = "Corte", cantidad = 0, puntoPartida = new { lat = 0, lon = 0 } }) }.As(1);
        var bad = await client.SendAsync(invalid);
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal("La cantidad debe ser mayor a cero.", (await bad.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Save_still_creates_the_assignment()
    {
        var service = new FakeAssignmentService();
        var (app, client) = await StartAsync(service);
        await using var _ = app;
        var response = await client.SendAsync(Request("POST", "/api/asignaciones/guardar"));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("/api/asignaciones/7", response.Headers.Location?.OriginalString);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(7, body.GetProperty("idAsignacion").GetInt32());
        Assert.Equal("Asignación guardada exitosamente.", body.GetProperty("message").GetString());
        Assert.Equal([40], service.Saved!.IdsCodigosFijos);
    }

    [Fact]
    public async Task List_still_filters_by_type()
    {
        var service = new FakeAssignmentService();
        var (app, client) = await StartAsync(service);
        await using var _ = app;
        var response = await client.SendAsync(Request("GET", "/api/asignaciones?tipo=Reconexion"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Reconexion", service.LastTipo);
        Assert.Equal("Reconexion", (await response.Content.ReadFromJsonAsync<JsonElement>())[0].GetProperty("tipoAsignacion").GetString());
    }

    [Fact]
    public async Task Details_still_return_the_stops_of_the_assignment()
    {
        var (app, client) = await StartAsync(new FakeAssignmentService());
        await using var _ = app;
        var response = await client.SendAsync(Request("GET", "/api/asignaciones/7/detalles"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var stop = (await response.Content.ReadFromJsonAsync<JsonElement>())[0];
        Assert.Equal(7, stop.GetProperty("idAsignacion").GetInt32());
        Assert.Equal("Cortado", stop.GetProperty("estado").GetString());
    }

    [Fact]
    public async Task Assignment_routes_still_require_a_session()
    {
        var (app, client) = await StartAsync(new FakeAssignmentService());
        await using var _ = app;
        var response = await client.GetAsync("/api/asignaciones");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
