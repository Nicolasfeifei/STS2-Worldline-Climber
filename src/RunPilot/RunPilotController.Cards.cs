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
    private Task<int?>? _rewardRequest;
    private int _rewardAttempts;

    private void HandleCardRewardScreen(NCardRewardSelectionScreen screen)
    {
        SetStatus("card", "卡牌奖励");
        RunState? run = RunPilotGame.Run;
        if (run == null)
            return;
        if (screen._completionSource?.Task is not { IsCompleted: false } request)
            return;
        if (!ReferenceEquals(request, _rewardRequest))
        {
            _rewardRequest = request;
            _rewardAttempts = 0;
        }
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
        _rewardAttempts++;
        if (decision.SelectedId == CardPolicy.SkipId || (canSkip && _rewardAttempts >= 3))
        {
            acted = RunPilotNativeActions.SkipCardReward(screen);
        }
        else
        {
            CardModel? card = RunPilotAdapter.FindCard(cards, decision.SelectedId);
            acted = card != null && RunPilotGame.ClickRewardCard(screen, card);
            if (!request.IsCompleted && _rewardAttempts >= 2 && !canSkip)
            {
                foreach (var alternative in cards.Where(c => c != card))
                    if (RunPilotGame.ClickRewardCard(screen, alternative) && request.IsCompleted)
                        break;
            }
        }
        if (!request.IsCompletedSuccessfully)
        {
            Entry.Logger.Info($"[RunPilot] CARD_RETRY attempt={_rewardAttempts} signal={acted} skip={canSkip}");
            SetStatus("waiting", "等待卡牌奖励按钮就绪");
            return;
        }
        Entry.Logger.Info($"[RunPilot] CARD_REWARD {decision.Summary}");
        Entry.Logger.Info($"[RunPilot] CARD_REWARD_ACTION index={request.Result} attempts={_rewardAttempts}");
        _rewardRequest = null;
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
        var summary = RunPilotAdapter.CaptureRun(run);
        string effect = screen._enchantment.Id.Entry;
        var ranked = remaining.Select(c => (card: c, score: EnchantmentPolicy.Score(summary,
            effect, screen._enchantmentAmount, RunPilotAdapter.EnchantTarget(c))))
            .OrderByDescending(x => x.score).ToArray();
        CardModel? card = ranked.FirstOrDefault().card;
        if (screen._selectedCards.Count >= screen._prefs.MinSelect &&
            (card == null || ranked[0].score <= 0) && RunPilotGame.CanClick(screen._confirmButton))
        {
            if (TryMarkAction("enchant-finish"))
                RunPilotGame.Click(screen._confirmButton);
            return;
        }
        if (card == null)
        {
            SetStatus("manual", "没有可附魔卡牌");
            return;
        }
        string id = RunPilotAdapter.ToCard(card).SelectionId;
        if (TryMarkAction($"enchant-pick:{effect}:{id}"))
        {
            Entry.Logger.Info($"[RunPilot] ENCHANT {effect} " +
                string.Join(", ", ranked.Select(x => $"{x.card.Id.Entry}={x.score:0.#}")));
            if (!RunPilotGame.ClickCard(screen, card))
                SetStatus("waiting", "等待附魔卡牌按钮");
        }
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
        if (screen._cardResults != null && screen._selectedCards.Count >= screen._prefs.MinSelect &&
            RunPilotGame.CanClick(screen._confirmButton))
        {
            var summary = RunPilotAdapter.CaptureRun(run);
            summary = summary with { Deck = summary.Deck.Concat(screen._selectedCards.Select(RunPilotAdapter.ToCard)).ToArray() };
            var choice = CardPolicy.ChooseCardReward(summary, remaining.Select(RunPilotAdapter.ToCard).ToArray(), Codex);
            if (choice.SelectedId == CardPolicy.SkipId)
            {
                if (TryMarkAction("simple-card-stop"))
                    RunPilotGame.Click(screen._confirmButton);
                return;
            }
            var next = RunPilotAdapter.FindCard(remaining, choice.SelectedId);
            if (next != null && TryMarkAction($"simple-card:{choice.SelectedId}"))
                RunPilotGame.ClickCard(screen, next);
            return;
        }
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
        if (screen._completionSource.Task.IsCompleted)
            return;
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

    private void HandleBundleScreen(RunState run, NChooseABundleSelectionScreen screen)
    {
        if (screen._completionSource.Task.IsCompleted)
            return;
        if (screen._bundlePreviewContainer.Visible)
        {
            if (TryMarkAction("bundle-confirm"))
                RunPilotGame.Click(screen._previewConfirmButton);
            return;
        }
        var summary = RunPilotAdapter.CaptureRun(run);
        var best = screen._bundleRow.GetChildren().OfType<MegaCrit.Sts2.Core.Nodes.Cards.NCardBundle>()
            .Select(b => (bundle: b, score: b.Bundle.Sum(c =>
                CardPolicy.ScoreCard(summary, RunPilotAdapter.ToCard(c), Codex).Score - CardPolicy.SkipValue(summary))))
            .OrderByDescending(item => item.score).FirstOrDefault();
        if (best.bundle == null || !TryMarkAction("bundle-select"))
            return;
        if (screen._canSkip && best.score <= 0)
            RunPilotGame.Click(screen._skipButton);
        else
            screen.OnBundleClicked(best.bundle);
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
