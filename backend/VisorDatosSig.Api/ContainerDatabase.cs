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
            if (string.IsNullOrWhiteSpace(adminPassword) || adminPassword.Length < 16 ||
                !adminPassword.Any(char.IsUpper) || !adminPassword.Any(char.IsLower) ||
                !adminPassword.Any(char.IsDigit) || !adminPassword.Any(c => !char.IsLetterOrDigit(c) && !char.IsWhiteSpace(c)) ||
                username.Length is < 1 or > 50 || new[] { "admin", "Juan", "Pedro" }.Contains(username, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException("Required container runtime secrets are missing or invalid.");
            settings.adminRequest = new(username, "Administrador", adminPassword, ["Administrador"]);
        }
        return settings;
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
                return 0;
            }
            if (!await database.RunScriptsAsync()) throw new InvalidOperationException();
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
