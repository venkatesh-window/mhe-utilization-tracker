using System.Text.Json.Serialization;
using CaterpillarMHE.Domain.Enums;

namespace CaterpillarMHE.Domain.Entities;

public class NoTruckZone
{
    [JsonPropertyName("startCoords")]
    public double[] StartCoords { get; set; } = [];

    [JsonPropertyName("endCoords")]
    public double[] EndCoords { get; set; } = [];

    [JsonPropertyName("label")]
    public string Label { get; set; } = "NO TRUCK ZONE";
}

public class Road
{
    [JsonIgnore]
    public string? ObjectId { get; set; }

    [JsonPropertyName("id")]
    public string? Id { get; set; }

    [JsonPropertyName("roadId")]
    public string RoadId { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("roadName")]
    public string RoadName { get; set; } = string.Empty;

    [JsonPropertyName("points")]
    public List<double[]> Points { get; set; } = [];

    [JsonPropertyName("directionality")]
    public RoadDirectionality Directionality { get; set; } = RoadDirectionality.Bidirectional;

    [JsonPropertyName("flowDirection")]
    public string? FlowDirection { get; set; }

    [JsonPropertyName("description")]
    public string? Description { get; set; }

    [JsonPropertyName("connectedRoads")]
    public List<string> ConnectedRoads { get; set; } = [];

    [JsonPropertyName("noTruckZone")]
    public NoTruckZone? NoTruckZone { get; set; }

    [JsonPropertyName("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [JsonPropertyName("updatedAt")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
