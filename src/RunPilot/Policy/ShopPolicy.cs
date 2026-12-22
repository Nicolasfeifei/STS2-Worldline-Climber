using CombatSolver.RunPilot.Data;

namespace CombatSolver.RunPilot.Policy;

public static class ShopPolicy
{
    public static DecisionResult ChoosePurchase(
        RunStateSummary run,
        IReadOnlyList<ShopItem> items,
        CodexSnapshot? codex = null,
        int? goldReserve = null,
        int cardsBought = 0)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(items);
        if (items.Count == 0)
        {
            return new DecisionResult(
                DecisionKind.Shop,
                DecisionStatus.NoAction,
                null,
                "商店没有商品。",
                0d,
                []);
        }

        int reserve = Math.Max(0, goldReserve ?? 0);
        int savings = run.Act >= 3 ? 0 : 55;
        var evaluated = items.Select(item => (item, value: EvaluateItem(run, item, codex, reserve, cardsBought))).ToArray();
        var choices = evaluated.Where(x => x.value.CanBuy && x.value.NetValue > 0)
            .OrderByDescending(x => x.item.Kind == ShopItemKind.Relic)
            .ThenByDescending(x => x.value.NetValue).ThenBy(x => x.item.Id, StringComparer.Ordinal).ToArray();
        // Small vanilla inventory. Keep the best affordable combination and buy only its first
        // item. Inventory, prices, deck and available slots are recaptured after each purchase.
        double optimum = 0;
        int first = -1;
        void Search(int start, int gold, int slots, int cards, double net, int initial)
        {
            double total = net - Math.Max(0, Math.Min(run.Gold, savings) - gold) * 0.45;
            if (total > optimum)
                (optimum, first) = (total, initial);
            for (int i = start; i < choices.Length; i++)
            {
                var (item, value) = choices[i];
                bool card = item.Kind == ShopItemKind.Card;
                bool potion = item.Kind == ShopItemKind.Potion;
                if (gold - item.Price < reserve || (potion && slots <= 0) || (card && cards > 0))
                    continue;
                Search(i + 1, gold - item.Price, slots - (potion ? 1 : 0), cards + (card ? 1 : 0),
                    net + value.NetValue, initial < 0 ? i : initial);
            }
        }
        Search(0, run.Gold, run.PotionCapacity - run.PotionCount, 0, 0, -1);
        var ranked = PolicyText.Rank(evaluated.Select(x => x.value.Evaluation));
        if (first < 0)
            return new(DecisionKind.Shop, DecisionStatus.NoAction, null, "保留金币，当前商品不足以改善构筑。", 0, ranked);
        var (chosen, best) = choices[first];
        return new DecisionResult(
            DecisionKind.Shop,
            DecisionStatus.Execute,
            best.Evaluation.Id,
            $"购买 {best.Evaluation.Id}，价格 {chosen.Price}，组合净收益 {optimum:0.##}。" +
            (best.TargetId is null ? "" : $" 删牌目标 {best.TargetId}。"),
            best.NetValue,
            ranked, TargetId: best.TargetId, ShopEntryId: chosen.EntryId);
    }

    private static ShopEvaluation EvaluateItem(
        RunStateSummary run,
        ShopItem item,
        CodexSnapshot? codex,
        int reserve, int cardsBought)
    {
        double purchaseValue;
        string valueReason;
        string? targetId = null;
        switch (item.Kind)
        {
            case ShopItemKind.Card:
                var card = item.Card ?? new CardState(item.Id, CardType.Unknown, CardRarity.Unknown, 1, item.Keywords ?? []);
                var cardEvaluation = CardPolicy.ScoreCard(run, card, codex);
                double gain = cardEvaluation.Score - CardPolicy.SkipValue(run);
                // Free rewards are plentiful. Ordinary cards must also justify giving up
                // the next shop's budget. Only a large improvement can use the last coins.
                purchaseValue = Math.Clamp((gain - 7) * 4 - cardsBought * 50, 0, 145);
                if (run.Act < 3 && run.Gold - item.Price < 55 && gain < 31)
                    purchaseValue = 0;
                valueReason = $"卡牌构筑价值 {cardEvaluation.Score:0.##}";
                break;
            case ShopItemKind.Relic:
                var relic = item.Relic ?? new RelicState(item.Id, RelicRarity.Unknown, item.Keywords ?? []);
                var relicEvaluation = RelicPolicy.ScoreRelic(run, relic, codex);
                double fair = relic.Rarity switch
                {
                    RelicRarity.Common => 175, RelicRarity.Uncommon => 225, RelicRarity.Rare => 275, _ => 200
                };
                double fit = relic.Id switch
                {
                    "CHEMICAL_X" => run.Deck.Any(c => c.Cost < 0) ? 65 : -135,
                    "POTION_BELT" when run.Relics.Any(r => r.Id == "DELICATE_FROND") => 90,
                    "MEMBERSHIP_CARD" => run.Act >= 3 && run.Gold - item.Price < 150 ? -95 : 45,
                    "MUMMIFIED_HAND" => Math.Clamp(run.Deck.Count(c => c.Type == CardType.Power) * 36 - 88, -88, 80),
                    "KUNAI" or "SHURIKEN" or "ORNAMENTAL_FAN" =>
                        DensityFit(run, c => c.Type == CardType.Attack && c.Cost is 0 or 1),
                    "LETTER_OPENER" => DensityFit(run, c => c.Type == CardType.Skill && c.Cost is 0 or 1),
                    "STRIKE_DUMMY" => Math.Clamp(run.Deck.Count(c => PolicyText.HasKeyword(c.Keywords, "STRIKE")) * 28 - 85, -85, 45),
                    "FROZEN_EGG" or "MOLTEN_EGG" or "TOXIC_EGG" => run.Act switch { 1 => 27, 2 => -18, _ => -110 },
                    "BAG_OF_PREPARATION" or "GAMBLING_CHIP" => run.Deck.Count >= 18 ? 42 : 17,
                    "ORICHALCUM" when run.Deck.Count(CardPolicy.Blocks) * 4 < run.Deck.Count => 30,
                    _ => 0
                };
                purchaseValue = fair + 57 + (relicEvaluation.Score - 48) * 3 + fit;
                if (run.Relics.Any(r => r.Id == relic.Id))
                    purchaseValue = 0;
                valueReason = $"遗物构筑价值 {relicEvaluation.Score:0.##}";
                break;
            case ShopItemKind.Potion:
                var ownedKeywords = run.Deck.SelectMany(cardState => cardState.Keywords)
                    .Concat(run.Relics.SelectMany(relicState => relicState.Keywords));
                purchaseValue = run.Relics.Any(relic => string.Equals(relic.Id, "DELICATE_FROND", StringComparison.OrdinalIgnoreCase))
                    ? 0d
                    : 55d + Math.Min(12d, PolicyText.MatchingKeywords(item.Keywords, ownedKeywords) * 3d);
                if (run.HpRatio < 0.35d && PolicyText.HasKeyword(item.Keywords, "HEAL"))
                {
                    purchaseValue += 20d;
                }

                valueReason = "药水应急价值与关键词协同";
                break;
            case ShopItemKind.CardRemoval:
                var removal = DeckPolicy.ChooseRemoval(run);
                targetId = removal.SelectedId;
                var highValueRemoval = run.Deck.Any(card => card.Removable && card.Type is CardType.Curse or CardType.Status);
                purchaseValue = removal.Status == DecisionStatus.Execute
                    ? (highValueRemoval
                        ? 90d + Math.Max(0d, removal.Score) * 1.4d
                        : 20d + Math.Max(0d, removal.Score) * 0.8d + (run.Deck.Count > 20 ? 20d : 0d))
                    : 0d;
                valueReason = $"删牌价值 {removal.Score:0.##}，目标 {targetId ?? "无"}";
                break;
            default:
                purchaseValue = 0d;
                valueReason = "未知商品";
                break;
        }

        var community = ShopCommunityAdjustment(run, item, codex);
        purchaseValue += community * 1.5d;
        var price = Math.Max(0, item.Price);
        var net = purchaseValue - price;
        string? blockReason = null;
        if (!item.IsAvailable || item.Price < 0 || purchaseValue <= 0)
        {
            blockReason = "商品不可用";
        }
        else if (item.Kind == ShopItemKind.Potion && run.PotionCount >= run.PotionCapacity)
        {
            blockReason = "药水空位不足";
        }
        else if (item.Kind == ShopItemKind.CardRemoval && targetId is null)
        {
            blockReason = "没有可删除的牌";
        }
        else if (price > run.Gold)
        {
            blockReason = "金币不足";
        }
        else if (run.Gold - price < reserve)
        {
            blockReason = "购买后会低于金币储备";
        }

        var canBuy = blockReason is null;
        var evaluationScore = canBuy ? net : -100_000d + net;
        var reason = $"{valueReason}，商店社区弱修正 {community:0.##}，价格 {price}，净值 {net:0.##}。" +
                     (blockReason is null ? "" : $" 不可购买：{blockReason}。");
        return new ShopEvaluation(
            new ChoiceEvaluation(item.Id, evaluationScore, reason, community),
            targetId,
            net,
            canBuy,
            blockReason);
    }

    private static double DensityFit(RunStateSummary run, Func<CardState, bool> qualifies)
        => Math.Clamp(300d * run.Deck.Count(qualifies) / Math.Max(1, run.Deck.Count) - 90, -90, 60);

    private static double ShopCommunityAdjustment(
        RunStateSummary run,
        ShopItem item,
        CodexSnapshot? codex)
    {
        var rows = codex?.Global?.Shops.Rows;
        if (rows is null || item.Kind == ShopItemKind.CardRemoval)
        {
            return 0d;
        }

        var entityType = item.Kind switch
        {
            ShopItemKind.Card => "cards",
            ShopItemKind.Relic => "relics",
            ShopItemKind.Potion => "potions",
            _ => ""
        };
        var metric = rows.FirstOrDefault(row =>
            string.Equals(row.EntityType, entityType, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(row.Id, item.Id, StringComparison.OrdinalIgnoreCase));
        if (metric is null)
        {
            return 0d;
        }

        var baseline = CommunityStatistics.WeightedMean(rows
            .Where(row => string.Equals(row.EntityType, entityType, StringComparison.OrdinalIgnoreCase))
            .Select(row => (row.WinRate, row.Bought)));
        var sampleSize = metric.LiftN ?? metric.Bought;
        return CommunityStatistics.WeakMetricAdjustment(metric.Lift, metric.WinRate, baseline, sampleSize);
    }

    private sealed record ShopEvaluation(
        ChoiceEvaluation Evaluation,
        string? TargetId,
        double NetValue,
        bool CanBuy,
        string? BlockReason);
}
