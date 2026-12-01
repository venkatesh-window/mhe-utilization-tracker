using System.Diagnostics;
using CaterpillarMHE.Domain.Entities;
using CaterpillarMHE.Domain.Models;

namespace CaterpillarMHE.Application.Algorithms;

public sealed record NearestSegmentResult(RoadSegment? Segment, string? SegmentId, double DistanceMeters);

public sealed record PathSearchResult(List<string>? Path, double Distance, int NodesExplored, double ExecutionTimeMs);

public sealed record RouteEndpointInfo(string Name, double[] Coordinates, string? SnappedSegmentId);

public sealed record RouteAlgorithmMetrics(
    string Name,
    double DistanceMeters,
    int NodesExplored,
    double ExecutionTimeMs,
    string? Heuristic = null,
    bool? IsValidated = null,
    double? CostDifferenceMeters = null);

public sealed record RouteRoadStep(string RoadId, string RoadName, int DistanceMeters);

public sealed record RouteLegResult(
    int LegIndex,
    string FromName,
    string ToName,
    double DistanceMeters,
    int EstimatedDurationSec,
    List<double[]> PathCoordinates);

public sealed record RouteStopInfo(string Id, int Order, string Name, double[] Coordinates);

public sealed class RoutePlanResult
{
    public string? Error { get; init; }
    public RouteEndpointInfo? Origin { get; init; }
    public RouteEndpointInfo? Destination { get; init; }
    public List<RouteStopInfo>? Stops { get; init; }
    public List<RouteLegResult>? Legs { get; init; }
    public bool IsMultiStop { get; init; }
    public List<double[]> PathCoordinates { get; init; } = [];
    public double DistanceMeters { get; init; }
    public string DistanceKm { get; init; } = "0.00";
    public int EstimatedDurationSec { get; init; }
    public int SegmentCount { get; init; }
    public RouteAlgorithmMetrics? PrimaryAlgorithm { get; init; }
    public RouteAlgorithmMetrics? ValidationAlgorithm { get; init; }
    public List<RouteRoadStep>? RoadSequence { get; init; }
}

/// <summary>
/// Route Planner Algorithm Module:
/// A* Search (Primary) with admissible Euclidean heuristic + Dijkstra Reference Validation.
/// </summary>
public sealed class RoutePlanner
{
    private readonly CoordinateTransform _transform;
    public RoadNetworkGraph Graph { get; }

    public RoutePlanner(RoadNetworkGraph graph, CoordinateTransform? transform = null)
    {
        Graph = graph;
        _transform = transform ?? CoordinateTransform.Default;
    }

    public RoutePlanner(IEnumerable<Road> roads, CoordinateTransform? transform = null)
    {
        _transform = transform ?? CoordinateTransform.Default;
        Graph = new RoadNetworkGraph(transform: _transform);
        Graph.Build(roads);
    }

    public NearestSegmentResult? FindNearestSegment(double lat, double lon)
    {
        var metricPt = _transform.GeoToMetric(lat, lon);
        var allSegments = Graph.GetAllSegments();
        if (allSegments.Count == 0) return null;

        RoadSegment? bestSegment = null;
        double minDistance = double.PositiveInfinity;

        foreach (var seg in allSegments)
        {
            if (seg.IsNoTruckZone) continue;

            double dStart = CoordinateTransform.MetricDistance(metricPt, new MetricPoint(seg.StartPoint.X, seg.StartPoint.Y));
            double dEnd = CoordinateTransform.MetricDistance(metricPt, new MetricPoint(seg.EndPoint.X, seg.EndPoint.Y));
            double d = Math.Min(dStart, dEnd);

            if (d < minDistance)
            {
                minDistance = d;
                bestSegment = seg;
            }
        }

        return new NearestSegmentResult(bestSegment, bestSegment?.SegmentId, minDistance);
    }

    public PathSearchResult? FindRouteAStar(string fromSegmentId, string toSegmentId)
    {
        var sw = Stopwatch.StartNew();

        if (fromSegmentId == toSegmentId)
        {
            sw.Stop();
            return new PathSearchResult([fromSegmentId], 0.0, 1, Math.Round(sw.Elapsed.TotalMilliseconds, 3));
        }

        var startSeg = Graph.GetSegment(fromSegmentId);
        var targetSeg = Graph.GetSegment(toSegmentId);
        if (startSeg is null || targetSeg is null) return null;

        var targetMetric = new MetricPoint(targetSeg.EndPoint.X, targetSeg.EndPoint.Y);
        var gScore = new Dictionary<string, double>();
        var previous = new Dictionary<string, string>();
        var closed = new HashSet<string>();
        var openPq = new PriorityQueue<string, (double F, long Seq)>();
        long seq = 0;

        gScore[fromSegmentId] = 0.0;
        double initialH = CoordinateTransform.MetricDistance(
            new MetricPoint(startSeg.EndPoint.X, startSeg.EndPoint.Y), targetMetric);
        openPq.Enqueue(fromSegmentId, (initialH, seq++));

        int nodesExplored = 0;

        while (openPq.Count > 0)
        {
            string currId = openPq.Dequeue();

            if (currId == toSegmentId)
            {
                var path = new List<string>();
                string? curr = toSegmentId;
                while (curr is not null)
                {
                    path.Add(curr);
                    previous.TryGetValue(curr, out curr);
                }
                path.Reverse();
                sw.Stop();
                return new PathSearchResult(path, gScore[toSegmentId], nodesExplored, Math.Round(sw.Elapsed.TotalMilliseconds, 3));
            }

            if (!closed.Add(currId)) continue;
            nodesExplored++;

            if (Graph.AdjacencyList.TryGetValue(currId, out var neighbors))
            {
                foreach (var edge in neighbors)
                {
                    string nextId = edge.ToSegmentId;
                    if (closed.Contains(nextId)) continue;

                    double tentativeG = gScore[currId] + edge.Distance;
                    double currentG = gScore.GetValueOrDefault(nextId, double.PositiveInfinity);

                    if (tentativeG < currentG)
                    {
                        previous[nextId] = currId;
                        gScore[nextId] = tentativeG;

                        var nextSeg = Graph.GetSegment(nextId);
                        double h = nextSeg is not null
                            ? CoordinateTransform.MetricDistance(
                                new MetricPoint(nextSeg.EndPoint.X, nextSeg.EndPoint.Y), targetMetric)
                            : 0.0;
                        openPq.Enqueue(nextId, (tentativeG + h, seq++));
                    }
                }
            }
        }

        sw.Stop();
        return new PathSearchResult(null, double.PositiveInfinity, nodesExplored, Math.Round(sw.Elapsed.TotalMilliseconds, 3));
    }

    public PathSearchResult? FindRouteDijkstra(string fromSegmentId, string toSegmentId)
    {
        var sw = Stopwatch.StartNew();

        if (fromSegmentId == toSegmentId)
        {
            sw.Stop();
            return new PathSearchResult([fromSegmentId], 0.0, 1, Math.Round(sw.Elapsed.TotalMilliseconds, 3));
        }

        var startSeg = Graph.GetSegment(fromSegmentId);
        var targetSeg = Graph.GetSegment(toSegmentId);
        if (startSeg is null || targetSeg is null) return null;

        var distances = new Dictionary<string, double>();
        var previous = new Dictionary<string, string>();
        var visited = new HashSet<string>();
        var pq = new PriorityQueue<(string Id, double Dist), (double Dist, long Seq)>();
        long seq = 0;

        distances[fromSegmentId] = 0.0;
        pq.Enqueue((fromSegmentId, 0.0), (0.0, seq++));
        int nodesExplored = 0;

        while (pq.Count > 0)
        {
            var (currId, currDist) = pq.Dequeue();

            if (currId == toSegmentId)
            {
                var path = new List<string>();
                string? curr = toSegmentId;
                while (curr is not null)
                {
                    path.Add(curr);
                    previous.TryGetValue(curr, out curr);
                }
                path.Reverse();
                sw.Stop();
                return new PathSearchResult(path, distances[toSegmentId], nodesExplored, Math.Round(sw.Elapsed.TotalMilliseconds, 3));
            }

            if (!visited.Add(currId)) continue;
            nodesExplored++;

            if (Graph.AdjacencyList.TryGetValue(currId, out var neighbors))
            {
                foreach (var edge in neighbors)
                {
                    string nextId = edge.ToSegmentId;
                    if (visited.Contains(nextId)) continue;

                    double newDist = currDist + edge.Distance;
                    double currentDist = distances.GetValueOrDefault(nextId, double.PositiveInfinity);
                    if (newDist < currentDist)
                    {
                        distances[nextId] = newDist;
                        previous[nextId] = currId;
                        pq.Enqueue((nextId, newDist), (newDist, seq++));
                    }
                }
            }
        }

        sw.Stop();
        return new PathSearchResult(null, double.PositiveInfinity, nodesExplored, Math.Round(sw.Elapsed.TotalMilliseconds, 3));
    }

    public RoutePlanResult PlanRoute(
        double[] startCoords,
        double[] targetCoords,
        string? originName = null,
        string? destinationName = null)
    {
        var originNear = FindNearestSegment(startCoords[0], startCoords[1]);
        var targetNear = FindNearestSegment(targetCoords[0], targetCoords[1]);

        if (originNear?.SegmentId is null || targetNear?.SegmentId is null)
        {
            return new RoutePlanResult { Error = "Unable to locate nearest road segments for given points" };
        }

        string fromSegId = originNear.SegmentId;
        string toSegId = targetNear.SegmentId;

        var aStarResult = FindRouteAStar(fromSegId, toSegId);
        var dijkstraResult = FindRouteDijkstra(fromSegId, toSegId);

        if (aStarResult?.Path is null || dijkstraResult is null)
        {
            return new RoutePlanResult { Error = "No valid route found obeying road directionality" };
        }

        double costDifference = Math.Abs(aStarResult.Distance - dijkstraResult.Distance);
        bool isValidated = costDifference < 0.05;

        var pathCoordinates = new List<double[]> { new[] { startCoords[0], startCoords[1] } };
        var segmentList = aStarResult.Path
            .Select(id => Graph.GetSegment(id))
            .Where(s => s is not null)
            .Cast<RoadSegment>()
            .ToList();

        foreach (var seg in segmentList)
        {
            double[] startPt = [seg.StartPoint.Lat, seg.StartPoint.Lon];
            double[] endPt = [seg.EndPoint.Lat, seg.EndPoint.Lon];
            var last = pathCoordinates[^1];

            if (Math.Abs(last[0] - startPt[0]) > 1e-6 || Math.Abs(last[1] - startPt[1]) > 1e-6)
            {
                pathCoordinates.Add(startPt);
            }
            pathCoordinates.Add(endPt);
        }

        pathCoordinates.Add([targetCoords[0], targetCoords[1]]);

        double totalDistanceMeters = Math.Round(aStarResult.Distance, 1, MidpointRounding.AwayFromZero);
        const double speedLimitKmh = 15.0;
        int estimatedSeconds = (int)Math.Round(totalDistanceMeters / (speedLimitKmh * 1000.0 / 3600.0), MidpointRounding.AwayFromZero);

        var roadSequence = new List<RouteRoadStep>();
        string? currentRoadId = null;
        double currentRoadDistance = 0.0;

        foreach (var seg in segmentList)
        {
            if (seg.RoadId != currentRoadId)
            {
                if (currentRoadId is not null)
                {
                    var rObj = Graph.GetRoad(currentRoadId);
                    roadSequence.Add(new RouteRoadStep(
                        currentRoadId,
                        rObj?.RoadName ?? rObj?.Name ?? currentRoadId,
                        (int)Math.Round(currentRoadDistance, MidpointRounding.AwayFromZero)));
                }
                currentRoadId = seg.RoadId;
                currentRoadDistance = seg.Length;
            }
            else
            {
                currentRoadDistance += seg.Length;
            }
        }

        if (currentRoadId is not null)
        {
            var rObj = Graph.GetRoad(currentRoadId);
            roadSequence.Add(new RouteRoadStep(
                currentRoadId,
                rObj?.RoadName ?? rObj?.Name ?? currentRoadId,
                (int)Math.Round(currentRoadDistance, MidpointRounding.AwayFromZero)));
        }

        return new RoutePlanResult
        {
            Origin = new RouteEndpointInfo(originName ?? "YOU ARE HERE (Main Gate 1)", startCoords, fromSegId),
            Destination = new RouteEndpointInfo(destinationName ?? "Destination", targetCoords, toSegId),
            PathCoordinates = pathCoordinates,
            DistanceMeters = totalDistanceMeters,
            DistanceKm = (totalDistanceMeters / 1000.0).ToString("F2", System.Globalization.CultureInfo.InvariantCulture),
            EstimatedDurationSec = estimatedSeconds,
            SegmentCount = aStarResult.Path.Count,
            PrimaryAlgorithm = new RouteAlgorithmMetrics(
                "A* Search",
                Math.Round(aStarResult.Distance, 2, MidpointRounding.AwayFromZero),
                aStarResult.NodesExplored,
                aStarResult.ExecutionTimeMs,
                Heuristic: "Euclidean Metric Azimuth (Admissible)"),
            ValidationAlgorithm = new RouteAlgorithmMetrics(
                "Dijkstra (Reference)",
                Math.Round(dijkstraResult.Distance, 2, MidpointRounding.AwayFromZero),
                dijkstraResult.NodesExplored,
                dijkstraResult.ExecutionTimeMs,
                IsValidated: isValidated,
                CostDifferenceMeters: Math.Round(costDifference, 4, MidpointRounding.AwayFromZero)),
            RoadSequence = roadSequence
        };
    }

    public RoutePlanResult? PlanMultiStopRoute(IReadOnlyList<(string Name, double[] Coordinates)> waypoints)
    {
        if (waypoints.Count < 2) return null;

        if (waypoints.Count == 2)
        {
            return PlanRoute(waypoints[0].Coordinates, waypoints[1].Coordinates, waypoints[0].Name, waypoints[1].Name);
        }

        double totalDist = 0.0;
        int totalEstSec = 0;
        var combinedCoords = new List<double[]>();
        var legs = new List<RouteLegResult>();
        bool allValidated = true;

        for (int i = 0; i < waypoints.Count - 1; i++)
        {
            var from = waypoints[i];
            var to = waypoints[i + 1];
            var legRes = PlanRoute(from.Coordinates, to.Coordinates, from.Name, to.Name);

            if (!string.IsNullOrEmpty(legRes.Error) || legRes.PathCoordinates.Count < 2)
            {
                return new RoutePlanResult
                {
                    Error = $"Unable to find valid road route from \"{from.Name}\" to \"{to.Name}\"."
                };
            }

            legs.Add(new RouteLegResult(i, from.Name, to.Name, legRes.DistanceMeters, legRes.EstimatedDurationSec, legRes.PathCoordinates));
            totalDist += legRes.DistanceMeters;
            totalEstSec += legRes.EstimatedDurationSec;
            if (legRes.ValidationAlgorithm?.IsValidated != true)
            {
                allValidated = false;
            }

            if (combinedCoords.Count == 0)
            {
                combinedCoords.AddRange(legRes.PathCoordinates);
            }
            else
            {
                combinedCoords.AddRange(legRes.PathCoordinates.Skip(1));
            }
        }

        double distanceMeters = Math.Round(totalDist, 1, MidpointRounding.AwayFromZero);
        var stops = waypoints.Skip(1).Take(waypoints.Count - 2)
            .Select((s, idx) => new RouteStopInfo($"stop_{idx + 1}", idx + 1, s.Name, s.Coordinates))
            .ToList();

        return new RoutePlanResult
        {
            Origin = new RouteEndpointInfo(waypoints[0].Name, waypoints[0].Coordinates, null),
            Destination = new RouteEndpointInfo(waypoints[^1].Name, waypoints[^1].Coordinates, null),
            Stops = stops,
            Legs = legs,
            IsMultiStop = true,
            PathCoordinates = combinedCoords,
            DistanceMeters = distanceMeters,
            DistanceKm = (distanceMeters / 1000.0).ToString("F2", System.Globalization.CultureInfo.InvariantCulture),
            EstimatedDurationSec = totalEstSec,
            SegmentCount = combinedCoords.Count - 1,
            PrimaryAlgorithm = new RouteAlgorithmMetrics($"A* Search ({legs.Count} Legs)", distanceMeters, 0, 0),
            ValidationAlgorithm = new RouteAlgorithmMetrics($"Dijkstra Reference ({legs.Count} Legs)", distanceMeters, 0, 0, IsValidated: allValidated)
        };
    }
}
