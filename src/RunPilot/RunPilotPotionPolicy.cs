using CombatSolver.HotKernel;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;

namespace CombatSolver.RunPilot;

internal static class RunPilotPotionPolicy
{
    public const string DelicateFrondId = "DELICATE_FROND";

    public static PotionStrategySnapshot? CaptureRenewable(CombatState state)
    {
        if (!RunPilotSettingsStore.Current.MasterEnabled)
            return null;
        Player? player = LocalContext.GetMe(state);
        if (player == null
            || !player.Relics.Any(relic => string.Equals(relic.Id.Entry, DelicateFrondId, StringComparison.OrdinalIgnoreCase)))
            return null;

        PotionHpThresholds thresholds = SolverSettings.ResolvePotionThresholds(SolverSettings.Current);
        bool hasUsablePotion = false;
        for (int slot = 0; slot < player.PotionSlots.Count; slot++)
        {
            PotionModel? potion = player.PotionSlots[slot];
            if (potion == null)
                continue;
            HotCustomPotionId catalogId = HotPotionCatalog.FindByEntry(potion.Id.Entry);
            if (catalogId == HotCustomPotionId.None || !HotPotionCatalog.Get(catalogId).IsCombatUsable)
                continue;
            hasUsablePotion = true;
            thresholds = thresholds.WithOverride(potion.Id.Entry, 0);
        }

        if (!hasUsablePotion)
            return null;
        return new PotionStrategySnapshot(SolverPotionPolicy.Smart, [])
        {
            Thresholds = thresholds,
        };
    }
}
