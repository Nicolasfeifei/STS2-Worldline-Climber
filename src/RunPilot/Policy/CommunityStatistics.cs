namespace CombatSolver.RunPilot.Policy;

public static class CommunityStatistics
{
    public const double DefaultPriorSampleSize = 200d;

    public static double Shrink(
        double? observed,
        double baseline,
        long sampleSize,
        double priorSampleSize = DefaultPriorSampleSize)
    {
        if (!observed.HasValue || !PolicyText.IsFinite(observed.Value) || sampleSize <= 0)
        {
            return baseline;
        }

        var prior = double.IsFinite(priorSampleSize) ? Math.Max(0d, priorSampleSize) : DefaultPriorSampleSize;
        var weight = sampleSize / (sampleSize + prior);
        return baseline + (observed.Value - baseline) * weight;
    }

    public static double WeakMetricAdjustment(
        double? lift,
        double? winRate,
        double? baselineWinRate,
        long sampleSize)
    {
        var adjustedLift = Shrink(lift, 0d, sampleSize) * 0.22d;
        var adjustedWinRate = baselineWinRate.HasValue
            ? (Shrink(winRate, baselineWinRate.Value, sampleSize) - baselineWinRate.Value) * 0.08d
            : 0d;
        return Math.Clamp(adjustedLift + adjustedWinRate, -6d, 6d);
    }

    public static double WeightedMean(
        IEnumerable<(double? Value, long Weight)> values,
        double fallback = 0d)
    {
        double total = 0d;
        long weightTotal = 0L;
        foreach (var (value, weight) in values)
        {
            if (!value.HasValue || !PolicyText.IsFinite(value.Value) || weight <= 0)
            {
                continue;
            }

            total += value.Value * weight;
            weightTotal += weight;
        }

        return weightTotal > 0 ? total / weightTotal : fallback;
    }
}

internal static class PolicyText
{
    public static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

    public static string Normalize(string? value) => (value ?? "").Trim().ToUpperInvariant();

    public static bool HasKeyword(IEnumerable<string>? keywords, string keyword)
    {
        var normalized = Normalize(keyword);
        return keywords?.Any(value => Normalize(value) == normalized) == true;
    }

    public static int MatchingKeywords(IEnumerable<string>? candidate, IEnumerable<string>? owned)
    {
        if (candidate is null || owned is null)
        {
            return 0;
        }

        var ownedSet = new HashSet<string>(owned.Select(Normalize), StringComparer.OrdinalIgnoreCase);
        return candidate.Select(Normalize).Where(value => value.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)
            .Count(ownedSet.Contains);
    }

    public static IReadOnlyList<ChoiceEvaluation> Rank(IEnumerable<ChoiceEvaluation> evaluations)
    {
        return evaluations.OrderByDescending(evaluation => evaluation.Score)
            .ThenBy(evaluation => evaluation.Id, StringComparer.Ordinal)
            .ToArray();
    }
}
