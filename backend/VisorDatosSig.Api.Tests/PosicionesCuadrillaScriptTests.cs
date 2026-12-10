using System.Text.RegularExpressions;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>Structure of ScriptDatabase/24_Cuadrillas_Posiciones.sql (contract C7) and its place in the migration order (no SQL Server needed).</summary>
public sealed class PosicionesCuadrillaScriptTests
{
    private const string Nombre = "24_Cuadrillas_Posiciones.sql";
    private static string ScriptsDirectory => DatabaseScriptPath.Find() ?? throw new InvalidOperationException("ScriptDatabase not found.");
    private static string Script => File.ReadAllText(Path.Combine(ScriptsDirectory, Nombre));

    private static string Tabla => Regex.Match(Script, @"CREATE TABLE dbo\.PosicionesCuadrilla \((?<body>.*?)\n    \);", RegexOptions.Singleline).Groups["body"].Value;

    [Fact]
    public void The_positions_script_runs_after_sala_and_before_priority_and_is_applied_to_existing_databases()
    {
        var scripts = DatabaseScriptRunner.Scripts.ToList();
        Assert.Equal(scripts.IndexOf("23_Sala_Eventos_Y_Lluvia_Horaria.sql") + 1, scripts.IndexOf(Nombre));
        Assert.Equal(scripts.IndexOf(Nombre) + 1, scripts.IndexOf("25_Prioridad_Tipos_Incidente.sql"));
        Assert.Equal(scripts.OrderBy(s => s, StringComparer.Ordinal), scripts);
        Assert.Contains(Nombre, DatabaseScriptRunner.ScriptsIdempotentes);
        Assert.True(File.Exists(Path.Combine(ScriptsDirectory, Nombre)));
    }

    [Fact]
    public void It_creates_only_what_is_missing_never_touches_rows_and_leaves_the_water_module_alone()
    {
        Assert.StartsWith("USE VisorDatosSIG;", Script);
        Assert.DoesNotMatch(new Regex(@"\bDROP\b|\bDELETE\b|\bTRUNCATE\b|\bINSERT\b|\bUPDATE\b|\bMERGE\b|\bALTER\b", RegexOptions.IgnoreCase), Script);
        Assert.Equal(["PosicionesCuadrilla"], Regex.Matches(Script, @"CREATE TABLE dbo\.(\w+)").Select(m => m.Groups[1].Value));
        Assert.Matches(new Regex(@"IF OBJECT_ID\(N'dbo\.PosicionesCuadrilla', N'U'\) IS NULL\s+BEGIN\s+CREATE TABLE dbo\.PosicionesCuadrilla \("), Script);
        var indices = Regex.Matches(Script, @"CREATE (?:UNIQUE )?INDEX (\w+) ON dbo\.(\w+)");
        Assert.Equal(2, indices.Count);
        foreach (Match indice in indices)
            Assert.Contains($"WHERE name = N'{indice.Groups[1].Value}' AND object_id = OBJECT_ID(N'dbo.{indice.Groups[2].Value}')", Script);
        Assert.DoesNotMatch(new Regex(@"dbo\.(Asignaciones|AsignacionDetalles|MonitoreoTracking|CodigosFijos|Lotes|Manzanas|Vias|Usuarios|UsuariosRoles|Roles)\b"), Script);
    }

    [Fact]
    public void Positions_follow_contract_C7()
    {
        foreach (var columna in new[]
                 {
                     "IdPosicion BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_PosicionesCuadrilla PRIMARY KEY CLUSTERED", "IdCuenta UNIQUEIDENTIFIER NOT NULL",
                     "Lat FLOAT NOT NULL", "Lon FLOAT NOT NULL", "PrecisionM FLOAT NULL", "RumboGrados FLOAT NULL", "VelocidadMs FLOAT NULL",
                     "FechaDispositivo DATETIMEOFFSET NOT NULL", "FechaRecepcion DATETIME2 NOT NULL", "EjecucionesEnCola INT NOT NULL", "Turno VARCHAR(6) NOT NULL"
                 })
            Assert.Contains(columna, Tabla);
        Assert.Contains("FOREIGN KEY (IdCuenta) REFERENCES dbo.Cuentas(IdCuenta)", Tabla);
        Assert.Contains("CHECK (Lat BETWEEN -90 AND 90 AND Lon BETWEEN -180 AND 180)", Tabla);
        Assert.Contains("CHECK ((PrecisionM IS NULL OR PrecisionM >= 0) AND (VelocidadMs IS NULL OR VelocidadMs >= 0) AND (RumboGrados IS NULL OR (RumboGrados >= 0 AND RumboGrados < 360)))", Tabla);
        Assert.Contains("CHECK (EjecucionesEnCola >= 0)", Tabla);
        Assert.Contains("CHECK (Turno IN ('activo', 'fin'))", Tabla);
        Assert.Contains("CREATE INDEX IX_PosicionesCuadrilla_CuentaFecha ON dbo.PosicionesCuadrilla(IdCuenta, FechaRecepcion DESC, IdPosicion DESC);", Script);
        Assert.Contains("CREATE INDEX IX_PosicionesCuadrilla_FechaRecepcion ON dbo.PosicionesCuadrilla(FechaRecepcion);", Script);
    }
}
