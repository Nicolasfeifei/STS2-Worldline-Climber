using System.Text.Json;
using Godot;

namespace CombatSolver.RunPilot;

internal sealed record RunPilotSettings
{
    public bool MasterEnabled { get; init; }
    public bool AutoEnterRooms { get; init; }
    public bool PlayerChoosesEvents { get; init; }
    public bool NeuralBridgeEnabled { get; init; }
    public bool NeuralMapEnabled { get; init; } = true;
    public bool NeuralRewardsEnabled { get; init; } = true;
    public bool NeuralCardSelectionEnabled { get; init; } = true;
    public bool NeuralShopEnabled { get; init; } = true;
    public bool NeuralEventsEnabled { get; init; } = true;
    public bool NeuralRestEnabled { get; init; } = true;
    public bool NeuralTreasureEnabled { get; init; } = true;
    public double OverlayX { get; init; } = 16;
    public double OverlayY { get; init; } = 72;
    public bool WikiSyncEnabled { get; init; } = true;
    public double CommunityWeight { get; init; } = 0.35;
    public double RiskAversion { get; init; } = 1.0;
    public int NormalSolveSeconds { get; init; } = 60;
    public int EliteSolveSeconds { get; init; } = 120;
    public int BossSolveSeconds { get; init; } = 180;
    public int SearchDegreeOfParallelism { get; init; } = 4;
    public int AutoSyncHours { get; init; } = 12;
}

internal static class RunPilotSettingsStore
{
    private const string SettingsUri = "user://run_pilot_settings.json";
    private static readonly object Sync = new();
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };
    private static RunPilotSettings _current = new();

    public static RunPilotSettings Current
    {
        get
        {
            lock (Sync)
                return _current;
        }
    }

    public static void Load()
    {
        string path = ProjectSettings.GlobalizePath(SettingsUri);
        RunPilotSettings loaded = new();
        try
        {
            if (File.Exists(path))
            {
                loaded = JsonSerializer.Deserialize<RunPilotSettings>(File.ReadAllText(path), JsonOptions)
                    ?? new RunPilotSettings();
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Entry.Logger.Warn($"[RunPilot] SETTINGS_LOAD_FAILED type={ex.GetType().Name} message={ex.Message}");
        }

        loaded = Validate(loaded);
        lock (Sync)
            _current = loaded;
        Save(loaded);
    }

    public static void Update(RunPilotSettings settings)
    {
        settings = Validate(settings);
        lock (Sync)
            _current = settings;
        Save(settings);
    }

    private static RunPilotSettings Validate(RunPilotSettings value) => value with
    {
        OverlayX = double.IsFinite(value.OverlayX) ? Math.Clamp(value.OverlayX, 0, 10_000) : 16,
        OverlayY = double.IsFinite(value.OverlayY) ? Math.Clamp(value.OverlayY, 0, 10_000) : 72,
        CommunityWeight = double.IsFinite(value.CommunityWeight)
            ? Math.Clamp(value.CommunityWeight, 0d, 1d)
            : 0.35,
        RiskAversion = double.IsFinite(value.RiskAversion)
            ? Math.Clamp(value.RiskAversion, 0.5d, 3d)
            : 1d,
        NormalSolveSeconds = Math.Clamp(value.NormalSolveSeconds, 1, 600),
        EliteSolveSeconds = Math.Clamp(value.EliteSolveSeconds, 1, 600),
        BossSolveSeconds = Math.Clamp(value.BossSolveSeconds, 1, 600),
        SearchDegreeOfParallelism = Math.Clamp(value.SearchDegreeOfParallelism, 1, 16),
        AutoSyncHours = Math.Clamp(value.AutoSyncHours, 1, 168),
    };

    private static void Save(RunPilotSettings settings)
    {
        try
        {
            string path = ProjectSettings.GlobalizePath(SettingsUri);
            string? directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            string temporary = path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(settings, JsonOptions));
            File.Move(temporary, path, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Entry.Logger.Warn($"[RunPilot] SETTINGS_SAVE_FAILED type={ex.GetType().Name} message={ex.Message}");
        }
    }
}
