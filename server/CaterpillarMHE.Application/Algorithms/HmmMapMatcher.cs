using CaterpillarMHE.Domain.Models;

namespace CaterpillarMHE.Application.Algorithms;

/// <summary>
/// Algorithm 3: Hidden Markov Model (HMM) Map Matcher
/// Gaussian emission probability &amp; Newson &amp; Krumm network-to-Euclidean transition probability.
/// </summary>
public sealed class HmmMapMatcher
{
    public double Beta { get; }
    public double DefaultSigma { get; }
    public double MaxVehicleSpeed { get; }
    public double UnconnectedPenalty { get; }
    public bool AllowReverseFallback { get; }

    public HmmMapMatcher(
        double beta = 6.0,
        double defaultSigma = 4.0,
        double maxVehicleSpeed = 10.0,
        double unconnectedPenalty = 80.0,
        bool allowReverseFallback = false)
    {
        Beta = beta;
        DefaultSigma = defaultSigma;
        MaxVehicleSpeed = maxVehicleSpeed;
        UnconnectedPenalty = unconnectedPenalty;
        AllowReverseFallback = allowReverseFallback;
    }

    public double ComputeEmissionLogProb(RoadCandidate candidate, KalmanFilteredState filteredState)
    {
        double d = candidate.DistanceMeters;
        double sigma = Math.Max(2.5, filteredState.PositionUncertainty > 0 ? filteredState.PositionUncertainty : DefaultSigma);

        double logNormalizer = -0.5 * Math.Log(2.0 * Math.PI) - Math.Log(sigma);
        double exponent = -(d * d) / (2.0 * sigma * sigma);
        double logProb = logNormalizer + exponent;

        if (candidate.HeadingDelta.HasValue)
        {
            double headingPenalty = (candidate.HeadingDelta.Value / 180.0) * 1.5;
            logProb -= headingPenalty;
        }

        return logProb;
    }

    public double ComputeTransitionLogProb(
        RoadCandidate prevCandidate,
        RoadCandidate currCandidate,
        KalmanFilteredState prevState,
        KalmanFilteredState currState,
        RoadNetworkGraph roadGraph,
        double dt)
    {
        double dEuclid = CoordinateTransform.MetricDistance(
            new MetricPoint(prevState.X, prevState.Y),
            new MetricPoint(currState.X, currState.Y));

        double dNet = roadGraph.GetNetworkDistance(prevCandidate, currCandidate);
        double fallbackPenalty = 0.0;

        if (AllowReverseFallback && (!double.IsFinite(dNet) || dNet > Math.Max(150.0, dEuclid * 3.5)))
        {
            double dPhys = roadGraph.GetPhysicalNetworkDistance(prevCandidate, currCandidate);
            if (double.IsFinite(dPhys))
            {
                dNet = dPhys;
                fallbackPenalty = 3.5;
            }
        }

        if (!double.IsFinite(dNet))
        {
            return -UnconnectedPenalty;
        }

        double delta = Math.Abs(dNet - dEuclid);
        double logProb = -Math.Log(Beta) - (delta / Beta) - fallbackPenalty;

        if (dt > 0.05)
        {
            double requiredSpeed = dNet / dt;
            if (requiredSpeed > MaxVehicleSpeed)
            {
                double speedExcess = requiredSpeed - MaxVehicleSpeed;
                double speedPenalty = (speedExcess * speedExcess) / 4.0;
                logProb -= speedPenalty;
            }
        }

        return logProb;
    }
}
