using System.Text.Json.Serialization;

namespace CaterpillarMHE.Domain.Entities;

public class FacilityLandmark
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("shortName")]
    public string ShortName { get; set; } = string.Empty;

    [JsonPropertyName("category")]
    public string Category { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("coordinates")]
    public double[] Coordinates { get; set; } = [];

    [JsonPropertyName("badgeColor")]
    public string BadgeColor { get; set; } = string.Empty;

    [JsonPropertyName("textColor")]
    public string TextColor { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;
}

public class FacilityGate
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("coordinates")]
    public double[] Coordinates { get; set; } = [];

    [JsonPropertyName("hasOfficer")]
    public bool HasOfficer { get; set; }
}

public class FacilityLandmarksDataset
{
    [JsonPropertyName("facility")]
    public string Facility { get; set; } = string.Empty;

    [JsonPropertyName("center")]
    public double[] Center { get; set; } = [];

    [JsonPropertyName("landmarks")]
    public List<FacilityLandmark> Landmarks { get; set; } = [];

    [JsonPropertyName("gates")]
    public List<FacilityGate> Gates { get; set; } = [];
}
