using CombatSolver.RunPilot.Data;
using Godot;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Runs;

namespace CombatSolver.RunPilot;

internal sealed partial class RunPilotController
{
    private CodexDataStore? _codexStore;
    private CancellationTokenSource _wikiLifetime = new();
    private bool _wikiInitializationDone;

    private CodexSnapshot Codex => _codexStore?.Snapshot ?? CodexSnapshot.Empty;

    private void InitializeData()
    {
        string directory = Path.Combine(OS.GetUserDataDir(), "RunPilot");
        _codexStore = new CodexDataStore(directory);
        WikiSummary = "Codex · offline";
        TaskHelper.RunSafely(LoadCodexAsync());
    }

    private async Task LoadCodexAsync()
    {
        try
        {
            CodexSnapshot snapshot = await _codexStore!.LoadAsync(_wikiLifetime.Token).ConfigureAwait(false);
            SolverDispatcher.Post(() =>
            {
                _wikiInitializationDone = true;
                UpdateWikiSummary(snapshot);
            });
        }
        catch (Exception ex)
        {
            Entry.Logger.Warn($"[RunPilot] CODEX_LOAD_ERROR type={ex.GetType().Name} message={ex.Message}");
            SolverDispatcher.Post(() =>
            {
                _wikiInitializationDone = true;
                WikiSummary = "Codex · offline fallback";
            });
        }
    }

    private void EnsureWikiForRun(RunState run)
    {
        RunPilotSettings settings = RunPilotSettingsStore.Current;
        if (!settings.WikiSyncEnabled || !_wikiInitializationDone || IsWikiSyncing || _codexStore == null)
            return;
        string character = RunPilotGame.CharacterId(run);
        CodexCharacterCache? cache = Codex.ForCharacter(character);
        bool stale = cache == null
            || DateTimeOffset.UtcNow - cache.SyncedAt > TimeSpan.FromHours(settings.AutoSyncHours)
            || Codex.Global == null
            || Codex.Global.EventDefinitions.Count == 0
            || Codex.Global.CardDefinitions.Count == 0;
        if (stale)
            StartWikiSync(force: false);
    }

    private void StartWikiSync(bool force)
    {
        if (IsWikiSyncing || _codexStore == null || !_wikiInitializationDone)
            return;
        RunState? run = RunPilotGame.Run;
        if (run == null)
        {
            WikiSummary = "Codex · start a run to sync";
            return;
        }
        string character = RunPilotGame.CharacterId(run);
        if (!force && Codex.ForCharacter(character) is { } cache
            && DateTimeOffset.UtcNow - cache.SyncedAt <= TimeSpan.FromHours(RunPilotSettingsStore.Current.AutoSyncHours))
            return;
        TaskHelper.RunSafely(SyncCodexAsync(character));
    }

    private async Task SyncCodexAsync(string character)
    {
        IsWikiSyncing = true;
        WikiSummary = $"Codex · syncing {character}";
        try
        {
            CodexSyncResult result = await _codexStore!.SyncAsync(character, _wikiLifetime.Token).ConfigureAwait(false);
            SolverDispatcher.Post(() =>
            {
                if (result.Success)
                {
                    Entry.Logger.Info($"[RunPilot] CODEX_SYNCED character={character}");
                    UpdateWikiSummary(result.Snapshot);
                }
                else
                {
                    Entry.Logger.Warn($"[RunPilot] CODEX_SYNC_FAILED character={character} error={result.Error}");
                    WikiSummary = $"Codex · sync failed; cached/offline policy active";
                }
                IsWikiSyncing = false;
            });
        }
        catch (OperationCanceledException) when (_wikiLifetime.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Entry.Logger.Warn($"[RunPilot] CODEX_SYNC_ERROR type={ex.GetType().Name} message={ex.Message}");
            SolverDispatcher.Post(() =>
            {
                WikiSummary = "Codex · sync failed; cached/offline policy active";
                IsWikiSyncing = false;
            });
        }
    }

    private void UpdateWikiSummary(CodexSnapshot snapshot)
    {
        string? character = RunPilotGame.Run is { } run ? RunPilotGame.CharacterId(run) : null;
        CodexCharacterCache? cache = snapshot.ForCharacter(character);
        WikiSummary = cache == null
            ? $"Codex · {snapshot.Characters.Count} character cache(s); offline for current hero"
            : $"Codex · {cache.Character} · {cache.Cards.Rows.Count} cards · {cache.SyncedAt:yyyy-MM-dd}";
    }

    private void DisposeData()
    {
        _wikiLifetime.Cancel();
        _wikiLifetime.Dispose();
        _codexStore?.Dispose();
        _codexStore = null;
    }
}
