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
        => UpgradePolicy.Score(run, card, codex);

    public static DecisionResult ChooseRemoval(RunStateSummary run)
    {
        ArgumentNullException.ThrowIfNull(run);
        var eligible = run.Deck.Where(c => c.Removable && IsExpendable(c)).ToArray();
        if (eligible.Length == 0)
        {
            return new DecisionResult(
                DecisionKind.RemoveCard,
                DecisionStatus.NoAction,
                null,
                "没有值得主动移除的牌。",
                0d,
                []);
        }

        var ranked = PolicyText.Rank(eligible.Select(card => ScoreRemoval(run, card)));
        var best = ranked[0];
        return new DecisionResult(
            DecisionKind.RemoveCard,
            DecisionStatus.Execute,
            best.Id,
            $"删除 {best.Id}：{best.Reason}",
            best.Score,
            ranked);
    }

    internal static bool IsBasic(CardState card) => card.Rarity == CardRarity.Starter &&
        (card.Id is "STRIKE" or "DEFEND" || card.Id.StartsWith("STRIKE_", StringComparison.Ordinal)
            || card.Id.StartsWith("DEFEND_", StringComparison.Ordinal));

    internal static bool IsExpendable(CardState card)
        => card.Type is CardType.Curse or CardType.Status || (IsBasic(card) && !card.Enchanted);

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
            CardRarity.Starter when IsBasic(card) => card.Type == CardType.Attack ? 60d : 52d,
            CardRarity.Starter => -10d,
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

        if (card.Enchanted)
            score -= 45d;

        var reason = card.Type == CardType.Curse
            ? "优先移除诅咒，直接降低抽牌与战斗风险。"
            : card.Type == CardType.Status
                ? "优先移除状态牌，降低卡组阻塞。"
                : "优先移除普通打击和防御，保留专属初始牌、升级和附魔。";
        return new ChoiceEvaluation(card.SelectionId, score, reason);
    }

    internal static ChoiceEvaluation ScoreRemoval(RunStateSummary run, CardState card, bool temporary = false)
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
        score += Math.Clamp(duplicateCount - 1, 0, 4) * 4d;
        if (!IsBasic(card))
        {
            if (duplicateCount <= 1)
                score -= 12d;
            if (CardPolicy.DrawsCards(card))
                score -= 14d;
        }
        // Re-evaluate after each pick. Pael returns only one random card per combat.
        int floor = temporary ? 2 : 1;
        if (card.Type == CardType.Attack && playable.Count(c => c.Type == CardType.Attack) <= floor)
            score -= 100d;
        if (CardPolicy.Blocks(card) && playable.Count(CardPolicy.Blocks) <= floor)
            score -= 100d;
        if (run.Deck.Count < 10)
        {
            score -= 5d;
        }

        return evaluation with
        {
            Score = score,
            Reason = evaluation.Reason + $" 剩余卡组修正后评分 {score:0.##}。"
        };
    }
}
