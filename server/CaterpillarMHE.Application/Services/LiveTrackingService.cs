using System.Collections.Concurrent;
using System.Globalization;
using CaterpillarMHE.Application.DTOs;
using CaterpillarMHE.Application.Interfaces;
using CaterpillarMHE.Domain.Entities;
using CaterpillarMHE.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace CaterpillarMHE.Application.Services;

/// <summary>
/// Manages real-time SkyNav GPS API v2 polling, webhook ingestion, ping deduplication,
/// database fetch logging, and map-matching pipeline dispatch.
/// </summary>
public sealed class LiveTrackingService : ILiveTrackingService, IDisposable
{
    private sealed record LastIngestedPing(double Latitude, double Longitude, string? Timestamp);

    private readonly ISkyNavGpsClient _skyNavClient;
    private readonly IVehicleTrackingService _trackingService;
    private readonly IGpsApiFetchLogRepository _fetchLogRepo;
    private readonly ITrackingNotificationPublisher _publisher;
    private readonly ILogger<LiveTrackingService> _logger;

    private readonly object _stateLock = new();
    private readonly SemaphoreSlim _ingestLock = new(1, 1);
    private readonly ConcurrentDictionary<string, LastIngestedPing> _lastIngestedByVehicle = new();
    private readonly HashSet<string> _activeVehicleIds = new(StringComparer.Ordinal);

    private LiveFeedState _state;
    private int _pollIntervalSeconds;
    private bool _isPolling;
    private long _totalPolls;
    private long _successfulPolls;
    private long _failedPolls;
    private long _totalIngested;
    private DateTime? _lastPollAt;
    private DateTime? _lastSuccessAt;
    private string? _lastError;

    private CancellationTokenSource? _pollingCts;
    private long _pollingGeneration;

    public LiveTrackingService(
        ISkyNavGpsClient skyNavClient,
        IVehicleTrackingService trackingService,
        IGpsApiFetchLogRepository fetchLogRepo,
        ITrackingNotificationPublisher publisher,
        ILogger<LiveTrackingService> logger)
    {
        _skyNavClient = skyNavClient;
        _trackingService = trackingService;
        _fetchLogRepo = fetchLogRepo;
        _publisher = publisher;
        _logger = logger;

        var config = _skyNavClient.GetConfigSummary();
        _pollIntervalSeconds = Math.Clamp(config.PollIntervalSeconds, 1, 300);
        _state = config.IsConfigured ? LiveFeedState.STOPPED : LiveFeedState.UNCONFIGURED;
        _lastError = config.IsConfigured ? null : config.ValidationError;
    }

    public async Task<LiveTrackingStatusDto> StartAsync(int? pollIntervalSeconds = null, CancellationToken ct = default)
    {
        var config = _skyNavClient.GetConfigSummary();
        if (!config.IsConfigured)
        {
            LiveTrackingStatusDto unconfiguredSnapshot;
            lock (_stateLock)
            {
                _isPolling = false;
                _state = LiveFeedState.UNCONFIGURED;
                _lastError = config.ValidationError ?? "SkyNav API URL or Authorization Key is not configured in .env.";
                unconfiguredSnapshot = BuildStatusSnapshot(config);
            }

            await BroadcastStatusAsync(unconfiguredSnapshot, ct);
            return unconfiguredSnapshot;
        }

        LiveTrackingStatusDto snapshot;
        CancellationTokenSource cts;
        long generation;
        lock (_stateLock)
        {
            if (pollIntervalSeconds.HasValue)
            {
                _pollIntervalSeconds = Math.Clamp(pollIntervalSeconds.Value, 1, 300);
            }

            if (_isPolling && _pollingCts is not null && !_pollingCts.IsCancellationRequested)
            {
                return BuildStatusSnapshot(config);
            }

            _pollingCts?.Cancel();
            _pollingCts?.Dispose();
            _pollingCts = new CancellationTokenSource();
            cts = _pollingCts;
            generation = ++_pollingGeneration;
            _isPolling = true;
            _state = LiveFeedState.POLLING;
            _lastError = null;
            snapshot = BuildStatusSnapshot(config);
        }

        await BroadcastStatusAsync(snapshot, ct);
        _ = Task.Run(() => RunPollingLoopAsync(generation, cts.Token));
        return snapshot;
    }

    public LiveTrackingStatusDto Stop()
    {
        var config = _skyNavClient.GetConfigSummary();
        LiveTrackingStatusDto snapshot;
        lock (_stateLock)
        {
            _pollingCts?.Cancel();
            _pollingCts?.Dispose();
            _pollingCts = null;
            _pollingGeneration++;
            _isPolling = false;
            _state = config.IsConfigured ? LiveFeedState.STOPPED : LiveFeedState.UNCONFIGURED;
            snapshot = BuildStatusSnapshot(config);
        }

        _ = BroadcastStatusAsync(snapshot);
        return snapshot;
    }

    public async Task<LiveSyncResultDto> SyncOnceAsync(CancellationToken ct = default)
    {
        var config = _skyNavClient.GetConfigSummary();
        if (!config.IsConfigured)
        {
            string msg = config.ValidationError ?? "SkyNav live API is not configured in .env.";
            lock (_stateLock)
            {
                _state = LiveFeedState.UNCONFIGURED;
                _lastError = msg;
            }
            await BroadcastStatusAsync(ct: ct);
            return new LiveSyncResultDto
            {
                Success = false,
                PolledAt = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                Error = msg
            };
        }

        await _ingestLock.WaitAsync(ct);
        string fetchId = Guid.NewGuid().ToString("N")[..12];
        DateTime now = DateTime.UtcNow;
        try
        {
            lock (_stateLock)
            {
                _totalPolls++;
                _lastPollAt = now;
            }

            var fetchResult = await _skyNavClient.FetchLiveObservationsAsync(ct);
            if (!string.IsNullOrWhiteSpace(fetchResult.UpstreamError))
            {
                await TryPersistFetchLogAsync(new GpsApiFetchLog
                {
                    FetchId = fetchId,
                    Source = "skynav_api",
                    TargetHost = config.TargetHost,
                    HttpStatusCode = fetchResult.HttpStatusCode,
                    Success = false,
                    FetchedCount = 0,
                    IngestedCount = 0,
                    SkippedDuplicateCount = 0,
                    InvalidCount = fetchResult.InvalidCount,
                    Error = fetchResult.UpstreamError,
                    FetchedAt = now
                }, ct);

                lock (_stateLock)
                {
                    _failedPolls++;
                    _state = LiveFeedState.ERROR;
                    _lastError = fetchResult.UpstreamError;
                }

                await BroadcastStatusAsync(ct: ct);
                return new LiveSyncResultDto
                {
                    Success = false,
                    PolledAt = now.ToString("O", CultureInfo.InvariantCulture),
                    InvalidCount = fetchResult.InvalidCount,
                    Error = fetchResult.UpstreamError
                };
            }

            var result = await IngestObservationsInternalAsync(
                fetchResult,
                now,
                source: "skynav_api",
                targetHost: config.TargetHost,
                fetchId,
                ct);
            await BroadcastStatusAsync(ct: ct);
            return result;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            string safeError = SanitizeErrorMessage(ex);
            _logger.LogWarning("SkyNav live sync error: {Error}", safeError);

            await TryPersistFetchLogAsync(new GpsApiFetchLog
            {
                FetchId = fetchId,
                Source = "skynav_api",
                TargetHost = config.TargetHost,
                Success = false,
                Error = safeError,
                FetchedAt = now
            }, CancellationToken.None);

            lock (_stateLock)
            {
                _failedPolls++;
                _state = LiveFeedState.ERROR;
                _lastError = safeError;
            }
            await BroadcastStatusAsync(ct: ct);
            return new LiveSyncResultDto
            {
                Success = false,
                PolledAt = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                Error = safeError
            };
        }
        finally
        {
            _ingestLock.Release();
        }
    }

    public async Task<LiveSyncResultDto> IngestExternalPayloadAsync(string rawJson, CancellationToken ct = default)
    {
        await _ingestLock.WaitAsync(ct);
        string fetchId = Guid.NewGuid().ToString("N")[..12];
        DateTime now = DateTime.UtcNow;
        try
        {
            lock (_stateLock)
            {
                _totalPolls++;
                _lastPollAt = now;
            }

            var parsed = _skyNavClient.ParseExternalPayload(rawJson);
            if (!string.IsNullOrWhiteSpace(parsed.UpstreamError))
            {
                await TryPersistFetchLogAsync(new GpsApiFetchLog
                {
                    FetchId = fetchId,
                    Source = "webhook",
                    TargetHost = "webhook",
                    Success = false,
                    InvalidCount = parsed.InvalidCount,
                    Error = parsed.UpstreamError,
                    FetchedAt = now
                }, ct);

                lock (_stateLock)
                {
                    _failedPolls++;
                    _lastError = parsed.UpstreamError;
                }
                await BroadcastStatusAsync(ct: ct);
                return new LiveSyncResultDto
                {
                    Success = false,
                    PolledAt = now.ToString("O", CultureInfo.InvariantCulture),
                    InvalidCount = parsed.InvalidCount,
                    Error = parsed.UpstreamError
                };
            }

            var result = await IngestObservationsInternalAsync(
                parsed,
                now,
                source: "webhook",
                targetHost: "webhook",
                fetchId,
                ct);
            await BroadcastStatusAsync(ct: ct);
            return result;
        }
        finally
        {
            _ingestLock.Release();
        }
    }

    private async Task<LiveSyncResultDto> IngestObservationsInternalAsync(
        SkyNavFetchResult fetchResult,
        DateTime polledAt,
        string source,
        string? targetHost,
        string fetchId,
        CancellationToken ct)
    {
        var updatedVehicles = new List<VehicleUpdateDto>();
        var loggedItems = new List<GpsApiFetchedItem>(fetchResult.Observations.Count);
        var seenVehicleIds = new HashSet<string>(StringComparer.Ordinal);
        int ingestedCount = 0;
        int skippedDuplicateCount = 0;
        int invalidCount = fetchResult.InvalidCount;

        var orderedObservations = OrderObservationsChronologically(fetchResult.Observations);

        foreach (var obs in orderedObservations)
        {
            if (string.IsNullOrWhiteSpace(obs.VehicleId) || !obs.Latitude.HasValue || !obs.Longitude.HasValue)
            {
                invalidCount++;
                continue;
            }

            string vehicleId = obs.VehicleId.Trim();
            string resolvedTs = string.IsNullOrWhiteSpace(obs.Timestamp)
                ? polledAt.ToString("O", CultureInfo.InvariantCulture)
                : obs.Timestamp;

            if (_lastIngestedByVehicle.TryGetValue(vehicleId, out var prev) &&
                Math.Abs(prev.Latitude - obs.Latitude.Value) < 1e-7 &&
                Math.Abs(prev.Longitude - obs.Longitude.Value) < 1e-7 &&
                string.Equals(prev.Timestamp, obs.Timestamp, StringComparison.Ordinal))
            {
                try
                {
                    await _trackingService.LogDuplicateObservationAsync(obs, source, fetchId, polledAt, ct);
                }
                catch (ArgumentException)
                {
                    invalidCount++;
                    continue;
                }

                seenVehicleIds.Add(vehicleId);
                lock (_stateLock)
                {
                    _activeVehicleIds.Add(vehicleId);
                }

                loggedItems.Add(new GpsApiFetchedItem
                {
                    VehicleId = vehicleId,
                    Latitude = obs.Latitude.Value,
                    Longitude = obs.Longitude.Value,
                    Speed = obs.Speed,
                    Heading = obs.Heading,
                    Accuracy = obs.Accuracy,
                    Timestamp = resolvedTs,
                    Status = "duplicate"
                });

                skippedDuplicateCount++;
                continue;
            }

            try
            {
                var updated = await _trackingService.ProcessObservationAsync(obs, source, fetchId, ct);
                _lastIngestedByVehicle[vehicleId] = new LastIngestedPing(
                    obs.Latitude.Value,
                    obs.Longitude.Value,
                    obs.Timestamp);

                seenVehicleIds.Add(vehicleId);
                lock (_stateLock)
                {
                    _activeVehicleIds.Add(vehicleId);
                }

                loggedItems.Add(new GpsApiFetchedItem
                {
                    VehicleId = vehicleId,
                    Latitude = obs.Latitude.Value,
                    Longitude = obs.Longitude.Value,
                    Speed = obs.Speed,
                    Heading = obs.Heading,
                    Accuracy = obs.Accuracy,
                    Timestamp = resolvedTs,
                    Status = "ingested"
                });

                updatedVehicles.Add(updated);
                ingestedCount++;
            }
            catch (ArgumentException)
            {
                invalidCount++;
            }
        }

        await TryPersistFetchLogAsync(new GpsApiFetchLog
        {
            FetchId = fetchId,
            Source = source,
            TargetHost = targetHost,
            HttpStatusCode = fetchResult.HttpStatusCode,
            Success = true,
            FetchedCount = fetchResult.Observations.Count,
            IngestedCount = ingestedCount,
            SkippedDuplicateCount = skippedDuplicateCount,
            InvalidCount = invalidCount,
            VehicleIds = seenVehicleIds.OrderBy(id => id, StringComparer.Ordinal).ToList(),
            Items = loggedItems,
            FetchedAt = polledAt
        }, ct);

        lock (_stateLock)
        {
            _successfulPolls++;
            _totalIngested += ingestedCount;
            _lastSuccessAt = polledAt;
            _lastError = null;
            _state = LiveFeedState.CONNECTED;
        }

        return new LiveSyncResultDto
        {
            Success = true,
            PolledAt = polledAt.ToString("O", CultureInfo.InvariantCulture),
            FetchedCount = fetchResult.Observations.Count,
            IngestedCount = ingestedCount,
            SkippedDuplicateCount = skippedDuplicateCount,
            InvalidCount = invalidCount,
            Vehicles = updatedVehicles
        };
    }

    private static List<ObservationRequestDto> OrderObservationsChronologically(IReadOnlyList<ObservationRequestDto> observations)
    {
        if (observations.Count <= 1) return [.. observations];

        return observations
            .Select((obs, index) => (
                Observation: obs,
                Index: index,
                ParsedTicks: !string.IsNullOrWhiteSpace(obs.Timestamp) &&
                             DateTimeOffset.TryParse(obs.Timestamp, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var dto)
                    ? dto.UtcTicks
                    : long.MaxValue))
            .OrderBy(x => x.ParsedTicks)
            .ThenBy(x => x.Index)
            .Select(x => x.Observation)
            .ToList();
    }

    private async Task TryPersistFetchLogAsync(GpsApiFetchLog log, CancellationToken ct)
    {
        try
        {
            await _fetchLogRepo.CreateAsync(log, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Failed to persist GPS API fetch log {FetchId}", log.FetchId);
        }
    }

    public async Task<LiveTrackingStatusDto> ResetAsync(CancellationToken ct = default)
    {
        await _ingestLock.WaitAsync(ct);
        try
        {
            _lastIngestedByVehicle.Clear();
            lock (_stateLock)
            {
                _activeVehicleIds.Clear();
            }

            await _trackingService.ResetTrackingAsync(null, ct);
            var snapshot = GetStatus();
            await BroadcastStatusAsync(snapshot, ct);
            return snapshot;
        }
        finally
        {
            _ingestLock.Release();
        }
    }

    public LiveTrackingStatusDto SetPollInterval(int seconds)
    {
        var config = _skyNavClient.GetConfigSummary();
        LiveTrackingStatusDto snapshot;
        lock (_stateLock)
        {
            _pollIntervalSeconds = Math.Clamp(seconds, 1, 300);
            snapshot = BuildStatusSnapshot(config);
        }

        _ = BroadcastStatusAsync(snapshot);
        return snapshot;
    }

    public LiveTrackingStatusDto GetStatus()
    {
        var config = _skyNavClient.GetConfigSummary();
        lock (_stateLock)
        {
            return BuildStatusSnapshot(config);
        }
    }

    public Task<List<VehicleUpdateDto>> GetActiveVehiclesAsync(CancellationToken ct = default) =>
        _trackingService.GetAllLatestLocationsAsync(ct);

    private LiveTrackingStatusDto BuildStatusSnapshot(SkyNavClientConfigSummary config)
    {
        var activeIds = _activeVehicleIds.OrderBy(id => id, StringComparer.Ordinal).ToList();
        return new LiveTrackingStatusDto
        {
            State = !config.IsConfigured && !_isPolling ? LiveFeedState.UNCONFIGURED : _state,
            IsConfigured = config.IsConfigured,
            IsPolling = _isPolling,
            Provider = "SkyNav GPS API v2",
            TargetHost = config.TargetHost,
            PollIntervalSeconds = _pollIntervalSeconds,
            TotalPolls = _totalPolls,
            SuccessfulPolls = _successfulPolls,
            FailedPolls = _failedPolls,
            TotalIngestedObservations = _totalIngested,
            ActiveVehicleCount = activeIds.Count,
            ActiveVehicleIds = activeIds,
            LastPollAt = _lastPollAt?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            LastSuccessAt = _lastSuccessAt?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            LastError = _lastError
        };
    }

    private async Task RunPollingLoopAsync(long generation, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                lock (_stateLock)
                {
                    if (generation != _pollingGeneration || !_isPolling)
                    {
                        return;
                    }
                }

                await SyncOnceAsync(ct);

                int delaySeconds;
                lock (_stateLock)
                {
                    if (generation != _pollingGeneration || !_isPolling)
                    {
                        return;
                    }
                    delaySeconds = _pollIntervalSeconds;
                }

                await Task.Delay(TimeSpan.FromSeconds(delaySeconds), ct);
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on stop/shutdown
        }
        catch (Exception ex)
        {
            _logger.LogError("Live polling loop terminated unexpectedly: {Error}", SanitizeErrorMessage(ex));
            lock (_stateLock)
            {
                if (generation == _pollingGeneration)
                {
                    _isPolling = false;
                    _state = LiveFeedState.ERROR;
                    _lastError = SanitizeErrorMessage(ex);
                }
            }
            await BroadcastStatusAsync();
        }
    }

    private async Task BroadcastStatusAsync(LiveTrackingStatusDto? snapshot = null, CancellationToken ct = default)
    {
        try
        {
            await _publisher.PublishLiveTrackingStatusAsync(snapshot ?? GetStatus(), ct);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Error broadcasting live tracking status");
        }
    }

    private static string SanitizeErrorMessage(Exception ex) =>
        ex switch
        {
            TaskCanceledException or TimeoutException => "Upstream SkyNav API request timed out.",
            HttpRequestException httpEx when httpEx.StatusCode.HasValue =>
                $"Upstream SkyNav API responded with HTTP {(int)httpEx.StatusCode.Value}.",
            HttpRequestException => "Unable to reach SkyNav API endpoint.",
            InvalidOperationException invEx => invEx.Message.Length > 200 ? invEx.Message[..200] : invEx.Message,
            _ => "Live GPS polling failed due to an unexpected error."
        };

    public void Dispose()
    {
        _pollingCts?.Cancel();
        _pollingCts?.Dispose();
        _ingestLock.Dispose();
    }
}
