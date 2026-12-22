namespace NeuralBridge;

public sealed record NeuralFilterSettings(
    bool MasterEnabled,
    bool NeuralBridgeEnabled,
    bool AutoEnterRooms,
    bool PlayerChoosesEvents,
    bool NeuralMapEnabled,
    bool NeuralRewardsEnabled,
    bool NeuralCardSelectionEnabled,
    bool NeuralShopEnabled,
    bool NeuralEventsEnabled,
    bool NeuralRestEnabled,
    bool NeuralTreasureEnabled)
{
    public static NeuralFilterSettings Disabled { get; } = new(
        false, false, false, false, true, true, true, true, true, true, true);
}

public static class NeuralDecisionFilter
{
    public static bool ShouldAllow(string? decisionKind, bool combatInProgress, NeuralFilterSettings settings)
    {
        if (!settings.MasterEnabled || !settings.NeuralBridgeEnabled)
            return false;
        if (combatInProgress || string.Equals(decisionKind, "Combat", StringComparison.OrdinalIgnoreCase))
            return false;
        return decisionKind switch
        {
            "Map" => settings.AutoEnterRooms && settings.NeuralMapEnabled,
            "Reward" or "CardReward" or "Bundle" => settings.NeuralRewardsEnabled,
            "CardSelect" => settings.NeuralCardSelectionEnabled,
            "Shop" => settings.NeuralShopEnabled,
            "Event" or "Crystal" => settings.NeuralEventsEnabled && !settings.PlayerChoosesEvents,
            "Rest" => settings.NeuralRestEnabled,
            "Treasure" => settings.NeuralTreasureEnabled,
            "Confirm" or "Terminal" => true,
            _ => false,
        };
    }
}
