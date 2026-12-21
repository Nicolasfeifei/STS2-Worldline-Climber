using CombatSolver.RunPilot;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Models.Enchantments;
using MegaCrit.Sts2.Core.Models.Potions;
using MegaCrit.Sts2.Core.Rewards;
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
            if (_request.ScenarioId == "RUNPILOT-DECISIONS")
            {
                RunPilotSettingsStore.Update(active with { PlayerChoosesEvents = true });
                SetStage("runpilot_skip");
                var options = CardCreationOptions.ForNonCombatWithUniformOdds([player.Character.CardPool]);
                int startCount = player.Deck.Cards.Count;
                var bad = new CardReward([run.CreateCard<Injury>(player), run.CreateCard<Doubt>(player)],
                    CardCreationSource.Other, player, options);
                var good = new CardReward([run.CreateCard<Bludgeon>(player)], CardCreationSource.Other, player, options)
                    { CanSkip = false };
                await RewardsCmd.OfferCustom(player, [bad, good]);
                if (player.Deck.Cards.Count != startCount + 1 || !player.Deck.Cards.Any(c => c is Bludgeon))
                    throw new InvalidOperationException("Did not skip curses and take the forced card.");
                _completedChecks.Add("RunPilot:SkipThenForcedCard");

                SetStage("runpilot_optional_grid");
                var grid = await CardSelectCmd.FromSimpleGridForRewards(
                    new MegaCrit.Sts2.Core.GameActions.Multiplayer.BlockingPlayerChoiceContext(),
                    [new(run.CreateCard<Injury>(player)), new(run.CreateCard<Doubt>(player))], player,
                    new CardSelectorPrefs(CardSelectorPrefs.UpgradeSelectionPrompt, 0, 2));
                if (grid.Any())
                    throw new InvalidOperationException("Optional grid accepted a curse.");
                _completedChecks.Add("RunPilot:EmptyOptionalGridConfirmed");

                SetStage("runpilot_enchants");
                await CardPileCmd.Add(run.CreateCard<Dominate>(player), PileType.Deck);
                await CardPileCmd.Add(run.CreateCard<Impervious>(player), PileType.Deck);
                var prefs = new CardSelectorPrefs(CardSelectorPrefs.EnchantSelectionPrompt, 1);
                var glam = (await CardSelectCmd.FromDeckForEnchantment(player, ModelDb.Enchantment<Glam>(), 1, prefs)).Single();
                var imbued = (await CardSelectCmd.FromDeckForEnchantment(player, ModelDb.Enchantment<Imbued>(), 1, prefs)).Single();
                if (glam.IsBasicStrikeOrDefend || imbued is not Impervious)
                    throw new InvalidOperationException($"Unexpected targets {glam.Id}, {imbued.Id}");
                _completedChecks.Add($"RunPilot:Glam={glam.Id}:Imbued={imbued.Id}");

                SetStage("runpilot_potions");
                await PotionCmd.TryToProcure<FairyInABottle>(player);
                await PotionCmd.TryToProcure<FirePotion>(player);
                await RunManager.Instance.EnterRoomDebug(RoomType.Event, model: ModelDb.Event<TheFutureOfPotions>(), showTransition: false);
                RunPilotSettingsStore.Update(active);
                await WaitAsync(() => RunPilotGame.Screen is NMapScreen { IsOpen: true });
                if (player.Potions.Single() is not FairyInABottle)
                    throw new InvalidOperationException("Emergency potion was traded.");
                _completedChecks.Add("RunPilot:TradeSecondPotion:KeepFairy");

                SetStage("runpilot_shop");
                await PlayerCmd.SetGold(320, player);
                int relics = player.Relics.Count;
                await RunManager.Instance.EnterRoomDebug(RoomType.Shop, showTransition: false);
                await WaitAsync(() => RunPilotGame.Screen is NMapScreen { IsOpen: true });
                if (player.Relics.Count <= relics || player.Gold >= 320 || player.Gold < 55)
                    throw new InvalidOperationException("No relic purchased.");
                _completedChecks.Add($"RunPilot:Shop:Relics+{player.Relics.Count - relics}:GoldLeft={player.Gold}");
                return;
            }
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
