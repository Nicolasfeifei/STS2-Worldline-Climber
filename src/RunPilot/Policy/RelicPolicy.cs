using CombatSolver.RunPilot.Data;

namespace CombatSolver.RunPilot.Policy;

public static class RelicPolicy
{
    public static DecisionResult ChooseRelic(
        RunStateSummary run,
        IReadOnlyList<RelicState> choices,
        CodexSnapshot? codex = null)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(choices);
        if (choices.Count == 0)
        {
            return new DecisionResult(
                DecisionKind.Relic,
                DecisionStatus.NoAction,
                null,
                "没有可选遗物或 Ancient。",
                0d,
                []);
        }

        var ranked = PolicyText.Rank(choices.Select(choice => ScoreRelic(run, choice, codex)));
        var best = ranked[0];
        return new DecisionResult(
            DecisionKind.Relic,
            DecisionStatus.Execute,
            best.Id,
            $"选择 {(choices.First(choice => choice.Id == best.Id).IsAncient ? "Ancient" : "遗物")} {best.Id}：{best.Reason}",
            best.Score,
            ranked);
    }

    public static ChoiceEvaluation ScoreRelic(
        RunStateSummary run,
        RelicState relic,
        CodexSnapshot? codex = null)
    {
        var score = relic.Rarity switch
        {
            RelicRarity.Starter => 35d,
            RelicRarity.Common => 44d,
            RelicRarity.Uncommon => 49d,
            RelicRarity.Rare => 57d,
            RelicRarity.Shop => 50d,
            RelicRarity.Event => 48d,
            RelicRarity.Boss => 58d,
            RelicRarity.Ancient => 54d,
            RelicRarity.Special => 43d,
            _ => 40d
        };
        if (relic.IsAncient)
        {
            score += 3d;
        }

        var ownedKeywords = run.Deck.SelectMany(card => card.Keywords)
            .Concat(run.Relics.SelectMany(owned => owned.Keywords))
            .ToArray();
        var matches = PolicyText.MatchingKeywords(relic.Keywords, ownedKeywords);
        var synergy = Math.Min(15d, matches * 3d);
        score += synergy;
        var duplicatePenalty = run.Relics.Count(owned => string.Equals(owned.Id, relic.Id, StringComparison.OrdinalIgnoreCase)) * 16d;
        score -= duplicatePenalty;

        var (community, sampleSize) = CommunityAdjustment(run.Character, relic, codex);
        score += community;
        string temporary = "";
        if (relic.Id == "PAELS_TOOTH")
        {
            // Five eligible cards leave at once, then return upgraded in random order.
            var weak = run.Deck.Where(c => c.Removable && c.CanUpgrade && !c.Upgraded && DeckPolicy.IsExpendable(c)).ToArray();
            int attacks = run.Deck.Count(c => c.Type == CardType.Attack);
            int blocks = run.Deck.Count(CardPolicy.Blocks);
            int spare = weak.Length
                - Math.Max(0, weak.Count(c => c.Type == CardType.Attack) - Math.Max(0, attacks - 2))
                - Math.Max(0, weak.Count(CardPolicy.Blocks) - Math.Max(0, blocks - 2));
            bool safe = spare >= 5 && run.Deck.Count >= 12 && run.HpRatio >= 0.4;
            score += safe ? 3d : -45d;
            temporary = safe ? " 可暂存五张低价值牌。" : " 暂存五张会削弱近期战力，降低优先级。";
        }
        var reason = $"稀有度与当前构筑评估，关键词协同 {synergy:0.##}，重复惩罚 {duplicatePenalty:0.##}，" +
                     $"社区弱修正 {community:0.##}（n={sampleSize}）。" + temporary;
        return new ChoiceEvaluation(relic.Id, score, reason, community);
    }

    private static (double Adjustment, long SampleSize) CommunityAdjustment(
        string character,
        RelicState relic,
        CodexSnapshot? codex)
    {
        var cache = codex?.ForCharacter(character);
        if (cache is null)
        {
            return (0d, 0L);
        }

        var ids = new[] { relic.Id, relic.AncientId }
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id!)
            .ToArray();
        var metric = cache.Relics.Rows.FirstOrDefault(row =>
            ids.Any(id => string.Equals(row.Id, id, StringComparison.OrdinalIgnoreCase)));
        if (metric is null)
        {
            return (0d, 0L);
        }

        var sampleSize = metric.LiftN ?? metric.Picks;
        var adjustment = CommunityStatistics.WeakMetricAdjustment(
            metric.Lift,
            metric.WinRate,
            cache.Relics.BaselineWinRate,
            sampleSize);
        return (adjustment, sampleSize);
    }
}
