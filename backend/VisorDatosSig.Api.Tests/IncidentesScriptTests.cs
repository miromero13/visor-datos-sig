using System.Globalization;
using System.Text.RegularExpressions;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>Structure of ScriptDatabase/14_Incidentes.sql and its place in the migration order (no SQL Server needed).</summary>
public sealed class IncidentesScriptTests
{
    private static string ScriptsDirectory => DatabaseScriptPath.Find() ?? throw new InvalidOperationException("ScriptDatabase not found.");
    private static string Script => File.ReadAllText(Path.Combine(ScriptsDirectory, "14_Incidentes.sql"));

    private static string Tabla(string tabla) =>
        Regex.Match(Script, $@"CREATE TABLE dbo\.{tabla} \((?<body>.*?)\n    \);", RegexOptions.Singleline).Groups["body"].Value;

    [Fact]
    public void The_incidents_script_runs_after_the_accounts_script_and_before_notifications()
    {
        Assert.Equal("16_Idempotencia_Incidentes.sql", DatabaseScriptRunner.Scripts[13]);
        Assert.Equal("15_Notificaciones.sql", DatabaseScriptRunner.Scripts[12]);
        Assert.Equal("14_Incidentes.sql", DatabaseScriptRunner.Scripts[11]);
        Assert.Equal("13_cuentas.sql", DatabaseScriptRunner.Scripts[10]);
        Assert.True(File.Exists(Path.Combine(ScriptsDirectory, "14_Incidentes.sql")));
    }

    [Fact]
    public void Every_table_of_section_7_3_except_restrictions_is_created_only_when_missing()
    {
        string[] tables = ["EntidadesResponsables", "TiposIncidente", "Incidentes", "AnegamientosHistoricos"];
        Assert.Equal(tables, Regex.Matches(Script, @"CREATE TABLE dbo\.(\w+)").Select(m => m.Groups[1].Value).ToArray());
        foreach (var table in tables)
            Assert.Matches(new Regex($@"IF OBJECT_ID\(N'dbo\.{table}', N'U'\) IS NULL\s+BEGIN\s+CREATE TABLE dbo\.{table} \("), Script);
        var indexes = Regex.Matches(Script, @"CREATE (?:UNIQUE |SPATIAL )?INDEX (\w+) ON dbo\.(\w+)");
        Assert.NotEmpty(indexes);
        foreach (Match index in indexes)
            Assert.Contains($"WHERE name = N'{index.Groups[1].Value}' AND object_id = OBJECT_ID(N'dbo.{index.Groups[2].Value}')", Script);
        Assert.DoesNotMatch(new Regex(@"\bDROP\b|\bDELETE\b|\bTRUNCATE\b", RegexOptions.IgnoreCase), Script);
    }

    [Fact]
    public void Columns_follow_section_7_3()
    {
        var tipos = Tabla("TiposIncidente");
        foreach (var column in new[] { "IdTipo INT NOT NULL", "Categoria VARCHAR(20) NOT NULL", "Nombre NVARCHAR(100) NOT NULL", "RestriccionRuteo VARCHAR(12) NOT NULL", "FactorPenalizacion INT NULL", "RadioPenalizacionM INT NULL", "VigenciaPorDefectoHoras INT NOT NULL", "VigenciaHastaResolver BIT NOT NULL", "IdEntidadSugerida INT NULL", "MuestraAvisoSeguridad BIT NOT NULL" })
            Assert.Contains(column, tipos);
        Assert.Contains("CHECK (Categoria IN ('AguaDrenaje', 'TransitoVias', 'ServiciosLimpieza', 'Riesgo'))", tipos);
        Assert.Contains("CHECK (RestriccionRuteo IN ('Ninguna', 'Bloqueo', 'Penalizacion'))", tipos);

        var entidades = Tabla("EntidadesResponsables");
        foreach (var column in new[] { "IdEntidad INT IDENTITY(1,1)", "Nombre NVARCHAR(150) NOT NULL", "CanalOficialUrl NVARCHAR(500) NULL", "CanalOficialTexto NVARCHAR(300) NULL", "Verificado BIT NOT NULL CONSTRAINT DF_EntidadesResponsables_Verificado DEFAULT (0)", "FuenteVerificacion NVARCHAR(500) NULL", "Activa BIT NOT NULL" })
            Assert.Contains(column, entidades);

        var incidentes = Tabla("Incidentes");
        foreach (var column in new[] { "IdIncidente UNIQUEIDENTIFIER NOT NULL", "CodigoSeguimiento VARCHAR(20) NOT NULL", "IdTipo INT NOT NULL", "Estado VARCHAR(10) NOT NULL", "Geom geometry NOT NULL", "CeldaH3 BIGINT NULL", "Descripcion NVARCHAR(500) NULL", "FotoClave VARCHAR(100) NULL", "FotoEliminadaEn DATETIME2 NULL", "Origen VARCHAR(10) NOT NULL", "IdCuentaReportante UNIQUEIDENTIFIER NULL", "CuentaDesvinculadaEn DATETIME2 NULL", "FechaReporte DATETIME2 NOT NULL", "IdValidador UNIQUEIDENTIFIER NULL", "FechaValidacion DATETIME2 NULL", "VigenteHasta DATETIME2 NULL", "IdEntidadDerivada INT NULL", "FechaDerivacion DATETIME2 NULL", "UltimaEvidenciaEn DATETIME2 NULL", "IdIncidenteFusion UNIQUEIDENTIFIER NULL" })
            Assert.Contains(column, incidentes);
        Assert.Contains("CHECK (Estado IN ('Pendiente', 'Validado', 'Derivado', 'Resuelto', 'Expirado', 'Rechazado', 'Fusionado'))", incidentes);
        Assert.Contains("CHECK (Origen IN ('Ciudadano', 'Cuadrilla', 'Validador'))", incidentes);
        Assert.Contains("CHECK (Geom.STSrid = 4326)", incidentes);
        Assert.Contains("FOREIGN KEY (IdCuentaReportante) REFERENCES dbo.Cuentas(IdCuenta)", incidentes);
        Assert.Contains("CONSTRAINT UQ_Incidentes_CodigoSeguimiento UNIQUE (CodigoSeguimiento)", incidentes);

        var anegamientos = Tabla("AnegamientosHistoricos");
        foreach (var column in new[] { "IdRegistro BIGINT IDENTITY(1,1)", "Geom geometry NOT NULL", "Fecha DATETIME2(0) NOT NULL", "Fuente NVARCHAR(300) NOT NULL", "Url NVARCHAR(500) NULL", "Confiabilidad NVARCHAR(20) NULL" })
            Assert.Contains(column, anegamientos);
    }

    [Fact]
    public void Restrictions_and_notifications_get_their_incident_foreign_keys_once()
    {
        Assert.Contains("WHERE name = N'FK_RestriccionesTramo_Incidente' AND parent_object_id = OBJECT_ID(N'dbo.RestriccionesTramo')", Script);
        Assert.Contains("ADD CONSTRAINT FK_RestriccionesTramo_Incidente FOREIGN KEY (IdIncidente) REFERENCES dbo.Incidentes(IdIncidente);", Script);
        Assert.Contains("WHERE name = N'FK_NotificacionesEnviadas_Incidente' AND parent_object_id = OBJECT_ID(N'dbo.NotificacionesEnviadas')", Script);
        Assert.Contains("ADD CONSTRAINT FK_NotificacionesEnviadas_Incidente FOREIGN KEY (IdIncidente) REFERENCES dbo.Incidentes(IdIncidente);", Script);
    }

    [Fact]
    public void Only_the_catalog_of_section_3_1_is_seeded_and_it_matches_the_api_catalog()
    {
        // "Todo es real": no entities (P12), no incidents, no historical floods.
        var inserts = Regex.Matches(Script, @"\bINSERT\s+(?:INTO\s+)?dbo\.(\w+)", RegexOptions.IgnoreCase).Select(m => m.Groups[1].Value).ToArray();
        Assert.Equal(["TiposIncidente"], inserts);
        Assert.DoesNotMatch(new Regex(@"\bMERGE\b|\bUPDATE\b", RegexOptions.IgnoreCase), Script);
        Assert.Contains("WHERE NOT EXISTS (SELECT 1 FROM dbo.TiposIncidente t WHERE t.IdTipo = v.IdTipo)", Script);

        var filas = Regex.Matches(Script, @"\((\d+), '(\w+)', '(\w+)', N'([^']+)', '(\w+)', (\d+), (0|1), (0|1)\)")
            .Select(m => new TipoIncidente(
                int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), m.Groups[2].Value, m.Groups[3].Value, m.Groups[4].Value, m.Groups[5].Value,
                null, null, int.Parse(m.Groups[6].Value, CultureInfo.InvariantCulture), m.Groups[7].Value == "1", null, m.Groups[8].Value == "1"))
            .ToArray();
        Assert.Equal(CatalogoIncidentes.Tipos.ToArray(), filas);
        Assert.Equal(15, filas.Length);
        // Penalty factor and radius are not invented: they stay NULL until an administrator sets them.
        Assert.DoesNotMatch(new Regex(@"FactorPenalizacion,\s*RadioPenalizacionM", RegexOptions.IgnoreCase), Regex.Match(Script, @"INSERT dbo\.TiposIncidente \(([^)]*)\)").Groups[1].Value);
    }

    [Fact]
    public void The_routing_script_points_to_script_14_for_the_incident_foreign_key()
    {
        var script12 = File.ReadAllText(Path.Combine(ScriptsDirectory, "12_Ruteo.sql"));
        Assert.Contains("14_Incidentes.sql", script12);
    }
}
