using System.Globalization;
using System.Text.Json;
using CombatSolver.RunPilot.Data;

namespace CombatSolver.RunPilot.Policy;

internal static class UpgradePolicy
{
    public static bool IsFillerStarter(CardState card)
    {
        if (card.Rarity != CardRarity.Starter)
            return false;
        string id = card.Id.Trim().ToUpperInvariant();
        return id is "STRIKE" or "DEFEND" or "SURVIVOR"
            || id.StartsWith("STRIKE_", StringComparison.Ordinal)
            || id.StartsWith("DEFEND_", StringComparison.Ordinal);
    }

    public static bool HasWorthwhileUpgrade(RunStateSummary run)
        => run.Deck.Any(card => !card.Upgraded
            && card.Type is not CardType.Curse and not CardType.Status
            && !IsFillerStarter(card));

    public static ChoiceEvaluation Score(
        RunStateSummary run,
        CardState card,
        CodexSnapshot? codex)
    {
        double score = card.Type switch
        {
            CardType.Power => 65d,
            CardType.Skill => 50d,
            CardType.Attack => 45d,
            _ => 20d,
        };
        score += card.Rarity switch
        {
            CardRarity.Rare => 15d,
            CardRarity.Uncommon => 9d,
            CardRarity.Common => 4d,
            CardRarity.Special => 4d,
            _ => 0d,
        };

        bool filler = IsFillerStarter(card);
        if (filler)
        {
            string id = card.Id.ToUpperInvariant();
            score -= id.StartsWith("STRIKE", StringComparison.Ordinal) ? 90d : 80d;
        }

        double mechanics = MechanicsScore(card, codex?.Global?.CardDefinitions);
        score += mechanics;
        double synergy = SynergyScore(run, card);
        score += synergy;
        (double community, long sampleSize, double? elo, double? percentile) = CommunityScore(run.Character, card.Id, codex);
        score += community;

        string tier = filler ? "兜底" : score >= 100d ? "S" : score >= 80d ? "A" : score >= 60d ? "B" : score >= 40d ? "C" : "D";
        string eloText = elo.HasValue
            ? $"升级 Elo {elo.Value:0.#}，分位 {(percentile ?? 0d) * 100d:0.#}%，n={sampleSize}，修正 {community:0.##}"
            : "暂无可靠升级统计";
        string reason = $"敲位 {tier} 级；实际升级差值分 {mechanics:0.##}，构筑协同 {synergy:0.##}；{eloText}。"
            + (filler ? " 初始打击/防御类仅在没有任何其他可升级牌时兜底。" : string.Empty);
        return new ChoiceEvaluation(card.SelectionId, score, reason, community);
    }

    private static double SynergyScore(RunStateSummary run, CardState card)
    {
        double score = 0d;
        if (PolicyText.HasKeyword(card.Keywords, "MULTI_HIT"))
        {
            score += 8d;
            if (run.Deck.Any(owned => PolicyText.HasKeyword(owned.Keywords, "STRENGTH")))
                score += 5d;
        }
        var ownedKeywords = run.Deck.SelectMany(owned => owned.Keywords)
            .Concat(run.Relics.SelectMany(relic => relic.Keywords));
        score += Math.Min(6d, PolicyText.MatchingKeywords(card.Keywords, ownedKeywords));
        int copies = run.Deck.Count(owned => string.Equals(owned.Id, card.Id, StringComparison.OrdinalIgnoreCase));
        score += Math.Min(4d, Math.Max(0, copies - 1) * 1.5d);
        return score;
    }

    private static double MechanicsScore(CardState card, IReadOnlyList<CodexCardDefinition>? definitions)
    {
        CodexCardDefinition? definition = definitions?.FirstOrDefault(item =>
            string.Equals(item.Id, card.Id, StringComparison.OrdinalIgnoreCase));
        if (definition?.Upgrade is not { } upgrade)
            return 0d;
        double score = 0d;
        foreach ((string key, JsonElement raw) in upgrade)
        {
            double value = Number(raw);
            switch (key.ToLowerInvariant())
            {
                case "cost":
                    if (definition.Cost.HasValue)
                    {
                        int upgradedCost = (int)Math.Round(value);
                        int reduction = Math.Max(0, definition.Cost.Value - upgradedCost);
                        score += reduction * (definition.Cost.Value > 1 ? 28d : 20d);
                        if (upgradedCost < definition.Cost.Value && upgradedCost == 0)
                            score += 4d;
                    }
                    break;
                case "add_innate": score += 24d; break;
                case "remove_exhaust": score += 22d; break;
                case "energy": score += 18d * value; break;
                case "cards": score += 10d * value; break;
                case "damage":
                    int hits = Math.Max(1, definition.HitCount ?? 1);
                    score += 1.25d * value * (1d + (hits - 1) * 0.35d);
                    break;
                case "extradamage": score += 2d * value; break;
                case "block": score += value; break;
                case "repeat": score += 9d * value; break;
                case "attacks": score += 7d * value; break;
                case "strengthpower": score += 9d * value; break;
                case "strength": score += 4d * value; break;
                case "power": score += 7d * value; break;
                case "vulnerable": score += 4d * value; break;
                case "description_changed": score += 10d; break;
                case "maxhp": score += 8d * value; break;
                case "heal": score += 1.5d * value; break;
                case "increase": score += 4d * value; break;
                case "damageback": score += 2d * value; break;
                case "calculationbase":
                case "calculationextra": score += 3d * value; break;
                default:
                    if (key.EndsWith("power", StringComparison.OrdinalIgnoreCase) && value > 0d)
                        score += 4d * value;
                    break;
            }
        }
        if (!string.IsNullOrWhiteSpace(definition.UpgradeDescription))
            score += 4d;
        return Math.Clamp(score, 0d, 60d);
    }

    private static double Number(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double number))
            return number;
        if (value.ValueKind == JsonValueKind.String)
        {
            string? text = value.GetString()?.Trim().TrimStart('+');
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number))
                return number;
        }
        return 0d;
    }

    private static (double Score, long SampleSize, double? Elo, double? Percentile) CommunityScore(
        string character,
        string cardId,
        CodexSnapshot? codex)
    {
        CodexCharacterCache? cache = codex?.ForCharacter(character);
        if (cache == null)
            return (0d, 0L, null, null);
        CodexUpgradeMetric? metric = cache.Upgrades.Rows.FirstOrDefault(row =>
            string.Equals(row.Id, cardId, StringComparison.OrdinalIgnoreCase));
        if (metric?.Elo is not double elo)
            return (0d, metric?.Picks ?? 0L, null, null);
        var ranked = cache.Upgrades.Rows.Where(row => row.Elo.HasValue && row.Picks > 0).ToArray();
        if (ranked.Length == 0)
            return (0d, metric.Picks, elo, null);
        double below = ranked.Count(row => row.Elo!.Value < elo);
        double equal = ranked.Count(row => row.Elo!.Value == elo);
        double percentile = (below + equal * 0.5d) / ranked.Length;
        double confidence = metric.Picks / (metric.Picks + 60d);
        double eloScore = (percentile - 0.5d) * 50d * confidence;
        double baseline = CommunityStatistics.WeightedMean(
            cache.Upgrades.Rows.Select(row => (row.WinRate, row.Picks)),
            cache.Cards.BaselineWinRate ?? 0d);
        double winScore = Math.Clamp(
            (CommunityStatistics.Shrink(metric.WinRate, baseline, metric.Picks, 180d) - baseline) * 0.18d,
            -5d,
            5d);
        return (Math.Clamp(eloScore + winScore, -30d, 30d), metric.Picks, elo, percentile);
    }
}
