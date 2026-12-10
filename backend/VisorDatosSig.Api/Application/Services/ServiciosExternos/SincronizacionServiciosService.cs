namespace VisorDatosSig.Api;

public static class AccionesSyncServicio
{
    public const string Nuevo = "Nuevo";
    public const string Actualizable = "Actualizable";
    public const string ProtegidoManual = "ProtegidoManual";
    public const string SinCambios = "SinCambios";
}

public sealed record ItemPrevisualizacionSync(
    string Accion,
    string? Motivo,
    string OsmTipo,
    long OsmId,
    string Tipo,
    string? Nombre,
    double Lat,
    double Lon,
    string? Direccion,
    string? ReferenciaZona,
    string? Telefono,
    string? Horario,
    string? MetadatosJson,
    int? IdExistente);

public sealed record ResultadoPrevisualizacionSync(
    IReadOnlyList<ItemPrevisualizacionSync> Items,
    int Nuevos,
    int Actualizables,
    int ProtegidosManuales,
    int SinCambios,
    string Fuente,
    DateTimeOffset ConsultadoEn);

/// <summary>
/// Compares public OSM candidates from Overpass against local <c>dbo.Servicios</c>,
/// deduplicating by OSM identity and 35m proximity while strictly protecting manual edits.
/// </summary>
public sealed class SincronizacionServiciosService(
    IOverpassClient overpass,
    ITiposServicioRepository tiposRepo,
    IServiciosRepository serviciosRepo,
    DatosAnalisis datos,
    TimeProvider time)
{
    public const string FuenteOverpass = "© colaboradores de OpenStreetMap (ODbL), sincronización Overpass API";
    private const double RadioProximidadManualMetros = 35.0;

    public async Task<ResultadoPrevisualizacionSync> PrevisualizarAsync(
        IReadOnlyList<string> codigosTipo,
        BboxRequest bbox,
        CancellationToken cancellationToken)
    {
        var catalogo = await tiposRepo.ListarAsync(soloActivos: true, cancellationToken);
        var setCodigos = codigosTipo.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var seleccionados = catalogo
            .Where(t => setCodigos.Contains(t.Codigo) && !string.IsNullOrWhiteSpace(t.TagOsmQuery))
            .ToList();

        var candidatos = await overpass.ConsultarAsync(seleccionados, bbox, cancellationToken);
        var existentes = await serviciosRepo.ListarAdminAsync(incluirInactivos: true, cancellationToken);

        var porOsm = existentes
            .Where(s => s.OsmTipo is not null && s.OsmId is not null)
            .ToDictionary(s => (s.OsmTipo!.ToUpperInvariant(), s.OsmId!.Value));

        var manualesPorTipo = existentes
            .Where(s => s.VerificadoManual || string.Equals(s.Origen, OrigenesServicio.Manual, StringComparison.OrdinalIgnoreCase))
            .GroupBy(s => s.Tipo, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        var items = new List<ItemPrevisualizacionSync>(candidatos.Count);
        int nuevos = 0, actualizables = 0, protegidos = 0, sinCambios = 0;

        foreach (var c in candidatos)
        {
            if (porOsm.TryGetValue((c.OsmTipo.ToUpperInvariant(), c.OsmId), out var ex))
            {
                if (ex.VerificadoManual)
                {
                    protegidos++;
                    items.Add(Item(AccionesSyncServicio.ProtegidoManual, "Registro verificado manualmente; no se sobrescribe.", c, ex.IdServicio));
                }
                else if (HayDiferencias(ex, c))
                {
                    actualizables++;
                    items.Add(Item(AccionesSyncServicio.Actualizable, "Actualiza datos o ubicación desde OpenStreetMap.", c, ex.IdServicio));
                }
                else
                {
                    sinCambios++;
                    items.Add(Item(AccionesSyncServicio.SinCambios, "Ya coincide con la base local.", c, ex.IdServicio));
                }
                continue;
            }

            if (manualesPorTipo.TryGetValue(c.Tipo, out var manuales))
            {
                var cercano = manuales.FirstOrDefault(m => DistanciaMetros(m.Lat, m.Lon, c.Lat, c.Lon) <= RadioProximidadManualMetros);
                if (cercano is not null)
                {
                    protegidos++;
                    items.Add(Item(AccionesSyncServicio.ProtegidoManual,
                        $"Coincide a <= 35 m con el registro manual «{cercano.Nombre ?? "#" + cercano.IdServicio}».", c, cercano.IdServicio));
                    continue;
                }
            }

            nuevos++;
            items.Add(Item(AccionesSyncServicio.Nuevo, "Nuevo punto encontrado en OpenStreetMap.", c, null));
        }

        return new ResultadoPrevisualizacionSync(items, nuevos, actualizables, protegidos, sinCambios, FuenteOverpass, time.GetUtcNow());
    }

    public async Task<ResultadoSyncAplicada> AplicarAsync(
        IReadOnlyList<ServicioSyncWriteItem> items,
        string? actor,
        CancellationToken cancellationToken)
    {
        var resultado = await serviciosRepo.AplicarSincronizacionAsync(items, actor, time.GetUtcNow(), cancellationToken);
        datos.InvalidateServicios();
        return resultado;
    }

    private static ItemPrevisualizacionSync Item(string accion, string? motivo, CandidatoOsm c, int? idExistente) => new(
        accion, motivo, c.OsmTipo, c.OsmId, c.Tipo, c.Nombre, c.Lat, c.Lon,
        c.Direccion, c.ReferenciaZona, c.Telefono, c.Horario, c.MetadatosJson, idExistente);

    private static bool HayDiferencias(ServicioEmergencia ex, CandidatoOsm c)
    {
        if (DistanciaMetros(ex.Lat, ex.Lon, c.Lat, c.Lon) > 2.0) return true;
        if (!string.Equals(ex.Tipo, c.Tipo, StringComparison.OrdinalIgnoreCase)) return true;
        if (CambioConValor(ex.Nombre, c.Nombre)) return true;
        if (CambioConValor(ex.Direccion, c.Direccion)) return true;
        if (CambioConValor(ex.ReferenciaZona, c.ReferenciaZona)) return true;
        if (CambioConValor(ex.Telefono, c.Telefono)) return true;
        if (CambioConValor(ex.Horario, c.Horario)) return true;
        if (CambioConValor(ex.MetadatosJson, c.MetadatosJson)) return true;
        return false;
    }

    private static bool CambioConValor(string? actual, string? nuevo) =>
        !string.IsNullOrWhiteSpace(nuevo) && !string.Equals(actual?.Trim(), nuevo.Trim(), StringComparison.Ordinal);

    internal static double DistanciaMetros(double lat1, double lon1, double lat2, double lon2)
    {
        const double R = 6_371_000.0;
        var dLat = (lat2 - lat1) * Math.PI / 180.0;
        var dLon = (lon2 - lon1) * Math.PI / 180.0;
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
            + Math.Cos(lat1 * Math.PI / 180.0) * Math.Cos(lat2 * Math.PI / 180.0)
            * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * R * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
    }
}
