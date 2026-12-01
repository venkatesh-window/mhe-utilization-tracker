using System.Text.Json.Serialization;
using CaterpillarMHE.Domain.Enums;

namespace CaterpillarMHE.Domain.Entities;

public class GpsObservation
{
    [JsonIgnore]
    public string? ObjectId { get; set; }

    [JsonPropertyName("vehicleId")]
    public string VehicleId { get; set; } = string.Empty;

    [JsonPropertyName("latitude")]
    public double Latitude { get; set; }

    [JsonPropertyName("longitude")]
    public double Longitude { get; set; }

    [JsonPropertyName("timestamp")]
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;

    [JsonPropertyName("speed")]
    public double? Speed { get; set; }

    [JsonPropertyName("heading")]
    public double? Heading { get; set; }

    [JsonPropertyName("accuracy")]
    public double? Accuracy { get; set; }

    [JsonPropertyName("source")]
    public string? Source { get; set; }

    [JsonPropertyName("fetchId")]
    public string? FetchId { get; set; }

    [JsonPropertyName("fetchedAt")]
    public DateTime? FetchedAt { get; set; }

    [JsonPropertyName("isDuplicate")]
    public bool IsDuplicate { get; set; }

    [JsonPropertyName("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [JsonPropertyName("updatedAt")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public class VehicleState
{
    [JsonIgnore]
    public string? ObjectId { get; set; }

    public string VehicleId { get; set; } = string.Empty;
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public double? RawLatitude { get; set; }
    public double? RawLongitude { get; set; }
    public string? RoadId { get; set; }
    public string? RoadName { get; set; }
    public double? Heading { get; set; }
    public double Speed { get; set; }
    public TrackingStatus TrackingStatus { get; set; } = TrackingStatus.LIVE;
    public double ConfidenceScore { get; set; } = 1.0;
    public bool IsSnapped { get; set; } = true;
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public class TrackingHistory
{
    [JsonIgnore]
    public string? ObjectId { get; set; }

    public string VehicleId { get; set; } = string.Empty;
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public double? RawLatitude { get; set; }
    public double? RawLongitude { get; set; }
    public string? RoadId { get; set; }
    public string? RoadName { get; set; }
    public string? SegmentId { get; set; }
    public List<double[]>? RoadPath { get; set; }
    public double? Heading { get; set; }
    public double Speed { get; set; }
    public TrackingStatus TrackingStatus { get; set; } = TrackingStatus.LIVE;
    public double ConfidenceScore { get; set; } = 1.0;
    public bool IsSnapped { get; set; } = true;
    public string? Source { get; set; }
    public string? FetchId { get; set; }
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public class GpsApiFetchedItem
{
    [JsonPropertyName("vehicleId")]
    public string VehicleId { get; set; } = string.Empty;

    [JsonPropertyName("latitude")]
    public double Latitude { get; set; }

    [JsonPropertyName("longitude")]
    public double Longitude { get; set; }

    [JsonPropertyName("speed")]
    public double? Speed { get; set; }

    [JsonPropertyName("heading")]
    public double? Heading { get; set; }

    [JsonPropertyName("accuracy")]
    public double? Accuracy { get; set; }

    [JsonPropertyName("timestamp")]
    public string Timestamp { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; set; } = "ingested";
}

public class GpsApiFetchLog
{
    [JsonIgnore]
    public string? ObjectId { get; set; }

    [JsonPropertyName("fetchId")]
    public string FetchId { get; set; } = string.Empty;

    [JsonPropertyName("source")]
    public string Source { get; set; } = "skynav_api";

    [JsonPropertyName("targetHost")]
    public string? TargetHost { get; set; }

    [JsonPropertyName("httpStatusCode")]
    public int? HttpStatusCode { get; set; }

    [JsonPropertyName("success")]
    public bool Success { get; set; }

    [JsonPropertyName("fetchedCount")]
    public int FetchedCount { get; set; }

    [JsonPropertyName("ingestedCount")]
    public int IngestedCount { get; set; }

    [JsonPropertyName("skippedDuplicateCount")]
    public int SkippedDuplicateCount { get; set; }

    [JsonPropertyName("invalidCount")]
    public int InvalidCount { get; set; }

    [JsonPropertyName("vehicleIds")]
    public List<string> VehicleIds { get; set; } = [];

    [JsonPropertyName("items")]
    public List<GpsApiFetchedItem> Items { get; set; } = [];

    [JsonPropertyName("error")]
    public string? Error { get; set; }

    [JsonPropertyName("fetchedAt")]
    public DateTime FetchedAt { get; set; } = DateTime.UtcNow;
}
