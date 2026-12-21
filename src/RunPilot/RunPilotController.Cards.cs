using CombatSolver.RunPilot.Policy;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Runs;

namespace CombatSolver.RunPilot;

internal sealed partial class RunPilotController
{
    private void HandleCardRewardScreen(NCardRewardSelectionScreen screen)
    {
        SetStatus("card", "卡牌奖励");
        RunState? run = RunPilotGame.Run;
        if (run == null)
            return;
        CardModel[] cards = screen._options.Select(option => option.Card).ToArray();
        bool canSkip = screen._extraOptions.Any(option =>
            string.Equals(option.OptionId, "SKIP", StringComparison.OrdinalIgnoreCase));
        DecisionResult decision = CardPolicy.ChooseCardReward(
            RunPilotAdapter.CaptureRun(run), cards.Select(RunPilotAdapter.ToCard).ToArray(), Codex, canSkip);
        if (decision.SelectedId == null)
        {
            SetStatus("manual", decision.Summary);
            return;
        }
        if (!TryMarkAction($"card-reward:{decision.SelectedId}", 1100))
            return;
        bool acted;
        if (decision.SelectedId == CardPolicy.SkipId)
        {
            acted = RunPilotNativeActions.SkipCardReward(screen);
        }
        else
        {
            CardModel? card = RunPilotAdapter.FindCard(cards, decision.SelectedId);
            acted = card != null && RunPilotGame.ClickRewardCard(screen, card);
        }
        if (!acted)
        {
            SetStatus("waiting", "等待卡牌奖励按钮就绪");
            return;
        }
        Entry.Logger.Info($"[RunPilot] CARD_REWARD {decision.Summary}");
        Entry.Logger.Info($"[RunPilot] CARD_REWARD_ACTION selected={decision.SelectedId} clicked=true");
    }

    private void HandleUpgradeScreen(NDeckUpgradeSelectScreen screen)
    {
        SetStatus("card", "升级卡牌");
        if (screen._upgradeSinglePreviewContainer.Visible)
        {
            if (TryMarkAction("upgrade-confirm-single"))
                RunPilotGame.Click(screen._singlePreviewConfirmButton);
            return;
        }
        if (screen._upgradeMultiPreviewContainer.Visible)
        {
            if (TryMarkAction("upgrade-confirm-multi"))
                RunPilotGame.Click(screen._multiPreviewConfirmButton);
            return;
        }
        if (screen._selectedCards.Count >= screen._prefs.MaxSelect)
        {
            SetStatus("waiting", "等待升级预览");
            return;
        }
        RunState? run = RunPilotGame.Run;
        if (run == null)
            return;
        CardModel[] remaining = screen._cards.Where(card => !screen._selectedCards.Contains(card)).ToArray();
        DecisionResult decision = DeckPolicy.ChooseUpgrade(
            RunPilotAdapter.CaptureRun(run), remaining.Select(RunPilotAdapter.ToCard).ToArray(), Codex);
        CardModel? card = RunPilotAdapter.FindCard(remaining, decision.SelectedId);
        if (card == null)
        {
            if (screen._prefs.Cancelable && TryMarkAction("upgrade-close"))
                RunPilotGame.Click(screen._closeButton);
            else
                SetStatus("manual", "没有可升级卡牌");
            return;
        }
        if (TryMarkAction($"upgrade-pick:{decision.SelectedId}"))
        {
            Entry.Logger.Info($"[RunPilot] UPGRADE {decision.Summary}");
            if (!RunPilotGame.ClickCard(screen, card))
                SetStatus("waiting", "等待升级卡牌按钮");
        }
    }

    private void HandleDeckCardScreen(NDeckCardSelectScreen screen)
    {
        SetStatus("card", "牌库选择");
        if (screen._previewContainer.Visible)
        {
            if (TryMarkAction("deck-select-confirm"))
                RunPilotGame.Click(screen._previewConfirmButton);
            return;
        }
        if (screen._selectedCards.Count >= screen._prefs.MaxSelect)
        {
            SetStatus("waiting", "等待选择预览");
            return;
        }
        RunState? run = RunPilotGame.Run;
        if (run == null)
            return;
        CardModel[] remaining = screen._cards.Where(card => !screen._selectedCards.Contains(card)).ToArray();
        string prompt = screen._prefs.Prompt.LocEntryKey;
        CardModel? card;
        string reason;
        if (prompt == "TO_REMOVE")
        {
            bool temporary = screen._prefs.MaxSelect == MegaCrit.Sts2.Core.Models.Relics.PaelsTooth.cardsCount
                && RunPilotGame.Me!.Relics.Any(r => r is MegaCrit.Sts2.Core.Models.Relics.PaelsTooth)
                && NEventRoom.Instance?._event is MegaCrit.Sts2.Core.Models.Events.Pael;
            var summary = RunPilotAdapter.CaptureRun(run);
            var selected = screen._selectedCards.Select(c => RunPilotAdapter.ToCard(c).SelectionId).ToHashSet();
            summary = summary with { Deck = summary.Deck.Where(c => !selected.Contains(c.SelectionId)).ToArray() };
            var ranked = remaining.Where(c => c.IsRemovable)
                .Select(c => (card: c, value: DeckPolicy.ScoreRemoval(summary, RunPilotAdapter.ToCard(c), temporary)))
                .OrderByDescending(item => item.value.Score)
                .ToArray();
            var best = ranked.FirstOrDefault();
            if (screen._selectedCards.Count >= screen._prefs.MinSelect &&
                (best.card == null || best.value.Score <= 0 || !DeckPolicy.IsExpendable(RunPilotAdapter.ToCard(best.card))))
            {
                if (RunPilotGame.CanClick(screen._confirmButton) && TryMarkAction("deck-select-finish"))
                    RunPilotGame.Click(screen._confirmButton);
                return;
            }
            card = best.card;
            reason = $"{(temporary ? "PAELS_TOOTH" : prompt)} {best.value?.Id} {best.value?.Reason}";
        }
        else
            card = ChooseForPrompt(run, remaining, prompt, out reason);
        if (card == null)
        {
            if (screen._prefs.Cancelable && screen._selectedCards.Count < screen._prefs.MinSelect
                && TryMarkAction("deck-select-close"))
                RunPilotGame.Click(screen._closeButton);
            else
                SetStatus("manual", $"未知牌库选择用途 {screen._prefs.Prompt.LocEntryKey}");
            return;
        }
        if (TryMarkAction($"deck-select:{screen._prefs.Prompt.LocEntryKey}:{RunPilotAdapter.ToCard(card).SelectionId}"))
        {
            Entry.Logger.Info($"[RunPilot] DECK_SELECT {reason}");
            if (!RunPilotGame.ClickCard(screen, card))
                SetStatus("waiting", "等待牌库选择按钮");
        }
    }

    private void HandleTransformScreen(NDeckTransformSelectScreen screen)
    {
        SetStatus("card", "变换卡牌");
        if (screen._previewContainer.Visible)
        {
            if (TryMarkAction("transform-confirm"))
                RunPilotGame.Click(screen._previewConfirmButton);
            return;
        }
        if (screen._selectedCards.Count >= screen._prefs.MaxSelect)
        {
            if (RunPilotGame.CanClick(screen._confirmButton) && TryMarkAction("transform-preview"))
                RunPilotGame.Click(screen._confirmButton);
            return;
        }
        RunState? run = RunPilotGame.Run;
        if (run == null)
            return;
        CardModel[] remaining = screen._cards.Where(card => !screen._selectedCards.Contains(card)).ToArray();
        CardModel? card = ChooseByRemovalValue(run, remaining);
        if (card == null)
        {
            SetStatus("manual", "没有可变换卡牌");
            return;
        }
        string id = RunPilotAdapter.ToCard(card).SelectionId;
        if (TryMarkAction($"transform-pick:{id}") && !RunPilotGame.ClickCard(screen, card))
            SetStatus("waiting", "等待变换卡牌按钮");
    }

    private void HandleEnchantScreen(NDeckEnchantSelectScreen screen)
    {
        SetStatus("card", "附魔卡牌");
        if (screen._enchantSinglePreviewContainer.Visible)
        {
            if (TryMarkAction("enchant-confirm-single"))
                RunPilotGame.Click(screen._singlePreviewConfirmButton);
            return;
        }
        if (screen._enchantMultiPreviewContainer.Visible)
        {
            if (TryMarkAction("enchant-confirm-multi"))
                RunPilotGame.Click(screen._multiPreviewConfirmButton);
            return;
        }
        if (screen._selectedCards.Count >= screen._prefs.MaxSelect)
        {
            if (RunPilotGame.CanClick(screen._confirmButton) && TryMarkAction("enchant-preview"))
                RunPilotGame.Click(screen._confirmButton);
            return;
        }
        RunState? run = RunPilotGame.Run;
        if (run == null)
            return;
        CardModel[] remaining = screen._cards.Where(card => !screen._selectedCards.Contains(card)).ToArray();
        CardModel? card = ChooseByPlayValue(run, remaining);
        if (card == null)
        {
            SetStatus("manual", "没有可附魔卡牌");
            return;
        }
        string id = RunPilotAdapter.ToCard(card).SelectionId;
        if (TryMarkAction($"enchant-pick:{id}") && !RunPilotGame.ClickCard(screen, card))
            SetStatus("waiting", "等待附魔卡牌按钮");
    }

    private void HandleSimpleCardScreen(NSimpleCardSelectScreen screen)
    {
        SetStatus("card", "生成卡牌选择");
        if (screen._selectedCards.Count >= screen._prefs.MaxSelect)
        {
            if (TryMarkAction("simple-card-confirm"))
                RunPilotGame.Click(screen._confirmButton);
            return;
        }
        RunState? run = RunPilotGame.Run;
        if (run == null)
            return;
        CardModel[] remaining = screen._cards.Where(card => !screen._selectedCards.Contains(card)).ToArray();
        CardModel? card = ChooseForPrompt(run, remaining, screen._prefs.Prompt.LocEntryKey, out string reason, allowGenericPlayValue: true);
        if (card == null)
        {
            SetStatus("manual", $"未知生成卡牌用途 {screen._prefs.Prompt.LocEntryKey}");
            return;
        }
        string id = RunPilotAdapter.ToCard(card).SelectionId;
        if (TryMarkAction($"simple-card:{id}"))
        {
            Entry.Logger.Info($"[RunPilot] SIMPLE_CARD {reason}");
            if (!RunPilotGame.ClickCard(screen, card))
                SetStatus("waiting", "等待生成卡牌按钮");
        }
    }

    private void HandleChooseCardScreen(NChooseACardSelectionScreen screen)
    {
        SetStatus("card", "选择生成卡牌");
        RunState? run = RunPilotGame.Run;
        if (run == null)
            return;
        DecisionResult decision = CardPolicy.ChooseCardReward(
            RunPilotAdapter.CaptureRun(run), screen._cards.Select(RunPilotAdapter.ToCard).ToArray(), Codex, screen._canSkip);
        if (decision.SelectedId == null)
        {
            SetStatus("manual", decision.Summary);
            return;
        }
        if (!TryMarkAction($"choose-card:{decision.SelectedId}"))
            return;
        if (decision.SelectedId == CardPolicy.SkipId)
        {
            if (!RunPilotGame.Click(screen._skipButton))
                SetStatus("waiting", "等待跳过按钮");
            return;
        }
        CardModel? card = RunPilotAdapter.FindCard(screen._cards, decision.SelectedId);
        NCardHolder? holder = card == null
            ? null
            : screen._cardRow.GetChildren().OfType<NCardHolder>().FirstOrDefault(item => item.CardModel == card);
        if (holder == null)
        {
            SetStatus("waiting", "等待生成卡牌按钮");
            return;
        }
        holder.EmitSignal(NCardHolder.SignalName.Pressed, holder);
    }

    private CardModel? ChooseForPrompt(
        RunState run,
        IReadOnlyList<CardModel> candidates,
        string prompt,
        out string reason,
        bool allowGenericPlayValue = false)
    {
        reason = prompt;
        switch (prompt.ToUpperInvariant())
        {
            case "TO_REMOVE":
            case "TO_TRANSFORM":
            case "TO_EXHAUST":
            case "TO_DISCARD":
                return ChooseByRemovalValue(run, candidates);
            case "TO_UPGRADE":
            {
                RunStateSummary summary = RunPilotAdapter.CaptureRun(run);
                return candidates.Select(card => (card, state: RunPilotAdapter.ToCard(card)))
                    .OrderByDescending(pair => DeckPolicy.ScoreUpgrade(summary, pair.state, Codex).Score)
                    .ThenBy(pair => pair.state.SelectionId, StringComparer.Ordinal)
                    .Select(pair => pair.card)
                    .FirstOrDefault();
            }
            case "TO_ENCHANT":
            case "TO_CLONE":
            case "TO_DUPLICATE":
                return ChooseByPlayValue(run, candidates);
            default:
                return allowGenericPlayValue ? ChooseByPlayValue(run, candidates) : null;
        }
    }

    private CardModel? ChooseByRemovalValue(RunState run, IReadOnlyList<CardModel> candidates)
    {
        RunStateSummary summary = RunPilotAdapter.CaptureRun(run);
        return candidates.Select(card => (card, state: RunPilotAdapter.ToCard(card)))
            .OrderByDescending(pair => DeckPolicy.ScoreRemoval(summary, pair.state).Score)
            .ThenBy(pair => pair.state.SelectionId, StringComparer.Ordinal)
            .Select(pair => pair.card)
            .FirstOrDefault();
    }

    private CardModel? ChooseByPlayValue(RunState run, IReadOnlyList<CardModel> candidates)
    {
        RunStateSummary summary = RunPilotAdapter.CaptureRun(run);
        return candidates.Select(card => (card, state: RunPilotAdapter.ToCard(card)))
            .OrderByDescending(pair => CardPolicy.ScoreCard(summary, pair.state, Codex).Score)
            .ThenBy(pair => pair.state.SelectionId, StringComparer.Ordinal)
            .Select(pair => pair.card)
            .FirstOrDefault();
    }
}
