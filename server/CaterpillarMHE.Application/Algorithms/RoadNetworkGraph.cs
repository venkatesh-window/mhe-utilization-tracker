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
    private sealed record PhysicalJunction(
        double ExitLat,
        double ExitLon,
        double ExitT,
        double EntryLat,
        double EntryLon,
        double EntryT,
        double GapMeters);
    private sealed record PhysicalEdge(
        string ToSegmentId,
        PhysicalJunction Junction,
        double PenaltyCost,
        bool IsSameRoad);

    private readonly double _junctionTolerance;
    private readonly CoordinateTransform _transform;
    private readonly SpatialIndex<RoadSegment> _spatialIndex = new();
    private readonly Dictionary<string, RoadSegment> _segments = new();
    private readonly List<RoadSegment> _orderedSegments = [];
    private readonly Dictionary<string, Road> _roads = new();
    private readonly Dictionary<string, List<GraphEdge>> _adjacencyList = new();
    private readonly Dictionary<string, List<PhysicalEdge>> _physicalAdjacencyList = new();
    private readonly Dictionary<(string FromId, string ToId), PhysicalJunction> _physicalConnections = new();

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
                _physicalAdjacencyList[seg.SegmentId] = [];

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
        _physicalAdjacencyList.Clear();
        _physicalConnections.Clear();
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

        BuildPhysicalEdges();
    }

    private void BuildPhysicalEdges()
    {
        var allSegments = _orderedSegments;

        foreach (var seg in allSegments)
        {
            string nextSegId = $"{seg.RoadId}_seg_{seg.SegmentIndex + 1}";
            if (_segments.TryGetValue(nextSegId, out var nextSeg))
            {
                _roads.TryGetValue(seg.RoadId, out var road);
                bool isOneway = (road?.Directionality ?? seg.Directionality) == RoadDirectionality.Oneway;

                var forwardJunction = new PhysicalJunction(
                    seg.EndPoint.Lat, seg.EndPoint.Lon, 1.0,
                    nextSeg.StartPoint.Lat, nextSeg.StartPoint.Lon, 0.0, 0.0);
                double forwardPenalty = !seg.IsNoTruckZone && nextSeg.IsNoTruckZone ? 250.0 : 0.0;
                AddPhysicalEdge(seg.SegmentId, nextSegId, forwardJunction, forwardPenalty, isSameRoad: true);

                var reverseJunction = new PhysicalJunction(
                    nextSeg.StartPoint.Lat, nextSeg.StartPoint.Lon, 0.0,
                    seg.EndPoint.Lat, seg.EndPoint.Lon, 1.0, 0.0);
                double reversePenalty = (isOneway ? 8.0 : 0.0) + (!nextSeg.IsNoTruckZone && seg.IsNoTruckZone ? 250.0 : 0.0);
                AddPhysicalEdge(nextSegId, seg.SegmentId, reverseJunction, reversePenalty, isSameRoad: true);
            }
        }

        const double maxTightJunctionMeters = 8.5;
        const double maxFallbackJunctionMeters = 20.0;
        var tightConnectedRoadPairs = new HashSet<(string, string)>();
        var candidateTight = new List<(RoadSegment SegA, RoadSegment SegB, PhysicalJunction Junc, double Dist)>();
        var candidateFallbacks = new List<(RoadSegment SegA, RoadSegment SegB, PhysicalJunction Junc, double Dist)>();

        for (int i = 0; i < allSegments.Count; i++)
        {
            var segA = allSegments[i];
            var roadA = _roads[segA.RoadId];

            for (int j = i + 1; j < allSegments.Count; j++)
            {
                var segB = allSegments[j];
                if (segA.RoadId == segB.RoadId) continue;

                var roadB = _roads[segB.RoadId];
                var (dist, juncAtoB) = ComputeBestPhysicalJunction(segA, segB);

                if (dist <= maxTightJunctionMeters)
                {
                    candidateTight.Add((segA, segB, juncAtoB, dist));
                    string rMin = string.CompareOrdinal(segA.RoadId, segB.RoadId) <= 0 ? segA.RoadId : segB.RoadId;
                    string rMax = string.CompareOrdinal(segA.RoadId, segB.RoadId) <= 0 ? segB.RoadId : segA.RoadId;
                    tightConnectedRoadPairs.Add((rMin, rMax));
                }
                else
                {
                    bool explicitlyConnected =
                        (roadA.ConnectedRoads?.Contains(segB.RoadId) ?? false) ||
                        (roadB.ConnectedRoads?.Contains(segA.RoadId) ?? false);
                    if (explicitlyConnected && dist <= maxFallbackJunctionMeters)
                    {
                        candidateFallbacks.Add((segA, segB, juncAtoB, dist));
                    }
                }
            }
        }

        // Skip redundant Y-fork median shortcuts (>1.5m gap) when an adjacent segment pair on the same
        // two roads already forms a tighter crossing/junction nearby.
        foreach (var cand in candidateTight)
        {
            if (cand.Dist > 1.5)
            {
                bool hasTighterNeighborJunction = candidateTight.Any(other =>
                    ((other.SegA.RoadId == cand.SegA.RoadId && other.SegB.RoadId == cand.SegB.RoadId) ||
                     (other.SegA.RoadId == cand.SegB.RoadId && other.SegB.RoadId == cand.SegA.RoadId)) &&
                    other.Dist + 1.0 < cand.Dist &&
                    Math.Abs((other.SegA.RoadId == cand.SegA.RoadId ? other.SegA.SegmentIndex : other.SegB.SegmentIndex) - cand.SegA.SegmentIndex) <= 2 &&
                    Math.Abs((other.SegB.RoadId == cand.SegB.RoadId ? other.SegB.SegmentIndex : other.SegA.SegmentIndex) - cand.SegB.SegmentIndex) <= 2);
                if (hasTighterNeighborJunction)
                {
                    continue;
                }
            }

            AddBidirectionalPhysicalCrossEdge(cand.SegA, cand.SegB, cand.Junc);
        }

        foreach (var group in candidateFallbacks.GroupBy(c =>
                     string.CompareOrdinal(c.SegA.RoadId, c.SegB.RoadId) <= 0
                         ? (c.SegA.RoadId, c.SegB.RoadId)
                         : (c.SegB.RoadId, c.SegA.RoadId)))
        {
            if (tightConnectedRoadPairs.Contains(group.Key)) continue;
            var best = group.OrderBy(c => c.Dist).First();
            AddBidirectionalPhysicalCrossEdge(best.SegA, best.SegB, best.Junc);
        }
    }

    private void AddBidirectionalPhysicalCrossEdge(RoadSegment segA, RoadSegment segB, PhysicalJunction juncAtoB)
    {
        double gapPenalty = juncAtoB.GapMeters > 0.5 ? juncAtoB.GapMeters * 4.0 : 0.0;
        double penaltyAtoB = gapPenalty + (!segA.IsNoTruckZone && segB.IsNoTruckZone ? 250.0 : 0.0);
        double penaltyBtoA = gapPenalty + (!segB.IsNoTruckZone && segA.IsNoTruckZone ? 250.0 : 0.0);

        AddPhysicalEdge(segA.SegmentId, segB.SegmentId, juncAtoB, penaltyAtoB, isSameRoad: false);
        var juncBtoA = new PhysicalJunction(
            juncAtoB.EntryLat, juncAtoB.EntryLon, juncAtoB.EntryT,
            juncAtoB.ExitLat, juncAtoB.ExitLon, juncAtoB.ExitT,
            juncAtoB.GapMeters);
        AddPhysicalEdge(segB.SegmentId, segA.SegmentId, juncBtoA, penaltyBtoA, isSameRoad: false);
    }

    private void AddPhysicalEdge(
        string fromId,
        string toId,
        PhysicalJunction junction,
        double penaltyCost,
        bool isSameRoad)
    {
        if (!_physicalAdjacencyList.TryGetValue(fromId, out var edges))
        {
            edges = [];
            _physicalAdjacencyList[fromId] = edges;
        }

        if (!edges.Any(e => e.ToSegmentId == toId))
        {
            edges.Add(new PhysicalEdge(toId, junction, penaltyCost, isSameRoad));
            _physicalConnections[(fromId, toId)] = junction;
        }
    }

    private (double Dist, PhysicalJunction Junction) ComputeBestPhysicalJunction(RoadSegment segA, RoadSegment segB)
    {
        var a1 = new MetricPoint(segA.StartPoint.X, segA.StartPoint.Y);
        var a2 = new MetricPoint(segA.EndPoint.X, segA.EndPoint.Y);
        var b1 = new MetricPoint(segB.StartPoint.X, segB.StartPoint.Y);
        var b2 = new MetricPoint(segB.EndPoint.X, segB.EndPoint.Y);

        var inter = RoadGeometry.TryGetSegmentIntersection(a1, a2, b1, b2);
        if (inter.HasValue)
        {
            var projA = RoadGeometry.ProjectPointToSegment(inter.Value, a1, a2);
            var projB = RoadGeometry.ProjectPointToSegment(inter.Value, b1, b2);
            var geo = _transform.MetricToGeo(inter.Value.X, inter.Value.Y);
            return (0.0, new PhysicalJunction(geo.Latitude, geo.Longitude, projA.T, geo.Latitude, geo.Longitude, projB.T, 0.0));
        }

        double bestDist = double.PositiveInfinity;
        PhysicalJunction? bestJunc = null;

        void ConsiderEndpoint(RoadPoint endPt, double endT, bool endIsOnA, RoadSegment otherSeg, MetricPoint other1, MetricPoint other2)
        {
            var proj = RoadGeometry.ProjectPointToSegment(new MetricPoint(endPt.X, endPt.Y), other1, other2);
            if (proj.DistanceMeters < bestDist)
            {
                bestDist = proj.DistanceMeters;
                var projGeo = _transform.MetricToGeo(proj.ProjectedMetric.X, proj.ProjectedMetric.Y);
                bestJunc = endIsOnA
                    ? new PhysicalJunction(endPt.Lat, endPt.Lon, endT, projGeo.Latitude, projGeo.Longitude, proj.T, proj.DistanceMeters)
                    : new PhysicalJunction(projGeo.Latitude, projGeo.Longitude, proj.T, endPt.Lat, endPt.Lon, endT, proj.DistanceMeters);
            }
        }

        ConsiderEndpoint(segA.StartPoint, 0.0, true, segB, b1, b2);
        ConsiderEndpoint(segA.EndPoint, 1.0, true, segB, b1, b2);
        ConsiderEndpoint(segB.StartPoint, 0.0, false, segA, a1, a2);
        ConsiderEndpoint(segB.EndPoint, 1.0, false, segA, a1, a2);

        return (bestDist, bestJunc!);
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

    public double GetPhysicalNetworkDistance(RoadCandidate candA, RoadCandidate candB)
    {
        if (candA.SegmentId == candB.SegmentId)
        {
            var seg = GetSegment(candA.SegmentId);
            double len = seg is not null ? seg.Length : (candA.SegmentLength > 0 ? candA.SegmentLength : 10.0);
            return Math.Abs(candA.T - candB.T) * len;
        }

        var path = FindPhysicalSegmentChain(candA.SegmentId, candA.T, candB.SegmentId, candB.T);
        return path is null ? double.PositiveInfinity : path.PhysicalMeters;
    }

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

        if (sanitizeDetours)
        {
            return GetSanitizedOnRoadPath(posA, posB);
        }

        var segIds = FindShortestSegmentPath(posA.SegmentId, posB.SegmentId);
        if (segIds is null || segIds.Count == 0)
        {
            return BuildFallbackSameRoadOrDirect(posA, posB, dedup: false);
        }

        return BuildDirectedPathCoordinates(posA, posB, segIds, usePhysicalJunctions: false);
    }

    private List<double[]> GetSanitizedOnRoadPath(SnappedPosition posA, SnappedPosition posB)
    {
        var segA = GetSegment(posA.SegmentId!);
        var segB = GetSegment(posB.SegmentId!);
        if (segA is null || segB is null)
        {
            double fallbackDirect = CoordinateTransform.MetricDistance(
                _transform.GeoToMetric(posA.Latitude, posA.Longitude),
                _transform.GeoToMetric(posB.Latitude, posB.Longitude));
            return fallbackDirect <= 12.0
                ? [[posA.Latitude, posA.Longitude], [posB.Latitude, posB.Longitude]]
                : [[posB.Latitude, posB.Longitude]];
        }

        var mA = _transform.GeoToMetric(posA.Latitude, posA.Longitude);
        var mB = _transform.GeoToMetric(posB.Latitude, posB.Longitude);
        double directMeters = CoordinateTransform.MetricDistance(mA, mB);

        // Micro-jitter between directly adjacent junction segments (e.g. R02_seg_16 -> R01_seg_0 ~8m apart)
        // only when the straight chord itself stays right on the combined road geometry.
        if (directMeters <= 12.0 && _physicalConnections.ContainsKey((segA.SegmentId, segB.SegmentId)))
        {
            var mid = new MetricPoint((mA.X + mB.X) * 0.5, (mA.Y + mB.Y) * 0.5);
            double dMidA = RoadGeometry.ProjectPointToSegment(mid, new MetricPoint(segA.StartPoint.X, segA.StartPoint.Y), new MetricPoint(segA.EndPoint.X, segA.EndPoint.Y)).DistanceMeters;
            double dMidB = RoadGeometry.ProjectPointToSegment(mid, new MetricPoint(segB.StartPoint.X, segB.StartPoint.Y), new MetricPoint(segB.EndPoint.X, segB.EndPoint.Y)).DistanceMeters;
            if (Math.Min(dMidA, dMidB) <= 2.5)
            {
                return [[posA.Latitude, posA.Longitude], [posB.Latitude, posB.Longitude]];
            }
        }

        double tA = posA.T ?? RoadGeometry.ProjectPointToSegment(
            mA, new MetricPoint(segA.StartPoint.X, segA.StartPoint.Y), new MetricPoint(segA.EndPoint.X, segA.EndPoint.Y)).T;
        double tB = posB.T ?? RoadGeometry.ProjectPointToSegment(
            mB, new MetricPoint(segB.StartPoint.X, segB.StartPoint.Y), new MetricPoint(segB.EndPoint.X, segB.EndPoint.Y)).T;

        var physicalResult = FindPhysicalSegmentChain(segA.SegmentId, tA, segB.SegmentId, tB);
        var physicalPath = physicalResult is not null
            ? BuildPhysicalPathCoordinates(posA, posB, physicalResult.Edges)
            : null;
        double physicalLength = physicalPath is not null ? ComputePathLengthMeters(physicalPath) : double.PositiveInfinity;

        var segIds = FindShortestSegmentPath(posA.SegmentId!, posB.SegmentId!);
        bool leavesSameRoad = !string.IsNullOrEmpty(posA.RoadId) &&
                              posA.RoadId == posB.RoadId &&
                              segIds is not null &&
                              segIds.Any(id => GetSegment(id)?.RoadId != posA.RoadId);

        if (segIds is not null && segIds.Count > 0 && !leavesSameRoad && HasCleanPhysicalJunctions(segIds))
        {
            var directedPath = BuildDirectedPathCoordinates(posA, posB, segIds, usePhysicalJunctions: true);
            double directedLength = ComputePathLengthMeters(directedPath);

            bool directedDetoursFar = double.IsFinite(physicalLength) &&
                                      directedLength > Math.Max(45.0, physicalLength * 2.0);
            if (!directedDetoursFar)
            {
                return directedPath;
            }
        }

        if (physicalPath is { Count: >= 2 })
        {
            return physicalPath;
        }

        return BuildFallbackSameRoadOrDirect(posA, posB, dedup: true, allowDirectChord: false);
    }

    private bool HasCleanPhysicalJunctions(IReadOnlyList<string> segIds)
    {
        for (int k = 0; k < segIds.Count - 1; k++)
        {
            var currSeg = GetSegment(segIds[k]);
            var nextSeg = GetSegment(segIds[k + 1]);
            if (currSeg is null || nextSeg is null) return false;
            if (currSeg.RoadId != nextSeg.RoadId && !_physicalConnections.ContainsKey((currSeg.SegmentId, nextSeg.SegmentId)))
            {
                return false;
            }
        }
        return true;
    }

    private List<double[]> BuildDirectedPathCoordinates(
        SnappedPosition posA,
        SnappedPosition posB,
        IReadOnlyList<string> segIds,
        bool usePhysicalJunctions)
    {
        var path = new List<double[]> { new[] { posA.Latitude, posA.Longitude } };

        for (int k = 0; k < segIds.Count - 1; k++)
        {
            var currSeg = GetSegment(segIds[k]);
            var nextSeg = GetSegment(segIds[k + 1]);
            if (currSeg is null || nextSeg is null) continue;

            if (usePhysicalJunctions &&
                currSeg.RoadId != nextSeg.RoadId &&
                _physicalConnections.TryGetValue((currSeg.SegmentId, nextSeg.SegmentId), out var physJunc))
            {
                AppendDistinctCoord(path, physJunc.ExitLat, physJunc.ExitLon);
                AppendDistinctCoord(path, physJunc.EntryLat, physJunc.EntryLon);
                continue;
            }

            var conn = GetDirectConnection(currSeg, nextSeg);
            if (conn is not null)
            {
                var exitPt = conn.ExitA == "start" ? currSeg.StartPoint : currSeg.EndPoint;
                var entryPt = conn.EntryB == "start" ? nextSeg.StartPoint : nextSeg.EndPoint;
                AppendDistinctCoord(path, exitPt.Lat, exitPt.Lon);
                if (usePhysicalJunctions ||
                    Math.Abs(exitPt.Lat - entryPt.Lat) > 1e-6 ||
                    Math.Abs(exitPt.Lon - entryPt.Lon) > 1e-6)
                {
                    AppendDistinctCoord(path, entryPt.Lat, entryPt.Lon);
                }
            }
            else if (usePhysicalJunctions)
            {
                AppendDistinctCoord(path, currSeg.EndPoint.Lat, currSeg.EndPoint.Lon);
            }
            else
            {
                path.Add([currSeg.EndPoint.Lat, currSeg.EndPoint.Lon]);
            }
        }

        AppendDistinctCoord(path, posB.Latitude, posB.Longitude);
        return path;
    }

    private List<double[]> BuildPhysicalPathCoordinates(SnappedPosition posA, SnappedPosition posB, IReadOnlyList<PhysicalEdge> edges)
    {
        var path = new List<double[]> { new[] { posA.Latitude, posA.Longitude } };
        foreach (var edge in edges)
        {
            AppendDistinctCoord(path, edge.Junction.ExitLat, edge.Junction.ExitLon);
            AppendDistinctCoord(path, edge.Junction.EntryLat, edge.Junction.EntryLon);
        }
        AppendDistinctCoord(path, posB.Latitude, posB.Longitude);
        return path;
    }

    private List<double[]> BuildFallbackSameRoadOrDirect(
        SnappedPosition posA,
        SnappedPosition posB,
        bool dedup,
        bool allowDirectChord = true)
    {
        if (!string.IsNullOrEmpty(posA.RoadId) && posA.RoadId == posB.RoadId &&
            _roads.TryGetValue(posA.RoadId, out var road) &&
            GetSegment(posA.SegmentId!) is { } segA &&
            GetSegment(posB.SegmentId!) is { } segB)
        {
            int idxA = segA.SegmentIndex;
            int idxB = segB.SegmentIndex;
            var roadPath = new List<double[]> { new[] { posA.Latitude, posA.Longitude } };
            void AddPt(double lat, double lon)
            {
                if (dedup) AppendDistinctCoord(roadPath, lat, lon);
                else roadPath.Add([lat, lon]);
            }

            if (idxA < idxB)
            {
                for (int i = idxA + 1; i <= idxB; i++)
                {
                    AddPt(road.Points[i][0], road.Points[i][1]);
                }
            }
            else
            {
                for (int i = idxA; i > idxB; i--)
                {
                    AddPt(road.Points[i][0], road.Points[i][1]);
                }
            }
            AddPt(posB.Latitude, posB.Longitude);
            return roadPath;
        }

        if (!allowDirectChord)
        {
            double directMeters = CoordinateTransform.MetricDistance(
                _transform.GeoToMetric(posA.Latitude, posA.Longitude),
                _transform.GeoToMetric(posB.Latitude, posB.Longitude));
            if (directMeters > 12.0)
            {
                return [[posB.Latitude, posB.Longitude]];
            }
        }

        return
        [
            [posA.Latitude, posA.Longitude],
            [posB.Latitude, posB.Longitude]
        ];
    }

    private static void AppendDistinctCoord(List<double[]> path, double lat, double lon)
    {
        if (path.Count == 0)
        {
            path.Add([lat, lon]);
            return;
        }

        var last = path[^1];
        if (Math.Abs(last[0] - lat) > 1e-6 || Math.Abs(last[1] - lon) > 1e-6)
        {
            path.Add([lat, lon]);
        }
    }

    private sealed record PhysicalPathResult(List<PhysicalEdge> Edges, double PhysicalMeters);

    private PhysicalPathResult? FindPhysicalSegmentChain(string fromSegmentId, double fromT, string toSegmentId, double toT)
    {
        if (!_segments.TryGetValue(fromSegmentId, out var startSeg) ||
            !_segments.TryGetValue(toSegmentId, out var targetSeg))
        {
            return null;
        }

        if (fromSegmentId == toSegmentId)
        {
            return new PhysicalPathResult([], Math.Abs(toT - fromT) * startSeg.Length);
        }

        var states = new List<(string SegId, double T, double Weight, double PhysMeters, int ParentIdx, PhysicalEdge? ViaEdge)>
        {
            (fromSegmentId, Math.Clamp(fromT, 0.0, 1.0), 0.0, 0.0, -1, null)
        };
        var bestByNode = new Dictionary<(string SegId, int QuantT), double>
        {
            [(fromSegmentId, (int)Math.Round(Math.Clamp(fromT, 0.0, 1.0) * 1000.0))] = 0.0
        };

        var pq = new PriorityQueue<int, (double Weight, long Seq)>();
        long seq = 0;
        pq.Enqueue(0, (0.0, seq++));

        double bestTargetWeight = double.PositiveInfinity;
        double bestTargetPhys = double.PositiveInfinity;
        int bestTargetEndIdx = -1;

        while (pq.Count > 0)
        {
            int stateIdx = pq.Dequeue();
            var curr = states[stateIdx];

            if (curr.Weight >= bestTargetWeight)
            {
                break;
            }

            var key = (curr.SegId, (int)Math.Round(curr.T * 1000.0));
            if (bestByNode.TryGetValue(key, out double recorded) && curr.Weight > recorded + 1e-9)
            {
                continue;
            }

            if (curr.SegId == toSegmentId)
            {
                double finalSegDist = Math.Abs(Math.Clamp(toT, 0.0, 1.0) - curr.T) * targetSeg.Length;
                double totalWeight = curr.Weight + finalSegDist;
                if (totalWeight < bestTargetWeight)
                {
                    bestTargetWeight = totalWeight;
                    bestTargetPhys = curr.PhysMeters + finalSegDist;
                    bestTargetEndIdx = stateIdx;
                }
            }

            if (!_physicalAdjacencyList.TryGetValue(curr.SegId, out var neighbors) ||
                !_segments.TryGetValue(curr.SegId, out var currSeg))
            {
                continue;
            }

            foreach (var edge in neighbors)
            {
                double onSegDist = Math.Abs(edge.Junction.ExitT - curr.T) * currSeg.Length;
                double stepPhys = onSegDist + edge.Junction.GapMeters;
                double nextWeight = curr.Weight + stepPhys + edge.PenaltyCost;
                if (nextWeight >= bestTargetWeight)
                {
                    continue;
                }

                double nextT = Math.Clamp(edge.Junction.EntryT, 0.0, 1.0);
                var nextKey = (edge.ToSegmentId, (int)Math.Round(nextT * 1000.0));
                if (bestByNode.TryGetValue(nextKey, out double prevWeight) && prevWeight <= nextWeight + 1e-9)
                {
                    continue;
                }

                bestByNode[nextKey] = nextWeight;
                int nextIdx = states.Count;
                states.Add((edge.ToSegmentId, nextT, nextWeight, curr.PhysMeters + stepPhys, stateIdx, edge));
                pq.Enqueue(nextIdx, (nextWeight, seq++));
            }
        }

        if (bestTargetEndIdx < 0)
        {
            return null;
        }

        var edges = new List<PhysicalEdge>();
        int trace = bestTargetEndIdx;
        while (trace > 0)
        {
            var st = states[trace];
            if (st.ViaEdge is not null)
            {
                edges.Add(st.ViaEdge);
            }
            trace = st.ParentIdx;
        }
        edges.Reverse();
        return new PhysicalPathResult(edges, bestTargetPhys);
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
