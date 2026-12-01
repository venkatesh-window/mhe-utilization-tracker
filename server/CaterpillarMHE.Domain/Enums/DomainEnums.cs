using System.Text.Json.Serialization;

namespace CaterpillarMHE.Domain.Enums;

[JsonConverter(typeof(JsonStringEnumConverter<RoadDirectionality>))]
public enum RoadDirectionality
{
    [JsonStringEnumMemberName("oneway")]
    Oneway,

    [JsonStringEnumMemberName("bidirectional")]
    Bidirectional
}

[JsonConverter(typeof(JsonStringEnumConverter<TrackingStatus>))]
public enum TrackingStatus
{
    LIVE,
    PREDICTED,
    STALE
}

[JsonConverter(typeof(JsonStringEnumConverter<LiveFeedState>))]
public enum LiveFeedState
{
    UNCONFIGURED,
    STOPPED,
    POLLING,
    CONNECTED,
    ERROR
}
