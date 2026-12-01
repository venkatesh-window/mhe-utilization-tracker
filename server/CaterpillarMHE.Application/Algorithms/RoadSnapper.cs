using CaterpillarMHE.Domain.Enums;
using CaterpillarMHE.Domain.Models;

namespace CaterpillarMHE.Application.Algorithms;

/// <summary>
/// Road Snapper &amp; Final Position Estimation + Tracking Confidence Evaluation.
/// </summary>
public static class RoadSnapper
{
    public static SnappedPosition SnapToRoad(
        KalmanFilteredState filteredState,
        RoadCandidate? selectedCandidate,
        RoadNetworkGraph roadGraph,
        SnappedPosition? lastConfirmedPosition = null,
        double maxSnapDistance = 35.0,
        CoordinateTransform? transform = null)
    {
        transform ??= CoordinateTransform.Default;

        if (selectedCandidate is null)
        {
            if (lastConfirmedPosition is not null)
            {
                return new SnappedPosition
                {
                    Latitude = lastConfirmedPosition.Latitude,
                    Longitude = lastConfirmedPosition.Longitude,
                    SegmentId = lastConfirmedPosition.SegmentId,
                    T = lastConfirmedPosition.T,
                    RoadId = lastConfirmedPosition.RoadId,
                    RoadName = lastConfirmedPosition.RoadName,
                    Heading = lastConfirmedPosition.Heading,
                    Speed = filteredState.Speed,
                    TrackingStatus = TrackingStatus.PREDICTED,
                    ConfidenceScore = 0.2,
                    IsSnapped = false,
                    SnappedDistanceMeters = null,
                    TimestampMs = filteredState.TimestampMs
                };
            }

            return new SnappedPosition
            {
                Latitude = filteredState.Latitude,
                Longitude = filteredState.Longitude,
                SegmentId = null,
                T = null,
                RoadId = null,
                RoadName = null,
                Heading = filteredState.Heading,
                Speed = filteredState.Speed,
                TrackingStatus = TrackingStatus.PREDICTED,
                ConfidenceScore = 0.1,
                IsSnapped = false,
                SnappedDistanceMeters = null,
                TimestampMs = filteredState.TimestampMs
            };
        }

        if (selectedCandidate.DistanceMeters > maxSnapDistance)
        {
            return new SnappedPosition
            {
                Latitude = lastConfirmedPosition is not null ? lastConfirmedPosition.Latitude : filteredState.Latitude,
                Longitude = lastConfirmedPosition is not null ? lastConfirmedPosition.Longitude : filteredState.Longitude,
                SegmentId = lastConfirmedPosition?.SegmentId,
                T = lastConfirmedPosition?.T,
                RoadId = lastConfirmedPosition?.RoadId,
                RoadName = lastConfirmedPosition?.RoadName,
                Heading = filteredState.Heading,
                Speed = filteredState.Speed,
                TrackingStatus = TrackingStatus.PREDICTED,
                ConfidenceScore = 0.3,
                IsSnapped = false,
                SnappedDistanceMeters = selectedCandidate.DistanceMeters,
                TimestampMs = filteredState.TimestampMs
            };
        }

        var seg = roadGraph.GetSegment(selectedCandidate.SegmentId);
        var point = new MetricPoint(filteredState.X, filteredState.Y);
        SegmentProjection? proj = seg is not null
            ? RoadGeometry.ProjectPointToSegment(
                point,
                new MetricPoint(seg.StartPoint.X, seg.StartPoint.Y),
                new MetricPoint(seg.EndPoint.X, seg.EndPoint.Y))
            : null;

        var snappedMetric = proj is not null ? proj.ProjectedMetric : selectedCandidate.ProjectedMetric;
        var snappedGeo = transform.MetricToGeo(snappedMetric.X, snappedMetric.Y);

        double? resolvedHeading = filteredState.Heading;
        if (seg is not null)
        {
            double segHeading = seg.Heading;
            if (filteredState.Heading.HasValue)
            {
                double diff = Math.Abs(filteredState.Heading.Value - segHeading);
                if (diff > 180.0) diff = 360.0 - diff;

                resolvedHeading = seg.Directionality == RoadDirectionality.Bidirectional
                    ? (diff > 90.0 ? (segHeading + 180.0) % 360.0 : segHeading)
                    : segHeading;
            }
            else
            {
                resolvedHeading = segHeading;
            }
        }

        TrackingStatus trackingStatus = filteredState.Status;
        if (filteredState.ConsecutiveMissed > 0)
        {
            trackingStatus = filteredState.ConsecutiveMissed < 5
                ? TrackingStatus.PREDICTED
                : TrackingStatus.STALE;
        }

        double distancePenalty = Math.Min(1.0, selectedCandidate.DistanceMeters / 20.0);
        double uncertainty = filteredState.PositionUncertainty > 0 ? filteredState.PositionUncertainty : 3.0;
        double uncertaintyPenalty = Math.Min(1.0, uncertainty / 15.0);
        double confidenceScore = Math.Max(0.05, 1.0 - (0.6 * distancePenalty + 0.4 * uncertaintyPenalty));

        return new SnappedPosition
        {
            Latitude = snappedGeo.Latitude,
            Longitude = snappedGeo.Longitude,
            SegmentId = selectedCandidate.SegmentId,
            T = proj is not null ? proj.T : selectedCandidate.T,
            RoadId = selectedCandidate.RoadId,
            RoadName = selectedCandidate.RoadName,
            Heading = resolvedHeading.HasValue ? Math.Round(resolvedHeading.Value * 10.0, MidpointRounding.AwayFromZero) / 10.0 : null,
            Speed = Math.Round(filteredState.Speed * 10.0, MidpointRounding.AwayFromZero) / 10.0,
            TrackingStatus = trackingStatus,
            ConfidenceScore = Math.Round(confidenceScore * 100.0, MidpointRounding.AwayFromZero) / 100.0,
            IsSnapped = true,
            SnappedDistanceMeters = Math.Round(selectedCandidate.DistanceMeters * 100.0, MidpointRounding.AwayFromZero) / 100.0,
            TimestampMs = filteredState.TimestampMs
        };
    }

    public static TrackingStatus EvaluateTrackingStatus(
        KalmanFilteredState? state,
        long lastObservationTimeMs,
        long staleThresholdMs = 15000,
        long predictedThresholdMs = 5000)
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        long elapsed = now - lastObservationTimeMs;

        if (elapsed > staleThresholdMs) return TrackingStatus.STALE;
        if (elapsed > predictedThresholdMs || (state is not null && state.ConsecutiveMissed > 0)) return TrackingStatus.PREDICTED;
        return TrackingStatus.LIVE;
    }
}
