using System.Text.RegularExpressions;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>Structure of ScriptDatabase/11_Red_Vial.sql (versioned load) and 12_Ruteo.sql, and the migration order (no SQL Server needed).</summary>
public sealed class RuteoScriptTests
{
    private static string ScriptsDirectory => DatabaseScriptPath.Find() ?? throw new InvalidOperationException("ScriptDatabase not found.");
    private static string Script11 => File.ReadAllText(Path.Combine(ScriptsDirectory, "11_Red_Vial.sql"));
    private static string Script12 => File.ReadAllText(Path.Combine(ScriptsDirectory, "12_Ruteo.sql"));

    private static string Tabla(string script, string tabla) =>
        Regex.Match(script, $@"CREATE TABLE dbo\.{tabla} \((?<body>.*?)\n    \);", RegexOptions.Singleline).Groups["body"].Value;

    [Fact]
    public void Road_network_and_routing_scripts_run_after_assignments_and_before_accounts()
    {
        Assert.Equal(
            ["10_Asignaciones_Tracking.sql", "11_Red_Vial.sql", "12_Ruteo.sql", "13_cuentas.sql", "14_Incidentes.sql", "15_Notificaciones.sql", "16_Idempotencia_Incidentes.sql"],
            // Consecutive in the order; later numbered scripts (17, 18, …) may follow.
            DatabaseScriptRunner.Scripts.SkipWhile(s => s != "10_Asignaciones_Tracking.sql").Take(7).ToArray());
        Assert.All(DatabaseScriptRunner.Scripts, s => Assert.True(File.Exists(Path.Combine(ScriptsDirectory, s)), s));
    }

    [Fact]
    public void Segments_are_versioned_by_snapshot_and_old_databases_are_migrated()
    {
        var tramos = Tabla(Script11, "RedVialTramos");
        Assert.Contains("CONSTRAINT PK_RedVialTramos PRIMARY KEY CLUSTERED (IdInstantanea, IdTramo)", tramos);
        Assert.Contains("IdInstantanea INT NOT NULL", tramos);
        Assert.DoesNotContain("IdTramo BIGINT NOT NULL CONSTRAINT PK_RedVialTramos PRIMARY KEY", Script11);
        // A database created with the first version (PK on IdTramo only) gets the composite key.
        Assert.Contains("ALTER TABLE dbo.RedVialTramos DROP CONSTRAINT PK_RedVialTramos;", Script11);
        Assert.Contains("ALTER TABLE dbo.RedVialTramos ADD CONSTRAINT PK_RedVialTramos PRIMARY KEY CLUSTERED (IdInstantanea, IdTramo);", Script11);
        Assert.Contains("CREATE OR ALTER VIEW dbo.RedVialTramosVigentes", Script11);
        Assert.Contains("INNER JOIN dbo.ArchivosGrafo a ON a.IdInstantanea = t.IdInstantanea AND a.Vigente = 1", Script11);
    }

    [Fact]
    public void Every_table_and_index_of_script_12_is_created_only_when_missing()
    {
        string[] tables = ["RestriccionesTramo", "RutasSolicitadas"];
        Assert.Equal(tables, Regex.Matches(Script12, @"CREATE TABLE dbo\.(\w+)").Select(m => m.Groups[1].Value).ToArray());
        foreach (var table in tables)
            Assert.Matches(new Regex($@"IF OBJECT_ID\(N'dbo\.{table}', N'U'\) IS NULL\s+BEGIN\s+CREATE TABLE dbo\.{table} \("), Script12);
        var indexes = Regex.Matches(Script12, @"CREATE (?:UNIQUE )?INDEX (\w+) ON dbo\.(\w+)");
        Assert.NotEmpty(indexes);
        foreach (Match index in indexes)
            Assert.Contains($"WHERE name = N'{index.Groups[1].Value}' AND object_id = OBJECT_ID(N'dbo.{index.Groups[2].Value}')", Script12);
        Assert.DoesNotMatch(new Regex(@"\bINSERT\b|\bMERGE\b|\bDROP\b", RegexOptions.IgnoreCase), Script12);
    }

    [Fact]
    public void Restrictions_follow_section_7_3_and_point_to_a_segment_of_a_snapshot()
    {
        var t = Tabla(Script12, "RestriccionesTramo");
        foreach (var column in new[] { "IdRestriccion BIGINT IDENTITY(1,1)", "IdTramo BIGINT NOT NULL", "IdInstantanea INT NOT NULL", "IdIncidente UNIQUEIDENTIFIER NULL", "Tipo VARCHAR(12) NOT NULL", "Factor INT NULL", "Desde DATETIME2(0) NOT NULL", "Hasta DATETIME2(0) NULL", "Activa BIT NOT NULL" })
            Assert.Contains(column, t);
        Assert.Contains("FOREIGN KEY (IdInstantanea, IdTramo) REFERENCES dbo.RedVialTramos(IdInstantanea, IdTramo)", t);
        Assert.Contains("CHECK (Tipo IN ('Bloqueo', 'Penalizacion'))", t);
        Assert.Contains("CHECK ((Tipo = 'Bloqueo' AND Factor IS NULL) OR (Tipo = 'Penalizacion' AND Factor >= 1000))", t);
        Assert.Contains("CHECK (Hasta IS NULL OR Hasta > Desde)", t);
        // Incidents arrive in T12, which adds the foreign key.
        Assert.DoesNotContain("REFERENCES dbo.Incidentes", Script12);
        Assert.Contains("FK_RestriccionesTramo_Incidente", Script12);
    }

    [Fact]
    public void Requested_routes_have_no_account_and_no_exact_coordinates_D37()
    {
        var t = Tabla(Script12, "RutasSolicitadas");
        var columns = Regex.Matches(t, @"^\s{8}(\w+) ", RegexOptions.Multiline).Select(m => m.Groups[1].Value).Where(c => c != "CONSTRAINT").ToArray();
        Assert.Equal(["IdRuta", "Fecha", "Canal", "Motor", "Resultado", "CeldaH3Origen"], columns);
        Assert.Contains("CeldaH3Origen BIGINT NULL", t);
        Assert.DoesNotMatch(new Regex(@"IdCuenta|geometry|geography|Lat|Lon", RegexOptions.IgnoreCase), t);
        Assert.Contains("CHECK (Canal IN ('App', 'Web'))", t);
        Assert.Contains("CHECK (Motor IN ('osrm', 'grafo'))", t);
        Assert.Contains("CHECK (Resultado IN ('Ruta', 'SinRuta', 'FueraDeRed'))", t);
    }
}
