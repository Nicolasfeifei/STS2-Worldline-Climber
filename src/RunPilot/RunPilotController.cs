using CombatSolver.RunPilot.UI;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Runs;

namespace CombatSolver.RunPilot;

internal enum NeuralDomain
{
    Bridge,
    Map,
    Rewards,
    CardSelection,
    Shop,
    Events,
    Rest,
    Treasure,
}

internal sealed partial class RunPilotController : Node
{
    private static RunPilotController? _instance;
    private CancellationTokenSource _lifetime = new();
    private double _tickCountdown;
    private bool _combatSettingsApplied;
    private string _lastActionKey = string.Empty;
    private long _nextActionAtMs;

    public static string StatusCode { get; private set; } = "disabled";
    public static string StatusDetail { get; private set; } = string.Empty;
    public static string RouteSummary { get; private set; } = string.Empty;
    public static string WikiSummary { get; private set; } = string.Empty;
    public static bool IsWikiSyncing { get; private set; }
    internal static bool IsInitializedForTesting
        => _instance != null && GodotObject.IsInstanceValid(_instance);

    public static void Start(NGame host)
    {
        if (_instance != null && GodotObject.IsInstanceValid(_instance))
            return;
        RunPilotSettingsStore.Load();
        _instance = new RunPilotController { Name = "RunPilotController" };
        host.AddChild(_instance);
        _instance.InitializeData();
        bool headlessUiContract = OnlinePresence.IsHeadless()
            && string.Equals(System.Environment.GetEnvironmentVariable("COMBATSOLVER_RUNPILOT"), "1", StringComparison.Ordinal);
        if ((!OnlinePresence.IsHeadless() || headlessUiContract) && !Entry.IsLiveAutoPilotMode)
            RunPilotOverlay.Start(host);
        if (RunPilotSettingsStore.Current.MasterEnabled)
            _instance.ApplyCombatSettings();
        Entry.Logger.Info(
            $"[RunPilot] INIT master={RunPilotSettingsStore.Current.MasterEnabled.ToString().ToLowerInvariant()} " +
            $"auto_enter={RunPilotSettingsStore.Current.AutoEnterRooms.ToString().ToLowerInvariant()} " +
            $"wiki_sync={RunPilotSettingsStore.Current.WikiSyncEnabled.ToString().ToLowerInvariant()}");
    }

    public static void ToggleMaster()
    {
        if (_instance == null)
            return;
        RunPilotSettings settings = RunPilotSettingsStore.Current;
        _instance.SetMaster(!settings.MasterEnabled);
    }

    public static void ToggleAutoEnter()
    {
        RunPilotSettings settings = RunPilotSettingsStore.Current;
        RunPilotSettingsStore.Update(settings with { AutoEnterRooms = !settings.AutoEnterRooms });
        Entry.Logger.Info($"[RunPilot] AUTO_ENTER enabled={RunPilotSettingsStore.Current.AutoEnterRooms.ToString().ToLowerInvariant()}");
    }

    public static void TogglePlayerEvents()
    {
        RunPilotSettings settings = RunPilotSettingsStore.Current;
        RunPilotSettingsStore.Update(settings with { PlayerChoosesEvents = !settings.PlayerChoosesEvents });
        Entry.Logger.Info($"[RunPilot] PLAYER_CHOOSES_EVENTS enabled={RunPilotSettingsStore.Current.PlayerChoosesEvents.ToString().ToLowerInvariant()}");
    }

    public static void ToggleNeuralDomain(NeuralDomain domain)
    {
        RunPilotSettings settings = RunPilotSettingsStore.Current;
        RunPilotSettings updated = domain switch
        {
            NeuralDomain.Bridge => settings with { NeuralBridgeEnabled = !settings.NeuralBridgeEnabled },
            NeuralDomain.Map => settings with { NeuralMapEnabled = !settings.NeuralMapEnabled },
            NeuralDomain.Rewards => settings with { NeuralRewardsEnabled = !settings.NeuralRewardsEnabled },
            NeuralDomain.CardSelection => settings with { NeuralCardSelectionEnabled = !settings.NeuralCardSelectionEnabled },
            NeuralDomain.Shop => settings with { NeuralShopEnabled = !settings.NeuralShopEnabled },
            NeuralDomain.Events => settings with { NeuralEventsEnabled = !settings.NeuralEventsEnabled },
            NeuralDomain.Rest => settings with { NeuralRestEnabled = !settings.NeuralRestEnabled },
            NeuralDomain.Treasure => settings with { NeuralTreasureEnabled = !settings.NeuralTreasureEnabled },
            _ => settings,
        };
        RunPilotSettingsStore.Update(updated);
        Entry.Logger.Info($"[RunPilot] NEURAL_SWITCH domain={domain} enabled={RunPilotSettingsStore.Current.NeuralBridgeEnabled.ToString().ToLowerInvariant()}");
    }

    public static void RequestWikiSync()
    {
        // The data service is attached by the run-pilot data layer. Keeping this entry point
        // on the main thread also makes the button safe while a room action is in flight.
        _instance?.StartWikiSync(force: true);
    }

    public override void _Process(double delta)
    {
        _tickCountdown -= delta;
        if (_tickCountdown > 0)
            return;
        _tickCountdown = 0.5;
        RunPilotSettings settings = RunPilotSettingsStore.Current;
        if (!settings.MasterEnabled)
        {
            SetStatus("disabled");
            return;
        }

        RunState? run = RunPilotGame.Run;
        if (run == null)
        {
            SetStatus("no_run");
            return;
        }
        if (run.Players.Count != 1 || RunManager.Instance.NetService.Type != MegaCrit.Sts2.Core.Multiplayer.Game.NetGameType.Singleplayer)
        {
            SetStatus("manual", "仅支持单人跑局");
            return;
        }
        if (CombatManager.Instance.IsInProgress && CombatManager.Instance.DebugOnlyGetState() is { } combat)
        {
            SetStatus("combat");
            if (!SolverController.FullAutoEnabled && combat.CurrentSide == CombatSide.Player && NGame.Instance != null)
                SolverController.SetFullAuto(NGame.Instance, combat, true);
            return;
        }
        if (!_combatSettingsApplied)
            ApplyCombatSettings();
        if (settings.NeuralBridgeEnabled)
        {
            if (RunPilotGame.Screen is NMapScreen && (!settings.AutoEnterRooms || !settings.NeuralMapEnabled))
                SetStatus("map_wait");
            else if (RunPilotGame.Screen is NEventRoom && settings.PlayerChoosesEvents)
                SetStatus("event_wait");
            else
            {
                NeuralBridgeStatusReader.Refresh();
                SetStatus(NeuralBridgeStatusReader.Code, NeuralBridgeStatusReader.Detail);
            }
            return;
        }
        EnsureWikiForRun(run);
        RunRoomStepSafe();
    }

    public override void _ExitTree()
    {
        _lifetime.Cancel();
        _lifetime.Dispose();
        DisposeData();
        if (ReferenceEquals(_instance, this))
            _instance = null;
    }

    private static void SetStatus(string code, string detail = "")
    {
        StatusCode = code;
        StatusDetail = detail;
    }

    private void SetMaster(bool enabled)
    {
        RunPilotSettingsStore.Update(RunPilotSettingsStore.Current with { MasterEnabled = enabled });
        _lifetime.Cancel();
        _lifetime.Dispose();
        _lifetime = new CancellationTokenSource();
        if (enabled)
        {
            ApplyCombatSettings();
            Entry.Logger.Info("[RunPilot] MASTER enabled=true");
        }
        else
        {
            SolverSettings.Update(SolverSettings.Current with { AutoEnableFullAuto = false });
            if (CombatManager.Instance.DebugOnlyGetState() is { } combat && NGame.Instance != null)
                SolverController.SetFullAuto(NGame.Instance, combat, false);
            SetStatus("disabled");
            Entry.Logger.Info("[RunPilot] MASTER enabled=false");
        }
    }

    private void ApplyCombatSettings()
    {
        RunPilotSettings settings = RunPilotSettingsStore.Current;
        SolverSettings.Update(SolverSettings.Current with
        {
            SolverDisabled = false,
            AutomaticCalculationEnabled = true,
            AutoEnableFullAuto = true,
            StopFullAutoOnCombatEnd = false,
            StopFullAutoOnDeathTurn = false,
            StopFullAutoOnWorseRecalculation = false,
            AcceptableBattleHpLoss = 0,
            StopAtAcceptableBattleHpLoss = true,
            MaxCombatSolveSeconds = Math.Max(settings.NormalSolveSeconds, 1),
            LiveNormalMaxCombatSolveSeconds = settings.NormalSolveSeconds,
            LiveEliteMaxCombatSolveSeconds = settings.EliteSolveSeconds,
            LiveBossMaxCombatSolveSeconds = settings.BossSolveSeconds,
            SearchMaxDegreeOfParallelism = settings.SearchDegreeOfParallelism,
        });
        SolverController.ApplyPersistentSettings(SolverSettings.Capture());
        _combatSettingsApplied = true;
        Entry.Logger.Info(
            $"[RunPilot] COMBAT_CONFIGURED normal={settings.NormalSolveSeconds} elite={settings.EliteSolveSeconds} " +
            $"boss={settings.BossSolveSeconds} dop={settings.SearchDegreeOfParallelism} zero_hp_early_stop=true");
    }

    private void RunRoomStepSafe()
    {
        try
        {
            RunOneRoomStep();
        }
        catch (Exception ex)
        {
            Entry.Logger.Error($"[RunPilot] ROOM_STEP_ERROR type={ex.GetType().Name} message={ex.Message}");
            SetStatus("error", ex.GetType().Name);
            _nextActionAtMs = System.Environment.TickCount64 + 3000;
        }
    }

    private bool TryMarkAction(string key, int cooldownMs = 900)
    {
        long now = System.Environment.TickCount64;
        if (now < _nextActionAtMs)
            return false;
        _lastActionKey = key;
        _nextActionAtMs = now + cooldownMs;
        Entry.Logger.Info($"[RunPilot] ACTION {key}");
        return true;
    }

    private void ObserveTask(Task task, string operation)
    {
        TaskHelper.RunSafely(ObserveCore());

        async Task ObserveCore()
        {
            try
            {
                await task.ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Entry.Logger.Error($"[RunPilot] ASYNC_ACTION_ERROR operation={operation} type={ex.GetType().Name} message={ex.Message}");
                SolverDispatcher.Post(() => SetStatus("manual", $"{operation}: {ex.GetType().Name}"));
            }
        }
    }
}
