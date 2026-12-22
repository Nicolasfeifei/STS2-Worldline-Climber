using System.Globalization;
using CombatSolver.RunPilot.Data;

namespace CombatSolver.RunPilot.Policy;

public static class RoutePlanner
{
    public const int MaxRoutes = 512;

    public static IReadOnlyList<IReadOnlyList<string>> EnumerateRoutes(RunMap map)
    {
        ArgumentNullException.ThrowIfNull(map);
        var nodes = map.Nodes
            .OrderBy(node => node.Coordinate.Act)
            .ThenBy(node => node.Coordinate.Row)
            .ThenBy(node => node.Coordinate.Column)
            .ThenBy(node => node.Id, StringComparer.Ordinal)
            .ToArray();
        var byId = new Dictionary<string, MapNode>(StringComparer.Ordinal);
        foreach (var node in nodes)
        {
            if (string.IsNullOrWhiteSpace(node.Id) || !byId.TryAdd(node.Id, node))
            {
                throw new ArgumentException($"Map node IDs must be nonempty and unique: '{node.Id}'.", nameof(map));
            }
        }

        var available = nodes.Where(node => node.IsAvailable).ToArray();
        if (available.Length == 0)
        {
            return [];
        }

        Dictionary<string, IReadOnlyList<string>> nextById = nodes.ToDictionary(
            node => node.Id,
            node => (IReadOnlyList<string>)node.NextNodeIds
                .Where(byId.ContainsKey)
                .Distinct(StringComparer.Ordinal)
                .Select(id => byId[id])
                .OrderBy(node => node.Coordinate.Act)
                .ThenBy(node => node.Coordinate.Row)
                .ThenBy(node => node.Coordinate.Column)
                .ThenBy(node => node.Id, StringComparer.Ordinal)
                .Select(node => node.Id)
                .ToArray(),
            StringComparer.Ordinal);

        var hasBoss = nodes.Any(node => node.Kind == MapNodeKind.Boss);
        var deepestTargets = hasBoss ? null : FindDeepestTargets(available, nextById, byId);
        var routes = new List<IReadOnlyList<string>>(MaxRoutes);
        foreach (var start in available)
        {
            var path = new List<string>();
            var visited = new HashSet<string>(StringComparer.Ordinal);
            Visit(start.Id, path, visited, routes, nextById, byId, hasBoss, deepestTargets);
            if (routes.Count >= MaxRoutes)
            {
                break;
            }
        }

        return routes;
    }

    public static IReadOnlyList<RoutePlan> EvaluateRoutes(
        RunStateSummary run,
        RunMap map,
        IReadOnlyDictionary<string, double>? forecastHpLoss = null)
    {
        var byId = map.Nodes.ToDictionary(node => node.Id, StringComparer.Ordinal);
        var plans = EnumerateRoutes(map).Select(path => EvaluatePath(run, path, byId, forecastHpLoss)).ToList();
        plans.Sort(ComparePlans);
        return plans;
    }

    public static DecisionResult ChooseRoute(
        RunStateSummary run,
        RunMap map,
        IReadOnlyDictionary<string, double>? forecastHpLoss = null)
    {
        ArgumentNullException.ThrowIfNull(run);
        var plans = EvaluateRoutes(run, map, forecastHpLoss);
        if (plans.Count == 0)
        {
            return new DecisionResult(
                DecisionKind.Route,
                DecisionStatus.RequiresHuman,
                null,
                "没有从 available 节点到达 Boss（或最深节点）的完整路线。",
                0d,
                []);
        }

        var best = plans[0];
        var evaluations = plans.Select(plan => new ChoiceEvaluation(
                plan.FirstNodeId,
                plan.Score,
                plan.Summary))
            .ToArray();
        // Fixed per-act damage estimates are for ranking. They cannot predict a lethal fight.
        bool stop = run.CurrentHp <= 0 || (best.HasFatalRisk && best.Forecasts.Any(f => !f.IsHeuristic));
        var status = stop ? DecisionStatus.RequiresHuman : DecisionStatus.Execute;
        return new DecisionResult(
            DecisionKind.Route,
            status,
            status == DecisionStatus.Execute ? best.FirstNodeId : null,
            best.Summary + (stop ? "；有致命风险，需人工确认" :
                best.HasFatalRisk ? "；粗估风险较高，继续最优可行路线" : "；仅执行第一节点"),
            best.Score,
            evaluations,
            Route: best);
    }

    private static HashSet<string> FindDeepestTargets(
        IEnumerable<MapNode> available,
        IReadOnlyDictionary<string, IReadOnlyList<string>> nextById,
        IReadOnlyDictionary<string, MapNode> byId)
    {
        var reachable = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>();
        foreach (var node in available)
        {
            if (reachable.Add(node.Id))
            {
                queue.Enqueue(node.Id);
            }
        }

        while (queue.Count > 0)
        {
            var id = queue.Dequeue();
            foreach (var next in nextById[id])
            {
                if (reachable.Add(next))
                {
                    queue.Enqueue(next);
                }
            }
        }

        var deepest = reachable.Select(id => byId[id].Coordinate)
            .OrderByDescending(coordinate => coordinate.Act)
            .ThenByDescending(coordinate => coordinate.Row)
            .First();
        return reachable.Where(id =>
            {
                var coordinate = byId[id].Coordinate;
                return coordinate.Act == deepest.Act && coordinate.Row == deepest.Row;
            })
            .ToHashSet(StringComparer.Ordinal);
    }

    private static void Visit(
        string id,
        List<string> path,
        HashSet<string> visited,
        List<IReadOnlyList<string>> routes,
        IReadOnlyDictionary<string, IReadOnlyList<string>> nextById,
        IReadOnlyDictionary<string, MapNode> byId,
        bool hasBoss,
        IReadOnlySet<string>? deepestTargets)
    {
        if (routes.Count >= MaxRoutes)
        {
            return;
        }

        path.Add(id);
        visited.Add(id);
        var node = byId[id];
        var isTarget = hasBoss ? node.Kind == MapNodeKind.Boss : deepestTargets!.Contains(id);
        if (isTarget)
        {
            routes.Add(path.ToArray());
        }
        else
        {
            foreach (var next in nextById[id])
            {
                if (!visited.Contains(next))
                {
                    Visit(next, path, visited, routes, nextById, byId, hasBoss, deepestTargets);
                    if (routes.Count >= MaxRoutes)
                    {
                        break;
                    }
                }
            }
        }

        visited.Remove(id);
        path.RemoveAt(path.Count - 1);
    }

    private static RoutePlan EvaluatePath(
        RunStateSummary run,
        IReadOnlyList<string> path,
        IReadOnlyDictionary<string, MapNode> byId,
        IReadOnlyDictionary<string, double>? forecastHpLoss)
    {
        double hp = Math.Max(0, run.CurrentHp);
        double totalLoss = 0d;
        double growth = 0d;
        var fatal = false;
        var usedExternal = false;
        var usedHeuristic = false;
        var forecasts = new List<RouteForecast>();

        foreach (var id in path)
        {
            var node = byId[id];
            growth += NodeGrowth(node, run, hp);
            if (node.Kind == MapNodeKind.Campfire && !fatal)
            {
                hp = Math.Min(run.MaxHp, hp + Math.Max(0, run.MaxHp) * 0.30d);
            }

            if (!IsCombat(node.Kind))
            {
                continue;
            }

            double loss;
            var heuristic = false;
            if (forecastHpLoss is not null && forecastHpLoss.TryGetValue(id, out var forecast) && PolicyText.IsFinite(forecast))
            {
                loss = Math.Max(0d, forecast);
                usedExternal = true;
            }
            else
            {
                loss = HeuristicLoss(node, run.Act);
                heuristic = true;
                usedHeuristic = true;
            }

            forecasts.Add(new RouteForecast(id, loss, heuristic));
            totalLoss += loss;
            if (!fatal)
            {
                hp = Math.Max(0d, hp - loss);
                fatal = hp <= 0d;
            }
        }

        var damageWeight = 16d + (1d - run.HpRatio) * 34d + Math.Max(1, run.Act);
        var score = growth - totalLoss * damageWeight - (fatal ? 1_000_000d : 0d);
        var forecastLabel = usedExternal && !usedHeuristic
            ? "外部战损预报"
            : usedExternal
                ? "混合战损：外部预报 + 明确启发值"
                : usedHeuristic
                    ? "启发式战损估计（非搜索预报）"
                    : "路线无需战斗战损估计";
        var lossText = totalLoss.ToString("0.#", CultureInfo.InvariantCulture);
        var scoreText = score.ToString("0.#", CultureInfo.InvariantCulture);
        var summary = $"{string.Join(" -> ", path)}；预计战损 {lossText}；{forecastLabel}；评分 {scoreText}";
        return new RoutePlan(
            path.ToArray(),
            score,
            totalLoss,
            hp,
            fatal,
            usedHeuristic,
            forecastLabel,
            forecasts,
            summary);
    }

    private static double NodeGrowth(MapNode node, RunStateSummary run, double hpBefore)
    {
        var deckSize = run.Deck.Count;
        var smallDeckBonus = deckSize < 14 ? 7d : 0d;
        var largeDeckPenalty = deckSize > 28 ? 5d : 0d;
        switch (node.Kind)
        {
            case MapNodeKind.Combat:
                return 12d + smallDeckBonus - largeDeckPenalty;
            case MapNodeKind.Elite:
                return 43d + Math.Max(1, run.Act) * 2d + smallDeckBonus * 0.5d;
            case MapNodeKind.Boss:
                return 25d;
            case MapNodeKind.Treasure:
                return 28d;
            case MapNodeKind.Event:
                return 11d + smallDeckBonus * 0.4d - (run.HpRatio < 0.35d ? 3d : 0d);
            case MapNodeKind.Shop:
                var curseValue = run.Deck.Any(card => card.Type == CardType.Curse) && run.Gold >= 75 ? 10d : 0d;
                return (run.Gold >= 75 ? 10d + Math.Min(20d, run.Gold / 15d) : 2d) + curseValue;
            case MapNodeKind.Campfire:
                var missingRatio = run.MaxHp <= 0 ? 0d : Math.Clamp((run.MaxHp - hpBefore) / run.MaxHp, 0d, 1d);
                var restValue = missingRatio * 70d + (run.HpRatio < 0.35d ? 30d : 0d);
                var smithValue = run.Deck.Any(card => !card.Upgraded && card.Type is not CardType.Curse and not CardType.Status)
                    ? 16d
                    : 0d;
                return Math.Max(restValue, smithValue);
            default:
                return 0d;
        }
    }

    private static bool IsCombat(MapNodeKind kind) => kind is MapNodeKind.Combat or MapNodeKind.Elite or MapNodeKind.Boss;

    private static double HeuristicLoss(MapNode node, int runAct)
    {
        var act = Math.Max(1, node.Coordinate.Act > 0 ? node.Coordinate.Act : runAct);
        return node.Kind switch
        {
            MapNodeKind.Combat => 7d + act * 2.5d,
            MapNodeKind.Elite => 18d + act * 4d,
            MapNodeKind.Boss => 25d + act * 5d,
            _ => 0d
        };
    }

    private static int ComparePlans(RoutePlan left, RoutePlan right)
    {
        var fatalComparison = left.HasFatalRisk.CompareTo(right.HasFatalRisk);
        if (fatalComparison != 0)
        {
            return fatalComparison;
        }

        var scoreComparison = right.Score.CompareTo(left.Score);
        if (scoreComparison != 0)
        {
            return scoreComparison;
        }

        var lossComparison = left.ExpectedHpLoss.CompareTo(right.ExpectedHpLoss);
        if (lossComparison != 0)
        {
            return lossComparison;
        }

        var length = Math.Min(left.NodeIds.Count, right.NodeIds.Count);
        for (var index = 0; index < length; index++)
        {
            var comparison = string.CompareOrdinal(left.NodeIds[index], right.NodeIds[index]);
            if (comparison != 0)
            {
                return comparison;
            }
        }

        return left.NodeIds.Count.CompareTo(right.NodeIds.Count);
    }
}
