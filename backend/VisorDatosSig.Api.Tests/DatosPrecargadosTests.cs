using System.Text.RegularExpressions;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// T35 (S11: "no queremos en ninguna lado datos de pruebas o datos precargados"): the scripts create no account and the
/// documentation publishes no password; the CodigoFijo state simulation no longer exists. No SQL Server needed.
/// </summary>
public sealed class DatosPrecargadosTests
{
    private static string ScriptsDirectory => DatabaseScriptPath.Find() ?? throw new InvalidOperationException("ScriptDatabase not found.");
    private static string Leer(string nombre) => File.ReadAllText(Path.Combine(ScriptsDirectory, nombre));

    [Theory]
    [InlineData("01_CrearBD.sql")]
    [InlineData("07_Roles_Usuarios_Menu.sql")]
    public void The_water_module_scripts_create_no_user_account(string script)
    {
        var sql = Leer(script);
        Assert.DoesNotMatch(new Regex(@"INSERT\s+(INTO\s+)?dbo\.Usuarios\b", RegexOptions.IgnoreCase), sql);
        Assert.DoesNotMatch(new Regex(@"INSERT\s+(INTO\s+)?dbo\.UsuariosRoles\b", RegexOptions.IgnoreCase), sql);
        Assert.DoesNotMatch(new Regex(@"N'(admin|Juan|Pedro)'", RegexOptions.IgnoreCase), sql);
        // No fixed PBKDF2 hash or salt (32 bytes in hex) anywhere.
        Assert.DoesNotMatch(new Regex("0x[0-9A-F]{64}", RegexOptions.IgnoreCase), sql);
        Assert.DoesNotContain("Admin123", sql);
    }

    [Theory]
    [InlineData("01_CrearBD.sql")]
    [InlineData("07_Roles_Usuarios_Menu.sql")]
    public void The_scripts_never_delete_or_disable_existing_accounts_automatically(string script)
    {
        var sql = Leer(script);
        Assert.DoesNotMatch(new Regex(@"\b(DELETE|TRUNCATE)\b[^;]*\bdbo\.Usuarios", RegexOptions.IgnoreCase), sql);
        Assert.DoesNotMatch(new Regex(@"UPDATE\s+dbo\.Usuarios\b", RegexOptions.IgnoreCase), sql);
    }

    [Fact]
    public void The_role_catalog_is_kept()
    {
        var crear = Leer("01_CrearBD.sql");
        var roles = Leer("07_Roles_Usuarios_Menu.sql");
        foreach (var rol in new[] { "Administrador", "Catastro", "Lecturador", "Cortador", "Reconexion" })
        {
            Assert.Contains($"('{rol}',", crear);
            Assert.Contains($"('{rol}',", roles);
        }
        Assert.Contains("MERGE dbo.Roles AS destino", roles);
    }

    [Fact]
    public void The_user_creation_guide_publishes_no_password_and_points_to_the_supported_paths()
    {
        var guia = Leer("03_Crear_Usuario.md");
        Assert.DoesNotContain("Admin123", guia);
        Assert.DoesNotMatch(new Regex(@"GenerarHash\(""[^""]+"""), guia);
        Assert.Contains("ADMIN_EMAIL", guia);
        Assert.Contains("--container-bootstrap", guia);
        Assert.Contains("--create-admin", guia);
        // The procedure for databases created with the former seeds.
        Assert.Contains("UPDATE dbo.Usuarios SET Activo = 0 WHERE Login IN (N'admin', N'Juan', N'Pedro')", guia);
    }

    [Fact]
    public void The_fixed_code_state_simulation_is_gone()
    {
        var api = typeof(Program).Assembly;
        Assert.Null(api.GetType("VisorDatosSig.Api.CodigoFijoSimulationService"));
        Assert.Null(api.GetType("VisorDatosSig.Api.CodigoFijoSimulationResult"));
        Assert.Null(api.GetType("SimulationRequest"));
        var program = File.ReadAllText(Path.Combine(Path.GetDirectoryName(ScriptsDirectory)!, "backend", "VisorDatosSig.Api", "Program.cs"));
        Assert.DoesNotContain("simulate-states", program);
    }
}
