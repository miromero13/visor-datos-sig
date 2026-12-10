using System.Text.RegularExpressions;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>Structure of ScriptDatabase/23_Sala_Eventos_Y_Lluvia_Horaria.sql and its place in the migration order (no SQL Server needed).</summary>
public sealed class SalaScriptTests
{
    private const string Nombre = "23_Sala_Eventos_Y_Lluvia_Horaria.sql";
    private static string ScriptsDirectory => DatabaseScriptPath.Find() ?? throw new InvalidOperationException("ScriptDatabase not found.");
    private static string Script => File.ReadAllText(Path.Combine(ScriptsDirectory, Nombre));

    private static string Tabla(string nombre) =>
        Regex.Match(Script, @"CREATE TABLE dbo\." + nombre + @" \((?<body>.*?)\n    \);", RegexOptions.Singleline).Groups["body"].Value;

    [Fact]
    public void The_Sala_script_runs_right_after_22_and_is_applied_to_existing_databases()
    {
        var scripts = DatabaseScriptRunner.Scripts.ToList();
        Assert.Equal(scripts.IndexOf("22_Catalogo_Servicios_Y_Hexagonos.sql") + 1, scripts.IndexOf(Nombre));
        Assert.Equal(scripts.OrderBy(s => s, StringComparer.Ordinal), scripts);
        Assert.Contains(Nombre, DatabaseScriptRunner.ScriptsIdempotentes);
        Assert.True(File.Exists(Path.Combine(ScriptsDirectory, Nombre)));
    }

    [Fact]
    public void It_is_idempotent_and_seeds_nothing()
    {
        Assert.StartsWith("USE VisorDatosSIG;", Script);
        Assert.DoesNotMatch(new Regex(@"\bDROP\b|\bDELETE\b|\bTRUNCATE\b|\bUPDATE\b|\bMERGE\b|\bINSERT\b", RegexOptions.IgnoreCase), Script);
        Assert.Equal(["EventosOperacion", "LluviaHoraria"], Regex.Matches(Script, @"CREATE TABLE dbo\.(\w+)").Select(m => m.Groups[1].Value));
        foreach (var tabla in new[] { "EventosOperacion", "LluviaHoraria" })
            Assert.Contains($"IF OBJECT_ID(N'dbo.{tabla}', N'U') IS NULL", Script);
        Assert.Contains("IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_EventosOperacion_OcurridoEn'", Script);
    }

    [Fact]
    public void The_tables_hold_the_hub_payload_with_its_audience_and_one_rain_value_per_hour()
    {
        var eventos = Tabla("EventosOperacion");
        Assert.Contains("IdEvento BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_EventosOperacion PRIMARY KEY", eventos);
        Assert.Contains("OcurridoEn DATETIME2(3) NOT NULL", eventos);
        Assert.Contains("Tipo VARCHAR(60) NOT NULL", eventos);
        Assert.Contains("Datos NVARCHAR(MAX) NOT NULL", eventos);
        Assert.Contains("Roles VARCHAR(100) NOT NULL", eventos);
        Assert.Contains("IdCuenta UNIQUEIDENTIFIER NULL", eventos);
        Assert.Contains("CHECK (ISJSON(Datos) = 1)", eventos);

        var lluvia = Tabla("LluviaHoraria");
        Assert.Contains("Hora DATETIME2(0) NOT NULL CONSTRAINT PK_LluviaHoraria PRIMARY KEY", lluvia);
        Assert.Contains("PrecipitacionMm DECIMAL(8, 2) NOT NULL", lluvia);
        Assert.Contains("Observada BIT NOT NULL", lluvia);
        Assert.Contains("LeidaEn DATETIME2(0) NOT NULL", lluvia);
        Assert.Contains("CHECK (PrecipitacionMm >= 0)", lluvia);
    }
}
