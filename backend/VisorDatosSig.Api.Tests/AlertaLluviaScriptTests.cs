using System.Text.RegularExpressions;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>Structure of ScriptDatabase/19_Alerta_Lluvia.sql and its place in the migration order (no SQL Server needed).</summary>
public sealed class AlertaLluviaScriptTests
{
    private const string Nombre = "19_Alerta_Lluvia.sql";
    private static string ScriptsDirectory => DatabaseScriptPath.Find() ?? throw new InvalidOperationException("ScriptDatabase not found.");
    private static string Script => File.ReadAllText(Path.Combine(ScriptsDirectory, Nombre));

    private static string Tabla(string nombre) =>
        Regex.Match(Script, @"CREATE TABLE dbo\." + nombre + @" \((?<body>.*?)\n    \);", RegexOptions.Singleline).Groups["body"].Value;

    [Fact]
    public void The_rain_alert_script_runs_after_18_Analisis()
    {
        var scripts = DatabaseScriptRunner.Scripts.ToList();
        Assert.Contains(Nombre, scripts);
        Assert.True(scripts.IndexOf(Nombre) > scripts.IndexOf("18_Analisis.sql"));
        Assert.Equal(scripts.OrderBy(s => s, StringComparer.Ordinal), scripts);
        Assert.True(File.Exists(Path.Combine(ScriptsDirectory, Nombre)));
    }

    [Fact]
    public void It_is_idempotent_and_seeds_thresholds_as_null_without_invented_values()
    {
        Assert.StartsWith("USE VisorDatosSIG;", Script);
        Assert.DoesNotMatch(new Regex(@"\bDROP\b|\bDELETE\b|\bTRUNCATE\b|\bUPDATE\b|\bMERGE\b", RegexOptions.IgnoreCase), Script);
        Assert.Equal(["UmbralesAlertaLluvia", "AlertasLluvia"],
            Regex.Matches(Script, @"CREATE TABLE dbo\.(\w+)").Select(m => m.Groups[1].Value));
        foreach (var tabla in new[] { "UmbralesAlertaLluvia", "AlertasLluvia" })
            Assert.Contains($"IF OBJECT_ID(N'dbo.{tabla}', N'U') IS NULL", Script);

        var umbrales = Tabla("UmbralesAlertaLluvia");
        Assert.Contains("UmbralMm DECIMAL(8, 2) NULL", umbrales);
        Assert.Contains("Fuente NVARCHAR(400) NULL", umbrales);
        Assert.Contains("CK_UmbralesAlertaLluvia_Fuente", umbrales);
        Assert.Contains("CHECK (Nivel IN ('Amarilla', 'Naranja', 'Roja'))", umbrales);

        // Seed inserts the three levels with NULL threshold and NULL source (never invented).
        Assert.Contains("VALUES ('Amarilla', 1, NULL, 24, NULL)", Script);
        Assert.Contains("VALUES ('Naranja', 2, NULL, 24, NULL)", Script);
        Assert.Contains("VALUES ('Roja', 3, NULL, 24, NULL)", Script);
    }

    [Fact]
    public void AlertasLluvia_matches_plan_7_5_and_adds_alert_notification_dedup_index()
    {
        var alertas = Tabla("AlertasLluvia");
        Assert.Contains("IdAlerta INT IDENTITY(1,1)", alertas);
        Assert.Contains("FechaPronostico DATETIME2(0) NOT NULL", alertas);
        Assert.Contains("Fuente NVARCHAR(300) NOT NULL", alertas);
        Assert.Contains("LluviaObservadaMm DECIMAL(8, 2) NOT NULL", alertas);
        Assert.Contains("PrecipitacionMm DECIMAL(8, 2) NOT NULL", alertas);
        Assert.Contains("Nivel VARCHAR(25) NOT NULL", alertas);
        Assert.Contains("Umbral DECIMAL(8, 2) NULL", alertas);
        Assert.Contains("FuenteUmbral NVARCHAR(400) NULL", alertas);
        Assert.Contains("VigenteDesde DATETIME2(0) NOT NULL", alertas);
        Assert.Contains("VigenteHasta DATETIME2(0) NOT NULL", alertas);
        Assert.Contains("UX_NotificacionesEnviadas_TipoCuentaSinIncidente", Script);
    }
}
