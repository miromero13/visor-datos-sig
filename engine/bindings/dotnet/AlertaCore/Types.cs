namespace AlertaCore;

/// <summary>Algoritmo de ruteo. A* da siempre el mismo costo que Dijkstra.</summary>
public enum RoutingAlgorithm : uint
{
    /// <summary>Dijkstra.</summary>
    Dijkstra = 0,

    /// <summary>A*.</summary>
    AStar = 1,
}

/// <summary>Tipo de restricción sobre un tramo.</summary>
public enum RestrictionKind : uint
{
    /// <summary>Quita las aristas del tramo.</summary>
    Bloqueo = 0,

    /// <summary>Multiplica el costo por <c>FactorPermille / 1000</c> (≥ 1000).</summary>
    Penalizacion = 1,
}

/// <summary>Coordenada WGS84 en grados × 10⁷.</summary>
/// <param name="LatE7">Latitud × 10⁷.</param>
/// <param name="LonE7">Longitud × 10⁷.</param>
public readonly record struct Coord(int LatE7, int LonE7);

/// <summary>Restricción vigente en <c>Desde ≤ t &lt; Hasta</c> (segundos Unix).</summary>
/// <param name="SegmentId"><c>IdTramo</c>.</param>
/// <param name="Kind">Tipo.</param>
/// <param name="FactorPermille">Factor en milésimas (solo <see cref="RestrictionKind.Penalizacion"/>).</param>
/// <param name="Desde">Inicio de vigencia (incluido).</param>
/// <param name="Hasta">Fin de vigencia (excluido).</param>
public readonly record struct Restriction(long SegmentId, RestrictionKind Kind, uint FactorPermille, long Desde, long Hasta)
{
    /// <summary>Bloqueo del tramo.</summary>
    public static Restriction Bloqueo(long segmentId, long desde, long hasta) =>
        new(segmentId, RestrictionKind.Bloqueo, 0, desde, hasta);

    /// <summary>Penalización del tramo con factor en milésimas.</summary>
    public static Restriction Penalizacion(long segmentId, uint factorPermille, long desde, long hasta) =>
        new(segmentId, RestrictionKind.Penalizacion, factorPermille, desde, hasta);
}

/// <summary>Metadatos del grafo cargado.</summary>
/// <param name="FormatVersion">Versión del formato del archivo de grafo.</param>
/// <param name="NodeCount">Cantidad de nodos.</param>
/// <param name="EdgeCount">Cantidad de aristas dirigidas.</param>
/// <param name="OsmSnapshotUnix">Fecha de la instantánea OSM (segundos Unix).</param>
/// <param name="SourceSha256">SHA-256 del <c>.osm.pbf</c> de origen en hexadecimal.</param>
/// <param name="EngineVersion">Versión del motor que escribió el archivo.</param>
public sealed record GraphInfo(
    uint FormatVersion,
    uint NodeCount,
    uint EdgeCount,
    long OsmSnapshotUnix,
    string SourceSha256,
    string EngineVersion);

/// <summary>Tramo de acceso de una ruta entre puntos.</summary>
/// <param name="SegmentId"><c>IdTramo</c>.</param>
/// <param name="LengthCm">Longitud recorrida en cm.</param>
/// <param name="CostMs">Costo en ms.</param>
public readonly record struct AccessLeg(long SegmentId, uint LengthCm, ulong CostMs);

/// <summary>
/// Tramo recorrido por una ruta con su sentido: la arista va de <paramref name="FromOsm"/>
/// a <paramref name="ToOsm"/> (en un tramo de acceso o directo se recorre solo una parte).
/// </summary>
/// <param name="SegmentId"><c>IdTramo</c>.</param>
/// <param name="FromOsm">ID OSM del nodo de origen de la arista recorrida.</param>
/// <param name="ToOsm">ID OSM del nodo de destino de la arista recorrida.</param>
public readonly record struct TraversedSegment(long SegmentId, long FromOsm, long ToOsm);

/// <summary>Ruta calculada.</summary>
/// <param name="NodesOsm">IDs OSM de los nodos recorridos.</param>
/// <param name="Segments"><c>IdTramo</c> en orden: acceso inicial, cada arista y acceso final.</param>
/// <param name="Start">Acceso desde el punto de origen.</param>
/// <param name="End">Acceso hasta el punto de destino.</param>
/// <param name="CostMs">Costo total en ms.</param>
/// <param name="LengthCm">Longitud total en cm.</param>
/// <param name="Geometry">
/// Polilínea completa en el orden de recorrido: desde el punto de origen ajustado (o el
/// nodo de origen) hasta el punto de destino ajustado (o el nodo de destino), sin vértices
/// consecutivos repetidos.
/// </param>
/// <param name="Traversed">Tramos recorridos en orden con su sentido (mismos <c>IdTramo</c> que <paramref name="Segments"/>).</param>
public sealed record Route(
    IReadOnlyList<long> NodesOsm,
    IReadOnlyList<long> Segments,
    AccessLeg? Start,
    AccessLeg? End,
    ulong CostMs,
    ulong LengthCm,
    IReadOnlyList<Coord> Geometry,
    IReadOnlyList<TraversedSegment> Traversed);

/// <summary>Estado de una consulta de ruta.</summary>
public enum RouteStatus
{
    /// <summary>Hay ruta.</summary>
    Ok,

    /// <summary>No existe camino con las restricciones vigentes.</summary>
    SinRuta,

    /// <summary>El origen no se pudo ajustar a la red.</summary>
    OrigenFueraDeRed,

    /// <summary>El destino no se pudo ajustar a la red.</summary>
    DestinoFueraDeRed,
}

/// <summary>Resultado de una consulta de ruta.</summary>
/// <param name="Status">Estado.</param>
/// <param name="Route">La ruta si <paramref name="Status"/> es <see cref="RouteStatus.Ok"/>.</param>
/// <param name="NearestCm">
/// Con <see cref="RouteStatus.OrigenFueraDeRed"/> o <see cref="RouteStatus.DestinoFueraDeRed"/>:
/// distancia del punto rechazado al tramo más cercano, si hay alguno.
/// </param>
public sealed record RouteResult(RouteStatus Status, Route? Route, uint? NearestCm = null);

/// <summary>Punto ajustado a la red.</summary>
/// <param name="SegmentId"><c>IdTramo</c>.</param>
/// <param name="EdgeFromOsm">ID OSM del nodo de origen de la arista.</param>
/// <param name="EdgeToOsm">ID OSM del nodo de destino de la arista.</param>
/// <param name="OffsetCm">Distancia en cm desde el origen de la arista hasta el punto ajustado.</param>
/// <param name="DistanceCm">Distancia en cm del punto a la red.</param>
/// <param name="Snapped">Punto ajustado.</param>
public readonly record struct Snap(long SegmentId, long EdgeFromOsm, long EdgeToOsm, uint OffsetCm, uint DistanceCm, Coord Snapped);

/// <summary>Estado del ajuste a la red.</summary>
public enum SnapStatus
{
    /// <summary>Ajustado.</summary>
    Ok,

    /// <summary>No hay tramo a la distancia máxima.</summary>
    FueraDeRed,
}

/// <summary>Resultado del ajuste a la red.</summary>
/// <param name="Status">Estado.</param>
/// <param name="Snap">El ajuste si <paramref name="Status"/> es <see cref="SnapStatus.Ok"/>.</param>
/// <param name="NearestCm">Con <see cref="SnapStatus.FueraDeRed"/>: distancia al tramo más cercano, si hay alguno.</param>
public sealed record SnapResult(SnapStatus Status, Snap? Snap, uint? NearestCm);

/// <summary>Costo mínimo por celda H3.</summary>
/// <param name="Cell">Índice H3.</param>
/// <param name="MinCostMs">Costo mínimo en ms; <c>null</c> si la celda no es alcanzable.</param>
public readonly record struct CellAccess(ulong Cell, ulong? MinCostMs);

/// <summary>Código de error del motor.</summary>
public enum AlertaErrorCode
{
    /// <summary>Un punto de origen no se pudo ajustar a la red.</summary>
    FueraDeRed = 2,

    /// <summary>Argumento nulo.</summary>
    NullArgument = 10,

    /// <summary>Argumento inválido.</summary>
    InvalidArgument = 11,

    /// <summary>Archivo de grafo inválido.</summary>
    FormatError = 12,

    /// <summary>Restricción inválida (factor menor a 1000).</summary>
    InvalidRestriction = 13,

    /// <summary>El nodo OSM no está en el grafo.</summary>
    UnknownNode = 14,

    /// <summary>Coordenada fuera de rango.</summary>
    InvalidCoord = 15,

    /// <summary>Las restricciones se resolvieron para otro grafo.</summary>
    GraphMismatch = 16,

    /// <summary>El búfer de salida es chico (lo maneja el envoltorio; no debería verse).</summary>
    BufferTooSmall = 17,

    /// <summary>El valor no es un índice de celda H3 válido.</summary>
    InvalidCell = 18,

    /// <summary>Pánico interno del motor atrapado en el límite.</summary>
    Panic = 99,
}

/// <summary>Error del motor <c>alerta-core</c>.</summary>
public sealed class AlertaException : Exception
{
    /// <summary>Crea el error.</summary>
    public AlertaException(AlertaErrorCode code, string message)
        : base(message) => Code = code;

    /// <summary>Código del error.</summary>
    public AlertaErrorCode Code { get; }
}
