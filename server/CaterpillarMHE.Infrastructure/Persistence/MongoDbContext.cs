using System.Net.Sockets;
using CaterpillarMHE.Domain.Entities;
using CaterpillarMHE.Infrastructure.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;

namespace CaterpillarMHE.Infrastructure.Persistence;

public sealed class MongoDbContext
{
    private readonly MongoDbSettings _settings;
    private readonly ILogger<MongoDbContext> _logger;
    private IMongoDatabase? _database;

    public bool IsLiveMongoConnected { get; private set; }
    public InMemoryStore FallbackStore { get; } = new();

    public MongoDbContext(IOptions<MongoDbSettings> options, ILogger<MongoDbContext> logger)
    {
        MongoDbMappings.Register();
        _settings = options.Value;
        _logger = logger;
    }

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        string connStr = string.IsNullOrWhiteSpace(_settings.ConnectionString)
            ? "mongodb://127.0.0.1:27017/caterpillar-tracker"
            : _settings.ConnectionString;

        string safeTarget = "mongodb";
        try
        {
            var mongoUrl = new MongoUrl(connStr);
            string targetHost = mongoUrl.Server?.Host
                ?? mongoUrl.Servers?.FirstOrDefault()?.Host
                ?? "cluster";
            string targetDb = !string.IsNullOrWhiteSpace(mongoUrl.DatabaseName)
                ? mongoUrl.DatabaseName
                : _settings.DatabaseName;
            safeTarget = $"{targetHost}/{targetDb}";

            _logger.LogInformation("Attempting connection to MongoDB ({SafeTarget})...", safeTarget);
            bool isRemoteSrv = connStr.StartsWith("mongodb+srv://", StringComparison.OrdinalIgnoreCase);

            IMongoDatabase db;
            if (isRemoteSrv && Socket.OSSupportsIPv6)
            {
                try
                {
                    db = await ConnectAndPingAsync(mongoUrl, targetDb, useIpv6: true, timeoutMs: Math.Max(_settings.ServerSelectionTimeoutMs, 6000), ct);
                }
                catch (Exception ipv6Ex)
                {
                    _logger.LogDebug("IPv6 MongoDB Atlas attempt failed ({Message}); retrying with IPv4...", ipv6Ex.Message);
                    db = await ConnectAndPingAsync(mongoUrl, targetDb, useIpv6: false, timeoutMs: Math.Max(_settings.ServerSelectionTimeoutMs, 8000), ct);
                }
            }
            else
            {
                int timeoutMs = isRemoteSrv
                    ? Math.Max(_settings.ServerSelectionTimeoutMs, 10000)
                    : _settings.ServerSelectionTimeoutMs;
                db = await ConnectAndPingAsync(mongoUrl, targetDb, useIpv6: mongoUrl.IPv6, timeoutMs: timeoutMs, ct);
            }

            _database = db;
            IsLiveMongoConnected = true;
            await EnsureIndexesAsync(db, ct);
            _logger.LogInformation("Successfully connected to live MongoDB database '{DatabaseName}'", targetDb);
        }
        catch (Exception ex) when (_settings.UseInMemoryFallbackWhenOffline)
        {
            _logger.LogWarning("MongoDB not detected at {SafeTarget}: {Message}", safeTarget, ex.Message);
            _logger.LogInformation("Switching to zero-latency In-Memory Database store for standalone execution");
            _database = null;
            IsLiveMongoConnected = false;
        }
    }

    private static async Task<IMongoDatabase> ConnectAndPingAsync(
        MongoUrl mongoUrl,
        string targetDb,
        bool useIpv6,
        int timeoutMs,
        CancellationToken ct)
    {
        var clientSettings = MongoClientSettings.FromUrl(mongoUrl);
        clientSettings.IPv6 = useIpv6;
        clientSettings.ServerSelectionTimeout = TimeSpan.FromMilliseconds(timeoutMs);
        clientSettings.ConnectTimeout = TimeSpan.FromMilliseconds(timeoutMs);

        var client = new MongoClient(clientSettings);
        var db = client.GetDatabase(targetDb);
        await db.RunCommandAsync<BsonDocument>(new BsonDocument("ping", 1), cancellationToken: ct);
        return db;
    }

    private static async Task EnsureIndexesAsync(IMongoDatabase db, CancellationToken ct)
    {
        var roads = db.GetCollection<Road>("roads");
        await roads.Indexes.CreateOneAsync(
            new CreateIndexModel<Road>(
                Builders<Road>.IndexKeys.Ascending(r => r.RoadId),
                new CreateIndexOptions { Unique = true }),
            cancellationToken: ct);

        var gps = db.GetCollection<GpsObservation>("gpsobservations");
        await gps.Indexes.CreateManyAsync(
            [
                new CreateIndexModel<GpsObservation>(Builders<GpsObservation>.IndexKeys.Ascending(g => g.VehicleId)),
                new CreateIndexModel<GpsObservation>(Builders<GpsObservation>.IndexKeys.Ascending(g => g.Timestamp)),
                new CreateIndexModel<GpsObservation>(
                    Builders<GpsObservation>.IndexKeys
                        .Ascending(g => g.VehicleId)
                        .Ascending(g => g.IsDuplicate)
                        .Descending(g => g.Timestamp))
            ],
            cancellationToken: ct);

        var states = db.GetCollection<VehicleState>("vehiclestates");
        await states.Indexes.CreateOneAsync(
            new CreateIndexModel<VehicleState>(
                Builders<VehicleState>.IndexKeys.Ascending(v => v.VehicleId),
                new CreateIndexOptions { Unique = true }),
            cancellationToken: ct);

        var history = db.GetCollection<TrackingHistory>("trackinghistories");
        await history.Indexes.CreateManyAsync(
            [
                new CreateIndexModel<TrackingHistory>(Builders<TrackingHistory>.IndexKeys.Ascending(h => h.VehicleId)),
                new CreateIndexModel<TrackingHistory>(Builders<TrackingHistory>.IndexKeys.Ascending(h => h.Timestamp)),
                new CreateIndexModel<TrackingHistory>(
                    Builders<TrackingHistory>.IndexKeys.Ascending(h => h.VehicleId).Ascending(h => h.Timestamp))
            ],
            cancellationToken: ct);

        var fetchLogs = db.GetCollection<GpsApiFetchLog>("gpsapifetchlogs");
        await fetchLogs.Indexes.CreateManyAsync(
            [
                new CreateIndexModel<GpsApiFetchLog>(Builders<GpsApiFetchLog>.IndexKeys.Descending(f => f.FetchedAt)),
                new CreateIndexModel<GpsApiFetchLog>(Builders<GpsApiFetchLog>.IndexKeys.Ascending(f => f.VehicleIds))
            ],
            cancellationToken: ct);
    }

    public IMongoCollection<Road>? Roads => _database?.GetCollection<Road>("roads");
    public IMongoCollection<GpsObservation>? GpsObservations => _database?.GetCollection<GpsObservation>("gpsobservations");
    public IMongoCollection<VehicleState>? VehicleStates => _database?.GetCollection<VehicleState>("vehiclestates");
    public IMongoCollection<TrackingHistory>? TrackingHistories => _database?.GetCollection<TrackingHistory>("trackinghistories");
    public IMongoCollection<GpsApiFetchLog>? GpsApiFetchLogs => _database?.GetCollection<GpsApiFetchLog>("gpsapifetchlogs");
}

public sealed class InMemoryStore
{
    public object SyncRoot { get; } = new();
    public List<Road> Roads { get; } = [];
    public List<GpsObservation> GpsObservations { get; } = [];
    public List<VehicleState> VehicleStates { get; } = [];
    public List<TrackingHistory> TrackingHistories { get; } = [];
    public List<GpsApiFetchLog> GpsApiFetchLogs { get; } = [];
}
