namespace VisorDatosSig.Api;

/// <summary>
/// The SQL connection string (<c>ConnectionStrings__MigrationDb</c>) is missing. A configuration problem of the server:
/// its text never goes to a client (<see cref="ErroresPublicos"/>).
/// </summary>
public sealed class ConexionNoConfiguradaException() : InvalidOperationException("Connection string is not configured.");

/// <summary>
/// Which exception text may reach an HTTP response (T30). Only deliberate messages pass:
/// an exception thrown by the API's own code (its validation messages), or an exact <see cref="ArgumentException"/>
/// without parameter name (the form the services use for validation). Anything else (framework, SQL driver or library
/// text, such as «Keyword not supported», «Value cannot be null. (Parameter …)» or a missing connection string) is
/// replaced with a fixed Spanish message, keeping the status code, and the original goes to the server log only.
/// </summary>
public static class ErroresPublicos
{
    public const string SolicitudInvalida = "La solicitud no es válida. Revisá los datos e intentá de nuevo.";
    public const string Conflicto = "No se pudo completar la operación. Revisá los datos e intentá de nuevo.";
    public const string NoEncontrado = "No se encontró lo que pediste.";
    public const string ErrorReporte = "No se pudo generar el reporte. Intentá nuevamente.";

    /// <summary>The message for the client: the exception's own when it is deliberate, otherwise <paramref name="respaldo"/> (logged).</summary>
    public static string Detalle(Exception exception, string respaldo, ILogger? logger = null)
    {
        if (EsMensajePropio(exception)) return SinParametro(exception.Message);
        logger?.LogWarning(exception, "Error no previsto ({Tipo}); el cliente recibe un mensaje fijo.", exception.GetType().FullName);
        return respaldo;
    }

    public static bool EsMensajePropio(Exception exception)
    {
        if (exception is ConexionNoConfiguradaException) return false;
        if (exception.TargetSite?.DeclaringType?.Assembly == typeof(ErroresPublicos).Assembly) return true;
        return exception.GetType() == typeof(ArgumentException) && ((ArgumentException)exception).ParamName is null && exception.InnerException is null;
    }

    /// <summary>Drops the « (Parameter 'x')» suffix .NET appends when a parameter name is given.</summary>
    private static string SinParametro(string message) => message.Split(" (Parameter '", 2)[0];
}
