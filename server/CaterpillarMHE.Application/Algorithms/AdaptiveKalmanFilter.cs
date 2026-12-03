using System.Collections.Concurrent;
using CaterpillarMHE.Domain.Enums;
using CaterpillarMHE.Domain.Models;

namespace CaterpillarMHE.Application.Algorithms;

/// <summary>
/// Algorithm 1: Adaptive Kalman Filter
/// State vector: X = [x, y, vx, vy]^T in local metric Cartesian coordinates.
/// </summary>
public sealed class AdaptiveKalmanFilter
{
    private readonly double _q;
    private readonly double _defaultGpsAccuracy;
    private readonly double _outlierThreshold;
    private readonly int _maxMissedUpdates;
    private readonly CoordinateTransform _transform;

    private double[]? _x;
    private double[][]? _p;
    private long _lastTimestamp;
    private bool _initialized;
    private int _consecutiveMissed;
    private double[] _lastInnovation = [0.0, 0.0];
    private double _lastMahalanobis;
    private bool _lastAccepted = true;

    public AdaptiveKalmanFilter(
        double accelerationNoiseVariance = 1.0,
        double defaultGpsAccuracy = 4.0,
        double outlierThreshold = 9.21,
        int maxMissedUpdates = 10,
        CoordinateTransform? transform = null)
    {
        _q = accelerationNoiseVariance;
        _defaultGpsAccuracy = defaultGpsAccuracy;
        _outlierThreshold = outlierThreshold;
        _maxMissedUpdates = maxMissedUpdates;
        _transform = transform ?? CoordinateTransform.Default;
    }

    public KalmanFilteredState Initialize(double lat, double lon, long timestampMs, double? initialAccuracy = null)
    {
        var metric = _transform.GeoToMetric(lat, lon);
        double sigma0 = initialAccuracy is > 0 ? initialAccuracy.Value : _defaultGpsAccuracy;
        double rVar = sigma0 * sigma0;

        _x = [metric.X, metric.Y, 0.0, 0.0];

        const double vVar = 25.0; // 5 m/s initial speed uncertainty
        _p =
        [
            [rVar, 0.0, 0.0, 0.0],
            [0.0, rVar, 0.0, 0.0],
            [0.0, 0.0, vVar, 0.0],
            [0.0, 0.0, 0.0, vVar]
        ];

        _lastTimestamp = timestampMs;
        _initialized = true;
        _consecutiveMissed = 0;
        _lastInnovation = [0.0, 0.0];
        _lastMahalanobis = 0.0;
        _lastAccepted = true;

        return GetState()!;
    }

    public void Predict(double dt)
    {
        if (!_initialized || dt <= 0 || _x is null || _p is null)
        {
            return;
        }

        double x0 = _x[0] + dt * _x[2];
        double y0 = _x[1] + dt * _x[3];
        double vx0 = _x[2];
        double vy0 = _x[3];

        _x[0] = x0;
        _x[1] = y0;
        _x[2] = vx0;
        _x[3] = vy0;

        double dt2 = dt * dt;
        double dt3 = dt2 * dt;
        double q1 = (_q * dt3) / 3.0;
        double q2 = (_q * dt2) / 2.0;
        double q3 = _q * dt;

        double[][] p = _p;
        double[][] fp =
        [
            [p[0][0] + dt * p[2][0], p[0][1] + dt * p[2][1], p[0][2] + dt * p[2][2], p[0][3] + dt * p[2][3]],
            [p[1][0] + dt * p[3][0], p[1][1] + dt * p[3][1], p[1][2] + dt * p[3][2], p[1][3] + dt * p[3][3]],
            [p[2][0], p[2][1], p[2][2], p[2][3]],
            [p[3][0], p[3][1], p[3][2], p[3][3]]
        ];

        double[][] pPred =
        [
            [
                fp[0][0] + dt * fp[0][2] + q1,
                fp[0][1] + dt * fp[0][3],
                fp[0][2] + q2,
                fp[0][3]
            ],
            [
                fp[1][0] + dt * fp[1][2],
                fp[1][1] + dt * fp[1][3] + q1,
                fp[1][2],
                fp[1][3] + q2
            ],
            [
                fp[2][0] + dt * fp[2][2] + q2,
                fp[2][1] + dt * fp[2][3],
                fp[2][2] + q3,
                fp[2][3]
            ],
            [
                fp[3][0] + dt * fp[3][2],
                fp[3][1] + dt * fp[3][3] + q2,
                fp[3][2],
                fp[3][3] + q3
            ]
        ];

        for (int i = 0; i < 4; i++)
        {
            for (int j = i + 1; j < 4; j++)
            {
                double avg = (pPred[i][j] + pPred[j][i]) / 2.0;
                pPred[i][j] = avg;
                pPred[j][i] = avg;
            }
        }

        _p = pPred;
    }

    public KalmanFilteredState Update(double latitude, double longitude, long timestampMs, double? accuracy = null)
    {
        if (!_initialized)
        {
            return Initialize(latitude, longitude, timestampMs, accuracy);
        }

        if (timestampMs < _lastTimestamp)
        {
            // Ignore strictly out-of-order delayed packets so the filter clock and velocity never rewind
            return GetState()!;
        }

        double rawDt = (timestampMs - _lastTimestamp) / 1000.0;
        if (rawDt > 30.0 || _consecutiveMissed >= _maxMissedUpdates)
        {
            // Re-anchor filter after prolonged GPS outage (>30s) or sustained vehicle relocation
            return Initialize(latitude, longitude, timestampMs, accuracy);
        }

        if (rawDt > 10.0)
        {
            return UpdateSparseInterval(latitude, longitude, timestampMs, accuracy, rawDt);
        }

        double dt = rawDt <= 0 ? 0.001 : rawDt;
        Predict(dt);
        _lastTimestamp = timestampMs;

        return MeasureAndCorrect(latitude, longitude, accuracy, sparseFallback: null);
    }

    private KalmanFilteredState UpdateSparseInterval(
        double latitude,
        double longitude,
        long timestampMs,
        double? accuracy,
        double rawDt)
    {
        double[] prevX = [.. _x!];
        double[][] prevP = new double[4][];
        for (int i = 0; i < 4; i++)
        {
            prevP[i] = [.. _p![i]];
        }
        long prevTs = _lastTimestamp;

        // Dampen stale velocity across 10-30s gaps where yard vehicles frequently turn or stop
        double decay = Math.Exp(-rawDt / 12.0);
        _x![2] *= decay;
        _x[3] *= decay;

        Predict(rawDt);
        _lastTimestamp = timestampMs;

        return MeasureAndCorrect(
            latitude,
            longitude,
            accuracy,
            sparseFallback: (latitude, longitude, timestampMs, rawDt, prevX, prevP, prevTs));
    }

    private KalmanFilteredState MeasureAndCorrect(
        double latitude,
        double longitude,
        double? accuracy,
        (double Lat, double Lon, long Ts, double Dt, double[] PrevX, double[][] PrevP, long PrevTs)? sparseFallback)
    {
        var zMetric = _transform.GeoToMetric(latitude, longitude);
        double[] y = [zMetric.X - _x![0], zMetric.Y - _x[1]];
        _lastInnovation = [y[0], y[1]];

        double baseSigma = accuracy is > 0 ? Math.Max(accuracy.Value, 1.5) : _defaultGpsAccuracy;
        double r00 = baseSigma * baseSigma;
        double r11 = baseSigma * baseSigma;

        double s00 = _p![0][0] + r00;
        double s01 = _p[0][1];
        double s10 = _p[1][0];
        double s11 = _p[1][1] + r11;

        double detS = s00 * s11 - s01 * s10;
        if (Math.Abs(detS) < 1e-12)
        {
            _consecutiveMissed++;
            _lastAccepted = false;
            return GetState()!;
        }

        double invS00 = s11 / detS;
        double invS01 = -s01 / detS;
        double invS10 = -s10 / detS;
        double invS11 = s00 / detS;

        double d2 = y[0] * (invS00 * y[0] + invS01 * y[1]) +
                    y[1] * (invS10 * y[0] + invS11 * y[1]);
        _lastMahalanobis = d2;

        if (d2 > _outlierThreshold)
        {
            if (d2 > _outlierThreshold * 2.5)
            {
                if (sparseFallback is { } fb)
                {
                    double impliedSpeed = CoordinateTransform.MetricDistance(
                        new MetricPoint(fb.PrevX[0], fb.PrevX[1]), zMetric) / fb.Dt;
                    if (impliedSpeed <= 18.0)
                    {
                        return Initialize(fb.Lat, fb.Lon, fb.Ts, accuracy);
                    }

                    _x = fb.PrevX;
                    _p = fb.PrevP;
                    _lastTimestamp = fb.PrevTs;
                }

                _consecutiveMissed++;
                _lastAccepted = false;
                return GetState()!;
            }

            double scale = d2 / _outlierThreshold;
            r00 *= scale;
            r11 *= scale;

            s00 = _p[0][0] + r00;
            s11 = _p[1][1] + r11;
            double newDetS = s00 * s11 - s01 * s10;
            invS00 = s11 / newDetS;
            invS01 = -s01 / newDetS;
            invS10 = -s10 / newDetS;
            invS11 = s00 / newDetS;
        }

        double[][] k =
        [
            [_p[0][0] * invS00 + _p[0][1] * invS10, _p[0][0] * invS01 + _p[0][1] * invS11],
            [_p[1][0] * invS00 + _p[1][1] * invS10, _p[1][0] * invS01 + _p[1][1] * invS11],
            [_p[2][0] * invS00 + _p[2][1] * invS10, _p[2][0] * invS01 + _p[2][1] * invS11],
            [_p[3][0] * invS00 + _p[3][1] * invS10, _p[3][0] * invS01 + _p[3][1] * invS11]
        ];

        _x[0] += k[0][0] * y[0] + k[0][1] * y[1];
        _x[1] += k[1][0] * y[0] + k[1][1] * y[1];
        _x[2] += k[2][0] * y[0] + k[2][1] * y[1];
        _x[3] += k[3][0] * y[0] + k[3][1] * y[1];

        // Joseph-form covariance update: P = (I - KH) * P * (I - KH)^T + K * R * K^T
        double[][] a =
        [
            [1.0 - k[0][0], -k[0][1], 0.0, 0.0],
            [-k[1][0], 1.0 - k[1][1], 0.0, 0.0],
            [-k[2][0], -k[2][1], 1.0, 0.0],
            [-k[3][0], -k[3][1], 0.0, 1.0]
        ];

        double[][] ap = new double[4][];
        for (int i = 0; i < 4; i++)
        {
            ap[i] = new double[4];
            for (int j = 0; j < 4; j++)
            {
                double sum = 0.0;
                for (int col = 0; col < 4; col++)
                {
                    sum += a[i][col] * _p[col][j];
                }
                ap[i][j] = sum;
            }
        }

        double[][] newP = new double[4][];
        for (int i = 0; i < 4; i++)
        {
            newP[i] = new double[4];
            for (int j = 0; j < 4; j++)
            {
                double apAt = 0.0;
                for (int col = 0; col < 4; col++)
                {
                    apAt += ap[i][col] * a[j][col];
                }
                double krKt = k[i][0] * r00 * k[j][0] + k[i][1] * r11 * k[j][1];
                newP[i][j] = apAt + krKt;
            }
        }

        for (int i = 0; i < 4; i++)
        {
            for (int j = i + 1; j < 4; j++)
            {
                double sym = (newP[i][j] + newP[j][i]) / 2.0;
                newP[i][j] = sym;
                newP[j][i] = sym;
            }
        }

        _p = newP;
        _consecutiveMissed = 0;
        _lastAccepted = true;

        return GetState()!;
    }

    public KalmanFilteredState? HandleMissingObservation(double dt = 1.0)
    {
        if (!_initialized) return null;

        Predict(dt);
        if (_lastTimestamp != 0)
        {
            _lastTimestamp += (long)(dt * 1000.0);
        }
        _consecutiveMissed++;
        _lastAccepted = false;

        return GetState();
    }

    public KalmanFilteredState? GetState()
    {
        if (!_initialized || _x is null || _p is null) return null;

        double x = _x[0];
        double y = _x[1];
        double vx = _x[2];
        double vy = _x[3];

        var geo = _transform.MetricToGeo(x, y);
        double speed = Math.Sqrt(vx * vx + vy * vy);

        double? heading = speed > 0.3
            ? CoordinateTransform.CalculateMetricHeading(0.0, 0.0, vx, vy)
            : null;

        double posVariance = (_p[0][0] + _p[1][1]) / 2.0;
        double positionUncertainty = Math.Sqrt(Math.Max(0.0, posVariance));

        TrackingStatus status = _consecutiveMissed == 0
            ? TrackingStatus.LIVE
            : _consecutiveMissed < _maxMissedUpdates
                ? TrackingStatus.PREDICTED
                : TrackingStatus.STALE;

        double[][] covCopy = new double[4][];
        for (int i = 0; i < 4; i++)
        {
            covCopy[i] = [.. _p[i]];
        }

        return new KalmanFilteredState
        {
            X = x,
            Y = y,
            Vx = vx,
            Vy = vy,
            Speed = speed,
            Heading = heading,
            Latitude = geo.Latitude,
            Longitude = geo.Longitude,
            Covariance = covCopy,
            Innovation = [_lastInnovation[0], _lastInnovation[1]],
            MahalanobisDistance = _lastMahalanobis,
            Accepted = _lastAccepted,
            PositionUncertainty = positionUncertainty,
            Status = status,
            ConsecutiveMissed = _consecutiveMissed,
            TimestampMs = _lastTimestamp
        };
    }
}

/// <summary>
/// Multi-vehicle manager holding independent Kalman filter instances per vehicleId.
/// </summary>
public sealed class VehicleKalmanTracker
{
    private readonly double _accelerationNoiseVariance;
    private readonly double _defaultGpsAccuracy;
    private readonly double _outlierThreshold;
    private readonly int _maxMissedUpdates;
    private readonly CoordinateTransform _transform;
    private readonly ConcurrentDictionary<string, AdaptiveKalmanFilter> _filters = new();

    public VehicleKalmanTracker(
        double accelerationNoiseVariance = 1.0,
        double defaultGpsAccuracy = 4.0,
        double outlierThreshold = 9.21,
        int maxMissedUpdates = 10,
        CoordinateTransform? transform = null)
    {
        _accelerationNoiseVariance = accelerationNoiseVariance;
        _defaultGpsAccuracy = defaultGpsAccuracy;
        _outlierThreshold = outlierThreshold;
        _maxMissedUpdates = maxMissedUpdates;
        _transform = transform ?? CoordinateTransform.Default;
    }

    public AdaptiveKalmanFilter GetFilter(string vehicleId) =>
        _filters.GetOrAdd(vehicleId, _ => new AdaptiveKalmanFilter(
            _accelerationNoiseVariance,
            _defaultGpsAccuracy,
            _outlierThreshold,
            _maxMissedUpdates,
            _transform));

    public KalmanFilteredState Update(string vehicleId, double latitude, double longitude, long timestampMs, double? accuracy = null)
    {
        var filter = GetFilter(vehicleId);
        lock (filter)
        {
            return filter.Update(latitude, longitude, timestampMs, accuracy);
        }
    }

    public KalmanFilteredState? HandleMissing(string vehicleId, double dt = 1.0)
    {
        var filter = GetFilter(vehicleId);
        lock (filter)
        {
            return filter.HandleMissingObservation(dt);
        }
    }

    public KalmanFilteredState? GetState(string vehicleId)
    {
        if (!_filters.TryGetValue(vehicleId, out var filter)) return null;
        lock (filter)
        {
            return filter.GetState();
        }
    }

    public void Reset(string? vehicleId = null)
    {
        if (!string.IsNullOrEmpty(vehicleId))
        {
            _filters.TryRemove(vehicleId, out _);
        }
        else
        {
            _filters.Clear();
        }
    }
}
