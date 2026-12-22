namespace CombatSolver.RunPilot.Policy;

internal sealed record PotionTrade(int Index, string Potion, CardType Type, CardRarity Rarity);

internal static class PotionTradePolicy
{
    public static PotionTrade Choose(RunStateSummary run, IEnumerable<PotionTrade> options) =>
        options.OrderByDescending(o => Score(run, o)).ThenBy(o => o.Index).First();

    internal static double Score(RunStateSummary run, PotionTrade offer)
    {
        double keep = offer.Potion switch
        {
            "FAIRY_IN_A_BOTTLE" or "GHOST_IN_A_JAR" => 95,
            "BLOOD_POTION" or "REGEN_POTION" or "BLOCK_POTION" or "WEAK_POTION" => run.HpRatio < .5 ? 52 : 21,
            "DUPLICATOR" or "LIQUID_MEMORIES" or "ENERGY_POTION" or "POWER_POTION" => 32,
            "FIRE_POTION" or "EXPLOSIVE_AMPOULE" => run.Act == 1 ? 26 : 9,
            "POTION_SHAPED_ROCK" => 3,
            _ => offer.Rarity switch { CardRarity.Rare => 25, CardRarity.Uncommon => 17, _ => 12 }
        };
        int count = Math.Max(1, run.Deck.Count);
        double need = offer.Type switch
        {
            CardType.Attack => run.Deck.Count(c => c.Type == CardType.Attack) * 3 < count ? 14 : 0,
            CardType.Skill => run.Deck.Count(CardPolicy.Blocks) * 4 < count ? 11 : 1,
            CardType.Power => run.Deck.Count(c => c.Type == CardType.Power) * 6 < count ? 13 : -6,
            _ => 0
        };
        return need + (offer.Rarity switch { CardRarity.Rare => 30, CardRarity.Uncommon => 16, _ => 6 }) - keep;
    }
}
