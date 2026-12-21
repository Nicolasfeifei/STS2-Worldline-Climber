using CombatSolver.RunPilot.Data;

namespace CombatSolver.RunPilot.Policy;

public static class CampfirePolicy
{
    public static DecisionResult ChooseCampfire(
        RunStateSummary run,
        IReadOnlyList<string> options,
        CodexSnapshot? codex = null)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(options);
        if (options.Count == 0)
        {
            return new DecisionResult(
                DecisionKind.Campfire,
                DecisionStatus.NoAction,
                null,
                "篝火没有可执行选项。",
                0d,
                []);
        }

        var rows = codex?.Global?.Campfires.Rows ?? [];
        var baseline = CommunityStatistics.WeightedMean(rows.Select(row => (row.WinRate, row.Chosen)));
        var averageShare = rows.Count == 0 ? 0d : 100d / rows.Count;
        var lowHp = run.HpRatio < 0.35d;
        var canSmith = run.Deck.Any(card => !card.Upgraded && card.Type is not CardType.Curse and not CardType.Status);
        var worthwhileSmith = UpgradePolicy.HasWorthwhileUpgrade(run);
        var evaluations = options.Select(option =>
        {
            var metric = rows.FirstOrDefault(row => string.Equals(row.Choice, option, StringComparison.OrdinalIgnoreCase));
            double score;
            string reason;
            if (metric is null)
            {
                score = option is "HEAL" or "SMITH" ? 50d : -10_000d;
                reason = "无社区统计，使用明确的休息/锻造规则。";
            }
            else
            {
                var sample = metric.Chosen;
                var relativeWin = CommunityStatistics.Shrink(metric.WinRate, baseline, sample, 180d) - baseline;
                var lift = CommunityStatistics.Shrink(metric.Lift, 0d, metric.LiftN ?? metric.Chosen, 180d);
                var share = CommunityStatistics.Shrink(metric.Share, averageShare, sample, 180d) - averageShare;
                score = 50d + relativeWin * 0.45d + lift * 0.35d + share * 0.03d;
                if (lowHp && metric.LowHpShare.HasValue)
                {
                    score += (CommunityStatistics.Shrink(metric.LowHpShare, 50d, sample, 180d) - 50d) * 0.04d;
                }

                reason = $"相对胜率 {relativeWin:0.##}、lift {lift:0.##}、选取率 {share:0.##} 均按样本量收缩，n={sample}。";
            }

            if (string.Equals(option, "HEAL", StringComparison.OrdinalIgnoreCase))
            {
                score += (1d - run.HpRatio) * 65d;
                if (lowHp)
                {
                    score += 1_000d;
                    reason += " 低血规则强制优先 HEAL。";
                }
            }
            else if (string.Equals(option, "SMITH", StringComparison.OrdinalIgnoreCase))
            {
                if (!lowHp && worthwhileSmith)
                {
                    score += 1_000d;
                    reason += " 非低血且存在非打击/防御类有效升级，优先 SMITH。";
                }
                else if (!canSmith || !worthwhileSmith)
                {
                    score -= 500d;
                    reason += " 只有初始打击/防御兜底或没有可升级牌，不强制锻造。";
                }
            }

            return new ChoiceEvaluation(option, score, reason);
        }).ToArray();

        var ranked = PolicyText.Rank(evaluations);
        var best = ranked[0];
        var bestIsKnown = rows.Any(row => string.Equals(row.Choice, best.Id, StringComparison.OrdinalIgnoreCase));
        var bestIsForced = string.Equals(best.Id, "HEAL", StringComparison.OrdinalIgnoreCase) ||
                           (!lowHp && worthwhileSmith && string.Equals(best.Id, "SMITH", StringComparison.OrdinalIgnoreCase));
        if (!bestIsKnown && !bestIsForced)
        {
            return new DecisionResult(
                DecisionKind.Campfire,
                DecisionStatus.RequiresHuman,
                null,
                "没有 HEAL/SMITH 安全默认值，且其他篝火选项缺少数据；需人工选择。",
                0d,
                ranked);
        }

        return new DecisionResult(
            DecisionKind.Campfire,
            DecisionStatus.Execute,
            best.Id,
            $"篝火选择 {best.Id}：{best.Reason}",
            best.Score,
            ranked);
    }
}
