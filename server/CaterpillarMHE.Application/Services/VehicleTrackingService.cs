using System.Collections.Concurrent;
using System.Globalization;
using CaterpillarMHE.Application.Algorithms;
using CaterpillarMHE.Application.DTOs;
using CaterpillarMHE.Application.Interfaces;
using CaterpillarMHE.Domain.Entities;
using CaterpillarMHE.Domain.Models;

namespace CaterpillarMHE.Application.Services;

public sealed class VehicleTrackingService : IVehicleTrackingService
{
    private readonly IRoadNetworkService _roadNetworkService;
    private readonly IGpsObservationRepository _gpsObservationRepo;
    private readonly IVehicleStateRepository _vehicleStateRepo;
    private readonly ITrackingHistoryRepository _trackingHistoryRepo;
    private readonly IGpsApiFetchLogRepository _fetchLogRepo;
    private readonly ITrackingNotificationPublisher _publisher;

    private readonly VehicleKalmanTracker _kalmanTracker = new();
    private readonly HmmMapMatcher _hmmMatcher = new(allowReverseFallback: true);
    private readonly ConcurrentDictionary<string, ViterbiMatcher> _viterbiMatchers = new();
    private readonly ConcurrentDictionary<string, SnappedPosition> _lastConfirmedPositions = new();
    private readonly ConcurrentDictionary<string, DateTime> _latestStateTimestamps = new();
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _vehicleLocks = new();

    public VehicleTrackingService(
        IRoadNetworkService roadNetworkService,
        IGpsObservationRepository gpsObservationRepo,
        IVehicleStateRepository vehicleStateRepo,
        ITrackingHistoryRepository trackingHistoryRepo,
        IGpsApiFetchLogRepository fetchLogRepo,
        ITrackingNotificationPublisher publisher)
    {
        _roadNetworkService = roadNetworkService;
        _gpsObservationRepo = gpsObservationRepo;
        _vehicleStateRepo = vehicleStateRepo;
        _trackingHistoryRepo = trackingHistoryRepo;
        _fetchLogRepo = fetchLogRepo;
        _publisher = publisher;
    }

    private ViterbiMatcher GetViterbiMatcher(string vehicleId) =>
        _viterbiMatchers.GetOrAdd(vehicleId, _ => new ViterbiMatcher(_hmmMatcher));

    public Task<VehicleUpdateDto> ProcessObservationAsync(ObservationRequestDto raw, CancellationToken ct = default) =>
        ProcessObservationAsync(raw, source: null, fetchId: null, ct);

    public async Task<VehicleUpdateDto> ProcessObservationAsync(
        ObservationRequestDto raw,
        string? source,
        string? fetchId,
        CancellationToken ct = default)
    {
        var (vehicleId, lat, lon, obsDate) = ValidateObservation(raw);
        long obsTimeMs = new DateTimeOffset(obsDate, TimeSpan.Zero).ToUnixTimeMilliseconds();
        string resolvedSource = string.IsNullOrWhiteSpace(source) ? "manual" : source.Trim();

        var vehicleLock = _vehicleLocks.GetOrAdd(vehicleId, _ => new SemaphoreSlim(1, 1));
        await vehicleLock.WaitAsync(ct);
        try
        {
            var now = DateTime.UtcNow;
            await _gpsObservationRepo.CreateAsync(new GpsObservation
            {
                VehicleId = vehicleId,
                Latitude = lat,
                Longitude = lon,
                Timestamp = obsDate,
                Speed = raw.Speed,
                Heading = raw.Heading,
                Accuracy = raw.Accuracy,
                Source = resolvedSource,
                FetchId = fetchId,
                FetchedAt = now,
                IsDuplicate = false,
                CreatedAt = now,
                UpdatedAt = now
            }, ct);

            var existingState = await _vehicleStateRepo.GetByVehicleIdAsync(vehicleId, ct);
            DateTime? latestProcessedTs = _latestStateTimestamps.TryGetValue(vehicleId, out var memTs)
                ? memTs
                : existingState?.Timestamp;
            if (latestProcessedTs.HasValue && obsDate < latestProcessedTs.Value)
            {
                return existingState is not null
                    ? MapStateToDto(existingState)
                    : new VehicleUpdateDto
                    {
                        VehicleId = vehicleId,
                        Latitude = lat,
                        Longitude = lon,
                        RawLatitude = lat,
                        RawLongitude = lon,
                        Speed = raw.Speed ?? 0,
                        Heading = raw.Heading,
                        IsSnapped = false,
                        Timestamp = obsDate.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)
                    };
            }

            var roadGraph = _roadNetworkService.GetGraph();
            if (!_lastConfirmedPositions.TryGetValue(vehicleId, out var lastConfirmed) &&
                existingState is not null &&
                existingState.IsSnapped &&
                roadGraph.IsBuilt)
            {
                lastConfirmed = ResolveSnappedPositionFromState(existingState, roadGraph);
                if (lastConfirmed is not null && !string.IsNullOrEmpty(lastConfirmed.SegmentId))
                {
                    _lastConfirmedPositions[vehicleId] = lastConfirmed;
                }
                else
                {
                    lastConfirmed = null;
                }
            }

            var filteredState = _kalmanTracker.Update(vehicleId, lat, lon, obsTimeMs, raw.Accuracy);

            var candidates = RoadCandidateGenerator.GenerateRoadCandidates(
                filteredState,
                roadGraph,
                topK: 6,
                previousCandidate: lastConfirmed);

            var snappableCandidates = candidates.Where(c => c.DistanceMeters <= 35.0).ToList();
            var viterbi = GetViterbiMatcher(vehicleId);
            var bestCandidate = viterbi.ProcessStep(
                filteredState,
                snappableCandidates.Count > 0 ? snappableCandidates : candidates,
                roadGraph);

            var finalPosition = RoadSnapper.SnapToRoad(filteredState, bestCandidate, roadGraph, lastConfirmed);

            var roadPath = new List<double[]>();
            if (finalPosition.IsSnapped)
            {
                if (lastConfirmed is not null && lastConfirmed.IsSnapped)
                {
                    roadPath = roadGraph.GetInterpolatedRoadPath(lastConfirmed, finalPosition, sanitizeDetours: true);
                }
                else
                {
                    roadPath = [[finalPosition.Latitude, finalPosition.Longitude]];
                }
                _lastConfirmedPositions[vehicleId] = finalPosition;
            }
            _latestStateTimestamps[vehicleId] = obsDate;

            now = DateTime.UtcNow;
            await _vehicleStateRepo.UpsertAsync(new VehicleState
            {
                VehicleId = vehicleId,
                Latitude = finalPosition.Latitude,
                Longitude = finalPosition.Longitude,
                RawLatitude = lat,
                RawLongitude = lon,
                RoadId = finalPosition.RoadId,
                RoadName = finalPosition.RoadName,
                Heading = finalPosition.Heading,
                Speed = finalPosition.Speed,
                TrackingStatus = finalPosition.TrackingStatus,
                ConfidenceScore = finalPosition.ConfidenceScore,
                IsSnapped = finalPosition.IsSnapped,
                Timestamp = obsDate,
                CreatedAt = now,
                UpdatedAt = now
            }, ct);

            await _trackingHistoryRepo.CreateAsync(new TrackingHistory
            {
                VehicleId = vehicleId,
                Latitude = finalPosition.Latitude,
                Longitude = finalPosition.Longitude,
                RawLatitude = lat,
                RawLongitude = lon,
                RoadId = finalPosition.RoadId,
                RoadName = finalPosition.RoadName,
                SegmentId = finalPosition.SegmentId,
                RoadPath = roadPath.Count > 0 ? roadPath : null,
                Heading = finalPosition.Heading,
                Speed = finalPosition.Speed,
                TrackingStatus = finalPosition.TrackingStatus,
                ConfidenceScore = finalPosition.ConfidenceScore,
                IsSnapped = finalPosition.IsSnapped,
                Source = resolvedSource,
                FetchId = fetchId,
                Timestamp = obsDate,
                CreatedAt = now,
                UpdatedAt = now
            }, ct);

            var payload = new VehicleUpdateDto
            {
                VehicleId = vehicleId,
                Latitude = finalPosition.Latitude,
                Longitude = finalPosition.Longitude,
                RawLatitude = lat,
                RawLongitude = lon,
                RoadId = finalPosition.RoadId,
                RoadName = finalPosition.RoadName,
                Heading = finalPosition.Heading,
                Speed = finalPosition.Speed,
                TrackingStatus = finalPosition.TrackingStatus,
                ConfidenceScore = finalPosition.ConfidenceScore,
                IsSnapped = finalPosition.IsSnapped,
                Timestamp = obsDate.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                RoadPath = roadPath
            };

            await _publisher.PublishVehicleUpdateAsync(payload, ct);
            return payload;
        }
        finally
        {
            vehicleLock.Release();
        }
    }

    public async Task LogDuplicateObservationAsync(
        ObservationRequestDto raw,
        string source,
        string fetchId,
        DateTime fetchedAt,
        CancellationToken ct = default)
    {
        var (vehicleId, lat, lon, obsDate) = ValidateObservation(raw);
        var now = DateTime.UtcNow;
        await _gpsObservationRepo.CreateAsync(new GpsObservation
        {
            VehicleId = vehicleId,
            Latitude = lat,
            Longitude = lon,
            Timestamp = obsDate,
            Speed = raw.Speed,
            Heading = raw.Heading,
            Accuracy = raw.Accuracy,
            Source = string.IsNullOrWhiteSpace(source) ? "skynav_api" : source.Trim(),
            FetchId = fetchId,
            FetchedAt = fetchedAt,
            IsDuplicate = true,
            CreatedAt = now,
            UpdatedAt = now
        }, ct);
    }

    private static (string VehicleId, double Lat, double Lon, DateTime ObsDate) ValidateObservation(ObservationRequestDto raw)
    {
        if (raw is null || string.IsNullOrWhiteSpace(raw.VehicleId) ||
            !raw.Latitude.HasValue || !raw.Longitude.HasValue ||
            double.IsNaN(raw.Latitude.Value) || double.IsNaN(raw.Longitude.Value) ||
            double.IsInfinity(raw.Latitude.Value) || double.IsInfinity(raw.Longitude.Value))
        {
            throw new ArgumentException("Valid vehicleId, numerical latitude, and longitude are required.");
        }

        string vehicleId = raw.VehicleId.Trim();
        if (vehicleId.Length > 64)
        {
            throw new ArgumentException("vehicleId exceeds maximum length of 64 characters.");
        }

        double lat = raw.Latitude.Value;
        double lon = raw.Longitude.Value;

        if (lat < -90.0 || lat > 90.0 || lon < -180.0 || lon > 180.0)
        {
            throw new ArgumentException($"GPS coordinates out of range: [{lat}, {lon}]");
        }

        DateTime obsDate = !string.IsNullOrWhiteSpace(raw.Timestamp) &&
                           DateTime.TryParse(raw.Timestamp, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsed)
            ? parsed
            : DateTime.UtcNow;

        return (vehicleId, lat, lon, obsDate);
    }

    public async Task<VehicleUpdateDto?> GetLatestLocationAsync(string vehicleId, CancellationToken ct = default)
    {
        var state = await _vehicleStateRepo.GetByVehicleIdAsync(vehicleId, ct);
        return state is null ? null : MapStateToDto(state);
    }

    public async Task<List<VehicleUpdateDto>> GetAllLatestLocationsAsync(CancellationToken ct = default)
    {
        var states = await _vehicleStateRepo.GetAllAsync(ct);
        return states
            .OrderBy(s => s.VehicleId, StringComparer.Ordinal)
            .Select(MapStateToDto)
            .ToList();
    }

    private static VehicleUpdateDto MapStateToDto(VehicleState state) => new()
    {
        VehicleId = state.VehicleId,
        Latitude = state.Latitude,
        Longitude = state.Longitude,
        RawLatitude = state.RawLatitude,
        RawLongitude = state.RawLongitude,
        RoadId = state.RoadId,
        RoadName = state.RoadName,
        Heading = state.Heading,
        Speed = state.Speed,
        TrackingStatus = state.TrackingStatus,
        ConfidenceScore = state.ConfidenceScore,
        IsSnapped = state.IsSnapped,
        Timestamp = state.Timestamp.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)
    };

    public async Task<List<VehicleCatalogEntryDto>> GetVehicleCatalogAsync(CancellationToken ct = default)
    {
        var statesTask = _vehicleStateRepo.GetAllAsync(ct);
        var obsStatsTask = _gpsObservationRepo.GetVehicleStatsAsync(ct);
        var histStatsTask = _trackingHistoryRepo.GetVehicleStatsAsync(ct);

        await Task.WhenAll(statesTask, obsStatsTask, histStatsTask);

        var states = statesTask.Result.ToDictionary(s => s.VehicleId, StringComparer.Ordinal);
        var obsStats = obsStatsTask.Result.ToDictionary(s => s.VehicleId, StringComparer.Ordinal);
        var histStats = histStatsTask.Result.ToDictionary(s => s.VehicleId, StringComparer.Ordinal);

        var allIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in states.Keys) allIds.Add(id);
        foreach (var id in obsStats.Keys) allIds.Add(id);
        foreach (var id in histStats.Keys) allIds.Add(id);

        var catalog = new List<VehicleCatalogEntryDto>(allIds.Count);
        foreach (string id in allIds)
        {
            states.TryGetValue(id, out var state);
            obsStats.TryGetValue(id, out var obs);
            histStats.TryGetValue(id, out var hist);

            DateTime? lastUpdated = state?.Timestamp
                ?? obs?.LatestTimestamp
                ?? hist?.LatestTimestamp;

            catalog.Add(new VehicleCatalogEntryDto
            {
                VehicleId = id,
                RoadId = state?.RoadId,
                RoadName = state?.RoadName,
                TrackingStatus = state?.TrackingStatus,
                Latitude = state?.Latitude ?? obs?.LatestLatitude,
                Longitude = state?.Longitude ?? obs?.LatestLongitude,
                RawLatitude = state?.RawLatitude ?? obs?.LatestLatitude,
                RawLongitude = state?.RawLongitude ?? obs?.LatestLongitude,
                Speed = state?.Speed,
                ObservationCount = obs?.TotalCount ?? 0,
                DistinctObservationCount = obs?.DistinctCount ?? 0,
                HistoryCount = hist?.Count ?? 0,
                LastUpdatedAt = lastUpdated?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)
            });
        }

        return catalog
            .OrderByDescending(c => c.LastUpdatedAt ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(c => c.VehicleId, StringComparer.Ordinal)
            .ToList();
    }

    public async Task<VehiclePathResponseDto> GetVehiclePathAsync(string vehicleId, int limit = 1000, CancellationToken ct = default)
    {
        string cleanId = vehicleId.Trim();
        int safeLimit = Math.Clamp(limit, 1, 10000);

        var stateTask = _vehicleStateRepo.GetByVehicleIdAsync(cleanId, ct);
        var obsTask = _gpsObservationRepo.GetByVehicleIdAsync(cleanId, safeLimit, excludeDuplicates: true, ct);
        var totalObsTask = _gpsObservationRepo.CountByVehicleIdAsync(cleanId, ct);
        var historyTask = _trackingHistoryRepo.GetByVehicleIdAsync(cleanId, safeLimit, ct);

        await Task.WhenAll(stateTask, obsTask, totalObsTask, historyTask);

        var state = stateTask.Result;
        var rawObs = obsTask.Result;
        int totalLogged = totalObsTask.Result;
        var history = historyTask.Result;

        var rawPoints = rawObs.Count > 0
            ? rawObs.Select(o => new RawGpsPointDto
            {
                Latitude = o.Latitude,
                Longitude = o.Longitude,
                Speed = o.Speed,
                Heading = o.Heading,
                Accuracy = o.Accuracy,
                Source = o.Source ?? "skynav_api",
                Timestamp = o.Timestamp.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                FetchedAt = o.FetchedAt?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)
            }).ToList()
            : history
                .Where(h => h.RawLatitude.HasValue && h.RawLongitude.HasValue)
                .Select(h => new RawGpsPointDto
                {
                    Latitude = h.RawLatitude!.Value,
                    Longitude = h.RawLongitude!.Value,
                    Speed = h.Speed,
                    Heading = h.Heading,
                    Source = h.Source ?? "history",
                    Timestamp = h.Timestamp.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)
                }).ToList();

        var correctedPoints = BuildTrajectoryPointsWithPaths(history);
        var correctedPath = FlattenCorrectedPath(correctedPoints);

        return new VehiclePathResponseDto
        {
            VehicleId = cleanId,
            LatestState = state is null ? null : MapStateToDto(state),
            TotalLoggedObservations = Math.Max(totalLogged, rawPoints.Count),
            RawPointCount = rawPoints.Count,
            CorrectedStepCount = correctedPoints.Count,
            RawPoints = rawPoints,
            CorrectedPath = correctedPath,
            CorrectedPoints = correctedPoints
        };
    }

    public async Task<List<TrajectoryPointDto>> GetTrajectoryHistoryAsync(string vehicleId, int limit = 500, CancellationToken ct = default)
    {
        int safeLimit = Math.Clamp(limit, 1, 10000);
        var history = await _trackingHistoryRepo.GetByVehicleIdAsync(vehicleId, safeLimit, ct);
        return BuildTrajectoryPointsWithPaths(history);
    }

    private List<TrajectoryPointDto> BuildTrajectoryPointsWithPaths(List<TrackingHistory> history)
    {
        var roadGraph = _roadNetworkService.GetGraph();
        var result = new List<TrajectoryPointDto>(history.Count);
        SnappedPosition? prevSnapped = null;

        foreach (var h in history)
        {
            List<double[]>? roadPath = null;
            SnappedPosition? currSnapped = h.IsSnapped
                ? ResolveSnappedPosition(h, roadGraph)
                : null;

            if (currSnapped is not null)
            {
                roadPath = prevSnapped is not null && roadGraph.IsBuilt
                    ? roadGraph.GetInterpolatedRoadPath(prevSnapped, currSnapped, sanitizeDetours: true)
                    : [[h.Latitude, h.Longitude]];
                prevSnapped = currSnapped;
            }

            result.Add(new TrajectoryPointDto
            {
                Latitude = h.Latitude,
                Longitude = h.Longitude,
                RawLatitude = h.RawLatitude,
                RawLongitude = h.RawLongitude,
                RoadId = h.RoadId,
                RoadName = h.RoadName,
                Heading = h.Heading,
                Speed = h.Speed,
                TrackingStatus = h.TrackingStatus,
                ConfidenceScore = h.ConfidenceScore,
                IsSnapped = h.IsSnapped,
                Timestamp = h.Timestamp.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                RoadPath = roadPath
            });
        }

        return result;
    }

    private static SnappedPosition ResolveSnappedPositionFromState(VehicleState state, RoadNetworkGraph roadGraph)
    {
        var (segmentId, tVal) = ResolveSegmentAndT(state.Latitude, state.Longitude, state.RoadId, segmentId: null, roadGraph);
        return new SnappedPosition
        {
            Latitude = state.Latitude,
            Longitude = state.Longitude,
            SegmentId = segmentId,
            T = tVal,
            RoadId = state.RoadId,
            RoadName = state.RoadName,
            Heading = state.Heading,
            Speed = state.Speed,
            TrackingStatus = state.TrackingStatus,
            ConfidenceScore = state.ConfidenceScore,
            IsSnapped = state.IsSnapped
        };
    }

    private static SnappedPosition ResolveSnappedPosition(TrackingHistory h, RoadNetworkGraph roadGraph)
    {
        var (segmentId, tVal) = ResolveSegmentAndT(h.Latitude, h.Longitude, h.RoadId, h.SegmentId, roadGraph);

        return new SnappedPosition
        {
            Latitude = h.Latitude,
            Longitude = h.Longitude,
            SegmentId = segmentId,
            T = tVal,
            RoadId = h.RoadId,
            RoadName = h.RoadName,
            Heading = h.Heading,
            Speed = h.Speed,
            TrackingStatus = h.TrackingStatus,
            ConfidenceScore = h.ConfidenceScore,
            IsSnapped = h.IsSnapped
        };
    }

    private static (string? SegmentId, double? T) ResolveSegmentAndT(
        double latitude,
        double longitude,
        string? roadId,
        string? segmentId,
        RoadNetworkGraph roadGraph)
    {
        double? tVal = null;

        if (!roadGraph.IsBuilt)
        {
            return (segmentId, null);
        }

        var metric = CoordinateTransform.Default.GeoToMetric(latitude, longitude);
        if (!string.IsNullOrEmpty(segmentId) && roadGraph.GetSegment(segmentId) is { } seg)
        {
            var proj = RoadGeometry.ProjectPointToSegment(
                metric,
                new MetricPoint(seg.StartPoint.X, seg.StartPoint.Y),
                new MetricPoint(seg.EndPoint.X, seg.EndPoint.Y));
            tVal = proj.T;
            return (segmentId, tVal);
        }

        segmentId = null;
        var nearby = roadGraph.FindSegmentsNear(metric.X, metric.Y, 45.0);
        var bestSeg = nearby
            .Where(s => string.IsNullOrEmpty(roadId) || s.RoadId == roadId)
            .Select(s => new
            {
                Segment = s,
                Proj = RoadGeometry.ProjectPointToSegment(
                    metric,
                    new MetricPoint(s.StartPoint.X, s.StartPoint.Y),
                    new MetricPoint(s.EndPoint.X, s.EndPoint.Y))
            })
            .OrderBy(x => x.Proj.DistanceMeters)
            .FirstOrDefault()
            ?? nearby
                .Select(s => new
                {
                    Segment = s,
                    Proj = RoadGeometry.ProjectPointToSegment(
                        metric,
                        new MetricPoint(s.StartPoint.X, s.StartPoint.Y),
                        new MetricPoint(s.EndPoint.X, s.EndPoint.Y))
                })
                .OrderBy(x => x.Proj.DistanceMeters)
                .FirstOrDefault();

        if (bestSeg is not null)
        {
            segmentId = bestSeg.Segment.SegmentId;
            tVal = bestSeg.Proj.T;
        }

        return (segmentId, tVal);
    }

    private static List<double[]> FlattenCorrectedPath(List<TrajectoryPointDto> points)
    {
        var flattened = new List<double[]>();
        foreach (var pt in points)
        {
            if (!pt.IsSnapped) continue;
            if (pt.RoadPath is { Count: > 0 })
            {
                foreach (var coord in pt.RoadPath)
                {
                    if (coord.Length >= 2)
                    {
                        AppendDistinctPoint(flattened, coord[0], coord[1]);
                    }
                }
            }
            else
            {
                AppendDistinctPoint(flattened, pt.Latitude, pt.Longitude);
            }
        }
        return flattened;
    }

    private static void AppendDistinctPoint(List<double[]> list, double lat, double lon)
    {
        if (list.Count == 0)
        {
            list.Add([lat, lon]);
            return;
        }

        var last = list[^1];
        if (Math.Abs(last[0] - lat) > 1e-6 || Math.Abs(last[1] - lon) > 1e-6)
        {
            list.Add([lat, lon]);
        }
    }

    public Task<List<GpsObservation>> GetRawObservationsAsync(
        string vehicleId,
        int limit = 500,
        bool excludeDuplicates = false,
        CancellationToken ct = default)
    {
        int safeLimit = Math.Clamp(limit, 1, 10000);
        return _gpsObservationRepo.GetByVehicleIdAsync(vehicleId, safeLimit, excludeDuplicates, ct);
    }

    public async Task<List<CoordinateLogEntryDto>> GetCoordinateLogsAsync(string? vehicleId = null, int limit = 200, CancellationToken ct = default)
    {
        int safeLimit = Math.Clamp(limit, 1, 5000);
        var entries = await _trackingHistoryRepo.GetRecentAsync(
            string.IsNullOrWhiteSpace(vehicleId) ? null : vehicleId.Trim(),
            safeLimit,
            ct);

        return entries.Select(h => new CoordinateLogEntryDto
        {
            VehicleId = h.VehicleId,
            Latitude = h.Latitude,
            Longitude = h.Longitude,
            RawLatitude = h.RawLatitude,
            RawLongitude = h.RawLongitude,
            RoadId = h.RoadId,
            RoadName = h.RoadName,
            Heading = h.Heading,
            Speed = h.Speed,
            TrackingStatus = h.TrackingStatus,
            ConfidenceScore = h.ConfidenceScore,
            IsSnapped = h.IsSnapped,
            Timestamp = h.Timestamp.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            LoggedAt = h.CreatedAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)
        }).ToList();
    }

    public async Task<List<GpsApiFetchLogDto>> GetApiFetchLogsAsync(string? vehicleId = null, int limit = 50, CancellationToken ct = default)
    {
        int safeLimit = Math.Clamp(limit, 1, 500);
        string? cleanId = string.IsNullOrWhiteSpace(vehicleId) ? null : vehicleId.Trim();
        var logs = await _fetchLogRepo.GetRecentAsync(cleanId, safeLimit, ct);

        return logs.Select(l => new GpsApiFetchLogDto
        {
            FetchId = l.FetchId,
            Source = l.Source,
            TargetHost = l.TargetHost,
            HttpStatusCode = l.HttpStatusCode,
            Success = l.Success,
            FetchedCount = l.FetchedCount,
            IngestedCount = l.IngestedCount,
            SkippedDuplicateCount = l.SkippedDuplicateCount,
            InvalidCount = l.InvalidCount,
            VehicleIds = l.VehicleIds,
            Items = l.Items,
            Error = l.Error,
            FetchedAt = l.FetchedAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)
        }).ToList();
    }

    public async Task ResetTrackingAsync(string? vehicleId = null, CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(vehicleId))
        {
            _kalmanTracker.Reset(vehicleId);
            _viterbiMatchers.TryRemove(vehicleId, out _);
            _lastConfirmedPositions.TryRemove(vehicleId, out _);
            _latestStateTimestamps.TryRemove(vehicleId, out _);
            await _vehicleStateRepo.DeleteByVehicleIdAsync(vehicleId, ct);
            await _trackingHistoryRepo.DeleteByVehicleIdAsync(vehicleId, ct);
            await _gpsObservationRepo.DeleteByVehicleIdAsync(vehicleId, ct);
        }
        else
        {
            _kalmanTracker.Reset();
            _viterbiMatchers.Clear();
            _lastConfirmedPositions.Clear();
            _latestStateTimestamps.Clear();
            await _vehicleStateRepo.DeleteByVehicleIdAsync(null, ct);
            await _trackingHistoryRepo.DeleteByVehicleIdAsync(null, ct);
            await _gpsObservationRepo.DeleteByVehicleIdAsync(null, ct);
            await _fetchLogRepo.DeleteAllAsync(ct);
        }

        await _publisher.PublishTrackingResetAsync(vehicleId, ct);
    }
}
