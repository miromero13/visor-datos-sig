using System.Text.RegularExpressions;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>Structure of ScriptDatabase/20_Notificaciones_Outbox.sql and its place in the migration order (no SQL Server needed).</summary>
public sealed class NotificacionesOutboxScriptTests
{
    private const string Nombre = "20_Notificaciones_Outbox.sql";
    private static string ScriptsDirectory => DatabaseScriptPath.Find() ?? throw new InvalidOperationException("ScriptDatabase not found.");
    private static string Script => File.ReadAllText(Path.Combine(ScriptsDirectory, Nombre));

    [Fact]
    public void The_outbox_script_runs_last_after_19_Alerta_Lluvia()
    {
        var scripts = DatabaseScriptRunner.Scripts.ToList();
        Assert.Equal(Nombre, scripts[^1]);
        Assert.Equal(scripts.IndexOf("19_Alerta_Lluvia.sql") + 1, scripts.IndexOf(Nombre));
        Assert.Equal(scripts.OrderBy(s => s, StringComparer.Ordinal), scripts);
        Assert.True(File.Exists(Path.Combine(ScriptsDirectory, Nombre)));
    }

    [Fact]
    public void It_is_idempotent_and_creates_only_the_outbox_without_rows()
    {
        Assert.StartsWith("USE VisorDatosSIG;", Script);
        // S11: no preloaded or demo rows, and nothing existing is changed.
        Assert.DoesNotMatch(new Regex(@"\bDROP\b|\bDELETE\b|\bTRUNCATE\b|\bUPDATE\b|\bMERGE\b|\bINSERT\b", RegexOptions.IgnoreCase), Script);
        Assert.Equal(["NotificacionesPendientes"], Regex.Matches(Script, @"CREATE TABLE dbo\.(\w+)").Select(m => m.Groups[1].Value));
        Assert.Contains("IF OBJECT_ID(N'dbo.NotificacionesPendientes', N'U') IS NULL", Script);
        Assert.Contains("IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_NotificacionesPendientes_Proximo'", Script);
    }

    [Fact]
    public void The_table_keeps_references_and_the_retry_state_only()
    {
        var tabla = Regex.Match(Script, @"CREATE TABLE dbo\.NotificacionesPendientes \((?<body>.*?)\n    \);", RegexOptions.Singleline).Groups["body"].Value;
        Assert.Contains("IdTrabajo BIGINT IDENTITY(1,1) NOT NULL", tabla);
        Assert.Contains("Tipo VARCHAR(30) NOT NULL", tabla);
        Assert.Contains("Datos NVARCHAR(MAX) NOT NULL", tabla);
        Assert.Contains("CHECK (ISJSON(Datos) = 1)", tabla);
        Assert.Contains("CHECK (Estado IN ('Pendiente', 'Completado', 'Fallido', 'NoConfigurado', 'Descartado'))", tabla);
        Assert.Contains("Intentos INT NOT NULL", tabla);
        Assert.Contains("ProximoIntento DATETIME2(3) NOT NULL", tabla);
        Assert.Contains("FechaCreacion DATETIME2(3) NOT NULL", tabla);
        Assert.Contains("FechaFin DATETIME2(3) NULL", tabla);
        Assert.Contains("UltimoError VARCHAR(200) NULL", tabla);
        // §14.1: no account, token or coordinates in the outbox.
        Assert.DoesNotContain("IdCuenta", tabla);
        Assert.DoesNotContain("Token", tabla);
        Assert.DoesNotContain("Geom", tabla);
        Assert.Contains("WHERE Estado = 'Pendiente'", Script);
    }
}
