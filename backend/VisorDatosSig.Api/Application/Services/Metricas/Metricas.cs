using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace VisorDatosSig.Api;

/// <summary>
/// Facts of one incident for the metrics (D37): type, state and the times of its transitions. No account, validator,
/// place or text: nothing personal leaves <c>dbo.Incidentes</c>.
/// </summary>
public sealed record HechoIncidente(int IdTipo, string Estado, DateTimeOffset FechaReporte, DateTimeOffset? FechaValidacion, DateTimeOffset? FechaDerivacion, DateTimeOffset? FechaCierre);

/// <summary>Routes requested in the window by channel, engine and result (<c>dbo.RutasSolicitadas</c>, D37).</summary>
public sealed record ConteoRutas(string Canal, string Motor, string Resultado, int Cantidad);

/// <summary>Crew orders assigned in the window by type and state (<c>dbo.OrdenesCuadrilla</c>).</summary>
public sealed record ConteoOrdenes(string Tipo, string Estado, int Cantidad);

public sealed record MetricasCrudas(IReadOnlyList<HechoIncidente> Incidentes, IReadOnlyList<ConteoRutas> Rutas, IReadOnlyList<ConteoOrdenes> Ordenes);

public interface IMetricasRepository
{
    /// <summary>Incidents reported, routes requested and crew orders assigned in [<paramref name="desde"/>, <paramref name="hasta"/>).</summary>
    Task<MetricasCrudas> LeerAsync(DateTimeOffset desde, DateTimeOffset hasta, CancellationToken cancellationToken);
}

/// <summary>
/// Operational metrics of Alerta Cruceña (plan §8 <c>GET /api/admin/metricas</c>, D37, D41, PT-46, PT-49): counts of
/// incidents by state, category and type, the observed hours until validation, derivation and resolution per type
/// (p50 and p90, to recalibrate the default durations), routes requested and crew orders. Only our own data.
/// </summary>
public sealed class MetricasService
{
    /// <summary>
    /// Percentile with linear interpolation between the closest ranks (the same as SQL Server PERCENTILE_CONT);
    /// null without samples.
    /// </summary>
    public static double? Percentil(IReadOnlyList<double> valores, double p)
    {
        if (valores.Count == 0) return null;
        var orden = valores.Order().ToArray();
        var rango = p * (orden.Length - 1);
        var bajo = (int)Math.Floor(rango);
        var alto = (int)Math.Ceiling(rango);
        return orden[bajo] + (rango - bajo) * (orden[alto] - orden[bajo]);
    }

    private static object Medida(IReadOnlyList<double> horas) => new
    {
        muestras = horas.Count,
        p50 = Redondear(Percentil(horas, 0.5)),
        p90 = Redondear(Percentil(horas, 0.9))
    };

    private static double? Redondear(double? valor) => valor is null ? null : Math.Round(valor.Value, 2, MidpointRounding.AwayFromZero);

    private static double[] Horas(IEnumerable<HechoIncidente> hechos, Func<HechoIncidente, DateTimeOffset?> fin) =>
        hechos.Select(h => fin(h) is { } f && f >= h.FechaReporte ? (f - h.FechaReporte).TotalHours : (double?)null)
            .Where(h => h is not null).Select(h => h!.Value).ToArray();

    public object Calcular(DateTimeOffset desde, DateTimeOffset hasta, IReadOnlyList<TipoIncidente> tipos, MetricasCrudas datos)
    {
        var incidentes = datos.Incidentes;
        var categoriaDe = tipos.ToDictionary(t => t.IdTipo, t => t.Categoria);
        var porEstado = new Dictionary<string, int>();
        foreach (var estado in EstadosIncidente.Todos) porEstado[estado] = incidentes.Count(i => i.Estado == estado);
        var ordenesPorEstado = new Dictionary<string, int>();
        foreach (var estado in EstadosOrden.Todos) ordenesPorEstado[estado] = datos.Ordenes.Where(o => o.Estado == estado).Sum(o => o.Cantidad);
        var ordenesPorTipo = new Dictionary<string, int>();
        foreach (var tipo in TiposOrden.Todos) ordenesPorTipo[tipo] = datos.Ordenes.Where(o => o.Tipo == tipo).Sum(o => o.Cantidad);

        return new
        {
            periodo = new { desde, hasta },
            incidentes = new
            {
                total = incidentes.Count,
                porEstado,
                porCategoria = CategoriasIncidente.Todas.Select(c => new
                {
                    categoria = c,
                    nombre = CategoriasIncidente.Nombre(c),
                    cantidad = incidentes.Count(i => categoriaDe.GetValueOrDefault(i.IdTipo) == c)
                }),
                porTipo = tipos.OrderBy(t => t.IdTipo).Select(t =>
                {
                    var delTipo = incidentes.Where(i => i.IdTipo == t.IdTipo).ToArray();
                    return new
                    {
                        idTipo = t.IdTipo,
                        codigo = t.Codigo,
                        nombre = t.Nombre,
                        categoria = t.Categoria,
                        cantidad = delTipo.Length,
                        vigenciaPorDefectoHoras = t.VigenciaPorDefectoHoras,
                        horasHastaValidar = Medida(Horas(delTipo, h => h.FechaValidacion)),
                        horasHastaDerivar = Medida(Horas(delTipo, h => h.FechaDerivacion)),
                        // Resolution only: expired, rejected or merged incidents also close, but they were not resolved.
                        horasHastaResolver = Medida(Horas(delTipo.Where(h => h.Estado == EstadosIncidente.Resuelto), h => h.FechaCierre))
                    };
                })
            },
            rutas = new
            {
                total = datos.Rutas.Sum(r => r.Cantidad),
                items = datos.Rutas.OrderBy(r => r.Canal, StringComparer.Ordinal).ThenBy(r => r.Motor, StringComparer.Ordinal).ThenBy(r => r.Resultado, StringComparer.Ordinal)
                    .Select(r => new { canal = r.Canal, motor = r.Motor, resultado = r.Resultado, cantidad = r.Cantidad })
            },
            ordenesCuadrilla = new
            {
                total = datos.Ordenes.Sum(o => o.Cantidad),
                porEstado = ordenesPorEstado,
                porTipo = ordenesPorTipo
            }
        };
    }
}

public static class MetricasEndpoints
{
    public const int MaxDias = 366;
    public const int DiasPorDefecto = 30;
    public const string PeriodoInvalido = "Indicá desde y hasta como fechas ISO 8601, con desde anterior a hasta y un período de hasta 366 días.";
    public const string NoDisponible = "Las métricas no están disponibles. Volvé a intentar en unos minutos.";

    public static IServiceCollection AddAlertaMetricas(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        // SQL Server storage (scripts 12, 14, 17). Tests register an in-memory implementation before calling this method.
        services.TryAddSingleton<IMetricasRepository, SqlMetricasRepository>();
        services.TryAddSingleton<MetricasService>();
        return services;
    }

    private static bool Fecha(string? texto, out DateTimeOffset? valor)
    {
        valor = null;
        if (texto is null) return true;
        if (!DateTimeOffset.TryParse(texto, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var leido)) return false;
        valor = leido;
        return true;
    }

    public static IEndpointRouteBuilder MapAlertaMetricas(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/admin/metricas", async (string? desde, string? hasta, IMetricasRepository repositorio, IIncidenteRepository incidentes, MetricasService servicio, TimeProvider time, ILogger<MetricasService> logger, CancellationToken cancellationToken) =>
        {
            if (!Fecha(desde, out var inicio) || !Fecha(hasta, out var fin))
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: PeriodoInvalido);
            var hastaEfectivo = fin ?? time.GetUtcNow();
            var desdeEfectivo = inicio ?? hastaEfectivo.AddDays(-DiasPorDefecto);
            if (desdeEfectivo >= hastaEfectivo || hastaEfectivo - desdeEfectivo > TimeSpan.FromDays(MaxDias))
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: PeriodoInvalido);
            try
            {
                var tipos = await incidentes.ListarTiposAsync(cancellationToken);
                var datos = await repositorio.LeerAsync(desdeEfectivo, hastaEfectivo, cancellationToken);
                return Results.Ok(new { data = servicio.Calcular(desdeEfectivo, hastaEfectivo, tipos, datos), meta = new { } });
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(exception, "AlertaMetricas: falló la lectura de métricas.");
                return Results.Problem(statusCode: 503, title: "Service Unavailable", detail: NoDisponible);
            }
        }).RequireAuthorization(ApiAuthentication.AlertaAdministradorPolicy);
        return app;
    }
}

/// <summary>Reads the metrics facts with aggregate or column-limited queries; no personal column is selected.</summary>
public sealed class SqlMetricasRepository(IConfiguration configuration) : IMetricasRepository
{
    public async Task<MetricasCrudas> LeerAsync(DateTimeOffset desde, DateTimeOffset hasta, CancellationToken cancellationToken)
    {
        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);

        var incidentes = new List<HechoIncidente>();
        await using (var command = Comando(connection, """
            SELECT IdTipo, Estado, FechaReporte, FechaValidacion, FechaDerivacion, FechaCierre
            FROM dbo.Incidentes WHERE FechaReporte >= @desde AND FechaReporte < @hasta;
            """, desde, hasta))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
                incidentes.Add(new HechoIncidente(reader.GetInt32(0), reader.GetString(1), SqlRuteo.Utc(reader.GetDateTime(2)),
                    Opcional(reader, 3), Opcional(reader, 4), Opcional(reader, 5)));
        }

        var rutas = new List<ConteoRutas>();
        await using (var command = Comando(connection, """
            SELECT Canal, Motor, Resultado, COUNT(*) FROM dbo.RutasSolicitadas
            WHERE Fecha >= @desde AND Fecha < @hasta GROUP BY Canal, Motor, Resultado;
            """, desde, hasta))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken)) rutas.Add(new ConteoRutas(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetInt32(3)));
        }

        var ordenes = new List<ConteoOrdenes>();
        await using (var command = Comando(connection, """
            SELECT Tipo, Estado, COUNT(*) FROM dbo.OrdenesCuadrilla
            WHERE FechaAsignacion >= @desde AND FechaAsignacion < @hasta GROUP BY Tipo, Estado;
            """, desde, hasta))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken)) ordenes.Add(new ConteoOrdenes(reader.GetString(0), reader.GetString(1), reader.GetInt32(2)));
        }

        return new MetricasCrudas(incidentes, rutas, ordenes);
    }

    private static SqlCommand Comando(SqlConnection connection, string sql, DateTimeOffset desde, DateTimeOffset hasta)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.Add("@desde", SqlDbType.DateTime2).Value = desde.UtcDateTime;
        command.Parameters.Add("@hasta", SqlDbType.DateTime2).Value = hasta.UtcDateTime;
        return command;
    }

    private static DateTimeOffset? Opcional(SqlDataReader reader, int i) => reader.IsDBNull(i) ? null : SqlRuteo.Utc(reader.GetDateTime(i));
}
