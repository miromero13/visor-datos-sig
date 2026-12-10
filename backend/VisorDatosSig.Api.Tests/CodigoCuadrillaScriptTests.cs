using System.Text.RegularExpressions;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>Structure of ScriptDatabase/27_Codigo_Cuadrilla.sql (T68, Sala D10) and its place in the migration order (no SQL Server needed).</summary>
public sealed class CodigoCuadrillaScriptTests
{
    private const string Nombre = "27_Codigo_Cuadrilla.sql";
    private static string ScriptsDirectory => DatabaseScriptPath.Find() ?? throw new InvalidOperationException("ScriptDatabase not found.");
    private static string Script => File.ReadAllText(Path.Combine(ScriptsDirectory, Nombre));

    [Fact]
    public void The_crew_code_script_runs_last_after_26_and_is_applied_to_existing_databases()
    {
        var scripts = DatabaseScriptRunner.Scripts.ToList();
        Assert.Equal(scripts.IndexOf("26_Barrios_Osm.sql") + 1, scripts.IndexOf(Nombre));
        Assert.Equal(Nombre, scripts[^1]);
        Assert.Equal(scripts.OrderBy(s => s, StringComparer.Ordinal), scripts);
        Assert.Contains(Nombre, DatabaseScriptRunner.ScriptsIdempotentes);
        Assert.True(File.Exists(Path.Combine(ScriptsDirectory, Nombre)));
    }

    [Fact]
    public void It_only_adds_what_is_missing_to_dbo_Cuentas_and_never_touches_rows()
    {
        Assert.StartsWith("USE VisorDatosSIG;", Script);
        // S11: no seeding and nothing existing is changed or removed.
        Assert.DoesNotMatch(new Regex(@"\bDROP\b|\bDELETE\b|\bTRUNCATE\b|\bINSERT\b|\bUPDATE\b|\bMERGE\b|\bCREATE TABLE\b", RegexOptions.IgnoreCase), Script);
        Assert.Contains("IF COL_LENGTH(N'dbo.Cuentas', N'CodigoCuadrilla') IS NULL", Script);
        Assert.Contains("ALTER TABLE dbo.Cuentas ADD CodigoCuadrilla VARCHAR(8) COLLATE Latin1_General_100_BIN2 NULL;", Script);
        Assert.Contains("WHERE name = N'CK_Cuentas_CodigoCuadrilla' AND parent_object_id = OBJECT_ID(N'dbo.Cuentas')", Script);
        Assert.Contains("CHECK (CodigoCuadrilla IS NULL OR (DATALENGTH(CodigoCuadrilla) BETWEEN 1 AND 8 AND CodigoCuadrilla NOT LIKE '%[^A-Z0-9-]%'))", Script);
        Assert.Contains("WHERE name = N'UX_Cuentas_CodigoCuadrilla' AND object_id = OBJECT_ID(N'dbo.Cuentas')", Script);
        Assert.Contains("CREATE UNIQUE INDEX UX_Cuentas_CodigoCuadrilla ON dbo.Cuentas(CodigoCuadrilla) WHERE CodigoCuadrilla IS NOT NULL;", Script);
        Assert.DoesNotMatch(new Regex(@"dbo\.(Asignaciones|AsignacionDetalles|MonitoreoTracking|CodigosFijos|Lotes|Manzanas|Vias|Usuarios|UsuariosRoles|Roles)\b"), Script);
    }
}
