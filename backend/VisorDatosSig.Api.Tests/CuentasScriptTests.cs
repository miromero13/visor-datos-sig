using System.Text.RegularExpressions;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>Structure of ScriptDatabase/13_cuentas.sql and its place in the migration order (no SQL Server needed).</summary>
public sealed class CuentasScriptTests
{
    private static string ScriptsDirectory => DatabaseScriptPath.Find() ?? throw new InvalidOperationException("ScriptDatabase not found.");
    private static string Script => File.ReadAllText(Path.Combine(ScriptsDirectory, "13_cuentas.sql"));

    [Fact]
    public void The_accounts_script_runs_after_the_road_network_and_routing_scripts_and_before_incidents()
    {
        Assert.Equal("16_Idempotencia_Incidentes.sql", DatabaseScriptRunner.Scripts[^1]);
        Assert.Equal("15_Notificaciones.sql", DatabaseScriptRunner.Scripts[^2]);
        Assert.Equal("14_Incidentes.sql", DatabaseScriptRunner.Scripts[^3]);
        Assert.Equal("13_cuentas.sql", DatabaseScriptRunner.Scripts[^4]);
        Assert.Equal("12_Ruteo.sql", DatabaseScriptRunner.Scripts[^5]);
        Assert.Equal("11_Red_Vial.sql", DatabaseScriptRunner.Scripts[^6]);
        Assert.Equal("10_Asignaciones_Tracking.sql", DatabaseScriptRunner.Scripts[^7]);
        Assert.All(DatabaseScriptRunner.Scripts, s => Assert.True(File.Exists(Path.Combine(ScriptsDirectory, s)), s));
    }

    [Fact]
    public void Every_table_of_section_7_2_is_created_only_when_missing()
    {
        string[] tables = ["Cuentas", "CuentaRoles", "CuentaRolesHistorial", "LugaresGuardados", "DispositivosPush", "SuscripcionesZona", "NotificacionesEnviadas"];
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
    public void The_role_history_records_assignments_and_withdrawals_with_who_made_them()
    {
        var table = Regex.Match(Script, @"CREATE TABLE dbo\.CuentaRolesHistorial \((?<body>.*?)\n    \);", RegexOptions.Singleline).Groups["body"].Value;
        Assert.Contains("IdCuenta UNIQUEIDENTIFIER NOT NULL", table);
        Assert.Contains("Rol VARCHAR(20) NOT NULL", table);
        Assert.Contains("Accion VARCHAR(10) NOT NULL", table);
        Assert.Contains("AsignadoPor VARCHAR(36) NOT NULL", table);
        Assert.Contains("Fecha DATETIME2 NOT NULL", table);
        Assert.Contains("CHECK (Accion IN ('Asignado', 'Retirado'))", table);
        Assert.Contains("CHECK (AsignadoPor IN ('configuracion', 'sistema') OR TRY_CONVERT(UNIQUEIDENTIFIER, AsignadoPor) IS NOT NULL)", table);
        Assert.Contains("FOREIGN KEY (IdCuenta) REFERENCES dbo.Cuentas(IdCuenta)", table);
    }

    [Fact]
    public void Spatial_columns_are_geometry_in_srid_4326_and_old_geography_columns_are_converted()
    {
        Assert.DoesNotMatch(new Regex(@"\bgeography\s+(NOT\s+)?NULL", RegexOptions.IgnoreCase), Script);
        var lugares = Regex.Match(Script, @"CREATE TABLE dbo\.LugaresGuardados \((?<body>.*?)\n    \);", RegexOptions.Singleline).Groups["body"].Value;
        Assert.Contains("Geom geometry NOT NULL", lugares);
        Assert.Contains("CONSTRAINT CK_LugaresGuardados_Srid CHECK (Geom.STSrid = 4326)", lugares);
        // Databases created by the first version of the script (geography) are converted in place, keeping the points.
        Assert.Contains("t.name = N'geography'", Script);
        Assert.Contains("geometry::STGeomFromWKB(Geom.STAsBinary(), 4326)", Script);
        Assert.Contains("EXEC sp_rename N'dbo.LugaresGuardados.GeomPlano', N'Geom', N'COLUMN';", Script);
        Assert.Contains("WHERE name = N'CK_LugaresGuardados_Srid' AND parent_object_id = OBJECT_ID(N'dbo.LugaresGuardados')", Script);
    }

    [Fact]
    public void The_script_seeds_no_accounts()
    {
        Assert.DoesNotMatch(new Regex(@"\bINSERT\b|\bMERGE\b", RegexOptions.IgnoreCase), Script);
    }
}
