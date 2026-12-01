using CaterpillarMHE.Domain.Entities;
using CaterpillarMHE.Domain.Enums;
using CaterpillarMHE.Domain.Models;

namespace CaterpillarMHE.Application.Algorithms;

/// <summary>
/// Algorithm 2: Road Network Graph
/// Metric road segment decomposition, 2D R-Tree spatial index, directed/bidirectional topology,
/// No-Truck Zone barrier enforcement, Dijkstra shortest paths, and road-constrained path interpolation.
/// </summary>
public sealed class RoadNetworkGraph
{
    public sealed record GraphEdge(string ToSegmentId, double Distance);
    private sealed record SegmentConnection(string ExitA, string EntryB);

    private readonly double _junctionTolerance;
    private readonly CoordinateTransform _transform;
    private readonly SpatialIndex<RoadSegment> _spatialIndex = new();
    private readonly Dictionary<string, RoadSegment> _segments = new();
    private readonly List<RoadSegment> _orderedSegments = [];
    private readonly Dictionary<string, Road> _roads = new();
    private readonly Dictionary<string, List<GraphEdge>> _adjacencyList = new();

    public bool IsBuilt { get; private set; }

    public RoadNetworkGraph(double junctionTolerance = 3.5, CoordinateTransform? transform = null)
    {
        _junctionTolerance = junctionTolerance;
        _transform = transform ?? CoordinateTransform.Default;
    }

    public void Build(IEnumerable<Road>? roadDefinitions)
    {
        Clear();

        if (roadDefinitions is null) return;
        var roadList = roadDefinitions.ToList();
        if (roadList.Count == 0) return;

        var spatialEntries = new List<SpatialIndex<RoadSegment>.Entry>();

        foreach (var road in roadList)
        {
            string roadId = !string.IsNullOrEmpty(road.RoadId) ? road.RoadId : (road.Id ?? string.Empty);
            var validation = RoadGeometry.ValidateRoadGeometry(road, _transform);
            if (!validation.Valid)
            {
                continue;
            }

            _roads[roadId] = road;
            var roadSegments = RoadGeometry.DecomposeRoadToSegments(road, _transform);

            foreach (var seg in roadSegments)
            {
                _segments[seg.SegmentId] = seg;
                _orderedSegments.Add(seg);
                _adjacencyList[seg.SegmentId] = [];

                var bbox = new BoundingBox2D(
                    Math.Min(seg.StartPoint.X, seg.EndPoint.X),
                    Math.Min(seg.StartPoint.Y, seg.EndPoint.Y),
                    Math.Max(seg.StartPoint.X, seg.EndPoint.X),
                    Math.Max(seg.StartPoint.Y, seg.EndPoint.Y));

                spatialEntries.Add(new SpatialIndex<RoadSegment>.Entry(bbox, seg));
            }
        }

        _spatialIndex.Load(spatialEntries);
        BuildEdges();
        IsBuilt = true;
    }

    public void Clear()
    {
        _spatialIndex.Clear();
        _segments.Clear();
        _orderedSegments.Clear();
        _roads.Clear();
        _adjacencyList.Clear();
        IsBuilt = false;
    }

    private void BuildEdges()
    {
        var allSegments = _orderedSegments;

        // A. Connect consecutive segments along the same road
        foreach (var seg in allSegments)
        {
            _roads.TryGetValue(seg.RoadId, out var road);
            bool isOneway = (road?.Directionality ?? seg.Directionality) == RoadDirectionality.Oneway;

            string nextSegId = $"{seg.RoadId}_seg_{seg.SegmentIndex + 1}";
            if (_segments.TryGetValue(nextSegId, out var nextSeg))
            {
                AddDirectedEdge(seg.SegmentId, nextSegId, nextSeg.Length);
            }

            if (!isOneway)
            {
                string prevSegId = $"{seg.RoadId}_seg_{seg.SegmentIndex - 1}";
                if (_segments.TryGetValue(prevSegId, out var prevSeg))
                {
                    AddDirectedEdge(seg.SegmentId, prevSegId, prevSeg.Length);
                }
            }
        }

        // B. Cross-road connections (endpoints, geometric intersections, configured connectedRoads)
        for (int i = 0; i < allSegments.Count; i++)
        {
            var segA = allSegments[i];
            var roadA = _roads[segA.RoadId];

            for (int j = i + 1; j < allSegments.Count; j++)
            {
                var segB = allSegments[j];
                if (segA.RoadId == segB.RoadId) continue;

                var roadB = _roads[segB.RoadId];

                bool explicitlyConnected =
                    (roadA.ConnectedRoads?.Contains(segB.RoadId) ?? false) ||
                    (roadB.ConnectedRoads?.Contains(segA.RoadId) ?? false);

                double dStartStart = CoordinateTransform.MetricDistance(segA.StartPoint, segB.StartPoint);
                double dStartEnd = CoordinateTransform.MetricDistance(segA.StartPoint, segB.EndPoint);
                double dEndStart = CoordinateTransform.MetricDistance(segA.EndPoint, segB.StartPoint);
                double dEndEnd = CoordinateTransform.MetricDistance(segA.EndPoint, segB.EndPoint);
                double minEndpointDist = Math.Min(Math.Min(dStartStart, dStartEnd), Math.Min(dEndStart, dEndEnd));

                bool endpointsClose = minEndpointDist <= _junctionTolerance;
                bool intersects = RoadGeometry.SegmentsIntersect(
                    new MetricPoint(segA.StartPoint.X, segA.StartPoint.Y),
                    new MetricPoint(segA.EndPoint.X, segA.EndPoint.Y),
                    new MetricPoint(segB.StartPoint.X, segB.StartPoint.Y),
                    new MetricPoint(segB.EndPoint.X, segB.EndPoint.Y));

                bool allowCrossRoad = explicitlyConnected ? minEndpointDist <= 35.0 : endpointsClose;

                if (endpointsClose || intersects || allowCrossRoad)
                {
                    AddDirectedEdge(segA.SegmentId, segB.SegmentId, segB.Length);
                    AddDirectedEdge(segB.SegmentId, segA.SegmentId, segA.Length);
                }
            }
        }
    }

    private void AddDirectedEdge(string fromId, string toId, double distance)
    {
        if ((_segments.TryGetValue(fromId, out var fromSeg) && fromSeg.IsNoTruckZone) ||
            (_segments.TryGetValue(toId, out var toSeg) && toSeg.IsNoTruckZone))
        {
            return;
        }

        if (!_adjacencyList.TryGetValue(fromId, out var edges))
        {
            edges = [];
            _adjacencyList[fromId] = edges;
        }

        if (!edges.Any(e => e.ToSegmentId == toId))
        {
            edges.Add(new GraphEdge(toId, Math.Max(0.1, distance)));
        }
    }

    private SegmentConnection? GetDirectConnection(RoadSegment? segA, RoadSegment? segB)
    {
        if (segA is null || segB is null) return null;

        double dEndStart = CoordinateTransform.MetricDistance(segA.EndPoint, segB.StartPoint);
        double dEndEnd = CoordinateTransform.MetricDistance(segA.EndPoint, segB.EndPoint);
        double dStartStart = CoordinateTransform.MetricDistance(segA.StartPoint, segB.StartPoint);
        double dStartEnd = CoordinateTransform.MetricDistance(segA.StartPoint, segB.EndPoint);

        double min = Math.Min(Math.Min(dEndStart, dEndEnd), Math.Min(dStartStart, dStartEnd));
        if (min <= _junctionTolerance)
        {
            if (min == dEndStart) return new SegmentConnection("end", "start");
            if (min == dEndEnd) return new SegmentConnection("end", "end");
            if (min == dStartStart) return new SegmentConnection("start", "start");
            if (min == dStartEnd) return new SegmentConnection("start", "end");
        }

        _roads.TryGetValue(segA.RoadId, out var roadA);
        _roads.TryGetValue(segB.RoadId, out var roadB);
        bool connected = (roadA?.ConnectedRoads?.Contains(segB.RoadId) ?? false) ||
                         (roadB?.ConnectedRoads?.Contains(segA.RoadId) ?? false);
        bool intersects = RoadGeometry.SegmentsIntersect(
            new MetricPoint(segA.StartPoint.X, segA.StartPoint.Y),
            new MetricPoint(segA.EndPoint.X, segA.EndPoint.Y),
            new MetricPoint(segB.StartPoint.X, segB.StartPoint.Y),
            new MetricPoint(segB.EndPoint.X, segB.EndPoint.Y));

        if ((connected && min <= 20.0) || intersects)
        {
            if (min == dEndStart) return new SegmentConnection("end", "start");
            if (min == dEndEnd) return new SegmentConnection("end", "end");
            if (min == dStartStart) return new SegmentConnection("start", "start");
            if (min == dStartEnd) return new SegmentConnection("start", "end");
        }

        return null;
    }

    public List<RoadSegment> FindSegmentsNear(double x, double y, double radiusMeters = 50.0)
    {
        if (!IsBuilt) return [];
        var bbox = new BoundingBox2D(x - radiusMeters, y - radiusMeters, x + radiusMeters, y + radiusMeters);
        return _spatialIndex.Search(bbox);
    }

    public List<string>? FindShortestSegmentPath(string fromSegmentId, string toSegmentId)
    {
        if (fromSegmentId == toSegmentId)
        {
            return [fromSegmentId];
        }

        if (!_segments.ContainsKey(fromSegmentId) || !_segments.ContainsKey(toSegmentId))
        {
            return null;
        }

        var distances = new Dictionary<string, double>();
        var previous = new Dictionary<string, string>();
        var visited = new HashSet<string>();
        var pq = new PriorityQueue<(string Id, double Dist), (double Priority, long Seq)>();
        long seq = 0;

        distances[fromSegmentId] = 0.0;
        pq.Enqueue((fromSegmentId, 0.0), (0.0, seq++));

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
                return path;
            }

            if (!visited.Add(currId)) continue;

            if (_adjacencyList.TryGetValue(currId, out var neighbors))
            {
                foreach (var edge in neighbors)
                {
                    string nextId = edge.ToSegmentId;
                    if (visited.Contains(nextId)) continue;

                    double newDist = currDist + edge.Distance;
                    double prevBest = distances.GetValueOrDefault(nextId, double.PositiveInfinity);

                    if (newDist < prevBest)
                    {
                        distances[nextId] = newDist;
                        previous[nextId] = currId;
                        pq.Enqueue((nextId, newDist), (newDist, seq++));
                    }
                }
            }
        }

        return null;
    }

    public double GetNetworkDistance(RoadCandidate candA, RoadCandidate candB)
    {
        if (candA.SegmentId == candB.SegmentId)
        {
            var seg = GetSegment(candA.SegmentId);
            double len = seg is not null ? seg.Length : (candA.SegmentLength > 0 ? candA.SegmentLength : 10.0);
            return Math.Abs(candA.T - candB.T) * len;
        }

        var segA = GetSegment(candA.SegmentId);
        var segB = GetSegment(candB.SegmentId);
        if (segA is null || segB is null) return double.PositiveInfinity;

        var directConn = GetDirectConnection(segA, segB);
        if (directConn is not null)
        {
            double distA = directConn.ExitA == "end" ? (1.0 - candA.T) * segA.Length : candA.T * segA.Length;
            double distB = directConn.EntryB == "start" ? candB.T * segB.Length : (1.0 - candB.T) * segB.Length;
            return distA + distB;
        }

        var path = FindShortestSegmentPath(candA.SegmentId, candB.SegmentId);
        if (path is null || path.Count < 2) return double.PositiveInfinity;

        var firstConn = GetDirectConnection(segA, GetSegment(path[1]));
        double distFirst = firstConn is not null && firstConn.ExitA == "end"
            ? (1.0 - candA.T) * segA.Length
            : candA.T * segA.Length;

        double intermediateDist = 0.0;
        for (int k = 1; k < path.Count - 1; k++)
        {
            var interSeg = GetSegment(path[k]);
            if (interSeg is not null) intermediateDist += interSeg.Length;
        }

        var lastConn = GetDirectConnection(GetSegment(path[^2]), segB);
        double distLast = lastConn is not null && lastConn.EntryB == "start"
            ? candB.T * segB.Length
            : (1.0 - candB.T) * segB.Length;

        return distFirst + intermediateDist + distLast;
    }

    public double ShortestPathDistance(string fromSegmentId, string toSegmentId)
    {
        var path = FindShortestSegmentPath(fromSegmentId, toSegmentId);
        if (path is null) return double.PositiveInfinity;
        if (path.Count <= 1) return 0.0;

        double dist = 0.0;
        for (int i = 1; i < path.Count; i++)
        {
            var seg = GetSegment(path[i]);
            if (seg is not null) dist += seg.Length;
        }
        return dist;
    }

    public IReadOnlyList<RoadSegment> GetAllSegments() => _orderedSegments;

    public RoadSegment? GetSegment(string segmentId) => _segments.GetValueOrDefault(segmentId);

    public IReadOnlyDictionary<string, List<GraphEdge>> AdjacencyList => _adjacencyList;

    public Road? GetRoad(string roadId) => _roads.GetValueOrDefault(roadId);

    public List<double[]> GetInterpolatedRoadPath(SnappedPosition posA, SnappedPosition posB, bool sanitizeDetours = false)
    {
        if (string.IsNullOrEmpty(posA.SegmentId) || string.IsNullOrEmpty(posB.SegmentId))
        {
            return [[posB.Latitude, posB.Longitude]];
        }

        if (posA.SegmentId == posB.SegmentId)
        {
            return
            [
                [posA.Latitude, posA.Longitude],
                [posB.Latitude, posB.Longitude]
            ];
        }

        var segIds = FindShortestSegmentPath(posA.SegmentId, posB.SegmentId);
        bool leavesSameRoad = sanitizeDetours &&
                              !string.IsNullOrEmpty(posA.RoadId) &&
                              posA.RoadId == posB.RoadId &&
                              segIds is not null &&
                              segIds.Any(id => GetSegment(id)?.RoadId != posA.RoadId);

        if (segIds is null || segIds.Count == 0 || leavesSameRoad)
        {
            if (!string.IsNullOrEmpty(posA.RoadId) && posA.RoadId == posB.RoadId &&
                _roads.TryGetValue(posA.RoadId, out var road) &&
                GetSegment(posA.SegmentId) is { } segA &&
                GetSegment(posB.SegmentId) is { } segB)
            {
                int idxA = segA.SegmentIndex;
                int idxB = segB.SegmentIndex;
                var roadPath = new List<double[]> { new[] { posA.Latitude, posA.Longitude } };
                if (idxA < idxB)
                {
                    for (int i = idxA + 1; i <= idxB; i++)
                    {
                        roadPath.Add([road.Points[i][0], road.Points[i][1]]);
                    }
                }
                else
                {
                    for (int i = idxA; i > idxB; i--)
                    {
                        roadPath.Add([road.Points[i][0], road.Points[i][1]]);
                    }
                }
                roadPath.Add([posB.Latitude, posB.Longitude]);
                return roadPath;
            }

            return
            [
                [posA.Latitude, posA.Longitude],
                [posB.Latitude, posB.Longitude]
            ];
        }

        var path = new List<double[]> { new[] { posA.Latitude, posA.Longitude } };

        for (int k = 0; k < segIds.Count - 1; k++)
        {
            var currSeg = GetSegment(segIds[k]);
            var nextSeg = GetSegment(segIds[k + 1]);
            if (currSeg is null || nextSeg is null) continue;

            var conn = GetDirectConnection(currSeg, nextSeg);
            if (conn is not null)
            {
                var exitPt = conn.ExitA == "start" ? currSeg.StartPoint : currSeg.EndPoint;
                var entryPt = conn.EntryB == "start" ? nextSeg.StartPoint : nextSeg.EndPoint;

                var last = path[^1];
                if (Math.Abs(last[0] - exitPt.Lat) > 1e-6 || Math.Abs(last[1] - exitPt.Lon) > 1e-6)
                {
                    path.Add([exitPt.Lat, exitPt.Lon]);
                }
                if (Math.Abs(exitPt.Lat - entryPt.Lat) > 1e-6 || Math.Abs(exitPt.Lon - entryPt.Lon) > 1e-6)
                {
                    path.Add([entryPt.Lat, entryPt.Lon]);
                }
            }
            else
            {
                path.Add([currSeg.EndPoint.Lat, currSeg.EndPoint.Lon]);
            }
        }

        var finalLast = path[^1];
        if (Math.Abs(finalLast[0] - posB.Latitude) > 1e-6 || Math.Abs(finalLast[1] - posB.Longitude) > 1e-6)
        {
            path.Add([posB.Latitude, posB.Longitude]);
        }

        if (sanitizeDetours)
        {
            double directMeters = CoordinateTransform.MetricDistance(
                _transform.GeoToMetric(posA.Latitude, posA.Longitude),
                _transform.GeoToMetric(posB.Latitude, posB.Longitude));
            double pathMeters = ComputePathLengthMeters(path);

            if ((directMeters < 30.0 && pathMeters > Math.Max(60.0, directMeters * 4.5)) ||
                pathMeters > Math.Max(200.0, directMeters * 4.0))
            {
                return
                [
                    [posA.Latitude, posA.Longitude],
                    [posB.Latitude, posB.Longitude]
                ];
            }
        }

        return path;
    }

    private double ComputePathLengthMeters(IReadOnlyList<double[]> path)
    {
        if (path.Count < 2) return 0.0;
        double total = 0.0;
        var prev = _transform.GeoToMetric(path[0][0], path[0][1]);
        for (int i = 1; i < path.Count; i++)
        {
            var curr = _transform.GeoToMetric(path[i][0], path[i][1]);
            total += CoordinateTransform.MetricDistance(prev, curr);
            prev = curr;
        }
        return total;
    }
}
