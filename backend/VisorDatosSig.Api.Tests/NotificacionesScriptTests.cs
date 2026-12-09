using System.Text.RegularExpressions;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>Structure of ScriptDatabase/15_Notificaciones.sql and its place in the migration order (no SQL Server needed).</summary>
public sealed class NotificacionesScriptTests
{
    private static string ScriptsDirectory => DatabaseScriptPath.Find() ?? throw new InvalidOperationException("ScriptDatabase not found.");
    private static string Script => File.ReadAllText(Path.Combine(ScriptsDirectory, "15_Notificaciones.sql"));

    [Fact]
    public void The_notifications_script_runs_after_the_incidents_script_and_before_idempotency()
    {
        // Consecutive in the order; later numbered scripts (17, 18, …) may follow.
        Assert.Equal(["14_Incidentes.sql", "15_Notificaciones.sql", "16_Idempotencia_Incidentes.sql"],
            DatabaseScriptRunner.Scripts.SkipWhile(s => s != "14_Incidentes.sql").Take(3));
        Assert.True(File.Exists(Path.Combine(ScriptsDirectory, "15_Notificaciones.sql")));
    }

    [Fact]
    public void It_only_adds_what_is_missing_and_never_deletes()
    {
        Assert.DoesNotMatch(new Regex(@"\bCREATE TABLE\b|\bDROP\b|\bDELETE\b|\bTRUNCATE\b|\bINSERT\b|\bUPDATE\b|\bMERGE\b", RegexOptions.IgnoreCase), Script);
        var indexes = Regex.Matches(Script, @"CREATE (?:UNIQUE )?INDEX (\w+) ON dbo\.(\w+)");
        Assert.Equal(["UX_NotificacionesEnviadas_TipoCuentaIncidente", "IX_Incidentes_FotoVigente"], indexes.Select(m => m.Groups[1].Value));
        foreach (Match index in indexes)
            Assert.Contains($"WHERE name = N'{index.Groups[1].Value}' AND object_id = OBJECT_ID(N'dbo.{index.Groups[2].Value}')", Script);
        Assert.Contains("WHERE object_id = OBJECT_ID(N'dbo.DispositivosPush') AND name = N'AvisosPendientes'", Script);
    }

    [Fact]
    public void Devices_get_the_validator_opt_in_and_notifications_are_unique_per_type_account_and_incident()
    {
        Assert.Contains("ALTER TABLE dbo.DispositivosPush ADD AvisosPendientes BIT NOT NULL CONSTRAINT DF_DispositivosPush_AvisosPendientes DEFAULT (0);", Script);
        Assert.Contains("CREATE UNIQUE INDEX UX_NotificacionesEnviadas_TipoCuentaIncidente ON dbo.NotificacionesEnviadas(Tipo, IdCuenta, IdIncidente) WHERE IdCuenta IS NOT NULL AND IdIncidente IS NOT NULL;", Script);
        Assert.Contains("CREATE INDEX IX_Incidentes_FotoVigente ON dbo.Incidentes(FechaReporte) INCLUDE (FotoClave) WHERE FotoClave IS NOT NULL AND FotoEliminadaEn IS NULL;", Script);
    }
}
