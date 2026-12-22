using System.Text.Json;
using NeuralBridge;
using CombatSolver.RunPilot.Data;
using CombatSolver.RunPilot.Policy;
using EventOption = CombatSolver.RunPilot.Policy.EventOption;

if (args.Contains("--sync", StringComparer.OrdinalIgnoreCase))
{
    string directory = Path.Combine(Path.GetTempPath(), "runpilot-sync-" + Guid.NewGuid().ToString("N"));
    try
    {
        using var store = new CodexDataStore(directory);
        CodexSyncResult result = await store.SyncAsync("IRONCLAD");
        if (!result.Success)
            throw new InvalidOperationException(result.Error);
        CodexCharacterCache cache = result.Snapshot.ForCharacter("ironclad")
            ?? throw new InvalidOperationException("Missing character cache");
        Console.WriteLine($"[PASS] Codex live sync: cards={cache.Cards.Rows.Count}, relics={cache.Relics.Rows.Count}, " +
                          $"upgrades={cache.Upgrades.Rows.Count}, shops={result.Snapshot.Global?.Shops.Rows.Count}, " +
                          $"events={result.Snapshot.Global?.Events.Rows.Count}, campfires={result.Snapshot.Global?.Campfires.Rows.Count}, " +
                          $"event_definitions={result.Snapshot.Global?.EventDefinitions.Count}, " +
                          $"card_definitions={result.Snapshot.Global?.CardDefinitions.Count}");
        return 0;
    }
    finally
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, true);
    }
}

var tests = new (string Name, Func<Task> Run)[]
{
    ("低战损路线优先", () => Sync(TestLowDamageRoute)),
    ("低血自动进首领和双首领", () => Sync(TestBossTravel)),
    ("建筑师逐句及最终结算", () => Sync(TestArchitect)),
    ("桥上按实际目标换牌", () => Sync(TestBridge)),
    ("佩尔之牙与分批删牌", () => Sync(TestPael)),
    ("不可移除与核心牌保护", () => Sync(TestRemoval)),
    ("前期伤害与后期过牌", () => Sync(TestDrawAndDamage)),
    ("致命精英回避", () => Sync(TestFatalEliteAvoidance)),
    ("低血篝火路线价值", () => Sync(TestCampfireRoute)),
    ("路线上限与确定性", () => Sync(TestRouteCapAndDeterminism)),
    ("社区样本量收缩", () => Sync(TestShrinkage)),
    ("卡组需求影响选牌", () => Sync(TestDeckNeeds)),
    ("核心能力牌优先于打击升级", () => Sync(TestUpgradePowerBeforeStrike)),
    ("普通有效牌优先于打击升级", () => Sync(TestUpgradeCommonBeforeStrike)),
    ("升级减费差值进入敲位", () => Sync(TestUpgradeCostReduction)),
    ("升级 Elo 主导同档牌排序", () => Sync(TestUpgradeElo)),
    ("只有打击防御时优先防御", () => Sync(TestStarterUpgradeFallback)),
    ("诅咒奖励可跳过", () => Sync(TestSkipCurse)),
    ("低价值高费牌可跳过", () => Sync(TestSkipLowValue)),
    ("未知事件暂停", () => Sync(TestUnknownEvent)),
    ("已知事件统计选择", () => Sync(TestKnownEvent)),
    ("事件效果资料离线兜底", () => Sync(TestEventDefinitionFallback)),
    ("事件效果结合当前生命", () => Sync(TestEventDefinitionHpAware)),
    ("篝火休息与锻造", () => Sync(TestCampfireChoices)),
    ("只有兜底牌时不锻造打击", () => Sync(TestCampfireAvoidsStarterSmith)),
    ("商店金币不足", () => Sync(TestShopGold)),
    ("同一奖励可跳过或强制选择", () => Sync(TestRewardModes)),
    ("商店按基准价购买遗物", () => Sync(TestShopRelicPrices)),
    ("商店组合预算与货架身份", () => Sync(TestShopBasket)),
    ("拒绝无协同遗物与连续买牌", () => Sync(TestShopPass)),
    ("药水换位保留保命药", () => Sync(TestTrade)),
    ("药水按奖励类型与稀有度选择", () => Sync(TestTradePreview)),
    ("附魔首回合及重放", () => Sync(TestEnchantOpening)),
    ("附魔区分伤害倍率与段数", () => Sync(TestEnchantHits)),
    ("附魔区分减费与过牌", () => Sync(TestEnchantCost)),
    ("商店诅咒删牌可执行", () => Sync(TestShopRemoval)),
    ("商店遗物优先于普通删牌", () => Sync(TestShopRelicPriority)),
    ("嫩草持有者不购买药水", () => Sync(TestDelicateFrondShop)),
    ("神经桥接强制战斗分流", () => Sync(TestNeuralCombatArbitration)),
    ("神经桥接域独立开关", () => Sync(TestNeuralDomainSwitches)),
    ("神经桥接规范化角色 ID", () => Sync(TestNeuralCharacterId)),
    ("Codex 缓存往返", TestCacheRoundTrip),
    ("Codex 坏缓存恢复", TestCorruptCache),
};

int failures = 0;
foreach (var (name, run) in tests)
{
    try
    {
        await run();
        Console.WriteLine($"[PASS] {name}");
    }
    catch (Exception ex)
    {
        failures++;
        Console.WriteLine($"[FAIL] {name}: {ex.Message}");
    }
}
Console.WriteLine($"{tests.Length - failures}/{tests.Length} tests passed");
return failures == 0 ? 0 : 1;

static Task Sync(Action action)
{
    action();
    return Task.CompletedTask;
}

static void True(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static void Equal<T>(T expected, T actual, string message)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new InvalidOperationException($"{message}: expected={expected}, actual={actual}");
}

static CardState Card(string id, CardType type = CardType.Attack, bool upgraded = false)
    => new(id, type, type == CardType.Power ? CardRarity.Rare : CardRarity.Common, 1, [], upgraded);

static CardState Starter(string id, CardType type)
    => new(id, type, CardRarity.Starter, 1, []);

static JsonElement J(string json) => JsonDocument.Parse(json).RootElement.Clone();

static RunStateSummary Run(int hp = 80, int gold = 200, IReadOnlyList<CardState>? deck = null)
    => new("IRONCLAD", 1, hp, 100, gold, deck ?? [Card("STRIKE"), Card("DEFEND", CardType.Skill)], []);

static MapNode N(string id, int row, int column, MapNodeKind kind, bool available = false, params string[] next)
    => new(id, new MapCoordinate(1, row, column), kind, next, available);

static void TestBossTravel()
{
    foreach (var boss in new[] { "BOSS", "SECOND" })
    {
        var map = new RunMap(3, [
            N("BOSS", 15, 0, MapNodeKind.Boss, boss == "BOSS", "SECOND"),
            N("SECOND", 16, 0, MapNodeKind.Boss, boss == "SECOND")]);
        var run = Run(hp: 4) with { Act = 3 };
        var decision = RoutePlanner.ChooseRoute(run, map);
        Equal(boss, decision.SelectedId, "粗估不能阻止进入唯一首领");
        True(decision.Route!.HasFatalRisk, "保留风险标记");
        Equal(DecisionStatus.RequiresHuman, RoutePlanner.ChooseRoute(run, map,
            new Dictionary<string, double> { [boss] = 4 }).Status, "外部致命预报仍受保护");
    }
}

static void TestArchitect()
{
    foreach (string key in new[] { "THE_ARCHITECT.dialogue.0", "THE_ARCHITECT.dialogue.1", "PROCEED" })
        Equal(key, EventPolicy.ChooseEvent(Run(), "THE_ARCHITECT", [new(key)]).SelectedId, "建筑师应推进");
    Equal(DecisionStatus.NoAction, EventPolicy.ChooseEvent(Run(), "THE_ARCHITECT", []).Status, "动画中无按钮");
    Equal(DecisionStatus.RequiresHuman, EventPolicy.ChooseEvent(Run(), "OTHER", [new("PROCEED")]).Status, "不能扩大白名单");
}

static void TestBridge()
{
    var strike = Starter("STRIKE_IRONCLAD", CardType.Attack) with { Upgraded = true };
    var core = Card("CORE") with { Rarity = CardRarity.Rare };
    var run = Run(deck: [strike, core]);
    string? Decide(CardState? target, int hp = 80, int cost = 3) =>
        EventPolicy.ChooseEvent(run with { CurrentHp = hp }, "SLIPPERY_BRIDGE",
            [new("HOLD_ON_0", EstimatedHpLoss: cost), new("OVERCOME", RemovalTarget: target)]).SelectedId;
    Equal("HOLD_ON_0", Decide(core), "有基础牌时保护核心牌");
    Equal("OVERCOME", Decide(strike), "打击直接摔");
    Equal("OVERCOME", Decide(core, hp: 26), "不越过血线");
    Equal("OVERCOME", Decide(core, cost: 7), "不无限换牌");
    Equal(null, Decide(null), "目标未知不得猜测");
    Equal("OVERCOME", EventPolicy.ChooseEvent(run, "SLIPPERY_BRIDGE",
        [new("OVERCOME", RemovalTarget: core)]).SelectedId, "致死选项已经过滤");
}

static void TestPael()
{
    var strike = Starter("STRIKE_IRONCLAD", CardType.Attack);
    var defend = Starter("DEFEND_IRONCLAD", CardType.Skill);
    var bash = Starter("BASH", CardType.Attack);
    var tooth = new RelicState("PAELS_TOOTH", RelicRarity.Ancient, [], true, "PAEL");
    var eye = tooth with { Id = "PAELS_EYE" };
    var run = Run(deck: [strike, strike, defend, defend, bash, Card("CORE", CardType.Power)]);
    Equal(eye.Id, RelicPolicy.ChooseRelic(run, [tooth, eye]).SelectedId, "薄牌组不暂存五张");
    var deck = new List<CardState> { strike, strike, strike, strike, strike, defend, defend, defend, defend,
        bash, Card("CORE", CardType.Power), Card("ATTACK"), Card("BLOCK", CardType.Skill) with { Keywords = ["BLOCK"] } };
    for (int i = 0; i < 5; ++i)
    {
        var next = deck.MaxBy(c => DeckPolicy.ScoreRemoval(Run(deck: deck), c, temporary: true).Score)!;
        True(DeckPolicy.IsBasic(next), "有足够基础牌时不动核心或痛击");
        deck.Remove(next);
    }
    True(deck.Count(CardPolicy.Blocks) >= 2 && deck.Count(c => c.Type == CardType.Attack) >= 2, "保留攻防");
}

static void TestRemoval()
{
    var core = Card("CORE", CardType.Power);
    var curse = Card("ASCENDERS_BANE", CardType.Curse) with { Removable = false };
    var strike = Starter("STRIKE_IRONCLAD", CardType.Attack);
    var bash = Starter("BASH", CardType.Attack);
    Equal(strike.Id, DeckPolicy.ChooseRemoval(Run(deck: [curse, core, bash, strike])).SelectedId, "跳过不可移除诅咒");
    Equal(DecisionStatus.NoAction, DeckPolicy.ChooseRemoval(Run(deck: [curse, core, bash])).Status, "商店不主动删核心");
}

static void TestDrawAndDamage()
{
    var opening = Run(deck: [.. Enumerable.Repeat(Starter("STRIKE_IRONCLAD", CardType.Attack), 5),
        .. Enumerable.Repeat(Starter("DEFEND_IRONCLAD", CardType.Skill), 4), Starter("BASH", CardType.Attack)]);
    Equal("HIT", CardPolicy.ChooseCardReward(opening, [Card("HIT")]).SelectedId, "开局打击多仍需有效伤害");
    var late = Run(deck: Enumerable.Range(0, 28).Select(i => Card($"C{i}",
        i % 2 == 0 ? CardType.Attack : CardType.Skill)).ToArray()) with { Act = 3 };
    var draw = Card("SHRUG_IT_OFF", CardType.Skill) with { Keywords = ["BLOCK"] };
    Equal(draw.Id, CardPolicy.ChooseCardReward(late, [Card("C2"), draw]).SelectedId, "厚牌组补过牌和格挡");
    Equal(CardPolicy.SkipId, CardPolicy.ChooseCardReward(late, [Card("C2")]).SelectedId, "厚牌组跳过普通重复牌");
}

static void TestLowDamageRoute()
{
    RunMap map = new(1,
    [
        N("A", 0, 0, MapNodeKind.Combat, true, "BOSS"),
        N("B", 0, 1, MapNodeKind.Combat, true, "BOSS"),
        N("BOSS", 1, 0, MapNodeKind.Boss),
    ]);
    DecisionResult decision = RoutePlanner.ChooseRoute(Run(), map, new Dictionary<string, double>
    {
        ["A"] = 25, ["B"] = 2, ["BOSS"] = 0,
    });
    Equal("B", decision.SelectedId, "应选择预报战损更低的起点");
}

static void TestFatalEliteAvoidance()
{
    RunMap map = new(1,
    [
        N("SAFE", 0, 0, MapNodeKind.Combat, true, "BOSS"),
        N("RISK", 0, 1, MapNodeKind.Elite, true, "BOSS"),
        N("BOSS", 1, 0, MapNodeKind.Boss),
    ]);
    DecisionResult decision = RoutePlanner.ChooseRoute(Run(hp: 12), map, new Dictionary<string, double>
    {
        ["SAFE"] = 2, ["RISK"] = 20, ["BOSS"] = 0,
    });
    Equal("SAFE", decision.SelectedId, "应回避导致预计死亡的精英路线");
}

static void TestCampfireRoute()
{
    RunMap map = new(1,
    [
        N("FIGHT", 0, 0, MapNodeKind.Combat, true, "BOSS"),
        N("REST", 0, 1, MapNodeKind.Campfire, true, "BOSS"),
        N("BOSS", 1, 0, MapNodeKind.Boss),
    ]);
    DecisionResult decision = RoutePlanner.ChooseRoute(Run(hp: 25), map, new Dictionary<string, double>
    {
        ["FIGHT"] = 20, ["BOSS"] = 0,
    });
    Equal("REST", decision.SelectedId, "低血时应重视篝火回复");
}

static void TestRouteCapAndDeterminism()
{
    List<MapNode> nodes = [];
    for (int start = 0; start < 5; start++)
    {
        string startId = $"S{start}-0-0";
        nodes.Add(N(startId, 0, start, MapNodeKind.Combat, true, $"S{start}-1-0", $"S{start}-1-1"));
        for (int depth = 1; depth < 8; depth++)
        {
            for (int column = 0; column < (1 << depth); column++)
            {
                string id = $"S{start}-{depth}-{column}";
                string[] next = depth == 7
                    ? []
                    : [$"S{start}-{depth + 1}-{column * 2}", $"S{start}-{depth + 1}-{column * 2 + 1}"];
                nodes.Add(N(id, depth, column, depth == 7 ? MapNodeKind.Boss : MapNodeKind.Combat, false, next));
            }
        }
    }
    RunMap map = new(1, nodes);
    var first = RoutePlanner.EnumerateRoutes(map);
    var second = RoutePlanner.EnumerateRoutes(map);
    Equal(RoutePlanner.MaxRoutes, first.Count, "路线枚举必须封顶");
    True(first.Select(x => string.Join("/", x)).SequenceEqual(second.Select(x => string.Join("/", x))),
        "同一地图的枚举顺序必须确定");
}

static void TestShrinkage()
{
    Equal(0d, CommunityStatistics.Shrink(100, 0, 0), "零样本应回到基线");
    Equal(50d, CommunityStatistics.Shrink(100, 0, 200, 200), "样本与先验相等时应收缩一半");
}

static void TestDeckNeeds()
{
    List<CardState> deck = Enumerable.Range(0, 8).Select(i => Card($"SKILL{i}", CardType.Skill)).ToList();
    RunStateSummary run = Run(deck: deck);
    DecisionResult decision = CardPolicy.ChooseCardReward(run,
        [Card("NEW_SKILL", CardType.Skill), Card("NEW_ATTACK", CardType.Attack)], allowSkip: false);
    Equal("NEW_ATTACK", decision.SelectedId, "技能过多时应补充攻击");
}

static void TestUpgradePowerBeforeStrike()
{
    CardState strike = Starter("STRIKE_IRONCLAD", CardType.Attack);
    CardState demon = new("DEMON_FORM", CardType.Power, CardRarity.Rare, 3, []);
    CodexSnapshot data = Definitions(
        new CodexCardDefinition { Id = strike.Id, Upgrade = new() { ["damage"] = J("3") } },
        new CodexCardDefinition { Id = demon.Id, Upgrade = new() { ["strengthpower"] = J("1") } });
    DecisionResult decision = DeckPolicy.ChooseUpgrade(Run(deck: [strike, demon]), [strike, demon], data);
    Equal("DEMON_FORM", decision.SelectedId, "核心成长能力牌必须优先于打击");
}

static void TestUpgradeCommonBeforeStrike()
{
    CardState strike = Starter("STRIKE_IRONCLAD", CardType.Attack);
    CardState pommel = new("POMMEL_STRIKE", CardType.Attack, CardRarity.Common, 1, []);
    CodexSnapshot data = Definitions(
        new CodexCardDefinition { Id = strike.Id, Upgrade = new() { ["damage"] = J("3") } },
        new CodexCardDefinition { Id = pommel.Id, Upgrade = new() { ["damage"] = J("2"), ["cards"] = J("1") } });
    DecisionResult decision = DeckPolicy.ChooseUpgrade(Run(deck: [strike, pommel]), [strike, pommel], data);
    Equal("POMMEL_STRIKE", decision.SelectedId, "带抽牌升级的有效普通牌应优先于打击");
}

static void TestUpgradeCostReduction()
{
    CardState barricade = new("BARRICADE", CardType.Power, CardRarity.Rare, 3, []);
    CardState attack = new("LIGHT_ATTACK", CardType.Attack, CardRarity.Common, 1, []);
    CodexSnapshot data = Definitions(
        new CodexCardDefinition { Id = barricade.Id, Cost = 3, Upgrade = new() { ["cost"] = J("2") } },
        new CodexCardDefinition { Id = attack.Id, Cost = 1, Upgrade = new() { ["damage"] = J("3") } });
    DecisionResult decision = DeckPolicy.ChooseUpgrade(Run(deck: [barricade, attack]), [barricade, attack], data);
    Equal("BARRICADE", decision.SelectedId, "核心牌减费差值应显著提高敲位");
}

static void TestUpgradeElo()
{
    CardState high = new("HIGH_ELO", CardType.Skill, CardRarity.Uncommon, 1, []);
    CardState low = new("LOW_ELO", CardType.Skill, CardRarity.Uncommon, 1, []);
    CodexCharacterCache character = new()
    {
        Character = "IRONCLAD",
        Upgrades = new CodexUpgradesResponse
        {
            Rows =
            [
                new CodexUpgradeMetric { Id = high.Id, Elo = 1800, Picks = 1000, WinRate = 50 },
                new CodexUpgradeMetric { Id = low.Id, Elo = 900, Picks = 1000, WinRate = 30 },
            ],
        },
    };
    CodexSnapshot data = new([new KeyValuePair<string, CodexCharacterCache>("IRONCLAD", character)]);
    DecisionResult decision = DeckPolicy.ChooseUpgrade(Run(deck: [high, low]), [high, low], data);
    Equal("HIGH_ELO", decision.SelectedId, "同档牌应由大样本升级 Elo 拉开顺序");
}

static void TestStarterUpgradeFallback()
{
    CardState strike = Starter("STRIKE_IRONCLAD", CardType.Attack);
    CardState defend = Starter("DEFEND_IRONCLAD", CardType.Skill);
    DecisionResult decision = DeckPolicy.ChooseUpgrade(Run(deck: [strike, defend]), [strike, defend]);
    Equal("DEFEND_IRONCLAD", decision.SelectedId, "只有初始牌时也不能先敲打击");
}

static void TestSkipCurse()
{
    DecisionResult decision = CardPolicy.ChooseCardReward(Run(),
        [new("BAD_CURSE", CardType.Curse, CardRarity.Curse, 1, [])]);
    Equal(CardPolicy.SkipId, decision.SelectedId, "只有诅咒时应跳过");
}

static void TestSkipLowValue()
{
    DecisionResult decision = CardPolicy.ChooseCardReward(Run(),
        [new CardState("DEAD_WEIGHT", CardType.Unknown, CardRarity.Common, 4, [])]);
    Equal(CardPolicy.SkipId, decision.SelectedId, "低价值高费牌应允许跳过");
}

static void TestUnknownEvent()
{
    DecisionResult decision = EventPolicy.ChooseEvent(Run(), "UNKNOWN_EVENT",
        [new EventOption("RISKY")]);
    Equal(DecisionStatus.RequiresHuman, decision.Status, "未知事件不能乱选");
}

static void TestKnownEvent()
{
    CodexSnapshot snapshot = SnapshotWithEvents(
        new CodexEventMetric { EventId = "EVENT", Option = "A", Chosen = 1000, WinRate = 30, Lift = -2, Share = 50 },
        new CodexEventMetric { EventId = "EVENT", Option = "B", Chosen = 1000, WinRate = 45, Lift = 3, Share = 50 });
    DecisionResult decision = EventPolicy.ChooseEvent(Run(), "EVENT",
        [new EventOption("A"), new EventOption("B")], snapshot);
    Equal("B", decision.SelectedId, "应选择同事件中表现更好的选项");
}

static void TestEventDefinitionFallback()
{
    CodexSnapshot snapshot = new(global: new CodexGlobalCache
    {
        EventDefinitions =
        [
            new CodexEventDefinition
            {
                Id = "EVENT",
                Options =
                [
                    new CodexEventOptionDefinition { Id = "TAKE", Description = "Gain a random Relic" },
                    new CodexEventOptionDefinition { Id = "CURSE", Description = "Gain a Curse" },
                ],
            },
        ],
    });
    DecisionResult decision = EventPolicy.ChooseEvent(Run(), "EVENT",
        [new EventOption("TAKE"), new EventOption("CURSE")], snapshot);
    Equal("TAKE", decision.SelectedId, "没有统计时应按事件效果选择遗物而不是诅咒");
}

static void TestEventDefinitionHpAware()
{
    CodexSnapshot snapshot = new(global: new CodexGlobalCache
    {
        EventDefinitions =
        [
            new CodexEventDefinition
            {
                Id = "EVENT",
                Options =
                [
                    new CodexEventOptionDefinition { Id = "HEAL", Description = "Recover 30 HP" },
                    new CodexEventOptionDefinition { Id = "GOLD", Description = "Gain 100 Gold" },
                ],
            },
        ],
    });
    DecisionResult lowHp = EventPolicy.ChooseEvent(Run(hp: 20), "EVENT",
        [new EventOption("HEAL"), new EventOption("GOLD")], snapshot);
    DecisionResult fullHp = EventPolicy.ChooseEvent(Run(hp: 100), "EVENT",
        [new EventOption("HEAL"), new EventOption("GOLD")], snapshot);
    Equal("HEAL", lowHp.SelectedId, "低血时应重视事件回血");
    Equal("GOLD", fullHp.SelectedId, "满血时不应为无效回血放弃金币");
}

static void TestCampfireChoices()
{
    DecisionResult rest = CampfirePolicy.ChooseCampfire(Run(hp: 20), ["HEAL", "SMITH"]);
    DecisionResult smith = CampfirePolicy.ChooseCampfire(Run(hp: 90), ["HEAL", "SMITH"]);
    Equal("HEAL", rest.SelectedId, "低血应休息");
    Equal("SMITH", smith.SelectedId, "高血应锻造");
}

static void TestCampfireAvoidsStarterSmith()
{
    RunStateSummary run = Run(hp: 100, deck:
    [
        Starter("STRIKE_IRONCLAD", CardType.Attack),
        Starter("DEFEND_IRONCLAD", CardType.Skill),
    ]);
    DecisionResult decision = CampfirePolicy.ChooseCampfire(run, ["HEAL", "SMITH"]);
    Equal("HEAL", decision.SelectedId, "只有打击/防御兜底升级时不应强制锻造");
}

static void TestRewardModes()
{
    var curse = Card("DOUBT", CardType.Curse);
    Equal("SKIP", CardPolicy.ChooseCardReward(Run(), [curse]).SelectedId, "跳过诅咒");
    Equal("DOUBT", CardPolicy.ChooseCardReward(Run(), [curse], allowSkip: false).SelectedId, "禁止跳过时选择");
    Equal("SKIP", CardPolicy.ChooseCardReward(Run(), []).SelectedId, "只有跳过时退出");
}

static ShopItem Relic(string id, int price, RelicRarity rarity = RelicRarity.Common) =>
    new(id, ShopItemKind.Relic, price, Relic: new(id, rarity, []));

static void TestShopRelicPrices()
{
    foreach (var (rarity, price) in new[] { (RelicRarity.Common, 175), (RelicRarity.Uncommon, 225),
        (RelicRarity.Rare, 275), (RelicRarity.Shop, 200) })
    {
        var item = Relic("RELIC", price, rarity);
        ShopItem cheap = new("CARD", ShopItemKind.Card, 39, Card("CARD"));
        Equal("RELIC", ShopPolicy.ChoosePurchase(Run(gold: price), [cheap, item]).SelectedId, "不要挤掉遗物");
        Equal(null, ShopPolicy.ChoosePurchase(Run(gold: price), [item], goldReserve: 1).SelectedId, "尊重指定储备");
    }
}

static void TestShopBasket()
{
    var a = Relic("A", 163) with { EntryId = 4 };
    var b = Relic("B", 165);
    var c = Relic("C", 275, RelicRarity.Rare);
    var result = ShopPolicy.ChoosePurchase(Run(gold: 350), [c, b, a, a with { EntryId = 2, IsAvailable = false }]);
    Equal("A", result.SelectedId, "两件遗物合计优于单件");
    Equal(4u, result.ShopEntryId, "选中有货的货架");
    Equal("C", ShopPolicy.ChoosePurchase(Run(gold: 350), [c with { Price = 240 }, a, b]).SelectedId,
        "大幅打折时再比较单件收益与留钱价值");
}

static void TestShopPass()
{
    var run = Run(gold: 300);
    Equal(null, ShopPolicy.ChoosePurchase(run, [Relic("CHEMICAL_X", 200, RelicRarity.Shop)]).SelectedId, "无X牌留钱");
    var withX = run with { Deck = [Card("X") with { Cost = -1 }] };
    Equal("CHEMICAL_X", ShopPolicy.ChoosePurchase(withX, [Relic("CHEMICAL_X", 200, RelicRarity.Shop)]).SelectedId, "有X牌可买");
    var ordinary = new ShopItem("CARD", ShopItemKind.Card, 39, Card("CARD"));
    var marginal = new ShopItem("UNCOMMON", ShopItemKind.Card, 72,
        Card("UNCOMMON", CardType.Power) with { Rarity = CardRarity.Uncommon });
    Equal(null, ShopPolicy.ChoosePurchase(Run(gold: 88), [marginal]).SelectedId, "不给普通能力牌花掉最后的预算");
    Equal(null, ShopPolicy.ChoosePurchase(run, [ordinary], cardsBought: 1).SelectedId, "普通牌不连买");
    var power = new ShopItem("POWER", ShopItemKind.Card, 45, Card("POWER", CardType.Power));
    Equal("POWER", ShopPolicy.ChoosePurchase(run, [power]).SelectedId, "高收益单卡仍可买");
}

static void TestTrade()
{
    foreach (int slot in new[] { 0, 1 })
    {
        var fairy = new PotionTrade(slot, "FAIRY_IN_A_BOTTLE", CardType.Power, CardRarity.Rare);
        var fire = new PotionTrade(1 - slot, "FIRE_POTION", CardType.Attack, CardRarity.Common);
        Equal(1 - slot, PotionTradePolicy.Choose(Run(hp: 20), [fairy, fire]).Index, "不按首个同名键选择");
    }
}

static void TestTradePreview()
{
    var a = new PotionTrade(0, "A", CardType.Attack, CardRarity.Common);
    Equal(1, PotionTradePolicy.Choose(Run(), [a, a with { Index = 1, Type = CardType.Skill }]).Index, "缺格挡优先技能");
    Equal(1, PotionTradePolicy.Choose(Run(), [a, a with { Index = 1, Rarity = CardRarity.Rare }]).Index, "同等条件优先稀有牌");
}

static EnchantCandidate Target(CardState c, int damage = 0, int hits = 1) =>
    new(c, damage, hits, 0, false, false, false, 0, 0);

static double Enchant(string effect, EnchantCandidate x) => EnchantmentPolicy.Score(Run(), effect, 3, x);

static void TestEnchantOpening()
{
    var starter = Target(Starter("STRIKE_IRONCLAD", CardType.Attack), 6);
    var core = Target(Card("ATTACK") with { Cost = 2 }, 18);
    True(Enchant("GLAM", core) > Enchant("GLAM", starter), "首次重放要看实际收益");
    var setup = Target(Card("SETUP", CardType.Skill)) with { NeedsTarget = true, Conditional = true };
    var draw = Target(Card("DRAW", CardType.Skill) with { Keywords = ["DRAW"] });
    True(Enchant("IMBUED", draw) > Enchant("IMBUED", setup), "开局避免依赖前置条件");
    True(Enchant("STEADY", setup) > Enchant("STEADY", draw), "条件牌适合保留");
}

static void TestEnchantHits()
{
    var multi = Target(Card("MULTI"), 4, 3);
    var heavy = Target(Card("HEAVY"), 24);
    True(Enchant("SHARP", multi) > Enchant("SHARP", heavy), "固定加伤优先多段");
    True(Enchant("INSTINCT", heavy) > Enchant("INSTINCT", multi), "倍率优先基础总伤害");
}

static void TestEnchantCost()
{
    var cheap = Target(Card("A") with { Cost = 0 });
    var slow = Target(Card("B") with { Cost = 3 });
    True(Enchant("SLITHER", slow) > Enchant("SLITHER", cheap), "随机费用避免零费");
    True(Enchant("SWIFT", cheap) > Enchant("SWIFT", slow), "首次过牌偏好容易打出的牌");
}

static void TestShopGold()
{
    RunStateSummary run = Run(gold: 0);
    DecisionResult decision = ShopPolicy.ChoosePurchase(run,
        [new ShopItem("EXPENSIVE", ShopItemKind.Card, 100, Card("EXPENSIVE"))], goldReserve: 0);
    Equal(DecisionStatus.NoAction, decision.Status, "金币不足不能购买");
}

static void TestShopRemoval()
{
    RunStateSummary run = Run(gold: 200, deck: [Card("STRIKE"), Card("HEAVY_CURSE", CardType.Curse)]);
    DecisionResult decision = ShopPolicy.ChoosePurchase(run,
        [new ShopItem("CARD_REMOVAL", ShopItemKind.CardRemoval, 75)], goldReserve: 0);
    Equal(DecisionStatus.Execute, decision.Status, "诅咒卡组应值得购买删牌");
    Equal("CARD_REMOVAL", decision.SelectedId, "应选择删牌货架");
}

static void TestShopRelicPriority()
{
    RunStateSummary run = Run(gold: 400);
    DecisionResult decision = ShopPolicy.ChoosePurchase(run,
        [
            new ShopItem("CARD_REMOVAL", ShopItemKind.CardRemoval, 75),
            new ShopItem("GOOD_RELIC", ShopItemKind.Relic, 150,
                Relic: new RelicState("GOOD_RELIC", RelicRarity.Rare, [])),
        ], goldReserve: 0);
    Equal("GOOD_RELIC", decision.SelectedId, "普通基础删牌不应挤掉高价值遗物");
}

static void TestDelicateFrondShop()
{
    RunStateSummary run = Run(gold: 400) with
    {
        Relics = [new RelicState("DELICATE_FROND", RelicRarity.Ancient, [])],
    };
    DecisionResult decision = ShopPolicy.ChoosePurchase(run,
        [new ShopItem("POTION", ShopItemKind.Potion, 50)], goldReserve: 0);
    Equal(DecisionStatus.NoAction, decision.Status, "嫩草每场补满药水时不应再买普通药水");
}

static void TestNeuralCombatArbitration()
{
    NeuralFilterSettings settings = NeuralSettings();
    True(!NeuralDecisionFilter.ShouldAllow("Combat", false, settings), "Combat 永远交给 CombatSolver");
    True(!NeuralDecisionFilter.ShouldAllow("CardSelect", true, settings), "战斗内选牌也交给 CombatSolver");
    True(NeuralDecisionFilter.ShouldAllow("CardSelect", false, settings), "非战斗选牌可由神经网络处理");
}

static void TestNeuralDomainSwitches()
{
    NeuralFilterSettings settings = NeuralSettings();
    True(!NeuralDecisionFilter.ShouldAllow("Map", false, settings with { AutoEnterRooms = false }), "自动进房关闭时禁止神经网络选路");
    True(!NeuralDecisionFilter.ShouldAllow("Event", false, settings with { PlayerChoosesEvents = true }), "玩家手动选事件时禁止神经网络点事件");
    True(!NeuralDecisionFilter.ShouldAllow("Shop", false, settings with { NeuralShopEnabled = false }), "商店域可独立关闭");
    True(!NeuralDecisionFilter.ShouldAllow("Rest", false, settings with { NeuralRestEnabled = false }), "篝火域可独立关闭");
    True(!NeuralDecisionFilter.ShouldAllow("Treasure", false, settings with { NeuralTreasureEnabled = false }), "宝箱域可独立关闭");
    True(!NeuralDecisionFilter.ShouldAllow("Reward", false, settings with { NeuralRewardsEnabled = false }), "卡奖域可独立关闭");
    True(!NeuralDecisionFilter.ShouldAllow("Shop", false, settings with { NeuralBridgeEnabled = false }), "神经总控关闭时禁止 Advisor 动作");
    True(!NeuralDecisionFilter.ShouldAllow("Shop", false, settings with { MasterEnabled = false }), "总开关关闭时禁止 Advisor 动作");
}

static NeuralFilterSettings NeuralSettings()
    => new(true, true, true, false, true, true, true, true, true, true, true);

static void TestNeuralCharacterId()
{
    Equal("IRONCLAD", NeuralCharacter.NormalizeId("CHARACTER.IRONCLAD"), "角色命名空间必须被移除");
    Equal("SILENT", NeuralCharacter.NormalizeId("silent"), "普通角色 ID 应转为大写");
}

static CodexSnapshot Definitions(params CodexCardDefinition[] definitions)
    => new(global: new CodexGlobalCache { CardDefinitions = definitions });

static CodexSnapshot SnapshotWithEvents(params CodexEventMetric[] rows)
    => new(global: new CodexGlobalCache { Events = new CodexEventsResponse { Rows = rows } });

static async Task TestCacheRoundTrip()
{
    string directory = Path.Combine(Path.GetTempPath(), "runpilot-tests-" + Guid.NewGuid().ToString("N"));
    try
    {
        using (var store = new CodexDataStore(directory))
        {
            CodexCharacterCache character = new()
            {
                Character = "IRONCLAD",
                Cards = new CodexCardsResponse { Rows = [new CodexCardMetric { Id = "STRIKE", Picks = 10 }] },
            };
            await store.SaveAsync(new CodexSnapshot(
                [new KeyValuePair<string, CodexCharacterCache>(character.Character, character)]));
        }
        using (var store = new CodexDataStore(directory))
        {
            CodexSnapshot loaded = await store.LoadAsync();
            Equal("STRIKE", loaded.ForCharacter("ironclad")!.Cards.Rows[0].Id, "缓存应保留角色卡牌数据");
        }
    }
    finally
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, true);
    }
}

static async Task TestCorruptCache()
{
    string directory = Path.Combine(Path.GetTempPath(), "runpilot-tests-" + Guid.NewGuid().ToString("N"));
    try
    {
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(Path.Combine(directory, "codex-cache.json"), "{broken");
        using var store = new CodexDataStore(directory);
        CodexSnapshot loaded = await store.LoadAsync();
        Equal(0, loaded.Characters.Count, "坏缓存应回退为空快照");
    }
    finally
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, true);
    }
}
