using Microsoft.Data.SqlClient;

namespace VisorDatosSig.Api;

// This connection remains open in master throughout inspection, scripts, and marking.
// Pooling is disabled so disposal always releases the session-owned application lock.
public sealed class ContainerDatabaseSql : IContainerDatabase, IAsyncDisposable
{
    private readonly SqlConnection master;
    private readonly DatabaseScriptRunner runner;
    private readonly ContainerDatabaseSettings settings;
    private readonly ConfigurationManager configuration;
    private readonly string scriptsDirectory;
    private const string SchemaValid = """
        SELECT CASE WHEN NOT EXISTS (
            SELECT 1 FROM (VALUES
                ('Usuarios'), ('Roles'), ('UsuariosRoles'), ('MenuOpciones'), ('UsuarioMenu'),
                ('CodigosFijos'), ('Manzanas'), ('Lotes'), ('Vias'), ('PlantillasReporte'),
                ('Asignaciones'), ('AsignacionDetalles'), ('MonitoreoTracking')
            ) required(Name) WHERE OBJECT_ID(N'dbo.' + required.Name, N'U') IS NULL
        ) AND COL_LENGTH('dbo.Vias', 'Nombre') IS NOT NULL
          AND COL_LENGTH('dbo.CodigosFijos', 'IdLote') IS NOT NULL
          AND OBJECT_ID(N'dbo.sp_ActualizarLoteCodigosFijos', N'P') IS NOT NULL
          AND OBJECT_ID(N'dbo.sp_BuscarInmueble', N'P') IS NOT NULL
        THEN 1 ELSE 0 END;
        """;

    public ContainerDatabaseSql(ContainerDatabaseSettings settings) : this(settings, "/app/ScriptDatabase") { }

    internal ContainerDatabaseSql(ContainerDatabaseSettings settings, string scriptsDirectory)
    {
        this.settings = settings;
        this.scriptsDirectory = scriptsDirectory;
        master = new SqlConnection(new SqlConnectionStringBuilder(settings.ConnectionString)
        { InitialCatalog = "master", Pooling = false }.ConnectionString);
        configuration = new ConfigurationManager();
        settings.ApplyConfiguration(configuration);
        runner = new DatabaseScriptRunner(configuration);
    }

    public async Task LockAsync()
    {
        await master.OpenAsync();
        var result = await ScalarAsync("""
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock @Resource=N'VisorDatosSIG.ContainerBootstrap.v1',
                @LockMode='Exclusive', @LockOwner='Session', @LockTimeout=600000;
            SELECT @result;
            """);
        if (result < 0) throw new InvalidOperationException();
    }

    public async Task<ContainerDatabaseState> InspectAsync()
    {
        var unexpected = await ScalarAsync("SELECT COUNT(*) FROM sys.databases WHERE database_id > 4 AND name <> N'VisorDatosSIG';") != 0;
        var exists = await ScalarAsync("SELECT CASE WHEN DB_ID(N'VisorDatosSIG') IS NULL THEN 0 ELSE 1 END;") == 1;
        if (unexpected || !exists) return new(exists, unexpected, false, false);
        await master.ChangeDatabaseAsync("VisorDatosSIG");
        try
        {
            var schema = await ScalarAsync(SchemaValid) == 1;
            var markerExists = await ScalarAsync("SELECT CASE WHEN OBJECT_ID(N'dbo.ContainerDatabaseVersion', N'U') IS NULL THEN 0 ELSE 1 END;") == 1;
            var marker = markerExists && await ScalarAsync("SELECT CASE WHEN COUNT(*) = 1 AND MIN(Version) = 1 THEN 1 ELSE 0 END FROM dbo.ContainerDatabaseVersion;") == 1;
            return new(true, false, marker, schema);
        }
        finally { await master.ChangeDatabaseAsync("master"); }
    }

    public async Task<bool> RunScriptsAsync()
    {
        // Runner diagnostics contain only fixed script names/timings; its result may contain
        // raw SQL exceptions. Deliberately discard Message and never log exceptions here.
        var result = await runner.RunAsync(scriptsDirectory, timeoutOverride: 600);
        return result.Succeeded;
    }

    public async Task<IReadOnlyCollection<string>> AppliedScriptsAsync()
    {
        // The registry comes from its own idempotent script, so the table is defined in one place only.
        if (!(await runner.RunAsync(scriptsDirectory, DatabaseScriptRunner.ScriptRegistro, timeoutOverride: 600)).Succeeded)
            throw new InvalidOperationException();
        await master.ChangeDatabaseAsync("VisorDatosSIG");
        try
        {
            await using var command = master.CreateCommand();
            command.CommandText = "SELECT Script FROM dbo.ScriptsAplicados;";
            command.CommandTimeout = 610;
            var applied = new List<string>();
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync()) applied.Add(reader.GetString(0));
            return applied;
        }
        finally { await master.ChangeDatabaseAsync("master"); }
    }

    public async Task RecordAppliedAsync(IReadOnlyList<string> scripts)
    {
        foreach (var script in scripts) await RecordAsync(script);
    }

    public async Task<bool> ApplyScriptAsync(string script)
    {
        // Same discipline as RunScriptsAsync: the runner message may carry raw SQL text, so only the outcome is used.
        var result = await runner.RunAsync(scriptsDirectory, script, timeoutOverride: 600);
        if (!result.Succeeded) return false;
        await RecordAsync(script);
        return true;
    }

    private async Task RecordAsync(string script)
    {
        await master.ChangeDatabaseAsync("VisorDatosSIG");
        try
        {
            await using var command = master.CreateCommand();
            command.CommandTimeout = 610;
            command.Parameters.Add("@script", System.Data.SqlDbType.NVarChar, 200).Value = script;
            command.CommandText = """
                IF NOT EXISTS (SELECT 1 FROM dbo.ScriptsAplicados WHERE Script = @script)
                    INSERT dbo.ScriptsAplicados (Script) VALUES (@script);
                """;
            await command.ExecuteNonQueryAsync();
        }
        finally { await master.ChangeDatabaseAsync("master"); }
    }

    public async Task HardenAsync()
    {
        await master.ChangeDatabaseAsync("VisorDatosSIG");
        try
        {
            // Fresh database only. The scripts no longer create accounts (T35); disabling any that exist stays as a guard
            // so that the generated administrator is the only active account.
            await using (var disable = master.CreateCommand())
            {
                disable.CommandText = "UPDATE dbo.Usuarios SET Activo = 0;";
                disable.CommandTimeout = 600;
                await disable.ExecuteNonQueryAsync();
            }
            // Reuse the existing creation path, including normalization, uniqueness,
            // random salt, PBKDF2-SHA256/100000, and role-assignment invariants.
            var users = new UserManagementService(configuration,
                Microsoft.Extensions.Logging.Abstractions.NullLogger<UserManagementService>.Instance);
            var admin = await settings.ProvisionAdminAsync(users);
            if (admin is null || !admin.Activo || !admin.Roles.Contains("Administrador"))
                throw new InvalidOperationException();
            await using var permissions = master.CreateCommand();
            permissions.CommandTimeout = 600;
            permissions.Parameters.AddWithValue("@id", admin.Id);
            permissions.CommandText = $"""
                SET XACT_ABORT ON;
                BEGIN TRANSACTION;
                {AdministradorInicial.MenusSql}
                IF NOT EXISTS (SELECT 1 FROM dbo.MenuOpciones WHERE Estado=1)
                    THROW 51000, 'Bootstrap security setup failed.', 1;
                IF (SELECT COUNT(*) FROM dbo.Usuarios WHERE Activo=1) <> 1
                    THROW 51000, 'Bootstrap security setup failed.', 1;
                COMMIT TRANSACTION;
                """;
            await permissions.ExecuteNonQueryAsync();
        }
        finally { await master.ChangeDatabaseAsync("master"); }
    }

    public async Task MarkAsync()
    {
        await master.ChangeDatabaseAsync("VisorDatosSIG");
        try
        {
            if (await ScalarAsync(SchemaValid) != 1) throw new InvalidOperationException();
            await using var command = master.CreateCommand();
            command.CommandTimeout = 600;
            command.CommandText = """
                SET XACT_ABORT ON;
                BEGIN TRANSACTION;
                CREATE TABLE dbo.ContainerDatabaseVersion (
                    Version int NOT NULL PRIMARY KEY CHECK (Version = 1)
                );
                INSERT dbo.ContainerDatabaseVersion (Version) VALUES (1);
                COMMIT TRANSACTION;
                """;
            await command.ExecuteNonQueryAsync();
        }
        finally { await master.ChangeDatabaseAsync("master"); }
    }

    private async Task<int> ScalarAsync(string sql)
    {
        await using var command = master.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = 610;
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    public ValueTask DisposeAsync() => master.DisposeAsync();
}
