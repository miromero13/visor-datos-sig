using System.Text.RegularExpressions;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>Structure of ScriptDatabase/16_Idempotencia_Incidentes.sql and its place in the migration order (no SQL Server needed).</summary>
public sealed class IdempotenciaScriptTests
{
    private const string Nombre = "16_Idempotencia_Incidentes.sql";
    private static string ScriptsDirectory => DatabaseScriptPath.Find() ?? throw new InvalidOperationException("ScriptDatabase not found.");
    private static string Script => File.ReadAllText(Path.Combine(ScriptsDirectory, Nombre));

    [Fact]
    public void The_idempotency_script_runs_right_after_the_notifications_script()
    {
        var scripts = DatabaseScriptRunner.Scripts.ToList();
        Assert.Equal(scripts.IndexOf("15_Notificaciones.sql") + 1, scripts.IndexOf(Nombre));
        Assert.True(File.Exists(Path.Combine(ScriptsDirectory, Nombre)));
    }

    [Fact]
    public void It_creates_only_what_is_missing_and_never_deletes_rows()
    {
        Assert.DoesNotMatch(new Regex(@"\bDROP\b|\bDELETE\b|\bTRUNCATE\b|\bINSERT\b|\bUPDATE\b|\bMERGE\b", RegexOptions.IgnoreCase), Script);
        Assert.Equal(["IncidentesIdempotencia"], Regex.Matches(Script, @"CREATE TABLE dbo\.(\w+)").Select(m => m.Groups[1].Value));
        Assert.Contains("IF OBJECT_ID(N'dbo.IncidentesIdempotencia', N'U') IS NULL", Script);
        Assert.Contains("WHERE name = N'IX_IncidentesIdempotencia_Fecha' AND object_id = OBJECT_ID(N'dbo.IncidentesIdempotencia')", Script);
    }

    [Fact]
    public void A_key_is_unique_per_account_exact_and_points_to_its_incident()
    {
        var tabla = Regex.Match(Script, @"CREATE TABLE dbo\.IncidentesIdempotencia \((?<body>.*?)\n    \);", RegexOptions.Singleline).Groups["body"].Value;
        Assert.Contains("IdCuenta UNIQUEIDENTIFIER NOT NULL", tabla);
        Assert.Contains("Clave VARCHAR(100) COLLATE Latin1_General_BIN2 NOT NULL", tabla);
        Assert.Contains("HashSolicitud CHAR(64) NOT NULL", tabla);
        Assert.Contains("IdIncidente UNIQUEIDENTIFIER NOT NULL", tabla);
        Assert.Contains("FechaRegistro DATETIME2 NOT NULL", tabla);
        Assert.Contains("CONSTRAINT PK_IncidentesIdempotencia PRIMARY KEY CLUSTERED (IdCuenta, Clave)", tabla);
        Assert.Contains("CONSTRAINT FK_IncidentesIdempotencia_Cuenta FOREIGN KEY (IdCuenta) REFERENCES dbo.Cuentas(IdCuenta)", tabla);
        Assert.Contains("CONSTRAINT FK_IncidentesIdempotencia_Incidente FOREIGN KEY (IdIncidente) REFERENCES dbo.Incidentes(IdIncidente)", tabla);
        Assert.Contains("CREATE INDEX IX_IncidentesIdempotencia_Fecha ON dbo.IncidentesIdempotencia(FechaRegistro);", Script);
    }
}
