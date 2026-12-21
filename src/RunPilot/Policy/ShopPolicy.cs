using CombatSolver.RunPilot.Data;

namespace CombatSolver.RunPilot.Policy;

public static class ShopPolicy
{
    public static DecisionResult ChoosePurchase(
        RunStateSummary run,
        IReadOnlyList<ShopItem> items,
        CodexSnapshot? codex = null,
        int? goldReserve = null)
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

        var reserve = Math.Max(0, goldReserve ?? (25 + Math.Max(1, run.Act) * 5));
        var evaluated = items.Select(item => EvaluateItem(run, item, codex, reserve)).ToArray();
        var best = evaluated
            .OrderByDescending(item => item.Evaluation.Score)
            .ThenBy(item => item.Evaluation.Id, StringComparer.Ordinal)
            .First();
        if (!best.CanBuy || best.NetValue <= 0d)
        {
            var reason = best.CanBuy ? "最佳商品净值不为正" : best.BlockReason;
            return new DecisionResult(
                DecisionKind.Shop,
                DecisionStatus.NoAction,
                null,
                $"不购买：{reason}；保留金币储备 {reserve}。",
                best.NetValue,
                PolicyText.Rank(evaluated.Select(item => item.Evaluation)));
        }

        return new DecisionResult(
            DecisionKind.Shop,
            DecisionStatus.Execute,
            best.Evaluation.Id,
            $"购买 {best.Evaluation.Id}：价值减价格净值 {best.NetValue:0.##}，购买后保留金币储备 {reserve}。" +
            (best.TargetId is null ? "" : $" 删牌目标 {best.TargetId}。"),
            best.NetValue,
            PolicyText.Rank(evaluated.Select(item => item.Evaluation)),
            TargetId: best.TargetId);
    }

    private static ShopEvaluation EvaluateItem(
        RunStateSummary run,
        ShopItem item,
        CodexSnapshot? codex,
        int reserve)
    {
        double purchaseValue;
        string valueReason;
        string? targetId = null;
        switch (item.Kind)
        {
            case ShopItemKind.Card:
                var card = item.Card ?? new CardState(item.Id, CardType.Unknown, CardRarity.Unknown, 1, item.Keywords ?? []);
                var cardEvaluation = CardPolicy.ScoreCard(run, card, codex);
                purchaseValue = Math.Max(0d, cardEvaluation.Score) * 1.6d;
                valueReason = $"卡牌构筑价值 {cardEvaluation.Score:0.##}";
                break;
            case ShopItemKind.Relic:
                var relic = item.Relic ?? new RelicState(item.Id, RelicRarity.Unknown, item.Keywords ?? []);
                var relicEvaluation = RelicPolicy.ScoreRelic(run, relic, codex);
                purchaseValue = 35d + Math.Max(0d, relicEvaluation.Score) * 3.0d;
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
        if (!item.IsAvailable)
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
