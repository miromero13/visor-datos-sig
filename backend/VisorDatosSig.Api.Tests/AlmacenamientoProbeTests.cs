using Microsoft.Extensions.Configuration;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>Independent-verifier probes for T47 (S25): traversal on both providers, no credentials in the startup error, empty migration.</summary>
public sealed class AlmacenamientoProbeTests
{
    private static IConfiguration Config(params (string, string?)[] v) =>
        new ConfigurationBuilder().AddInMemoryCollection(v.ToDictionary(x => x.Item1, x => x.Item2)).Build();

    [Theory]
    [InlineData("../../etc/passwd")]
    [InlineData("..\\otra.jpg")]
    [InlineData("carpeta/foto.jpg")]
    public async Task Traversal_variants_in_the_key_are_rejected_by_both_providers(string clave)
    {
        var dir = Directory.CreateTempSubdirectory("alerta-probe-");
        try
        {
            IAlmacenArchivos disco = new AlmacenDisco(dir.FullName);
            IAlmacenArchivos s3 = new AlmacenS3(new FakeClienteS3(), "b", "alerta/incidentes/");
            await Assert.ThrowsAnyAsync<ArgumentException>(() => disco.GuardarAsync(clave, new MemoryStream([1]), "image/jpeg", default));
            await Assert.ThrowsAnyAsync<ArgumentException>(() => s3.GuardarAsync(clave, new MemoryStream([1]), "image/jpeg", default));
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public async Task Startup_validation_error_never_contains_endpoint_or_credentials_when_only_the_bucket_is_missing()
    {
        var error = new StringWriter();
        var ok = await AlmacenamientoOptions.ValidarInicioAsync(Config(
            ("Almacenamiento:Proveedor", "S3"),
            ("Almacenamiento:S3:Endpoint", "http://garage.internal:3900"),
            ("Almacenamiento:S3:AccessKey", "AKIAEXPUESTA"),
            ("Almacenamiento:S3:SecretKey", "VALOR-DE-PRUEBA-NO-REAL")), error);
        Assert.False(ok);
        var text = error.ToString();
        Assert.DoesNotContain("VALOR-DE-PRUEBA-NO-REAL", text);
        Assert.DoesNotContain("AKIAEXPUESTA", text);
        Assert.DoesNotContain("garage.internal", text);
    }

    [Fact]
    public async Task Migration_with_no_disk_files_reports_all_zero_counts()
    {
        var dir = Directory.CreateTempSubdirectory("alerta-migracion-vacia-");
        try
        {
            var resultado = await MigracionFotosS3.MigrarAsync(new AlmacenDisco(dir.FullName), new AlmacenS3(new FakeClienteS3(), "b", "p/"), default);
            Assert.Equal(new ResultadoMigracion(0, 0, 0, 0), resultado);
        }
        finally { dir.Delete(recursive: true); }
    }
}
