using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// T35: <c>--create-admin &lt;login&gt;</c>, the one-time way to create the first water-module administrator on a
/// database prepared with <c>--migrate-database</c> (the scripts no longer seed any account). No SQL Server needed:
/// the store is a fake; the SQL store reuses <see cref="UserManagementService.CreateUserAsync"/>.
/// </summary>
public sealed class AdministradorInicialTests
{
    private const string Clave = "Fixture-Only-Admin!123";

    [Fact]
    public async Task Creates_the_first_administrator_with_the_password_from_standard_input()
    {
        var store = new FakeStore();
        var (code, stdout, stderr) = await Run(store, "  ana.admin ", Clave);
        Assert.Equal((0, "Administrator ana.admin created." + Environment.NewLine, ""), (code, stdout, stderr));
        Assert.Equal([("ana.admin", Clave)], store.Creados);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("admin")]
    [InlineData("ADMIN")]
    [InlineData("Juan")]
    [InlineData("pedro")]
    [InlineData("un-login-de-mas-de-cincuenta-caracteres-no-se-acepta-aca")]
    public async Task Refuses_a_missing_reserved_or_too_long_login_without_touching_the_database(string? login)
    {
        var store = new FakeStore();
        var (code, stdout, stderr) = await Run(store, login, Clave);
        Assert.Equal((1, "", "Administrator creation refused: pass a login of 1 to 50 characters other than admin, Juan or Pedro." + Environment.NewLine), (code, stdout, stderr));
        Assert.Equal(0, store.Consultas);
        Assert.Empty(store.Creados);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Short!123")]
    [InlineData("onlylowercasepassword")]
    [InlineData("NOLOWERCASE-PASSWORD-123")]
    [InlineData("No-Digits-In-This-Password")]
    [InlineData("NoSymbolsInThisPassword123")]
    public async Task Refuses_a_weak_password_without_touching_the_database(string? clave)
    {
        var store = new FakeStore();
        var (code, stdout, stderr) = await Run(store, "ana.admin", clave);
        Assert.Equal((1, "", "Administrator creation refused: the password (one line on standard input) needs at least 16 characters with upper case, lower case, a digit and a symbol." + Environment.NewLine), (code, stdout, stderr));
        Assert.Equal(0, store.Consultas);
        Assert.Empty(store.Creados);
    }

    [Fact]
    public async Task Refuses_when_an_active_administrator_already_exists()
    {
        var store = new FakeStore { HayAdministrador = true };
        var (code, stdout, stderr) = await Run(store, "ana.admin", Clave);
        Assert.Equal((1, "", "Administrator creation refused: an active Administrador already exists. Manage users from the web administration." + Environment.NewLine), (code, stdout, stderr));
        Assert.Empty(store.Creados);
    }

    [Fact]
    public async Task Refuses_an_existing_login_without_changing_it()
    {
        var store = new FakeStore { Existente = "ana.admin" };
        var (code, stdout, stderr) = await Run(store, "ana.admin", Clave);
        Assert.Equal((1, "", "Administrator creation refused: that login already exists. Choose another login." + Environment.NewLine), (code, stdout, stderr));
        Assert.Empty(store.Creados);
    }

    [Fact]
    public async Task A_storage_failure_reports_a_fixed_message_without_exception_details()
    {
        var store = new FakeStore { Falla = new InvalidDataException("private diagnostic") };
        var (code, stdout, stderr) = await Run(store, "ana.admin", Clave);
        Assert.Equal((1, "", "Administrator creation failed. Check ConnectionStrings:MigrationDb and that the database scripts were applied." + Environment.NewLine), (code, stdout, stderr));
        Assert.DoesNotContain("private", stderr);
    }

    [Fact]
    public async Task The_cli_refuses_a_reserved_login_before_reading_input_or_connecting()
    {
        var result = await Cli(null, "--create-admin", "admin");
        Assert.Equal((1, "", "Administrator creation refused: pass a login of 1 to 50 characters other than admin, Juan or Pedro." + Environment.NewLine), result);
    }

    [Fact]
    public async Task The_cli_refuses_a_weak_password_read_from_standard_input()
    {
        var result = await Cli("weak\n", "--create-admin", "ana.admin");
        Assert.Equal((1, "", "Administrator creation refused: the password (one line on standard input) needs at least 16 characters with upper case, lower case, a digit and a symbol." + Environment.NewLine), result);
    }

    [Fact]
    public async Task The_cli_reports_a_missing_connection_without_details()
    {
        var result = await Cli(Clave + "\n", "--create-admin", "ana.admin");
        Assert.Equal((1, "", "Administrator creation failed. Check ConnectionStrings:MigrationDb and that the database scripts were applied." + Environment.NewLine), result);
    }

    private static async Task<(int, string, string)> Run(FakeStore store, string? login, string? clave)
    {
        var (stdout, stderr) = (new StringWriter(), new StringWriter());
        var code = await AdministradorInicial.RunAsync(store, login, () => clave, stdout, stderr);
        return (code, stdout.ToString(), stderr.ToString());
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> Cli(string? input, params string[] args)
    {
        var start = new System.Diagnostics.ProcessStartInfo("dotnet")
        { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false };
        start.ArgumentList.Add(typeof(Program).Assembly.Location);
        foreach (var arg in args) start.ArgumentList.Add(arg);
        // Never reach a real database from this test: no connection string is inherited.
        start.Environment.Remove("ConnectionStrings__MigrationDb");
        start.Environment.Remove("ConnectionStrings__DefaultConnection");
        start.Environment["ConnectionStrings__MigrationDb"] = "";
        // The test assembly folder has no appsettings with a connection string.
        start.WorkingDirectory = Path.GetTempPath();
        using var process = System.Diagnostics.Process.Start(start)!;
        if (input is not null) await process.StandardInput.WriteAsync(input);
        process.StandardInput.Close();
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await process.WaitForExitAsync(timeout.Token);
        return (process.ExitCode, await stdout, await stderr);
    }

    private sealed class FakeStore : IAdministradorInicialStore
    {
        public bool HayAdministrador;
        public string? Existente;
        public Exception? Falla;
        public int Consultas;
        public List<(string Login, string Clave)> Creados { get; } = [];

        public Task<bool> HayAdministradorActivoAsync(CancellationToken cancellationToken)
        {
            Consultas++;
            if (Falla is not null) throw Falla;
            return Task.FromResult(HayAdministrador);
        }

        public Task CrearAsync(string login, string clave, CancellationToken cancellationToken)
        {
            if (login == Existente) throw new LoginExistenteException();
            Creados.Add((login, clave));
            return Task.CompletedTask;
        }
    }
}
