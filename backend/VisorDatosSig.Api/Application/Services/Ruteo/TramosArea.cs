using AlertaCore;
using NetTopologySuite.Algorithm;
using NetTopologySuite.Geometries;
using NetTopologySuite.Index;
using NetTopologySuite.Index.Strtree;

namespace VisorDatosSig.Api;

/// <summary>Immutable spatial index of the same polylines the API serves, rebuilt with the graph.</summary>
internal sealed class TramosArea
{
    internal const double MaxLado = 0.05;
    internal const int MaxTexto = 128;
    private const int MaxVerticesCandidatos = 200_000;
    private const int MaxVerticesRespuesta = 50_000;
    private readonly STRtree<(long Id, Coord[] Puntos)> indice = new();

    public TramosArea(IReadOnlyDictionary<long, Coord[]> geometria)
    {
        foreach (var (id, puntos) in geometria)
        {
            var extent = new Envelope();
            foreach (var p in puntos) extent.ExpandToInclude(p.LonE7 / 1e7, p.LatE7 / 1e7);
            indice.Insert(extent, (id, puntos));
        }
        indice.Build();
    }

    /// <summary>Null on budget overflow; never returns a partial result.</summary>
    public IReadOnlyList<long>? Buscar(Bbox bbox, int limite, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var ventana = new Envelope(bbox.MinLon, bbox.MaxLon, bbox.MinLat, bbox.MaxLat);
        var visita = new Visita(ventana, limite, cancellationToken);
        try { indice.Query(ventana, visita); }
        catch (LimiteAreaException) { return null; }
        cancellationToken.ThrowIfCancellationRequested();
        visita.Ids.Sort();
        return visita.Ids;
    }

    private sealed class LimiteAreaException : Exception;

    private sealed class Visita(Envelope ventana, int limite, CancellationToken cancellationToken) : IItemVisitor<(long Id, Coord[] Puntos)>
    {
        private readonly RectangleLineIntersector interseccion = new(ventana);
        private readonly Coordinate a = new(), b = new();
        private int verticesCandidatos, verticesRespuesta;
        public List<long> Ids { get; } = [];

        public void VisitItem((long Id, Coord[] Puntos) tramo)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (tramo.Puntos.Length > MaxVerticesCandidatos - verticesCandidatos) throw new LimiteAreaException();
            verticesCandidatos += tramo.Puntos.Length;
            a.X = tramo.Puntos[0].LonE7 / 1e7;
            a.Y = tramo.Puntos[0].LatE7 / 1e7;
            for (var i = 1; i < tramo.Puntos.Length; i++)
            {
                if ((i & 255) == 0) cancellationToken.ThrowIfCancellationRequested();
                b.X = tramo.Puntos[i].LonE7 / 1e7;
                b.Y = tramo.Puntos[i].LatE7 / 1e7;
                if (interseccion.Intersects(a, b))
                {
                    if (Ids.Count == limite || tramo.Puntos.Length > MaxVerticesRespuesta - verticesRespuesta)
                        throw new LimiteAreaException();
                    verticesRespuesta += tramo.Puntos.Length;
                    Ids.Add(tramo.Id);
                    return;
                }
                a.X = b.X;
                a.Y = b.Y;
            }
        }
    }
}
