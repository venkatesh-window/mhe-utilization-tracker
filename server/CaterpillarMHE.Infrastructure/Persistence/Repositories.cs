using CaterpillarMHE.Application.DTOs;
using CaterpillarMHE.Application.Interfaces;
using CaterpillarMHE.Domain.Entities;
using MongoDB.Bson;
using MongoDB.Driver;

namespace CaterpillarMHE.Infrastructure.Persistence;

public sealed class MongoRoadRepository : IRoadRepository
{
    private readonly MongoDbContext _context;

    public MongoRoadRepository(MongoDbContext context)
    {
        _context = context;
    }

    public async Task<List<Road>> GetAllSortedAsync(CancellationToken ct = default)
    {
        if (_context.IsLiveMongoConnected && _context.Roads is not null)
        {
            return await _context.Roads
                .Find(Builders<Road>.Filter.Empty)
                .Sort(Builders<Road>.Sort.Ascending(r => r.RoadId))
                .ToListAsync(ct);
        }

        lock (_context.FallbackStore.SyncRoot)
        {
            return _context.FallbackStore.Roads
                .OrderBy(r => r.RoadId, StringComparer.Ordinal)
                .Select(CloneRoad)
                .ToList();
        }
    }

    public async Task<Road?> GetByRoadIdAsync(string roadId, CancellationToken ct = default)
    {
        if (_context.IsLiveMongoConnected && _context.Roads is not null)
        {
            return await _context.Roads
                .Find(Builders<Road>.Filter.Eq(r => r.RoadId, roadId))
                .FirstOrDefaultAsync(ct);
        }

        lock (_context.FallbackStore.SyncRoot)
        {
            var found = _context.FallbackStore.Roads.FirstOrDefault(r => r.RoadId == roadId);
            return found is null ? null : CloneRoad(found);
        }
    }

    public async Task<Road> CreateAsync(Road road, CancellationToken ct = default)
    {
        if (_context.IsLiveMongoConnected && _context.Roads is not null)
        {
            road.ObjectId ??= ObjectId.GenerateNewId().ToString();
            await _context.Roads.InsertOneAsync(road, cancellationToken: ct);
            return road;
        }

        lock (_context.FallbackStore.SyncRoot)
        {
            var copy = CloneRoad(road);
            copy.ObjectId ??= ObjectId.GenerateNewId().ToString();
            _context.FallbackStore.Roads.Add(copy);
            return CloneRoad(copy);
        }
    }

    public async Task<Road> UpsertByRoadIdAsync(Road road, CancellationToken ct = default)
    {
        if (_context.IsLiveMongoConnected && _context.Roads is not null)
        {
            var filter = Builders<Road>.Filter.Eq(r => r.RoadId, road.RoadId);
            var now = DateTime.UtcNow;
            var update = Builders<Road>.Update
                .Set(r => r.Id, road.Id ?? road.RoadId)
                .Set(r => r.RoadId, road.RoadId)
                .Set(r => r.Name, road.Name ?? road.RoadName)
                .Set(r => r.RoadName, road.RoadName)
                .Set(r => r.Points, road.Points)
                .Set(r => r.Directionality, road.Directionality)
                .Set(r => r.FlowDirection, road.FlowDirection)
                .Set(r => r.Description, road.Description)
                .Set(r => r.ConnectedRoads, road.ConnectedRoads)
                .Set(r => r.NoTruckZone, road.NoTruckZone)
                .Set(r => r.UpdatedAt, now)
                .SetOnInsert(r => r.CreatedAt, now);

            return await _context.Roads.FindOneAndUpdateAsync(
                filter,
                update,
                new FindOneAndUpdateOptions<Road> { IsUpsert = true, ReturnDocument = ReturnDocument.After },
                ct);
        }

        lock (_context.FallbackStore.SyncRoot)
        {
            var existing = _context.FallbackStore.Roads.FirstOrDefault(r => r.RoadId == road.RoadId);
            if (existing is not null)
            {
                existing.Id = road.Id ?? road.RoadId;
                existing.Name = road.Name ?? road.RoadName;
                existing.RoadName = road.RoadName;
                existing.Points = road.Points.Select(p => (double[])p.Clone()).ToList();
                existing.Directionality = road.Directionality;
                existing.FlowDirection = road.FlowDirection;
                existing.Description = road.Description;
                existing.ConnectedRoads = [.. road.ConnectedRoads];
                existing.NoTruckZone = road.NoTruckZone;
                existing.UpdatedAt = DateTime.UtcNow;
                return CloneRoad(existing);
            }

            var copy = CloneRoad(road);
            copy.ObjectId ??= ObjectId.GenerateNewId().ToString();
            _context.FallbackStore.Roads.Add(copy);
            return CloneRoad(copy);
        }
    }

    public async Task<Road?> UpdateByRoadIdAsync(string roadId, Road updated, CancellationToken ct = default)
    {
        if (_context.IsLiveMongoConnected && _context.Roads is not null)
        {
            var filter = Builders<Road>.Filter.Eq(r => r.RoadId, roadId);
            var update = Builders<Road>.Update
                .Set(r => r.Name, updated.Name ?? updated.RoadName)
                .Set(r => r.RoadName, updated.RoadName)
                .Set(r => r.Points, updated.Points)
                .Set(r => r.Directionality, updated.Directionality)
                .Set(r => r.FlowDirection, updated.FlowDirection)
                .Set(r => r.Description, updated.Description)
                .Set(r => r.ConnectedRoads, updated.ConnectedRoads)
                .Set(r => r.NoTruckZone, updated.NoTruckZone)
                .Set(r => r.UpdatedAt, DateTime.UtcNow);

            return await _context.Roads.FindOneAndUpdateAsync(
                filter,
                update,
                new FindOneAndUpdateOptions<Road> { IsUpsert = false, ReturnDocument = ReturnDocument.After },
                ct);
        }

        lock (_context.FallbackStore.SyncRoot)
        {
            var existing = _context.FallbackStore.Roads.FirstOrDefault(r => r.RoadId == roadId);
            if (existing is null) return null;

            existing.Name = updated.Name ?? updated.RoadName;
            existing.RoadName = updated.RoadName;
            existing.Points = updated.Points.Select(p => (double[])p.Clone()).ToList();
            existing.Directionality = updated.Directionality;
            existing.FlowDirection = updated.FlowDirection;
            existing.Description = updated.Description;
            existing.ConnectedRoads = [.. updated.ConnectedRoads];
            existing.NoTruckZone = updated.NoTruckZone;
            existing.UpdatedAt = DateTime.UtcNow;
            return CloneRoad(existing);
        }
    }

    public async Task<bool> DeleteByRoadIdAsync(string roadId, CancellationToken ct = default)
    {
        if (_context.IsLiveMongoConnected && _context.Roads is not null)
        {
            var result = await _context.Roads.DeleteOneAsync(Builders<Road>.Filter.Eq(r => r.RoadId, roadId), ct);
            return result.DeletedCount > 0;
        }

        lock (_context.FallbackStore.SyncRoot)
        {
            int removed = _context.FallbackStore.Roads.RemoveAll(r => r.RoadId == roadId);
            return removed > 0;
        }
    }

    public async Task DeleteAllAsync(CancellationToken ct = default)
    {
        if (_context.IsLiveMongoConnected && _context.Roads is not null)
        {
            await _context.Roads.DeleteManyAsync(Builders<Road>.Filter.Empty, ct);
            return;
        }

        lock (_context.FallbackStore.SyncRoot)
        {
            _context.FallbackStore.Roads.Clear();
        }
    }

    private static Road CloneRoad(Road r) => new()
    {
        ObjectId = r.ObjectId,
        Id = r.Id,
        RoadId = r.RoadId,
        Name = r.Name,
        RoadName = r.RoadName,
        Points = r.Points.Select(p => (double[])p.Clone()).ToList(),
        Directionality = r.Directionality,
        FlowDirection = r.FlowDirection,
        Description = r.Description,
        ConnectedRoads = [.. r.ConnectedRoads],
        NoTruckZone = r.NoTruckZone is null ? null : new NoTruckZone
        {
            StartCoords = [.. r.NoTruckZone.StartCoords],
            EndCoords = [.. r.NoTruckZone.EndCoords],
            Label = r.NoTruckZone.Label
        },
        CreatedAt = r.CreatedAt,
        UpdatedAt = r.UpdatedAt
    };
}

public sealed class MongoGpsObservationRepository : IGpsObservationRepository
{
    private readonly MongoDbContext _context;

    public MongoGpsObservationRepository(MongoDbContext context)
    {
        _context = context;
    }

    public async Task CreateAsync(GpsObservation observation, CancellationToken ct = default)
    {
        if (_context.IsLiveMongoConnected && _context.GpsObservations is not null)
        {
            observation.ObjectId ??= ObjectId.GenerateNewId().ToString();
            await _context.GpsObservations.InsertOneAsync(observation, cancellationToken: ct);
            return;
        }

        lock (_context.FallbackStore.SyncRoot)
        {
            observation.ObjectId ??= ObjectId.GenerateNewId().ToString();
            _context.FallbackStore.GpsObservations.Add(observation);
        }
    }

    public async Task<List<GpsObservation>> GetByVehicleIdAsync(
        string vehicleId,
        int limit = 1000,
        bool excludeDuplicates = false,
        CancellationToken ct = default)
    {
        if (_context.IsLiveMongoConnected && _context.GpsObservations is not null)
        {
            var filter = excludeDuplicates
                ? Builders<GpsObservation>.Filter.And(
                    Builders<GpsObservation>.Filter.Eq(o => o.VehicleId, vehicleId),
                    Builders<GpsObservation>.Filter.Ne(o => o.IsDuplicate, true))
                : Builders<GpsObservation>.Filter.Eq(o => o.VehicleId, vehicleId);

            var latestDesc = await _context.GpsObservations
                .Find(filter)
                .Sort(Builders<GpsObservation>.Sort.Descending(o => o.Timestamp))
                .Limit(limit)
                .ToListAsync(ct);
            latestDesc.Reverse();
            return latestDesc;
        }

        lock (_context.FallbackStore.SyncRoot)
        {
            return _context.FallbackStore.GpsObservations
                .Where(o => o.VehicleId == vehicleId && (!excludeDuplicates || !o.IsDuplicate))
                .OrderByDescending(o => o.Timestamp)
                .Take(limit)
                .Reverse()
                .ToList();
        }
    }

    public async Task<int> CountByVehicleIdAsync(string vehicleId, CancellationToken ct = default)
    {
        if (_context.IsLiveMongoConnected && _context.GpsObservations is not null)
        {
            long count = await _context.GpsObservations.CountDocumentsAsync(
                Builders<GpsObservation>.Filter.Eq(o => o.VehicleId, vehicleId),
                cancellationToken: ct);
            return (int)Math.Min(count, int.MaxValue);
        }

        lock (_context.FallbackStore.SyncRoot)
        {
            return _context.FallbackStore.GpsObservations.Count(o => o.VehicleId == vehicleId);
        }
    }

    public async Task<List<VehicleObservationStats>> GetVehicleStatsAsync(CancellationToken ct = default)
    {
        if (_context.IsLiveMongoConnected && _context.GpsObservations is not null)
        {
            var pipeline = new[]
            {
                new BsonDocument("$sort", new BsonDocument("timestamp", -1)),
                new BsonDocument("$group", new BsonDocument
                {
                    { "_id", "$vehicleId" },
                    { "totalCount", new BsonDocument("$sum", 1) },
                    {
                        "distinctCount",
                        new BsonDocument("$sum", new BsonDocument("$cond", new BsonArray
                        {
                            new BsonDocument("$eq", new BsonArray { "$isDuplicate", true }),
                            0,
                            1
                        }))
                    },
                    { "latestTimestamp", new BsonDocument("$first", "$timestamp") },
                    { "latestLatitude", new BsonDocument("$first", "$latitude") },
                    { "latestLongitude", new BsonDocument("$first", "$longitude") }
                }),
                new BsonDocument("$sort", new BsonDocument("_id", 1))
            };

            var docs = await _context.GpsObservations
                .Aggregate<BsonDocument>(pipeline)
                .ToListAsync(ct);

            var result = new List<VehicleObservationStats>(docs.Count);
            foreach (var doc in docs)
            {
                if (!doc.TryGetValue("_id", out var idVal) || idVal.IsBsonNull) continue;
                string vid = idVal.AsString;
                int total = doc.TryGetValue("totalCount", out var tc) ? tc.ToInt32() : 0;
                int distinct = doc.TryGetValue("distinctCount", out var dc) ? dc.ToInt32() : total;
                DateTime? latestTs = doc.TryGetValue("latestTimestamp", out var tsVal) && tsVal.IsValidDateTime
                    ? tsVal.ToUniversalTime()
                    : null;
                double? latestLat = doc.TryGetValue("latestLatitude", out var latVal) && latVal.IsNumeric
                    ? latVal.ToDouble()
                    : null;
                double? latestLon = doc.TryGetValue("latestLongitude", out var lonVal) && lonVal.IsNumeric
                    ? lonVal.ToDouble()
                    : null;

                result.Add(new VehicleObservationStats(vid, total, distinct, latestTs, latestLat, latestLon));
            }
            return result;
        }

        lock (_context.FallbackStore.SyncRoot)
        {
            return _context.FallbackStore.GpsObservations
                .GroupBy(o => o.VehicleId, StringComparer.Ordinal)
                .OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g =>
                {
                    var latest = g.OrderByDescending(x => x.Timestamp).First();
                    return new VehicleObservationStats(
                        g.Key,
                        g.Count(),
                        g.Count(x => !x.IsDuplicate),
                        latest.Timestamp,
                        latest.Latitude,
                        latest.Longitude);
                })
                .ToList();
        }
    }

    public async Task DeleteByVehicleIdAsync(string? vehicleId, CancellationToken ct = default)
    {
        if (_context.IsLiveMongoConnected && _context.GpsObservations is not null)
        {
            var filter = string.IsNullOrWhiteSpace(vehicleId)
                ? Builders<GpsObservation>.Filter.Empty
                : Builders<GpsObservation>.Filter.Eq(o => o.VehicleId, vehicleId);
            await _context.GpsObservations.DeleteManyAsync(filter, ct);
            return;
        }

        lock (_context.FallbackStore.SyncRoot)
        {
            if (string.IsNullOrWhiteSpace(vehicleId))
                _context.FallbackStore.GpsObservations.Clear();
            else
                _context.FallbackStore.GpsObservations.RemoveAll(o => o.VehicleId == vehicleId);
        }
    }
}

public sealed class MongoVehicleStateRepository : IVehicleStateRepository
{
    private readonly MongoDbContext _context;

    public MongoVehicleStateRepository(MongoDbContext context)
    {
        _context = context;
    }

    public async Task<VehicleState?> GetByVehicleIdAsync(string vehicleId, CancellationToken ct = default)
    {
        if (_context.IsLiveMongoConnected && _context.VehicleStates is not null)
        {
            return await _context.VehicleStates
                .Find(Builders<VehicleState>.Filter.Eq(v => v.VehicleId, vehicleId))
                .FirstOrDefaultAsync(ct);
        }

        lock (_context.FallbackStore.SyncRoot)
        {
            return _context.FallbackStore.VehicleStates.FirstOrDefault(v => v.VehicleId == vehicleId);
        }
    }

    public async Task<List<VehicleState>> GetAllAsync(CancellationToken ct = default)
    {
        if (_context.IsLiveMongoConnected && _context.VehicleStates is not null)
        {
            return await _context.VehicleStates
                .Find(Builders<VehicleState>.Filter.Empty)
                .Sort(Builders<VehicleState>.Sort.Ascending(v => v.VehicleId))
                .ToListAsync(ct);
        }

        lock (_context.FallbackStore.SyncRoot)
        {
            return _context.FallbackStore.VehicleStates
                .OrderBy(v => v.VehicleId, StringComparer.Ordinal)
                .ToList();
        }
    }

    public async Task<VehicleState> UpsertAsync(VehicleState state, CancellationToken ct = default)
    {
        if (_context.IsLiveMongoConnected && _context.VehicleStates is not null)
        {
            var filter = Builders<VehicleState>.Filter.Eq(v => v.VehicleId, state.VehicleId);
            var now = DateTime.UtcNow;
            var update = Builders<VehicleState>.Update
                .Set(v => v.VehicleId, state.VehicleId)
                .Set(v => v.Latitude, state.Latitude)
                .Set(v => v.Longitude, state.Longitude)
                .Set(v => v.RawLatitude, state.RawLatitude)
                .Set(v => v.RawLongitude, state.RawLongitude)
                .Set(v => v.RoadId, state.RoadId)
                .Set(v => v.RoadName, state.RoadName)
                .Set(v => v.Heading, state.Heading)
                .Set(v => v.Speed, state.Speed)
                .Set(v => v.TrackingStatus, state.TrackingStatus)
                .Set(v => v.ConfidenceScore, state.ConfidenceScore)
                .Set(v => v.IsSnapped, state.IsSnapped)
                .Set(v => v.Timestamp, state.Timestamp)
                .Set(v => v.UpdatedAt, now)
                .SetOnInsert(v => v.CreatedAt, now);

            return await _context.VehicleStates.FindOneAndUpdateAsync(
                filter,
                update,
                new FindOneAndUpdateOptions<VehicleState> { IsUpsert = true, ReturnDocument = ReturnDocument.After },
                ct);
        }

        lock (_context.FallbackStore.SyncRoot)
        {
            _context.FallbackStore.VehicleStates.RemoveAll(v => v.VehicleId == state.VehicleId);
            state.ObjectId ??= ObjectId.GenerateNewId().ToString();
            _context.FallbackStore.VehicleStates.Add(state);
            return state;
        }
    }

    public async Task DeleteByVehicleIdAsync(string? vehicleId, CancellationToken ct = default)
    {
        if (_context.IsLiveMongoConnected && _context.VehicleStates is not null)
        {
            var filter = string.IsNullOrWhiteSpace(vehicleId)
                ? Builders<VehicleState>.Filter.Empty
                : Builders<VehicleState>.Filter.Eq(v => v.VehicleId, vehicleId);
            await _context.VehicleStates.DeleteManyAsync(filter, ct);
            return;
        }

        lock (_context.FallbackStore.SyncRoot)
        {
            if (string.IsNullOrWhiteSpace(vehicleId))
                _context.FallbackStore.VehicleStates.Clear();
            else
                _context.FallbackStore.VehicleStates.RemoveAll(v => v.VehicleId == vehicleId);
        }
    }
}

public sealed class MongoTrackingHistoryRepository : ITrackingHistoryRepository
{
    private readonly MongoDbContext _context;

    public MongoTrackingHistoryRepository(MongoDbContext context)
    {
        _context = context;
    }

    public async Task CreateAsync(TrackingHistory history, CancellationToken ct = default)
    {
        if (_context.IsLiveMongoConnected && _context.TrackingHistories is not null)
        {
            history.ObjectId ??= ObjectId.GenerateNewId().ToString();
            await _context.TrackingHistories.InsertOneAsync(history, cancellationToken: ct);
            return;
        }

        lock (_context.FallbackStore.SyncRoot)
        {
            history.ObjectId ??= ObjectId.GenerateNewId().ToString();
            _context.FallbackStore.TrackingHistories.Add(history);
        }
    }

    public async Task<List<TrackingHistory>> GetByVehicleIdAsync(string vehicleId, int limit = 500, CancellationToken ct = default)
    {
        if (_context.IsLiveMongoConnected && _context.TrackingHistories is not null)
        {
            var latestDesc = await _context.TrackingHistories
                .Find(Builders<TrackingHistory>.Filter.Eq(h => h.VehicleId, vehicleId))
                .Sort(Builders<TrackingHistory>.Sort.Descending(h => h.Timestamp))
                .Limit(limit)
                .ToListAsync(ct);
            latestDesc.Reverse();
            return latestDesc;
        }

        lock (_context.FallbackStore.SyncRoot)
        {
            return _context.FallbackStore.TrackingHistories
                .Where(h => h.VehicleId == vehicleId)
                .OrderByDescending(h => h.Timestamp)
                .Take(limit)
                .Reverse()
                .ToList();
        }
    }

    public async Task<List<TrackingHistory>> GetRecentAsync(string? vehicleId = null, int limit = 200, CancellationToken ct = default)
    {
        if (_context.IsLiveMongoConnected && _context.TrackingHistories is not null)
        {
            var filter = string.IsNullOrWhiteSpace(vehicleId)
                ? Builders<TrackingHistory>.Filter.Empty
                : Builders<TrackingHistory>.Filter.Eq(h => h.VehicleId, vehicleId);

            return await _context.TrackingHistories
                .Find(filter)
                .Sort(Builders<TrackingHistory>.Sort.Descending(h => h.Timestamp))
                .Limit(limit)
                .ToListAsync(ct);
        }

        lock (_context.FallbackStore.SyncRoot)
        {
            IEnumerable<TrackingHistory> query = _context.FallbackStore.TrackingHistories;
            if (!string.IsNullOrWhiteSpace(vehicleId))
            {
                query = query.Where(h => h.VehicleId == vehicleId);
            }
            return query
                .OrderByDescending(h => h.Timestamp)
                .Take(limit)
                .ToList();
        }
    }

    public async Task<List<VehicleHistoryStats>> GetVehicleStatsAsync(CancellationToken ct = default)
    {
        if (_context.IsLiveMongoConnected && _context.TrackingHistories is not null)
        {
            var pipeline = new[]
            {
                new BsonDocument("$group", new BsonDocument
                {
                    { "_id", "$vehicleId" },
                    { "count", new BsonDocument("$sum", 1) },
                    { "latestTimestamp", new BsonDocument("$max", "$timestamp") }
                }),
                new BsonDocument("$sort", new BsonDocument("_id", 1))
            };

            var docs = await _context.TrackingHistories
                .Aggregate<BsonDocument>(pipeline)
                .ToListAsync(ct);

            var result = new List<VehicleHistoryStats>(docs.Count);
            foreach (var doc in docs)
            {
                if (!doc.TryGetValue("_id", out var idVal) || idVal.IsBsonNull) continue;
                string vid = idVal.AsString;
                int count = doc.TryGetValue("count", out var cVal) ? cVal.ToInt32() : 0;
                DateTime? latestTs = doc.TryGetValue("latestTimestamp", out var tsVal) && tsVal.IsValidDateTime
                    ? tsVal.ToUniversalTime()
                    : null;
                result.Add(new VehicleHistoryStats(vid, count, latestTs));
            }
            return result;
        }

        lock (_context.FallbackStore.SyncRoot)
        {
            return _context.FallbackStore.TrackingHistories
                .GroupBy(h => h.VehicleId, StringComparer.Ordinal)
                .OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => new VehicleHistoryStats(
                    g.Key,
                    g.Count(),
                    g.Max(x => x.Timestamp)))
                .ToList();
        }
    }

    public async Task DeleteByVehicleIdAsync(string? vehicleId, CancellationToken ct = default)
    {
        if (_context.IsLiveMongoConnected && _context.TrackingHistories is not null)
        {
            var filter = string.IsNullOrWhiteSpace(vehicleId)
                ? Builders<TrackingHistory>.Filter.Empty
                : Builders<TrackingHistory>.Filter.Eq(h => h.VehicleId, vehicleId);
            await _context.TrackingHistories.DeleteManyAsync(filter, ct);
            return;
        }

        lock (_context.FallbackStore.SyncRoot)
        {
            if (string.IsNullOrWhiteSpace(vehicleId))
                _context.FallbackStore.TrackingHistories.Clear();
            else
                _context.FallbackStore.TrackingHistories.RemoveAll(h => h.VehicleId == vehicleId);
        }
    }
}

public sealed class MongoGpsApiFetchLogRepository : IGpsApiFetchLogRepository
{
    private readonly MongoDbContext _context;

    public MongoGpsApiFetchLogRepository(MongoDbContext context)
    {
        _context = context;
    }

    public async Task CreateAsync(GpsApiFetchLog log, CancellationToken ct = default)
    {
        if (_context.IsLiveMongoConnected && _context.GpsApiFetchLogs is not null)
        {
            log.ObjectId ??= ObjectId.GenerateNewId().ToString();
            await _context.GpsApiFetchLogs.InsertOneAsync(log, cancellationToken: ct);
            return;
        }

        lock (_context.FallbackStore.SyncRoot)
        {
            log.ObjectId ??= ObjectId.GenerateNewId().ToString();
            _context.FallbackStore.GpsApiFetchLogs.Add(log);
        }
    }

    public async Task<List<GpsApiFetchLog>> GetRecentAsync(string? vehicleId = null, int limit = 50, CancellationToken ct = default)
    {
        if (_context.IsLiveMongoConnected && _context.GpsApiFetchLogs is not null)
        {
            var filter = string.IsNullOrWhiteSpace(vehicleId)
                ? Builders<GpsApiFetchLog>.Filter.Empty
                : Builders<GpsApiFetchLog>.Filter.AnyEq(l => l.VehicleIds, vehicleId);

            return await _context.GpsApiFetchLogs
                .Find(filter)
                .Sort(Builders<GpsApiFetchLog>.Sort.Descending(l => l.FetchedAt))
                .Limit(limit)
                .ToListAsync(ct);
        }

        lock (_context.FallbackStore.SyncRoot)
        {
            IEnumerable<GpsApiFetchLog> query = _context.FallbackStore.GpsApiFetchLogs;
            if (!string.IsNullOrWhiteSpace(vehicleId))
            {
                query = query.Where(l => l.VehicleIds.Contains(vehicleId, StringComparer.Ordinal));
            }
            return query
                .OrderByDescending(l => l.FetchedAt)
                .Take(limit)
                .ToList();
        }
    }

    public async Task DeleteAllAsync(CancellationToken ct = default)
    {
        if (_context.IsLiveMongoConnected && _context.GpsApiFetchLogs is not null)
        {
            await _context.GpsApiFetchLogs.DeleteManyAsync(Builders<GpsApiFetchLog>.Filter.Empty, ct);
            return;
        }

        lock (_context.FallbackStore.SyncRoot)
        {
            _context.FallbackStore.GpsApiFetchLogs.Clear();
        }
    }
}
