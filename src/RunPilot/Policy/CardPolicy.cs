using CombatSolver.RunPilot.Data;

namespace CombatSolver.RunPilot.Policy;

public static class CardPolicy
{
    public const string SkipId = "SKIP";

    public static double SkipValue(RunStateSummary run) =>
        48d + Math.Min(15d, Math.Max(0, run.Deck.Count - 18) * 1.1d) + Math.Max(0, run.Act - 1) * 2d;

    internal static bool Blocks(CardState card) => PolicyText.HasKeyword(card.Keywords, "BLOCK")
        || (DeckPolicy.IsBasic(card) && card.Type == CardType.Skill);

    // CardsVar also counts generated, discarded and exhausted cards, so it is not a draw flag.
    internal static bool DrawsCards(CardState card) => PolicyText.HasKeyword(card.Keywords, "DRAW")
        || card.Id is "POMMEL_STRIKE" or "SHRUG_IT_OFF" or "OFFERING" or "BATTLE_TRANCE" or "BURNING_PACT"
            or "BACKFLIP" or "ACROBATICS" or "ADRENALINE" or "DAGGER_THROW" or "ESCAPE_PLAN"
            or "SKIM" or "COOLHEADED" or "OVERCLOCK" or "SWEEPING_BEAM" or "FINESSE" or "FLASH_OF_STEEL"
            or "MASTER_OF_STRATEGY" or "THINKING_AHEAD" or "NEUROSURGE" or "GLIMMER";

    public static DecisionResult ChooseCardReward(
        RunStateSummary run,
        IReadOnlyList<CardState> choices,
        CodexSnapshot? codex = null,
        bool allowSkip = true)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(choices);
        if (choices.Count == 0 && !allowSkip)
        {
            return new DecisionResult(
                DecisionKind.CardReward,
                DecisionStatus.NoAction,
                null,
                "没有可选卡牌。",
                0d,
                []);
        }

        var evaluations = choices.Select(card => ScoreCard(run, card, codex)).ToList();
        if (allowSkip)
        {
            var skipScore = SkipValue(run);
            evaluations.Add(new ChoiceEvaluation(SkipId, skipScore, "跳过：不增加卡组稀释，诅咒或低协同卡可跳过。"));
        }

        var ranked = PolicyText.Rank(evaluations);
        var best = ranked[0];
        return new DecisionResult(
            DecisionKind.CardReward,
            DecisionStatus.Execute,
            best.Id,
            best.Id == SkipId ? "跳过本次卡牌奖励。" : $"选择 {best.Id}：{best.Reason}",
            best.Score,
            ranked);
    }

    public static ChoiceEvaluation ScoreCard(
        RunStateSummary run,
        CardState card,
        CodexSnapshot? codex = null)
    {
        var score = card.Type switch
        {
            CardType.Attack => 48d,
            CardType.Skill => 47d,
            CardType.Power => 52d,
            CardType.Status => -65d,
            CardType.Curse => -120d,
            _ => 39d
        };
        score += card.Rarity switch
        {
            CardRarity.Starter => -4d,
            CardRarity.Uncommon => 6d,
            CardRarity.Rare => 10d,
            CardRarity.Special => 2d,
            CardRarity.Curse => -15d,
            _ => 0d
        };
        score += card.Cost switch
        {
            < 0 => 1d,
            0 => 5d,
            1 => 8d,
            2 => 2d,
            3 => -9d,
            _ => -18d
        };
        if (card.Upgraded)
        {
            score += 4d;
        }

        var playable = run.Deck.Where(owned => owned.Type is not CardType.Curse and not CardType.Status).ToArray();
        var total = Math.Max(1, playable.Length);
        var attackRatio = playable.Count(owned => owned.Type == CardType.Attack) / (double)total;
        var skillRatio = playable.Count(owned => owned.Type == CardType.Skill) / (double)total;
        var powerRatio = playable.Count(owned => owned.Type == CardType.Power) / (double)total;
        var targetAttack = run.Deck.Count < 14 ? 0.42d : 0.34d;
        var needAdjustment = card.Type switch
        {
            CardType.Attack => (targetAttack - attackRatio) * 48d,
            CardType.Skill => (0.38d - skillRatio) * 38d,
            CardType.Power => powerRatio < 0.08d ? 10d : powerRatio > 0.25d ? -18d : 3d,
            _ => 0d
        };
        score += needAdjustment;

        var duplicateCount = run.Deck.Count(owned => string.Equals(owned.Id, card.Id, StringComparison.OrdinalIgnoreCase));
        var duplicatePenalty = duplicateCount * (card.Rarity == CardRarity.Rare ? 2d : 4d);
        score -= duplicatePenalty;
        double role = 0;
        if (card.Type == CardType.Attack && run.Act == 1 &&
            playable.Count(c => c.Type == CardType.Attack && c.Rarity != CardRarity.Starter) < 2)
            role += 10d;
        if (Blocks(card) && playable.Count(Blocks) * 4 < total)
            role += 9d;
        if (DrawsCards(card))
            role += playable.Count(DrawsCards) * 6 < total ? 10d : 3d;
        if (card.Cost >= 2 && playable.Count(c => c.Cost >= 2) * 3 >= total)
            role -= 8d;
        if (card.Type == CardType.Power && duplicateCount > 0)
            role -= 8d;
        score += role;

        var ownedKeywords = run.Deck.SelectMany(owned => owned.Keywords)
            .Concat(run.Relics.SelectMany(relic => relic.Keywords))
            .ToArray();
        var keywordMatches = PolicyText.MatchingKeywords(card.Keywords, ownedKeywords);
        var synergy = Math.Min(12d, keywordMatches * 2d);
        if (card.Type == CardType.Attack && PolicyText.HasKeyword(card.Keywords, "MULTI_HIT") &&
            PolicyText.HasKeyword(ownedKeywords, "STRENGTH"))
        {
            synergy += 8d;
        }

        if (card.Type == CardType.Skill && PolicyText.HasKeyword(card.Keywords, "BLOCK") &&
            PolicyText.HasKeyword(ownedKeywords, "DEXTERITY"))
        {
            synergy += 5d;
        }

        if (card.Type == CardType.Power && run.Relics.Any(relic =>
                PolicyText.MatchingKeywords(card.Keywords, relic.Keywords) > 0))
        {
            synergy += 3d;
        }

        score += synergy;
        var (community, sampleSize) = CommunityAdjustment(run.Character, card, codex);
        score += community;
        var reason = $"卡组需求 {needAdjustment:0.##}，输出、格挡、过牌与费用修正 {role:0.##}，关键词协同 {synergy:0.##}，" +
                     $"重复惩罚 {duplicatePenalty:0.##}，社区弱修正 {community:0.##}（n={sampleSize}）。";
        return new ChoiceEvaluation(card.SelectionId, score, reason, community);
    }

    private static (double Adjustment, long SampleSize) CommunityAdjustment(
        string character,
        CardState card,
        CodexSnapshot? codex)
    {
        var cache = codex?.ForCharacter(character);
        if (cache is null)
        {
            return (0d, 0L);
        }

        var metric = cache.Cards.Rows
            .Where(row => string.Equals(row.Id, card.Id, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(row => row.Upgraded == card.Upgraded)
            .FirstOrDefault();
        if (metric is null)
        {
            return (0d, 0L);
        }

        var sampleSize = metric.LiftN ?? metric.Picks;
        var adjustment = CommunityStatistics.WeakMetricAdjustment(
            metric.Lift,
            metric.WinRate,
            cache.Cards.BaselineWinRate,
            sampleSize);
        return (adjustment, sampleSize);
    }
}
