using AlertaCore;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Testcontainers.MsSql;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// ScriptDatabase/17_Cuadrillas.sql (after 11 to 16, each run twice) with <see cref="SqlCuadrillaRepository"/> and the
/// PATCH of saved places (<see cref="SqlLugarRepository.ActualizarAsync"/>), against a real SQL Server. CI only
/// (see <see cref="SqlServerContainerFactAttribute"/>); locally they are reported as skipped and need no Docker.
/// </summary>
public sealed class SqlCuadrillaRepositoryTests : IAsyncLifetime
{
    private MsSqlContainer? container;
    private IConfiguration configuration = null!;
    private string database = null!;
    private readonly Guid ana = Guid.NewGuid();
    private readonly Guid beto = Guid.NewGuid();
    private readonly Guid validador = Guid.NewGuid();
    private static readonly DateTimeOffset T0 = DateTimeOffset.Parse("2026-12-09T12:00:00Z");

    public async Task InitializeAsync()
    {
        if (!SqlServerContainerFactAttribute.Enabled) return;
        container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();
        await container.StartAsync();
        var master = new SqlConnectionStringBuilder(container.GetConnectionString()) { InitialCatalog = "master" }.ConnectionString;
        await Execute(master, "CREATE DATABASE VisorDatosSIG;");
        database = new SqlConnectionStringBuilder(master) { InitialCatalog = "VisorDatosSIG" }.ConnectionString;
        await Execute(database, """
            CREATE TABLE dbo.Usuarios(
                IdUsuario INT IDENTITY PRIMARY KEY, Login NVARCHAR(50) NOT NULL UNIQUE, Nombre NVARCHAR(120) NOT NULL,
                PasswordHash VARBINARY(32) NOT NULL, PasswordSalt VARBINARY(32) NOT NULL, Iteraciones INT NOT NULL, Activo BIT NOT NULL);
            """);
        configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:MigrationDb"] = database }).Build();
        var scripts = DatabaseScriptPath.Find() ?? throw new InvalidOperationException("ScriptDatabase not found.");
        for (var run = 0; run < 2; run++)
            foreach (var script in new[] { "11_Red_Vial.sql", "12_Ruteo.sql", "13_cuentas.sql", "14_Incidentes.sql", "15_Notificaciones.sql", "16_Idempotencia_Incidentes.sql", "17_Cuadrillas.sql" })
            {
                var result = await new DatabaseScriptRunner(configuration).RunAsync(scripts, script);
                Assert.True(result.Succeeded, result.Message);
            }
        await Execute(database, $"""
            INSERT dbo.Cuentas (IdCuenta, GoogleSub, Email, EmailVerificado, Nombre) VALUES
                ('{ana}', N'sub-ana', N'ana@example.com', 1, N'Ana'), ('{beto}', N'sub-beto', N'beto@example.com', 1, N'Beto'),
                ('{validador}', N'sub-val', N'val@example.com', 1, N'Val');
            INSERT dbo.CuentaRoles (IdCuenta, Rol) VALUES ('{ana}', 'Cuadrilla'), ('{beto}', 'Cuadrilla'), ('{validador}', 'Validador');
            INSERT dbo.InstantaneasOsm (Fuente, FechaExtracto, Suma, UsadoPor) VALUES (N'prueba', '2025-12-08T00:00:00', REPLICATE('a', 64), 'Grafo');
            INSERT dbo.RedVialNodos (IdNodo, Geom) VALUES (50, geometry::Point(-63.18, -17.78, 4326)), (51, geometry::Point(-63.178, -17.78, 4326));
            INSERT dbo.RedVialTramos (IdTramo, OsmWayId, IdNodoOrigen, IdNodoDestino, Clase, SentidoUnico, LongitudM, VelocidadKmh, IdInstantanea, Geom)
            VALUES (60, 6, 50, 51, 'residential', 0, 211.99, 30, 1, geometry::STGeomFromText('LINESTRING (-63.18 -17.78, -63.178 -17.78)', 4326));
            """);
    }

    public async Task DisposeAsync()
    {
        if (container is not null) await container.DisposeAsync();
    }

    private static async Task Execute(string connectionString, string sql)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private async Task<object?> Scalar(string sql)
    {
        await using var connection = new SqlConnection(database);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync();
    }

    private int codigos;

    /// <summary>A Validado Sumidero tapado incident with one active restriction on segment 60.</summary>
    private async Task<(Guid Incidente, long Restriccion)> IncidenteValidado()
    {
        var incidentes = new SqlIncidenteRepository(configuration);
        var incidente = new Incidente(Guid.NewGuid(), $"AC-00000-{Interlocked.Increment(ref codigos):00000}", 2, EstadosIncidente.Pendiente, -17.7801, -63.179, null, null, null, null,
            OrigenesIncidente.Ciudadano, null, null, T0);
        await incidentes.InsertarAsync(incidente, CancellationToken.None);
        Assert.True(await incidentes.ActualizarAsync(incidente with { Estado = EstadosIncidente.Validado, IdValidador = validador, FechaValidacion = T0 }, EstadosIncidente.Pendiente, CancellationToken.None));
        var restriccion = await new SqlRestriccionRepository(configuration).InsertarAsync(1, new NuevaRestriccion(60, RestrictionKind.Penalizacion, 1500, T0, T0.AddDays(7), incidente.IdIncidente), T0, CancellationToken.None);
        return (incidente.IdIncidente, restriccion.IdRestriccion);
    }

    private static OrdenCuadrilla Orden(Guid incidente, Guid cuenta, DateTimeOffset? fecha = null) =>
        new(Guid.NewGuid(), incidente, cuenta, TiposOrden.Correctiva, EstadosOrden.Asignada, PrioridadesOrden.Alta, "Llevar sonda", null, fecha ?? T0);

    private static EjecucionCuadrilla Ejecucion(Guid orden, Guid cuenta, string clave, string resultado = ResultadosEjecucion.Resuelto, string hash = "", string? foto = null) =>
        new(Guid.NewGuid(), orden, cuenta, clave, hash.Length == 64 ? hash : new string('b', 64), resultado, "Destapado", foto, null, -17.7801, -63.179,
            DateTimeOffset.Parse("2026-12-09T10:15:00-04:00"), T0.AddHours(3));

    [SqlServerContainerFact]
    public async Task An_incident_has_one_open_order_and_the_lists_filter_by_state_account_and_date()
    {
        var repo = new SqlCuadrillaRepository(configuration);
        var (incidente, _) = await IncidenteValidado();
        var (otro, _) = await IncidenteValidado();
        var primera = Orden(incidente, ana);

        Assert.Null(await repo.InsertarOrdenAsync(primera, CancellationToken.None));
        Assert.Equal(primera.IdOrden, (await repo.InsertarOrdenAsync(Orden(incidente, beto), CancellationToken.None))?.IdOrden);
        var segunda = Orden(otro, beto, T0.AddHours(1));
        Assert.Null(await repo.InsertarOrdenAsync(segunda, CancellationToken.None));

        Assert.Equal(primera, await repo.ObtenerOrdenAsync(primera.IdOrden, CancellationToken.None));
        Assert.Equal([segunda.IdOrden, primera.IdOrden], (await repo.ListarOrdenesAsync(new FiltroOrdenes([], null, null, null, 1, 50), CancellationToken.None)).Items.Select(o => o.IdOrden));
        Assert.Equal([primera.IdOrden], (await repo.ListarOrdenesAsync(new FiltroOrdenes([EstadosOrden.Asignada], ana, T0, T0.AddMinutes(30), 1, 50), CancellationToken.None)).Items.Select(o => o.IdOrden));
        Assert.Equal([segunda.IdOrden], (await repo.ListarDeCuentaAsync(beto, EstadosOrden.Abiertos, CancellationToken.None)).Select(o => o.IdOrden));

        // Optimistic update: the expected state and account must still match.
        var cancelada = primera with { Estado = EstadosOrden.Cancelada, FechaCierre = T0.AddHours(2) };
        Assert.False(await repo.ActualizarOrdenAsync(cancelada, EstadosOrden.Asignada, beto, CancellationToken.None));
        Assert.True(await repo.ActualizarOrdenAsync(cancelada, EstadosOrden.Asignada, ana, CancellationToken.None));
        Assert.False(await repo.ActualizarOrdenAsync(cancelada, EstadosOrden.Asignada, ana, CancellationToken.None));
        // A cancelled order frees the incident for a new one.
        Assert.Null(await repo.InsertarOrdenAsync(Orden(incidente, beto), CancellationToken.None));
    }

    [SqlServerContainerFact]
    public async Task Resuelto_stores_the_execution_completes_the_order_resolves_the_incident_and_lifts_its_restriction_in_one_transaction()
    {
        var repo = new SqlCuadrillaRepository(configuration);
        var (incidente, restriccion) = await IncidenteValidado();
        var orden = Orden(incidente, ana);
        await repo.InsertarOrdenAsync(orden, CancellationToken.None);
        var ejecucion = Ejecucion(orden.IdOrden, ana, "clave-1", foto: "ejecucion_" + new string('a', 32) + "_" + new string('b', 32) + ".jpg");

        var registro = await repo.RegistrarEjecucionAsync(ejecucion, EstadosOrden.Completada, CierreIncidente.Resolver, CancellationToken.None);

        Assert.Equal(ResultadoRegistroEjecucion.Creada, registro.Estado);
        Assert.Equal(ejecucion, registro.Ejecucion);
        Assert.Equal(TimeSpan.FromHours(-4), registro.Ejecucion!.FechaDispositivo.Offset);
        Assert.Equal((EstadosOrden.Completada, ejecucion.FechaRecepcion, ResultadosEjecucion.Resuelto), (registro.Orden!.Estado, registro.Orden.FechaCierre!.Value, registro.Orden.UltimoResultado));
        Assert.Equal((EstadosIncidente.Validado, new[] { restriccion }), (registro.EstadoIncidenteAnterior, registro.RestriccionesLevantadas!.ToArray()));
        var resuelto = await new SqlIncidenteRepository(configuration).ObtenerAsync(incidente, CancellationToken.None);
        Assert.Equal((EstadosIncidente.Resuelto, ejecucion.FechaRecepcion), (resuelto!.Estado, resuelto.FechaCierre!.Value));
        Assert.Equal(0, Convert.ToInt32(await Scalar($"SELECT COUNT(*) FROM dbo.RestriccionesTramo WHERE IdIncidente = '{incidente}' AND Activa = 1")));
        Assert.Equal(4326, Convert.ToInt32(await Scalar($"SELECT Geom.STSrid FROM dbo.EjecucionesCuadrilla WHERE IdEjecucion = '{ejecucion.IdEjecucion}'")));

        // A retry with the same key is Repetida (nothing stored); another key on the closed order is Cerrada; another account is NoEncontrada.
        var repetida = await repo.RegistrarEjecucionAsync(ejecucion with { IdEjecucion = Guid.NewGuid() }, EstadosOrden.Completada, CierreIncidente.Resolver, CancellationToken.None);
        Assert.Equal((ResultadoRegistroEjecucion.Repetida, ejecucion.IdEjecucion), (repetida.Estado, repetida.Ejecucion!.IdEjecucion));
        Assert.Equal(ResultadoRegistroEjecucion.Cerrada, (await repo.RegistrarEjecucionAsync(Ejecucion(orden.IdOrden, ana, "clave-2"), EstadosOrden.Observada, null, CancellationToken.None)).Estado);
        Assert.Equal(ResultadoRegistroEjecucion.NoEncontrada, (await repo.RegistrarEjecucionAsync(Ejecucion(orden.IdOrden, beto, "clave-3"), EstadosOrden.Observada, null, CancellationToken.None)).Estado);
        Assert.Equal(ResultadoRegistroEjecucion.NoEncontrada, (await repo.RegistrarEjecucionAsync(Ejecucion(Guid.NewGuid(), ana, "clave-4"), EstadosOrden.Observada, null, CancellationToken.None)).Estado);
        Assert.Equal(1, Convert.ToInt32(await Scalar("SELECT COUNT(*) FROM dbo.EjecucionesCuadrilla")));
    }

    [SqlServerContainerFact]
    public async Task NoResuelto_keeps_the_order_open_and_the_incident_and_restriction_as_they_are()
    {
        var repo = new SqlCuadrillaRepository(configuration);
        var (incidente, _) = await IncidenteValidado();
        var orden = Orden(incidente, ana);
        await repo.InsertarOrdenAsync(orden, CancellationToken.None);

        var registro = await repo.RegistrarEjecucionAsync(Ejecucion(orden.IdOrden, ana, "clave-1", ResultadosEjecucion.NoResuelto) with { Lat = null, Lon = null }, EstadosOrden.Observada, null, CancellationToken.None);

        Assert.Equal((ResultadoRegistroEjecucion.Creada, EstadosOrden.Observada, (DateTimeOffset?)null, (string?)null), (registro.Estado, registro.Orden!.Estado, registro.Orden.FechaCierre, registro.EstadoIncidenteAnterior));
        Assert.Equal(((double?)null, (double?)null), (registro.Ejecucion!.Lat, registro.Ejecucion.Lon));
        Assert.Equal(EstadosIncidente.Validado, (await new SqlIncidenteRepository(configuration).ObtenerAsync(incidente, CancellationToken.None))!.Estado);
        Assert.Equal(1, Convert.ToInt32(await Scalar($"SELECT COUNT(*) FROM dbo.RestriccionesTramo WHERE IdIncidente = '{incidente}' AND Activa = 1")));
    }

    [SqlServerContainerFact]
    public async Task Simultaneous_requests_with_the_same_key_store_one_execution()
    {
        var repo = new SqlCuadrillaRepository(configuration);
        var (incidente, _) = await IncidenteValidado();
        var orden = Orden(incidente, ana);
        await repo.InsertarOrdenAsync(orden, CancellationToken.None);

        var registros = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => repo.RegistrarEjecucionAsync(Ejecucion(orden.IdOrden, ana, "clave-offline"), EstadosOrden.Completada, CierreIncidente.Resolver, CancellationToken.None)));

        Assert.Single(registros, r => r.Estado == ResultadoRegistroEjecucion.Creada);
        Assert.Equal(7, registros.Count(r => r.Estado == ResultadoRegistroEjecucion.Repetida));
        Assert.Single(registros.Select(r => r.Ejecucion!.IdEjecucion).Distinct());
        Assert.Equal(1, Convert.ToInt32(await Scalar($"SELECT COUNT(*) FROM dbo.EjecucionesCuadrilla WHERE IdOrden = '{orden.IdOrden}'")));
    }

    [SqlServerContainerFact]
    public async Task Retention_marks_old_photos_and_account_deletion_cancels_open_orders_and_unlinks_the_history()
    {
        var repo = new SqlCuadrillaRepository(configuration);
        var (uno, _) = await IncidenteValidado();
        var (dos, _) = await IncidenteValidado();
        var abierta = Orden(uno, beto);
        var cerrada = Orden(dos, beto);
        await repo.InsertarOrdenAsync(abierta, CancellationToken.None);
        await repo.InsertarOrdenAsync(cerrada, CancellationToken.None);
        var foto = "ejecucion_" + new string('c', 32) + "_" + new string('d', 32) + ".jpg";
        var ejecucion = Ejecucion(cerrada.IdOrden, beto, "misma-clave", foto: foto);
        await repo.RegistrarEjecucionAsync(ejecucion, EstadosOrden.Completada, CierreIncidente.Resolver, CancellationToken.None);

        Assert.Empty(await repo.ListarFotosVencidasAsync(ejecucion.FechaRecepcion.AddSeconds(-1), 10, CancellationToken.None));
        Assert.Equal([new FotoVencida(ejecucion.IdEjecucion, foto)], await repo.ListarFotosVencidasAsync(ejecucion.FechaRecepcion, 10, CancellationToken.None));
        Assert.True(await repo.MarcarFotoEliminadaAsync(ejecucion.IdEjecucion, T0.AddDays(91), CancellationToken.None));
        Assert.False(await repo.MarcarFotoEliminadaAsync(ejecucion.IdEjecucion, T0.AddDays(92), CancellationToken.None));
        Assert.Empty(await repo.ListarFotosVencidasAsync(T0.AddDays(100), 10, CancellationToken.None));

        var ahora = T0.AddDays(2);
        await repo.DesvincularCuentaAsync(beto, ahora, CancellationToken.None);
        await repo.DesvincularCuentaAsync(beto, ahora.AddDays(1), CancellationToken.None); // idempotent

        Assert.Equal(abierta with { Estado = EstadosOrden.Cancelada, FechaCierre = ahora, IdCuenta = null, CuentaDesvinculadaEn = ahora }, await repo.ObtenerOrdenAsync(abierta.IdOrden, CancellationToken.None));
        var c = await repo.ObtenerOrdenAsync(cerrada.IdOrden, CancellationToken.None);
        Assert.Equal((EstadosOrden.Completada, (Guid?)null, ahora), (c!.Estado, c.IdCuenta, c.CuentaDesvinculadaEn!.Value));
        var anonima = await repo.ObtenerEjecucionAsync(ejecucion.IdEjecucion, CancellationToken.None);
        Assert.Equal(ejecucion with { IdCuenta = null, CuentaDesvinculadaEn = ahora, FotoEliminadaEn = T0.AddDays(91) }, anonima);

        // Anonymous executions do not compete for keys: another account may reuse the same key.
        var (tres, _) = await IncidenteValidado();
        var deAna = Orden(tres, ana);
        await repo.InsertarOrdenAsync(deAna, CancellationToken.None);
        Assert.Equal(ResultadoRegistroEjecucion.Creada, (await repo.RegistrarEjecucionAsync(Ejecucion(deAna.IdOrden, ana, "misma-clave"), EstadosOrden.Completada, null, CancellationToken.None)).Estado);
    }

    [SqlServerContainerFact]
    public async Task Crew_accounts_are_the_active_ones_with_the_role_sorted_by_name_with_their_open_orders()
    {
        var repo = new SqlCuadrillaRepository(configuration);
        var suspendida = Guid.NewGuid();
        await Execute(database, $"""
            INSERT dbo.Cuentas (IdCuenta, GoogleSub, Email, EmailVerificado, Nombre, Estado) VALUES ('{suspendida}', N'sub-susp', N'susp@example.com', 1, N'Aaron', 'Suspendida');
            INSERT dbo.CuentaRoles (IdCuenta, Rol) VALUES ('{suspendida}', 'Cuadrilla');
            """);
        var (uno, _) = await IncidenteValidado();
        var (dos, _) = await IncidenteValidado();
        var (tres, _) = await IncidenteValidado();
        await repo.InsertarOrdenAsync(Orden(uno, ana), CancellationToken.None);
        var observada = Orden(dos, ana);
        await repo.InsertarOrdenAsync(observada, CancellationToken.None);
        await repo.RegistrarEjecucionAsync(Ejecucion(observada.IdOrden, ana, "k-obs", ResultadosEjecucion.NoResuelto), EstadosOrden.Observada, null, CancellationToken.None);
        var cerrada = Orden(tres, beto);
        await repo.InsertarOrdenAsync(cerrada, CancellationToken.None);
        await repo.RegistrarEjecucionAsync(Ejecucion(cerrada.IdOrden, beto, "k-res"), EstadosOrden.Completada, null, CancellationToken.None);

        // The validator (no Cuadrilla role) and the suspended crew are not listed; completed orders do not count.
        Assert.Equal([new CuadrillaDisponible(ana, "Ana", 2), new CuadrillaDisponible(beto, "Beto", 0)], await repo.ListarCuadrillasAsync(CancellationToken.None));
    }

    [SqlServerContainerFact]
    public async Task A_place_changes_name_and_notices_only_for_its_account()
    {
        var lugares = new SqlLugarRepository(configuration);
        var lugar = new LugarGuardado(Guid.NewGuid(), ana, "Casa", -17.7801, -63.179, 617_733_123_456_789_000, true, T0);
        Assert.True(await lugares.AgregarAsync(lugar, 10, CancellationToken.None));

        Assert.Null(await lugares.ActualizarAsync(beto, lugar.IdLugar, "Mía", null, CancellationToken.None));
        Assert.Equal(lugar with { Nombre = "Mamá" }, await lugares.ActualizarAsync(ana, lugar.IdLugar, "Mamá", null, CancellationToken.None));
        Assert.Equal(lugar with { Nombre = "Mamá", RecibirAvisos = false }, await lugares.ActualizarAsync(ana, lugar.IdLugar, null, false, CancellationToken.None));
        Assert.Equal([lugar with { Nombre = "Mamá", RecibirAvisos = false }], await lugares.ListarDeCuentaAsync(ana, CancellationToken.None));
    }
}
