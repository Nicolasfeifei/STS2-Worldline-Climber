using CombatSolver.RunPilot.Data;

namespace CombatSolver.RunPilot.Policy;

public static class EventPolicy
{
    public static DecisionResult ChooseEvent(
        RunStateSummary run,
        string eventId,
        IReadOnlyList<EventOption> options,
        CodexSnapshot? codex = null)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(options);
        if (options.Count == 0)
        {
            return new DecisionResult(
                DecisionKind.Event,
                DecisionStatus.NoAction,
                null,
                "事件没有可执行选项。",
                0d,
                []);
        }

        var rows = codex?.Global?.Events.Rows
            .Where(row => string.Equals(row.EventId, eventId, StringComparison.OrdinalIgnoreCase))
            .ToArray() ?? [];
        IReadOnlyList<CodexEventDefinition> definitions = codex?.Global?.EventDefinitions ?? [];
        var baseline = CommunityStatistics.WeightedMean(rows.Select(row => (row.WinRate, row.Chosen)));
        var averageShare = rows.Length == 0 ? 0d : 100d / rows.Length;
        var evaluations = options.Select(option =>
        {
            var metric = rows.FirstOrDefault(row =>
                string.Equals(ShortId(row.Option), option.Id, StringComparison.OrdinalIgnoreCase));
            CodexEventOptionDefinition? definition = EventKnowledge.Find(definitions, eventId, option);
            if (metric is null && definition is null)
            {
                return new ChoiceEvaluation(option.Id, -10_000d, "该选项没有统计或事件效果资料，不能自动乱选。");
            }

            double score = 50d;
            string reason;
            if (metric is not null)
            {
                var sampleSize = metric.Chosen;
                var relativeWin = CommunityStatistics.Shrink(metric.WinRate, baseline, sampleSize, 180d) - baseline;
                var lift = CommunityStatistics.Shrink(metric.Lift, 0d, metric.LiftN ?? metric.Chosen, 180d);
                var share = CommunityStatistics.Shrink(metric.Share, averageShare, sampleSize, 180d) - averageShare;
                score += relativeWin * 0.65d + lift * 0.30d + share * 0.04d;
                reason = $"同事件相对胜率 {relativeWin:0.##}，lift {lift:0.##}，选取率 {share:0.##}，n={sampleSize}；";
            }
            else
            {
                reason = "当前页缺少社区统计，使用事件选项效果资料；";
            }

            (double knowledge, double? knowledgeHpLoss) = EventKnowledge.Evaluate(run, definition);
            score += knowledge;
            if (option.IsSafe)
                score += 4d;
            double? hpLoss = option.EstimatedHpLoss ?? knowledgeHpLoss;
            if (hpLoss.HasValue && PolicyText.IsFinite(hpLoss.Value))
                score -= Math.Max(0d, hpLoss.Value) * (0.8d + (1d - run.HpRatio) * 1.4d);
            reason += $"当前构筑效果修正 {knowledge:0.##}。";
            return new ChoiceEvaluation(option.Id, score, reason);
        }).ToArray();

        if (run.HpRatio < 0.35d)
        {
            var safe = options.Where(option => option.IsLeave || option.IsProceed || option.IsSafe)
                .OrderBy(option => option.IsLeave ? 0 : option.IsProceed ? 1 : 2)
                .ThenBy(option => option.Id, StringComparer.Ordinal)
                .FirstOrDefault();
            if (safe is not null)
            {
                var score = evaluations.First(evaluation => evaluation.Id == safe.Id).Score;
                return new DecisionResult(
                    DecisionKind.Event,
                    DecisionStatus.Execute,
                    safe.Id,
                    $"当前 HP 较低，优先安全 leave/proceed 选项 {safe.Id}。",
                    score,
                    PolicyText.Rank(evaluations));
            }
        }

        var known = evaluations.Where(evaluation => evaluation.Score > -10_000d).ToArray();
        if (known.Length == 0)
        {
            var proceed = options.Where(option => option.IsProceed)
                .OrderBy(option => option.Id, StringComparer.Ordinal)
                .FirstOrDefault();
            if (proceed is not null)
            {
                return new DecisionResult(
                    DecisionKind.Event,
                    DecisionStatus.Execute,
                    proceed.Id,
                    $"事件 {eventId} 无可用统计，仅执行明确的 proceed。",
                    0d,
                    PolicyText.Rank(evaluations));
            }

            return new DecisionResult(
                DecisionKind.Event,
                DecisionStatus.RequiresHuman,
                null,
                $"事件 {eventId} 或当前选项未知，且没有 proceed；暂停等待人工选择。",
                0d,
                PolicyText.Rank(evaluations));
        }

        var best = PolicyText.Rank(known)[0];
        return new DecisionResult(
            DecisionKind.Event,
            DecisionStatus.Execute,
            best.Id,
            $"事件 {eventId} 选择 {best.Id}：{best.Reason}",
            best.Score,
            PolicyText.Rank(evaluations));
    }

    private static string ShortId(string id)
    {
        int separator = id.LastIndexOf('.');
        return separator >= 0 && separator + 1 < id.Length ? id[(separator + 1)..] : id;
    }
}
