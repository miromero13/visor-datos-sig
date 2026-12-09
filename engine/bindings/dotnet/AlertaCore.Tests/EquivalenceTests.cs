using System.Globalization;
using System.Text.Json.Nodes;
using Xunit;

namespace AlertaCore.Tests;

/// <summary>
/// Suite de equivalencia V38 (PT-61): carga cada <c>.graph</c> de
/// <c>engine/fixtures/equivalence/</c> con el enlace .NET y exige que cada consulta
/// reproduzca exactamente su <c>expected</c> (la referencia es la prueba de Rust).
/// </summary>
public sealed class EquivalenceTests
{
    private static readonly Lazy<string> FixturesDir = new(FindFixtures);
    private static readonly Dictionary<string, AlertaGraph> Graphs = new();
    private static readonly Lock GraphsLock = new();

    public static TheoryData<string, string> Cases()
    {
        var data = new TheoryData<string, string>();
        foreach (var (file, doc) in Documents())
        {
            foreach (var q in doc["queries"]!.AsArray())
            {
                data.Add(file, q!["id"]!.GetValue<string>());
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void FixtureQueryMatchesExpected(string file, string id)
    {
        var doc = JsonNode.Parse(File.ReadAllText(Path.Combine(FixturesDir.Value, file)))!;
        var query = doc["queries"]!.AsArray().Single(q => q!["id"]!.GetValue<string>() == id)!;
        var graph = GraphFor(doc);
        var actual = JsonNode.Parse(Run(graph, query).ToJsonString());
        var expected = query["expected"];
        Assert.True(
            JsonNode.DeepEquals(actual, expected),
            $"{file} / {id}\nesperado: {expected?.ToJsonString()}\nobtenido: {actual?.ToJsonString()}");
    }

    [Fact]
    public void SuiteCoversAllCommittedFixtures()
    {
        var docs = Documents().ToList();
        Assert.Equal(4, docs.Count);
        Assert.True(Cases().Count >= 40, $"solo {Cases().Count} consultas");
        foreach (var (file, doc) in docs)
        {
            var bytes = File.ReadAllBytes(Path.Combine(FixturesDir.Value, doc["graph"]!.GetValue<string>()));
            Assert.Equal(doc["graph_bytes"]!.GetValue<long>(), bytes.LongLength);
            using var g = AlertaGraph.Load(bytes);
            Assert.Equal(doc["format_version"]!.GetValue<uint>(), g.Info.FormatVersion);
            Assert.Equal("test", g.Info.EngineVersion);
            Assert.Equal(string.Concat(Enumerable.Repeat("ab", 32)), g.Info.SourceSha256);
            Assert.True(file.Length > 0);
        }
    }

    private static IEnumerable<(string File, JsonNode Doc)> Documents() =>
        Directory.GetFiles(FixturesDir.Value, "*.json")
            .OrderBy(p => p, StringComparer.Ordinal)
            .Select(p => (Path.GetFileName(p), JsonNode.Parse(File.ReadAllText(p))!));

    private static string FindFixtures()
    {
        var env = Environment.GetEnvironmentVariable("ALERTA_FIXTURES_DIR");
        if (!string.IsNullOrEmpty(env))
        {
            return env;
        }

        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "fixtures", "equivalence");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException("no se encontró engine/fixtures/equivalence");
    }

    private static AlertaGraph GraphFor(JsonNode doc)
    {
        var name = doc["graph"]!.GetValue<string>();
        lock (GraphsLock)
        {
            if (!Graphs.TryGetValue(name, out var g))
            {
                g = AlertaGraph.Load(Path.Combine(FixturesDir.Value, name));
                Graphs[name] = g;
            }

            return g;
        }
    }

    private static Coord ParseCoord(JsonNode n) =>
        new(n["lat_e7"]!.GetValue<int>(), n["lon_e7"]!.GetValue<int>());

    private static JsonObject CoordValue(Coord c) => new() { ["lat_e7"] = c.LatE7, ["lon_e7"] = c.LonE7 };

    private static RoutingAlgorithm Algorithm(JsonNode q) => q["algorithm"]!.GetValue<string>() switch
    {
        "dijkstra" => RoutingAlgorithm.Dijkstra,
        "astar" => RoutingAlgorithm.AStar,
        var a => throw new InvalidOperationException($"algoritmo desconocido {a}"),
    };

    private static List<Restriction> ParseRestrictions(JsonNode? v)
    {
        var list = new List<Restriction>();
        foreach (var r in v?.AsArray() ?? [])
        {
            var segment = r!["segment_id"]!.GetValue<long>();
            var desde = r["desde"]!.GetValue<long>();
            var hasta = r["hasta"]!.GetValue<long>();
            list.Add(r["kind"]!.GetValue<string>() switch
            {
                "Bloqueo" => Restriction.Bloqueo(segment, desde, hasta),
                "Penalizacion" => Restriction.Penalizacion(segment, r["factor_permille"]!.GetValue<uint>(), desde, hasta),
                var k => throw new InvalidOperationException($"tipo desconocido {k}"),
            });
        }

        return list;
    }

    private static JsonNode? Leg(AccessLeg? l) => l is { } x
        ? new JsonObject { ["segment_id"] = x.SegmentId, ["length_cm"] = x.LengthCm, ["cost_ms"] = x.CostMs }
        : null;

    private static JsonNode RouteValue(RouteResult r) => r.Status switch
    {
        RouteStatus.Ok => new JsonObject
        {
            ["status"] = "ok",
            ["nodes_osm"] = new JsonArray(r.Route!.NodesOsm.Select(x => (JsonNode)x).ToArray()),
            ["segments"] = new JsonArray(r.Route.Segments.Select(x => (JsonNode)x).ToArray()),
            ["start"] = Leg(r.Route.Start),
            ["end"] = Leg(r.Route.End),
            ["cost_ms"] = r.Route.CostMs,
            ["length_cm"] = r.Route.LengthCm,
            ["geometry"] = new JsonArray(r.Route.Geometry.Select(c => (JsonNode)CoordValue(c)).ToArray()),
            ["traversed"] = new JsonArray(r.Route.Traversed.Select(t => (JsonNode)new JsonObject
            {
                ["segment_id"] = t.SegmentId,
                ["from_osm"] = t.FromOsm,
                ["to_osm"] = t.ToOsm,
            }).ToArray()),
        },
        RouteStatus.SinRuta => new JsonObject { ["status"] = "SinRuta" },
        RouteStatus.OrigenFueraDeRed or RouteStatus.DestinoFueraDeRed => new JsonObject
        {
            ["status"] = r.Status.ToString(),
            ["nearest_cm"] = r.NearestCm,
        },
        var s => throw new InvalidOperationException($"estado inesperado {s}"),
    };

    private static JsonNode Run(AlertaGraph g, JsonNode q)
    {
        var t = q["t"]?.GetValue<long>() ?? 0;
        using var rs = g.Restrictions(ParseRestrictions(q["restrictions"]), t);
        switch (q["kind"]!.GetValue<string>())
        {
            case "route_nodes":
                return RouteValue(g.RouteNodes(
                    q["from_osm"]!.GetValue<long>(), q["to_osm"]!.GetValue<long>(), Algorithm(q), rs));
            case "route_points":
                return RouteValue(g.RoutePoints(
                    ParseCoord(q["from"]!),
                    ParseCoord(q["to"]!),
                    q["max_snap_cm"]!.GetValue<uint>(),
                    Algorithm(q),
                    rs));
            case "snap":
                var s = g.Snap(ParseCoord(q["point"]!), q["max_distance_cm"]!.GetValue<uint>());
                return s.Status == SnapStatus.Ok
                    ? new JsonObject
                    {
                        ["status"] = "ok",
                        ["segment_id"] = s.Snap!.Value.SegmentId,
                        ["edge_from_osm"] = s.Snap.Value.EdgeFromOsm,
                        ["edge_to_osm"] = s.Snap.Value.EdgeToOsm,
                        ["offset_cm"] = s.Snap.Value.OffsetCm,
                        ["distance_cm"] = s.Snap.Value.DistanceCm,
                        ["snapped"] = CoordValue(s.Snap.Value.Snapped),
                    }
                    : new JsonObject { ["status"] = "FueraDeRed", ["nearest_cm"] = s.NearestCm };
            case "accessibility":
                Assert.Equal(9, q["resolution"]!.GetValue<int>());
                var origins = q["origins_osm"]!.AsArray().Select(o => o!.GetValue<long>()).ToList();
                var points = (q["origin_points"]?.AsArray() ?? []).Select(p => ParseCoord(p!)).ToList();
                var cells = g.Accessibility(origins, points, q["max_snap_cm"]?.GetValue<uint>() ?? 0, rs);
                return new JsonArray(cells.Select(c => (JsonNode)new JsonObject
                {
                    ["cell"] = c.Cell.ToString("x", CultureInfo.InvariantCulture),
                    ["min_cost_ms"] = c.MinCostMs,
                }).ToArray());
            case "dbscan":
                var labels = AlertaGraph.Dbscan(
                    q["points"]!.AsArray().Select(p => ParseCoord(p!)).ToList(),
                    q["eps_m"]!.GetValue<double>(),
                    q["min_points"]!.GetValue<uint>());
                return new JsonArray(labels.Select(l => l is { } x ? (JsonNode)x : null).ToArray());
            case var k:
                throw new InvalidOperationException($"consulta desconocida {k}");
        }
    }
}
