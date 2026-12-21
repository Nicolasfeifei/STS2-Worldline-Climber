using System.Globalization;
using System.Text.RegularExpressions;
using CombatSolver.RunPilot.Data;

namespace CombatSolver.RunPilot.Policy;

internal static class EventKnowledge
{
    public static CodexEventOptionDefinition? Find(
        IReadOnlyList<CodexEventDefinition> definitions,
        string eventId,
        EventOption option)
    {
        CodexEventDefinition? definition = definitions.FirstOrDefault(item =>
            string.Equals(item.Id, eventId, StringComparison.OrdinalIgnoreCase));
        if (definition == null)
            return null;

        if (option.PageId != null && definition.Pages != null)
        {
            CodexEventPageDefinition? page = definition.Pages.FirstOrDefault(item =>
                string.Equals(item.Id, option.PageId, StringComparison.OrdinalIgnoreCase));
            CodexEventOptionDefinition? fromPage = FindOption(page?.Options, option.Id);
            if (fromPage != null)
                return fromPage;
        }

        CodexEventOptionDefinition? initial = FindOption(definition.Options, option.Id);
        if (initial != null)
            return initial;
        foreach (CodexEventPageDefinition page in definition.Pages ?? [])
        {
            CodexEventOptionDefinition? match = FindOption(page.Options, option.Id);
            if (match != null)
                return match;
        }
        return null;
    }

    public static (double Score, double? HpLoss) Evaluate(
        RunStateSummary run,
        CodexEventOptionDefinition? definition)
    {
        if (definition == null)
            return (0d, null);
        string text = Clean(definition.Description);
        if (text.Length == 0)
            return (0d, null);

        double? hpLoss = FirstNumber(text,
            @"take\s+(\d+)\s+damage",
            @"suffer\s+(\d+)\s+damage",
            @"lose\s+(\d+)\s+(?!max\b)(?:hp|health)");
        double healing = FirstNumber(text,
            @"heal\s+(\d+)",
            @"recover\s+(\d+)",
            @"restore\s+(\d+)") ?? 0d;
        double maxHpGain = FirstNumber(text, @"(?:gain|increase)\s+(\d+)\s+max\s+hp") ?? 0d;
        double maxHpLoss = FirstNumber(text, @"(?:lose|decrease)\s+(\d+)\s+max\s+hp") ?? 0d;
        double goldGain = FirstNumber(text, @"(?:gain|obtain|receive)\s+(\d+)\s+gold") ?? 0d;
        double goldLoss = FirstNumber(text, @"(?:lose|pay|spend)\s+(\d+)\s+gold") ?? 0d;

        double score = 0d;
        double missingHp = Math.Max(0, run.MaxHp - run.CurrentHp);
        score += Math.Min(missingHp, healing) * 0.45d;
        score += maxHpGain * 1.2d - maxHpLoss * 1.5d;
        score += (goldGain - goldLoss) * 0.08d;

        bool removesCurse = Regex.IsMatch(text, @"(?:remove|purge|destroy).{0,30}curse", RegexOptions.IgnoreCase);
        bool addsCurse = Regex.IsMatch(text, @"(?:gain|obtain|add|receive).{0,30}curse", RegexOptions.IgnoreCase)
            || Regex.IsMatch(text, @"curse.{0,20}(?:added|into your deck)", RegexOptions.IgnoreCase);
        if (removesCurse)
            score += 16d;
        if (addsCurse && !removesCurse)
            score -= 28d;
        if (Regex.IsMatch(text, @"(?:upgrade|smith).{0,35}card|card.{0,25}upgrade", RegexOptions.IgnoreCase))
            score += 10d;
        if (Regex.IsMatch(text, @"(?:remove|purge).{0,30}card", RegexOptions.IgnoreCase))
            score += 9d;
        if (Regex.IsMatch(text, @"(?:gain|obtain|receive|choose).{0,35}relic", RegexOptions.IgnoreCase))
            score += 18d;
        if (Regex.IsMatch(text, @"(?:lose|remove).{0,30}relic", RegexOptions.IgnoreCase))
            score -= 16d;
        if (Regex.IsMatch(text, @"(?:gain|obtain|receive|choose).{0,35}card", RegexOptions.IgnoreCase))
            score += 5d;
        if (Regex.IsMatch(text, @"transform.{0,30}card", RegexOptions.IgnoreCase))
            score += 4d;
        if (Regex.IsMatch(text, @"(?:gain|obtain|receive).{0,30}potion", RegexOptions.IgnoreCase))
            score += run.Relics.Any(relic => string.Equals(relic.Id, "DELICATE_FROND", StringComparison.OrdinalIgnoreCase))
                ? 0d
                : 4d;

        return (Math.Clamp(score, -35d, 35d), hpLoss);
    }

    private static CodexEventOptionDefinition? FindOption(
        IEnumerable<CodexEventOptionDefinition>? options,
        string optionId)
        => options?.FirstOrDefault(option => string.Equals(option.Id, optionId, StringComparison.OrdinalIgnoreCase));

    private static string Clean(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;
        string withoutTags = Regex.Replace(value, @"\[[^\]]+\]", " ");
        return Regex.Replace(withoutTags, @"\s+", " ").Trim();
    }

    private static double? FirstNumber(string text, params string[] patterns)
    {
        foreach (string pattern in patterns)
        {
            Match match = Regex.Match(text, pattern, RegexOptions.IgnoreCase);
            if (match.Success
                && double.TryParse(match.Groups[1].Value, NumberStyles.Number, CultureInfo.InvariantCulture, out double value))
                return value;
        }
        return null;
    }
}
