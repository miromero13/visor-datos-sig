using System.Text.RegularExpressions;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// Structure of ScriptDatabase/28_Rutas_Sin_Ruta_Segura.sql (T70, S32 C8) and its place in the migration order (no SQL
/// Server needed): <c>dbo.RutasSolicitadas.Resultado</c> admits <c>SinRutaSegura</c>.
/// </summary>
public sealed class RutasSinRutaSeguraScriptTests
{
    private const string Nombre = "28_Rutas_Sin_Ruta_Segura.sql";
    private static string ScriptsDirectory => DatabaseScriptPath.Find() ?? throw new InvalidOperationException("ScriptDatabase not found.");
    private static string Script => File.ReadAllText(Path.Combine(ScriptsDirectory, Nombre));

    [Fact]
    public void It_runs_after_27_and_before_29_and_is_applied_to_existing_databases()
    {
        var scripts = DatabaseScriptRunner.Scripts.ToList();
        Assert.Equal(scripts.IndexOf("27_Codigo_Cuadrilla.sql") + 1, scripts.IndexOf(Nombre));
        Assert.Equal(Nombre, scripts[^2]);
        Assert.Equal(scripts.OrderBy(s => s, StringComparer.Ordinal), scripts);
        Assert.Contains(Nombre, DatabaseScriptRunner.ScriptsIdempotentes);
        Assert.True(File.Exists(Path.Combine(ScriptsDirectory, Nombre)));
    }

    [Fact]
    public void It_widens_the_result_and_admits_SinRutaSegura_only_when_missing_and_never_touches_rows()
    {
        Assert.StartsWith("USE VisorDatosSIG;", Script);
        Assert.DoesNotMatch(new Regex(@"\bDELETE\b|\bTRUNCATE\b|\bINSERT\b|\bUPDATE\b|\bMERGE\b|\bCREATE TABLE\b|\bDROP TABLE\b|\bDROP COLUMN\b", RegexOptions.IgnoreCase), Script);
        // The old CHECK is dropped only while it lacks the new value, and the column is widened only while shorter.
        Assert.Contains("AND definition NOT LIKE N'%SinRutaSegura%')", Script);
        Assert.Contains("ALTER TABLE dbo.RutasSolicitadas DROP CONSTRAINT CK_RutasSolicitadas_Resultado;", Script);
        Assert.Contains("AND max_length < 16)", Script);
        Assert.Contains("ALTER TABLE dbo.RutasSolicitadas ALTER COLUMN Resultado VARCHAR(16) NOT NULL;", Script);
        Assert.Contains("CHECK (Resultado IN ('Ruta', 'SinRuta', 'FueraDeRed', 'SinRutaSegura'))", Script);
        // The value fits the column and matches the API constant.
        Assert.True(ResultadosRuta.SinRutaSegura.Length <= 16);
        Assert.Equal("SinRutaSegura", ResultadosRuta.SinRutaSegura);
        Assert.DoesNotMatch(new Regex(@"dbo\.(Asignaciones|AsignacionDetalles|MonitoreoTracking|CodigosFijos|Lotes|Manzanas|Vias|Usuarios|UsuariosRoles|Roles)\b"), Script);
    }
}
