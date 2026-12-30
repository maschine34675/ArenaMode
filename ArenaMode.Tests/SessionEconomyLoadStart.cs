using System.Runtime.CompilerServices;
using ArenaMode.Server.SessionEconomy;
using SPTarkov.Common.Models.Logging;
using SPTarkov.Server.Core.Helpers.Traders;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace ArenaMode.Tests;

/// <summary>
/// One server start as the Arena shops' load steps see it: the gate, the settings, Fence's configuration, the
/// builder, the traders and the presets, each replaceable by a test. The outcome the steps report is module
/// state of the process; it is reset here and restored on disposal, so the classes that use this run in the
/// serial collection.
/// </summary>
public sealed class SessionEconomyLoadStart : IDisposable
{
    internal static readonly MongoId Owner = new("e00000000000000000000001");
    internal const string SptSizes = "11 12-13 14-15 | 16 17-18 19-20";
    internal const string Emptied = "0 0-0 0-0 | 0 0-0 0-0";

    // The state of one start.

    private readonly ArenaShopsOutcome _outcome = ArenaSessionEconomyOutcome.Shops;
    private ArenaShopsFence? _fence;

    internal SessionEconomyLoadStart()
    {
        ArenaSessionEconomyOutcome.Shops = ArenaShopsOutcome.Nothing;
        Gate = new FakeGate(() => Owner);
        Fence = Sizes();
        TraderConfig = new TraderConfig { Fence = Fence };
        Profiles[Owner] = ProfileWithLockedTraders();
        ProfileLookup = id => Profiles.GetValueOrDefault(id);
        Built = SessionEconomyShopSets.Valid(
            new ArenaShopSkip(new MongoId("f00000000000000000000002"), "second"),
            new ArenaShopSkip(new MongoId("f00000000000000000000003"), "first"),
            new ArenaShopSkip(new MongoId("f00000000000000000000001"), "first"));
        Builder = new FakeBuilder(() => Built);
        foreach (var (id, number) in ArenaShopTraders.All.Concat([Traders.REF, Traders.FENCE, Traders.LIGHTHOUSEKEEPER])
                     .Select((id, number) => (id, number)))
        {
            Table[id] = new Trader
            {
                Base = new TraderBase { LoyaltyLevels = Levels() },
                Dialogue = null!,
                QuestAssort = QuestLocks(number),
                Assort = new TraderAssort { Items = [], BarterScheme = [], LoyalLevelItems = [], NextResupply = 4711 },
            };
        }
    }

    internal IArenaPrivateSessionGate Gate { get; set; }
    internal FakeSettings Settings { get; } = new();
    internal FenceConfig Fence { get; }
    internal TraderConfig TraderConfig { get; }
    internal ArenaShopSet Built { get; set; }
    internal FakeBuilder Builder { get; }
    internal TradersTable Table { get; } = new();
    internal GlobalTable Globals { get; } = SessionEconomyShopSets.Globals();
    internal Dictionary<MongoId, SptProfile> Profiles { get; } = [];
    internal Func<MongoId, SptProfile?> ProfileLookup { get; set; }
    internal object FenceLogger { get; } = SessionEconomyTestLogger.Create<ArenaShopsFenceStep>();
    internal object PublishLogger { get; } = SessionEconomyTestLogger.Create<ArenaShopsPublishStep>();
    internal int Regenerated { get; private set; }
    internal string? SizesAtRegeneration { get; private set; }
    internal Exception? RegenerationFails { get; set; }

    /// <summary>The singleton both steps share, with SPT's regeneration replaced by a counter.</summary>
    internal ArenaShopsFence State => _fence ??= new ArenaShopsFence(TraderConfig, null!)
    {
        Regenerate = () =>
        {
            SizesAtRegeneration = Describe(Fence);
            Regenerated++;
            if (RegenerationFails is { } failure) throw failure;
        },
    };

    // The load steps.

    internal Task EmptyFence()
        => new ArenaShopsFenceStep(Gate, Settings, State,
            (ISptLogger<ArenaShopsFenceStep>)FenceLogger).OnLoadAsync();

    /// <param name="builder">A real builder; null is <see cref="Builder"/>, which hands out <see cref="Built"/>.</param>
    internal Task Publish(IArenaShopBuilder? builder = null)
        => new ArenaShopsPublishStep(Gate, Settings, builder ?? Builder, State, Table, Globals, null!,
            (ISptLogger<ArenaShopsPublishStep>)PublishLogger)
        { LoadedProfile = ProfileLookup }.OnLoadAsync();

    /// <summary>Both load steps in SPT's order.</summary>
    internal async Task Load(IArenaShopBuilder? builder = null)
    {
        await EmptyFence();
        await Publish(builder);
    }

    // What a test looks at.

    /// <summary>A new character: level 1, Jaeger and Ref locked, a standing with Ref below zero.</summary>
    internal static SptProfile ProfileWithLockedTraders() => new()
    {
        ProfileInfo = new(),
        CharacterData = new()
        {
            PmcData = new()
            {
                Info = new() { Level = 1, Experience = 0 },
                TradersInfo = new()
                {
                    [Traders.JAEGER] = new TraderInfo { Unlocked = false },
                    [Traders.REF] = new TraderInfo { Unlocked = false, LoyaltyLevel = 1, SalesSum = 0, Standing = -0.5 },
                    [Traders.PRAPOR] = new TraderInfo { Unlocked = true, LoyaltyLevel = 1, SalesSum = 0, Standing = 0 },
                },
            },
        },
    };

    internal bool? JaegerUnlocked(MongoId profile) => Entry(profile, Traders.JAEGER).Unlocked;

    internal TraderInfo Entry(MongoId profile, MongoId trader) => Profiles[profile].CharacterData!.PmcData!.TradersInfo![trader];

    /// <summary>
    /// What of a trader opening Ref may write in the server, and what it must leave alone: each loyalty level's
    /// requirements and coefficients, and the quest locks.
    /// </summary>
    internal string DescribeTrader(MongoId id)
    {
        var trader = Table[id];
        var levels = trader.Base?.LoyaltyLevels?.Select(level => level is null ? "none"
            : $"{level.MinLevel}/{level.MinSalesSum}/{level.MinStanding} {level.BuyPriceCoefficient} {level.InsurancePriceCoefficient}");
        var locks = trader.QuestAssort?.OrderBy(state => state.Key, StringComparer.Ordinal)
            .Select(state => $"{state.Key}={string.Join(",", state.Value.Keys.Select(row => row.ToString()).Order(StringComparer.Ordinal))}");
        return $"{string.Join(" | ", levels ?? [])} ; {string.Join(" ", locks ?? [])}";
    }

    /// <summary>Everything of Ref that opening him may write: <see cref="DescribeTrader"/> and, for a profile that
    /// has an entry, the unlocked flag.</summary>
    internal string DescribeRef()
    {
        var entry = Profiles.GetValueOrDefault(Owner)?.CharacterData?.PmcData?.TradersInfo?.GetValueOrDefault(Traders.REF);
        return $"{DescribeTrader(Traders.REF)} ; unlocked {entry?.Unlocked}";
    }

    /// <summary>The loyalty level SPT works out for the owner, with its own <see cref="TraderHelper.LevelUp"/>.</summary>
    internal int? SptLoyaltyLevel(MongoId trader)
    {
        var globals = SessionEconomyShopSets.Globals();
        var configuration = (GlobalConfig)RuntimeHelpers.GetUninitializedObject(typeof(GlobalConfig));
        typeof(GlobalConfig).GetProperty(nameof(GlobalConfig.Exp))!.SetValue(configuration,
            new Exp { Level = new Level { ExperienceTable = [new ExpTable { Experience = 0 }, new ExpTable { Experience = 1000 }] } });
        typeof(GlobalTable).GetProperty(nameof(GlobalTable.Configuration))!.SetValue(globals, configuration);
        new TraderHelper(null!, globals, Table, null!, null!, null!, null!, null!, null!, null!)
            .LevelUp(trader, Profiles[Owner].CharacterData!.PmcData!);
        return Entry(Owner, trader).LoyaltyLevel;
    }

    /// <summary>Ref's four loyalty levels as the installed database has them.</summary>
    private static List<TraderLoyaltyLevel> Levels() => new (int Level, double Standing, double Buy)[]
        { (1, 0, 50), (15, 0.25, 44), (25, 0.5, 44), (35, 1.2, 38) }
        .Select(level => new TraderLoyaltyLevel
        {
            MinLevel = level.Level, MinSalesSum = 0, MinStanding = level.Standing,
            BuyPriceCoefficient = level.Buy, InsurancePriceCoefficient = 0,
        })
        .ToList();

    /// <summary>Two quest-locked rows, their ids the trader's own and none of a built shop's.</summary>
    private static Dictionary<string, Dictionary<MongoId, MongoId>> QuestLocks(int trader) => new()
    {
        ["started"] = [],
        ["success"] = new()
        {
            [new MongoId($"c{trader:x2}{1:x21}")] = new MongoId("b00000000000000000000001"),
            [new MongoId($"c{trader:x2}{2:x21}")] = new MongoId("b00000000000000000000002"),
        },
        ["fail"] = [],
    };

    /// <summary>The assort object of every trader, to compare by reference.</summary>
    internal Dictionary<MongoId, TraderAssort> Shops() => Table.ToDictionary(pair => pair.Key, pair => pair.Value.Assort);

    /// <summary>The six size values as they are now, in one comparable line.</summary>
    internal static string Describe(FenceConfig fence)
    {
        static string Range(MinMax<int> range) => $"{range.Min}-{range.Max}";
        var discount = fence.DiscountOptions;
        return $"{fence.AssortSize} {Range(fence.WeaponPresetMinMax)} {Range(fence.EquipmentPresetMinMax)} | "
            + $"{discount.AssortSize} {Range(discount.WeaponPresetMinMax)} {Range(discount.EquipmentPresetMinMax)}";
    }

    /// <summary>Six different sizes, so that a value restored into the wrong place shows.</summary>
    private static FenceConfig Sizes() => new()
    {
        ArmorMaxDurabilityPercentMinMax = null!,
        WeaponDurabilityPercentMinMax = null!,
        ChancePlateExistsInArmorPercent = null!,
        ItemStackSizeOverrideMinMax = null!,
        ItemTypeLimits = null!,
        PreventDuplicateOffersOfCategory = null!,
        ItemCategoryRoublePriceLimit = null!,
        PresetSlotsToRemoveChancePercent = null!,
        Blacklist = null!,
        CoopExtractGift = null!,
        AssortSize = 11,
        WeaponPresetMinMax = new MinMax<int>(12, 13),
        EquipmentPresetMinMax = new MinMax<int>(14, 15),
        DiscountOptions = new DiscountOptions
        {
            AssortSize = 16,
            WeaponPresetMinMax = new MinMax<int>(17, 18),
            EquipmentPresetMinMax = new MinMax<int>(19, 20),
        },
    };

    public void Dispose() => ArenaSessionEconomyOutcome.Shops = _outcome;

    // The fakes.

    internal sealed class FakeBuilder(Func<ArenaShopSet> build) : IArenaShopBuilder
    {
        internal List<ArenaShopRequest> Requests { get; } = [];
        internal Exception? Fails { get; set; }

        public ArenaShopSet Build(ArenaShopRequest request)
        {
            Requests.Add(request);
            return Fails is { } failure ? throw failure : build();
        }
    }

    internal sealed class FakeGate(Func<MongoId?> answer) : IArenaPrivateSessionGate
    {
        public MongoId? OwnedProfile() => answer();
    }

    internal sealed class FakeSettings : IArenaEarlySettings
    {
        internal bool ArenaShops { get; set; } = true;
        internal IReadOnlyList<string> Excluded { get; set; } = [];

        public ArenaEarlySettings Read() => new(new() { ArenaShops = ArenaShops }, Excluded);
    }
}
