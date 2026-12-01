using CaterpillarMHE.Domain.Enums;
using CaterpillarMHE.Domain.Models;

namespace CaterpillarMHE.Application.Algorithms;

/// <summary>
/// Road Candidate Generation: Identifies top-K candidate road segments for a Kalman-filtered vehicle state.
/// </summary>
public static class RoadCandidateGenerator
{
    public static List<RoadCandidate> GenerateRoadCandidates(
        KalmanFilteredState? filteredState,
        RoadNetworkGraph? roadGraph,
        int topK = 5,
        double baseRadius = 40.0,
        SnappedPosition? previousCandidate = null,
        CoordinateTransform? transform = null)
    {
        transform ??= CoordinateTransform.Default;

        if (filteredState is null || roadGraph is null || !roadGraph.IsBuilt)
        {
            return [];
        }

        double uncertainty = filteredState.PositionUncertainty > 0 ? filteredState.PositionUncertainty : 5.0;
        double dynamicRadius = Math.Max(baseRadius, Math.Min(120.0, uncertainty * 3.5));

        var nearbySegments = roadGraph.FindSegmentsNear(filteredState.X, filteredState.Y, dynamicRadius);
        if (nearbySegments.Count == 0)
        {
            var fallbackSegments = roadGraph.FindSegmentsNear(filteredState.X, filteredState.Y, dynamicRadius * 2.0);
            if (fallbackSegments.Count == 0)
            {
                return [];
            }
            return EvaluateCandidates(filteredState, fallbackSegments, topK, previousCandidate, transform);
        }

        return EvaluateCandidates(filteredState, nearbySegments, topK, previousCandidate, transform);
    }

    private static List<RoadCandidate> EvaluateCandidates(
        KalmanFilteredState filteredState,
        List<RoadSegment> segments,
        int topK,
        SnappedPosition? prevCandidate,
        CoordinateTransform transform)
    {
        var point = new MetricPoint(filteredState.X, filteredState.Y);
        double? vehicleHeading = filteredState.Heading;
        var candidates = new List<RoadCandidate>(segments.Count);

        foreach (var seg in segments)
        {
            var proj = RoadGeometry.ProjectPointToSegment(
                point,
                new MetricPoint(seg.StartPoint.X, seg.StartPoint.Y),
                new MetricPoint(seg.EndPoint.X, seg.EndPoint.Y));
            var geo = transform.MetricToGeo(proj.ProjectedMetric.X, proj.ProjectedMetric.Y);

            double? headingDelta = null;
            double headingPenalty = 0.0;

            if (vehicleHeading.HasValue && filteredState.Speed > 0.5)
            {
                double segHeading = seg.Heading;
                double diff = Math.Abs(vehicleHeading.Value - segHeading);
                if (diff > 180.0) diff = 360.0 - diff;

                if (seg.Directionality == RoadDirectionality.Bidirectional)
                {
                    double reverseDiff = Math.Abs(diff - 180.0);
                    headingDelta = Math.Min(diff, reverseDiff);
                }
                else
                {
                    headingDelta = diff;
                    if (diff > 90.0)
                    {
                        headingPenalty = 15.0;
                    }
                }
            }

            double continuityBonus = 0.0;
            if (prevCandidate is not null && prevCandidate.RoadId == seg.RoadId)
            {
                continuityBonus = -2.0;
            }

            double rankingScore = proj.DistanceMeters + headingPenalty + continuityBonus;

            candidates.Add(new RoadCandidate
            {
                CandidateId = seg.SegmentId,
                SegmentId = seg.SegmentId,
                RoadId = seg.RoadId,
                RoadName = seg.RoadName,
                SegmentIndex = seg.SegmentIndex,
                Directionality = seg.Directionality,
                DistanceMeters = proj.DistanceMeters,
                RankingScore = rankingScore,
                ProjectedMetric = proj.ProjectedMetric,
                ProjectedGeo = geo,
                SegmentLength = seg.Length,
                SegmentHeading = seg.Heading,
                HeadingDelta = headingDelta,
                T = proj.T,
                Clamped = proj.Clamped
            });
        }

        candidates.Sort((a, b) => a.RankingScore.CompareTo(b.RankingScore));
        return candidates.Count > topK ? candidates.GetRange(0, topK) : candidates;
    }
}
