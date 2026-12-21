using CombatSolver.Api;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.CardRewardAlternatives;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Rewards;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Runs;

namespace CombatSolver.RunPilot;

internal static class RunPilotNativeActions
{
    public static IReadOnlyList<NRewardButton> RewardButtons(NRewardsScreen screen)
        => RunPilotGame.Descendants<NRewardButton>(screen)
            .Concat(screen._rewardButtons.OfType<NRewardButton>())
            .Distinct()
            .OrderBy(button => button.Reward is SpecialCardReward ? 0 : 1)
            .ThenBy(button => button.GlobalPosition.Y)
            .ThenBy(button => button.GlobalPosition.X)
            .ToArray();

    public static bool ClaimNextReward(NRewardsScreen screen)
    {
        IReadOnlyList<NRewardButton> buttons = RewardButtons(screen);
        foreach (NRewardButton button in buttons)
        {
            if (button.Reward is SpecialCardReward && !RunPilotGame.CanClick(button))
                return false;
            if (!RunPilotGame.CanClick(button))
                continue;
            if (button.Reward is PotionReward && RunPilotGame.Me?.HasOpenPotionSlots == false)
                continue;
            bool clicked = RunPilotGame.Click(button);
            if (clicked)
                Entry.Logger.Info($"[RunPilot] REWARD_CLAIM type={button.Reward?.GetType().Name ?? "Unknown"} special={button.Reward is SpecialCardReward}");
            return clicked;
        }
        if (RunPilotGame.CanClick(screen._proceedButton))
            return RunPilotGame.Click(screen._proceedButton);
        return false;
    }

    public static bool SkipCardReward(NCardRewardSelectionScreen screen)
    {
        int skipIndex = screen._extraOptions
            .Select((option, index) => (option, index))
            .Where(pair => string.Equals(pair.option.OptionId, "SKIP", StringComparison.OrdinalIgnoreCase))
            .Select(pair => pair.index)
            .DefaultIfEmpty(-1)
            .First();
        if (skipIndex < 0)
            return false;
        screen.OnAlternateRewardSelected(skipIndex);
        Entry.Logger.Info($"[RunPilot] CARD_REWARD_SKIPPED alternative_index={skipIndex}");
        return true;
    }

    public static bool EnterMapPoint(NMapScreen map, NMapPoint point)
    {
        if (!map.IsOpen || map.IsTraveling || !point.IsEnabled || !RunPilotGame.IsCurrent(map))
            return false;
        map.OnMapPointSelectedLocally(point);
        return true;
    }

    public static void OpenShop(NMerchantRoom room)
    {
        if (!room.Inventory.IsOpen)
            room.OpenInventory();
    }

    public static void CloseShop(NMerchantInventory inventory)
    {
        if (inventory.IsOpen && !inventory._isInputBlocked)
            inventory.Close();
    }

    public static async Task<bool> PurchaseAsync(MerchantEntry entry, CancellationToken token)
    {
        if (!entry.IsStocked || !entry.EnoughGold)
            return false;
        Task<bool> purchase = RunManager.Instance.MerchantSynchronizer.PurchaseLocalEntry(entry);
        return await purchase.WaitAsync(TimeSpan.FromSeconds(20), token);
    }

    public static bool ProceedEvent(EventModel eventModel)
    {
        if (!eventModel.IsFinished)
            return false;
        NEventRoom.Proceed();
        Entry.Logger.Info($"[RunPilot] EVENT_PROCEED id={eventModel.Id.Entry}");
        return true;
    }

    public static void ChooseEvent(EventModel eventModel, int index)
    {
        EventOption option = eventModel.CurrentOptions[index];
        if (option.IsLocked)
            return;
        if (option.IsProceed)
            TaskHelper.RunSafely(option.Chosen());
        else
            RunManager.Instance.EventSynchronizer.ChooseLocalOption(index);
    }

    public static void ChooseRest(int index)
    {
        Task<bool> choice = RunManager.Instance.RestSiteSynchronizer.ChooseLocalOption(index);
        TaskHelper.RunSafely(choice);
    }

    public static bool OpenChest(NTreasureRoom room) => RunPilotGame.Click(room._chestButton);

    public static void PickTreasureRelic(int index)
        => RunManager.Instance.TreasureRoomRelicSynchronizer.PickRelicLocally(index);

    public static bool Proceed(IRoomWithProceedButton room) => RunPilotGame.ClickProceed(room);

    public static bool ProceedRewards(NRewardsScreen screen) => RunPilotGame.Click(screen._proceedButton);
}
