using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// T30: no internal exception text in HTTP responses. Deliberate validation messages (an <see cref="ArgumentException"/>
/// without parameter name, or any exception thrown by the API's own code) still reach the client with the same status;
/// anything else (framework, driver or library text, connection configuration) becomes a fixed Spanish message and the
/// original goes only to the log.
/// </summary>
public sealed class ErroresPublicosTests : IDisposable
{
    private const string Interno = "Keyword not supported: 'server tcp:10.0.0.4,1433;user id'.";
    private readonly string root = Directory.CreateTempSubdirectory("visordatossig-errores-tests-").FullName;

    public void Dispose() => Directory.Delete(root, recursive: true);

    private static readonly object RouteBody = new { tipo = "Corte", cantidad = 1, puntoPartida = new { lat = -17.78, lon = -63.18 } };

    [Theory]
    [MemberData(nameof(Internos))]
    public async Task Assignment_routes_hide_internal_argument_errors_and_log_them(Exception failure)
    {
        var logs = new CapturedLogs();
        var (app, client) = await SecurityTestHost.StartAsync(builder =>
        {
            builder.Services.AddSingleton<IAssignmentService>(new FakeAssignmentService { Failure = failure });
            builder.Logging.AddProvider(logs);
        }, app =>
        {
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapAssignmentEndpoints();
        });
        await using var _ = app;

        var response = await client.SendAsync(new HttpRequestMessage(HttpMethod.Post, "/api/asignaciones/calcular-ruta") { Content = JsonContent.Create(RouteBody) }.As(1));
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var problem = JsonDocument.Parse(body);
        Assert.Equal("Bad request", problem.RootElement.GetProperty("title").GetString());
        Assert.Equal(ErroresPublicos.SolicitudInvalida, problem.RootElement.GetProperty("detail").GetString());
        Assert.DoesNotContain(failure.Message.Split(" (Parameter")[0], body);
        Assert.Contains(failure.Message.Split(" (Parameter")[0], logs.Output);
    }

    public static TheoryData<Exception> Internos => new()
    {
        new ArgumentException(Interno, "keyword"),
        new ArgumentNullException("connectionString"),
        new ArgumentOutOfRangeException("index", "Index was out of range. Must be non-negative and less than the size of the collection.")
    };

    [Fact]
    public async Task GeoIT_execution_keeps_its_400_problem_shape_without_the_internal_text()
    {
        var logs = new CapturedLogs();
        var (app, client) = await SecurityTestHost.StartAsync(builder =>
        {
            builder.Services.AddSingleton<IFieldTaskExecutor>(new FallingFieldTasks(new ArgumentException(Interno, "keyword")));
            builder.Services.AddFieldExecution();
            builder.Logging.AddProvider(logs);
        }, app =>
        {
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapFieldExecution();
        }, contentRoot: root);
        await using var _ = app;

        var form = new MultipartFormDataContent
        {
            { new StringContent("10"), "idAsignacionDetalle" },
            { new StringContent("Cortado"), "estado" },
            { new StringContent("12345"), "lecturaMedidor" },
            { new StringContent(""), "observacion" },
            { new StringContent("-17.7833"), "latitudEjecucion" },
            { new StringContent("-63.1821"), "longitudEjecucion" },
        };
        var response = await client.SendAsync(new HttpRequestMessage(HttpMethod.Post, "/api/mobile/ejecutar-corte") { Content = form }.As(3));
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var problem = JsonDocument.Parse(body);
        Assert.Equal("Bad request", problem.RootElement.GetProperty("title").GetString());
        Assert.Equal(400, problem.RootElement.GetProperty("status").GetInt32());
        Assert.Equal(ErroresPublicos.SolicitudInvalida, problem.RootElement.GetProperty("detail").GetString());
        Assert.DoesNotContain("Keyword", body);
        Assert.Contains("Keyword not supported", logs.Output);
    }

    [Fact]
    public void Deliberate_messages_pass_and_everything_else_gets_the_fallback()
    {
        // A validation message of the API (exact ArgumentException without parameter name).
        Assert.Equal("La cantidad debe ser mayor a cero.", ErroresPublicos.Detalle(new ArgumentException("La cantidad debe ser mayor a cero."), "respaldo"));
        // Thrown by the API's own code: its message is deliberate.
        var propia = Assert.Throws<InvalidOperationException>(() => ProxyForwardedHeaders.Read(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ForwardedHeaders:KnownProxies"] = "no-es-ip" }).Build()));
        Assert.Equal(propia.Message, ErroresPublicos.Detalle(propia, "respaldo"));
        // Not thrown by the API (library, driver, framework).
        Assert.Equal("respaldo", ErroresPublicos.Detalle(new InvalidOperationException("The ConnectionString property has not been initialized."), "respaldo"));
        Assert.Equal("respaldo", ErroresPublicos.Detalle(new ArgumentException(Interno, "keyword"), "respaldo"));
        Assert.Equal("respaldo", ErroresPublicos.Detalle(new InvalidDataException("End of Central Directory record could not be found."), "respaldo"));
        // A missing connection string is configuration, never a client error message.
        Assert.Equal("respaldo", ErroresPublicos.Detalle(new ConexionNoConfiguradaException(), "respaldo"));
    }

    private sealed class FallingFieldTasks(Exception failure) : IFieldTaskExecutor
    {
        public Task<bool> IsAssignedToAsync(int idAsignacionDetalle, int idUsuario, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<MobileExecutionResult?> ExecuteTaskAsync(int idUsuario, MobileExecutionRequest request, string? fotoUrl, CancellationToken cancellationToken) =>
            throw failure;
    }
}
