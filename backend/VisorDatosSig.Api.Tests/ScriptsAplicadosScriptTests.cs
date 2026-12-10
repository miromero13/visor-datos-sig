using System.Text.RegularExpressions;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>Structure of ScriptDatabase/21_Scripts_Aplicados.sql and its place in the migration order (no SQL Server needed).</summary>
public sealed class ScriptsAplicadosScriptTests
{
    private const string Nombre = "21_Scripts_Aplicados.sql";
    private static string ScriptsDirectory => DatabaseScriptPath.Find() ?? throw new InvalidOperationException("ScriptDatabase not found.");
    private static string Script => File.ReadAllText(Path.Combine(ScriptsDirectory, Nombre));

    [Fact]
    public void The_registry_script_runs_after_20_Notificaciones_Outbox_in_order()
    {
        var scripts = DatabaseScriptRunner.Scripts.ToList();
        Assert.Equal(scripts.IndexOf("20_Notificaciones_Outbox.sql") + 1, scripts.IndexOf(Nombre));
        Assert.Equal("24_Cuadrillas_Posiciones.sql", scripts[^6]);
        Assert.Equal("25_Prioridad_Tipos_Incidente.sql", scripts[^5]);
        Assert.Equal("26_Barrios_Osm.sql", scripts[^4]);
        Assert.Equal("27_Codigo_Cuadrilla.sql", scripts[^3]);
        Assert.Equal("28_Rutas_Sin_Ruta_Segura.sql", scripts[^2]);
        Assert.Equal("29_Tipos_Generan_Orden.sql", scripts[^1]);
        Assert.Equal(scripts.OrderBy(s => s, StringComparer.Ordinal), scripts);
        Assert.True(File.Exists(Path.Combine(ScriptsDirectory, Nombre)));
        Assert.Equal(Nombre, DatabaseScriptRunner.ScriptRegistro);
    }

    [Fact]
    public void It_is_idempotent_and_creates_only_the_empty_registry()
    {
        Assert.StartsWith("USE VisorDatosSIG;", Script);
        // S11: no preloaded rows, and nothing existing is changed.
        Assert.DoesNotMatch(new Regex(@"\bDROP\b|\bDELETE\b|\bTRUNCATE\b|\bUPDATE\b|\bMERGE\b|\bINSERT\b", RegexOptions.IgnoreCase), Script);
        Assert.Equal(["ScriptsAplicados"], Regex.Matches(Script, @"CREATE TABLE dbo\.(\w+)").Select(m => m.Groups[1].Value));
        Assert.Contains("IF OBJECT_ID(N'dbo.ScriptsAplicados', N'U') IS NULL", Script);
        var tabla = Regex.Match(Script, @"CREATE TABLE dbo\.ScriptsAplicados \((?<body>.*?)\n    \);", RegexOptions.Singleline).Groups["body"].Value;
        Assert.Contains("Script NVARCHAR(200) NOT NULL", tabla);
        Assert.Contains("CONSTRAINT PK_ScriptsAplicados PRIMARY KEY", tabla);
        Assert.Contains("FechaAplicacion DATETIME2(0) NOT NULL", tabla);
    }

    [Theory]
    [MemberData(nameof(Idempotentes))]
    public void Every_script_applied_to_an_existing_database_guards_its_tables(string script)
    {
        var sql = File.ReadAllText(Path.Combine(ScriptsDirectory, script));
        Assert.StartsWith("USE VisorDatosSIG;", sql);
        foreach (Match tabla in Regex.Matches(sql, @"CREATE TABLE dbo\.(\w+)"))
            Assert.Contains($"IF OBJECT_ID(N'dbo.{tabla.Groups[1].Value}', N'U') IS NULL", sql);
        Assert.DoesNotMatch(new Regex(@"\bTRUNCATE\b|\bDROP\s+TABLE\b", RegexOptions.IgnoreCase), sql);
    }

    public static TheoryData<string> Idempotentes()
    {
        var data = new TheoryData<string>();
        foreach (var script in DatabaseScriptRunner.ScriptsIdempotentes) data.Add(script);
        return data;
    }
}
