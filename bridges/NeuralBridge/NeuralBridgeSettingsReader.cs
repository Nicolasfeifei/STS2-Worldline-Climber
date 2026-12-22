using System.Text.Json;
using Godot;

namespace NeuralBridge;

internal sealed class NeuralBridgeSettingsDocument
{
    public bool MasterEnabled { get; set; }
    public bool NeuralBridgeEnabled { get; set; }
    public bool AutoEnterRooms { get; set; }
    public bool PlayerChoosesEvents { get; set; }
    public bool NeuralMapEnabled { get; set; } = true;
    public bool NeuralRewardsEnabled { get; set; } = true;
    public bool NeuralCardSelectionEnabled { get; set; } = true;
    public bool NeuralShopEnabled { get; set; } = true;
    public bool NeuralEventsEnabled { get; set; } = true;
    public bool NeuralRestEnabled { get; set; } = true;
    public bool NeuralTreasureEnabled { get; set; } = true;

    public NeuralFilterSettings ToFilterSettings() => new(
        MasterEnabled,
        NeuralBridgeEnabled,
        AutoEnterRooms,
        PlayerChoosesEvents,
        NeuralMapEnabled,
        NeuralRewardsEnabled,
        NeuralCardSelectionEnabled,
        NeuralShopEnabled,
        NeuralEventsEnabled,
        NeuralRestEnabled,
        NeuralTreasureEnabled);
}

internal static class NeuralBridgeSettingsReader
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };
    private static long _lastErrorMs;

    public static NeuralFilterSettings Read()
    {
        string path = ProjectSettings.GlobalizePath("user://run_pilot_settings.json");
        try
        {
            if (!File.Exists(path))
                return NeuralFilterSettings.Disabled;
            using FileStream stream = new(path, FileMode.Open, System.IO.FileAccess.Read, FileShare.ReadWrite);
            NeuralBridgeSettingsDocument? document = JsonSerializer.Deserialize<NeuralBridgeSettingsDocument>(stream, JsonOptions);
            return document?.ToFilterSettings() ?? NeuralFilterSettings.Disabled;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            long now = System.Environment.TickCount64;
            if (now - _lastErrorMs > 10_000)
            {
                _lastErrorMs = now;
                GD.PrintErr($"[NeuralBridge] Failed to read settings: {ex.GetType().Name}");
            }
            return NeuralFilterSettings.Disabled;
        }
    }
}
