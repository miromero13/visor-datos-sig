using System.Text.RegularExpressions;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>Structure of ScriptDatabase/18_Analisis.sql and its place in the migration order (no SQL Server needed).</summary>
public sealed class AnalisisScriptTests
{
    private const string Nombre = "18_Analisis.sql";
    private static string ScriptsDirectory => DatabaseScriptPath.Find() ?? throw new InvalidOperationException("ScriptDatabase not found.");
    private static string Script => File.ReadAllText(Path.Combine(ScriptsDirectory, Nombre));

    private static string Tabla(string nombre) =>
        Regex.Match(Script, @"CREATE TABLE dbo\." + nombre + @" \((?<body>.*?)\n    \);", RegexOptions.Singleline).Groups["body"].Value;

    [Fact]
    public void The_analysis_script_runs_after_the_routing_and_incident_scripts()
    {
        var scripts = DatabaseScriptRunner.Scripts.ToList();
        Assert.Contains(Nombre, scripts);
        Assert.True(scripts.IndexOf(Nombre) > scripts.IndexOf("11_Red_Vial.sql"));
        Assert.True(scripts.IndexOf(Nombre) > scripts.IndexOf("16_Idempotencia_Incidentes.sql"));
        // Numbered order: 17 (cuadrillas) may sit before it, 19 (AlertasLluvia, T26) after it.
        Assert.Equal(scripts.OrderBy(s => s, StringComparer.Ordinal), scripts);
        Assert.True(File.Exists(Path.Combine(ScriptsDirectory, Nombre)));
    }

    [Fact]
    public void It_creates_only_what_is_missing_and_never_touches_rows()
    {
        Assert.StartsWith("USE VisorDatosSIG;", Script);
        // ON DELETE CASCADE is a foreign-key rule (results go with their scenario), not a row deletion.
        Assert.DoesNotMatch(new Regex(@"\bDROP\b|(?<!ON )\bDELETE\b|\bTRUNCATE\b|\bINSERT\b|\bUPDATE\b|\bMERGE\b", RegexOptions.IgnoreCase), Script);
        Assert.Equal(["Hexagonos", "SusceptibilidadTramo", "EscenariosAccesibilidad", "ResultadosAccesibilidad"],
            Regex.Matches(Script, @"CREATE TABLE dbo\.(\w+)").Select(m => m.Groups[1].Value));
        foreach (var tabla in new[] { "Hexagonos", "SusceptibilidadTramo", "EscenariosAccesibilidad", "ResultadosAccesibilidad" })
            Assert.Contains($"IF OBJECT_ID(N'dbo.{tabla}', N'U') IS NULL", Script);
        Assert.DoesNotContain("CREATE TABLE dbo.AlertasLluvia", Script); // T26, script 19
        Assert.DoesNotContain("CREATE TABLE dbo.Servicios", Script);
    }

    [Fact]
    public void Services_get_source_and_date_columns_once()
    {
        Assert.Contains("IF COL_LENGTH(N'dbo.Servicios', N'Fuente') IS NULL", Script);
        Assert.Contains("ALTER TABLE dbo.Servicios ADD Fuente NVARCHAR(300) NULL;", Script);
        Assert.Contains("IF COL_LENGTH(N'dbo.Servicios', N'FechaFuente') IS NULL", Script);
        Assert.Contains("ALTER TABLE dbo.Servicios ADD FechaFuente DATETIME2(0) NULL;", Script);
    }

    [Fact]
    public void Tables_follow_plan_7_5_with_source_and_date()
    {
        var hex = Tabla("Hexagonos");
        Assert.Contains("IdHex BIGINT NOT NULL CONSTRAINT PK_Hexagonos PRIMARY KEY", hex);
        Assert.Contains("Resolucion TINYINT NOT NULL", hex);
        Assert.Contains("Poblacion DECIMAL(12, 2) NOT NULL", hex);
        Assert.Contains("FuentePoblacion NVARCHAR(300) NOT NULL", hex);
        Assert.Contains("FechaFuente DATE NOT NULL", hex);
        Assert.Contains("Geom GEOMETRY NOT NULL", hex);

        var sus = Tabla("SusceptibilidadTramo");
        Assert.Contains("CONSTRAINT PK_SusceptibilidadTramo PRIMARY KEY (IdInstantanea, IdTramo, VersionModelo)", sus);
        Assert.Contains("REFERENCES dbo.RedVialTramos(IdInstantanea, IdTramo)", sus);
        Assert.Contains("Indice DECIMAL(6, 4) NOT NULL", sus);
        Assert.Contains("Clase NVARCHAR(10) NOT NULL", sus);
        Assert.Contains("Fuente NVARCHAR(400) NOT NULL", sus);
        Assert.Contains("FechaModelo DATE NOT NULL", sus);

        var esc = Tabla("EscenariosAccesibilidad");
        Assert.Contains("IdEscenario INT IDENTITY(1,1) CONSTRAINT PK_EscenariosAccesibilidad PRIMARY KEY", esc);
        Assert.Contains("CHECK (Tipo IN ('Base', 'Actual', 'Simulado'))", esc);
        Assert.Contains("CHECK (ISJSON(Tramos) = 1)", esc);
        Assert.DoesNotContain("IdCuenta", esc);

        var res = Tabla("ResultadosAccesibilidad");
        Assert.Contains("CONSTRAINT PK_ResultadosAccesibilidad PRIMARY KEY (IdEscenario, TipoServicio, IdHex)", res);
        Assert.Contains("ON DELETE CASCADE", res);
        Assert.Contains("CHECK (TipoServicio IN ('Hospital', 'Bomberos'))", res);
    }
}
