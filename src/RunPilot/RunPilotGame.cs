using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using MegaCrit.Sts2.Core.Runs;

namespace CombatSolver.RunPilot;

internal static class RunPilotGame
{
    public static RunState? Run => RunManager.Instance?.DebugOnlyGetState();

    public static Player? Me => Run is { } run ? LocalContext.GetMe(run) : null;

    public static IScreenContext? Screen => ActiveScreenContext.Instance.GetCurrentScreen();

    public static bool IsCurrent(IScreenContext screen) => ActiveScreenContext.Instance.IsCurrent(screen);

    public static bool IsStableSinglePlayer(RunState run)
        => run.Players.Count == 1
           && RunManager.Instance.NetService.Type == NetGameType.Singleplayer
           && !run.IsGameOver
           && !CombatManager.Instance.IsInProgress
           && RunManager.Instance.ActionExecutor.CurrentlyRunningAction == null;

    public static bool CanClick(NClickableControl? button)
        => button != null
           && GodotObject.IsInstanceValid(button)
           && button.IsEnabled
           && button.IsVisibleInTree();

    public static bool Click(NClickableControl? button)
    {
        if (!CanClick(button))
            return false;
        button!.ForceClick();
        return true;
    }

    public static bool ClickProceed(IRoomWithProceedButton? room)
        => room != null && Click(room.ProceedButton);

    public static async Task WaitFramesAsync(NGame host, int count, CancellationToken token)
    {
        for (int i = 0; i < count; i++)
        {
            token.ThrowIfCancellationRequested();
            await host.ToSignal(host.GetTree(), SceneTree.SignalName.ProcessFrame);
        }
    }

    public static async Task<bool> WaitUntilAsync(
        NGame host,
        Func<bool> predicate,
        TimeSpan timeout,
        CancellationToken token)
    {
        long deadline = System.Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        while (System.Environment.TickCount64 < deadline)
        {
            token.ThrowIfCancellationRequested();
            if (predicate())
                return true;
            await host.ToSignal(host.GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        return predicate();
    }

    public static IEnumerable<T> Descendants<T>(Node root) where T : Node
    {
        foreach (Node child in root.GetChildren())
        {
            if (child is T match)
                yield return match;
            foreach (T descendant in Descendants<T>(child))
                yield return descendant;
        }
    }

    public static bool ClickCard(NCardGridSelectionScreen screen, CardModel card)
    {
        if (!screen._cards.Contains(card))
            return false;
        MethodInfo? onCardClicked = screen.GetType().GetMethod(
            "OnCardClicked",
            BindingFlags.Instance | BindingFlags.NonPublic);
        if (onCardClicked == null)
            return false;
        onCardClicked.Invoke(screen, [card]);
        return true;
    }

    public static bool ClickRewardCard(NCardRewardSelectionScreen screen, CardModel card)
    {
        NCardHolder holder;
        try
        {
            holder = screen.GetCardHolder(card);
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        if (!GodotObject.IsInstanceValid(holder))
            return false;
        holder.EmitSignal(NCardHolder.SignalName.Pressed, holder);
        return true;
    }

    public static string CharacterId(RunState run)
    {
        string entry = LocalContext.GetMe(run)?.Character.Id.Entry ?? string.Empty;
        int separator = entry.LastIndexOf('.');
        if (separator >= 0 && separator + 1 < entry.Length)
            entry = entry[(separator + 1)..];
        return entry.ToUpperInvariant();
    }

    public static string CardId(CardModel card) => card.Id.Entry.ToUpperInvariant();

    public static string RelicId(RelicModel relic) => relic.Id.Entry.ToUpperInvariant();
}
