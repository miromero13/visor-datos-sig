using System.Net;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>Retention job (PT-29, V16, D19, §14.2): photos are deleted after 90 days; the incident and its account link stay.</summary>
public sealed class RetencionFotosTests
{
    private const int Bache = 6;
    private static readonly (double Lat, double Lon) Punto = (-17.7801, -63.179);

    [Fact]
    public async Task A_photo_older_than_90_days_is_deleted_and_the_incident_stays_linked_to_its_account_V16()
    {
        await using var host = await NotificacionesHost.StartAsync();
        var (ciudadano, idCuenta) = await host.Incidentes.Ciudadano();
        var (validador, _) = await host.Incidentes.ConRoles(RolesAlerta.Validador);
        var id = await host.Incidentes.ReportarOk(ciudadano, Bache, Punto, descripcion: "Bache grande", foto: TestImages.Jpeg());
        Assert.Equal(HttpStatusCode.OK, (await host.Incidentes.Accion(validador, id, "validar")).StatusCode);
        var antes = host.Incidentes.Incidentes.Get(id)!;
        var archivo = Path.Combine(host.Incidentes.FotosPath, antes.FotoClave!);
        Assert.True(File.Exists(archivo));
        host.Incidentes.Reloj.Now = antes.FechaReporte.AddDays(90).AddSeconds(1);

        var borradas = await host.Retencion.EjecutarAsync();

        Assert.Equal(1, borradas);
        Assert.False(File.Exists(archivo));
        var despues = host.Incidentes.Incidentes.Get(id)!;
        Assert.Equal(antes with { FotoEliminadaEn = host.Incidentes.Reloj.Now }, despues);
        Assert.Equal(idCuenta, despues.IdCuentaReportante);
        Assert.Equal(EstadosIncidente.Validado, despues.Estado);
        var foto = await host.Incidentes.Get(validador, $"/api/incidentes/{id}/foto");
        Assert.Equal(HttpStatusCode.NotFound, foto.StatusCode);
        Assert.Equal("El incidente no tiene foto.", await AlertaHost.Detail(foto));
        var mios = await NotificacionesHost.Data(await host.Incidentes.Get(ciudadano, "/api/incidentes/mios"));
        var propio = Assert.Single(mios.GetProperty("items").EnumerateArray());
        Assert.Equal((id, false), (propio.GetProperty("id").GetGuid(), propio.GetProperty("tieneFoto").GetBoolean()));

        // Idempotent: a second pass finds nothing and changes nothing.
        var marca = despues.FotoEliminadaEn;
        host.Incidentes.Reloj.Now = host.Incidentes.Reloj.Now.AddDays(1);
        Assert.Equal(0, await host.Retencion.EjecutarAsync());
        Assert.Equal(marca, host.Incidentes.Incidentes.Get(id)!.FotoEliminadaEn);
    }

    [Fact]
    public async Task A_photo_of_exactly_90_days_or_less_is_kept()
    {
        await using var host = await NotificacionesHost.StartAsync();
        var (ciudadano, _) = await host.Incidentes.Ciudadano();
        var id = await host.Incidentes.ReportarOk(ciudadano, Bache, Punto, foto: TestImages.Jpeg());
        var incidente = host.Incidentes.Incidentes.Get(id)!;
        host.Incidentes.Reloj.Now = incidente.FechaReporte.AddDays(90).AddSeconds(-1);

        Assert.Equal(0, await host.Retencion.EjecutarAsync());

        Assert.Null(host.Incidentes.Incidentes.Get(id)!.FotoEliminadaEn);
        Assert.True(File.Exists(Path.Combine(host.Incidentes.FotosPath, incidente.FotoClave!)));
    }

    [Fact]
    public async Task A_missing_file_is_not_an_error_and_the_photo_is_still_marked_deleted()
    {
        await using var host = await NotificacionesHost.StartAsync();
        var (ciudadano, _) = await host.Incidentes.Ciudadano();
        var conArchivo = await host.Incidentes.ReportarOk(ciudadano, Bache, Punto, foto: TestImages.Jpeg());
        var sinArchivo = await host.Incidentes.ReportarOk(ciudadano, Bache, Punto, foto: TestImages.Png());
        var sinFoto = await host.Incidentes.ReportarOk(ciudadano, Bache, Punto);
        File.Delete(Path.Combine(host.Incidentes.FotosPath, host.Incidentes.Incidentes.Get(sinArchivo)!.FotoClave!));
        host.Incidentes.Reloj.Now = host.Incidentes.Reloj.Now.AddDays(91);

        Assert.Equal(2, await host.Retencion.EjecutarAsync());

        Assert.Equal(host.Incidentes.Reloj.Now, host.Incidentes.Incidentes.Get(conArchivo)!.FotoEliminadaEn);
        Assert.Equal(host.Incidentes.Reloj.Now, host.Incidentes.Incidentes.Get(sinArchivo)!.FotoEliminadaEn);
        Assert.Null(host.Incidentes.Incidentes.Get(sinFoto)!.FotoEliminadaEn);
        Assert.Empty(Directory.GetFiles(host.Incidentes.FotosPath));
    }

    [Fact]
    public async Task Every_expired_photo_is_handled_even_beyond_one_batch()
    {
        await using var host = await NotificacionesHost.StartAsync(new Dictionary<string, string?> { ["Retencion:LoteMaximo"] = "2", ["RateLimits:Incidentes:PermitLimit"] = "100" });
        var (ciudadano, _) = await host.Incidentes.Ciudadano();
        var ids = new List<Guid>();
        for (var i = 0; i < 5; i++) ids.Add(await host.Incidentes.ReportarOk(ciudadano, Bache, Punto, foto: TestImages.Jpeg()));
        host.Incidentes.Reloj.Now = host.Incidentes.Reloj.Now.AddDays(100);

        Assert.Equal(5, await host.Retencion.EjecutarAsync());

        Assert.All(ids, id => Assert.NotNull(host.Incidentes.Incidentes.Get(id)!.FotoEliminadaEn));
    }

    [Fact]
    public void The_interval_and_batch_come_from_configuration_and_the_period_stays_90_days()
    {
        var options = RetencionOptions.From(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Retencion:IntervaloSegundos"] = "600",
            ["Retencion:LoteMaximo"] = "50"
        }).Build());
        var defaults = RetencionOptions.From(new ConfigurationBuilder().Build());

        Assert.Equal((TimeSpan.FromMinutes(10), 50), (options.Intervalo, options.LoteMaximo));
        Assert.Equal((TimeSpan.FromHours(1), 200), (defaults.Intervalo, defaults.LoteMaximo));
        Assert.Equal(90, RetencionOptions.DiasFotos);
    }
}
