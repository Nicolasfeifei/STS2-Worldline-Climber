using System.Text.Json;
using System.Text.Json.Serialization;

namespace CombatSolver.RunPilot.Data;

public sealed class CodexCardsResponse
{
    [JsonPropertyName("entity_type")] public string EntityType { get; init; } = "cards";
    [JsonPropertyName("bracket")] public string Bracket { get; init; } = "solo";
    [JsonPropertyName("character")] public string Character { get; init; } = "";
    [JsonPropertyName("baseline_win_rate")] public double? BaselineWinRate { get; init; }
    [JsonPropertyName("total_runs")] public long TotalRuns { get; init; }
    [JsonPropertyName("total_seats")] public long TotalSeats { get; init; }
    [JsonPropertyName("total_wins")] public long TotalWins { get; init; }
    [JsonPropertyName("data_through")] public string? DataThrough { get; init; }
    [JsonPropertyName("character_runs")] public long CharacterRuns { get; init; }
    [JsonPropertyName("character_wins")] public long CharacterWins { get; init; }
    [JsonPropertyName("rows")] public IReadOnlyList<CodexCardMetric> Rows { get; init; } = [];
}

public sealed class CodexCardMetric
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("upgraded")] public bool Upgraded { get; init; }
    [JsonPropertyName("score")] public int? Score { get; init; }
    [JsonPropertyName("tier")] public string? Tier { get; init; }
    [JsonPropertyName("elo")] public double? Elo { get; init; }
    [JsonPropertyName("win_rate")] public double? WinRate { get; init; }
    [JsonPropertyName("win_rate_ci")] public IReadOnlyList<double?>? WinRateCi { get; init; }
    [JsonPropertyName("pick_rate")] public double? PickRate { get; init; }
    [JsonPropertyName("hold_rate")] public double? HoldRate { get; init; }
    [JsonPropertyName("lift")] public double? Lift { get; init; }
    [JsonPropertyName("lift_n")] public long? LiftN { get; init; }
    [JsonPropertyName("picks")] public long Picks { get; init; }
    [JsonPropertyName("wins")] public long Wins { get; init; }
    [JsonPropertyName("losses")] public long Losses { get; init; }
    [JsonPropertyName("offered")] public long Offered { get; init; }
    [JsonPropertyName("picked")] public long Picked { get; init; }
    [JsonPropertyName("pick_rate_by_act")] public IReadOnlyList<double?>? PickRateByAct { get; init; }
    [JsonPropertyName("levels")] public JsonElement? Levels { get; init; }
}

public sealed class CodexRelicsResponse
{
    [JsonPropertyName("entity_type")] public string EntityType { get; init; } = "relics";
    [JsonPropertyName("bracket")] public string Bracket { get; init; } = "solo";
    [JsonPropertyName("character")] public string Character { get; init; } = "";
    [JsonPropertyName("baseline_win_rate")] public double? BaselineWinRate { get; init; }
    [JsonPropertyName("total_runs")] public long TotalRuns { get; init; }
    [JsonPropertyName("total_seats")] public long TotalSeats { get; init; }
    [JsonPropertyName("total_wins")] public long TotalWins { get; init; }
    [JsonPropertyName("data_through")] public string? DataThrough { get; init; }
    [JsonPropertyName("character_runs")] public long CharacterRuns { get; init; }
    [JsonPropertyName("character_wins")] public long CharacterWins { get; init; }
    [JsonPropertyName("rows")] public IReadOnlyList<CodexRelicMetric> Rows { get; init; } = [];
}

public sealed class CodexRelicMetric
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("upgraded")] public bool Upgraded { get; init; }
    [JsonPropertyName("score")] public int? Score { get; init; }
    [JsonPropertyName("tier")] public string? Tier { get; init; }
    [JsonPropertyName("elo")] public double? Elo { get; init; }
    [JsonPropertyName("win_rate")] public double? WinRate { get; init; }
    [JsonPropertyName("win_rate_ci")] public IReadOnlyList<double?>? WinRateCi { get; init; }
    [JsonPropertyName("pick_rate")] public double? PickRate { get; init; }
    [JsonPropertyName("hold_rate")] public double? HoldRate { get; init; }
    [JsonPropertyName("lift")] public double? Lift { get; init; }
    [JsonPropertyName("lift_n")] public long? LiftN { get; init; }
    [JsonPropertyName("picks")] public long Picks { get; init; }
    [JsonPropertyName("wins")] public long Wins { get; init; }
    [JsonPropertyName("losses")] public long Losses { get; init; }
    [JsonPropertyName("offered")] public long Offered { get; init; }
    [JsonPropertyName("picked")] public long Picked { get; init; }
    [JsonPropertyName("pick_rate_by_act")] public IReadOnlyList<double?>? PickRateByAct { get; init; }
    [JsonPropertyName("wax")] public JsonElement? Wax { get; init; }
    [JsonPropertyName("removed")] public JsonElement? Removed { get; init; }
    [JsonPropertyName("removed_rate")] public double? RemovedRate { get; init; }
}

public sealed class CodexUpgradesResponse
{
    [JsonPropertyName("bracket")] public string Bracket { get; init; } = "solo";
    [JsonPropertyName("character")] public string Character { get; init; } = "";
    [JsonPropertyName("total_smiths")] public long TotalSmiths { get; init; }
    [JsonPropertyName("data_through")] public string? DataThrough { get; init; }
    [JsonPropertyName("rows")] public IReadOnlyList<CodexUpgradeMetric> Rows { get; init; } = [];
}

public sealed class CodexUpgradeMetric
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("elo")] public double? Elo { get; init; }
    [JsonPropertyName("picks")] public long Picks { get; init; }
    [JsonPropertyName("wins")] public long Wins { get; init; }
    [JsonPropertyName("win_rate")] public double? WinRate { get; init; }
    [JsonPropertyName("win_rate_ci")] public IReadOnlyList<double?>? WinRateCi { get; init; }
}

public sealed class CodexShopsResponse
{
    [JsonPropertyName("bracket")] public string Bracket { get; init; } = "solo";
    [JsonPropertyName("total_runs")] public long TotalRuns { get; init; }
    [JsonPropertyName("total_seats")] public long TotalSeats { get; init; }
    [JsonPropertyName("total_wins")] public long TotalWins { get; init; }
    [JsonPropertyName("data_through")] public string? DataThrough { get; init; }
    [JsonPropertyName("rows")] public IReadOnlyList<CodexShopMetric> Rows { get; init; } = [];
}

public sealed class CodexShopMetric
{
    [JsonPropertyName("entity_type")] public string EntityType { get; init; } = "";
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("seen")] public long Seen { get; init; }
    [JsonPropertyName("bought")] public long Bought { get; init; }
    [JsonPropertyName("buy_rate")] public double? BuyRate { get; init; }
    [JsonPropertyName("wins")] public long Wins { get; init; }
    [JsonPropertyName("win_rate")] public double? WinRate { get; init; }
    [JsonPropertyName("win_rate_ci")] public IReadOnlyList<double?>? WinRateCi { get; init; }
    [JsonPropertyName("lift")] public double? Lift { get; init; }
    [JsonPropertyName("lift_n")] public long? LiftN { get; init; }
}

public sealed class CodexEventsResponse
{
    [JsonPropertyName("bracket")] public string Bracket { get; init; } = "solo";
    [JsonPropertyName("total_runs")] public long TotalRuns { get; init; }
    [JsonPropertyName("total_seats")] public long TotalSeats { get; init; }
    [JsonPropertyName("total_wins")] public long TotalWins { get; init; }
    [JsonPropertyName("data_through")] public string? DataThrough { get; init; }
    [JsonPropertyName("rows")] public IReadOnlyList<CodexEventMetric> Rows { get; init; } = [];
}

public sealed class CodexEventMetric
{
    [JsonPropertyName("event")] public string EventId { get; init; } = "";
    [JsonPropertyName("option")] public string Option { get; init; } = "";
    [JsonPropertyName("chosen")] public long Chosen { get; init; }
    [JsonPropertyName("share")] public double? Share { get; init; }
    [JsonPropertyName("wins")] public long Wins { get; init; }
    [JsonPropertyName("win_rate")] public double? WinRate { get; init; }
    [JsonPropertyName("win_rate_ci")] public IReadOnlyList<double?>? WinRateCi { get; init; }
    [JsonPropertyName("lift")] public double? Lift { get; init; }
    [JsonPropertyName("lift_n")] public long? LiftN { get; init; }
}

public sealed class CodexCampfiresResponse
{
    [JsonPropertyName("bracket")] public string Bracket { get; init; } = "solo";
    [JsonPropertyName("total_runs")] public long TotalRuns { get; init; }
    [JsonPropertyName("total_seats")] public long TotalSeats { get; init; }
    [JsonPropertyName("total_wins")] public long TotalWins { get; init; }
    [JsonPropertyName("data_through")] public string? DataThrough { get; init; }
    [JsonPropertyName("rows")] public IReadOnlyList<CodexCampfireMetric> Rows { get; init; } = [];
}

public sealed class CodexCampfireMetric
{
    [JsonPropertyName("choice")] public string Choice { get; init; } = "";
    [JsonPropertyName("name")] public string? Name { get; init; }
    [JsonPropertyName("chosen")] public long Chosen { get; init; }
    [JsonPropertyName("share")] public double? Share { get; init; }
    [JsonPropertyName("wins")] public long Wins { get; init; }
    [JsonPropertyName("win_rate")] public double? WinRate { get; init; }
    [JsonPropertyName("win_rate_ci")] public IReadOnlyList<double?>? WinRateCi { get; init; }
    [JsonPropertyName("lift")] public double? Lift { get; init; }
    [JsonPropertyName("lift_n")] public long? LiftN { get; init; }
    [JsonPropertyName("low_hp_share")] public double? LowHpShare { get; init; }
}

public sealed class CodexCharacterCache
{
    [JsonPropertyName("character")] public string Character { get; init; } = "";
    [JsonPropertyName("synced_at")] public DateTimeOffset SyncedAt { get; init; }
    [JsonPropertyName("cards")] public CodexCardsResponse Cards { get; init; } = new();
    [JsonPropertyName("relics")] public CodexRelicsResponse Relics { get; init; } = new();
    [JsonPropertyName("upgrades")] public CodexUpgradesResponse Upgrades { get; init; } = new();
}

public sealed class CodexGlobalCache
{
    [JsonPropertyName("synced_at")] public DateTimeOffset SyncedAt { get; init; }
    [JsonPropertyName("shops")] public CodexShopsResponse Shops { get; init; } = new();
    [JsonPropertyName("events")] public CodexEventsResponse Events { get; init; } = new();
    [JsonPropertyName("campfires")] public CodexCampfiresResponse Campfires { get; init; } = new();
    [JsonPropertyName("event_definitions")] public IReadOnlyList<CodexEventDefinition> EventDefinitions { get; init; } = [];
    [JsonPropertyName("card_definitions")] public IReadOnlyList<CodexCardDefinition> CardDefinitions { get; init; } = [];
}

public sealed class CodexCardDefinition
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("type")] public string? Type { get; init; }
    [JsonPropertyName("rarity")] public string? Rarity { get; init; }
    [JsonPropertyName("cost")] public int? Cost { get; init; }
    [JsonPropertyName("hit_count")] public int? HitCount { get; init; }
    [JsonPropertyName("upgrade")] public Dictionary<string, JsonElement>? Upgrade { get; init; }
    [JsonPropertyName("upgrade_description")] public string? UpgradeDescription { get; init; }
}

public sealed class CodexEventDefinition
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("name")] public string? Name { get; init; }
    [JsonPropertyName("type")] public string? Type { get; init; }
    [JsonPropertyName("act")] public string? Act { get; init; }
    [JsonPropertyName("description")] public string? Description { get; init; }
    [JsonPropertyName("options")] public IReadOnlyList<CodexEventOptionDefinition>? Options { get; init; }
    [JsonPropertyName("pages")] public IReadOnlyList<CodexEventPageDefinition>? Pages { get; init; }
}

public sealed class CodexEventPageDefinition
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("description")] public string? Description { get; init; }
    [JsonPropertyName("options")] public IReadOnlyList<CodexEventOptionDefinition>? Options { get; init; }
}

public sealed class CodexEventOptionDefinition
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("title")] public string? Title { get; init; }
    [JsonPropertyName("description")] public string? Description { get; init; }
}
