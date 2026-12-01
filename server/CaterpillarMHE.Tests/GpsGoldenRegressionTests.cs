using System.Text.Json;
using System.Text.Json.Serialization;
using CaterpillarMHE.Application.Algorithms;
using CaterpillarMHE.Domain.Entities;
using CaterpillarMHE.Domain.Models;
using Xunit;

namespace CaterpillarMHE.Tests;

public sealed class GpsGoldenRegressionTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private static (List<Road> Roads, FacilityLandmarksDataset Landmarks, JsonDocument Golden) LoadFixtures()
    {
        string dir = Path.Combine(AppContext.BaseDirectory, "Fixtures");
        var roads = JsonSerializer.Deserialize<List<Road>>(File.ReadAllText(Path.Combine(dir, "roads.json")), JsonOptions)!;
        foreach (var r in roads)
        {
            if (string.IsNullOrEmpty(r.RoadId)) r.RoadId = r.Id ?? "";
            if (string.IsNullOrEmpty(r.RoadName)) r.RoadName = r.Name ?? "";
        }

        var landmarks = JsonSerializer.Deserialize<FacilityLandmarksDataset>(
            File.ReadAllText(Path.Combine(dir, "facilityLandmarks.json")), JsonOptions)!;
        var golden = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "golden_reference.json")));
        return (roads, landmarks, golden);
    }

    [Fact]
    public void TestGpsData_186Observations_MatchesNodeJsGoldenOutputWithinTolerance()
    {
        var (roads, _, golden) = LoadFixtures();
        var steps = golden.RootElement.GetProperty("testGpsDataSteps");
        Assert.Equal(186, steps.GetArrayLength());

        VerifyGoldenDatasetSteps(roads, steps);
    }

    [Fact]
    public void BackupGpsData_32MultiVehicleObservations_MatchesNodeJsGoldenOutput()
    {
        var (roads, _, golden) = LoadFixtures();
        var steps = golden.RootElement.GetProperty("backupGpsDataSteps");
        Assert.Equal(32, steps.GetArrayLength());

        VerifyGoldenDatasetSteps(roads, steps);
    }

    private static void VerifyGoldenDatasetSteps(List<Road> roads, JsonElement goldenSteps)
    {
        var graph = new RoadNetworkGraph();
        graph.Build(roads);
        var kalmanTracker = new VehicleKalmanTracker();
        var hmm = new HmmMapMatcher();
        var viterbis = new Dictionary<string, ViterbiMatcher>();
        var lastConfirmedMap = new Dictionary<string, SnappedPosition>();

        for (int idx = 0; idx < goldenSteps.GetArrayLength(); idx++)
        {
            var step = goldenSteps[idx];
            var input = step.GetProperty("input");
            string vehicleId = input.GetProperty("vehicleId").GetString()!;
            double lat = input.GetProperty("latitude").GetDouble();
            double lon = input.GetProperty("longitude").GetDouble();
            long ts = DateTimeOffset.Parse(input.GetProperty("timestamp").GetString()!).ToUnixTimeMilliseconds();
            double? accuracy = input.TryGetProperty("accuracy", out var accProp) && accProp.ValueKind == JsonValueKind.Number
                ? accProp.GetDouble()
                : null;

            var filtered = kalmanTracker.Update(vehicleId, lat, lon, ts, accuracy);
            lastConfirmedMap.TryGetValue(vehicleId, out var lastConfirmed);

            var candidates = RoadCandidateGenerator.GenerateRoadCandidates(
                filtered, graph, topK: 6, previousCandidate: lastConfirmed);

            if (!viterbis.TryGetValue(vehicleId, out var viterbi))
            {
                viterbi = new ViterbiMatcher(hmm);
                viterbis[vehicleId] = viterbi;
            }
            var bestCandidate = viterbi.ProcessStep(filtered, candidates, graph);
            var snapped = RoadSnapper.SnapToRoad(filtered, bestCandidate, graph, lastConfirmed);

            var roadPath = new List<double[]>();
            if (snapped.IsSnapped)
            {
                roadPath = lastConfirmed is not null && lastConfirmed.IsSnapped
                    ? graph.GetInterpolatedRoadPath(lastConfirmed, snapped)
                    : [[snapped.Latitude, snapped.Longitude]];
                lastConfirmedMap[vehicleId] = snapped;
            }

            // Compare Kalman state
            var gKalman = step.GetProperty("kalman");
            Assert.True(Math.Abs(filtered.X - gKalman.GetProperty("x").GetDouble()) < 1e-6, $"Step {idx} Kalman X mismatch");
            Assert.True(Math.Abs(filtered.Y - gKalman.GetProperty("y").GetDouble()) < 1e-6, $"Step {idx} Kalman Y mismatch");
            Assert.True(Math.Abs(filtered.Vx - gKalman.GetProperty("vx").GetDouble()) < 1e-6, $"Step {idx} Kalman Vx mismatch");
            Assert.True(Math.Abs(filtered.Vy - gKalman.GetProperty("vy").GetDouble()) < 1e-6, $"Step {idx} Kalman Vy mismatch");
            Assert.Equal(gKalman.GetProperty("accepted").GetBoolean(), filtered.Accepted);
            Assert.Equal(gKalman.GetProperty("status").GetString(), filtered.Status.ToString());
            Assert.True(Math.Abs(filtered.PositionUncertainty - gKalman.GetProperty("positionUncertainty").GetDouble()) < 1e-6);

            // Compare candidates
            var gCands = step.GetProperty("candidates");
            Assert.Equal(gCands.GetArrayLength(), candidates.Count);
            for (int c = 0; c < candidates.Count; c++)
            {
                Assert.Equal(gCands[c].GetProperty("segmentId").GetString(), candidates[c].SegmentId);
                Assert.True(Math.Abs(candidates[c].DistanceMeters - gCands[c].GetProperty("distanceMeters").GetDouble()) < 1e-6);
            }

            // Compare Viterbi selection
            var gSelected = step.GetProperty("selectedCandidate");
            if (gSelected.ValueKind != JsonValueKind.Null)
            {
                Assert.NotNull(bestCandidate);
                Assert.Equal(gSelected.GetProperty("segmentId").GetString(), bestCandidate!.SegmentId);
                Assert.Equal(gSelected.GetProperty("roadId").GetString(), bestCandidate.RoadId);
                Assert.True(Math.Abs(bestCandidate.EmissionLogProb - gSelected.GetProperty("emissionLogProb").GetDouble()) < 1e-6);
                Assert.True(Math.Abs(bestCandidate.ViterbiScore - gSelected.GetProperty("viterbiScore").GetDouble()) < 1e-6);
            }

            // Compare Snapped Output
            var gSnapped = step.GetProperty("snapped");
            Assert.Equal(gSnapped.GetProperty("roadId").GetString(), snapped.RoadId);
            Assert.Equal(gSnapped.GetProperty("segmentId").GetString(), snapped.SegmentId);
            Assert.Equal(gSnapped.GetProperty("trackingStatus").GetString(), snapped.TrackingStatus.ToString());
            Assert.Equal(gSnapped.GetProperty("isSnapped").GetBoolean(), snapped.IsSnapped);
            Assert.True(Math.Abs(snapped.Latitude - gSnapped.GetProperty("latitude").GetDouble()) < 1e-7);
            Assert.True(Math.Abs(snapped.Longitude - gSnapped.GetProperty("longitude").GetDouble()) < 1e-7);
            Assert.Equal(gSnapped.GetProperty("speed").GetDouble(), snapped.Speed, 2);
            Assert.Equal(gSnapped.GetProperty("confidenceScore").GetDouble(), snapped.ConfidenceScore, 2);

            if (gSnapped.TryGetProperty("heading", out var gHeading) && gHeading.ValueKind == JsonValueKind.Number)
            {
                Assert.NotNull(snapped.Heading);
                Assert.Equal(gHeading.GetDouble(), snapped.Heading!.Value, 1);
            }

            // Compare Interpolated Road Path
            var gRoadPath = gSnapped.GetProperty("roadPath");
            Assert.Equal(gRoadPath.GetArrayLength(), roadPath.Count);
            for (int p = 0; p < roadPath.Count; p++)
            {
                Assert.True(Math.Abs(roadPath[p][0] - gRoadPath[p][0].GetDouble()) < 1e-7);
                Assert.True(Math.Abs(roadPath[p][1] - gRoadPath[p][1].GetDouble()) < 1e-7);
            }
        }
    }

    [Fact]
    public void SyntheticScenarios_OutlierRejectionAndGpsOutage_MatchNodeJsGoldenOutput()
    {
        var (roads, _, golden) = LoadFixtures();
        var graph = new RoadNetworkGraph();
        graph.Build(roads);
        var kalmanTracker = new VehicleKalmanTracker();
        var hmm = new HmmMapMatcher();
        var viterbi = new ViterbiMatcher(hmm);
        SnappedPosition? lastConfirmed = null;

        var syn = golden.RootElement.GetProperty("syntheticScenarios");
        var gSteps = syn.GetProperty("steps");
        for (int i = 0; i < gSteps.GetArrayLength(); i++)
        {
            var item = gSteps[i];
            var input = item.GetProperty("input");
            long ts = DateTimeOffset.Parse(input.GetProperty("timestamp").GetString()!).ToUnixTimeMilliseconds();
            var filtered = kalmanTracker.Update(
                input.GetProperty("vehicleId").GetString()!,
                input.GetProperty("latitude").GetDouble(),
                input.GetProperty("longitude").GetDouble(),
                ts,
                input.GetProperty("accuracy").GetDouble());
            var cands = RoadCandidateGenerator.GenerateRoadCandidates(filtered, graph, topK: 6, previousCandidate: lastConfirmed);
            var best = viterbi.ProcessStep(filtered, cands, graph);
            var snapped = RoadSnapper.SnapToRoad(filtered, best, graph, lastConfirmed);
            if (snapped.IsSnapped) lastConfirmed = snapped;

            Assert.Equal(item.GetProperty("accepted").GetBoolean(), filtered.Accepted);
            Assert.True(Math.Abs(filtered.MahalanobisDistance - item.GetProperty("mahalanobis").GetDouble()) < 1e-6);
            Assert.Equal(item.GetProperty("snapped").GetProperty("roadId").GetString(), snapped.RoadId);
            Assert.True(Math.Abs(snapped.Latitude - item.GetProperty("snapped").GetProperty("latitude").GetDouble()) < 1e-7);
            Assert.True(Math.Abs(snapped.Longitude - item.GetProperty("snapped").GetProperty("longitude").GetDouble()) < 1e-7);
        }

        var gOutage = syn.GetProperty("outage");
        for (int i = 0; i < gOutage.GetArrayLength(); i++)
        {
            var gItem = gOutage[i];
            var pred = kalmanTracker.HandleMissing("MH_SYN", 2.0)!;
            var cands = RoadCandidateGenerator.GenerateRoadCandidates(pred, graph, topK: 6, previousCandidate: lastConfirmed);
            var best = viterbi.ProcessStep(pred, cands, graph);
            var snapped = RoadSnapper.SnapToRoad(pred, best, graph, lastConfirmed);

            Assert.Equal(gItem.GetProperty("status").GetString(), snapped.TrackingStatus.ToString());
            Assert.Equal(gItem.GetProperty("consecutiveMissed").GetInt32(), pred.ConsecutiveMissed);
            Assert.True(Math.Abs(pred.PositionUncertainty - gItem.GetProperty("positionUncertainty").GetDouble()) < 1e-6);
            Assert.Equal(gItem.GetProperty("snapped").GetProperty("roadId").GetString(), snapped.RoadId);
        }
    }

    [Fact]
    public void ServerRoutePlanner_MatchesNodeJsGoldenRoutesExactly()
    {
        var (roads, landmarks, golden) = LoadFixtures();
        var planner = new RoutePlanner(roads);
        var origin = landmarks.Landmarks.First(l => l.Name == "YOU ARE HERE");
        var gRoutes = golden.RootElement.GetProperty("serverRoutes");

        foreach (var target in new[] { "PT YD", "TOOLS", "BHL", "SCRAP YD", "AMT", "AFM" })
        {
            var dest = landmarks.Landmarks.First(l => l.Name == target);
            var result = planner.PlanRoute(origin.Coordinates, dest.Coordinates, "YOU ARE HERE", target);
            var gRoute = gRoutes.GetProperty(target);

            Assert.Null(result.Error);
            Assert.True(Math.Abs(result.DistanceMeters - gRoute.GetProperty("distanceMeters").GetDouble()) < 0.05);
            Assert.Equal(gRoute.GetProperty("segmentCount").GetInt32(), result.SegmentCount);
            Assert.Equal(gRoute.GetProperty("pathCoordinates").GetArrayLength(), result.PathCoordinates.Count);
        }
    }
}
