using System.Text;
using Microsoft.Data.SqlClient;

namespace VisorDatosSig.Api;

// Never format these settings or include exceptions in container diagnostics.
public sealed class ContainerDatabaseSettings
{
    public string ConnectionString { get; }
    private readonly string? signingKey;
    private CreateUserRequest? adminRequest;
    private ContainerDatabaseSettings(string connectionString, string? jwt) => (ConnectionString, signingKey) = (connectionString, jwt);

    public Task<UserListItem?> ProvisionAdminAsync(UserManagementService users) =>
        users.CreateUserAsync(adminRequest ?? throw new InvalidOperationException(), CancellationToken.None);

    public static string? Mode(string[] args) => args.FirstOrDefault() is "--container-api" or "--container-bootstrap" ? args[0] : null;

    public static ContainerDatabaseSettings Create(Func<string, string?> read, bool api)
    {
        var password = read("MSSQL_SA_PASSWORD");
        var jwt = api ? read("Jwt__SigningKey") : null;
        if (string.IsNullOrWhiteSpace(password) || (api && (string.IsNullOrWhiteSpace(jwt) || Encoding.UTF8.GetByteCount(jwt) < 32)))
            throw new InvalidOperationException("Required container runtime secrets are missing or invalid.");
        var builder = new SqlConnectionStringBuilder
        {
            DataSource = "sqlserver,1433", InitialCatalog = "VisorDatosSIG", UserID = "sa", Password = password,
            Encrypt = SqlConnectionEncryptOption.Mandatory, TrustServerCertificate = true, ConnectTimeout = 60
        };
        var settings = new ContainerDatabaseSettings(builder.ConnectionString, jwt);
        if (!api)
        {
            var adminPassword = read("SIG_BOOTSTRAP_ADMIN_PASSWORD");
            var username = (read("SIG_BOOTSTRAP_ADMIN_USERNAME") ?? "sig-admin").Trim();
            if (!AdministradorInicial.ClaveRobusta(adminPassword) || !AdministradorInicial.LoginValido(username))
                throw new InvalidOperationException("Required container runtime secrets are missing or invalid.");
            settings.adminRequest = AdministradorInicial.Solicitud(username, adminPassword!);
        }
        return settings;
    }

    /// <summary>Settings for an explicit connection (SQL Server tests in CI); the same admin rules as <see cref="Create"/>.</summary>
    internal static ContainerDatabaseSettings ForConnection(string connectionString, string adminLogin, string adminPassword)
    {
        if (!AdministradorInicial.ClaveRobusta(adminPassword) || !AdministradorInicial.LoginValido(adminLogin))
            throw new InvalidOperationException("Required container runtime secrets are missing or invalid.");
        return new ContainerDatabaseSettings(connectionString, null) { adminRequest = AdministradorInicial.Solicitud(adminLogin.Trim(), adminPassword) };
    }

    public void Apply(Action<string, string?> write)
    {
        write("ConnectionStrings__MigrationDb", ConnectionString);
        write("ConnectionStrings__DefaultConnection", ConnectionString);
    }

    // Applied last as well: command-line/appsettings must not override the internal endpoint or runtime JWT.
    public void ApplyConfiguration(ConfigurationManager configuration)
    {
        configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:MigrationDb"] = ConnectionString,
            ["ConnectionStrings:DefaultConnection"] = ConnectionString,
            ["Jwt:SigningKey"] = signingKey
        });
    }
}

public sealed record ContainerDatabaseState(bool Exists, bool UnexpectedDatabases, bool ValidMarker, bool ValidSchema);
public interface IContainerDatabase
{
    Task LockAsync();
    Task<ContainerDatabaseState> InspectAsync();
    Task<bool> RunScriptsAsync();
    Task HardenAsync();
    Task MarkAsync();
    /// <summary>Scripts recorded in <c>dbo.ScriptsAplicados</c>; creates the (empty) registry first when it is missing.</summary>
    Task<IReadOnlyCollection<string>> AppliedScriptsAsync();
    /// <summary>Records scripts that already ran (fresh database).</summary>
    Task RecordAppliedAsync(IReadOnlyList<string> scripts);
    /// <summary>Runs one idempotent script and records it only when it succeeded.</summary>
    Task<bool> ApplyScriptAsync(string script);
}

public static class ContainerDatabaseBootstrap
{
    public static async Task<int> RunAsync(IContainerDatabase database, TextWriter error)
    {
        try
        {
            await database.LockAsync();
            var state = await database.InspectAsync();
            if (state.UnexpectedDatabases) throw new InvalidOperationException();
            if (state.Exists)
            {
                if (!state.ValidMarker || !state.ValidSchema) throw new InvalidOperationException();
                // T35: an initialized database gets the idempotent scripts (11+) it is missing, in order. Accounts,
                // passwords, roles and menus are not touched, and the water-module scripts 01–10 never run again.
                foreach (var script in DatabaseScriptRunner.Pendientes(await database.AppliedScriptsAsync()))
                    if (!await database.ApplyScriptAsync(script)) throw new InvalidOperationException();
                return 0;
            }
            if (!await database.RunScriptsAsync()) throw new InvalidOperationException();
            await database.RecordAppliedAsync(DatabaseScriptRunner.ScriptsIdempotentes);
            await database.HardenAsync();
            await database.MarkAsync();
            return 0;
        }
        catch (Exception)
        {
            await error.WriteLineAsync("Container database initialization refused or failed.");
            return 1;
        }
    }
}
