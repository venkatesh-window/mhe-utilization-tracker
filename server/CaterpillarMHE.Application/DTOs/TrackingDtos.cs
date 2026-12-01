using System.Text.Json.Serialization;
using CaterpillarMHE.Domain.Entities;
using CaterpillarMHE.Domain.Enums;

namespace CaterpillarMHE.Application.DTOs;

public sealed record HealthResponseDto(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("system")] string System,
    [property: JsonPropertyName("timestamp")] string Timestamp);

public sealed record CreateRoadRequestDto
{
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    [JsonPropertyName("roadId")]
    public string RoadId { get; init; } = string.Empty;

    [JsonPropertyName("name")]
    public string? Name { get; init; }

    [JsonPropertyName("roadName")]
    public string RoadName { get; init; } = string.Empty;

    [JsonPropertyName("points")]
    public List<double[]> Points { get; init; } = [];

    [JsonPropertyName("directionality")]
    public RoadDirectionality Directionality { get; init; } = RoadDirectionality.Bidirectional;

    [JsonPropertyName("flowDirection")]
    public string? FlowDirection { get; init; }

    [JsonPropertyName("description")]
    public string? Description { get; init; }

    [JsonPropertyName("connectedRoads")]
    public List<string>? ConnectedRoads { get; init; }

    [JsonPropertyName("noTruckZone")]
    public NoTruckZone? NoTruckZone { get; init; }
}

public sealed record UpdateRoadRequestDto
{
    [JsonPropertyName("roadName")]
    public string? RoadName { get; init; }

    [JsonPropertyName("points")]
    public List<double[]>? Points { get; init; }

    [JsonPropertyName("directionality")]
    public RoadDirectionality? Directionality { get; init; }

    [JsonPropertyName("flowDirection")]
    public string? FlowDirection { get; init; }

    [JsonPropertyName("description")]
    public string? Description { get; init; }

    [JsonPropertyName("connectedRoads")]
    public List<string>? ConnectedRoads { get; init; }

    [JsonPropertyName("noTruckZone")]
    public NoTruckZone? NoTruckZone { get; init; }
}

public sealed record RoadDto
{
    [JsonPropertyName("id")]
    public string Id { get; init; } = string.Empty;

    [JsonPropertyName("roadId")]
    public string RoadId { get; init; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    [JsonPropertyName("roadName")]
    public string RoadName { get; init; } = string.Empty;

    [JsonPropertyName("points")]
    public List<double[]> Points { get; init; } = [];

    [JsonPropertyName("directionality")]
    public RoadDirectionality Directionality { get; init; }

    [JsonPropertyName("flowDirection")]
    public string? FlowDirection { get; init; }

    [JsonPropertyName("description")]
    public string? Description { get; init; }

    [JsonPropertyName("connectedRoads")]
    public List<string> ConnectedRoads { get; init; } = [];

    [JsonPropertyName("noTruckZone")]
    public NoTruckZone? NoTruckZone { get; init; }

    public static RoadDto FromEntity(Road road) => new()
    {
        Id = road.Id ?? road.RoadId,
        RoadId = road.RoadId,
        Name = road.Name ?? road.RoadName,
        RoadName = road.RoadName,
        Points = road.Points,
        Directionality = road.Directionality,
        FlowDirection = road.FlowDirection,
        Description = road.Description,
        ConnectedRoads = road.ConnectedRoads,
        NoTruckZone = road.NoTruckZone
    };
}

public sealed record ObservationRequestDto
{
    [JsonPropertyName("vehicleId")]
    public string? VehicleId { get; init; }

    [JsonPropertyName("latitude")]
    public double? Latitude { get; init; }

    [JsonPropertyName("longitude")]
    public double? Longitude { get; init; }

    [JsonPropertyName("speed")]
    public double? Speed { get; init; }

    [JsonPropertyName("heading")]
    public double? Heading { get; init; }

    [JsonPropertyName("accuracy")]
    public double? Accuracy { get; init; }

    [JsonPropertyName("timestamp")]
    public string? Timestamp { get; init; }
}

public sealed record VehicleUpdateDto
{
    [JsonPropertyName("vehicleId")]
    public string VehicleId { get; init; } = string.Empty;

    [JsonPropertyName("latitude")]
    public double Latitude { get; init; }

    [JsonPropertyName("longitude")]
    public double Longitude { get; init; }

    [JsonPropertyName("rawLatitude")]
    public double? RawLatitude { get; init; }

    [JsonPropertyName("rawLongitude")]
    public double? RawLongitude { get; init; }

    [JsonPropertyName("roadId")]
    public string? RoadId { get; init; }

    [JsonPropertyName("roadName")]
    public string? RoadName { get; init; }

    [JsonPropertyName("heading")]
    public double? Heading { get; init; }

    [JsonPropertyName("speed")]
    public double Speed { get; init; }

    [JsonPropertyName("trackingStatus")]
    public TrackingStatus TrackingStatus { get; init; }

    [JsonPropertyName("confidenceScore")]
    public double ConfidenceScore { get; init; }

    [JsonPropertyName("isSnapped")]
    public bool IsSnapped { get; init; }

    [JsonPropertyName("timestamp")]
    public string Timestamp { get; init; } = string.Empty;

    [JsonPropertyName("roadPath")]
    public List<double[]>? RoadPath { get; init; }
}

public sealed record TrajectoryPointDto
{
    [JsonPropertyName("latitude")]
    public double Latitude { get; init; }

    [JsonPropertyName("longitude")]
    public double Longitude { get; init; }

    [JsonPropertyName("rawLatitude")]
    public double? RawLatitude { get; init; }

    [JsonPropertyName("rawLongitude")]
    public double? RawLongitude { get; init; }

    [JsonPropertyName("roadId")]
    public string? RoadId { get; init; }

    [JsonPropertyName("roadName")]
    public string? RoadName { get; init; }

    [JsonPropertyName("heading")]
    public double? Heading { get; init; }

    [JsonPropertyName("speed")]
    public double Speed { get; init; }

    [JsonPropertyName("trackingStatus")]
    public TrackingStatus TrackingStatus { get; init; }

    [JsonPropertyName("confidenceScore")]
    public double ConfidenceScore { get; init; }

    [JsonPropertyName("isSnapped")]
    public bool IsSnapped { get; init; }

    [JsonPropertyName("timestamp")]
    public string Timestamp { get; init; } = string.Empty;

    [JsonPropertyName("roadPath")]
    public List<double[]>? RoadPath { get; init; }
}

public sealed record VehicleHistoryResponseDto(
    [property: JsonPropertyName("vehicleId")] string VehicleId,
    [property: JsonPropertyName("count")] int Count,
    [property: JsonPropertyName("trajectory")] List<TrajectoryPointDto> Trajectory);

public sealed record CoordinateLogEntryDto
{
    [JsonPropertyName("vehicleId")]
    public string VehicleId { get; init; } = string.Empty;

    [JsonPropertyName("latitude")]
    public double Latitude { get; init; }

    [JsonPropertyName("longitude")]
    public double Longitude { get; init; }

    [JsonPropertyName("rawLatitude")]
    public double? RawLatitude { get; init; }

    [JsonPropertyName("rawLongitude")]
    public double? RawLongitude { get; init; }

    [JsonPropertyName("roadId")]
    public string? RoadId { get; init; }

    [JsonPropertyName("roadName")]
    public string? RoadName { get; init; }

    [JsonPropertyName("heading")]
    public double? Heading { get; init; }

    [JsonPropertyName("speed")]
    public double Speed { get; init; }

    [JsonPropertyName("trackingStatus")]
    public TrackingStatus TrackingStatus { get; init; }

    [JsonPropertyName("confidenceScore")]
    public double ConfidenceScore { get; init; }

    [JsonPropertyName("isSnapped")]
    public bool IsSnapped { get; init; }

    [JsonPropertyName("timestamp")]
    public string Timestamp { get; init; } = string.Empty;

    [JsonPropertyName("loggedAt")]
    public string LoggedAt { get; init; } = string.Empty;
}

public sealed record CoordinateLogsResponseDto(
    [property: JsonPropertyName("database")] string Database,
    [property: JsonPropertyName("count")] int Count,
    [property: JsonPropertyName("logs")] List<CoordinateLogEntryDto> Logs);

public sealed record LiveTrackingStartRequestDto
{
    [JsonPropertyName("pollIntervalSeconds")]
    public int? PollIntervalSeconds { get; init; }
}

public sealed record LivePollIntervalRequestDto
{
    [JsonPropertyName("pollIntervalSeconds")]
    public int PollIntervalSeconds { get; init; }
}

public sealed record LiveTrackingStatusDto
{
    [JsonPropertyName("state")]
    public LiveFeedState State { get; init; }

    [JsonPropertyName("isConfigured")]
    public bool IsConfigured { get; init; }

    [JsonPropertyName("isPolling")]
    public bool IsPolling { get; init; }

    [JsonPropertyName("provider")]
    public string Provider { get; init; } = "SkyNav GPS API v2";

    [JsonPropertyName("targetHost")]
    public string? TargetHost { get; init; }

    [JsonPropertyName("pollIntervalSeconds")]
    public int PollIntervalSeconds { get; init; }

    [JsonPropertyName("totalPolls")]
    public long TotalPolls { get; init; }

    [JsonPropertyName("successfulPolls")]
    public long SuccessfulPolls { get; init; }

    [JsonPropertyName("failedPolls")]
    public long FailedPolls { get; init; }

    [JsonPropertyName("totalIngestedObservations")]
    public long TotalIngestedObservations { get; init; }

    [JsonPropertyName("activeVehicleCount")]
    public int ActiveVehicleCount { get; init; }

    [JsonPropertyName("activeVehicleIds")]
    public List<string> ActiveVehicleIds { get; init; } = [];

    [JsonPropertyName("lastPollAt")]
    public string? LastPollAt { get; init; }

    [JsonPropertyName("lastSuccessAt")]
    public string? LastSuccessAt { get; init; }

    [JsonPropertyName("lastError")]
    public string? LastError { get; init; }
}

public sealed record LiveSyncResultDto
{
    [JsonPropertyName("success")]
    public bool Success { get; init; }

    [JsonPropertyName("polledAt")]
    public string PolledAt { get; init; } = string.Empty;

    [JsonPropertyName("fetchedCount")]
    public int FetchedCount { get; init; }

    [JsonPropertyName("ingestedCount")]
    public int IngestedCount { get; init; }

    [JsonPropertyName("skippedDuplicateCount")]
    public int SkippedDuplicateCount { get; init; }

    [JsonPropertyName("invalidCount")]
    public int InvalidCount { get; init; }

    [JsonPropertyName("error")]
    public string? Error { get; init; }

    [JsonPropertyName("vehicles")]
    public List<VehicleUpdateDto> Vehicles { get; init; } = [];
}

public sealed record SkyNavClientConfigSummary(
    bool IsConfigured,
    string? TargetHost,
    int PollIntervalSeconds,
    string? ValidationError);

public sealed record SkyNavFetchResult(
    IReadOnlyList<ObservationRequestDto> Observations,
    int InvalidCount,
    string? UpstreamError = null,
    int? HttpStatusCode = null);

public sealed record VehicleObservationStats(
    string VehicleId,
    int TotalCount,
    int DistinctCount,
    DateTime? LatestTimestamp,
    double? LatestLatitude,
    double? LatestLongitude);

public sealed record VehicleHistoryStats(
    string VehicleId,
    int Count,
    DateTime? LatestTimestamp);

public sealed record VehicleCatalogEntryDto
{
    [JsonPropertyName("vehicleId")]
    public string VehicleId { get; init; } = string.Empty;

    [JsonPropertyName("roadId")]
    public string? RoadId { get; init; }

    [JsonPropertyName("roadName")]
    public string? RoadName { get; init; }

    [JsonPropertyName("trackingStatus")]
    public TrackingStatus? TrackingStatus { get; init; }

    [JsonPropertyName("latitude")]
    public double? Latitude { get; init; }

    [JsonPropertyName("longitude")]
    public double? Longitude { get; init; }

    [JsonPropertyName("rawLatitude")]
    public double? RawLatitude { get; init; }

    [JsonPropertyName("rawLongitude")]
    public double? RawLongitude { get; init; }

    [JsonPropertyName("speed")]
    public double? Speed { get; init; }

    [JsonPropertyName("observationCount")]
    public int ObservationCount { get; init; }

    [JsonPropertyName("distinctObservationCount")]
    public int DistinctObservationCount { get; init; }

    [JsonPropertyName("historyCount")]
    public int HistoryCount { get; init; }

    [JsonPropertyName("lastUpdatedAt")]
    public string? LastUpdatedAt { get; init; }
}

public sealed record RawGpsPointDto
{
    [JsonPropertyName("latitude")]
    public double Latitude { get; init; }

    [JsonPropertyName("longitude")]
    public double Longitude { get; init; }

    [JsonPropertyName("speed")]
    public double? Speed { get; init; }

    [JsonPropertyName("heading")]
    public double? Heading { get; init; }

    [JsonPropertyName("accuracy")]
    public double? Accuracy { get; init; }

    [JsonPropertyName("source")]
    public string? Source { get; init; }

    [JsonPropertyName("timestamp")]
    public string Timestamp { get; init; } = string.Empty;

    [JsonPropertyName("fetchedAt")]
    public string? FetchedAt { get; init; }
}

public sealed record VehiclePathResponseDto
{
    [JsonPropertyName("vehicleId")]
    public string VehicleId { get; init; } = string.Empty;

    [JsonPropertyName("database")]
    public string Database { get; init; } = string.Empty;

    [JsonPropertyName("latestState")]
    public VehicleUpdateDto? LatestState { get; init; }

    [JsonPropertyName("totalLoggedObservations")]
    public int TotalLoggedObservations { get; init; }

    [JsonPropertyName("rawPointCount")]
    public int RawPointCount { get; init; }

    [JsonPropertyName("correctedStepCount")]
    public int CorrectedStepCount { get; init; }

    [JsonPropertyName("rawPoints")]
    public List<RawGpsPointDto> RawPoints { get; init; } = [];

    [JsonPropertyName("correctedPath")]
    public List<double[]> CorrectedPath { get; init; } = [];

    [JsonPropertyName("correctedPoints")]
    public List<TrajectoryPointDto> CorrectedPoints { get; init; } = [];
}

public sealed record GpsApiFetchLogDto
{
    [JsonPropertyName("fetchId")]
    public string FetchId { get; init; } = string.Empty;

    [JsonPropertyName("source")]
    public string Source { get; init; } = string.Empty;

    [JsonPropertyName("targetHost")]
    public string? TargetHost { get; init; }

    [JsonPropertyName("httpStatusCode")]
    public int? HttpStatusCode { get; init; }

    [JsonPropertyName("success")]
    public bool Success { get; init; }

    [JsonPropertyName("fetchedCount")]
    public int FetchedCount { get; init; }

    [JsonPropertyName("ingestedCount")]
    public int IngestedCount { get; init; }

    [JsonPropertyName("skippedDuplicateCount")]
    public int SkippedDuplicateCount { get; init; }

    [JsonPropertyName("invalidCount")]
    public int InvalidCount { get; init; }

    [JsonPropertyName("vehicleIds")]
    public List<string> VehicleIds { get; init; } = [];

    [JsonPropertyName("items")]
    public List<GpsApiFetchedItem> Items { get; init; } = [];

    [JsonPropertyName("error")]
    public string? Error { get; init; }

    [JsonPropertyName("fetchedAt")]
    public string FetchedAt { get; init; } = string.Empty;
}

public sealed record ApiFetchLogsResponseDto(
    [property: JsonPropertyName("database")] string Database,
    [property: JsonPropertyName("count")] int Count,
    [property: JsonPropertyName("logs")] List<GpsApiFetchLogDto> Logs);

public sealed record TrackingResetEventDto(
    [property: JsonPropertyName("vehicleId")] string? VehicleId);

public sealed record HubAckDto<T>(
    [property: JsonPropertyName("success")] bool Success,
    [property: JsonPropertyName("data")] T? Data = default,
    [property: JsonPropertyName("error")] string? Error = null);
