using CombatSolver.RunPilot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Unlocks;

namespace CombatSolver;

internal sealed partial class UnattendedTestRunner
{
    private async Task CheckRunPilotRoomsAsync()
    {
        SetStage("runpilot_start");
        await _host.GameStartupComplete;
        if (!RunPilotController.IsInitializedForTesting || !OnlinePresence.IsHeadless()
            || RunManager.Instance.IsInProgress || _request.CharacterId != "IRONCLAD")
            throw new InvalidOperationException("Room checks require a fresh headless Ironclad run.");
        var initial = RunPilotSettingsStore.Current;
        var player = Player.CreateForNewRun(ModelDb.Character<Ironclad>(), UnlockState.all, 1UL);
        var run = await _host.StartNewSingleplayerRun(player, false, ActModel.GetDefaultList(),
            [], _request.Seed, GameMode.Standard, false);
        var active = initial with { MasterEnabled = true, AutoEnterRooms = false,
            PlayerChoosesEvents = false, WikiSyncEnabled = false, SearchDegreeOfParallelism = 2 };
        try
        {
            SetStage("runpilot_treasure");
            int before = player.Relics.Count;
            bool boss = _request.ScenarioId == "RUNPILOT-BOSS";
            if (boss)
            {
                var last = run.Map.GetAllMapPoints().First(p => p.coord.row == run.Map.GetRowCount() - 1);
                run.ActFloor = last.coord.row + 1;
                await RunManager.Instance.EnterMapCoordDebug(last.coord, RoomType.Treasure, showTransition: false);
                // Debug travel omits RunManager.AfterMapLocationChanged, unlike normal map travel.
                RunManager.Instance.MapSelectionSynchronizer.OnLocationChanged(run.MapLocation);
            }
            else
                await RunManager.Instance.EnterRoomDebug(RoomType.Treasure, showTransition: false);
            var offered = RunManager.Instance.TreasureRoomRelicSynchronizer.CurrentRelics!.Single().Id;
            RunPilotSettingsStore.Update(active);
            await WaitAsync(() => RunPilotGame.Screen is NMapScreen { IsOpen: true });
            if (player.Relics.Count != before + 1 || !player.Relics.Any(r => r.Id == offered))
                throw new InvalidOperationException($"Treasure did not award {offered} exactly once.");
            _completedChecks.Add($"RunPilot:Treasure:Awarded:{offered}");

            if (boss)
            {
                SetStage("runpilot_boss");
                player.Creature.SetCurrentHpInternal(4);
                RunPilotSettingsStore.Update(active with { AutoEnterRooms = true });
                await WaitAsync(() => NMapScreen.Instance?.IsTraveling == true);
                RunPilotController.ToggleMaster();
                await WaitAsync(() => run.CurrentRoom is CombatRoom && run.CurrentMapCoord == run.Map.BossMapPoint.coord);
                _completedChecks.Add("RunPilot:Boss:EnteredAt4HP");
                return;
            }

            SetStage("runpilot_bridge");
            // The only non-basic is guaranteed to be offered first.
            await CardPileCmd.Add(run.CreateCard<Offering>(player), PileType.Deck);
            var cards = player.Deck.Cards.ToArray();
            await RunManager.Instance.EnterRoomDebug(RoomType.Event,
                model: ModelDb.Event<SlipperyBridge>(), showTransition: false);
            await WaitAsync(() => RunPilotGame.Screen is NMapScreen { IsOpen: true });
            var removed = cards.Except(player.Deck.Cards).Single();
            if (!removed.IsBasicStrikeOrDefend)
                throw new InvalidOperationException($"Unexpected bridge removal {removed.Id}.");
            _completedChecks.Add($"RunPilot:Bridge:Removed:{removed.Id}");

            SetStage("runpilot_pael");
            RunPilotSettingsStore.Update(active with { PlayerChoosesEvents = true });
            await RunManager.Instance.EnterRoomDebug(RoomType.Event, model: ModelDb.Event<Pael>(), showTransition: false);
            var obtain = RelicCmd.Obtain<PaelsTooth>(player);
            await WaitAsync(() => obtain.IsCompleted);
            var tooth = await obtain;
            if (tooth.SerializableCards.Count != 5 || player.Deck.Cards.Count(c => c.IsBasicStrikeOrDefend) != 3 ||
                !player.Deck.Cards.Any(c => c is Bash) || !player.Deck.Cards.Any(c => c is Offering))
                throw new InvalidOperationException("Pael did not store exactly five basic cards.");
            _completedChecks.Add("RunPilot:Pael:FiveBasics");

            SetStage("runpilot_architect");
            await RunManager.Instance.EnterRoomDebug(RoomType.Event, model: ModelDb.Event<TheArchitect>(), showTransition: false);
            RunPilotSettingsStore.Update(active);
            await WaitAsync(() => run.IsGameOver);
            _completedChecks.Add("RunPilot:Architect:WinRun");
        }
        finally
        {
            if (RunPilotSettingsStore.Current.MasterEnabled != initial.MasterEnabled)
                RunPilotController.ToggleMaster();
            RunPilotSettingsStore.Update(initial);
        }

        async Task WaitAsync(Func<bool> ready)
        {
            if (!await RunPilotGame.WaitUntilAsync(_host, ready, TimeSpan.FromSeconds(25), CancellationToken.None))
                throw new TimeoutException($"RunPilot stalled on {RunPilotGame.Screen?.GetType().Name} " +
                    $"{RunPilotController.StatusCode} {RunPilotController.StatusDetail}");
        }
    }
}
