using CombatSolver.RunPilot.Policy;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Ancients;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
using MegaCrit.Sts2.Core.Runs;
using PolicyEventOption = CombatSolver.RunPilot.Policy.EventOption;
using NativeEventOption = MegaCrit.Sts2.Core.Events.EventOption;

namespace CombatSolver.RunPilot;

internal sealed partial class RunPilotController
{
    private string _shopContextKey = string.Empty;
    private bool _shopCompleted;
    private bool _shopPurchasePending;
    private int _shopCardsBought;
    private readonly HashSet<uint> _failedShopEntries = [];

    private void RunOneRoomStep()
    {
        RunState? run = RunPilotGame.Run;
        if (run == null || !RunPilotSettingsStore.Current.MasterEnabled)
            return;
        if (CombatManager.Instance.IsInProgress)
            return;
        IScreenContext? screen = RunPilotGame.Screen;
        switch (screen)
        {
            case NCardRewardSelectionScreen rewardCards:
                HandleCardRewardScreen(rewardCards);
                return;
            case NDeckUpgradeSelectScreen upgrade:
                HandleUpgradeScreen(upgrade);
                return;
            case NDeckTransformSelectScreen transform:
                HandleTransformScreen(transform);
                return;
            case NDeckEnchantSelectScreen enchant:
                HandleEnchantScreen(enchant);
                return;
            case NDeckCardSelectScreen deck:
                HandleDeckCardScreen(deck);
                return;
            case NSimpleCardSelectScreen simple:
                HandleSimpleCardScreen(simple);
                return;
            case NChooseABundleSelectionScreen bundles:
                HandleBundleScreen(run, bundles);
                return;
            case NChooseACardSelectionScreen choose:
                HandleChooseCardScreen(choose);
                return;
            case NRewardsScreen rewards:
                HandleRewardsScreen(rewards);
                return;
        }

        if (!RunPilotGame.IsStableSinglePlayer(run))
        {
            SetStatus("waiting");
            return;
        }

        switch (screen)
        {
            case NMapScreen map:
                HandleMapScreen(run, map);
                return;
            case NMerchantInventory inventory:
                HandleShopInventory(run, inventory);
                return;
            case NMerchantRoom merchant:
                HandleMerchantRoom(run, merchant);
                return;
            case NEventRoom:
                HandleEventRoom(run);
                return;
            case NRestSiteRoom rest:
                HandleRestRoom(run, rest);
                return;
            case NTreasureRoom treasure:
                HandleTreasureRoom(run, treasure);
                return;
            case NMapRoom:
            case NCombatRoom:
                SetStatus("waiting");
                return;
            default:
                SetStatus("manual", screen?.GetType().Name ?? "未知画面");
                return;
        }
    }

    private void HandleRewardsScreen(NRewardsScreen screen)
    {
        SetStatus("reward");
        int count = RunPilotNativeActions.RewardButtons(screen).Count;
        if (!TryMarkAction($"reward:{count}:{screen._proceedButton.IsEnabled}"))
            return;
        if (!RunPilotNativeActions.ClaimNextReward(screen))
            SetStatus("waiting", "奖励动画或未满足领取条件");
    }

    private void HandleMapScreen(RunState run, NMapScreen map)
    {
        if (!RunPilotSettingsStore.Current.AutoEnterRooms)
        {
            SetStatus("map_wait");
            return;
        }
        if (!map.IsOpen || map.IsTraveling || !(map.IsTravelEnabled || map.IsDebugTravelEnabled))
        {
            SetStatus("waiting", "地图正在移动");
            return;
        }

        SetStatus("map");
        DecisionResult decision = RoutePlanner.ChooseRoute(
            RunPilotAdapter.CaptureRun(run),
            RunPilotAdapter.CaptureMap(run, map));
        if (decision.Route is { } plan)
        {
            RouteSummary = $"{string.Join(" → ", plan.NodeIds)} · ~{plan.ExpectedHpLoss:0.#} HP";
            Entry.Logger.Info($"[RunPilot] ROUTE {plan.Summary}");
        }
        if (decision.Status != DecisionStatus.Execute || decision.SelectedId == null)
        {
            SetStatus("manual", decision.Summary);
            return;
        }

        int act = run.CurrentActIndex + 1;
        NMapPoint? point = map._mapPointDictionary.Values.FirstOrDefault(candidate =>
            RunPilotAdapter.NodeId(act, candidate.Point.coord) == decision.SelectedId && candidate.IsEnabled);
        if (point == null)
        {
            SetStatus("manual", "最佳路线节点当前不可点击");
            return;
        }
        if (!TryMarkAction($"map:{decision.SelectedId}", 1800))
            return;
        if (!RunPilotNativeActions.EnterMapPoint(map, point))
        {
            SetStatus("manual", "地图节点状态已变化");
            return;
        }
        Entry.Logger.Info($"[RunPilot] MAP_SELECTED {decision.SelectedId}");
    }

    private void HandleMerchantRoom(RunState run, NMerchantRoom room)
    {
        string key = ShopContextKey(run);
        if (_shopContextKey != key)
        {
            _shopContextKey = key;
            _shopCompleted = false;
            _shopPurchasePending = false;
            _shopCardsBought = 0;
            _failedShopEntries.Clear();
        }
        SetStatus("shop");
        if (!_shopCompleted)
        {
            if (!TryMarkAction($"shop-open:{key}"))
                return;
            RunPilotNativeActions.OpenShop(room);
            return;
        }
        if (!TryMarkAction($"shop-leave:{key}"))
            return;
        RunPilotNativeActions.Proceed(room);
    }

    private void HandleShopInventory(RunState run, NMerchantInventory screen)
    {
        SetStatus("shop");
        if (_shopPurchasePending)
        {
            SetStatus("waiting", "商店购买结算中");
            return;
        }
        MerchantInventory? inventory = screen.Inventory;
        if (inventory == null || screen._isInputBlocked)
        {
            SetStatus("waiting", "商店正在结算");
            return;
        }
        if (inventory.IsBlitzShop)
        {
            SetStatus("manual", "极速模式商店货架尚未适配");
            return;
        }

        RunStateSummary summary = RunPilotAdapter.CaptureRun(run);
        var stock = RunPilotAdapter.ShopItems(inventory)
            .Where(i => i.EntryId is not uint id || !_failedShopEntries.Contains(id)).ToArray();
        DecisionResult decision = ShopPolicy.ChoosePurchase(summary, stock, Codex, cardsBought: _shopCardsBought);
        if (decision.Status == DecisionStatus.NoAction)
        {
            _shopCompleted = true;
            if (TryMarkAction($"shop-close:{ShopContextKey(run)}"))
                RunPilotNativeActions.CloseShop(screen);
            return;
        }
        if (decision.Status != DecisionStatus.Execute || decision.SelectedId == null)
        {
            SetStatus("manual", decision.Summary);
            return;
        }
        MerchantEntry? entry = RunPilotAdapter.FindShopEntry(inventory, decision.SelectedId, decision.ShopEntryId);
        if (entry == null)
        {
            SetStatus("manual", "商品库存已经变化");
            return;
        }

        if (entry is MerchantCardRemovalEntry)
        {
            if (!TryMarkAction($"shop-remove:{entry.Id}"))
                return;
            Task<bool> purchase = RunManager.Instance.MerchantSynchronizer.PurchaseLocalEntry(entry);
            StartShopPurchase(purchase, "shop-card-removal", entry);
            SetStatus("card", decision.TargetId == null ? "选择要删除的牌" : $"删牌目标 {decision.TargetId}");
            return;
        }

        if (!TryMarkAction($"shop-buy:{decision.SelectedId}:{entry.Cost}", 1400))
            return;
        Entry.Logger.Info($"[RunPilot] SHOP gold={summary.Gold} relics={stock.Count(i => i.Kind == ShopItemKind.Relic)} {decision.Summary}");
        Task<bool> standardPurchase = RunManager.Instance.MerchantSynchronizer.PurchaseLocalEntry(entry);
        StartShopPurchase(standardPurchase, $"shop-buy:{decision.SelectedId}", entry);
    }

    private void StartShopPurchase(Task<bool> purchase, string operation, MerchantEntry entry)
    {
        _shopPurchasePending = true;
        TaskHelper.RunSafely(CompletePurchaseAsync());

        async Task CompletePurchaseAsync()
        {
            try
            {
                bool bought = await purchase.ConfigureAwait(false);
                SolverDispatcher.Post(() =>
                {
                    _shopPurchasePending = false;
                    if (!bought && entry.Id is uint id)
                        _failedShopEntries.Add(id);
                    if (bought && entry is MerchantCardEntry)
                        _shopCardsBought++;
                    Entry.Logger.Info($"[RunPilot] SHOP_PURCHASE_RESULT operation={operation} success={bought.ToString().ToLowerInvariant()}");
                });
            }
            catch (Exception ex)
            {
                Entry.Logger.Error($"[RunPilot] SHOP_PURCHASE_ERROR operation={operation} type={ex.GetType().Name} message={ex.Message}");
                SolverDispatcher.Post(() =>
                {
                    _shopPurchasePending = false;
                    if (entry.Id is uint id)
                        _failedShopEntries.Add(id);
                });
            }
        }
    }

    private void HandleEventRoom(RunState run)
    {
        EventModel? eventModel = RunManager.Instance.EventSynchronizer.GetLocalEvent();
        if (eventModel == null)
        {
            SetStatus("waiting");
            return;
        }
        if (eventModel.IsFinished)
        {
            SetStatus("event", $"{eventModel.Id.Entry} · 离开事件");
            if (TryMarkAction($"event-proceed:{eventModel.Id.Entry}", 900))
                RunPilotNativeActions.ProceedEvent(eventModel);
            return;
        }
        if (RunPilotSettingsStore.Current.PlayerChoosesEvents)
        {
            SetStatus("event_wait", eventModel.Id.Entry);
            return;
        }
        SetStatus("event", eventModel.Id.Entry);
        IReadOnlyList<NativeEventOption> nativeOptions = eventModel.CurrentOptions;
        if (eventModel is TheArchitect && (nativeOptions.Count == 0 || nativeOptions.Any(o => o.WasChosen)))
        {
            SetStatus("waiting", "等待建筑师动画");
            return;
        }
        var candidates = nativeOptions.Select((option, index) => (option, index))
            .Where(pair => !pair.option.IsLocked)
            .Where(pair => pair.option.WillKillPlayer?.Invoke(RunPilotGame.Me!) != true)
            .ToArray();
        if (candidates.Length == 0)
        {
            SetStatus("manual", "没有可用且非明确致死的事件选项");
            return;
        }

        int selectedIndex = -1;
        string summary;
        if (eventModel is TheFutureOfPotions future)
        {
            var potions = RunPilotGame.Me!.Potions.Take(3).ToArray();
            if (potions.Length != nativeOptions.Count || future._cardTypes == null ||
                potions.Any(p => !future._cardTypes.ContainsKey(p)))
            {
                SetStatus("waiting", "等待药水选项");
                return;
            }
            var offers = candidates.Select(pair =>
            {
                var potion = potions[pair.index];
                return new PotionTrade(pair.index, potion.Id.Entry, future._cardTypes[potion] switch
                {
                    MegaCrit.Sts2.Core.Entities.Cards.CardType.Attack => CardType.Attack,
                    MegaCrit.Sts2.Core.Entities.Cards.CardType.Power => CardType.Power,
                    _ => CardType.Skill
                }, potion.Rarity switch
                {
                    MegaCrit.Sts2.Core.Entities.Potions.PotionRarity.Rare or MegaCrit.Sts2.Core.Entities.Potions.PotionRarity.Event => CardRarity.Rare,
                    MegaCrit.Sts2.Core.Entities.Potions.PotionRarity.Uncommon => CardRarity.Uncommon,
                    _ => CardRarity.Common
                });
            });
            var trade = PotionTradePolicy.Choose(RunPilotAdapter.CaptureRun(run), offers);
            selectedIndex = trade.Index;
            summary = $"Potion[{trade.Index}] {trade.Potion} -> {trade.Rarity} {trade.Type}";
        }
        else if (eventModel is AncientEventModel && candidates.All(pair => pair.option.Relic != null))
        {
            RelicState[] relics = candidates.Select(pair => RunPilotAdapter.ToRelic(
                pair.option.Relic!, eventModel.Id.Entry)).ToArray();
            DecisionResult relicDecision = RelicPolicy.ChooseRelic(RunPilotAdapter.CaptureRun(run), relics, Codex);
            selectedIndex = candidates.Where(pair =>
                    RunPilotGame.RelicId(pair.option.Relic!) == relicDecision.SelectedId)
                .Select(pair => (int?)pair.index)
                .FirstOrDefault() ?? -1;
            summary = relicDecision.Summary;
        }
        else
        {
            PolicyEventOption[] options = candidates.Select(pair =>
            {
                string rawId = pair.option.TextKey;
                string id = eventModel is TheArchitect ? rawId : ShortOptionId(rawId);
                if (eventModel is SlipperyBridge bridge)
                {
                    return new PolicyEventOption(id,
                        EstimatedHpLoss: id.StartsWith("HOLD_ON_", StringComparison.Ordinal)
                            ? bridge.DynamicVars["HpLoss"].IntValue : null,
                        RemovalTarget: id == "OVERCOME" && bridge._randomCardToLose is { } target
                            ? RunPilotAdapter.ToCard(target) : null);
                }
                string? pageId = OptionPageId(rawId);
                bool leave = id.Contains("LEAVE", StringComparison.OrdinalIgnoreCase)
                    || id.Contains("EXIT", StringComparison.OrdinalIgnoreCase)
                    || id.Contains("IGNORE", StringComparison.OrdinalIgnoreCase)
                    || id.Contains("ABSTAIN", StringComparison.OrdinalIgnoreCase);
                return new PolicyEventOption(id, pair.option.IsProceed, leave, pair.option.IsProceed || leave, PageId: pageId);
            }).ToArray();
            DecisionResult decision = EventPolicy.ChooseEvent(
                RunPilotAdapter.CaptureRun(run), eventModel.Id.Entry, options, Codex);
            summary = decision.Summary;
            if (decision.Status == DecisionStatus.Execute && decision.SelectedId != null)
            {
                int position = Array.FindIndex(options, option => option.Id == decision.SelectedId);
                if (position >= 0)
                    selectedIndex = candidates[position].index;
            }
            else if (decision.Status == DecisionStatus.RequiresHuman)
            {
                SetStatus("manual", summary);
                return;
            }
        }
        if (selectedIndex < 0)
        {
            SetStatus("manual", "事件选项没有可执行决策");
            return;
        }
        NativeEventOption selected = nativeOptions[selectedIndex];
        if (eventModel is TheArchitect or SlipperyBridge or TheFutureOfPotions)
        {
            var button = NEventRoom.Instance?.Layout?.OptionButtons
                .FirstOrDefault(b => ReferenceEquals(b.Option, selected) && b.Index == selectedIndex);
            if (selected.WasChosen || !RunPilotGame.CanClick(button))
            {
                SetStatus("waiting", "等待事件按钮就绪");
                return;
            }
            if (TryMarkAction($"event:{eventModel.Id.Entry}:{selected.TextKey}", 900))
            {
                Entry.Logger.Info($"[RunPilot] EVENT_DECISION {summary}");
                RunPilotGame.Click(button);
            }
            return;
        }
        if (!TryMarkAction($"event:{eventModel.Id.Entry}:{selectedIndex}:{selected.TextKey}", 1200))
            return;
        Entry.Logger.Info($"[RunPilot] EVENT_DECISION {summary}");
        RunPilotNativeActions.ChooseEvent(eventModel, selectedIndex);
    }

    private void HandleRestRoom(RunState run, NRestSiteRoom room)
    {
        SetStatus("rest");
        IReadOnlyList<RestSiteOption> native = RunManager.Instance.RestSiteSynchronizer.GetLocalOptions();
        var enabled = native.Select((option, index) => (option, index))
            .Where(pair => pair.option.IsEnabled)
            .ToArray();
        if (enabled.Length == 0)
        {
            if (TryMarkAction("rest-proceed"))
                RunPilotNativeActions.Proceed(room);
            return;
        }
        DecisionResult decision = CampfirePolicy.ChooseCampfire(
            RunPilotAdapter.CaptureRun(run), enabled.Select(pair => pair.option.OptionId).ToArray(), Codex);
        if (decision.Status != DecisionStatus.Execute || decision.SelectedId == null)
        {
            SetStatus("manual", decision.Summary);
            return;
        }
        int index = enabled.Where(pair => pair.option.OptionId == decision.SelectedId)
            .Select(pair => (int?)pair.index)
            .FirstOrDefault() ?? -1;
        if (index < 0)
        {
            SetStatus("manual", "篝火选项已经变化");
            return;
        }
        if (!TryMarkAction($"rest:{decision.SelectedId}", 1200))
            return;
        Entry.Logger.Info($"[RunPilot] REST_DECISION {decision.Summary}");
        RunPilotNativeActions.ChooseRest(index);
    }

    private void HandleTreasureRoom(RunState run, NTreasureRoom room)
    {
        SetStatus("treasure");
        if (!room._isRelicCollectionOpen)
        {
            if (room._proceedButtonState == NTreasureRoom.ProceedButtonState.Proceed)
            {
                if (RunPilotGame.CanClick(room.ProceedButton) && TryMarkAction("treasure-proceed"))
                    RunPilotNativeActions.Proceed(room);
            }
            else if (RunPilotGame.CanClick(room._chestButton)
                && room._chestButton.MouseFilter != Godot.Control.MouseFilterEnum.Ignore
                && TryMarkAction("treasure-open", 1400))
                RunPilotNativeActions.OpenChest(room);
            return;
        }

        // CurrentRelics can be populated before InitializeRelics creates the UI holders.
        IReadOnlyList<RelicModel>? relics = RunManager.Instance.TreasureRoomRelicSynchronizer.CurrentRelics;
        if (relics is { Count: > 0 })
        {
            DecisionResult decision = RelicPolicy.ChooseRelic(
                RunPilotAdapter.CaptureRun(run), relics.Select(relic => RunPilotAdapter.ToRelic(relic)).ToArray(), Codex);
            int index = relics.Select((relic, i) => (relic, i))
                .Where(pair => RunPilotGame.RelicId(pair.relic) == decision.SelectedId)
                .Select(pair => (int?)pair.i)
                .FirstOrDefault() ?? -1;
            if (index < 0)
            {
                SetStatus("manual", "宝箱遗物已经变化");
                return;
            }
            var holder = room._relicCollection.HoldersInUse.FirstOrDefault(h => h.Index == index);
            if (holder != null && RunPilotGame.CanClick(holder)
                && holder.MouseFilter != Godot.Control.MouseFilterEnum.Ignore
                && TryMarkAction($"treasure-pick:{decision.SelectedId}", 1200))
                RunPilotGame.Click(holder);
            return;
        }
        SetStatus("waiting", "等待宝箱动画");
    }

    private static string ShortOptionId(string id)
    {
        int separator = id.LastIndexOf('.');
        return separator >= 0 && separator + 1 < id.Length ? id[(separator + 1)..] : id;
    }

    private static string? OptionPageId(string id)
    {
        string[] parts = id.Split('.', StringSplitOptions.RemoveEmptyEntries);
        for (int index = 0; index + 1 < parts.Length; index++)
        {
            if (string.Equals(parts[index], "pages", StringComparison.OrdinalIgnoreCase))
                return parts[index + 1];
        }
        return null;
    }

    private static string ShopContextKey(RunState run)
        => $"{run.CurrentActIndex}:{run.CurrentMapCoord}:{run.TotalFloor}";
}
