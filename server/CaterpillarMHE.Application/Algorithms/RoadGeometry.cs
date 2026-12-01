using CaterpillarMHE.Domain.Entities;
using CaterpillarMHE.Domain.Models;

namespace CaterpillarMHE.Application.Algorithms;

/// <summary>
/// Road Geometry &amp; Validation Utilities:
/// Mathematical projection, segment decomposition, No-Truck Zone detection, and geometry validation.
/// </summary>
public static class RoadGeometry
{
    public static RoadValidationResult ValidateRoadGeometry(Road? road, CoordinateTransform? transform = null)
    {
        transform ??= CoordinateTransform.Default;
        var errors = new List<string>();
        var warnings = new List<string>();

        if (road is null)
        {
            return new RoadValidationResult(false, ["Road object is null or undefined"], warnings);
        }

        string? roadId = !string.IsNullOrWhiteSpace(road.RoadId) ? road.RoadId : road.Id;
        if (string.IsNullOrWhiteSpace(roadId))
        {
            errors.Add("Missing or invalid roadId");
        }

        if (road.Points is null)
        {
            return new RoadValidationResult(false, ["Road points must be an array of [lat, lon] coordinates"], warnings);
        }

        if (road.Points.Count < 2)
        {
            errors.Add($"Road {road.RoadId ?? "unknown"} has fewer than 2 coordinates ({road.Points.Count})");
            return new RoadValidationResult(false, errors, warnings);
        }

        var metricPoints = new List<MetricPoint>();
        for (int i = 0; i < road.Points.Count; i++)
        {
            double[]? pt = road.Points[i];
            if (pt is null || pt.Length < 2 || double.IsNaN(pt[0]) || double.IsNaN(pt[1]))
            {
                errors.Add($"Invalid coordinate at index {i}");
                continue;
            }

            double lat = pt[0];
            double lon = pt[1];
            if (lat < -90.0 || lat > 90.0 || lon < -180.0 || lon > 180.0)
            {
                errors.Add($"Out of range coordinate at index {i}: [{lat}, {lon}]");
                continue;
            }

            metricPoints.Add(transform.GeoToMetric(lat, lon));
        }

        if (errors.Count > 0)
        {
            return new RoadValidationResult(false, errors, warnings);
        }

        for (int i = 0; i < metricPoints.Count - 1; i++)
        {
            double dist = CoordinateTransform.MetricDistance(metricPoints[i], metricPoints[i + 1]);
            if (dist < 0.1)
            {
                warnings.Add($"Consecutive points at index {i} and {i + 1} are practically identical (distance: {dist:F3}m)");
            }
            else if (dist > 1500.0)
            {
                warnings.Add($"Extremely long segment between index {i} and {i + 1} (distance: {dist:F1}m)");
            }
        }

        for (int i = 1; i < metricPoints.Count - 1; i++)
        {
            var prev = metricPoints[i - 1];
            var curr = metricPoints[i];
            var next = metricPoints[i + 1];

            double h1 = CoordinateTransform.CalculateMetricHeading(prev.X, prev.Y, curr.X, curr.Y);
            double h2 = CoordinateTransform.CalculateMetricHeading(curr.X, curr.Y, next.X, next.Y);

            double diff = Math.Abs(h1 - h2);
            if (diff > 180.0) diff = 360.0 - diff;

            if (diff > 160.0)
            {
                warnings.Add($"Sharp reversal or acute hairpin turn ({diff:F1}°) detected at point index {i}");
            }
        }

        for (int i = 0; i < metricPoints.Count - 2; i++)
        {
            for (int j = i + 2; j < metricPoints.Count - 1; j++)
            {
                if (i == 0 && j == metricPoints.Count - 2 &&
                    CoordinateTransform.MetricDistance(metricPoints[0], metricPoints[^1]) < 0.1)
                {
                    continue;
                }

                if (SegmentsIntersect(metricPoints[i], metricPoints[i + 1], metricPoints[j], metricPoints[j + 1]))
                {
                    errors.Add($"Self-intersection detected between segment [{i}-{i + 1}] and [{j}-{j + 1}]");
                }
            }
        }

        return new RoadValidationResult(errors.Count == 0, errors, warnings);
    }

    public static bool SegmentsIntersect(MetricPoint p1, MetricPoint p2, MetricPoint p3, MetricPoint p4) =>
        TryGetSegmentIntersection(p1, p2, p3, p4).HasValue;

    public static MetricPoint? TryGetSegmentIntersection(MetricPoint p1, MetricPoint p2, MetricPoint p3, MetricPoint p4)
    {
        double s1x = p2.X - p1.X;
        double s1y = p2.Y - p1.Y;
        double s2x = p4.X - p3.X;
        double s2y = p4.Y - p3.Y;

        double denom = -s2x * s1y + s1x * s2y;
        if (Math.Abs(denom) < 1e-9)
        {
            return null;
        }

        double s = (-s1y * (p1.X - p3.X) + s1x * (p1.Y - p3.Y)) / denom;
        double t = (s2x * (p1.Y - p3.Y) - s2y * (p1.X - p3.X)) / denom;

        if (s >= 0.0 && s <= 1.0 && t >= 0.0 && t <= 1.0)
        {
            return new MetricPoint(p1.X + t * s1x, p1.Y + t * s1y);
        }

        return null;
    }

    public static SegmentProjection ProjectPointToSegment(MetricPoint point, MetricPoint segStart, MetricPoint segEnd)
    {
        double vx = segEnd.X - segStart.X;
        double vy = segEnd.Y - segStart.Y;
        double lenSq = vx * vx + vy * vy;

        if (lenSq < 1e-12)
        {
            double distZero = CoordinateTransform.MetricDistance(point, segStart);
            return new SegmentProjection(segStart, distZero, 0.0, true);
        }

        double ux = point.X - segStart.X;
        double uy = point.Y - segStart.Y;

        double rawT = (ux * vx + uy * vy) / lenSq;
        double t = Math.Max(0.0, Math.Min(1.0, rawT));
        bool clamped = t != rawT;

        double projX = segStart.X + t * vx;
        double projY = segStart.Y + t * vy;

        double dist = Math.Sqrt((point.X - projX) * (point.X - projX) + (point.Y - projY) * (point.Y - projY));

        return new SegmentProjection(new MetricPoint(projX, projY), dist, t, clamped);
    }

    public static bool IsNoTruckZoneSegment(string roadId, double[] p1, double[] p2)
    {
        if (roadId == "R02")
        {
            double midLat = (p1[0] + p2[0]) / 2.0;
            return midLat >= 13.096195 - 0.00002 && midLat <= 13.098865 + 0.00002;
        }
        if (roadId == "R04")
        {
            double midLat = (p1[0] + p2[0]) / 2.0;
            return midLat >= 13.096438 - 0.00002 && midLat <= 13.098654 + 0.00002;
        }
        return false;
    }

    public static List<RoadSegment> DecomposeRoadToSegments(Road road, CoordinateTransform? transform = null)
    {
        transform ??= CoordinateTransform.Default;
        var segments = new List<RoadSegment>();
        var points = road.Points;
        string roadId = !string.IsNullOrEmpty(road.RoadId) ? road.RoadId : (road.Id ?? string.Empty);
        string roadName = !string.IsNullOrEmpty(road.RoadName) ? road.RoadName : (road.Name ?? string.Empty);

        for (int i = 0; i < points.Count - 1; i++)
        {
            double lat1 = points[i][0];
            double lon1 = points[i][1];
            double lat2 = points[i + 1][0];
            double lon2 = points[i + 1][1];

            var m1 = transform.GeoToMetric(lat1, lon1);
            var m2 = transform.GeoToMetric(lat2, lon2);

            double length = CoordinateTransform.MetricDistance(m1, m2);
            double heading = CoordinateTransform.CalculateMetricHeading(m1.X, m1.Y, m2.X, m2.Y);
            double bearing = CoordinateTransform.CalculateBearing(lat1, lon1, lat2, lon2);
            bool isNoTruck = IsNoTruckZoneSegment(roadId, points[i], points[i + 1]);

            segments.Add(new RoadSegment
            {
                SegmentId = $"{roadId}_seg_{i}",
                RoadId = roadId,
                RoadName = roadName,
                SegmentIndex = i,
                StartPoint = new RoadPoint(lat1, lon1, m1.X, m1.Y),
                EndPoint = new RoadPoint(lat2, lon2, m2.X, m2.Y),
                Length = length,
                Heading = heading,
                Bearing = bearing,
                Directionality = road.Directionality,
                ConnectedRoads = [.. road.ConnectedRoads],
                IsNoTruckZone = isNoTruck
            });
        }

        return segments;
    }
}
