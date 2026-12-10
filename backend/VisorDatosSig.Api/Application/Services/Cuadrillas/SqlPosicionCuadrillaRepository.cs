using System.Data;
using Microsoft.Data.SqlClient;

namespace VisorDatosSig.Api;

/// <summary>Crew positions in SQL Server (<c>ScriptDatabase/24_Cuadrillas_Posiciones.sql</c>).</summary>
public sealed class SqlPosicionCuadrillaRepository(IConfiguration configuration) : IPosicionCuadrillaRepository
{
    private async Task<SqlConnection> AbrirAsync(CancellationToken cancellationToken)
    {
        var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    private static object Db(double? value) => value is { } v ? v : DBNull.Value;

    public async Task<bool> RegistrarAsync(PosicionCuadrilla p, TimeSpan intervaloMinimo, CancellationToken cancellationToken)
    {
        await using var connection = await AbrirAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        // The account's recent points are read with UPDLOCK, HOLDLOCK (key-range lock on IX_PosicionesCuadrilla_CuentaFecha),
        // so two simultaneous points of one account store at most one inside the interval.
        command.CommandText = """
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            DECLARE @guardada BIT = 0;
            IF @turno = 'fin' OR NOT EXISTS (
                SELECT 1 FROM dbo.PosicionesCuadrilla WITH (UPDLOCK, HOLDLOCK)
                WHERE IdCuenta = @cuenta AND FechaRecepcion > @desde)
            BEGIN
                INSERT dbo.PosicionesCuadrilla (IdCuenta, Lat, Lon, PrecisionM, RumboGrados, VelocidadMs, FechaDispositivo, FechaRecepcion, EjecucionesEnCola, Turno)
                VALUES (@cuenta, @lat, @lon, @precision, @rumbo, @velocidad, @dispositivo, @recepcion, @cola, @turno);
                SET @guardada = 1;
            END;
            COMMIT TRANSACTION;
            SELECT @guardada;
            """;
        command.Parameters.Add("@cuenta", SqlDbType.UniqueIdentifier).Value = p.IdCuenta;
        command.Parameters.Add("@lat", SqlDbType.Float).Value = p.Lat;
        command.Parameters.Add("@lon", SqlDbType.Float).Value = p.Lon;
        command.Parameters.Add("@precision", SqlDbType.Float).Value = Db(p.PrecisionM);
        command.Parameters.Add("@rumbo", SqlDbType.Float).Value = Db(p.RumboGrados);
        command.Parameters.Add("@velocidad", SqlDbType.Float).Value = Db(p.VelocidadMs);
        command.Parameters.Add("@dispositivo", SqlDbType.DateTimeOffset).Value = p.FechaDispositivo;
        command.Parameters.Add("@recepcion", SqlDbType.DateTime2).Value = p.FechaRecepcion.UtcDateTime;
        command.Parameters.Add("@desde", SqlDbType.DateTime2).Value = (p.FechaRecepcion - intervaloMinimo).UtcDateTime;
        command.Parameters.Add("@cola", SqlDbType.Int).Value = p.EjecucionesEnCola;
        command.Parameters.Add("@turno", SqlDbType.VarChar, 6).Value = p.Turno;
        try
        {
            return Convert.ToBoolean(await command.ExecuteScalarAsync(cancellationToken));
        }
        catch (SqlException exception) when (exception.Number == 1205 && p.Turno == TurnosCuadrilla.Activo)
        {
            // Deadlock victim against a simultaneous point of the same account: that one is stored, this one is throttled.
            return false;
        }
    }

    public async Task<IReadOnlyList<UltimaPosicionCuadrilla>> ListarEnTurnoAsync(DateTimeOffset desde, Guid? idCuenta, CancellationToken cancellationToken)
    {
        await using var connection = await AbrirAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        // Same accounts as ListarCuadrillasAsync (active, with the Cuadrilla role); the last point by reception, ties by IdPosicion.
        command.CommandText = """
            SELECT c.IdCuenta, c.Nombre, u.Lat, u.Lon, u.FechaRecepcion, u.EjecucionesEnCola, c.CodigoCuadrilla
            FROM dbo.Cuentas c
            JOIN dbo.CuentaRoles r ON r.IdCuenta = c.IdCuenta AND r.Rol = 'Cuadrilla'
            CROSS APPLY (
                SELECT TOP (1) p.Lat, p.Lon, p.FechaRecepcion, p.EjecucionesEnCola, p.Turno
                FROM dbo.PosicionesCuadrilla p
                WHERE p.IdCuenta = c.IdCuenta
                ORDER BY p.FechaRecepcion DESC, p.IdPosicion DESC) u
            WHERE c.Estado = 'Activa' AND u.Turno = 'activo' AND u.FechaRecepcion >= @desde
              AND (@cuenta IS NULL OR c.IdCuenta = @cuenta)
            ORDER BY c.Nombre, c.IdCuenta;
            """;
        command.Parameters.Add("@desde", SqlDbType.DateTime2).Value = desde.UtcDateTime;
        command.Parameters.Add("@cuenta", SqlDbType.UniqueIdentifier).Value = idCuenta is { } id ? id : DBNull.Value;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var items = new List<UltimaPosicionCuadrilla>();
        while (await reader.ReadAsync(cancellationToken))
            items.Add(new UltimaPosicionCuadrilla(reader.GetGuid(0), reader.IsDBNull(1) ? null : reader.GetString(1), reader.GetDouble(2), reader.GetDouble(3),
                SqlRuteo.Utc(reader.GetDateTime(4)), reader.GetInt32(5), reader.IsDBNull(6) ? null : reader.GetString(6)));
        return items;
    }

    public async Task<int> PurgarAsync(DateTimeOffset limite, CancellationToken cancellationToken)
    {
        await using var connection = await AbrirAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM dbo.PosicionesCuadrilla WHERE FechaRecepcion < @limite;";
        command.Parameters.Add("@limite", SqlDbType.DateTime2).Value = limite.UtcDateTime;
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task BorrarDeCuentaAsync(Guid idCuenta, CancellationToken cancellationToken)
    {
        await using var connection = await AbrirAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM dbo.PosicionesCuadrilla WHERE IdCuenta = @cuenta;";
        command.Parameters.Add("@cuenta", SqlDbType.UniqueIdentifier).Value = idCuenta;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
