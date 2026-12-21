using CombatSolver.RunPilot.Data;

namespace CombatSolver.RunPilot.Policy;

public static class DeckPolicy
{
    public static DecisionResult ChooseUpgrade(
        RunStateSummary run,
        IReadOnlyList<CardState>? candidates = null,
        CodexSnapshot? codex = null)
    {
        ArgumentNullException.ThrowIfNull(run);
        var pool = candidates ?? run.Deck;
        var eligible = pool.Where(card => !card.Upgraded && card.Type is not CardType.Curse and not CardType.Status).ToArray();
        if (eligible.Length == 0)
        {
            return new DecisionResult(
                DecisionKind.Upgrade,
                DecisionStatus.NoAction,
                null,
                "没有可升级的非诅咒/状态牌。",
                0d,
                []);
        }

        var ranked = PolicyText.Rank(eligible.Select(card => ScoreUpgrade(run, card, codex)));
        var best = ranked[0];
        return new DecisionResult(
            DecisionKind.Upgrade,
            DecisionStatus.Execute,
            best.Id,
            $"升级 {best.Id}：{best.Reason}",
            best.Score,
            ranked);
    }

    public static ChoiceEvaluation ScoreUpgrade(
        RunStateSummary run,
        CardState card,
        CodexSnapshot? codex = null)
    {
        var score = card.Type switch
        {
            CardType.Power => 69d,
            CardType.Attack => 59d,
            CardType.Skill => 57d,
            _ => 20d
        };
        score += card.Rarity switch
        {
            CardRarity.Rare => 7d,
            CardRarity.Uncommon => 4d,
            CardRarity.Starter => 1d,
            _ => 0d
        };
        score += card.Cost switch
        {
            0 or 1 => 4d,
            2 => 1d,
            >= 3 => -3d,
            _ => 0d
        };

        var copies = run.Deck.Count(owned => string.Equals(owned.Id, card.Id, StringComparison.OrdinalIgnoreCase));
        var multiCastValue = Math.Min(6d, Math.Max(0, copies - 1) * 2d);
        score += multiCastValue;
        var synergy = 0d;
        if (PolicyText.HasKeyword(card.Keywords, "MULTI_HIT"))
        {
            synergy += 8d;
            if (run.Deck.Any(owned => PolicyText.HasKeyword(owned.Keywords, "STRENGTH")))
            {
                synergy += 5d;
            }
        }

        var ownedKeywords = run.Deck.SelectMany(owned => owned.Keywords)
            .Concat(run.Relics.SelectMany(relic => relic.Keywords));
        synergy += Math.Min(6d, PolicyText.MatchingKeywords(card.Keywords, ownedKeywords));
        score += synergy;

        var (community, sampleSize) = UpgradeCommunityAdjustment(run.Character, card.Id, codex);
        score += community;
        var reason = $"升级收益按牌型、费用、复制数与关键词评估；协同 {synergy:0.##}，" +
                     $"社区弱修正 {community:0.##}（n={sampleSize}）。";
        return new ChoiceEvaluation(card.SelectionId, score, reason, community);
    }

    public static DecisionResult ChooseRemoval(RunStateSummary run)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (run.Deck.Count == 0)
        {
            return new DecisionResult(
                DecisionKind.RemoveCard,
                DecisionStatus.NoAction,
                null,
                "卡组为空，没有可删除的牌。",
                0d,
                []);
        }

        var ranked = PolicyText.Rank(run.Deck.Select(card => ScoreRemoval(run, card)));
        var best = ranked[0];
        return new DecisionResult(
            DecisionKind.RemoveCard,
            DecisionStatus.Execute,
            best.Id,
            $"删除 {best.Id}：{best.Reason}",
            best.Score,
            ranked);
    }

    public static ChoiceEvaluation ScoreRemoval(CardState card)
    {
        var score = card.Type switch
        {
            CardType.Curse => 145d,
            CardType.Status => 115d,
            _ => 20d
        };
        score += card.Rarity switch
        {
            CardRarity.Starter => 30d,
            CardRarity.Common => 10d,
            CardRarity.Uncommon => -4d,
            CardRarity.Rare => -25d,
            CardRarity.Special => -5d,
            CardRarity.Curse => 12d,
            _ => 0d
        };
        if (card.Upgraded)
        {
            score -= 25d;
        }

        if (card.Cost >= 3)
        {
            score += 4d;
        }

        var reason = card.Type == CardType.Curse
            ? "优先移除诅咒，直接降低抽牌与战斗风险。"
            : card.Type == CardType.Status
                ? "优先移除状态牌，降低卡组阻塞。"
                : "按基础牌、升级状态、稀有度与费用评估删牌收益。";
        return new ChoiceEvaluation(card.SelectionId, score, reason);
    }

    internal static ChoiceEvaluation ScoreRemoval(RunStateSummary run, CardState card)
    {
        var evaluation = ScoreRemoval(card);
        var score = evaluation.Score;
        if (card.Type is CardType.Curse or CardType.Status)
        {
            return evaluation;
        }

        var playable = run.Deck.Where(owned => owned.Type is not CardType.Curse and not CardType.Status).ToArray();
        var total = Math.Max(1, playable.Length);
        if (card.Type == CardType.Attack)
        {
            var ratio = playable.Count(owned => owned.Type == CardType.Attack) / (double)total;
            score += ratio > 0.38d ? 14d : -9d;
        }
        else if (card.Type == CardType.Skill)
        {
            var ratio = playable.Count(owned => owned.Type == CardType.Skill) / (double)total;
            score += ratio > 0.44d ? 12d : -6d;
        }
        else if (card.Type == CardType.Power)
        {
            score -= 28d;
        }

        var duplicateCount = run.Deck.Count(owned => string.Equals(owned.Id, card.Id, StringComparison.OrdinalIgnoreCase));
        score += Math.Max(0, duplicateCount - 1) * 4d;
        if (run.Deck.Count < 10)
        {
            score -= 5d;
        }

        return evaluation with
        {
            Score = score,
            Reason = evaluation.Reason + $" 当前卡组攻击/技能比例与重复数修正后评分 {score:0.##}。"
        };
    }

    private static (double Adjustment, long SampleSize) UpgradeCommunityAdjustment(
        string character,
        string cardId,
        CodexSnapshot? codex)
    {
        var cache = codex?.ForCharacter(character);
        if (cache is null)
        {
            return (0d, 0L);
        }

        var metric = cache.Upgrades.Rows.FirstOrDefault(row =>
            string.Equals(row.Id, cardId, StringComparison.OrdinalIgnoreCase));
        if (metric is null)
        {
            return (0d, 0L);
        }

        var baseline = CommunityStatistics.WeightedMean(
            cache.Upgrades.Rows.Select(row => (row.WinRate, row.Picks)),
            cache.Cards.BaselineWinRate ?? 0d);
        var adjustment = Math.Clamp(
            (CommunityStatistics.Shrink(metric.WinRate, baseline, metric.Picks, 250d) - baseline) * 0.25d,
            -5d,
            5d);
        return (adjustment, metric.Picks);
    }
}
