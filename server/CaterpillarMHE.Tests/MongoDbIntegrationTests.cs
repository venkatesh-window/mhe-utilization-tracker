using System.Diagnostics;
using System.Net.Sockets;
using CaterpillarMHE.Domain.Entities;
using CaterpillarMHE.Domain.Enums;
using CaterpillarMHE.Infrastructure.Configuration;
using CaterpillarMHE.Infrastructure.Persistence;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;
using Xunit;

namespace CaterpillarMHE.Tests;

public sealed class MongoDbIntegrationTests
{
    private const string CachedMongodPath = @"C:\Users\gsven\.cache\mongodb-binaries\mongod-x64-win32-8.2.6.exe";

    private static int GetFreeTcpPort()
    {
        var listener = new TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        int port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    [Fact]
    public async Task LiveMongoDb_CrudIndexesAndMongooseDocumentCompatibility_WorkEndToEnd()
    {
        Assert.True(File.Exists(CachedMongodPath), $"Expected cached mongod binary at {CachedMongodPath}");

        int port = GetFreeTcpPort();
        string dbPath = Path.Combine(Path.GetTempPath(), $"cat-mhe-mongo-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dbPath);

        string logPath = Path.Combine(dbPath, "mongod.log");

        using var mongod = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = CachedMongodPath,
                Arguments = $"--dbpath \"{dbPath}\" --logpath \"{logPath}\" --port {port} --bind_ip 127.0.0.1 --noauth",
                UseShellExecute = false,
                CreateNoWindow = true
            }
        };

        try
        {
            mongod.Start();
            string connStr = $"mongodb://127.0.0.1:{port}/caterpillar-tracker-test";

            var settings = Options.Create(new MongoDbSettings
            {
                ConnectionString = connStr,
                DatabaseName = "caterpillar-tracker-test",
                ServerSelectionTimeoutMs = 1000,
                UseInMemoryFallbackWhenOffline = false
            });

            var context = new MongoDbContext(settings, NullLogger<MongoDbContext>.Instance);

            // Wait briefly for mongod socket readiness
            Exception? lastEx = null;
            for (int attempt = 0; attempt < 20; attempt++)
            {
                if (mongod.HasExited)
                {
                    string logText = File.Exists(logPath) ? File.ReadAllText(logPath) : "";
                    throw new InvalidOperationException($"mongod exited prematurely with code {mongod.ExitCode}: {logText}");
                }
                try
                {
                    await context.InitializeAsync();
                    lastEx = null;
                    break;
                }
                catch (Exception ex)
                {
                    lastEx = ex;
                    await Task.Delay(250);
                }
            }
            Assert.Null(lastEx);
            Assert.True(context.IsLiveMongoConnected);

            var roadRepo = new MongoRoadRepository(context);
            var gpsRepo = new MongoGpsObservationRepository(context);
            var stateRepo = new MongoVehicleStateRepository(context);
            var histRepo = new MongoTrackingHistoryRepository(context);
            var fetchLogRepo = new MongoGpsApiFetchLogRepository(context);

            // 1. Simulate existing Mongoose-created documents (with ObjectId, __v, lowercase enum strings)
            var rawClient = new MongoClient(connStr);
            var rawDb = rawClient.GetDatabase("caterpillar-tracker-test");

            await rawDb.GetCollection<BsonDocument>("roads").InsertOneAsync(new BsonDocument
            {
                { "_id", ObjectId.GenerateNewId() },
                { "roadId", "R_MONGOOSE" },
                { "roadName", "Legacy Mongoose Road" },
                { "points", new BsonArray { new BsonArray { 13.095, 79.903 }, new BsonArray { 13.095, 79.905 } } },
                { "directionality", "oneway" },
                { "connectedRoads", new BsonArray { "R01" } },
                { "createdAt", DateTime.UtcNow },
                { "updatedAt", DateTime.UtcNow },
                { "__v", 0 }
            });

            await rawDb.GetCollection<BsonDocument>("vehiclestates").InsertOneAsync(new BsonDocument
            {
                { "_id", ObjectId.GenerateNewId() },
                { "vehicleId", "MH_LEGACY" },
                { "latitude", 13.095 },
                { "longitude", 79.904 },
                { "rawLatitude", 13.09501 },
                { "rawLongitude", 79.90401 },
                { "roadId", "R_MONGOOSE" },
                { "roadName", "Legacy Mongoose Road" },
                { "heading", 90.0 },
                { "speed", 3.5 },
                { "trackingStatus", "LIVE" },
                { "confidenceScore", 0.95 },
                { "isSnapped", true },
                { "timestamp", DateTime.UtcNow },
                { "createdAt", DateTime.UtcNow },
                { "updatedAt", DateTime.UtcNow },
                { "__v", 0 }
            });

            // 2. Read existing Mongoose documents via .NET repositories
            var legacyRoad = await roadRepo.GetByRoadIdAsync("R_MONGOOSE");
            Assert.NotNull(legacyRoad);
            Assert.False(string.IsNullOrEmpty(legacyRoad!.ObjectId));
            Assert.Equal(RoadDirectionality.Oneway, legacyRoad.Directionality);
            Assert.Equal("Legacy Mongoose Road", legacyRoad.RoadName);

            var legacyVehicle = await stateRepo.GetByVehicleIdAsync("MH_LEGACY");
            Assert.NotNull(legacyVehicle);
            Assert.Equal(TrackingStatus.LIVE, legacyVehicle!.TrackingStatus);
            Assert.Equal("R_MONGOOSE", legacyVehicle.RoadId);

            // 3. Create, Update, Delete Road via .NET
            var created = await roadRepo.CreateAsync(new Road
            {
                RoadId = "R_DOTNET",
                RoadName = "DotNet Road",
                Points = [[13.096, 79.903], [13.096, 79.905]],
                Directionality = RoadDirectionality.Bidirectional,
                ConnectedRoads = ["R_MONGOOSE"]
            });
            Assert.False(string.IsNullOrEmpty(created.ObjectId));

            var updated = await roadRepo.UpdateByRoadIdAsync("R_DOTNET", new Road
            {
                RoadId = "R_DOTNET",
                RoadName = "DotNet Road Renamed",
                Points = [[13.096, 79.903], [13.096, 79.906]],
                Directionality = RoadDirectionality.Oneway,
                ConnectedRoads = ["R_MONGOOSE"]
            });
            Assert.Equal("DotNet Road Renamed", updated!.RoadName);
            Assert.Equal(RoadDirectionality.Oneway, updated.Directionality);

            Assert.True(await roadRepo.DeleteByRoadIdAsync("R_DOTNET"));
            Assert.Null(await roadRepo.GetByRoadIdAsync("R_DOTNET"));

            // 4. Create & retrieve GPS observation and Tracking History
            var obsTime = DateTime.UtcNow;
            await gpsRepo.CreateAsync(new GpsObservation
            {
                VehicleId = "MH001",
                Latitude = 13.09375,
                Longitude = 79.90755,
                Timestamp = obsTime,
                Speed = 4.2,
                Heading = 270.0,
                Accuracy = 3.1
            });

            await histRepo.CreateAsync(new TrackingHistory
            {
                VehicleId = "MH001",
                Latitude = 13.09375,
                Longitude = 79.90755,
                RoadId = "R01",
                RoadName = "Perimeter Road",
                Heading = 270.0,
                Speed = 4.2,
                TrackingStatus = TrackingStatus.LIVE,
                ConfidenceScore = 0.92,
                IsSnapped = true,
                Timestamp = obsTime
            });

            var obsList = await gpsRepo.GetByVehicleIdAsync("MH001");
            Assert.Single(obsList);

            await gpsRepo.CreateAsync(new GpsObservation
            {
                VehicleId = "MH001",
                Latitude = 13.09375,
                Longitude = 79.90755,
                Timestamp = obsTime,
                Source = "skynav_api",
                FetchId = "fetch_1",
                FetchedAt = DateTime.UtcNow,
                IsDuplicate = true
            });

            Assert.Equal(2, await gpsRepo.CountByVehicleIdAsync("MH001"));
            var distinctObs = await gpsRepo.GetByVehicleIdAsync("MH001", excludeDuplicates: true);
            Assert.Single(distinctObs);

            var obsStats = await gpsRepo.GetVehicleStatsAsync();
            var mhStats = Assert.Single(obsStats, s => s.VehicleId == "MH001");
            Assert.Equal(2, mhStats.TotalCount);
            Assert.Equal(1, mhStats.DistinctCount);

            var histList = await histRepo.GetByVehicleIdAsync("MH001");
            Assert.Single(histList);
            Assert.Equal(TrackingStatus.LIVE, histList[0].TrackingStatus);

            var histStats = await histRepo.GetVehicleStatsAsync();
            Assert.Single(histStats, s => s.VehicleId == "MH001" && s.Count == 1);

            await fetchLogRepo.CreateAsync(new GpsApiFetchLog
            {
                FetchId = "fetch_1",
                Source = "skynav_api",
                TargetHost = "cat.skynavgps.com",
                HttpStatusCode = 200,
                Success = true,
                FetchedCount = 1,
                IngestedCount = 1,
                VehicleIds = ["MH001"],
                Items =
                [
                    new GpsApiFetchedItem
                    {
                        VehicleId = "MH001",
                        Latitude = 13.09375,
                        Longitude = 79.90755,
                        Timestamp = obsTime.ToString("O"),
                        Status = "ingested"
                    }
                ],
                FetchedAt = DateTime.UtcNow
            });

            var recentLogs = await fetchLogRepo.GetRecentAsync("MH001", limit: 10);
            Assert.Single(recentLogs);
            Assert.Equal("fetch_1", recentLogs[0].FetchId);
            Assert.Single(recentLogs[0].Items);
        }
        finally
        {
            if (!mongod.HasExited)
            {
                mongod.Kill(entireProcessTree: true);
                mongod.WaitForExit(3000);
            }
            try { Directory.Delete(dbPath, recursive: true); } catch { /* best-effort cleanup */ }
        }
    }
}
