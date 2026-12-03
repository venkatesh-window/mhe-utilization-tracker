using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CaterpillarMHE.Application.Algorithms;
using CaterpillarMHE.Application.DTOs;
using CaterpillarMHE.Application.Interfaces;
using CaterpillarMHE.Domain.Enums;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace CaterpillarMHE.Tests;

public sealed class ApiAndSignalRIntegrationTests : IClassFixture<ApiAndSignalRIntegrationTests.TestApiFactory>
{
    public sealed class FakeSkyNavGpsClient : ISkyNavGpsClient
    {
        public string PayloadJson { get; set; } = """
            [
              {
                "vehicleId": "MH001",
                "latitude": 13.09375,
                "longitude": 79.90755,
                "speed": 14.4,
                "heading": 270.0,
                "accuracy": 3.0,
                "timestamp": "2026-11-27T04:00:00.000Z"
              }
            ]
            """;

        public SkyNavClientConfigSummary GetConfigSummary() =>
            new(true, "demo.skynavgps.com", 3, null);

        public Task<SkyNavFetchResult> FetchLiveObservationsAsync(CancellationToken ct = default) =>
            Task.FromResult(SkyNavPayloadMapper.ParsePayload(PayloadJson));

        public SkyNavFetchResult ParseExternalPayload(string rawJson) =>
            SkyNavPayloadMapper.ParsePayload(rawJson);
    }

    public sealed class TestApiFactory : WebApplicationFactory<Program>
    {
        public FakeSkyNavGpsClient FakeSkyNavClient { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, cfg) =>
            {
                cfg.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["MongoDbSettings:ConnectionString"] = "mongodb://127.0.0.1:29999/test-offline",
                    ["MongoDbSettings:ServerSelectionTimeoutMs"] = "150",
                    ["MongoDbSettings:UseInMemoryFallbackWhenOffline"] = "true",
                    ["SkyNav:AutoStart"] = "false",
                    ["ApiSecurity:WebhookSecret"] = "test-webhook-secret-123"
                });
            });
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<ISkyNavGpsClient>();
                services.AddSingleton<ISkyNavGpsClient>(FakeSkyNavClient);
            });
        }
    }

    private readonly TestApiFactory _factory;

    public ApiAndSignalRIntegrationTests(TestApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task HealthRoadsLiveTrackingAndSecurityHeaders_WorkEndToEnd()
    {
        using var client = _factory.CreateClient();

        var healthRes = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, healthRes.StatusCode);
        Assert.True(healthRes.Headers.TryGetValues("X-Content-Type-Options", out var nosniff) && nosniff.Contains("nosniff"));
        Assert.True(healthRes.Headers.TryGetValues("X-Frame-Options", out var xfo) && xfo.Contains("DENY"));

        var healthJson = await healthRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("ok", healthJson.GetProperty("status").GetString());
        Assert.True(healthJson.GetProperty("liveTracking").GetProperty("isConfigured").GetBoolean());
        Assert.Equal("demo.skynavgps.com", healthJson.GetProperty("liveTracking").GetProperty("targetHost").GetString());

        var roadsRes = await client.GetFromJsonAsync<List<RoadDto>>("/api/roads");
        Assert.NotNull(roadsRes);
        Assert.Equal(9, roadsRes!.Count);

        var landmarksRes = await client.GetFromJsonAsync<JsonElement>("/api/roads/landmarks");
        Assert.Equal(27, landmarksRes.GetProperty("landmarks").GetArrayLength());
        Assert.Equal(6, landmarksRes.GetProperty("gates").GetArrayLength());

        // Create, update, delete road CRUD
        var createRes = await client.PostAsJsonAsync("/api/roads", new CreateRoadRequestDto
        {
            RoadId = "R99",
            RoadName = "Test Auxiliary Spur",
            Points = [[13.0940, 79.9030], [13.0942, 79.9030]],
            Directionality = RoadDirectionality.Bidirectional,
            ConnectedRoads = []
        });
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);

        var updateRes = await client.PutAsJsonAsync("/api/roads/R99", new UpdateRoadRequestDto
        {
            RoadName = "Test Auxiliary Spur Updated"
        });
        Assert.Equal(HttpStatusCode.OK, updateRes.StatusCode);

        var deleteRes = await client.DeleteAsync("/api/roads/R99");
        Assert.Equal(HttpStatusCode.OK, deleteRes.StatusCode);

        // Live sync from mocked SkyNav api_v2
        var resetRes = await client.PostAsync("/api/live-tracking/reset", null);
        Assert.Equal(HttpStatusCode.OK, resetRes.StatusCode);

        var sync1Res = await client.PostAsync("/api/live-tracking/sync", null);
        Assert.Equal(HttpStatusCode.OK, sync1Res.StatusCode);
        var sync1 = await sync1Res.Content.ReadFromJsonAsync<LiveSyncResultDto>();
        Assert.NotNull(sync1);
        Assert.True(sync1!.Success);
        Assert.Equal(1, sync1.IngestedCount);
        Assert.Equal("MH001", sync1.Vehicles[0].VehicleId);
        Assert.Equal("R01", sync1.Vehicles[0].RoadId);

        // Second sync with identical timestamp + coords should be deduplicated
        var sync2Res = await client.PostAsync("/api/live-tracking/sync", null);
        var sync2 = await sync2Res.Content.ReadFromJsonAsync<LiveSyncResultDto>();
        Assert.NotNull(sync2);
        Assert.Equal(0, sync2!.IngestedCount);
        Assert.Equal(1, sync2.SkippedDuplicateCount);

        var vehiclesRes = await client.GetFromJsonAsync<List<VehicleUpdateDto>>("/api/live-tracking/vehicles");
        Assert.NotNull(vehiclesRes);
        Assert.Contains(vehiclesRes!, v => v.VehicleId == "MH001" && v.RoadId == "R01");

        var locRes = await client.GetFromJsonAsync<VehicleUpdateDto>("/api/live-tracking/vehicles/MH001/location");
        Assert.NotNull(locRes);
        Assert.Equal("R01", locRes!.RoadId);

        var histRes = await client.GetFromJsonAsync<VehicleHistoryResponseDto>("/api/live-tracking/vehicles/MH001/history?limit=100");
        Assert.NotNull(histRes);
        Assert.True(histRes!.Count >= 1);

        var logsRes = await client.GetFromJsonAsync<CoordinateLogsResponseDto>("/api/live-tracking/logs?vehicleId=MH001&limit=50");
        Assert.NotNull(logsRes);
        Assert.True(logsRes!.Count >= 1);
        Assert.Equal("MH001", logsRes.Logs[0].VehicleId);
        Assert.Equal("R01", logsRes.Logs[0].RoadId);

        var rawObsRes = await client.GetFromJsonAsync<JsonElement>("/api/tracking/MH001/observations?limit=50");
        Assert.Equal(2, rawObsRes.GetProperty("count").GetInt32());

        var distinctObsRes = await client.GetFromJsonAsync<JsonElement>("/api/tracking/MH001/observations?limit=50&excludeDuplicates=true");
        Assert.Equal(1, distinctObsRes.GetProperty("count").GetInt32());

        var fetchLogsAfterSync = await client.GetFromJsonAsync<ApiFetchLogsResponseDto>("/api/live-tracking/fetch-logs?limit=20");
        Assert.NotNull(fetchLogsAfterSync);
        Assert.True(fetchLogsAfterSync!.Count >= 2);
        Assert.Equal(1, fetchLogsAfterSync.Logs[0].SkippedDuplicateCount);
        Assert.Equal("duplicate", fetchLogsAfterSync.Logs[0].Items[0].Status);
        Assert.Equal(1, fetchLogsAfterSync.Logs[1].IngestedCount);
        Assert.Equal("ingested", fetchLogsAfterSync.Logs[1].Items[0].Status);

        // Webhook security checks
        var unauthWebhook = await client.PostAsync(
            "/api/live-tracking/webhook",
            new StringContent("""{"vehicleId":"MH002","latitude":13.09375,"longitude":79.90755}""", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Unauthorized, unauthWebhook.StatusCode);

        using var authReq = new HttpRequestMessage(HttpMethod.Post, "/api/live-tracking/webhook")
        {
            Content = new StringContent(
                """{"vehicleId":"MH002","latitude":13.09375,"longitude":79.90755,"speed":10.8,"timestamp":"2026-11-27T04:01:00.000Z"}""",
                Encoding.UTF8,
                "application/json")
        };
        authReq.Headers.Add("X-Webhook-Secret", "test-webhook-secret-123");
        var authWebhook = await client.SendAsync(authReq);
        Assert.Equal(HttpStatusCode.OK, authWebhook.StatusCode);
        var webhookBody = await authWebhook.Content.ReadFromJsonAsync<LiveSyncResultDto>();
        Assert.Equal(1, webhookBody!.IngestedCount);
        Assert.Equal("MH002", webhookBody.Vehicles[0].VehicleId);

        // Vehicle catalog and vehicle path endpoints
        var catalog = await client.GetFromJsonAsync<List<VehicleCatalogEntryDto>>("/api/live-tracking/vehicle-catalog");
        Assert.NotNull(catalog);
        Assert.Contains(catalog!, v => v.VehicleId == "MH001" && v.ObservationCount >= 2 && v.DistinctObservationCount == 1);
        Assert.Contains(catalog!, v => v.VehicleId == "MH002" && v.ObservationCount >= 1);

        var pathRes = await client.GetFromJsonAsync<VehiclePathResponseDto>("/api/live-tracking/vehicle-path?vehicleId=MH001&limit=100");
        Assert.NotNull(pathRes);
        Assert.Equal("MH001", pathRes!.VehicleId);
        Assert.Equal(2, pathRes.TotalLoggedObservations);
        Assert.Equal(1, pathRes.RawPointCount);
        Assert.True(pathRes.CorrectedPath.Count >= 1);
        Assert.Single(pathRes.CorrectedPoints);

        // Upstream error sync is also logged in fetch-logs
        string originalPayload = _factory.FakeSkyNavClient.PayloadJson;
        try
        {
            _factory.FakeSkyNavClient.PayloadJson = """{"status":false,"message":"Upstream unavailable"}""";
            var errSyncRes = await client.PostAsync("/api/live-tracking/sync", null);
            Assert.Equal(HttpStatusCode.OK, errSyncRes.StatusCode);

            var fetchLogsWithErr = await client.GetFromJsonAsync<ApiFetchLogsResponseDto>("/api/live-tracking/fetch-logs?limit=10");
            Assert.NotNull(fetchLogsWithErr);
            Assert.False(fetchLogsWithErr!.Logs[0].Success);
            Assert.Equal("Upstream unavailable", fetchLogsWithErr.Logs[0].Error);
        }
        finally
        {
            _factory.FakeSkyNavClient.PayloadJson = originalPayload;
        }

        var missingLoc = await client.GetAsync("/api/tracking/DOES_NOT_EXIST/location");
        Assert.Equal(HttpStatusCode.NotFound, missingLoc.StatusCode);
    }

    [Fact]
    public async Task LiveTrackingLifecycleAndSignalRHub_BroadcastsRealTimeEvents()
    {
        using var httpClient = _factory.CreateClient();

        var roadsInitTcs = new TaskCompletionSource<List<RoadDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var liveStatusTcs = new TaskCompletionSource<LiveTrackingStatusDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var vehiclesInitTcs = new TaskCompletionSource<List<VehicleUpdateDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var vehicleUpdateTcs = new TaskCompletionSource<VehicleUpdateDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var resetTcs = new TaskCompletionSource<TrackingResetEventDto>(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(_factory.Server.BaseAddress, "/hubs/tracking"), opts =>
            {
                opts.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler();
                opts.Transports = HttpTransportType.LongPolling;
            })
            .Build();

        connection.On<List<RoadDto>>("roads:init", roads => roadsInitTcs.TrySetResult(roads));
        connection.On<LiveTrackingStatusDto>("live:status", status => liveStatusTcs.TrySetResult(status));
        connection.On<List<VehicleUpdateDto>>("vehicles:init", vehicles => vehiclesInitTcs.TrySetResult(vehicles));
        connection.On<VehicleUpdateDto>("vehicle:update", update =>
        {
            if (update.VehicleId == "MH_SIGNALR")
                vehicleUpdateTcs.TrySetResult(update);
        });
        connection.On<TrackingResetEventDto>("tracking:reset", evt => resetTcs.TrySetResult(evt));

        await connection.StartAsync();

        var initRoads = await roadsInitTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(9, initRoads.Count);

        var initStatus = await liveStatusTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(initStatus.IsConfigured);
        Assert.Equal("demo.skynavgps.com", initStatus.TargetHost);

        await vehiclesInitTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var updatedInterval = await connection.InvokeAsync<LiveTrackingStatusDto>("SetPollInterval", 5);
        Assert.Equal(5, updatedInterval.PollIntervalSeconds);

        var ack = await connection.InvokeAsync<HubAckDto<VehicleUpdateDto>>("SendTrackingObservation", new ObservationRequestDto
        {
            VehicleId = "MH_SIGNALR",
            Latitude = 13.09375,
            Longitude = 79.90755,
            Speed = 4.0,
            Heading = 270.0,
            Accuracy = 3.0,
            Timestamp = "2026-11-27T04:00:00.000Z"
        });
        Assert.True(ack.Success);
        Assert.Equal("R01", ack.Data!.RoadId);

        var liveUpdate = await vehicleUpdateTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("MH_SIGNALR", liveUpdate.VehicleId);
        Assert.Equal("R01", liveUpdate.RoadId);

        await connection.InvokeAsync<LiveTrackingStatusDto>("ResetLiveTracking");
        var resetEvt = await resetTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Null(resetEvt.VehicleId);
    }

    [Fact]
    public async Task VehicleTrackingPipeline_SparseReverseNwLoopAndOffRoadPrefix_StaysStrictlyOnRoadCenterlines()
    {
        using var client = _factory.CreateClient();
        await client.PostAsync("/api/live-tracking/reset", null);

        // Live SkyNav sequence with an off-road parking prefix + sparse 25-36s reverse corner traversal
        var testPings = new[]
        {
            new ObservationRequestDto { VehicleId = "MH_NW", Latitude = 13.095057, Longitude = 79.907573, Accuracy = 3.5, Timestamp = "2026-12-01T04:20:47.000Z" }, // >100m off-road
            new ObservationRequestDto { VehicleId = "MH_NW", Latitude = 13.098911, Longitude = 79.905239, Accuracy = 3.5, Timestamp = "2026-12-01T04:44:54.000Z" },
            new ObservationRequestDto { VehicleId = "MH_NW", Latitude = 13.098874, Longitude = 79.904100, Accuracy = 3.5, Timestamp = "2026-12-01T04:45:19.000Z" },
            new ObservationRequestDto { VehicleId = "MH_NW", Latitude = 13.098887, Longitude = 79.903111, Accuracy = 3.5, Timestamp = "2026-12-01T04:45:54.000Z" },
            new ObservationRequestDto { VehicleId = "MH_NW", Latitude = 13.098846, Longitude = 79.902609, Accuracy = 3.5, Timestamp = "2026-12-01T04:46:19.000Z" },
            new ObservationRequestDto { VehicleId = "MH_NW", Latitude = 13.098277, Longitude = 79.901990, Accuracy = 3.5, Timestamp = "2026-12-01T04:46:55.000Z" },
            new ObservationRequestDto { VehicleId = "MH_NW", Latitude = 13.097631, Longitude = 79.901628, Accuracy = 3.5, Timestamp = "2026-12-01T04:47:19.000Z" },
            new ObservationRequestDto { VehicleId = "MH_NW", Latitude = 13.096210, Longitude = 79.901833, Accuracy = 3.5, Timestamp = "2026-12-01T04:47:54.000Z" },
            new ObservationRequestDto { VehicleId = "MH_NW", Latitude = 13.094919, Longitude = 79.902542, Accuracy = 3.5, Timestamp = "2026-12-01T04:48:15.000Z" }
        };

        foreach (var ping in testPings)
        {
            var resp = await client.PostAsJsonAsync("/api/tracking/observation", ping);
            Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        }

        var pathRes = await client.GetFromJsonAsync<VehiclePathResponseDto>("/api/live-tracking/vehicle-path?vehicleId=MH_NW&limit=100");
        Assert.NotNull(pathRes);
        Assert.Equal(testPings.Length, pathRes!.RawPoints.Count);

        // Off-road prefix must not enter correctedPath, and every on-road corner turn must be snapped
        Assert.DoesNotContain(pathRes.CorrectedPath, p => p[1] > 79.9074);
        Assert.False(pathRes.CorrectedPoints[0].IsSnapped);
        Assert.All(pathRes.CorrectedPoints.Skip(1), pt => Assert.True(pt.IsSnapped, $"Point at {pt.Timestamp} should be snapped"));

        // Reconstructed blue line must bend through NW corner & R09 junction rather than cutting diagonally
        Assert.Contains(pathRes.CorrectedPath, p => Math.Abs(p[0] - 13.098411) < 1e-4 && Math.Abs(p[1] - 79.902313) < 1e-4);
        Assert.Contains(pathRes.CorrectedPath, p => Math.Abs(p[0] - 13.098055) < 1e-4 && Math.Abs(p[1] - 79.901562) < 1e-4);

        // Stale out-of-order observation from 2017 at SE yard must not rewind live location or inject a backward chord
        var staleResp = await client.PostAsJsonAsync("/api/tracking/observation", new ObservationRequestDto
        {
            VehicleId = "MH_NW",
            Latitude = 13.09375,
            Longitude = 79.90755,
            Accuracy = 3.5,
            Timestamp = "2017-01-02T11:42:48.000Z"
        });
        Assert.Equal(HttpStatusCode.Created, staleResp.StatusCode);

        var locAfterStale = await client.GetFromJsonAsync<VehicleUpdateDto>("/api/live-tracking/vehicles/MH_NW/location");
        Assert.NotNull(locAfterStale);
        Assert.InRange(locAfterStale!.Latitude, 13.0948, 13.0952);
        Assert.InRange(locAfterStale.Longitude, 79.9023, 79.9027);
    }
}
