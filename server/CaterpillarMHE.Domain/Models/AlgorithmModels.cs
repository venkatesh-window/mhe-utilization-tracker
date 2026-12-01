using CaterpillarMHE.Domain.Enums;

namespace CaterpillarMHE.Domain.Models;

public readonly record struct MetricPoint(double X, double Y);

public readonly record struct GeoCoordinate(double Latitude, double Longitude);

public sealed record RoadPoint(double Lat, double Lon, double X, double Y);

public sealed class RoadSegment
{
    public string SegmentId { get; init; } = string.Empty;
    public string RoadId { get; init; } = string.Empty;
    public string RoadName { get; init; } = string.Empty;
    public int SegmentIndex { get; init; }
    public RoadPoint StartPoint { get; init; } = new(0, 0, 0, 0);
    public RoadPoint EndPoint { get; init; } = new(0, 0, 0, 0);
    public double Length { get; init; }
    public double Heading { get; init; }
    public double Bearing { get; init; }
    public RoadDirectionality Directionality { get; init; } = RoadDirectionality.Bidirectional;
    public List<string> ConnectedRoads { get; init; } = [];
    public bool IsNoTruckZone { get; init; }
}

public sealed record SegmentProjection(
    MetricPoint ProjectedMetric,
    double DistanceMeters,
    double T,
    bool Clamped);

public sealed record RoadValidationResult(
    bool Valid,
    List<string> Errors,
    List<string> Warnings);

public sealed class KalmanFilteredState
{
    public double X { get; init; }
    public double Y { get; init; }
    public double Vx { get; init; }
    public double Vy { get; init; }
    public double Speed { get; init; }
    public double? Heading { get; init; }
    public double Latitude { get; init; }
    public double Longitude { get; init; }
    public double[][] Covariance { get; init; } = [];
    public double[] Innovation { get; init; } = new double[2];
    public double MahalanobisDistance { get; init; }
    public bool Accepted { get; init; }
    public double PositionUncertainty { get; init; }
    public TrackingStatus Status { get; init; }
    public int ConsecutiveMissed { get; init; }
    public long TimestampMs { get; init; }
}

public class RoadCandidate
{
    public string CandidateId { get; init; } = string.Empty;
    public string SegmentId { get; init; } = string.Empty;
    public string RoadId { get; init; } = string.Empty;
    public string RoadName { get; init; } = string.Empty;
    public int SegmentIndex { get; init; }
    public RoadDirectionality Directionality { get; init; }
    public double DistanceMeters { get; init; }
    public double RankingScore { get; init; }
    public MetricPoint ProjectedMetric { get; init; }
    public GeoCoordinate ProjectedGeo { get; init; }
    public double SegmentLength { get; init; }
    public double SegmentHeading { get; init; }
    public double? HeadingDelta { get; init; }
    public double T { get; init; }
    public bool Clamped { get; init; }
}

public sealed class ViterbiCandidate : RoadCandidate
{
    public double EmissionLogProb { get; init; }
    public double ViterbiScore { get; set; }
    public int? Backpointer { get; set; }

    public static ViterbiCandidate FromCandidate(RoadCandidate c, double emissionLogProb, double viterbiScore, int? backpointer)
    {
        return new ViterbiCandidate
        {
            CandidateId = c.CandidateId,
            SegmentId = c.SegmentId,
            RoadId = c.RoadId,
            RoadName = c.RoadName,
            SegmentIndex = c.SegmentIndex,
            Directionality = c.Directionality,
            DistanceMeters = c.DistanceMeters,
            RankingScore = c.RankingScore,
            ProjectedMetric = c.ProjectedMetric,
            ProjectedGeo = c.ProjectedGeo,
            SegmentLength = c.SegmentLength,
            SegmentHeading = c.SegmentHeading,
            HeadingDelta = c.HeadingDelta,
            T = c.T,
            Clamped = c.Clamped,
            EmissionLogProb = emissionLogProb,
            ViterbiScore = viterbiScore,
            Backpointer = backpointer
        };
    }
}

public sealed class SnappedPosition
{
    public double Latitude { get; init; }
    public double Longitude { get; init; }
    public string? SegmentId { get; init; }
    public double? T { get; init; }
    public string? RoadId { get; init; }
    public string? RoadName { get; init; }
    public double? Heading { get; init; }
    public double Speed { get; init; }
    public TrackingStatus TrackingStatus { get; init; }
    public double ConfidenceScore { get; init; }
    public bool IsSnapped { get; init; }
    public double? SnappedDistanceMeters { get; init; }
    public long TimestampMs { get; init; }
}
