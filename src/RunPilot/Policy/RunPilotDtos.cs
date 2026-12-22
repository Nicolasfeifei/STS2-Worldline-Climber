namespace CombatSolver.RunPilot.Policy;

public enum MapNodeKind
{
    Unknown,
    Combat,
    Elite,
    Boss,
    Event,
    Shop,
    Campfire,
    Treasure
}

public enum CardType
{
    Unknown,
    Attack,
    Skill,
    Power,
    Status,
    Curse
}

public enum CardRarity
{
    Unknown,
    Starter,
    Common,
    Uncommon,
    Rare,
    Special,
    Curse
}

public enum RelicRarity
{
    Unknown,
    Starter,
    Common,
    Uncommon,
    Rare,
    Shop,
    Event,
    Boss,
    Ancient,
    Special
}

public enum ShopItemKind
{
    Card,
    Relic,
    Potion,
    CardRemoval
}

public enum DecisionKind
{
    Route,
    CardReward,
    Relic,
    Shop,
    Event,
    Campfire,
    Upgrade,
    RemoveCard
}

public enum DecisionStatus
{
    Execute,
    NoAction,
    RequiresHuman
}

public readonly record struct MapCoordinate(int Act, int Row, int Column);

public sealed record MapNode(
    string Id,
    MapCoordinate Coordinate,
    MapNodeKind Kind,
    IReadOnlyList<string> NextNodeIds,
    bool IsAvailable = false);

public sealed record RunMap(int Act, IReadOnlyList<MapNode> Nodes);

public sealed record CardState(
    string Id,
    CardType Type,
    CardRarity Rarity,
    int Cost,
    IReadOnlyList<string> Keywords,
    bool Upgraded = false,
    string? InstanceId = null,
    bool Removable = true,
    bool Enchanted = false,
    bool CanUpgrade = true)
{
    public string SelectionId => InstanceId ?? Id;
}

public sealed record RelicState(
    string Id,
    RelicRarity Rarity,
    IReadOnlyList<string> Keywords,
    bool IsAncient = false,
    string? AncientId = null);

public sealed record RunStateSummary(
    string Character,
    int Act,
    int CurrentHp,
    int MaxHp,
    int Gold,
    IReadOnlyList<CardState> Deck,
    IReadOnlyList<RelicState> Relics,
    int PotionCount = 0,
    int PotionCapacity = 0)
{
    public double HpRatio => MaxHp <= 0 ? 0d : Math.Clamp((double)CurrentHp / MaxHp, 0d, 1d);
}

public sealed record ShopItem(
    string Id,
    ShopItemKind Kind,
    int Price,
    CardState? Card = null,
    RelicState? Relic = null,
    IReadOnlyList<string>? Keywords = null,
    bool IsAvailable = true,
    uint? EntryId = null);

public sealed record EventOption(
    string Id,
    bool IsProceed = false,
    bool IsLeave = false,
    bool IsSafe = false,
    double? EstimatedHpLoss = null,
    string? PageId = null,
    CardState? RemovalTarget = null);

public sealed record ChoiceEvaluation(
    string Id,
    double Score,
    string Reason,
    double CommunityAdjustment = 0d);

public sealed record RouteForecast(string NodeId, double ExpectedHpLoss, bool IsHeuristic);

public sealed record RoutePlan(
    IReadOnlyList<string> NodeIds,
    double Score,
    double ExpectedHpLoss,
    double EstimatedEndingHp,
    bool HasFatalRisk,
    bool UsesHeuristicForecast,
    string ForecastLabel,
    IReadOnlyList<RouteForecast> Forecasts,
    string Summary)
{
    public string FirstNodeId => NodeIds[0];
}

public sealed record DecisionResult(
    DecisionKind Kind,
    DecisionStatus Status,
    string? SelectedId,
    string Summary,
    double Score,
    IReadOnlyList<ChoiceEvaluation> Evaluations,
    string? TargetId = null,
    RoutePlan? Route = null,
    uint? ShopEntryId = null);
