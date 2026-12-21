using System.Runtime.CompilerServices;
using CombatSolver.RunPilot.Data;
using CombatSolver.RunPilot.Policy;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Runs;
using PolicyCardRarity = CombatSolver.RunPilot.Policy.CardRarity;
using PolicyCardType = CombatSolver.RunPilot.Policy.CardType;
using PolicyRelicRarity = CombatSolver.RunPilot.Policy.RelicRarity;

namespace CombatSolver.RunPilot;

internal static class RunPilotAdapter
{
    public static RunStateSummary CaptureRun(RunState run)
    {
        Player? player = LocalContext.GetMe(run);
        if (player == null)
            throw new InvalidOperationException("RunPilot could not resolve the local player.");
        return new RunStateSummary(
            RunPilotGame.CharacterId(run),
            run.CurrentActIndex + 1,
            player.Creature.CurrentHp,
            player.Creature.MaxHp,
            player.Gold,
            player.Deck.Cards.Select(ToCard).ToArray(),
            player.Relics.Select(relic => ToRelic(relic)).ToArray(),
            player.PotionSlots.Count(potion => potion != null),
            player.PotionSlots.Count);
    }

    public static CardState ToCard(CardModel card)
    {
        string id = RunPilotGame.CardId(card);
        string[] keywords = card.Keywords.Select(keyword => keyword.ToString().ToUpperInvariant())
            .Concat(card.Tags.Select(tag => tag.ToString().ToUpperInvariant()))
            .Concat(card.GainsBlock ? ["BLOCK"] : Array.Empty<string>())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return new CardState(
            id,
            card.Type switch
            {
                MegaCrit.Sts2.Core.Entities.Cards.CardType.Attack => PolicyCardType.Attack,
                MegaCrit.Sts2.Core.Entities.Cards.CardType.Skill => PolicyCardType.Skill,
                MegaCrit.Sts2.Core.Entities.Cards.CardType.Power => PolicyCardType.Power,
                MegaCrit.Sts2.Core.Entities.Cards.CardType.Status => PolicyCardType.Status,
                MegaCrit.Sts2.Core.Entities.Cards.CardType.Curse => PolicyCardType.Curse,
                _ => PolicyCardType.Unknown,
            },
            card.Rarity switch
            {
                MegaCrit.Sts2.Core.Entities.Cards.CardRarity.Basic => PolicyCardRarity.Starter,
                MegaCrit.Sts2.Core.Entities.Cards.CardRarity.Common => PolicyCardRarity.Common,
                MegaCrit.Sts2.Core.Entities.Cards.CardRarity.Uncommon => PolicyCardRarity.Uncommon,
                MegaCrit.Sts2.Core.Entities.Cards.CardRarity.Rare => PolicyCardRarity.Rare,
                MegaCrit.Sts2.Core.Entities.Cards.CardRarity.Curse => PolicyCardRarity.Curse,
                MegaCrit.Sts2.Core.Entities.Cards.CardRarity.None => PolicyCardRarity.Unknown,
                _ => PolicyCardRarity.Special,
            },
            card.EnergyCost.CostsX ? -1 : card.EnergyCost.GetWithModifiers(CostModifiers.None),
            keywords,
            card.IsUpgraded,
            $"{id}#{RuntimeHelpers.GetHashCode(card):X8}",
            card.IsRemovable,
            card.Enchantment != null,
            card.IsUpgradable);
    }

    public static EnchantCandidate EnchantTarget(CardModel card)
    {
        int Value(string key) => card.DynamicVars.TryGetValue(key, out var value) ? value.IntValue : 0;
        bool conditional = card.DynamicVars.Keys.Any(k => k.StartsWith("Per", StringComparison.Ordinal)
            || k.Contains("PerVulnerable", StringComparison.Ordinal)) ||
            card.Id.Entry is "BODY_SLAM" or "ENTRENCH" or "DOUBLE_TAP" or "CATALYST" or "LIMIT_BREAK"
                or "REFLEX" or "TACTICIAN" or "IMPATIENCE" or "EXPERTISE" or "SECOND_WIND";
        return new(ToCard(card), Value("Damage"), Value("HitCount"), Value("Block"),
            card.TargetType == TargetType.AllEnemies, card.TargetType == TargetType.AnyEnemy,
            conditional, Value("HpLoss"), Value("Energy"));
    }

    public static RelicState ToRelic(RelicModel relic, string? ancientId = null)
        => new(
            RunPilotGame.RelicId(relic),
            relic.Rarity switch
            {
                MegaCrit.Sts2.Core.Entities.Relics.RelicRarity.Starter => PolicyRelicRarity.Starter,
                MegaCrit.Sts2.Core.Entities.Relics.RelicRarity.Common => PolicyRelicRarity.Common,
                MegaCrit.Sts2.Core.Entities.Relics.RelicRarity.Uncommon => PolicyRelicRarity.Uncommon,
                MegaCrit.Sts2.Core.Entities.Relics.RelicRarity.Rare => PolicyRelicRarity.Rare,
                MegaCrit.Sts2.Core.Entities.Relics.RelicRarity.Shop => PolicyRelicRarity.Shop,
                MegaCrit.Sts2.Core.Entities.Relics.RelicRarity.Event => PolicyRelicRarity.Event,
                MegaCrit.Sts2.Core.Entities.Relics.RelicRarity.Ancient => PolicyRelicRarity.Ancient,
                _ => PolicyRelicRarity.Unknown,
            },
            [relic.Rarity.ToString().ToUpperInvariant(), relic.GetType().Name.ToUpperInvariant()],
            relic.Rarity == MegaCrit.Sts2.Core.Entities.Relics.RelicRarity.Ancient || ancientId != null,
            ancientId);

    public static RunMap CaptureMap(RunState run, NMapScreen screen)
    {
        int act = run.CurrentActIndex + 1;
        IEnumerable<MapPoint> all = run.Map.GetAllMapPoints()
            .Concat(new[]
            {
                run.Map.StartingMapPoint,
                run.Map.BossMapPoint,
                run.Map.SecondBossMapPoint,
            }.OfType<MapPoint>())
            .GroupBy(point => point.coord)
            .Select(group => group.First());
        HashSet<MapCoord> available = screen._mapPointDictionary.Values
            .Where(point => point.IsEnabled)
            .Select(point => point.Point.coord)
            .ToHashSet();
        MapNode[] nodes = all.Select(point => new MapNode(
                NodeId(act, point.coord),
                new MapCoordinate(act, point.coord.row, point.coord.col),
                point.PointType switch
                {
                    MapPointType.Monster => MapNodeKind.Combat,
                    MapPointType.Elite => MapNodeKind.Elite,
                    MapPointType.Boss => MapNodeKind.Boss,
                    MapPointType.Shop => MapNodeKind.Shop,
                    MapPointType.Treasure => MapNodeKind.Treasure,
                    MapPointType.RestSite => MapNodeKind.Campfire,
                    MapPointType.Unknown or MapPointType.Ancient => MapNodeKind.Event,
                    _ => MapNodeKind.Unknown,
                },
                point.Children.Select(child => NodeId(act, child.coord)).OrderBy(id => id, StringComparer.Ordinal).ToArray(),
                available.Contains(point.coord)))
            .ToArray();
        return new RunMap(act, nodes);
    }

    public static string NodeId(int act, MapCoord coord) => $"{act}:{coord.row}:{coord.col}";

    public static IReadOnlyList<ShopItem> ShopItems(MerchantInventory inventory)
    {
        List<ShopItem> result = [];
        foreach (MerchantCardEntry entry in inventory.CardEntries)
        {
            if (entry.CreationResult?.Card is not { } card)
                continue;
            result.Add(new ShopItem(
                RunPilotGame.CardId(card),
                ShopItemKind.Card,
                entry.Cost,
                ToCard(card),
                IsAvailable: entry.IsStocked, EntryId: entry.Id));
        }
        foreach (MerchantRelicEntry entry in inventory.RelicEntries)
        {
            if (entry.Model is not { } relic)
                continue;
            result.Add(new ShopItem(
                RunPilotGame.RelicId(relic),
                ShopItemKind.Relic,
                entry.Cost,
                Relic: ToRelic(relic),
                IsAvailable: entry.IsStocked, EntryId: entry.Id));
        }
        foreach (MerchantPotionEntry entry in inventory.PotionEntries)
        {
            if (entry.Model is not { } potion)
                continue;
            result.Add(new ShopItem(
                potion.Id.Entry.ToUpperInvariant(),
                ShopItemKind.Potion,
                entry.Cost,
                Keywords: [potion.Usage.ToString().ToUpperInvariant(), potion.Rarity.ToString().ToUpperInvariant()],
                IsAvailable: entry.IsStocked, EntryId: entry.Id));
        }
        if (inventory.CardRemovalEntry is { } removal)
        {
            result.Add(new ShopItem(
                "CARD_REMOVAL",
                ShopItemKind.CardRemoval,
                removal.Cost,
                IsAvailable: removal.IsStocked, EntryId: removal.Id));
        }
        return result;
    }

    public static MerchantEntry? FindShopEntry(MerchantInventory inventory, string selectedId, uint? entryId)
    {
        foreach (MerchantEntry entry in inventory.AllEntries)
        {
            if (entry.Id != entryId || !entry.IsStocked || !entry.EnoughGold)
                continue;
            string? id = entry switch
            {
                MerchantCardEntry card when card.CreationResult?.Card is { } model => RunPilotGame.CardId(model),
                MerchantRelicEntry relic when relic.Model is { } model => RunPilotGame.RelicId(model),
                MerchantPotionEntry potion when potion.Model is { } model => model.Id.Entry.ToUpperInvariant(),
                MerchantCardRemovalEntry => "CARD_REMOVAL",
                _ => null,
            };
            if (string.Equals(id, selectedId, StringComparison.OrdinalIgnoreCase) && entry.IsStocked)
                return entry;
        }
        return null;
    }

    public static CardModel? FindCard(IEnumerable<CardModel> cards, string? selectionId)
        => selectionId == null
            ? null
            : cards.FirstOrDefault(card => string.Equals(ToCard(card).SelectionId, selectionId, StringComparison.Ordinal));
}
