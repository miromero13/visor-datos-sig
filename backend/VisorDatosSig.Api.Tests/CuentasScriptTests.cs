using System.Text.RegularExpressions;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>Structure of ScriptDatabase/13_cuentas.sql and its place in the migration order (no SQL Server needed).</summary>
public sealed class CuentasScriptTests
{
    private static string ScriptsDirectory => DatabaseScriptPath.Find() ?? throw new InvalidOperationException("ScriptDatabase not found.");
    private static string Script => File.ReadAllText(Path.Combine(ScriptsDirectory, "13_cuentas.sql"));

    [Fact]
    public void The_accounts_script_runs_last_and_scripts_11_and_12_are_not_registered()
    {
        Assert.Equal("13_cuentas.sql", DatabaseScriptRunner.Scripts[^1]);
        Assert.Equal("10_Asignaciones_Tracking.sql", DatabaseScriptRunner.Scripts[^2]);
        Assert.DoesNotContain(DatabaseScriptRunner.Scripts, s => s.StartsWith("11_", StringComparison.Ordinal) || s.StartsWith("12_", StringComparison.Ordinal));
        Assert.All(DatabaseScriptRunner.Scripts, s => Assert.True(File.Exists(Path.Combine(ScriptsDirectory, s)), s));
    }

    [Fact]
    public void Every_table_of_section_7_2_is_created_only_when_missing()
    {
        string[] tables = ["Cuentas", "CuentaRoles", "LugaresGuardados", "DispositivosPush", "SuscripcionesZona", "NotificacionesEnviadas"];
        var created = Regex.Matches(Script, @"CREATE TABLE dbo\.(\w+)").Select(m => m.Groups[1].Value).ToArray();
        Assert.Equal(tables, created);
        foreach (var table in tables)
            Assert.Matches(new Regex($@"IF OBJECT_ID\(N'dbo\.{table}', N'U'\) IS NULL\s+BEGIN\s+CREATE TABLE dbo\.{table} \("), Script);
    }

    [Fact]
    public void Every_index_is_created_only_when_missing()
    {
        var indexes = Regex.Matches(Script, @"CREATE (?:UNIQUE )?INDEX (\w+) ON dbo\.(\w+)");
        Assert.NotEmpty(indexes);
        foreach (Match index in indexes)
            Assert.Contains($"WHERE name = N'{index.Groups[1].Value}' AND object_id = OBJECT_ID(N'dbo.{index.Groups[2].Value}')", Script);
    }

    [Fact]
    public void Google_identity_and_local_link_are_unique_only_when_present()
    {
        Assert.Contains("CREATE UNIQUE INDEX UX_Cuentas_GoogleSub ON dbo.Cuentas(GoogleSub) WHERE GoogleSub IS NOT NULL;", Script);
        Assert.Contains("CREATE UNIQUE INDEX UX_Cuentas_IdUsuarioLocal ON dbo.Cuentas(IdUsuarioLocal) WHERE IdUsuarioLocal IS NOT NULL;", Script);
        Assert.Contains("CHECK (Rol IN ('Ciudadano', 'Validador', 'Cuadrilla', 'Administrador'))", Script);
        Assert.Contains("CHECK (Estado IN ('Activa', 'Suspendida', 'Eliminada'))", Script);
    }

    [Fact]
    public void The_script_seeds_no_accounts()
    {
        Assert.DoesNotMatch(new Regex(@"\bINSERT\b|\bMERGE\b", RegexOptions.IgnoreCase), Script);
    }
}
