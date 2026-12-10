using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VisorDatosSig.Api;

public sealed record CandidatoOsm(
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
    string? MetadatosJson);

public sealed record DireccionGeocodificada(string? Direccion, string? ReferenciaZona, string? DisplayName, bool EnCache);

public interface IOverpassClient
{
    Task<IReadOnlyList<CandidatoOsm>> ConsultarAsync(
        IReadOnlyList<TipoServicioCatalogo> tipos,
        BboxRequest bbox,
        CancellationToken cancellationToken);
}

public interface INominatimClient
{
    Task<DireccionGeocodificada?> GeocodificarInversaAsync(double lat, double lon, CancellationToken cancellationToken);
}

/// <summary>
/// Consolidated single-request Overpass QL client for Santa Cruz public services and infrastructure.
/// </summary>
public sealed class OverpassHttpClient(HttpClient httpClient, CatalogoExternoOptions options, ILogger<OverpassHttpClient> logger) : IOverpassClient
{
    private static readonly Regex TagSelectorSeguro = new(@"^\[\""([a-zA-Z0-9_:-]+)\""=\""([a-zA-Z0-9_:\- ]+)\""\]$", RegexOptions.Compiled);

    internal static IReadOnlyList<(string Key, string Value)> ParsearSelectores(string? tagOsmQuery)
    {
        if (string.IsNullOrWhiteSpace(tagOsmQuery)) return [];
        var list = new List<(string, string)>();
        foreach (var raw in tagOsmQuery.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var m = TagSelectorSeguro.Match(raw);
            if (m.Success) list.Add((m.Groups[1].Value, m.Groups[2].Value));
        }
        return list;
    }

    internal static string ConstruirConsulta(IReadOnlyList<TipoServicioCatalogo> tipos, BboxRequest bbox, int timeoutSegundos)
    {
        var sb = new StringBuilder();
        var s = bbox.Sur.ToString("0.######", CultureInfo.InvariantCulture);
        var w = bbox.Oeste.ToString("0.######", CultureInfo.InvariantCulture);
        var n = bbox.Norte.ToString("0.######", CultureInfo.InvariantCulture);
        var e = bbox.Este.ToString("0.######", CultureInfo.InvariantCulture);
        sb.Append(CultureInfo.InvariantCulture, $"[out:json][timeout:{Math.Clamp(timeoutSegundos - 5, 10, 90)}];(");
        foreach (var tipo in tipos)
        {
            foreach (var (k, v) in ParsearSelectores(tipo.TagOsmQuery))
            {
                sb.Append(CultureInfo.InvariantCulture, $"nwr[\"{k}\"=\"{v}\"]({s},{w},{n},{e});");
            }
        }
        sb.Append(");out center tags;");
        return sb.ToString();
    }

    public async Task<IReadOnlyList<CandidatoOsm>> ConsultarAsync(
        IReadOnlyList<TipoServicioCatalogo> tipos,
        BboxRequest bbox,
        CancellationToken cancellationToken)
    {
        var tiposConSelectores = tipos
            .Select(t => (Tipo: t, Selectores: ParsearSelectores(t.TagOsmQuery)))
            .Where(x => x.Selectores.Count > 0)
            .ToList();
        if (tiposConSelectores.Count == 0) return [];

        var query = ConstruirConsulta(tiposConSelectores.Select(x => x.Tipo).ToList(), bbox, options.TimeoutSegundos);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(options.TimeoutSegundos));

        using var request = new HttpRequestMessage(HttpMethod.Post, options.OverpassUrl)
        {
            Content = new FormUrlEncodedContent([new KeyValuePair<string, string>("data", query)])
        };
        request.Headers.TryAddWithoutValidation("User-Agent", options.UserAgent);
        request.Headers.TryAddWithoutValidation("Accept", "application/json");

        using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        if (!response.IsSuccessStatusCode)
        {
            logger.LogWarning("Overpass respondió HTTP {Status} al consultar {Tipos} tipos.", (int)response.StatusCode, tiposConSelectores.Count);
            throw new HttpRequestException($"Overpass HTTP {(int)response.StatusCode}");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cts.Token);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cts.Token);
        if (!doc.RootElement.TryGetProperty("elements", out var elements) || elements.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("Respuesta de Overpass sin arreglo elements.");

        return ParsearElementos(elements, tiposConSelectores);
    }

    internal static IReadOnlyList<CandidatoOsm> ParsearElementos(
        JsonElement elements,
        IReadOnlyList<(TipoServicioCatalogo Tipo, IReadOnlyList<(string Key, string Value)> Selectores)> tiposConSelectores)
    {
        var vistos = new HashSet<(string, long)>();
        var resultados = new List<CandidatoOsm>();

        foreach (var el in elements.EnumerateArray())
        {
            if (!el.TryGetProperty("type", out var typeProp) || !el.TryGetProperty("id", out var idProp)) continue;
            var osmTipo = typeProp.GetString() switch
            {
                "node" => "N",
                "way" => "W",
                "relation" => "R",
                _ => null
            };
            if (osmTipo is null || !idProp.TryGetInt64(out var osmId)) continue;

            double lat, lon;
            if (el.TryGetProperty("lat", out var latProp) && el.TryGetProperty("lon", out var lonProp)
                && latProp.TryGetDouble(out lat) && lonProp.TryGetDouble(out lon))
            {
                // node coordinates
            }
            else if (el.TryGetProperty("center", out var center)
                && center.TryGetProperty("lat", out var cLat) && center.TryGetProperty("lon", out var cLon)
                && cLat.TryGetDouble(out lat) && cLon.TryGetDouble(out lon))
            {
                // way/relation center
            }
            else continue;

            if (!el.TryGetProperty("tags", out var tags) || tags.ValueKind != JsonValueKind.Object) continue;

            string? codigoTipo = null;
            foreach (var (tipo, selectores) in tiposConSelectores)
            {
                if (selectores.Any(sel => tags.TryGetProperty(sel.Key, out var tv)
                    && string.Equals(tv.GetString(), sel.Value, StringComparison.OrdinalIgnoreCase)))
                {
                    codigoTipo = tipo.Codigo;
                    break;
                }
            }
            if (codigoTipo is null) continue;
            if (!vistos.Add((osmTipo, osmId))) continue;

            var nombre = LeerTag(tags, "name") ?? LeerTag(tags, "official_name") ?? LeerTag(tags, "operator");
            var direccion = ConstruirDireccion(tags);
            var zona = LeerTag(tags, "addr:suburb") ?? LeerTag(tags, "addr:neighbourhood") ?? LeerTag(tags, "addr:district");
            var telefono = LeerTag(tags, "phone") ?? LeerTag(tags, "contact:phone") ?? LeerTag(tags, "emergency:phone");
            var horario = LeerTag(tags, "opening_hours");
            var meta = ExtraerMetadatos(tags);

            resultados.Add(new CandidatoOsm(
                osmTipo, osmId, codigoTipo,
                Recortar(nombre, 255), lat, lon,
                Recortar(direccion, 300), Recortar(zona, 150),
                Recortar(telefono, 80), Recortar(horario, 120),
                meta));
        }

        return resultados;
    }

    private static string? ConstruirDireccion(JsonElement tags)
    {
        var full = LeerTag(tags, "addr:full");
        if (!string.IsNullOrWhiteSpace(full)) return full;
        var street = LeerTag(tags, "addr:street");
        var number = LeerTag(tags, "addr:housenumber");
        var place = LeerTag(tags, "addr:place");
        if (!string.IsNullOrWhiteSpace(street) && !string.IsNullOrWhiteSpace(number)) return $"{street} #{number}";
        if (!string.IsNullOrWhiteSpace(street)) return street;
        return place;
    }

    private static string? ExtraerMetadatos(JsonElement tags)
    {
        var claves = new[]
        {
            "operator", "brand", "emergency", "healthcare", "healthcare:speciality",
            "fire_hydrant:type", "fire_hydrant:diameter", "fire_hydrant:pressure", "fire_hydrant:position",
            "water_source", "capacity", "shelter_type", "dispensing"
        };
        var dict = new Dictionary<string, string>();
        foreach (var k in claves)
        {
            var val = LeerTag(tags, k);
            if (!string.IsNullOrWhiteSpace(val)) dict[k] = val;
        }
        return dict.Count == 0 ? null : JsonSerializer.Serialize(dict);
    }

    private static string? LeerTag(JsonElement tags, string key) =>
        tags.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()?.Trim() : null;

    private static string? Recortar(string? texto, int max) =>
        string.IsNullOrWhiteSpace(texto) ? null : (texto.Length <= max ? texto : texto[..max]);
}

/// <summary>
/// Reverse-geocoding client against Nominatim with ~11m grid in-memory cache.
/// </summary>
public sealed class NominatimHttpClient(HttpClient httpClient, CatalogoExternoOptions options, ILogger<NominatimHttpClient> logger) : INominatimClient
{
    private const int MaxCacheEntries = 2000;
    private readonly ConcurrentDictionary<(int LatE4, int LonE4), DireccionGeocodificada> cache = new();

    public async Task<DireccionGeocodificada?> GeocodificarInversaAsync(double lat, double lon, CancellationToken cancellationToken)
    {
        var key = ((int)Math.Round(lat * 10_000, MidpointRounding.AwayFromZero), (int)Math.Round(lon * 10_000, MidpointRounding.AwayFromZero));
        if (cache.TryGetValue(key, out var cached)) return cached with { EnCache = true };

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(Math.Min(options.TimeoutSegundos, 20)));

        var url = string.Create(CultureInfo.InvariantCulture,
            $"{options.NominatimUrl}/reverse?format=jsonv2&lat={lat:0.######}&lon={lon:0.######}&zoom=18&addressdetails=1&accept-language=es");
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("User-Agent", options.UserAgent);
        request.Headers.TryAddWithoutValidation("Accept", "application/json");

        using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        if (!response.IsSuccessStatusCode)
        {
            logger.LogWarning("Nominatim respondió HTTP {Status}.", (int)response.StatusCode);
            throw new HttpRequestException($"Nominatim HTTP {(int)response.StatusCode}");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cts.Token);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cts.Token);
        var root = doc.RootElement;
        var displayName = root.TryGetProperty("display_name", out var dn) && dn.ValueKind == JsonValueKind.String ? dn.GetString() : null;

        string? direccion = null;
        string? zona = null;
        if (root.TryGetProperty("address", out var addr) && addr.ValueKind == JsonValueKind.Object)
        {
            var road = Leer(addr, "road") ?? Leer(addr, "pedestrian") ?? Leer(addr, "footway");
            var num = Leer(addr, "house_number");
            direccion = !string.IsNullOrWhiteSpace(road) && !string.IsNullOrWhiteSpace(num)
                ? $"{road} #{num}"
                : road ?? Leer(addr, "amenity") ?? Leer(addr, "building");
            zona = Leer(addr, "neighbourhood") ?? Leer(addr, "suburb") ?? Leer(addr, "quarter") ?? Leer(addr, "city_district");
        }

        var resultado = new DireccionGeocodificada(
            Recortar(direccion ?? displayName, 300),
            Recortar(zona, 150),
            Recortar(displayName, 300),
            false);

        if (cache.Count >= MaxCacheEntries) cache.Clear();
        cache[key] = resultado;
        return resultado;
    }

    private static string? Leer(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()?.Trim() : null;

    private static string? Recortar(string? texto, int max) =>
        string.IsNullOrWhiteSpace(texto) ? null : (texto.Length <= max ? texto : texto[..max]);
}
