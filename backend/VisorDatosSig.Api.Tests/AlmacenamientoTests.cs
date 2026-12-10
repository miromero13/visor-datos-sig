using System.Collections.Concurrent;
using System.Net;
using System.Runtime.CompilerServices;
using Amazon.Runtime;
using Amazon.S3;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>In-memory S3 bucket store: no network. Records what the provider sends.</summary>
internal sealed class FakeClienteS3 : IClienteS3
{
    public readonly ConcurrentDictionary<(string Bucket, string Key), (byte[] Contenido, string ContentType)> Objetos = new();
    public bool Accesible = true;
    public Exception? FallaPut;
    public Exception? FallaDelete;
    public int Puts;
    /// <summary>Stores this many bytes fewer than sent (a truncated upload), to test size verification.</summary>
    public int Truncar;

    public Task PutAsync(string bucket, string key, byte[] contenido, string contentType, CancellationToken cancellationToken)
    {
        if (FallaPut is not null) throw FallaPut;
        Interlocked.Increment(ref Puts);
        Objetos[(bucket, key)] = (contenido[..Math.Max(0, contenido.Length - Truncar)], contentType);
        return Task.CompletedTask;
    }

    public Task<ObjetoS3?> GetAsync(string bucket, string key, CancellationToken cancellationToken) =>
        Task.FromResult(Objetos.TryGetValue((bucket, key), out var o) ? new ObjetoS3(o.Contenido, o.ContentType) : null);

    public Task<long?> HeadAsync(string bucket, string key, CancellationToken cancellationToken) =>
        Task.FromResult(Objetos.TryGetValue((bucket, key), out var o) ? (long?)o.Contenido.Length : null);

    public Task DeleteAsync(string bucket, string key, CancellationToken cancellationToken)
    {
        if (FallaDelete is not null) throw FallaDelete;
        Objetos.TryRemove((bucket, key), out _);
        return Task.CompletedTask;
    }

    public async IAsyncEnumerable<string> ListAsync(string bucket, string prefix, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.Yield();
        foreach (var (b, k) in Objetos.Keys.OrderBy(x => x.Key, StringComparer.Ordinal))
            if (b == bucket && k.StartsWith(prefix, StringComparison.Ordinal)) yield return k;
    }

    public Task<bool> BucketAccesibleAsync(string bucket, string prefix, CancellationToken cancellationToken) =>
        Accesible ? Task.FromResult(true) : throw new HttpRequestException("garage down: secret-detail");
}

public sealed class AlmacenamientoOptionsTests
{
    private const string Secreto = "s3cr3t-value-never-logged";

    private static IConfiguration Config(params (string Clave, string? Valor)[] valores)
    {
        var mapa = new Dictionary<string, string?>();
        foreach (var (clave, valor) in valores) mapa[clave] = valor; // a later value overrides an earlier one
        return new ConfigurationBuilder().AddInMemoryCollection(mapa).Build();
    }

    private static (string, string?)[] S3Completo(params (string, string?)[] extra) =>
    [
        ("Almacenamiento:Proveedor", "S3"),
        ("Almacenamiento:S3:Endpoint", "http://garage:3900"),
        ("Almacenamiento:S3:Bucket", "alerta-fotos"),
        ("Almacenamiento:S3:AccessKey", "GKexample"),
        ("Almacenamiento:S3:SecretKey", Secreto),
        .. extra
    ];

    [Fact]
    public void Without_configuration_or_with_empty_values_the_provider_is_disk()
    {
        foreach (var config in new[] { Config(), Config(("Almacenamiento:Proveedor", ""), ("Almacenamiento:S3:Endpoint", "")) })
        {
            var (opciones, error) = AlmacenamientoOptions.Leer(config);
            Assert.Null(error);
            Assert.Equal(ProveedorAlmacenamiento.Disco, opciones!.Proveedor);
            Assert.Null(opciones.S3);
        }
        Assert.Equal(ProveedorAlmacenamiento.Disco, AlmacenamientoOptions.Leer(Config(("Almacenamiento:Proveedor", "disco"))).Opciones!.Proveedor);
    }

    [Fact]
    public void A_complete_S3_configuration_uses_region_garage_and_prefix_alerta_by_default()
    {
        var (opciones, error) = AlmacenamientoOptions.Leer(Config(S3Completo()));
        Assert.Null(error);
        Assert.Equal(ProveedorAlmacenamiento.S3, opciones!.Proveedor);
        Assert.Equal(("http://garage:3900", "garage", "alerta-fotos", "alerta/", "GKexample", Secreto),
            (opciones.S3!.Endpoint, opciones.S3.Region, opciones.S3.Bucket, opciones.S3.Prefijo, opciones.S3.AccessKey, opciones.S3.SecretKey));

        var propio = AlmacenamientoOptions.Leer(Config(S3Completo(("Almacenamiento:S3:Region", "us-east-1"), ("Almacenamiento:S3:Prefijo", "fotos/")))).Opciones!.S3!;
        Assert.Equal(("us-east-1", "fotos/"), (propio.Region, propio.Prefijo));
        Assert.DoesNotContain(Secreto, opciones.ToString());
        Assert.DoesNotContain(Secreto, opciones.S3.ToString());
        Assert.DoesNotContain("GKexample", opciones.S3.ToString());
    }

    [Fact]
    public void An_incomplete_S3_configuration_is_an_error_that_names_the_missing_variables_without_values()
    {
        var (opciones, error) = AlmacenamientoOptions.Leer(Config(("Almacenamiento:Proveedor", "S3"), ("Almacenamiento:S3:Endpoint", "http://garage:3900"), ("Almacenamiento:S3:SecretKey", Secreto)));
        Assert.Null(opciones);
        Assert.Equal("Almacenamiento__Proveedor=S3 necesita la configuración completa del bucket. Faltan: Almacenamiento__S3__Bucket, Almacenamiento__S3__AccessKey.", error);
        Assert.DoesNotContain(Secreto, error);
    }

    [Theory]
    [InlineData("Almacenamiento:Proveedor", "Azure", "Almacenamiento__Proveedor debe ser Disco o S3.")]
    [InlineData("Almacenamiento:S3:Endpoint", "garage:3900", "Almacenamiento__S3__Endpoint debe ser una URL absoluta http o https.")]
    [InlineData("Almacenamiento:S3:Endpoint", "ftp://garage", "Almacenamiento__S3__Endpoint debe ser una URL absoluta http o https.")]
    public void Invalid_values_are_errors(string clave, string valor, string esperado)
    {
        var (opciones, error) = AlmacenamientoOptions.Leer(Config(S3Completo((clave, valor))));
        Assert.Null(opciones);
        Assert.Equal(esperado, error);
    }

    [Fact]
    public void The_FILE_variants_win_and_an_unreadable_file_is_an_error()
    {
        var dir = Directory.CreateTempSubdirectory("alerta-s3-file-");
        try
        {
            var acceso = Path.Combine(dir.FullName, "access");
            var secreto = Path.Combine(dir.FullName, "secret");
            File.WriteAllText(acceso, "GKdesdeArchivo\n");
            File.WriteAllText(secreto, "secreto-desde-archivo\n");
            var s3 = AlmacenamientoOptions.Leer(Config(S3Completo(("Almacenamiento:S3:AccessKey_FILE", acceso), ("Almacenamiento:S3:SecretKey_FILE", secreto)))).Opciones!.S3!;
            Assert.Equal(("GKdesdeArchivo", "secreto-desde-archivo"), (s3.AccessKey, s3.SecretKey));

            var (opciones, error) = AlmacenamientoOptions.Leer(Config(S3Completo(("Almacenamiento:S3:SecretKey_FILE", Path.Combine(dir.FullName, "no-existe")))));
            Assert.Null(opciones);
            Assert.Equal("No se pudo leer el archivo indicado en Almacenamiento__S3__SecretKey_FILE.", error);
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public async Task Startup_validation_writes_one_line_and_fails_only_for_an_invalid_configuration()
    {
        var error = new StringWriter();
        Assert.False(await AlmacenamientoOptions.ValidarInicioAsync(Config(("Almacenamiento:Proveedor", "S3"), ("Almacenamiento:S3:SecretKey", Secreto)), error));
        Assert.StartsWith("Almacenamiento__Proveedor=S3 necesita", error.ToString());
        Assert.DoesNotContain(Secreto, error.ToString());

        var ok = new StringWriter();
        Assert.True(await AlmacenamientoOptions.ValidarInicioAsync(Config(), ok));
        Assert.True(await AlmacenamientoOptions.ValidarInicioAsync(Config(S3Completo()), ok));
        Assert.Equal("", ok.ToString());
    }

    [Fact]
    public void The_AWS_client_uses_path_style_the_custom_endpoint_and_the_region_with_checksums_only_when_required()
    {
        var s3 = AlmacenamientoOptions.Leer(Config(S3Completo(("Almacenamiento:S3:Region", "garage")))).Opciones!.S3!;
        var config = ClienteS3Aws.Config(s3);
        Assert.True(config.ForcePathStyle);
        Assert.StartsWith("http://garage:3900", config.ServiceURL);
        Assert.Equal("garage", config.AuthenticationRegion);
        Assert.Equal(RequestChecksumCalculation.WHEN_REQUIRED, config.RequestChecksumCalculation);
        Assert.Equal(ResponseChecksumValidation.WHEN_REQUIRED, config.ResponseChecksumValidation);

        var put = ClienteS3Aws.Put("alerta-fotos", "alerta/incidentes/x.jpg", [1, 2, 3], "image/jpeg");
        Assert.Equal(("alerta-fotos", "alerta/incidentes/x.jpg", "image/jpeg"), (put.BucketName, put.Key, put.ContentType));
        Assert.Null(put.CannedACL); // objects stay private: served only through the API's authorized endpoints
        Assert.False(put.UseChunkEncoding);
    }
}

public sealed class AlmacenDiscoTests
{
    [Fact]
    public async Task Saves_reads_sizes_lists_and_deletes_files_in_its_folder()
    {
        var dir = Directory.CreateTempSubdirectory("alerta-almacen-");
        try
        {
            var raiz = Path.Combine(dir.FullName, "incidentes"); // created on first save, as before
            IAlmacenArchivos almacen = new AlmacenDisco(raiz);
            Assert.True(await almacen.ListoAsync(default));
            Assert.Null(await almacen.AbrirAsync("incidente_a.jpg", default));
            Assert.False(await almacen.ExisteAsync("incidente_a.jpg", default));
            Assert.Empty(await Listar(almacen, ""));

            await almacen.GuardarAsync("incidente_a.jpg", new MemoryStream([1, 2, 3]), "image/jpeg", default);
            await almacen.GuardarAsync("ejecucion_b.png", new MemoryStream([4, 5]), "image/png", default);

            Assert.Equal([1, 2, 3], File.ReadAllBytes(Path.Combine(raiz, "incidente_a.jpg")));
            if (!OperatingSystem.IsWindows())
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead, File.GetUnixFileMode(Path.Combine(raiz, "incidente_a.jpg")));
            Assert.Equal(new byte[] { 1, 2, 3 }, (await almacen.AbrirAsync("incidente_a.jpg", default))!.Contenido);
            Assert.Equal(3L, await almacen.TamanoAsync("incidente_a.jpg", default));
            Assert.True(await almacen.ExisteAsync("ejecucion_b.png", default));
            Assert.Equal(["ejecucion_b.png", "incidente_a.jpg"], await Listar(almacen, ""));
            Assert.Equal(["incidente_a.jpg"], await Listar(almacen, "incidente_"));
            // Keys are never overwritten on disk (CreateNew), as before.
            await Assert.ThrowsAsync<IOException>(() => almacen.GuardarAsync("incidente_a.jpg", new MemoryStream([9]), "image/jpeg", default));

            await almacen.BorrarAsync("incidente_a.jpg", default);
            await almacen.BorrarAsync("incidente_a.jpg", default); // a missing file is not an error
            Assert.False(File.Exists(Path.Combine(raiz, "incidente_a.jpg")));
            Assert.Null(await almacen.TamanoAsync("incidente_a.jpg", default));
        }
        finally { dir.Delete(recursive: true); }
    }

    [Theory]
    [InlineData("../fuera.jpg")]
    [InlineData("sub/a.jpg")]
    [InlineData("sub\\a.jpg")]
    [InlineData("..")]
    [InlineData("")]
    public async Task Keys_with_paths_are_rejected(string clave)
    {
        var dir = Directory.CreateTempSubdirectory("alerta-almacen-");
        try
        {
            IAlmacenArchivos disco = new AlmacenDisco(dir.FullName);
            IAlmacenArchivos s3 = new AlmacenS3(new FakeClienteS3(), "b", "alerta/incidentes/");
            foreach (var almacen in new[] { disco, s3 })
            {
                await Assert.ThrowsAsync<ArgumentException>(() => almacen.GuardarAsync(clave, new MemoryStream([1]), "image/jpeg", default));
                await Assert.ThrowsAsync<ArgumentException>(() => almacen.AbrirAsync(clave, default));
                await Assert.ThrowsAsync<ArgumentException>(() => almacen.BorrarAsync(clave, default));
            }
        }
        finally { dir.Delete(recursive: true); }
    }

    internal static async Task<List<string>> Listar(IAlmacenArchivos almacen, string prefijo)
    {
        var claves = new List<string>();
        await foreach (var clave in almacen.ListarAsync(prefijo, default)) claves.Add(clave);
        return claves;
    }
}

public sealed class AlmacenS3Tests
{
    [Fact]
    public async Task Objects_go_under_the_prefix_with_their_content_type_and_not_found_is_null()
    {
        var cliente = new FakeClienteS3();
        IAlmacenArchivos almacen = new AlmacenS3(cliente, "alerta-fotos", "alerta/incidentes/");
        Assert.Null(await almacen.AbrirAsync("incidente_a.jpg", default));
        Assert.Null(await almacen.TamanoAsync("incidente_a.jpg", default));

        await almacen.GuardarAsync("incidente_a.jpg", new MemoryStream([1, 2, 3]), "image/jpeg", default);
        await almacen.GuardarAsync("ejecucion_b.png", new MemoryStream([4, 5]), "image/png", default);

        var objeto = cliente.Objetos[("alerta-fotos", "alerta/incidentes/incidente_a.jpg")];
        Assert.Equal("image/jpeg", objeto.ContentType);
        Assert.Equal([1, 2, 3], objeto.Contenido);
        var leido = (await almacen.AbrirAsync("incidente_a.jpg", default))!;
        Assert.Equal([1, 2, 3], leido.Contenido);
        Assert.Equal("image/jpeg", leido.ContentType);
        Assert.Equal(2L, await almacen.TamanoAsync("ejecucion_b.png", default));
        Assert.Equal(["ejecucion_b.png", "incidente_a.jpg"], await AlmacenDiscoTests.Listar(almacen, ""));
        Assert.Equal(["incidente_a.jpg"], await AlmacenDiscoTests.Listar(almacen, "incidente_"));

        await almacen.BorrarAsync("incidente_a.jpg", default);
        await almacen.BorrarAsync("incidente_a.jpg", default);
        Assert.False(await almacen.ExisteAsync("incidente_a.jpg", default));
        Assert.Single(cliente.Objetos);
    }

    [Fact]
    public async Task Readiness_is_false_when_the_bucket_does_not_answer()
    {
        var cliente = new FakeClienteS3();
        IAlmacenArchivos almacen = new AlmacenS3(cliente, "alerta-fotos", "alerta/incidentes/");
        Assert.True(await almacen.ListoAsync(default));
        cliente.Accesible = false;
        Assert.False(await almacen.ListoAsync(default));
    }

    [Fact]
    public async Task A_failed_delete_propagates_so_retention_retries_it()
    {
        var cliente = new FakeClienteS3 { FallaDelete = new AmazonS3Exception("boom") };
        IAlmacenArchivos almacen = new AlmacenS3(cliente, "b", "p/");
        await Assert.ThrowsAsync<AmazonS3Exception>(() => almacen.BorrarAsync("incidente_a.jpg", default));
    }
}

/// <summary>Incident and crew-execution photos through the S3 provider (fake client): upload, read, retention, cleanup.</summary>
public sealed class FotosEnS3Tests
{
    private const int Bache = 6;
    private static readonly (double Lat, double Lon) Punto = (-17.7801, -63.179);

    internal static Dictionary<string, string?> S3 => new()
    {
        ["Almacenamiento:Proveedor"] = "S3",
        ["Almacenamiento:S3:Endpoint"] = "http://garage:3900",
        ["Almacenamiento:S3:Bucket"] = "alerta-fotos",
        ["Almacenamiento:S3:AccessKey"] = "GKexample",
        ["Almacenamiento:S3:SecretKey"] = "secreto",
        ["RateLimits:Incidentes:PermitLimit"] = "100"
    };

    [Fact]
    public async Task An_incident_photo_is_stored_in_the_bucket_served_by_the_endpoint_and_deleted_by_retention()
    {
        var cliente = new FakeClienteS3();
        await using var host = await NotificacionesHost.StartAsync(S3, services: s => s.AddSingleton<IClienteS3>(cliente));
        var (ciudadano, _) = await host.Incidentes.Ciudadano();
        var (validador, _) = await host.Incidentes.ConRoles(RolesAlerta.Validador);
        var id = await host.Incidentes.ReportarOk(ciudadano, Bache, Punto, foto: TestImages.Jpeg());
        var clave = host.Incidentes.Incidentes.Get(id)!.FotoClave!;

        var (bucket, key) = Assert.Single(cliente.Objetos.Keys);
        Assert.Equal(("alerta-fotos", "alerta/incidentes/" + clave), (bucket, key));
        Assert.Equal("image/jpeg", cliente.Objetos[(bucket, key)].ContentType);
        Assert.Empty(Directory.GetFiles(host.Incidentes.FotosPath)); // nothing on disk

        var foto = await host.Incidentes.Get(validador, $"/api/incidentes/{id}/foto");
        Assert.Equal(HttpStatusCode.OK, foto.StatusCode);
        Assert.Equal("image/jpeg", foto.Content.Headers.ContentType?.MediaType);
        Assert.Equal("nosniff", string.Join(",", foto.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal(cliente.Objetos[(bucket, key)].Contenido, await foto.Content.ReadAsByteArrayAsync());
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Incidentes.Get(ciudadano, $"/api/incidentes/{id}/foto")).StatusCode);

        host.Incidentes.Reloj.Now = host.Incidentes.Reloj.Now.AddDays(91);
        Assert.Equal(1, await host.Retencion.EjecutarAsync());
        Assert.Empty(cliente.Objetos);
        Assert.NotNull(host.Incidentes.Incidentes.Get(id)!.FotoEliminadaEn);
    }

    [Fact]
    public async Task When_the_bucket_cannot_delete_retention_keeps_the_mark_for_the_next_pass()
    {
        var cliente = new FakeClienteS3();
        await using var host = await NotificacionesHost.StartAsync(S3, services: s => s.AddSingleton<IClienteS3>(cliente));
        var (ciudadano, _) = await host.Incidentes.Ciudadano();
        var id = await host.Incidentes.ReportarOk(ciudadano, Bache, Punto, foto: TestImages.Jpeg());
        host.Incidentes.Reloj.Now = host.Incidentes.Reloj.Now.AddDays(91);
        cliente.FallaDelete = new AmazonS3Exception("down");

        Assert.Equal(0, await host.Retencion.EjecutarAsync());
        Assert.Null(host.Incidentes.Incidentes.Get(id)!.FotoEliminadaEn);

        cliente.FallaDelete = null;
        Assert.Equal(1, await host.Retencion.EjecutarAsync());
        Assert.Empty(cliente.Objetos);
    }

    [Fact]
    public async Task A_crew_execution_photo_is_stored_in_the_bucket_and_served_to_validators()
    {
        var cliente = new FakeClienteS3();
        await using var host = await CuadrillasHost.StartAsync(services: s => s.AddSingleton<IClienteS3>(cliente), settings: S3);
        var (cuadrilla, idCuadrilla) = await host.Cuadrilla();
        var incidente = await host.IncidenteValidado(CuadrillasHost.SumideroTapado);
        var orden = await host.CrearOk(incidente, idCuadrilla);
        var id = (await CuadrillasHost.Data(await host.Ejecutar(cuadrilla, orden, "clave-1", foto: TestImages.Jpeg()))).GetProperty("ejecucion").GetProperty("id").GetGuid();
        var clave = Assert.Single(host.Datos.EjecucionesSnapshot()).FotoClave!;

        Assert.True(cliente.Objetos.ContainsKey(("alerta-fotos", "alerta/incidentes/" + clave)));
        var foto = await host.Host.Send(HttpMethod.Get, $"/api/cuadrillas/ejecuciones/{id}/foto", await host.Validador());
        Assert.Equal(HttpStatusCode.OK, foto.StatusCode);
        Assert.Equal("image/jpeg", foto.Content.Headers.ContentType?.MediaType);

        // A retry with the same key stores nothing new and removes the retry's photo from the bucket.
        Assert.Equal(HttpStatusCode.OK, (await host.Ejecutar(cuadrilla, orden, "clave-1", foto: TestImages.Jpeg())).StatusCode);
        Assert.Single(cliente.Objetos);
    }

    [Fact]
    public async Task When_the_bucket_rejects_the_upload_the_report_is_not_stored()
    {
        var cliente = new FakeClienteS3 { FallaPut = new AmazonS3Exception("down") };
        await using var host = await IncidentesHost.StartAsync(settings: S3, extra: (s, _) => s.AddSingleton<IClienteS3>(cliente));
        var (ciudadano, _) = await host.Ciudadano();
        var response = await host.Reportar(ciudadano, Bache, Punto, null, TestImages.Jpeg());
        Assert.False(response.IsSuccessStatusCode);
        Assert.Empty(cliente.Objetos);
        var mios = await NotificacionesHost.Data(await host.Get(ciudadano, "/api/incidentes/mios"));
        Assert.Empty(mios.GetProperty("items").EnumerateArray());
    }
}

/// <summary><c>--migrar-archivos-a-s3</c>: copies disk photos to the bucket, idempotent, sizes verified, disk untouched.</summary>
public sealed class MigracionFotosS3Tests
{
    [Fact]
    public async Task Copies_valid_photos_skips_existing_ones_and_never_deletes_disk_files()
    {
        var dir = Directory.CreateTempSubdirectory("alerta-migracion-");
        try
        {
            var a = $"incidente_{Guid.NewGuid():N}_{Guid.NewGuid():N}.jpg";
            var b = $"ejecucion_{Guid.NewGuid():N}_{Guid.NewGuid():N}.png";
            File.WriteAllBytes(Path.Combine(dir.FullName, a), TestImages.Jpeg());
            File.WriteAllBytes(Path.Combine(dir.FullName, b), TestImages.Png());
            File.WriteAllText(Path.Combine(dir.FullName, "notas.txt"), "otro");
            var cliente = new FakeClienteS3();
            var destino = new AlmacenS3(cliente, "alerta-fotos", "alerta/incidentes/");

            var primera = await MigracionFotosS3.MigrarAsync(new AlmacenDisco(dir.FullName), destino, default);
            Assert.Equal(new ResultadoMigracion(Copiadas: 2, YaEstaban: 0, Fallidas: 0, Ignorados: 1), primera);
            Assert.Equal("image/jpeg", cliente.Objetos[("alerta-fotos", "alerta/incidentes/" + a)].ContentType);
            Assert.Equal("image/png", cliente.Objetos[("alerta-fotos", "alerta/incidentes/" + b)].ContentType);
            Assert.Equal(TestImages.Png(), cliente.Objetos[("alerta-fotos", "alerta/incidentes/" + b)].Contenido);

            var segunda = await MigracionFotosS3.MigrarAsync(new AlmacenDisco(dir.FullName), destino, default);
            Assert.Equal(new ResultadoMigracion(0, 2, 0, 1), segunda);
            Assert.Equal(2, cliente.Puts);
            Assert.Equal(3, Directory.GetFiles(dir.FullName).Length);
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public async Task A_different_size_in_the_bucket_is_copied_again_and_a_truncated_upload_counts_as_failed()
    {
        var dir = Directory.CreateTempSubdirectory("alerta-migracion-");
        try
        {
            var a = $"incidente_{Guid.NewGuid():N}_{Guid.NewGuid():N}.jpg";
            File.WriteAllBytes(Path.Combine(dir.FullName, a), TestImages.Jpeg());
            var cliente = new FakeClienteS3();
            cliente.Objetos[("b", "p/" + a)] = ([1], "image/jpeg");
            var destino = new AlmacenS3(cliente, "b", "p/");

            Assert.Equal(new ResultadoMigracion(1, 0, 0, 0), await MigracionFotosS3.MigrarAsync(new AlmacenDisco(dir.FullName), destino, default));
            Assert.Equal(TestImages.Jpeg(), cliente.Objetos[("b", "p/" + a)].Contenido);

            cliente.Objetos.Clear();
            cliente.Truncar = 1;
            Assert.Equal(new ResultadoMigracion(0, 0, 1, 0), await MigracionFotosS3.MigrarAsync(new AlmacenDisco(dir.FullName), destino, default));
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public async Task The_command_prints_counts_only_and_refuses_an_incomplete_configuration()
    {
        var dir = Directory.CreateTempSubdirectory("alerta-migracion-");
        try
        {
            File.WriteAllBytes(Path.Combine(dir.FullName, $"incidente_{Guid.NewGuid():N}_{Guid.NewGuid():N}.jpg"), TestImages.Jpeg());
            var valores = new Dictionary<string, string?>(FotosEnS3Tests.S3) { ["Incidentes:FotosPath"] = dir.FullName, ["Almacenamiento:Proveedor"] = "Disco" };
            var cliente = new FakeClienteS3();
            var salida = new StringWriter();
            var error = new StringWriter();

            var codigo = await MigracionFotosS3.RunAsync(new ConfigurationBuilder().AddInMemoryCollection(valores).Build(), "/no-usado", salida, error, _ => cliente);

            Assert.Equal(0, codigo);
            Assert.Equal("Migración de fotos a S3: 1 copiadas, 0 ya estaban, 0 fallidas, 0 ignorados.", salida.ToString().Trim());
            Assert.Equal("", error.ToString());
            Assert.DoesNotContain("secreto", salida.ToString());

            valores.Remove("Almacenamiento:S3:Bucket");
            var error2 = new StringWriter();
            Assert.Equal(1, await MigracionFotosS3.RunAsync(new ConfigurationBuilder().AddInMemoryCollection(valores).Build(), "/no-usado", new StringWriter(), error2, _ => cliente));
            Assert.Equal("La migración necesita la configuración completa del bucket. Faltan: Almacenamiento__S3__Bucket.", error2.ToString().Trim());

            cliente.Truncar = 1;
            cliente.Objetos.Clear();
            valores["Almacenamiento:S3:Bucket"] = "alerta-fotos";
            Assert.Equal(1, await MigracionFotosS3.RunAsync(new ConfigurationBuilder().AddInMemoryCollection(valores).Build(), "/no-usado", new StringWriter(), new StringWriter(), _ => cliente));
        }
        finally { dir.Delete(recursive: true); }
    }
}
