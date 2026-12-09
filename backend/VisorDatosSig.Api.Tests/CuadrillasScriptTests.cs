using System.Text.RegularExpressions;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>Structure of ScriptDatabase/17_Cuadrillas.sql (§7.4) and its place in the migration order (no SQL Server needed).</summary>
public sealed class CuadrillasScriptTests
{
    private const string Nombre = "17_Cuadrillas.sql";
    private static string ScriptsDirectory => DatabaseScriptPath.Find() ?? throw new InvalidOperationException("ScriptDatabase not found.");
    private static string Script => File.ReadAllText(Path.Combine(ScriptsDirectory, Nombre));

    private static string Tabla(string tabla) =>
        Regex.Match(Script, $@"CREATE TABLE dbo\.{tabla} \((?<body>.*?)\n    \);", RegexOptions.Singleline).Groups["body"].Value;

    [Fact]
    public void The_crews_script_runs_right_after_the_idempotency_script()
    {
        var scripts = DatabaseScriptRunner.Scripts.ToList();
        Assert.Equal(scripts.IndexOf("16_Idempotencia_Incidentes.sql") + 1, scripts.IndexOf(Nombre));
        Assert.Equal(14, scripts.IndexOf(Nombre));
        Assert.True(File.Exists(Path.Combine(ScriptsDirectory, Nombre)));
    }

    [Fact]
    public void It_creates_only_what_is_missing_never_touches_rows_and_leaves_the_water_module_alone()
    {
        Assert.DoesNotMatch(new Regex(@"\bDROP\b|\bDELETE\b|\bTRUNCATE\b|\bINSERT\b|\bUPDATE\b|\bMERGE\b|\bALTER\b", RegexOptions.IgnoreCase), Script);
        string[] tablas = ["OrdenesCuadrilla", "EjecucionesCuadrilla"];
        Assert.Equal(tablas, Regex.Matches(Script, @"CREATE TABLE dbo\.(\w+)").Select(m => m.Groups[1].Value));
        foreach (var tabla in tablas)
            Assert.Matches(new Regex($@"IF OBJECT_ID\(N'dbo\.{tabla}', N'U'\) IS NULL\s+BEGIN\s+CREATE TABLE dbo\.{tabla} \("), Script);
        var indices = Regex.Matches(Script, @"CREATE (?:UNIQUE |SPATIAL )?INDEX (\w+) ON dbo\.(\w+)");
        Assert.NotEmpty(indices);
        foreach (Match indice in indices)
            Assert.Contains($"WHERE name = N'{indice.Groups[1].Value}' AND object_id = OBJECT_ID(N'dbo.{indice.Groups[2].Value}')", Script);
        // Water-module tables (cortes y reconexiones: asignaciones, tracking, códigos fijos, lotes) are not referenced.
        Assert.DoesNotMatch(new Regex(@"dbo\.(Asignaciones|AsignacionDetalles|MonitoreoTracking|CodigosFijos|Lotes|Manzanas|Vias|Usuarios|UsuariosRoles|Roles)\b"), Script);
    }

    [Fact]
    public void Orders_follow_section_7_4()
    {
        var ordenes = Tabla("OrdenesCuadrilla");
        foreach (var columna in new[]
                 {
                     "IdOrden UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_OrdenesCuadrilla PRIMARY KEY CLUSTERED", "IdIncidente UNIQUEIDENTIFIER NULL",
                     "IdCuenta UNIQUEIDENTIFIER NULL", "Tipo VARCHAR(10) NOT NULL", "Estado VARCHAR(10) NOT NULL", "Prioridad VARCHAR(5) NOT NULL",
                     "FechaAsignacion DATETIME2 NOT NULL", "FechaCierre DATETIME2 NULL", "CuentaDesvinculadaEn DATETIME2 NULL"
                 })
            Assert.Contains(columna, ordenes);
        Assert.Contains("CHECK (Tipo IN ('Correctiva', 'Preventiva'))", ordenes);
        Assert.Contains("CHECK (Estado IN ('Asignada', 'Observada', 'Completada', 'Cancelada'))", ordenes);
        Assert.Contains("CHECK (Prioridad IN ('Alta', 'Media', 'Baja'))", ordenes);
        Assert.Contains("CHECK (Tipo = 'Preventiva' OR IdIncidente IS NOT NULL)", ordenes);
        Assert.Contains("FOREIGN KEY (IdIncidente) REFERENCES dbo.Incidentes(IdIncidente)", ordenes);
        Assert.Contains("FOREIGN KEY (IdCuenta) REFERENCES dbo.Cuentas(IdCuenta)", ordenes);
        Assert.Contains("CREATE UNIQUE INDEX UX_OrdenesCuadrilla_IncidenteAbierta ON dbo.OrdenesCuadrilla(IdIncidente) WHERE IdIncidente IS NOT NULL AND Estado IN ('Asignada', 'Observada');", Script);
    }

    [Fact]
    public void Executions_follow_section_7_4_with_a_key_unique_per_crew_account()
    {
        var ejecuciones = Tabla("EjecucionesCuadrilla");
        foreach (var columna in new[]
                 {
                     "IdEjecucion UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_EjecucionesCuadrilla PRIMARY KEY CLUSTERED", "IdOrden UNIQUEIDENTIFIER NOT NULL",
                     "IdCuenta UNIQUEIDENTIFIER NULL", "ClaveIdempotencia VARCHAR(100) COLLATE Latin1_General_BIN2 NOT NULL", "HashSolicitud CHAR(64) NOT NULL",
                     "Resultado VARCHAR(10) NOT NULL", "Observacion NVARCHAR(500) NULL", "FotoClave VARCHAR(100) NULL", "FotoEliminadaEn DATETIME2 NULL",
                     "Geom geometry NULL", "FechaDispositivo DATETIMEOFFSET NOT NULL", "FechaRecepcion DATETIME2 NOT NULL", "CuentaDesvinculadaEn DATETIME2 NULL"
                 })
            Assert.Contains(columna, ejecuciones);
        Assert.Contains("CHECK (Resultado IN ('Resuelto', 'NoResuelto', 'Observado'))", ejecuciones);
        Assert.Contains("CHECK (Geom IS NULL OR Geom.STSrid = 4326)", ejecuciones);
        Assert.Contains("FOREIGN KEY (IdOrden) REFERENCES dbo.OrdenesCuadrilla(IdOrden)", ejecuciones);
        Assert.Contains("FOREIGN KEY (IdCuenta) REFERENCES dbo.Cuentas(IdCuenta)", ejecuciones);
        Assert.Contains("CREATE UNIQUE INDEX UX_EjecucionesCuadrilla_CuentaClave ON dbo.EjecucionesCuadrilla(IdCuenta, ClaveIdempotencia) WHERE IdCuenta IS NOT NULL;", Script);
        Assert.Contains("CREATE INDEX IX_EjecucionesCuadrilla_FotosPendientes ON dbo.EjecucionesCuadrilla(FechaRecepcion) WHERE FotoClave IS NOT NULL AND FotoEliminadaEn IS NULL;", Script);
    }
}
