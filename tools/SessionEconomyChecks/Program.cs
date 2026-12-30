using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ArenaMode.Server;
using ArenaMode.Server.Rewards;
using ArenaMode.Server.Routers;
using ArenaMode.Server.Services;
using ArenaMode.Server.SessionEconomy;
using ArenaMode.Shared;
using ArenaMode.Tests;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;
using Path = System.IO.Path;
using static ArenaMode.Tests.SessionEconomyShopSyntheticDatabase;

// Verify.ps1 replaces one linked production file at a time with a mutant; every mutant must fail the check it
// names. A failing check prints "FAIL: <name>" and the exit code is 1; all checks run whatever fails. The
// database is hand-made (the installed one is covered by the xunit tests Verify.ps1 runs afterwards).

// ---------------------------------------------------------------- stand-ins (see README.md)

namespace ArenaMode.Server
{
    public static class ArenaContext
    {
        public static ArenaModeConfig Config { get; set; } = new();
    }

    /// <summary>Only the type of a logger that ArenaServerInstance names.</summary>
    public sealed class PatchManager;
}

namespace ArenaMode.Server.Services
{
    internal static class ConfigStore
    {
        internal static readonly JsonSerializerOptions ReadOptions = new() { PropertyNameCaseInsensitive = true };
    }

    internal sealed class ArenaSessionService;
}

namespace ArenaMode.Server.Compat
{
    internal static class ArenaTarkovaColaState
    {
        internal static string? Failure => null;
    }
}

namespace ArenaMode.Server.Rewards
{
    internal sealed record RewardOfflineLease(string ProfileId);

    internal sealed record RewardOfflinePrivate(RewardOfflineLease Lease);

    internal static class RewardStartupFiles
    {
        internal static string Canonical(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    internal static class RewardOfflineSession
    {
        /// <summary>What this process owns, by folder. Nothing is owned unless a check says so.</summary>
        internal static Func<string, RewardOfflinePrivate?> Answer { get; set; } = _ => null;

        internal static RewardOfflinePrivate? Owner(string root) => Answer(root);
    }
}

namespace ArenaMode.Server.Routers
{
    // The other half is BuildPing itself, extracted from ArenaModeRouter.cs by Verify.ps1.
    internal static partial class ArenaModeRouter
    {
        private static int? PostRaidSettleMs(ArenaSessionService? sessions, MongoId sessionId) => null;
    }
}

namespace ArenaMode.Server.SessionEconomy
{
    // These two names shadow SPT's classes for the linked ArenaShopsFence.cs, which SPT's own services cannot be
    // built for without a server: they record which of them was asked to generate Fence's stock.
    public sealed class FenceService
    {
        internal int Generated { get; private set; }
        internal Action OnGenerate { get; set; } = () => { };

        public void GenerateFenceAssorts()
        {
            Generated++;
            OnGenerate();
        }
    }

    public sealed class FenceBaseAssortGenerator
    {
        internal static int Calls { get; set; }

        public void GenerateFenceBaseAssorts() => Calls++;
    }
}

namespace ArenaMode.Tests
{
    // What the linked test helpers use of the tests' own fixture.
    internal static class WeaponPoolFixture
    {
        internal static JsonSerializerOptions Options()
        {
            var options = new JsonSerializerOptions
            {
                DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
            };
            foreach (var converter in new SPTarkov.Server.Core.Utils.Json.SptJsonConverterRegistrator().GetJsonConverters())
                options.Converters.Add(converter);
            return options;
        }

        internal static SPTarkov.Server.Core.Models.Spt.Tables.GlobalTable Globals(Dictionary<MongoId, Preset> presets) => new()
        {
            Configuration = null!, LocationInfection = null!, BotPresets = null!, BotWeaponScatterings = null!,
            ItemPresets = presets,
        };

        internal static SPTarkov.Server.Core.Models.Spt.Tables.LocaleTable EmptyLocales() => new()
        {
            Global = new Dictionary<string, SPTarkov.Server.Core.Utils.Json.LazyLoad<SPTarkov.Server.Core.Models.Spt.Tables.GlobalLocaleDictionary>>(),
            Menu = new Dictionary<string, Dictionary<string, object>>(),
            Languages = new Dictionary<string, string>(),
        };
    }
}

// ---------------------------------------------------------------- the checks

internal static class Program
{
    private static int _failures;

    /// <summary>A check that cannot be evaluated because the code under test threw is a failed check, named.</summary>
    private static void Check(string name, Func<bool> test)
    {
        try
        {
            if (test())
                return;
            Console.WriteLine($"FAIL: {name}");
        }
        catch (Exception exception)
        {
            Console.WriteLine($"FAIL: {name} (threw {exception.GetType().Name}: {exception.Message})");
        }

        _failures++;
    }

    private static int Main()
    {
        GateChecks();
        SettingsChecks();
        StepChecks();
        RefChecks();
        ValidationChecks();
        ExclusionChecks();
        CompositionChecks();
        RankingChecks();
        RowChecks();
        PingChecks();
        if (_failures == 0)
            Console.WriteLine("SESSION_ECONOMY_PRODUCTION_PASSED");
        return _failures == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------ the gate

    private const string ProfileId = "e00000000000000000000001";

    private static void GateChecks()
    {
        var folder = Directory.CreateTempSubdirectory("arena-session-economy-").FullName;
        try
        {
            // The real marker reader says "Arena instance": only the ownership may open the gate.
            File.WriteAllText(Path.Combine(folder, "arena-session.json"),
                "{\"schema\":1,\"profileId\":\"" + ProfileId + "\"}");
            ArenaServerInstance.Initialize([], folder);

            ArenaPrivateSessionGate Gate() => new(SessionEconomyTestLogger.Create<ArenaPrivateSessionGate>()) { Root = () => folder };

            RewardOfflineSession.Answer = _ => null;
            Check("a lone marker does not open the gate", () => ArenaServerInstance.IsArenaInstance && Gate().OwnedProfile() is null);
            // The publishing step would undo a first step that ran without the gate, so what it leaves is not
            // enough: nothing may have been generated or reported either.
            Check("a lone marker changes no shop, no Fence size and no profile, and reports nothing", () =>
            {
                using var start = new SessionEconomyLoadStart { Gate = Gate() };
                var before = start.Shops();
                start.Load().GetAwaiter().GetResult();
                return SameShops(start, before)
                    && SessionEconomyLoadStart.Describe(start.Fence) == SessionEconomyLoadStart.SptSizes
                    && start.JaegerUnlocked(SessionEconomyLoadStart.Owner) == false
                    && start.Regenerated == 0
                    && ArenaSessionEconomyOutcome.Shops == ArenaShopsOutcome.Nothing;
            });

            var owned = RewardStartupFiles.Canonical(folder);
            RewardOfflineSession.Answer = root => root == owned ? new(new(ProfileId)) : null;
            Check("an owned private session opens the gate with the lease's profile", () => Gate().OwnedProfile() == new MongoId(ProfileId));
            RewardOfflineSession.Answer = _ => null;

            Check("a failure while asking for the ownership is a no", () =>
                new ArenaPrivateSessionGate(SessionEconomyTestLogger.Create<ArenaPrivateSessionGate>())
                { Root = () => throw new UnauthorizedAccessException("denied") }.OwnedProfile() is null);
        }
        finally
        {
            ArenaServerInstance.Initialize([], Path.Combine(folder, "no-marker"));
            Directory.Delete(folder, recursive: true);
        }
    }

    // ------------------------------------------------------------ the settings

    private static void SettingsChecks()
    {
        var folder = Directory.CreateTempSubdirectory("arena-session-economy-").FullName;
        try
        {
            var file = Path.Combine(folder, "config.json");
            bool Read(string json)
            {
                File.WriteAllText(file, json);
                var logger = SessionEconomyTestLogger.Create<ArenaEarlySettingsReader>();
                return new ArenaEarlySettingsReader(null!, logger) { ConfigFile = () => file }.Read().SessionEconomy.ArenaShops;
            }

            Check("the switch is off by default", () => !new ArenaModeConfig().SessionEconomy.ArenaShops && !Read("{}"));
            Check("the switch on in the file is read", () => Read("{\"sessionEconomy\":{\"arenaShops\":true}}"));
            Check("an unreadable file leaves the switch off", () => !Read("{ broken"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    // ------------------------------------------------------------ the two load steps

    private static bool SameShops(SessionEconomyLoadStart start, Dictionary<MongoId, TraderAssort> before)
        => before.All(pair => !start.Table.ContainsKey(pair.Key) || ReferenceEquals(start.Table[pair.Key].Assort, pair.Value));

    /// <summary>Fence's three normal sizes (part 0) or his three discount sizes (part 1).</summary>
    private static string Sizes(SessionEconomyLoadStart start, int part)
        => SessionEconomyLoadStart.Describe(start.Fence).Split(" | ")[part];

    private static void Run(Task step) => step.GetAwaiter().GetResult();

    /// <summary>One server start with something broken between the two load steps; true when <paramref name="then"/> holds.</summary>
    private static bool AfterBreaking(Action<SessionEconomyLoadStart> breakIt,
        Func<SessionEconomyLoadStart, Dictionary<MongoId, TraderAssort>, bool> then)
    {
        using var start = new SessionEconomyLoadStart();
        Run(start.EmptyFence());
        breakIt(start);
        var before = start.Shops();
        Run(start.Publish());
        return then(start, before);
    }

    private static void StepChecks()
    {
        Check("an owned session with the switch on sets Fence's sizes to zero", () =>
        {
            using var start = new SessionEconomyLoadStart();
            Run(start.EmptyFence());
            return Sizes(start, 0) == "0 0-0 0-0";
        });
        Check("an owned session with the switch on sets Fence's discount sizes to zero", () =>
        {
            using var start = new SessionEconomyLoadStart();
            Run(start.EmptyFence());
            return Sizes(start, 1) == "0 0-0 0-0";
        });
        Check("with the switch off nothing happens", () =>
        {
            using var start = new SessionEconomyLoadStart();
            start.Settings.ArenaShops = false;
            var before = start.Shops();
            var refBefore = start.DescribeRef();
            Run(start.Load());
            return SameShops(start, before) && SessionEconomyLoadStart.Describe(start.Fence) == SessionEconomyLoadStart.SptSizes
                && start.DescribeRef() == refBefore
                && ArenaSessionEconomyOutcome.Shops == ArenaShopsOutcome.Nothing;
        });
        Check("valid shops replace the seven traders' shops and report active", () =>
        {
            using var start = new SessionEconomyLoadStart();
            Run(start.Load());
            return ArenaShopTraders.All.All(id => ReferenceEquals(start.Table[id].Assort, start.Built.Assorts[id]))
                && ArenaSessionEconomyOutcome.Shops == ArenaShopsOutcome.Active;
        });
        Check("publishing unlocks Jaeger", () =>
        {
            using var start = new SessionEconomyLoadStart();
            Run(start.Load());
            return start.JaegerUnlocked(SessionEconomyLoadStart.Owner) == true;
        });

        Action<SessionEconomyLoadStart> builderFails = start => start.Builder.Fails = new InvalidOperationException("builder broke");
        Check("a failed publish puts Fence's sizes back", () => AfterBreaking(builderFails,
            (start, _) => SessionEconomyLoadStart.Describe(start.Fence) == SessionEconomyLoadStart.SptSizes));
        Check("a failed publish is reported as failed", () => AfterBreaking(builderFails,
            (_, _) => ArenaSessionEconomyOutcome.Shops == ArenaShopsOutcome.Failed));
        Check("a Fence that could not be emptied stops the publish", () =>
        {
            using var start = new SessionEconomyLoadStart();
            var discount = start.Fence.DiscountOptions;
            start.Fence.DiscountOptions = null!;
            Run(start.EmptyFence());
            start.Fence.DiscountOptions = discount;
            var before = start.Shops();
            Run(start.Publish());
            return SameShops(start, before) && ArenaSessionEconomyOutcome.Shops == ArenaShopsOutcome.Failed;
        });
        Check("invalid shops leave every trader's shop as it was", () => AfterBreaking(
            start => start.Built.Assorts[ArenaShopTraders.Therapist].Items.Clear(), (start, before) => SameShops(start, before)));
        Check("a missing trader leaves every other shop as it was", () => AfterBreaking(
            start => start.Table.Remove(ArenaShopTraders.Therapist), (start, before) => SameShops(start, before)));
        Check("a QuestAssort row id of a trader that keeps its shop stops the publish", () => AfterBreaking(
            start => start.Table[Traders.REF].QuestAssort["success"] = new() { [SessionEconomyShopSets.Row(6, 1)] = new MongoId() },
            (start, before) => SameShops(start, before)));

        // Without the tests' replacement of the regeneration: what the production half asks SPT for.
        using var fenceStart = new SessionEconomyLoadStart();
        var service = new FenceService();
        var sizesAtGeneration = "";
        service.OnGenerate = () => sizesAtGeneration = SessionEconomyLoadStart.Describe(fenceStart.Fence);
        var fence = new ArenaShopsFence(fenceStart.TraderConfig, service);
        FenceBaseAssortGenerator.Calls = 0;
        fence.Empty();
        var failure = fence.Restore();
        Check("Fence's stock is generated again by FenceService, not by the base generator", () =>
            failure is null && service.Generated == 1 && FenceBaseAssortGenerator.Calls == 0);
        Check("Fence's sizes are back before his stock is generated", () => sizesAtGeneration == SessionEconomyLoadStart.SptSizes);
    }

    // ------------------------------------------------------------ Ref

    /// <summary>One server start with something changed beforehand; true when <paramref name="then"/> holds.</summary>
    private static bool Loaded(Action<SessionEconomyLoadStart> prepare, Func<SessionEconomyLoadStart, bool> then)
    {
        using var start = new SessionEconomyLoadStart();
        prepare(start);
        Run(start.Load());
        return then(start);
    }

    /// <summary>True when Ref cannot be opened and that costs only him: he stays as he was, one Warning names him,
    /// and the shops and Jaeger are as ever.</summary>
    private static bool CostsOnlyRef(Action<SessionEconomyLoadStart> breakIt)
    {
        using var start = new SessionEconomyLoadStart();
        breakIt(start);
        var before = start.Table.ContainsKey(Traders.REF) ? start.DescribeRef() : null;
        Run(start.Load());
        var warnings = SessionEconomyTestLogger.Lines(start.PublishLogger, "Warning");
        return (before is null || start.DescribeRef() == before)
            && warnings.Count == 1 && warnings[0].StartsWith("[ArenaMode] Ref stays as he was", StringComparison.Ordinal)
            && start.JaegerUnlocked(SessionEconomyLoadStart.Owner) == true
            && ArenaSessionEconomyOutcome.Shops == ArenaShopsOutcome.Active;
    }

    private static void RefChecks()
    {
        static void AsBuilt(SessionEconomyLoadStart _) { }

        Check("every loyalty level of Ref asks for nothing", () => Loaded(AsBuilt, start =>
            start.Table[Traders.REF].Base.LoyaltyLevels!.Count == 4
            && start.Table[Traders.REF].Base.LoyaltyLevels!.All(level =>
                level is { MinLevel: 1, MinSalesSum: 0, MinStanding: -1000 })));
        Check("a negative standing with Ref still gives level 4", () => Loaded(
            start => start.Entry(SessionEconomyLoadStart.Owner, Traders.REF).Standing = -7,
            start => start.SptLoyaltyLevel(Traders.REF) == 4));
        Check("Ref is unlocked", () => Loaded(AsBuilt, start =>
            start.Entry(SessionEconomyLoadStart.Owner, Traders.REF).Unlocked == true));
        Check("Ref's quest locks are gone", () => Loaded(AsBuilt, start =>
            start.Table[Traders.REF].QuestAssort.Values.All(rows => rows.Count == 0)));
        Check("Ref's stock, prices and coefficients stay", () =>
        {
            using var start = new SessionEconomyLoadStart();
            var trader = start.Table[Traders.REF];
            var assort = trader.Assort;
            var coefficients = trader.Base.LoyaltyLevels!.Select(level => level.BuyPriceCoefficient).ToList();
            Run(start.Load());
            return ReferenceEquals(trader.Assort, assort)
                && trader.Base.LoyaltyLevels!.Select(level => level.BuyPriceCoefficient).SequenceEqual(coefficients);
        });

        List<string> Others(SessionEconomyLoadStart start)
            => [.. start.Table.Keys.Where(id => id != Traders.REF).Select(start.DescribeTrader)];
        Check("no other trader's requirements or quest locks change", () =>
        {
            using var start = new SessionEconomyLoadStart();
            var before = Others(start);
            Run(start.Load());
            return Others(start).SequenceEqual(before);
        });
        Check("a failed publish leaves Ref as he was", () =>
        {
            using var start = new SessionEconomyLoadStart();
            start.Builder.Fails = new InvalidOperationException("builder broke");
            var before = start.DescribeRef();
            Run(start.Load());
            return start.DescribeRef() == before;
        });
        Check("a Ref without an entry in the profile is left as he was", () => CostsOnlyRef(
            start => start.Profiles[SessionEconomyLoadStart.Owner].CharacterData!.PmcData!.TradersInfo!.Remove(Traders.REF)));
        Check("a missing Ref leaves the shops active with one Warning", () => CostsOnlyRef(
            start => start.Table.Remove(Traders.REF)));
        Check("an exception while opening Ref costs only Ref", () => CostsOnlyRef(start =>
        {
            var lookups = 0;
            start.ProfileLookup = id => ++lookups == 1 ? start.Profiles[id] : throw new InvalidOperationException("saves broke");
        }));
    }

    // ------------------------------------------------------------ the validation

    private static void ValidationChecks()
    {
        var presetRow = SessionEconomyShopSets.Row(6, 1);
        var questRow = SessionEconomyShopSets.Row(5, 1);

        string? Problem(Action<Dictionary<MongoId, TraderAssort>> damage)
        {
            var valid = SessionEconomyShopSets.Valid();
            var assorts = new Dictionary<MongoId, TraderAssort>(valid.Assorts);
            // Without these two rows the two ids are free to be put elsewhere.
            assorts[ArenaShopTraders.All[5]].Items.RemoveAt(1);
            assorts[ArenaShopTraders.All[6]].Items.RemoveAt(1);
            damage(assorts);
            var quest = new SPTarkov.Server.Core.Models.Eft.Common.Tables.Trader
            {
                Base = null!, Assort = null!, Dialogue = null!,
                QuestAssort = new() { ["success"] = new() { [questRow] = new MongoId() } },
            };
            return ArenaShopValidation.Problem(valid with { Assorts = assorts }, [presetRow], [quest]);
        }

        void Refuses(string name, string reason, Action<Dictionary<MongoId, TraderAssort>> damage)
            => Check(name, () => Problem(damage)?.StartsWith(reason + " ", StringComparison.Ordinal) == true);

        TraderAssort First(Dictionary<MongoId, TraderAssort> shops) => shops[ArenaShopTraders.All[0]];

        Check("valid shops pass the validation", () => Problem(_ => { }) is null);
        Refuses("the validation refuses a missing shop", "missing-shop", s => s.Remove(ArenaShopTraders.Therapist));
        Refuses("the validation refuses an empty shop", "empty-shop", s => First(s).Items.Clear());
        Refuses("the validation refuses an empty row id", "bad-id", s => First(s).Items[1].Id = new MongoId(""));
        Refuses("the validation refuses a row id used twice", "duplicate-id", s => First(s).Items[1].Id = SessionEconomyShopSets.Row(1, 1));
        Refuses("the validation refuses a row id that is a preset id", "preset-id", s => First(s).Items[1].Id = presetRow);
        Refuses("the validation refuses a row id that is a QuestAssort key", "quest-assort-id", s => First(s).Items[1].Id = questRow);
        Refuses("the validation refuses a part without its parent", "missing-parent", s => First(s).Items[1].ParentId = "nowhere");
        Refuses("the validation refuses an offer without a price", "no-price", s => First(s).BarterScheme.Clear());
        Refuses("the validation refuses an offer without a loyalty level", "no-loyalty-level", s => First(s).LoyalLevelItems.Clear());
    }

    // ------------------------------------------------------------ what is sold

    private static List<Item> Roots(ArenaShopSet shops)
        => shops.Assorts.Values.SelectMany(assort => assort.Items!.Where(item => item.SlotId == "hideout")).ToList();

    private static bool Sold(ArenaShopSet shops, TemplateItem item) => Roots(shops).Any(root => root.Template == item.Id);

    /// <summary>
    /// The trader and rows of an offer: its root and the rows that follow it up to the next root. By position,
    /// not by parent id, so that a mutant with repeated row ids cannot keep it walking for ever.
    /// </summary>
    private static (MongoId Trader, List<Item> Rows) Offer(ArenaShopSet shops, TemplateItem item)
    {
        var (trader, assort) = shops.Assorts.Single(pair => pair.Value.Items!.Any(row => row.SlotId == "hideout" && row.Template == item.Id));
        var from = assort.Items!.FindIndex(row => row.SlotId == "hideout" && row.Template == item.Id);
        return (trader, assort.Items!.Skip(from).TakeWhile((row, n) => n == 0 || row.SlotId != "hideout").ToList());
    }

    private static int Tier(ArenaShopSet shops, TemplateItem item)
    {
        var trader = Offer(shops, item).Trader;
        return ArenaShopTraders.Tiers.ToList().IndexOf(trader);
    }

    private static void ExclusionChecks()
    {
        var db = new SessionEconomyShopSyntheticDatabase();
        var ordinary = db.Add(Meds);
        var blacklisted = db.Add(Meds);
        var configured = db.Add(Meds);
        // Of a sold kind, so that the exclusion is what leaves it out.
        var translocator = db.Add(Special, type: BaseClasses.COMPASS, id: new MongoId(ArenaTranslocatorItem.TemplateId));
        var molotov = db.Add(null, id: new MongoId(ArenaMolotovItem.TemplateId), englishName: ArenaMolotovItem.Name);
        var toTheList = db.Add(Meds);
        var throughTheApi = db.Add(Meds);
        var copied = db.Add(Meds);
        var copy = new MongoId("e1000000000000000000000a");
        db.Items[copy] = copied; // stored under a new key, the Id left as it was
        db.Entries.Add(new HandbookItem { Id = copy, ParentId = Meds, Price = 100 });
        var unknownCategory = db.Add(Unknown);
        var armband = db.Add(Rigs, type: BaseClasses.ARM_BAND);
        var looseInsert = db.Add(Plates, type: BaseClasses.BUILT_IN_INSERTS);
        var pack = db.Add(ArenaShopCatalog.Rounds, type: BaseClasses.AMMO_BOX);
        var gift = db.Add(Rigs, type: BaseClasses.RANDOM_LOOT_CONTAINER);
        var key = db.Add(Rigs, type: BaseClasses.KEY_MECHANICAL);
        var marker = db.Add(Special, type: BaseClasses.SPEC_ITEM);
        TemplateItem[] specialSold =
        [
            db.Add(Special, type: BaseClasses.PORTABLE_RANGE_FINDER), db.Add(Special, type: BaseClasses.COMPASS),
            db.Add(Special, type: BaseClasses.PLANTING_KITS), db.Add(Special, type: BaseClasses.REPAIR_KITS),
        ];
        var placeholder = db.Add(Meds, englishName: "!!!DO_NOT_USE!!!23x75mm");
        var noModel = db.Add(Meds, model: "");
        var noStack = db.Add(Meds, stack: null);
        var emptyStack = db.Add(Meds, stack: 0);
        var listed = db.Add(Magazines);
        var unlisted = db.Add(null);
        var withListed = db.Add(Rifles, type: BaseClasses.WEAPON, slots: [Slot("mod_sight")]);
        var withUnlisted = db.Add(Rifles, type: BaseClasses.WEAPON, slots: [Slot("mod_sight")]);
        db.Default(withListed, ("mod_sight", listed));
        db.Default(withUnlisted, ("mod_sight", unlisted));
        var listedKey = db.Add(Magazines);
        var clean = db.Add(Magazines);
        // Each under the other's key, so SPT can still tell the class of both keys.
        (db.Items[listedKey.Id], db.Items[clean.Id]) = (clean, listedKey);
        var withCopy = db.Add(Rifles, type: BaseClasses.WEAPON, slots: [Slot("mod_sight")]);
        db.Default(withCopy, ("mod_sight", listedKey));
        var unsold = db.Add(Barter);
        var unsoldCopy = new MongoId("e1000000000000000000000b");
        db.Items[unsoldCopy] = unsold;
        db.Entries.Add(new HandbookItem { Id = unsoldCopy, ParentId = Barter, Price = 100 });
        var world = db.World(configured.Id.ToString());
        world.Blacklist.Add(blacklisted.Id);
        world.Blacklist.Add(listed.Id);
        world.Blacklist.Add(listedKey.Id);

        ArenaShopSet? built = null;
        ArenaShopSet Shops()
        {
            if (built is not null)
                return built;

            var builder = world.Builder();
            world.Blacklist.Add(toTheList.Id); // after SPT's service took its copy of the list
            world.Filter!.AddItemToBlacklistCache([throughTheApi.Id]);
            return built = builder.Build(new ArenaShopRequest(world.Excluded));
        }

        void NotSold(string name, params TemplateItem[] items)
            => Check(name, () => Sold(Shops(), ordinary) && items.All(item => !Sold(Shops(), item)));

        NotSold("an item on SPT's blacklist is not sold", blacklisted);
        NotSold("a configured excluded template is not sold", configured);
        NotSold("the Translocator is not sold", translocator);
        NotSold("the Molotov has no handbook entry and is not sold", molotov);
        NotSold("an item with a placeholder name is not sold", placeholder);
        NotSold("an item without a model is not sold", noModel);
        NotSold("an item without a stack size is not sold", noStack, emptyStack);
        NotSold("a preset with an excluded part is not sold", withListed);
        NotSold("a preset with a loose part outside the handbook is not sold", withUnlisted);
        NotSold("a preset with a part that kept another item's id is not sold", withCopy);
        NotSold("an item a mod added to the configured blacklist is not sold", toTheList);
        NotSold("an item blacklisted through SPT's service is not sold", throughTheApi);
        Check("a copy that kept the other item's id is not offered under it", () =>
            Roots(Shops()).Count(root => root.Template == copied.Id) == 1);
        Check("a copy in a category no shop sells is not logged as skipped", () =>
            Shops().Skipped.All(skip => skip.Template != unsoldCopy));
        NotSold("an item of a category the rules do not name is not sold", unknownCategory);
        NotSold("an armband is not sold", armband);
        NotSold("a loose built-in insert is not sold", looseInsert);
        NotSold("an ammunition pack filed as rounds is not sold", pack);
        NotSold("an openable package is not sold", gift);
        NotSold("a key is not sold", key);
        NotSold("special equipment of no allowed kind is not sold", marker);
        Check("rangefinders, compasses, tripwire kits and repair kits are sold", () =>
            specialSold.All(item => Sold(Shops(), item)));
        Check("medication is sold by Therapist alone", () =>
            Offer(Shops(), ordinary).Trader == ArenaShopTraders.Therapist);
    }

    // ------------------------------------------------------------ what one purchase hands over

    private static void CompositionChecks()
    {
        var db = new SessionEconomyShopSyntheticDatabase();
        var barrel = db.Add(Magazines);
        var rifle = db.Add(Rifles, type: BaseClasses.WEAPON, slots: [Slot("mod_barrel", required: true)]);
        var bare = db.Add(Rifles, type: BaseClasses.WEAPON);
        db.Default(rifle, ("mod_barrel", barrel));
        var soft = db.Add(null, type: BaseClasses.BUILT_IN_INSERTS);
        var plate = db.Add(Plates, type: BaseClasses.ARMOR_PLATE);
        var vest = db.Add(SessionEconomyShopSyntheticDatabase.Armor, type: BaseClasses.ARMOR, slots:
            [Slot("Soft_armor_front", required: true, locked: true), Slot("Front_plate"), Slot("back_plate")]);
        db.Default(vest, ("Soft_armor_front", soft), ("Front_plate", plate), ("back_plate", plate));
        var needsParts = db.Add(SessionEconomyShopSyntheticDatabase.Armor, type: BaseClasses.ARMOR,
            slots: [Slot("helmet_top", required: true)]);
        var broken = db.Add(Rifles, type: BaseClasses.WEAPON, slots: [Slot("mod_barrel", required: true)]);
        db.Default(broken); // the required barrel is missing
        var replaced = db.Add(Rifles, type: BaseClasses.WEAPON, slots: [Slot("mod_barrel", required: true)]);
        db.Default(replaced); // the lower preset id, and unusable
        db.Default(replaced, ("mod_barrel", barrel));
        var world = db.World();

        ArenaShopSet? built = null;
        ArenaShopSet Shops() => built ??= world.Build();

        Check("a weapon is sold as its default preset", () =>
            Offer(Shops(), rifle).Rows.Select(row => row.Template).SequenceEqual([rifle.Id, barrel.Id]));
        Check("a weapon without a default preset is not sold", () => Sold(Shops(), rifle) && !Sold(Shops(), bare));
        Check("armor is sold without its plates", () => Offer(Shops(), vest).Rows.All(row => row.Template != plate.Id));
        Check("armor keeps its soft inserts", () => Offer(Shops(), vest).Rows.Any(row => row.Template == soft.Id));
        Check("gear that cannot be used bare is not sold without a preset", () =>
            Sold(Shops(), vest) && !Sold(Shops(), needsParts));
        Check("a broken default preset is not sold", () => Sold(Shops(), rifle) && !Sold(Shops(), broken));
        Check("a broken default preset does not hide a usable one", () =>
            Offer(Shops(), replaced).Rows.Select(row => row.Template).SequenceEqual([replaced.Id, barrel.Id]));
    }

    // ------------------------------------------------------------ tiers and prices

    private static void RankingChecks()
    {
        // Ascending by score: slug 62.5, armour piercing 71, buckshot 82. By penetration alone buckshot is last.
        var db = new SessionEconomyShopSyntheticDatabase();
        var slug = db.Round(300, 20, 90);
        var piercing = db.Round(200, 33, 20);
        var buckshot = db.Round(100, 1, 40, pellets: 8);
        var world = db.World();
        Check("rounds rank by what they do, not by penetration alone", () =>
        {
            var shops = world.Build();
            return Tier(shops, slug) == 0 && Tier(shops, piercing) == 3 && Tier(shops, buckshot) == 5;
        });

        static ArenaShopRankKey Item(string template, double value) => new(template, "g", "p", ArenaShopRankKind.Item, value);
        static int[] Tiers(IReadOnlyCollection<ArenaShopRankKey> offers)
        {
            var tiers = ArenaShopRanking.Assign(offers);
            return offers.OrderBy(offer => offer.Template, StringComparer.Ordinal).Select(offer => tiers[offer.Template]).ToArray();
        }

        Check("a small group spreads from the first trader to the last", () =>
            Tiers([Item("a", 1), Item("b", 2)]).SequenceEqual([0, 5])
            && Tiers([Item("a", 1), Item("b", 2), Item("c", 3)]).SequenceEqual([0, 3, 5]));
        Check("equal values rank by template id, whatever the order of arrival", () =>
            Tiers([Item("d", 1), Item("f", 1), Item("a", 1), Item("e", 1), Item("b", 1), Item("c", 1)])
                .SequenceEqual([0, 1, 2, 3, 4, 5]));
        Check("a missing, negative or non-finite price adds nothing", () =>
            ArenaShopRanking.Price([null, -1d, double.NaN, double.PositiveInfinity, 100d]) == 100d);
        Check("class 6 plates are sold by the last trader", () =>
        {
            var tiers = ArenaShopRanking.Assign(
                [new("a", "plates", "gear", ArenaShopRankKind.Plate, 1, 6), new("b", "plates", "gear", ArenaShopRankKind.Plate, 900, 3)]);
            return tiers["a"] == 5 && tiers["b"] < 5;
        });
        Check("the first trader sells no plate", () =>
            Tiers([.. "abcd".Select(id => new ArenaShopRankKey(id.ToString(), "plates", "gear", ArenaShopRankKind.Plate, id, 3))])
                .SequenceEqual([1, 2, 3, 4]));
        Check("plates rank by class before value", () =>
        {
            var tiers = ArenaShopRanking.Assign(
                [new("a", "plates", "gear", ArenaShopRankKind.Plate, 900, 2), new("b", "plates", "gear", ArenaShopRankKind.Plate, 1, 3)]);
            return tiers["a"] < tiers["b"];
        });
        Check("a large group splits into six even shares", () =>
            Tiers([.. "abcdefghijkl".Select(id => Item(id.ToString(), id))])
                .SequenceEqual([0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5]));
        Check("a lone item takes its place in its top category", () =>
            ArenaShopRanking.Assign([Item("a", 100), new("b", "h", "p", ArenaShopRankKind.Item, 1),
                new("c", "h", "p", ArenaShopRankKind.Item, 2)])["a"] == 5);
    }

    // ------------------------------------------------------------ rows

    private static SessionEconomyShopSyntheticDatabase Mixed()
    {
        var db = new SessionEconomyShopSyntheticDatabase();
        for (var i = 0; i < 12; i++)
        {
            db.Add(Meds, price: 10);
            db.Add(Melee, price: 50);
        }

        return db;
    }

    private static void RowChecks()
    {
        var db = new SessionEconomyShopSyntheticDatabase();
        var part = db.Add(Magazines);
        var rifle = db.Add(Rifles, type: BaseClasses.WEAPON, slots: [Slot("mod_magazine")]);
        var preset = db.Default(rifle, ("mod_magazine", part));
        preset.Items[0].Upd = new Upd { BuyRestrictionMax = 1, BuyRestrictionCurrent = 1 };
        preset.Items[1].Upd = new Upd { StackObjectsCount = 3 };
        var world = db.World();

        Check("an offer needs loyalty level 1", () =>
        {
            var shops = world.Build();
            var (trader, rows) = Offer(shops, rifle);
            return shops.Assorts[trader].LoyalLevelItems![rows[0].Id] == 1;
        });
        Check("an offer has no buy limit", () => Offer(world.Build(), rifle).Rows[0].Upd!.BuyRestrictionMax is null);
        Check("a row is endless stock at 1 rouble", () =>
        {
            var shops = world.Build();
            var (trader, rows) = Offer(shops, rifle);
            var price = shops.Assorts[trader].BarterScheme![rows[0].Id][0][0];
            return rows[0].Upd!.UnlimitedCount == true && rows[0].Upd!.StackObjectsCount == 9_999_999
                && price.Count == 1 && price.Template == Money.ROUBLES;
        });
        Check("row ids are the SHA-1 of trader, template and position", () =>
        {
            var (trader, rows) = Offer(world.Build(), rifle);
            return rows.Count == 2 && rows.Select((row, index) => row.Id.ToString() == Convert.ToHexString(
                SHA1.HashData(Encoding.UTF8.GetBytes($"{trader}|{rifle.Id}|{index}")), 0, 12).ToLowerInvariant()).All(same => same);
        });
        Check("no row id of a built shop is a preset id", () =>
            world.Build().Assorts.Values.SelectMany(assort => assort.Items!).All(row => !db.Presets.ContainsKey(row.Id)));
        Check("building shares nothing with the database", () =>
        {
            var before = world.Database();
            foreach (var row in world.Build().Assorts.Values.SelectMany(assort => assort.Items!))
            {
                if (row.Upd is { } upd)
                    upd.StackObjectsCount = 1;
            }

            return world.Database() == before;
        });
        Check("an item given no price after SPT's cache was filled throws nowhere after the build", () =>
        {
            var priced = new SessionEconomyShopSyntheticDatabase();
            var first = priced.Add(Meds);
            var other = priced.World();
            other.HandbookHelper.GetTemplatePrice(first.Id);
            var late = priced.Add(Meds, price: null);
            other.Build();
            return other.HandbookHelper.GetTemplatePrice(late.Id) == 0;
        });
        Check("a shuffled database builds the same shops", () =>
        {
            var mixed = Mixed().World();
            return SessionEconomyShopWorld.Text(mixed.Build())
                == SessionEconomyShopWorld.Text(SessionEconomyShopShuffle.Of(mixed, seed: 7).Build());
        });
    }

    // ------------------------------------------------------------ the ping

    private static void PingChecks()
    {
        var folder = Path.Combine(Path.GetTempPath(), "arena-session-economy-no-marker");
        ArenaServerInstance.Initialize([], folder);
        var outcome = ArenaSessionEconomyOutcome.Shops;
        var config = ArenaContext.Config;
        try
        {
            static string Ping(ArenaShopsOutcome shops, bool arenaShops)
            {
                ArenaContext.Config = new ArenaModeConfig { SessionEconomy = new() { ArenaShops = arenaShops } };
                ArenaSessionEconomyOutcome.Shops = shops;
                return JsonSerializer.Serialize(ArenaModeRouter.BuildPing(null, default));
            }

            Check("the ping reports what happened, not the switch", () =>
                !Ping(ArenaShopsOutcome.Nothing, arenaShops: true).Contains("sessionEconomy", StringComparison.Ordinal)
                && Ping(ArenaShopsOutcome.Failed, arenaShops: false)
                    .Contains("\"sessionEconomy\":{\"arenaShops\":\"failed\"}", StringComparison.Ordinal)
                && Ping(ArenaShopsOutcome.Active, arenaShops: false)
                    .Contains("\"sessionEconomy\":{\"arenaShops\":\"active\"}", StringComparison.Ordinal));
        }
        finally
        {
            ArenaContext.Config = config;
            ArenaSessionEconomyOutcome.Shops = outcome;
        }
    }
}
