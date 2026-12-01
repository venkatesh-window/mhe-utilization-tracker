using CaterpillarMHE.Domain.Models;

namespace CaterpillarMHE.Application.Algorithms;

/// <summary>
/// Coordinate Transformation Utilities: Local Cartesian Metric Projection (WGS84 &lt;-&gt; Local Metric X/Y)
/// Caterpillar Thiruvallur Facility Reference Datum.
/// </summary>
public sealed class CoordinateTransform
{
    public const double DefaultOriginLatitude = 13.096400;
    public const double DefaultOriginLongitude = 79.904400;
    public const double EarthRadiusMeters = 6378137.0;

    public static CoordinateTransform Default { get; } = new(DefaultOriginLatitude, DefaultOriginLongitude);

    private double _originLat;
    private double _originLon;
    private double _cosLat0;

    public CoordinateTransform(double originLatitude = DefaultOriginLatitude, double originLongitude = DefaultOriginLongitude)
    {
        SetFacilityOrigin(originLatitude, originLongitude);
    }

    public void SetFacilityOrigin(double latitude, double longitude)
    {
        _originLat = latitude;
        _originLon = longitude;
        _cosLat0 = Math.Cos((latitude * Math.PI) / 180.0);
    }

    public GeoCoordinate GetFacilityOrigin() => new(_originLat, _originLon);

    public MetricPoint GeoToMetric(double lat, double lon)
    {
        double dLatRad = ((lat - _originLat) * Math.PI) / 180.0;
        double dLonRad = ((lon - _originLon) * Math.PI) / 180.0;

        double x = EarthRadiusMeters * dLonRad * _cosLat0;
        double y = EarthRadiusMeters * dLatRad;
        return new MetricPoint(x, y);
    }

    public GeoCoordinate MetricToGeo(double x, double y)
    {
        double lat = _originLat + (y / EarthRadiusMeters) * (180.0 / Math.PI);
        double lon = _originLon + (x / (EarthRadiusMeters * _cosLat0)) * (180.0 / Math.PI);
        return new GeoCoordinate(lat, lon);
    }

    public static double MetricDistance(MetricPoint p1, MetricPoint p2)
    {
        double dx = p2.X - p1.X;
        double dy = p2.Y - p1.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    public static double MetricDistance(RoadPoint p1, RoadPoint p2)
    {
        double dx = p2.X - p1.X;
        double dy = p2.Y - p1.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    public static double HaversineDistance(double lat1, double lon1, double lat2, double lon2)
    {
        double dLat = ((lat2 - lat1) * Math.PI) / 180.0;
        double dLon = ((lon2 - lon1) * Math.PI) / 180.0;
        double rLat1 = (lat1 * Math.PI) / 180.0;
        double rLat2 = (lat2 * Math.PI) / 180.0;

        double a =
            Math.Sin(dLat / 2.0) * Math.Sin(dLat / 2.0) +
            Math.Cos(rLat1) * Math.Cos(rLat2) * Math.Sin(dLon / 2.0) * Math.Sin(dLon / 2.0);
        double c = 2.0 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1.0 - a));
        return EarthRadiusMeters * c;
    }

    public static double CalculateBearing(double lat1, double lon1, double lat2, double lon2)
    {
        double rLat1 = (lat1 * Math.PI) / 180.0;
        double rLat2 = (lat2 * Math.PI) / 180.0;
        double dLon = ((lon2 - lon1) * Math.PI) / 180.0;

        double y = Math.Sin(dLon) * Math.Cos(rLat2);
        double x = Math.Cos(rLat1) * Math.Sin(rLat2) - Math.Sin(rLat1) * Math.Cos(rLat2) * Math.Cos(dLon);

        double brng = (Math.Atan2(y, x) * 180.0) / Math.PI;
        return (brng + 360.0) % 360.0;
    }

    public static double CalculateMetricHeading(double x1, double y1, double x2, double y2)
    {
        double dx = x2 - x1;
        double dy = y2 - y1;
        double rad = Math.Atan2(dx, dy);
        double deg = (rad * 180.0) / Math.PI;
        return (deg + 360.0) % 360.0;
    }
}
