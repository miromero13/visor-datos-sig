using System.Globalization;
using System.Text.Json;

namespace VisorDatosSig.Api;

/// <summary>
/// Outbound HTTP client for Open-Meteo hourly precipitation (observed past hours + forecast hours, D35).
/// Follows the same dedicated <see cref="HttpClient"/> pattern as <see cref="FcmHttpV1Sender"/> and <see cref="GoogleJwksSigningKeys"/>.
/// </summary>
public sealed class OpenMeteoHttpClient(HttpClient http, AlertaLluviaOptions options, TimeProvider time, ILogger<OpenMeteoHttpClient> logger) : IOpenMeteoClient
{
    public async Task<LecturaOpenMeteo> ConsultarAsync(CancellationToken cancellationToken)
    {
        var url = string.Create(CultureInfo.InvariantCulture,
            $"{options.BaseUrl}?latitude={options.Latitud:0.####}&longitude={options.Longitud:0.####}&hourly=precipitation&past_hours={options.HorasObservadas}&forecast_hours={options.HorasPronostico}&timezone=UTC");

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(options.TimeoutSegundos));
        using var response = await http.GetAsync(url, timeoutCts.Token);
        if (!response.IsSuccessStatusCode)
        {
            logger.LogWarning("AlertaLluvia: Open-Meteo respondió {StatusCode}.", (int)response.StatusCode);
            throw new HttpRequestException($"Open-Meteo respondió {(int)response.StatusCode}.");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(timeoutCts.Token);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: timeoutCts.Token);
        var ahora = time.GetUtcNow();
        return Parsear(doc.RootElement, ahora);
    }

    internal static LecturaOpenMeteo Parsear(JsonElement root, DateTimeOffset ahora)
    {
        if (!root.TryGetProperty("hourly", out var hourly) ||
            !hourly.TryGetProperty("time", out var times) || times.ValueKind != JsonValueKind.Array ||
            !hourly.TryGetProperty("precipitation", out var precs) || precs.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("La respuesta de Open-Meteo no trae la serie horaria de precipitación.");

        var count = Math.Min(times.GetArrayLength(), precs.GetArrayLength());
        decimal observada = 0m, pronostico = 0m, maxHoraria = 0m;
        var horas = new List<HoraLluvia>(count);
        for (var i = 0; i < count; i++)
        {
            var texto = times[i].ValueKind == JsonValueKind.String ? times[i].GetString() : null;
            if (!DateTimeOffset.TryParse(texto, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var instante))
                continue;
            decimal? valorHora = precs[i].ValueKind == JsonValueKind.Number && precs[i].TryGetDecimal(out var valor) && valor >= 0 ? valor : null;
            var mm = valorHora is > 0 ? valorHora.Value : 0m;
            // S30 C4: only hours Open-Meteo gave a value for; a missing value is never stored as 0.
            if (valorHora is { } leido) horas.Add(new HoraLluvia(instante, Math.Round(leido, 2, MidpointRounding.AwayFromZero), instante <= ahora));
            if (instante <= ahora)
                observada += mm;
            else
            {
                pronostico += mm;
                if (mm > maxHoraria) maxHoraria = mm;
            }
        }

        return new LecturaOpenMeteo(
            ahora,
            AlertaLluviaOptions.FuenteOpenMeteo,
            Math.Round(observada, 2, MidpointRounding.AwayFromZero),
            Math.Round(pronostico, 2, MidpointRounding.AwayFromZero),
            Math.Round(maxHoraria, 2, MidpointRounding.AwayFromZero),
            horas);
    }
}
