using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>In-memory stand-in for the assignment tables: task id -> owner, state and stored evidence URL.</summary>
internal sealed class FakeFieldTasks : IFieldTaskExecutor
{
    public ConcurrentDictionary<int, (int Owner, string Estado, string? Foto)> Tasks { get; } = new();
    public int Executions;

    public Task<bool> IsAssignedToAsync(int idAsignacionDetalle, int idUsuario, CancellationToken cancellationToken) =>
        Task.FromResult(Tasks.TryGetValue(idAsignacionDetalle, out var task) && task.Owner == idUsuario);

    public Task<MobileExecutionResult?> ExecuteTaskAsync(int idUsuario, MobileExecutionRequest request, string? fotoUrl, CancellationToken cancellationToken)
    {
        if (!Tasks.TryGetValue(request.IdAsignacionDetalle, out var task) || task.Owner != idUsuario)
            return Task.FromResult<MobileExecutionResult?>(null);
        Interlocked.Increment(ref Executions);
        Tasks[request.IdAsignacionDetalle] = (task.Owner, request.Estado, fotoUrl ?? task.Foto);
        return Task.FromResult<MobileExecutionResult?>(new MobileExecutionResult(true, "Ejecución registrada exitosamente y validada geográficamente.", 4.2, false));
    }
}

public sealed class FieldExecutionEndpointTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("visordatossig-evidence-tests-").FullName;
    private string EvidenceDirectory => Path.Combine(root, "uploads", "evidencias");

    public void Dispose() => Directory.Delete(root, recursive: true);

    private string[] StoredFiles() => Directory.Exists(EvidenceDirectory) ? Directory.GetFiles(EvidenceDirectory) : [];

    private Task<(WebApplication App, HttpClient Client)> StartAsync(FakeFieldTasks tasks) =>
        SecurityTestHost.StartAsync(builder =>
        {
            builder.Services.AddSingleton<IFieldTaskExecutor>(tasks);
            builder.Services.AddFieldExecution();
        }, app =>
        {
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapFieldExecution();
        }, contentRoot: root);

    private static FakeFieldTasks TaskOwnedBy(int owner)
    {
        var tasks = new FakeFieldTasks();
        tasks.Tasks[10] = (owner, "Pendiente", null);
        return tasks;
    }

    private static HttpRequestMessage Execute(int userId, int idDetalle = 10, string estado = "Cortado", (byte[] Content, string FileName, string ContentType)? photo = null)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(idDetalle.ToString()), "idAsignacionDetalle" },
            { new StringContent(estado), "estado" },
            { new StringContent("12345"), "lecturaMedidor" },
            { new StringContent(""), "observacion" },
            { new StringContent("-17.7833"), "latitudEjecucion" },
            { new StringContent("-63.1821"), "longitudEjecucion" },
        };
        if (photo is { } p)
        {
            var file = new ByteArrayContent(p.Content);
            file.Headers.ContentType = new MediaTypeHeaderValue(p.ContentType);
            form.Add(file, "foto", p.FileName);
        }
        return new HttpRequestMessage(HttpMethod.Post, "/api/mobile/ejecutar-corte") { Content = form }.As(userId);
    }

    [Fact]
    public async Task An_operator_cannot_execute_a_task_assigned_to_someone_else()
    {
        var tasks = TaskOwnedBy(owner: 1);
        var (app, client) = await StartAsync(tasks);
        await using var _ = app;

        var response = await client.SendAsync(Execute(userId: 2, photo: (TestImages.Jpeg(), "foto.jpg", "image/jpeg")));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("La tarea no existe o no está asignada a tu usuario.", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString());
        Assert.Equal((1, "Pendiente", (string?)null), tasks.Tasks[10]);
        Assert.Equal(0, tasks.Executions);
        Assert.Empty(StoredFiles());
    }

    [Fact]
    public async Task A_missing_task_returns_not_found_without_storing_evidence()
    {
        var tasks = TaskOwnedBy(owner: 1);
        var (app, client) = await StartAsync(tasks);
        await using var _ = app;
        var response = await client.SendAsync(Execute(userId: 1, idDetalle: 99, photo: (TestImages.Png(), "foto.png", "image/png")));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(StoredFiles());
    }

    [Fact]
    public async Task The_assigned_operator_still_executes_the_task()
    {
        var tasks = TaskOwnedBy(owner: 1);
        var (app, client) = await StartAsync(tasks);
        await using var _ = app;

        var response = await client.SendAsync(Execute(userId: 1, estado: "Reconectado"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(body.GetProperty("succeeded").GetBoolean());
        Assert.Equal("Ejecución registrada exitosamente y validada geográficamente.", body.GetProperty("message").GetString());
        Assert.Equal(4.2, body.GetProperty("distanciaDesvioMetros").GetDouble());
        Assert.False(body.GetProperty("alertaUbicacion").GetBoolean());
        Assert.Equal("Reconectado", tasks.Tasks[10].Estado);
    }

    [Fact]
    public async Task Existing_validation_messages_are_unchanged()
    {
        var (app, client) = await StartAsync(TaskOwnedBy(owner: 1));
        await using var _ = app;
        var response = await client.SendAsync(Execute(userId: 1, estado: "Observado"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("El motivo de observación es obligatorio cuando el estado es 'Observado'.", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString());
    }

    public static TheoryData<string, byte[], string> HostileUploads => new()
    {
        { "pagina.html", Encoding.UTF8.GetBytes("<html><script>alert(document.cookie)</script></html>"), "text/html" },
        { "foto.jpg", Encoding.UTF8.GetBytes("<html><script>alert(document.cookie)</script></html>"), "image/jpeg" },
        { "foto.svg", Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" onload=\"alert(1)\"/>"), "image/svg+xml" },
        { "foto.png", Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" onload=\"alert(1)\"/>"), "image/png" },
    };

    [Theory]
    [MemberData(nameof(HostileUploads))]
    public async Task Html_and_svg_are_rejected_by_content_not_by_name(string fileName, byte[] content, string contentType)
    {
        var tasks = TaskOwnedBy(owner: 1);
        var (app, client) = await StartAsync(tasks);
        await using var _ = app;

        var response = await client.SendAsync(Execute(userId: 1, photo: (content, fileName, contentType)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("La foto de evidencia debe ser una imagen JPEG, PNG o WebP.", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString());
        Assert.Equal("Pendiente", tasks.Tasks[10].Estado);
        Assert.Empty(StoredFiles());
    }

    [Fact]
    public async Task A_valid_photo_is_stored_by_its_real_type_without_metadata_and_served_only_with_a_session()
    {
        var tasks = TaskOwnedBy(owner: 1);
        var (app, client) = await StartAsync(tasks);
        await using var _ = app;

        var response = await client.SendAsync(Execute(userId: 1, photo: (TestImages.Jpeg(), "captura.html", "text/html")));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var url = tasks.Tasks[10].Foto!;
        Assert.Matches(@"^/api/evidencias/evidencia_10_[0-9a-f]{32}\.jpg$", url);
        var stored = Assert.Single(StoredFiles());
        Assert.Equal(Path.GetFileName(url), Path.GetFileName(stored));
        var bytes = await File.ReadAllBytesAsync(stored);
        Assert.False(TestImages.Contains(bytes, TestImages.GpsMarker));
        Assert.False(TestImages.Contains(bytes, TestImages.XmpMarker));

        var anonymous = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        var download = await client.SendAsync(new HttpRequestMessage(HttpMethod.Get, url).As(3));
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal("image/jpeg", download.Content.Headers.ContentType?.MediaType);
        Assert.Equal("nosniff", download.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal(bytes, await download.Content.ReadAsByteArrayAsync());
    }

    [Theory]
    [InlineData("/api/evidencias/..%2F..%2Fappsettings.json")]
    [InlineData("/api/evidencias/evidencia_10_0123456789abcdef0123456789abcdef.jpg")]
    [InlineData("/api/evidencias/otro.txt")]
    public async Task Unknown_or_unsafe_evidence_names_are_not_found(string path)
    {
        var (app, client) = await StartAsync(TaskOwnedBy(owner: 1));
        await using var _ = app;
        var response = await client.SendAsync(new HttpRequestMessage(HttpMethod.Get, path).As(1));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Legacy_evidence_with_a_non_image_payload_is_never_served()
    {
        var (app, client) = await StartAsync(TaskOwnedBy(owner: 1));
        await using var _ = app;
        Directory.CreateDirectory(EvidenceDirectory);
        const string legacy = "evidencia_10_0123456789abcdef0123456789abcdef.html";
        await File.WriteAllTextAsync(Path.Combine(EvidenceDirectory, legacy), "<script>alert(1)</script>");
        var response = await client.SendAsync(new HttpRequestMessage(HttpMethod.Get, "/api/evidencias/" + legacy).As(1));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
