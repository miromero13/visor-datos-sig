using Microsoft.Data.SqlClient;
using Xunit;

namespace VisorDatosSig.Api.Tests;

public class ContainerDatabaseTests
{
    [Theory]
    [InlineData(null, null, false)]
    [InlineData("", null, false)]
    [InlineData("  ", null, false)]
    [InlineData(null, "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", true)]
    [InlineData("test-only-password", null, true)]
    [InlineData("test-only-password", "", true)]
    [InlineData("test-only-password", "                                ", true)]
    [InlineData("test-only-password", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", true)]
    public void MissingSecretsFailClosedWithoutFallback(string? password, string? jwt, bool api)
    {
        var env = new Dictionary<string, string?> { ["MSSQL_SA_PASSWORD"] = password,
            ["Jwt__SigningKey"] = jwt, ["ConnectionStrings__MigrationDb"] = "external",
            ["ConnectionStrings__DefaultConnection"] = "external" };
        Assert.Throws<InvalidOperationException>(() => ContainerDatabaseSettings.Create(env.GetValueOrDefault, api));
        Assert.Equal("external", env["ConnectionStrings__MigrationDb"]);
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData(true, "éééééééééééééééé")]
    public void InternalConnectionCannotUseExternalConfiguration(bool api, string? jwt)
    {
        var settings = ContainerDatabaseSettings.Create(key => key switch {
            "MSSQL_SA_PASSWORD" => "test-only;\"password'", "Jwt__SigningKey" => jwt,
            "SIG_BOOTSTRAP_ADMIN_PASSWORD" => "Fixture-Only-Admin!123", "SIG_BOOTSTRAP_ADMIN_USERNAME" => null, _ => "external" }, api);
        var cs = new SqlConnectionStringBuilder(settings.ConnectionString);
        Assert.Equal("sqlserver,1433", cs.DataSource);
        Assert.Equal("VisorDatosSIG", cs.InitialCatalog);
        Assert.Equal("sa", cs.UserID);
        Assert.Equal("test-only;\"password'", cs.Password);
        Assert.Equal(60, cs.ConnectTimeout);
        Assert.Equal(SqlConnectionEncryptOption.Mandatory, cs.Encrypt);
        Assert.True(cs.TrustServerCertificate);
        var env = new Dictionary<string, string?>();
        settings.Apply((key, value) => env[key] = value);
        Assert.Equal(settings.ConnectionString, env["ConnectionStrings__MigrationDb"]);
        Assert.Equal(settings.ConnectionString, env["ConnectionStrings__DefaultConnection"]);
        var config = new Microsoft.Extensions.Configuration.ConfigurationManager();
        config["ConnectionStrings:MigrationDb"] = "external";
        config["ConnectionStrings:DefaultConnection"] = "external";
        config["Jwt:SigningKey"] = "external";
        settings.ApplyConfiguration(config);
        Assert.Equal(settings.ConnectionString, config["ConnectionStrings:MigrationDb"]);
        Assert.Equal(settings.ConnectionString, config["ConnectionStrings:DefaultConnection"]);
        Assert.Equal(jwt, config["Jwt:SigningKey"]);
    }

    [Theory]
    [InlineData("admin")]
    [InlineData("ADMIN")]
    [InlineData("Juan")]
    [InlineData("Pedro")]
    public void ReservedSeedAdministratorIsRejectedBeforeDatabaseWork(string username)
    {
        Assert.Throws<InvalidOperationException>(() => ContainerDatabaseSettings.Create(key => key switch
        {
            "MSSQL_SA_PASSWORD" => "test-only-password",
            "SIG_BOOTSTRAP_ADMIN_PASSWORD" => "Fixture-Only-Admin!123",
            "SIG_BOOTSTRAP_ADMIN_USERNAME" => username,
            _ => null
        }, api: false));
    }

    [Theory]
    [InlineData(false, false, false, false, true, 1, 1, 0)]
    [InlineData(true, false, true, true, true, 0, 0, 0)]
    [InlineData(true, false, false, true, true, 0, 0, 1)]
    [InlineData(true, false, true, false, true, 0, 0, 1)]
    [InlineData(false, true, false, false, true, 0, 0, 1)]
    [InlineData(true, true, true, true, true, 0, 0, 1)]
    [InlineData(false, false, false, false, false, 1, 0, 1)]
    public async Task BootstrapDecisions(bool exists, bool unexpected, bool marker, bool schema,
        bool scriptsSucceed, int scripts, int marks, int exit)
    {
        var db = new FakeDatabase(new(exists, unexpected, marker, schema), scriptsSucceed);
        var output = new StringWriter();
        Assert.Equal(exit, await ContainerDatabaseBootstrap.RunAsync(db, output));
        Assert.Equal(scripts, db.Scripts);
        Assert.Equal(marks, db.Marks);
        Assert.Equal(exit == 0 ? "" : "Container database initialization refused or failed." + Environment.NewLine, output.ToString());
        Assert.Equal("lock", db.Events[0]);
        Assert.Equal("inspect", db.Events[1]);
        if (marks == 1) Assert.Equal(new[] { "lock", "inspect", "scripts", "harden", "mark" }, db.Events);
    }

    [Fact]
    public async Task LockFailureNeverReadsOrWritesAndDoesNotLeakException()
    {
        var db = new FakeDatabase(new(false, false, false, false), true) { LockFails = true };
        var output = new StringWriter();
        Assert.Equal(1, await ContainerDatabaseBootstrap.RunAsync(db, output));
        Assert.Equal(new[] { "lock" }, db.Events);
        Assert.Equal("Container database initialization refused or failed." + Environment.NewLine, output.ToString());
        Assert.Equal(0, db.Marks);
        Assert.Equal(0, db.Scripts);
    }

    [Fact]
    public void ExistingMigrationCommandIsNotAContainerMode()
    {
        Assert.Null(ContainerDatabaseSettings.Mode(["--migrate-database", "--timeout", "750"]));
        Assert.Equal("--container-api", ContainerDatabaseSettings.Mode(["--container-api"]));
        Assert.Equal("--container-bootstrap", ContainerDatabaseSettings.Mode(["--container-bootstrap"]));
    }

    [Theory]
    [InlineData("--container-api")]
    [InlineData("--container-bootstrap")]
    public async Task ContainerCliRejectsAbsentSecretsWithoutOutputOrPrivateDiagnostics(string mode)
    {
        var result = await RunCli(mode);
        Assert.Equal(1, result.ExitCode);
        Assert.Equal("", result.Stdout);
        Assert.Equal("Container startup refused or failed." + Environment.NewLine, result.Stderr);
    }

    [Fact]
    public async Task BootstrapHelpReportsActualDefaultLogin()
    {
        var result = await RunCli("--container-bootstrap", "--help");
        Assert.Equal(0, result.ExitCode);
        Assert.Equal("", result.Stderr);
        Assert.Contains("default sig-admin", result.Stdout);
    }

    [Fact]
    public async Task ExistingMigrationCliStillRejectsMissingExplicitScriptDirectory()
    {
        var result = await RunCli("--migrate-database", "/nonexistent-sig-script-directory");
        Assert.Equal(1, result.ExitCode);
        Assert.Equal("", result.Stdout);
        Assert.Equal("Database migration failed: ScriptDatabase directory was not found. Pass its path as the optional argument." + Environment.NewLine, result.Stderr);
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunCli(params string[] args)
    {
        var start = new System.Diagnostics.ProcessStartInfo("dotnet")
        { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        start.ArgumentList.Add(typeof(Program).Assembly.Location);
        foreach (var arg in args) start.ArgumentList.Add(arg);
        // Explicit removals: never inspect or inherit runtime secrets for these guard tests.
        start.Environment.Remove("MSSQL_SA_PASSWORD");
        start.Environment.Remove("Jwt__SigningKey");
        start.Environment.Remove("SIG_BOOTSTRAP_ADMIN_PASSWORD");
        start.Environment.Remove("SIG_BOOTSTRAP_ADMIN_USERNAME");
        using var process = System.Diagnostics.Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await process.WaitForExitAsync(timeout.Token);
        return (process.ExitCode, await stdout, await stderr);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("                ")]
    [InlineData("Short!123")]
    [InlineData("onlylowercasepassword")]
    public void BootstrapRequiresRobustNewAdminSecret(string? password)
    {
        Assert.Throws<InvalidOperationException>(() => ContainerDatabaseSettings.Create(key => key switch {
            "MSSQL_SA_PASSWORD" => "fixture-only-sql", "SIG_BOOTSTRAP_ADMIN_PASSWORD" => password, _ => null }, false));
    }

    [Fact]
    public async Task HardeningFailureNeverMarksOrLeaksAndMarkedDatabaseNeverHardens()
    {
        var db = new FakeDatabase(new(false, false, false, false), true) { HardenFails = true };
        var output = new StringWriter();
        Assert.Equal(1, await ContainerDatabaseBootstrap.RunAsync(db, output));
        Assert.Equal(0, db.Marks);
        Assert.Equal(new[] { "lock", "inspect", "scripts", "harden" }, db.Events);
        Assert.Equal("Container database initialization refused or failed." + Environment.NewLine, output.ToString());
        db = new FakeDatabase(new(true, false, true, true), true) { HardenFails = true };
        Assert.Equal(0, await ContainerDatabaseBootstrap.RunAsync(db, new StringWriter()));
        Assert.Equal(new[] { "lock", "inspect" }, db.Events);
    }

    private sealed class FakeDatabase(ContainerDatabaseState state, bool succeed) : IContainerDatabase
    {
        public List<string> Events { get; } = [];
        public int Scripts, Marks;
        public bool LockFails, HardenFails;
        public Task HardenAsync() { Events.Add("harden"); if (HardenFails) throw new Exception("private diagnostic"); return Task.CompletedTask; }
        public Task LockAsync() { Events.Add("lock"); if (LockFails) throw new Exception("private diagnostic"); return Task.CompletedTask; }
        public Task<ContainerDatabaseState> InspectAsync() { Events.Add("inspect"); return Task.FromResult(state); }
        public Task<bool> RunScriptsAsync() { Events.Add("scripts"); Scripts++; return Task.FromResult(succeed); }
        public Task MarkAsync() { Events.Add("mark"); Marks++; return Task.CompletedTask; }
    }
}
