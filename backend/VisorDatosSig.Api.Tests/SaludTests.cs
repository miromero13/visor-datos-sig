using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// T35: <c>GET /healthz</c> (anonymous): liveness plus readiness flags for the database and the road graph, without any
/// diagnostic detail; and the <c>--healthcheck</c> command the API image can use (it has no curl or wget).
/// </summary>
public sealed class SaludTests
{
    private sealed class FakeProbe : ISqlConnectionProbe
    {
        public ConnectionTestStatus Estado = ConnectionTestStatus.Connected;
        public Exception? Falla;
        public TimeSpan Demora = TimeSpan.Zero;
        public int Llamadas;

        public async Task<ConnectionTestResult> TestAsync(CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Llamadas);
            if (Demora > TimeSpan.Zero) await Task.Delay(Demora, cancellationToken);
            if (Falla is not null) throw Falla;
            return new(Estado, "Could not connect to SQL Server. private detail");
        }
    }

    private static async Task<(IncidentesHost Host, FakeProbe Probe)> Start(string? grafo = "dos_caminos", TimeSpan? limite = null, FakeClienteS3? s3 = null)
    {
        var probe = new FakeProbe();
        var host = await IncidentesHost.StartAsync(grafo, settings: s3 is null ? null : FotosEnS3Tests.S3, extra: (s, _) =>
        {
            s.AddSingleton<ISqlConnectionProbe>(probe);
            if (s3 is not null) s.AddSingleton<IClienteS3>(s3);
            s.AddSalud(limite);
        }, extraMap: app => app.MapSalud());
        await host.Grafos.RecargarAsync();
        return (host, probe);
    }

    private static async Task<JsonElement> Get(IncidentesHost host, HttpStatusCode esperado = HttpStatusCode.OK)
    {
        var response = await host.Host.Send(HttpMethod.Get, "/healthz");
        Assert.Equal(esperado, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.True(response.Headers.CacheControl?.NoStore);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static string[] Claves(JsonElement body) => body.EnumerateObject().Select(p => p.Name).ToArray();

    [Fact]
    public async Task Anonymous_callers_get_liveness_and_readiness_without_detail()
    {
        var (host, probe) = await Start();
        await using var _ = host;
        var body = await Get(host);
        Assert.Equal(["estado", "listo", "baseDatos", "grafo", "almacenamiento"], Claves(body));
        Assert.Equal(("ok", true, true, true), (body.GetProperty("estado").GetString(), body.GetProperty("listo").GetBoolean(), body.GetProperty("baseDatos").GetBoolean(), body.GetProperty("grafo").GetBoolean()));
        Assert.True(body.GetProperty("almacenamiento").GetBoolean()); // disk provider (default)
        Assert.Equal(1, probe.Llamadas);
    }

    [Fact]
    public async Task An_S3_bucket_that_does_not_answer_is_reported_as_not_ready_without_detail()
    {
        var s3 = new FakeClienteS3();
        var (host, _) = await Start(s3: s3);
        await using var _ = host;
        var body = await Get(host);
        Assert.Equal((true, true), (body.GetProperty("listo").GetBoolean(), body.GetProperty("almacenamiento").GetBoolean()));

        s3.Accesible = false;
        body = await Get(host);
        Assert.Equal((false, true, false), (body.GetProperty("listo").GetBoolean(), body.GetProperty("baseDatos").GetBoolean(), body.GetProperty("almacenamiento").GetBoolean()));
        Assert.DoesNotContain("garage", body.GetRawText());
        Assert.DoesNotContain("secret", body.GetRawText());
    }

    [Fact]
    public async Task The_photo_migration_command_refuses_an_incomplete_S3_configuration()
    {
        var (codigo, salida, error) = await Cli("--migrar-archivos-a-s3");
        Assert.Equal((1, ""), (codigo, salida));
        Assert.Equal("La migración necesita la configuración completa del bucket. Faltan: Almacenamiento__S3__Endpoint, Almacenamiento__S3__Bucket, Almacenamiento__S3__AccessKey, Almacenamiento__S3__SecretKey." + Environment.NewLine, error);
    }

    [Fact]
    public async Task A_database_that_does_not_answer_is_reported_as_not_ready_without_its_message()
    {
        var (host, probe) = await Start();
        await using var _ = host;
        probe.Estado = ConnectionTestStatus.ConnectionFailed;
        var body = await Get(host);
        Assert.Equal(("ok", false, false, true), (body.GetProperty("estado").GetString(), body.GetProperty("listo").GetBoolean(), body.GetProperty("baseDatos").GetBoolean(), body.GetProperty("grafo").GetBoolean()));
        Assert.DoesNotContain("private", body.GetRawText());
        Assert.DoesNotContain("SQL", body.GetRawText());

        probe.Estado = ConnectionTestStatus.MissingConfiguration;
        Assert.False((await Get(host)).GetProperty("baseDatos").GetBoolean());
        probe.Falla = new InvalidOperationException("private detail");
        Assert.False((await Get(host)).GetProperty("baseDatos").GetBoolean());
    }

    [Fact]
    public async Task A_slow_database_check_is_cut_at_the_limit()
    {
        var (host, probe) = await Start(limite: TimeSpan.FromMilliseconds(200));
        await using var _ = host;
        probe.Demora = TimeSpan.FromSeconds(30);
        var inicio = System.Diagnostics.Stopwatch.StartNew();
        var body = await Get(host);
        Assert.False(body.GetProperty("baseDatos").GetBoolean());
        Assert.InRange(inicio.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Without_a_current_road_graph_the_api_is_alive_but_not_ready()
    {
        var (host, _) = await Start(grafo: null);
        await using var __ = host;
        var body = await Get(host);
        Assert.Equal(("ok", false, true, false), (body.GetProperty("estado").GetString(), body.GetProperty("listo").GetBoolean(), body.GetProperty("baseDatos").GetBoolean(), body.GetProperty("grafo").GetBoolean()));
    }

    [Fact]
    public async Task The_healthcheck_command_exits_0_when_the_api_answers_and_1_otherwise()
    {
        var (host, _) = await Start();
        await using (host)
        {
            var url = new Uri(host.BaseAddress, "/healthz").ToString();
            Assert.Equal((0, "", ""), await Cli("--healthcheck", url));
        }
        Assert.Equal((1, "", "Health check failed." + Environment.NewLine), await Cli("--healthcheck", "http://127.0.0.1:9/healthz"));
        Assert.Equal((1, "", "Health check failed." + Environment.NewLine), await Cli("--healthcheck", "not a url"));
    }

    private static async Task<(int, string, string)> Cli(params string[] args)
    {
        var start = new System.Diagnostics.ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        start.ArgumentList.Add(typeof(Program).Assembly.Location);
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = System.Diagnostics.Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await process.WaitForExitAsync(timeout.Token);
        return (process.ExitCode, await stdout, await stderr);
    }
}
