using CaterpillarMHE.Domain.Models;

namespace CaterpillarMHE.Application.Algorithms;

/// <summary>
/// Algorithm 4: Viterbi Dynamic Programming Trellis Matcher in Log-Space.
/// Maintains an independent sliding-window trellis per vehicle.
/// </summary>
public sealed class ViterbiMatcher
{
    private sealed record TrellisStep(
        long TimestampMs,
        KalmanFilteredState FilteredState,
        List<ViterbiCandidate> Candidates);

    private readonly HmmMapMatcher _hmm;
    private readonly int _maxWindowSize;
    private readonly List<TrellisStep> _trellis = [];

    public ViterbiMatcher(HmmMapMatcher hmmMatcher, int maxWindowSize = 40)
    {
        _hmm = hmmMatcher;
        _maxWindowSize = maxWindowSize;
    }

    public void Reset()
    {
        _trellis.Clear();
    }

    public ViterbiCandidate? ProcessStep(
        KalmanFilteredState filteredState,
        IReadOnlyList<RoadCandidate>? candidates,
        RoadNetworkGraph roadGraph)
    {
        if (candidates is null || candidates.Count == 0)
        {
            return null;
        }

        int t = _trellis.Count;

        if (t == 0)
        {
            var stepCandidates = candidates.Select(c =>
            {
                double emissionLogProb = _hmm.ComputeEmissionLogProb(c, filteredState);
                return ViterbiCandidate.FromCandidate(c, emissionLogProb, emissionLogProb, null);
            }).ToList();

            _trellis.Add(new TrellisStep(filteredState.TimestampMs, filteredState, stepCandidates));
            return GetBestCandidateAtStep(0);
        }

        var prevStep = _trellis[t - 1];
        var prevCandidates = prevStep.Candidates;
        var prevState = prevStep.FilteredState;
        double dt = (filteredState.TimestampMs - prevState.TimestampMs) / 1000.0;

        double maxOverallScore = double.NegativeInfinity;
        var currentStepCandidates = new List<ViterbiCandidate>(candidates.Count);

        for (int i = 0; i < candidates.Count; i++)
        {
            var currCandidate = candidates[i];
            double emissionLogProb = _hmm.ComputeEmissionLogProb(currCandidate, filteredState);

            double bestPrevScore = double.NegativeInfinity;
            int? bestPrevIdx = null;

            for (int j = 0; j < prevCandidates.Count; j++)
            {
                var prevCandidate = prevCandidates[j];
                double transitionLogProb = _hmm.ComputeTransitionLogProb(
                    prevCandidate,
                    currCandidate,
                    prevState,
                    filteredState,
                    roadGraph,
                    dt);

                double score = prevCandidate.ViterbiScore + transitionLogProb;
                if (score > bestPrevScore)
                {
                    bestPrevScore = score;
                    bestPrevIdx = j;
                }
            }

            double viterbiScore = emissionLogProb + bestPrevScore;
            if (!double.IsFinite(viterbiScore))
            {
                viterbiScore = emissionLogProb;
                bestPrevIdx = null;
            }

            if (viterbiScore > maxOverallScore)
            {
                maxOverallScore = viterbiScore;
            }

            currentStepCandidates.Add(
                ViterbiCandidate.FromCandidate(currCandidate, emissionLogProb, viterbiScore, bestPrevIdx));
        }

        if (!double.IsFinite(maxOverallScore) || currentStepCandidates.All(c => c.Backpointer is null && t > 0))
        {
            foreach (var c in currentStepCandidates)
            {
                c.ViterbiScore = c.EmissionLogProb;
                c.Backpointer = null;
            }
        }

        _trellis.Add(new TrellisStep(filteredState.TimestampMs, filteredState, currentStepCandidates));

        if (_trellis.Count > _maxWindowSize)
        {
            _trellis.RemoveAt(0);
        }

        return GetBestCandidateAtStep(_trellis.Count - 1);
    }

    private ViterbiCandidate? GetBestCandidateAtStep(int stepIndex)
    {
        if (stepIndex < 0 || stepIndex >= _trellis.Count) return null;

        var step = _trellis[stepIndex];
        if (step.Candidates.Count == 0) return null;

        int bestIdx = 0;
        double highestScore = double.NegativeInfinity;

        for (int i = 0; i < step.Candidates.Count; i++)
        {
            if (step.Candidates[i].ViterbiScore > highestScore)
            {
                highestScore = step.Candidates[i].ViterbiScore;
                bestIdx = i;
            }
        }

        return step.Candidates[bestIdx];
    }

    public List<ViterbiCandidate> GetOptimalSequence()
    {
        if (_trellis.Count == 0) return [];

        int n = _trellis.Count;
        var sequence = new ViterbiCandidate[n];

        int bestIdx = 0;
        double highestScore = double.NegativeInfinity;
        var lastCandidates = _trellis[n - 1].Candidates;

        for (int i = 0; i < lastCandidates.Count; i++)
        {
            if (lastCandidates[i].ViterbiScore > highestScore)
            {
                highestScore = lastCandidates[i].ViterbiScore;
                bestIdx = i;
            }
        }

        sequence[n - 1] = lastCandidates[bestIdx];
        int? currBackpointer = lastCandidates[bestIdx].Backpointer;

        for (int t = n - 2; t >= 0; t--)
        {
            var stepCandidates = _trellis[t].Candidates;
            if (currBackpointer.HasValue && currBackpointer.Value >= 0 && currBackpointer.Value < stepCandidates.Count)
            {
                sequence[t] = stepCandidates[currBackpointer.Value];
                currBackpointer = stepCandidates[currBackpointer.Value].Backpointer;
            }
            else
            {
                int stepBest = 0;
                double stepMax = double.NegativeInfinity;
                for (int i = 0; i < stepCandidates.Count; i++)
                {
                    if (stepCandidates[i].ViterbiScore > stepMax)
                    {
                        stepMax = stepCandidates[i].ViterbiScore;
                        stepBest = i;
                    }
                }
                sequence[t] = stepCandidates[stepBest];
                currBackpointer = stepCandidates[stepBest].Backpointer;
            }
        }

        return [.. sequence];
    }
}
