namespace CombatSolver.RunPilot.Policy;

internal sealed record EnchantCandidate(CardState Card, int Damage, int Hits, int Block,
    bool Area, bool NeedsTarget, bool Conditional, int HpCost, int Energy);

internal static class EnchantmentPolicy
{
    // Compare the added effect. A strong conditional card can be a poor automatic opener.
    public static double Score(RunStateSummary run, string effect, int amount, EnchantCandidate x)
    {
        var c = x.Card;
        bool Has(string tag) => PolicyText.HasKeyword(c.Keywords, tag);
        bool once = Has("EXHAUST") || c.Type == CardType.Power;
        bool draw = CardPolicy.DrawsCards(c);
        double cost = Math.Clamp(c.Cost, 0, 4);
        double hits = Math.Max(1, x.Hits) * (x.Area ? 1.65 : 1);
        double damage = hits * x.Damage;
        double casts = once ? 1 : (3 - cost * .45) + (draw ? .4 : 0);
        double utility = (draw ? 10 : 0) + 9 * x.Energy + (c.Type == CardType.Power ? 19 : 0)
            + (c.Upgraded ? 4 : 0) + (c.Rarity == CardRarity.Rare ? 5 : 0);
        double impact = damage + x.Block * .85 + utility + cost * 4 - x.HpCost * (run.HpRatio < .5 ? 3 : 1);
        double opening = impact + cost * 6 - (x.NeedsTarget ? 12 : 0) - (x.Conditional ? 34 : 0)
            - (c.Cost < 0 ? 40 : 0) - (Has("INNATE") ? 8 : 0);
        double score = effect switch
        {
            "GLAM" or "SPIRAL" => impact + (once ? 5 : 0) - (x.Conditional ? 6 : 0),
            "IMBUED" => opening,
            "ROYALLY_APPROVED" => opening + (x.Conditional ? 25 : 0) - (Has("RETAIN") ? 8 : 0),
            "PERFECT_FIT" => once ? -25 : utility + impact * .5,
            "STEADY" => (Has("RETAIN") ? -40 : 0) + (x.Conditional ? 16 : 0) + cost * 6 + impact * .3,
            "SLITHER" => (cost - 1.5) * 15 * casts,
            "SLUMBERING_ESSENCE" => cost * 9 + (Has("RETAIN") ? 12 : 0),
            "TEZCATARAS_EMBER" => cost * casts * 10 + hits * amount,
            "SHARP" => hits * amount * casts * 3,
            "VIGOROUS" => hits * amount * 3,
            "MOMENTUM" => hits * casts * (casts - 1) * amount * 2,
            "INSTINCT" => damage * casts,
            "CORRUPTED" => (damage * .5 - (run.HpRatio < .4 ? 7 : 3)) * casts,
            "NIMBLE" or "ADROIT" => casts * amount * 3 + (draw ? 6 : 0),
            "INKY" => casts * (x.Area ? 15 : 7),
            "SOWN" or "SWIFT" => utility * .5 + (Has("INNATE") ? 15 : 0) - cost * 5 - (x.Conditional ? 12 : 0),
            "SOULS_POWER" => impact * casts - x.HpCost * 2,
            "CLONE" => impact - run.Deck.Count(other => other.Id == c.Id) * 6,
            "GOOPY" => x.Block,
            _ => impact * .5 + casts
        };
        // Keep removable filler replaceable. Do not exclude it for restricted or forced selections.
        return score + impact * .12 - (DeckPolicy.IsBasic(c) ? 26 : 0)
            - (Has("UNPLAYABLE") || c.Type is CardType.Status or CardType.Curse ? 100 : 0);
    }
}
