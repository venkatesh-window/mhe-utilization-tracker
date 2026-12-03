using System.Text.Json;
using System.Text.Json.Serialization;
using CaterpillarMHE.Application.Algorithms;
using CaterpillarMHE.Domain.Entities;
using CaterpillarMHE.Domain.Enums;
using CaterpillarMHE.Domain.Models;
using Xunit;

namespace CaterpillarMHE.Tests;

public sealed class AlgorithmUnitTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public void AdaptiveKalman_InitializesFromFirstCoordinate()
    {
        var transform = new CoordinateTransform(13.0950, 79.9045);
        var kf = new AdaptiveKalmanFilter(transform: transform);
        long t0 = DateTimeOffset.Parse("2026-11-18T10:00:00Z").ToUnixTimeMilliseconds();

        var state = kf.Initialize(13.0950, 79.9045, t0, 3.0);

        Assert.NotNull(state);
        Assert.True(Math.Abs(state.X) < 0.01);
        Assert.True(Math.Abs(state.Y) < 0.01);
        Assert.Equal(0.0, state.Vx);
        Assert.Equal(0.0, state.Vy);
        Assert.Equal(TrackingStatus.LIVE, state.Status);
    }

    [Fact]
    public void AdaptiveKalman_EstimatesConstantVelocityAccurately()
    {
        var transform = new CoordinateTransform(13.0950, 79.9045);
        var kf = new AdaptiveKalmanFilter(accelerationNoiseVariance: 0.5, transform: transform);
        long time = DateTimeOffset.Parse("2026-11-18T10:00:00Z").ToUnixTimeMilliseconds();

        kf.Initialize(13.0950, 79.9045, time, 2.0);
        const double dLon = 0.0000378;
        double currLon = 79.9045;
        KalmanFilteredState? state = null;

        for (int i = 1; i <= 5; i++)
        {
            time += 1000;
            currLon += dLon;
            state = kf.Update(13.0950, currLon, time, 2.0);
        }

        Assert.NotNull(state);
        Assert.True(state!.Accepted);
        Assert.InRange(state.Vx, 2.5, 5.5);
        Assert.True(Math.Abs(state.Vy) < 1.0);
        Assert.True(state.Speed > 2.5);
    }

    [Fact]
    public void AdaptiveKalman_RejectsLargeGpsJumpsUsingMahalanobis()
    {
        var transform = new CoordinateTransform(13.0950, 79.9045);
        var kf = new AdaptiveKalmanFilter(outlierThreshold: 9.21, transform: transform);
        long time = DateTimeOffset.Parse("2026-11-18T10:00:00Z").ToUnixTimeMilliseconds();

        kf.Initialize(13.0950, 79.9045, time, 2.0);
        for (int i = 1; i <= 3; i++)
        {
            time += 1000;
            kf.Update(13.0950, 79.9045 + i * 0.00003, time, 2.0);
        }

        time += 1000;
        var outlier = kf.Update(13.0950 + 0.001, 79.9045, time, 2.0);

        Assert.False(outlier.Accepted);
        Assert.True(outlier.MahalanobisDistance > 9.21);
    }

    [Fact]
    public void AdaptiveKalman_ReanchorsAfterProlongedGpsGap()
    {
        var transform = new CoordinateTransform(13.0950, 79.9045);
        var kf = new AdaptiveKalmanFilter(outlierThreshold: 9.21, transform: transform);
        long time = DateTimeOffset.Parse("2026-11-18T10:00:00Z").ToUnixTimeMilliseconds();

        kf.Initialize(13.0950, 79.9045, time, 2.0);
        // Simulate 5 minutes (300s) silence while vehicle moved 111m north
        time += 300_000;
        var reanchored = kf.Update(13.0960, 79.9045, time, 3.0);

        Assert.True(reanchored.Accepted);
        Assert.Equal(TrackingStatus.LIVE, reanchored.Status);
        Assert.Equal(13.0960, reanchored.Latitude, 5);
    }

    [Fact]
    public void RoadGraph_GetInterpolatedRoadPath_AvoidsFullPlantDetoursOnOnewayJitterOrOverlap()
    {
        string dir = Path.Combine(AppContext.BaseDirectory, "Fixtures");
        var roads = JsonSerializer.Deserialize<List<Road>>(File.ReadAllText(Path.Combine(dir, "roads.json")), JsonOptions)!;
        foreach (var r in roads)
        {
            if (string.IsNullOrEmpty(r.RoadId)) r.RoadId = r.Id ?? "";
            if (string.IsNullOrEmpty(r.RoadName)) r.RoadName = r.Name ?? "";
        }

        var graph = new RoadNetworkGraph();
        graph.Build(roads);

        // 1. Overlapping segments R02_seg_16 -> R01_seg_0 ~8m apart should not overshoot 55m west
        var posR02 = new SnappedPosition
        {
            RoadId = "R02", SegmentId = "R02_seg_16",
            Latitude = 13.093747, Longitude = 79.907301, IsSnapped = true
        };
        var posR01 = new SnappedPosition
        {
            RoadId = "R01", SegmentId = "R01_seg_0",
            Latitude = 13.093753, Longitude = 79.907381, IsSnapped = true
        };
        var shortPath = graph.GetInterpolatedRoadPath(posR02, posR01, sanitizeDetours: true);
        Assert.Equal(2, shortPath.Count);

        // 2. Oneway reverse jitter R01_seg_1 -> R01_seg_0 should stay on R01 rather than looping around plant
        var seg1 = new SnappedPosition
        {
            RoadId = "R01", SegmentId = "R01_seg_1",
            Latitude = 13.093758, Longitude = 79.906800, IsSnapped = true
        };
        var seg0 = new SnappedPosition
        {
            RoadId = "R01", SegmentId = "R01_seg_0",
            Latitude = 13.093755, Longitude = 79.906900, IsSnapped = true
        };
        var reverseSameRoad = graph.GetInterpolatedRoadPath(seg1, seg0, sanitizeDetours: true);
        Assert.True(reverseSameRoad.Count <= 3);

        // 3. Reverse traverse across NW R01 -> R09 -> R01 must follow road bend & R09 instead of diagonal off-road chord
        var nwTop = new SnappedPosition
        {
            RoadId = "R01", SegmentId = "R01_seg_17",
            Latitude = 13.098916, Longitude = 79.902609, IsSnapped = true
        };
        var r09Mid = new SnappedPosition
        {
            RoadId = "R09", SegmentId = "R09_seg_2",
            Latitude = 13.097651, Longitude = 79.901587, IsSnapped = true
        };
        var r01West = new SnappedPosition
        {
            RoadId = "R01", SegmentId = "R01_seg_11",
            Latitude = 13.096219, Longitude = 79.901850, IsSnapped = true
        };
        var nwReversePath = graph.GetInterpolatedRoadPath(nwTop, r09Mid, sanitizeDetours: true);
        nwReversePath.AddRange(graph.GetInterpolatedRoadPath(r09Mid, r01West, sanitizeDetours: true).Skip(1));
        Assert.Contains(nwReversePath, p => Math.Abs(p[0] - 13.098411) < 1e-4 && Math.Abs(p[1] - 79.902313) < 1e-4);
        Assert.Contains(nwReversePath, p => Math.Abs(p[0] - 13.098055) < 1e-4 && Math.Abs(p[1] - 79.901562) < 1e-4);
        Assert.Contains(nwReversePath, p => Math.Abs(p[0] - 13.096508) < 1e-4 && Math.Abs(p[1] - 79.901690) < 1e-4);

        // Every consecutive chord midpoint must remain tightly on a road segment
        var transform = CoordinateTransform.Default;
        var allSegs = graph.GetAllSegments();
        for (int i = 0; i < nwReversePath.Count - 1; i++)
        {
            var m1 = transform.GeoToMetric(nwReversePath[i][0], nwReversePath[i][1]);
            var m2 = transform.GeoToMetric(nwReversePath[i + 1][0], nwReversePath[i + 1][1]);
            var mid = new MetricPoint((m1.X + m2.X) * 0.5, (m1.Y + m2.Y) * 0.5);
            double minDist = allSegs.Min(s => RoadGeometry.ProjectPointToSegment(
                mid,
                new MetricPoint(s.StartPoint.X, s.StartPoint.Y),
                new MetricPoint(s.EndPoint.X, s.EndPoint.Y)).DistanceMeters);
            Assert.True(minDist < 4.0, $"Chord {i} deviated {minDist:F2}m off road");
        }
    }

    [Fact]
    public void AdaptiveKalman_HandlesSparse30sSkyNavIntervalsWithoutCornerRejection()
    {
        var kf = new AdaptiveKalmanFilter();
        // Rapid 165m south-to-north motion in 30s followed by slowing down to 20m in 30s
        var pings = new[]
        {
            (Lat: 13.094421, Lon: 79.902630, Time: "2026-12-01T04:33:22Z"),
            (Lat: 13.095172, Lon: 79.902311, Time: "2026-12-01T04:33:52Z"),
            (Lat: 13.096632, Lon: 79.901608, Time: "2026-12-01T04:34:22Z"),
            (Lat: 13.096816, Lon: 79.901595, Time: "2026-12-01T04:34:52Z"),
            (Lat: 13.096892, Lon: 79.901594, Time: "2026-12-01T04:35:12Z"),
            (Lat: 13.097933, Lon: 79.901579, Time: "2026-12-01T04:35:46Z")
        };

        foreach (var ping in pings)
        {
            long ts = DateTimeOffset.Parse(ping.Time).ToUnixTimeMilliseconds();
            var state = kf.Update(ping.Lat, ping.Lon, ts, 3.5);
            Assert.True(state.Accepted, $"Sparse ping at {ping.Time} should not be falsely rejected");
            Assert.Equal(TrackingStatus.LIVE, state.Status);
        }
    }

    [Fact]
    public void AdaptiveKalman_HandlesMissingObservationsWithUncertaintyGrowth()
    {
        var transform = new CoordinateTransform(13.0950, 79.9045);
        var kf = new AdaptiveKalmanFilter(transform: transform);
        long time = DateTimeOffset.Parse("2026-11-18T10:00:00Z").ToUnixTimeMilliseconds();

        kf.Initialize(13.0950, 79.9045, time, 2.0);
        double initialUncertainty = kf.GetState()!.PositionUncertainty;

        kf.HandleMissingObservation(1.0);
        kf.HandleMissingObservation(1.0);
        var predicted = kf.HandleMissingObservation(1.0)!;

        Assert.Equal(TrackingStatus.PREDICTED, predicted.Status);
        Assert.Equal(3, predicted.ConsecutiveMissed);
        Assert.True(predicted.PositionUncertainty > initialUncertainty);
    }

    [Fact]
    public void VehicleKalmanTracker_MaintainsIndependentPerVehicleState()
    {
        var transform = new CoordinateTransform(13.0950, 79.9045);
        var tracker = new VehicleKalmanTracker(transform: transform);
        long t0 = DateTimeOffset.Parse("2026-11-18T10:00:00Z").ToUnixTimeMilliseconds();

        var s1 = tracker.Update("MH001", 13.0950, 79.9045, t0);
        var s2 = tracker.Update("MH002", 13.0970, 79.9070, t0);

        Assert.NotEqual(s1.X, s2.X);
        Assert.Equal(13.0950, tracker.GetState("MH001")!.Latitude, 8);
        Assert.Equal(13.0970, tracker.GetState("MH002")!.Latitude, 8);
    }

    [Fact]
    public void RoadGeometry_ValidationChecksValidDuplicateHairpinAndSelfIntersection()
    {
        var transform = new CoordinateTransform(13.0950, 79.9045);

        var validRoad = new Road
        {
            RoadId = "R01",
            RoadName = "Assembly Road",
            Points = [[13.0950, 79.9020], [13.0950, 79.9040], [13.0950, 79.9060]]
        };
        var validRes = RoadGeometry.ValidateRoadGeometry(validRoad, transform);
        Assert.True(validRes.Valid);
        Assert.Empty(validRes.Errors);

        var dupRoad = new Road
        {
            RoadId = "R_DUP",
            RoadName = "Duplicate Test",
            Points = [[13.0950, 79.9020], [13.0950, 79.9020], [13.0950, 79.9040]]
        };
        var dupRes = RoadGeometry.ValidateRoadGeometry(dupRoad, transform);
        Assert.Contains(dupRes.Warnings, w => w.Contains("identical") || w.Contains("duplicate"));

        var hairpinRoad = new Road
        {
            RoadId = "R_HAIRPIN",
            RoadName = "Hairpin Test",
            Points = [[13.0950, 79.9020], [13.0950, 79.9040], [13.0950, 79.9021]]
        };
        var hairpinRes = RoadGeometry.ValidateRoadGeometry(hairpinRoad, transform);
        Assert.Contains(hairpinRes.Warnings, w => w.Contains("hairpin") || w.Contains("reversal"));

        var crossRoad = new Road
        {
            RoadId = "R_CROSS",
            RoadName = "Crossing Test",
            Points = [[13.0940, 79.9020], [13.0960, 79.9040], [13.0960, 79.9020], [13.0940, 79.9040]]
        };
        var crossRes = RoadGeometry.ValidateRoadGeometry(crossRoad, transform);
        Assert.False(crossRes.Valid);
        Assert.Contains(crossRes.Errors, e => e.Contains("Self-intersection"));
    }

    [Fact]
    public void RoadGraph_DecomposesIndexesComputesDijkstraAndInterpolates()
    {
        var transform = new CoordinateTransform(13.0950, 79.9045);
        var roads = new List<Road>
        {
            new()
            {
                RoadId = "R01", RoadName = "Main West-East Road",
                Points = [[13.0950, 79.9020], [13.0950, 79.9045], [13.0950, 79.9070]],
                Directionality = RoadDirectionality.Bidirectional, ConnectedRoads = ["R02"]
            },
            new()
            {
                RoadId = "R02", RoadName = "Cross North-South Road",
                Points = [[13.0930, 79.9045], [13.0950, 79.9045], [13.0970, 79.9045]],
                Directionality = RoadDirectionality.Bidirectional, ConnectedRoads = ["R01"]
            },
            new()
            {
                RoadId = "R03", RoadName = "Isolated North Spur",
                Points = [[13.0980, 79.9010], [13.0985, 79.9010]],
                Directionality = RoadDirectionality.Bidirectional
            }
        };

        var graph = new RoadNetworkGraph(transform: transform);
        graph.Build(roads);

        var segments = graph.GetAllSegments();
        Assert.Equal(5, segments.Count);
        Assert.InRange(segments[0].Length, 200.0, 300.0);

        var nearby = graph.FindSegmentsNear(0, 0, 50.0);
        Assert.True(nearby.Count >= 2);
        var roadIds = nearby.Select(s => s.RoadId).ToHashSet();
        Assert.Contains("R01", roadIds);
        Assert.Contains("R02", roadIds);

        double dist = graph.ShortestPathDistance("R01_seg_0", "R02_seg_1");
        Assert.True(double.IsFinite(dist) && dist > 0);
        Assert.Equal(double.PositiveInfinity, graph.ShortestPathDistance("R01_seg_0", "R03_seg_0"));

        var posA = new SnappedPosition { Latitude = 13.0950, Longitude = 79.9030, SegmentId = "R01_seg_0", RoadId = "R01" };
        var posB = new SnappedPosition { Latitude = 13.0940, Longitude = 79.9045, SegmentId = "R02_seg_0", RoadId = "R02" };
        var path = graph.GetInterpolatedRoadPath(posA, posB);

        Assert.True(path.Count >= 3);
        Assert.Equal(13.0950, path[0][0]);
        Assert.Contains(path, p => Math.Abs(p[0] - 13.0950) < 1e-4 && Math.Abs(p[1] - 79.9045) < 1e-4);
        Assert.Equal(13.0940, path[^1][0]);
    }

    [Fact]
    public void HmmMatcher_EmissionAndTransitionProbabilitiesBehaveCorrectly()
    {
        var transform = new CoordinateTransform(13.0950, 79.9045);
        var hmm = new HMMMapMatcherAlias(beta: 5.0);

        var close = new RoadCandidate { DistanceMeters = 2.0, HeadingDelta = 10.0 };
        var far = new RoadCandidate { DistanceMeters = 25.0, HeadingDelta = 10.0 };
        var state = new KalmanFilteredState { PositionUncertainty = 4.0 };

        Assert.True(hmm.ComputeEmissionLogProb(close, state) > hmm.ComputeEmissionLogProb(far, state));

        var graph = new RoadNetworkGraph(transform: transform);
        graph.Build([new Road
        {
            RoadId = "R01", RoadName = "Main Line",
            Points = [[13.0950, 79.9020], [13.0950, 79.9060]],
            Directionality = RoadDirectionality.Bidirectional
        }]);

        var prevCand = new RoadCandidate { SegmentId = "R01_seg_0", T = 0.1, SegmentLength = 400.0 };
        var consistent = new RoadCandidate { SegmentId = "R01_seg_0", T = 0.15, SegmentLength = 400.0 };
        var inconsistent = new RoadCandidate { SegmentId = "R01_seg_0", T = 0.9, SegmentLength = 400.0 };

        var prevState = new KalmanFilteredState { X = 0, Y = 0 };
        var currState = new KalmanFilteredState { X = 20, Y = 0 };

        double pGood = hmm.ComputeTransitionLogProb(prevCand, consistent, prevState, currState, graph, 5.0);
        double pBad = hmm.ComputeTransitionLogProb(prevCand, inconsistent, prevState, currState, graph, 5.0);
        Assert.True(pGood > pBad);
    }

    [Fact]
    public void ViterbiMatcher_PreventsFlipFloppingBetweenParallelRoads()
    {
        var transform = new CoordinateTransform(13.0950, 79.9045);
        var graph = new RoadNetworkGraph(transform: transform);
        graph.Build([
            new Road { RoadId = "ROAD_A", RoadName = "Main Line South", Points = [[13.0950, 79.9020], [13.0950, 79.9060]], Directionality = RoadDirectionality.Bidirectional },
            new Road { RoadId = "ROAD_B", RoadName = "Parallel Service Line", Points = [[13.0952, 79.9020], [13.0952, 79.9060]], Directionality = RoadDirectionality.Bidirectional }
        ]);

        var hmm = new HmmMapMatcher();
        var viterbi = new ViterbiMatcher(hmm, maxWindowSize: 20);
        long t0 = DateTimeOffset.Parse("2026-11-18T10:00:00Z").ToUnixTimeMilliseconds();

        var sequence = new[]
        {
            (X: 10.0, Y: 1.0, Time: t0),
            (X: 25.0, Y: 2.0, Time: t0 + 3000),
            (X: 40.0, Y: 12.0, Time: t0 + 6000),
            (X: 55.0, Y: 2.0, Time: t0 + 9000)
        };

        ViterbiCandidate? lastChosen = null;
        foreach (var step in sequence)
        {
            var filtered = new KalmanFilteredState
            {
                X = step.X, Y = step.Y, Speed = 5.0, Heading = 90.0,
                PositionUncertainty = 3.5, TimestampMs = step.Time
            };

            var candA = new RoadCandidate
            {
                SegmentId = "ROAD_A_seg_0", RoadId = "ROAD_A", RoadName = "Main Line South",
                DistanceMeters = Math.Abs(step.Y), SegmentLength = 400.0, T = step.X / 400.0, HeadingDelta = 0.0
            };
            var candB = new RoadCandidate
            {
                SegmentId = "ROAD_B_seg_0", RoadId = "ROAD_B", RoadName = "Parallel Service Line",
                DistanceMeters = Math.Abs(step.Y - 22.0), SegmentLength = 400.0, T = step.X / 400.0, HeadingDelta = 0.0
            };

            lastChosen = viterbi.ProcessStep(filtered, [candA, candB], graph);
        }

        Assert.NotNull(lastChosen);
        Assert.Equal("ROAD_A", lastChosen!.RoadId);
        var opt = viterbi.GetOptimalSequence();
        Assert.Equal(4, opt.Count);
        Assert.Equal("ROAD_A", opt[3].RoadId);
    }

    [Fact]
    public void IntegratedPipeline_TracksTurnFromR01OntoR05()
    {
        var transform = new CoordinateTransform(13.0950, 79.9045);
        var graph = new RoadNetworkGraph(transform: transform);
        graph.Build([
            new Road
            {
                RoadId = "R01", RoadName = "Perimeter Road North",
                Points = [[13.0970, 79.9020], [13.0970, 79.9045], [13.0970, 79.9070]],
                Directionality = RoadDirectionality.Bidirectional, ConnectedRoads = ["R05"]
            },
            new Road
            {
                RoadId = "R05", RoadName = "Central Logistics Spine",
                Points = [[13.0970, 79.9045], [13.0950, 79.9045], [13.0930, 79.9045]],
                Directionality = RoadDirectionality.Bidirectional, ConnectedRoads = ["R01"]
            }
        ]);

        var kf = new AdaptiveKalmanFilter(defaultGpsAccuracy: 3.0, transform: transform);
        var hmm = new HmmMapMatcher();
        var viterbi = new ViterbiMatcher(hmm);

        var observations = new[]
        {
            (Lat: 13.09701, Lon: 79.90435, Time: "2026-11-18T10:00:00Z", Acc: 2.5),
            (Lat: 13.09702, Lon: 79.90443, Time: "2026-11-18T10:00:02Z", Acc: 2.5),
            (Lat: 13.09692, Lon: 79.90451, Time: "2026-11-18T10:00:04Z", Acc: 2.5),
            (Lat: 13.09683, Lon: 79.90450, Time: "2026-11-18T10:00:06Z", Acc: 2.5)
        };

        SnappedPosition? lastSnapped = null;
        var history = new List<SnappedPosition>();

        foreach (var obs in observations)
        {
            long ts = DateTimeOffset.Parse(obs.Time).ToUnixTimeMilliseconds();
            var filtered = kf.Update(obs.Lat, obs.Lon, ts, obs.Acc);
            var candidates = RoadCandidateGenerator.GenerateRoadCandidates(filtered, graph, topK: 5, previousCandidate: lastSnapped, transform: transform);
            var best = viterbi.ProcessStep(filtered, candidates, graph);
            var snapped = RoadSnapper.SnapToRoad(filtered, best, graph, lastSnapped, transform: transform);
            if (snapped.IsSnapped) lastSnapped = snapped;
            history.Add(snapped);
        }

        Assert.Equal(4, history.Count);
        Assert.Equal("R01", history[0].RoadId);
        Assert.Equal("R01", history[1].RoadId);
        Assert.Equal("R05", history[2].RoadId);
        Assert.Equal("R05", history[3].RoadId);
        Assert.All(history, step =>
        {
            Assert.True(step.IsSnapped);
            Assert.Equal(TrackingStatus.LIVE, step.TrackingStatus);
            Assert.True(step.ConfidenceScore > 0.6);
        });
    }

    [Fact]
    public void RoutePlanner_AStarMatchesDijkstraAcrossFacilityLandmarksAndOnewayRules()
    {
        string fixturesDir = Path.Combine(AppContext.BaseDirectory, "Fixtures");
        var roads = JsonSerializer.Deserialize<List<Road>>(File.ReadAllText(Path.Combine(fixturesDir, "roads.json")), JsonOptions)!;
        foreach (var r in roads) { if (string.IsNullOrEmpty(r.RoadId)) r.RoadId = r.Id ?? ""; if (string.IsNullOrEmpty(r.RoadName)) r.RoadName = r.Name ?? ""; }
        var landmarksData = JsonSerializer.Deserialize<FacilityLandmarksDataset>(File.ReadAllText(Path.Combine(fixturesDir, "facilityLandmarks.json")), JsonOptions)!;

        var planner = new RoutePlanner(roads);
        double[] originCoords = [13.093553, 79.907792];
        var ptYard = landmarksData.Landmarks.First(l => l.Name == "PT YD");

        var res = planner.PlanRoute(originCoords, ptYard.Coordinates, "YOU ARE HERE", "PT YD");
        Assert.Null(res.Error);
        Assert.True(res.PathCoordinates.Count >= 20);
        Assert.Equal("A* Search", res.PrimaryAlgorithm!.Name);
        Assert.Equal("Dijkstra (Reference)", res.ValidationAlgorithm!.Name);
        Assert.True(res.ValidationAlgorithm.IsValidated);
        Assert.True(Math.Abs(res.PrimaryAlgorithm.DistanceMeters - res.ValidationAlgorithm.DistanceMeters) < 0.05);
        Assert.True(res.DistanceMeters > 1000.0);

        foreach (string name in new[] { "TOOLS", "BHL", "SCRAP YD", "AMT", "AFM" })
        {
            var lm = landmarksData.Landmarks.First(l => l.Name == name);
            var targetRes = planner.PlanRoute(originCoords, lm.Coordinates, "YOU ARE HERE", name);
            Assert.Null(targetRes.Error);
            Assert.True(targetRes.ValidationAlgorithm!.IsValidated);
            Assert.True(targetRes.PathCoordinates.Count >= 3);
        }

        var forward = planner.FindRouteAStar("R01_seg_0", "R01_seg_19");
        Assert.NotNull(forward?.Path);
        Assert.NotEmpty(forward!.Path!);

        var backward = planner.FindRouteAStar("R01_seg_19", "R01_seg_0");
        if (backward?.Path is not null)
        {
            Assert.Contains(backward.Path, id => id.StartsWith("R02", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void RoadNetworkGraph_SanitizedOnRoadPath_HasZeroOffRoadChordsAcrossAllSegmentPairs()
    {
        string fixturesDir = Path.Combine(AppContext.BaseDirectory, "Fixtures");
        var roads = JsonSerializer.Deserialize<List<Road>>(File.ReadAllText(Path.Combine(fixturesDir, "roads.json")), JsonOptions)!;
        foreach (var r in roads)
        {
            if (string.IsNullOrEmpty(r.RoadId)) r.RoadId = r.Id ?? "";
            if (string.IsNullOrEmpty(r.RoadName)) r.RoadName = r.Name ?? "";
        }

        var graph = new RoadNetworkGraph();
        graph.Build(roads);
        var allSegs = graph.GetAllSegments();
        var transform = CoordinateTransform.Default;
        var segMetrics = allSegs
            .Select(s => (A: new MetricPoint(s.StartPoint.X, s.StartPoint.Y), B: new MetricPoint(s.EndPoint.X, s.EndPoint.Y)))
            .ToList();

        double MinDistToNetwork(MetricPoint pt) =>
            segMetrics.Min(s => RoadGeometry.ProjectPointToSegment(pt, s.A, s.B).DistanceMeters);

        SnappedPosition MidpointSnap(RoadSegment seg)
        {
            var m = new MetricPoint((seg.StartPoint.X + seg.EndPoint.X) * 0.5, (seg.StartPoint.Y + seg.EndPoint.Y) * 0.5);
            var geo = transform.MetricToGeo(m.X, m.Y);
            return new SnappedPosition
            {
                Latitude = geo.Latitude,
                Longitude = geo.Longitude,
                RoadId = seg.RoadId,
                RoadName = seg.RoadName,
                SegmentId = seg.SegmentId,
                T = 0.5,
                IsSnapped = true,
                TrackingStatus = TrackingStatus.LIVE
            };
        }

        var snaps = allSegs.Select(MidpointSnap).ToList();
        foreach (var posA in snaps)
        {
            foreach (var posB in snaps)
            {
                var path = graph.GetInterpolatedRoadPath(posA, posB, sanitizeDetours: true);
                Assert.True(path.Count >= 2, $"Expected road path between {posA.SegmentId} and {posB.SegmentId}");

                for (int k = 0; k < path.Count - 1; k++)
                {
                    var p1 = transform.GeoToMetric(path[k][0], path[k][1]);
                    var p2 = transform.GeoToMetric(path[k + 1][0], path[k + 1][1]);
                    var mid = new MetricPoint((p1.X + p2.X) * 0.5, (p1.Y + p2.Y) * 0.5);
                    double midDist = MinDistToNetwork(mid);
                    Assert.True(
                        midDist <= 2.6,
                        $"Off-road chord between {posA.SegmentId} -> {posB.SegmentId} at step {k}: midpoint {midDist:F2}m off road network.");
                }
            }
        }
    }

    [Fact]
    public void AdaptiveKalman_IgnoresOutOfOrderTimestampsWithoutRewindingClock()
    {
        var transform = CoordinateTransform.Default;
        var kf = new AdaptiveKalmanFilter(transform: transform);
        long tNew = 2_000_000L;
        long tOld = 1_000_000L;

        kf.Update(13.0989, 79.9045, tNew, 3.0);
        var staleResult = kf.Update(13.0938, 79.9075, tOld, 3.0);

        Assert.Equal(tNew, staleResult.TimestampMs);
        Assert.InRange(staleResult.Latitude, 13.0988, 13.0990);
    }

    private sealed class HMMMapMatcherAlias(double beta)
    {
        private readonly HmmMapMatcher _inner = new(beta: beta);
        public double ComputeEmissionLogProb(RoadCandidate c, KalmanFilteredState s) => _inner.ComputeEmissionLogProb(c, s);
        public double ComputeTransitionLogProb(RoadCandidate a, RoadCandidate b, KalmanFilteredState pa, KalmanFilteredState pb, RoadNetworkGraph g, double dt)
            => _inner.ComputeTransitionLogProb(a, b, pa, pb, g, dt);
    }
}
