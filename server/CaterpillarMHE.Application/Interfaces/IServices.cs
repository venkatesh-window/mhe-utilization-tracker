using CaterpillarMHE.Application.Algorithms;
using CaterpillarMHE.Application.DTOs;
using CaterpillarMHE.Domain.Entities;

namespace CaterpillarMHE.Application.Interfaces;

public interface IRoadRepository
{
    Task<List<Road>> GetAllSortedAsync(CancellationToken ct = default);
    Task<Road?> GetByRoadIdAsync(string roadId, CancellationToken ct = default);
    Task<Road> CreateAsync(Road road, CancellationToken ct = default);
    Task<Road> UpsertByRoadIdAsync(Road road, CancellationToken ct = default);
    Task<Road?> UpdateByRoadIdAsync(string roadId, Road updated, CancellationToken ct = default);
    Task<bool> DeleteByRoadIdAsync(string roadId, CancellationToken ct = default);
    Task DeleteAllAsync(CancellationToken ct = default);
}

public interface IGpsObservationRepository
{
    Task CreateAsync(GpsObservation observation, CancellationToken ct = default);
    Task<List<GpsObservation>> GetByVehicleIdAsync(string vehicleId, int limit = 1000, bool excludeDuplicates = false, CancellationToken ct = default);
    Task<int> CountByVehicleIdAsync(string vehicleId, CancellationToken ct = default);
    Task<List<VehicleObservationStats>> GetVehicleStatsAsync(CancellationToken ct = default);
    Task DeleteByVehicleIdAsync(string? vehicleId, CancellationToken ct = default);
}

public interface IVehicleStateRepository
{
    Task<VehicleState?> GetByVehicleIdAsync(string vehicleId, CancellationToken ct = default);
    Task<List<VehicleState>> GetAllAsync(CancellationToken ct = default);
    Task<VehicleState> UpsertAsync(VehicleState state, CancellationToken ct = default);
    Task DeleteByVehicleIdAsync(string? vehicleId, CancellationToken ct = default);
}

public interface ITrackingHistoryRepository
{
    Task CreateAsync(TrackingHistory history, CancellationToken ct = default);
    Task<List<TrackingHistory>> GetByVehicleIdAsync(string vehicleId, int limit = 500, CancellationToken ct = default);
    Task<List<TrackingHistory>> GetRecentAsync(string? vehicleId = null, int limit = 200, CancellationToken ct = default);
    Task<List<VehicleHistoryStats>> GetVehicleStatsAsync(CancellationToken ct = default);
    Task DeleteByVehicleIdAsync(string? vehicleId, CancellationToken ct = default);
}

public interface IGpsApiFetchLogRepository
{
    Task CreateAsync(GpsApiFetchLog log, CancellationToken ct = default);
    Task<List<GpsApiFetchLog>> GetRecentAsync(string? vehicleId = null, int limit = 50, CancellationToken ct = default);
    Task DeleteAllAsync(CancellationToken ct = default);
}

public interface IFacilityDataProvider
{
    Task<List<Road>> LoadSeedRoadsAsync(CancellationToken ct = default);
    Task<FacilityLandmarksDataset> LoadLandmarksAsync(CancellationToken ct = default);
}

public interface ITrackingNotificationPublisher
{
    Task PublishRoadsUpdatedAsync(List<RoadDto> roads, CancellationToken ct = default);
    Task PublishLiveTrackingStatusAsync(LiveTrackingStatusDto status, CancellationToken ct = default);
    Task PublishVehicleUpdateAsync(VehicleUpdateDto update, CancellationToken ct = default);
    Task PublishTrackingResetAsync(string? vehicleId, CancellationToken ct = default);
}

public interface IRoadNetworkService
{
    Task InitializeAsync(CancellationToken ct = default);
    Task<List<RoadDto>> GetAllRoadsAsync(CancellationToken ct = default);
    Task<RoadDto?> GetRoadByIdAsync(string roadId, CancellationToken ct = default);
    Task<RoadDto> CreateRoadAsync(CreateRoadRequestDto request, CancellationToken ct = default);
    Task<RoadDto> UpdateRoadAsync(string roadId, UpdateRoadRequestDto request, CancellationToken ct = default);
    Task DeleteRoadAsync(string roadId, CancellationToken ct = default);
    Task<FacilityLandmarksDataset> GetLandmarksAsync(CancellationToken ct = default);
    RoadNetworkGraph GetGraph();
}

public interface IVehicleTrackingService
{
    Task<VehicleUpdateDto> ProcessObservationAsync(ObservationRequestDto observation, CancellationToken ct = default);
    Task<VehicleUpdateDto> ProcessObservationAsync(ObservationRequestDto observation, string? source, string? fetchId, CancellationToken ct = default);
    Task LogDuplicateObservationAsync(ObservationRequestDto observation, string source, string fetchId, DateTime fetchedAt, CancellationToken ct = default);
    Task<VehicleUpdateDto?> GetLatestLocationAsync(string vehicleId, CancellationToken ct = default);
    Task<List<VehicleUpdateDto>> GetAllLatestLocationsAsync(CancellationToken ct = default);
    Task<List<VehicleCatalogEntryDto>> GetVehicleCatalogAsync(CancellationToken ct = default);
    Task<VehiclePathResponseDto> GetVehiclePathAsync(string vehicleId, int limit = 1000, CancellationToken ct = default);
    Task<List<TrajectoryPointDto>> GetTrajectoryHistoryAsync(string vehicleId, int limit = 500, CancellationToken ct = default);
    Task<List<GpsObservation>> GetRawObservationsAsync(string vehicleId, int limit = 500, bool excludeDuplicates = false, CancellationToken ct = default);
    Task<List<CoordinateLogEntryDto>> GetCoordinateLogsAsync(string? vehicleId = null, int limit = 200, CancellationToken ct = default);
    Task<List<GpsApiFetchLogDto>> GetApiFetchLogsAsync(string? vehicleId = null, int limit = 50, CancellationToken ct = default);
    Task ResetTrackingAsync(string? vehicleId = null, CancellationToken ct = default);
}

public interface ISkyNavGpsClient
{
    SkyNavClientConfigSummary GetConfigSummary();
    Task<SkyNavFetchResult> FetchLiveObservationsAsync(CancellationToken ct = default);
    SkyNavFetchResult ParseExternalPayload(string rawJson);
}

public interface ILiveTrackingService
{
    Task<LiveTrackingStatusDto> StartAsync(int? pollIntervalSeconds = null, CancellationToken ct = default);
    LiveTrackingStatusDto Stop();
    Task<LiveSyncResultDto> SyncOnceAsync(CancellationToken ct = default);
    Task<LiveSyncResultDto> IngestExternalPayloadAsync(string rawJson, CancellationToken ct = default);
    Task<LiveTrackingStatusDto> ResetAsync(CancellationToken ct = default);
    LiveTrackingStatusDto SetPollInterval(int seconds);
    LiveTrackingStatusDto GetStatus();
    Task<List<VehicleUpdateDto>> GetActiveVehiclesAsync(CancellationToken ct = default);
}
