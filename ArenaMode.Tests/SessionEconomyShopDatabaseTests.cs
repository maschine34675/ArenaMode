using System.Text.Json;
using ArenaMode.Server;
using ArenaMode.Server.Services;
using ArenaMode.Server.SessionEconomy;
using ArenaMode.Shared;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Mod;

namespace ArenaMode.Tests;

/// <summary>
/// The installed database with SPT's own blacklist, and Arena's two private items registered in it, built into
/// shops once for all the tests that only read them.
/// </summary>
public sealed class SessionEconomyShopInstalledDatabase
{
    internal SessionEconomyShopWorld? World { get; }
    internal ArenaShopSet Shops { get; } = null!;

    /// <summary>The database as text before the build, to compare with after it.</summary>
    internal string Before { get; } = "";

    public SessionEconomyShopInstalledDatabase()
    {
        if (RepoFiles.ItemDatabase == null)
            return;

        var options = WeaponPoolFixture.Options();
        var database = WeaponPoolFixture.DatabaseDirectory!;
        var items = WeaponPoolFixture.LoadTemplates();
        var handbook = JsonSerializer.Deserialize<HandbookBase>(
            File.ReadAllText(System.IO.Path.Combine(database, "templates", "handbook.json")), options)!;
        var english = JsonSerializer.Deserialize<Dictionary<string, string>>(
            File.ReadAllText(System.IO.Path.Combine(database, "locales", "global", "en.json")))!;
        var config = JsonSerializer.Deserialize<ItemConfig>(
            File.ReadAllText(System.IO.Path.Combine(database, "..", "configs", "item.json")), options)!;

        // As Arena registers them: a clone of the donor under its own name, and no handbook entry.
        Register(items, english, ArenaMolotovRegistration.Definition(items[new MongoId(ArenaMolotovItem.DonorTemplateId)]));
        Register(items, english, ArenaTranslocatorRegistration.Definition());

        World = new SessionEconomyShopWorld
        {
            Items = items,
            Handbook = handbook,
            Presets = WeaponPoolFixture.LoadPresets(),
            English = english,
            Blacklist = config.Blacklist,
            PriceOverrides = config.HandbookPriceOverride,
            Excluded = new ArenaModeConfig().ExcludedTemplates,
        };
        // SPT has filled its price cache before the shops are built; that adds the overridden entries.
        World.HandbookHelper.GetTemplatePrice(handbook.Items[0].Id);
        Before = World.Database();
        Shops = World.Build();
    }

    /// <summary>
    /// Every installed trader with its loyalty levels and its quest-assort rows, which are what the validation
    /// compares row ids with. New objects on every call: a load step assigns to them.
    /// </summary>
    internal static List<(MongoId Id, Trader Trader)> Traders()
        => Directory.GetDirectories(System.IO.Path.Combine(WeaponPoolFixture.DatabaseDirectory!, "traders"))
            .Select(folder => (Id: new MongoId(System.IO.Path.GetFileName(folder)), Folder: folder,
                File: System.IO.Path.Combine(folder, "questassort.json")))
            .Where(entry => System.IO.File.Exists(entry.File))
            .Select(entry => (entry.Id, new Trader
            {
                Base = new TraderBase { LoyaltyLevels = LoyaltyLevels(entry.Folder) },
                Dialogue = null!,
                QuestAssort = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(System.IO.File.ReadAllText(entry.File))!
                    .ToDictionary(state => state.Key,
                        state => state.Value.ToDictionary(row => new MongoId(row.Key), row => new MongoId(row.Value))),
                Assort = new TraderAssort { Items = [], BarterScheme = [], LoyalLevelItems = [], NextResupply = 4711 },
            }))
            .ToList();

    // Read through a document: the file holds some coefficients as strings, which only SPT's own reader takes.
    private static List<TraderLoyaltyLevel> LoyaltyLevels(string folder)
    {
        using var document = JsonDocument.Parse(System.IO.File.ReadAllText(System.IO.Path.Combine(folder, "base.json")));
        return document.RootElement.GetProperty("loyaltyLevels").EnumerateArray()
            .Select(level => new TraderLoyaltyLevel
            {
                MinLevel = level.GetProperty("minLevel").GetInt32(),
                MinSalesSum = level.GetProperty("minSalesSum").GetInt64(),
                MinStanding = level.GetProperty("minStanding").GetDouble(),
            })
            .ToList();
    }

    private static void Register(
        Dictionary<MongoId, TemplateItem> items, Dictionary<string, string> english, NewItemFromCloneDetails definition)
    {
        Assert.False(definition.AddToHandbook);
        var clone = new SPTarkov.Server.Core.Utils.Cloners.FastCloner().Clone(items[definition.ItemTplToClone])!;
        clone.Id = definition.NewId;
        clone.Parent = definition.ParentId;
        items[clone.Id] = clone;
        english[$"{clone.Id} Name"] = definition.Locales["en"].Name!;
    }
}

/// <summary>
/// The rules on the installed database. What is expected is worked out here from the database itself, so that
/// a content update changes the numbers and not the verdict.
/// </summary>
[Collection(ArenaContextSerialCollection.Name)]
public sealed class SessionEconomyShopDatabaseTests(SessionEconomyShopInstalledDatabase installed)
    : IClassFixture<SessionEconomyShopInstalledDatabase>
{
    private static readonly string[] PlateSlots = ["front_plate", "back_plate", "left_side_plate", "right_side_plate"];
    private static readonly string[] SoftSlots = ["soft_armor_front", "soft_armor_back", "helmet_top", "helmet_back"];

    private SessionEconomyShopWorld World => installed.World!;
    private ArenaShopSet Shops => installed.Shops;

    private void NeedsDatabase() => Skip.If(installed.World == null, "real item database required");

    private List<Item> AllRows() => Shops.Assorts.Values.SelectMany(a => a.Items!).ToList();

    private Dictionary<MongoId, MongoId> TraderByItem()
        => Shops.Assorts.SelectMany(a => a.Value.Items!.Where(i => i.SlotId == "hideout").Select(i => (i.Template, a.Key)))
            .ToDictionary(x => x.Template, x => x.Key);

    private bool DescendsFrom(MongoId tpl, MongoId type)
    {
        for (var depth = 0; depth < 20 && World.Items.TryGetValue(tpl, out var item); depth++)
        {
            if (item.Parent == type)
                return true;
            tpl = item.Parent;
        }

        return false;
    }

    private MongoId TopCategory(MongoId category)
    {
        while (World.Handbook.Categories.First(c => c.Id == category).ParentId is { } parent)
            category = parent;
        return category;
    }

    private static readonly MongoId[] SpecialClassesSold =
        [BaseClasses.PORTABLE_RANGE_FINDER, BaseClasses.COMPASS, BaseClasses.PLANTING_KITS, BaseClasses.REPAIR_KITS];

    private bool NotSoldByClass(HandbookItem entry)
        => DescendsFrom(entry.Id, BaseClasses.ARM_BAND) || DescendsFrom(entry.Id, BaseClasses.BUILT_IN_INSERTS)
            || DescendsFrom(entry.Id, BaseClasses.RANDOM_LOOT_CONTAINER) || DescendsFrom(entry.Id, BaseClasses.KEY)
            || TopCategory(entry.ParentId) == ArenaShopCatalog.SpecialEquipment
            && !SpecialClassesSold.Any(type => DescendsFrom(entry.Id, type));

    /// <summary>The handbook's items in the categories the shops name, those not sold by class aside.</summary>
    private HashSet<MongoId> InNamedCategories(params MongoId[] tops) => World.Handbook.Items
        .Where(e => World.Items.ContainsKey(e.Id) && !NotSoldByClass(e)
                    && (tops.Contains(TopCategory(e.ParentId)) || e.ParentId == ArenaShopCatalog.Rounds && tops.Contains(e.ParentId)))
        .Select(e => e.Id).ToHashSet();

    [SkippableFact]
    public void EveryItemOfTheNamedCategoriesIsSoldOrSkippedWithAReasonAndNothingElse()
    {
        NeedsDatabase();
        var expected = InNamedCategories(ArenaShopCatalog.Weapons, ArenaShopCatalog.WeaponParts, ArenaShopCatalog.Gear,
            ArenaShopCatalog.SpecialEquipment, ArenaShopCatalog.Rounds, ArenaShopCatalog.Medication, ArenaShopCatalog.Provisions);
        var sold = TraderByItem().Keys.ToHashSet();
        var skipped = Shops.Skipped.Select(s => s.Template).ToHashSet();

        Assert.Empty(sold.Intersect(skipped));
        Assert.Empty(expected.Except(sold).Except(skipped));
        Assert.Empty(sold.Union(skipped).Except(expected));
        Assert.True(sold.Count >= 2500, $"only {sold.Count} items sold"); // an empty build passes the set checks
    }

    [SkippableFact]
    public void NoKeyOrOpenablePackageIsSoldAndSpecialEquipmentIsOfTheFourKinds()
    {
        NeedsDatabase();
        var sold = TraderByItem().Keys.ToHashSet();
        var special = World.Handbook.Items
            .Where(e => World.Items.ContainsKey(e.Id) && TopCategory(e.ParentId) == ArenaShopCatalog.SpecialEquipment)
            .Select(e => e.Id).ToList();

        Assert.DoesNotContain(sold, tpl => DescendsFrom(tpl, BaseClasses.RANDOM_LOOT_CONTAINER));
        Assert.DoesNotContain(sold, tpl => DescendsFrom(tpl, BaseClasses.KEY));
        Assert.All(special.Where(sold.Contains), tpl => Assert.Contains(SpecialClassesSold, type => DescendsFrom(tpl, type)));
        Assert.All(SpecialClassesSold, type => Assert.Contains(special, tpl => sold.Contains(tpl) && DescendsFrom(tpl, type)));
        // The installed database has something for each rule to leave out.
        Assert.Contains(special, tpl => DescendsFrom(tpl, BaseClasses.KEY));
        Assert.Contains(World.Handbook.Items, e => TopCategory(e.ParentId) == ArenaShopCatalog.Gear
            && DescendsFrom(e.Id, BaseClasses.RANDOM_LOOT_CONTAINER));
    }

    [SkippableFact]
    public void MedicationAndProvisionsAreAtTherapistAndNothingElseIs()
    {
        NeedsDatabase();
        var medical = InNamedCategories(ArenaShopCatalog.Medication, ArenaShopCatalog.Provisions);

        foreach (var (item, trader) in TraderByItem())
            Assert.Equal(medical.Contains(item), trader == ArenaShopTraders.Therapist);
        Assert.All(Shops.Assorts.Values, assort => Assert.NotEmpty(assort.Items!));
    }

    [SkippableFact]
    public void NeitherArenasItemsNorABlacklistedOnesAreSold()
    {
        NeedsDatabase();
        var rows = AllRows().Select(i => i.Template).ToHashSet();

        Assert.DoesNotContain(new MongoId(ArenaTranslocatorItem.TemplateId), rows);
        Assert.DoesNotContain(new MongoId(ArenaMolotovItem.TemplateId), rows);
        Assert.NotEmpty(World.Blacklist);
        Assert.Empty(rows.Intersect(World.Blacklist));
        Assert.DoesNotContain(rows, tpl => ArenaTemplateExclusions.ExclusionSet(World.Excluded).Contains(tpl.ToString()));
        Assert.DoesNotContain(rows, tpl => ArenaTemplateExclusions.IsPlaceholderName(World.English.GetValueOrDefault($"{tpl} Name")));
        Assert.DoesNotContain(rows, tpl => string.IsNullOrEmpty(World.Items[tpl].Properties!.Prefab?.Path));
    }

    [SkippableFact]
    public void NoArmorComesWithPlatesAndEveryOneKeepsItsSoftInserts()
    {
        NeedsDatabase();
        var rows = AllRows();
        Assert.DoesNotContain(rows, row => PlateSlots.Contains(row.SlotId!.ToLowerInvariant()));

        var traderByItem = TraderByItem();
        var checkedInserts = 0;
        foreach (var preset in World.Presets.Values.Where(p => p.Encyclopedia is { } e && traderByItem.ContainsKey(e)))
        {
            var root = preset.Items.Single(i => i.ParentId == null);
            var inserts = preset.Items.Where(i => i.ParentId == root.Id.ToString()
                && SoftSlots.Contains(i.SlotId!.ToLowerInvariant())).Select(i => i.Template).ToList();
            var assort = Shops.Assorts[traderByItem[preset.Encyclopedia!.Value]];
            var sold = assort.Items!.Single(i => i.SlotId == "hideout" && i.Template == preset.Encyclopedia!.Value);
            var children = assort.Items!.Where(i => i.ParentId == sold.Id.ToString()).Select(i => i.Template).ToList();

            Assert.All(inserts, insert => Assert.Contains(insert, children));
            checkedInserts += inserts.Count;
        }

        Assert.True(checkedInserts >= 100, $"only {checkedInserts} soft inserts were checked");
    }

    [SkippableFact]
    public void ClassSixPlatesAreAtJaegerAndPraporSellsNoPlate()
    {
        NeedsDatabase();
        var plates = TraderByItem().Where(x => DescendsFrom(x.Key, BaseClasses.ARMOR_PLATE)).ToList();
        var classSix = plates.Where(x => World.Items[x.Key].Properties!.ArmorClass >= 6).ToList();

        Assert.NotEmpty(classSix);
        Assert.All(classSix, x => Assert.Equal(Traders.JAEGER, x.Value));
        Assert.DoesNotContain(plates, x => x.Value == Traders.PRAPOR);
        Assert.DoesNotContain(plates, x => x.Value == Traders.JAEGER && World.Items[x.Key].Properties!.ArmorClass < 6);
    }

    [SkippableFact]
    public void RoundsOfOneCalibreNeverGetWeakerFromOneTraderToTheNext()
    {
        NeedsDatabase();
        var traderByItem = TraderByItem();
        var rounds = InNamedCategories(ArenaShopCatalog.Rounds).Where(traderByItem.ContainsKey)
            .Select(tpl => (
                Caliber: World.Items[tpl].Properties!.Caliber,
                Tier: ArenaShopTraders.Tiers.ToList().IndexOf(traderByItem[tpl]),
                Score: ArenaAmmoScore.Of(World.Items[tpl].Properties!).Value))
            .ToList();

        Assert.True(rounds.Count >= 150, $"only {rounds.Count} rounds sold");
        foreach (var calibre in rounds.GroupBy(r => r.Caliber))
        {
            var byScore = calibre.OrderBy(r => r.Score).ThenBy(r => r.Tier).ToList();
            Assert.Equal(byScore.Select(r => r.Tier).OrderBy(t => t), byScore.Select(r => r.Tier));
        }
    }

    [SkippableFact]
    public void AWeaponIsSoldOnlyAsItsDefaultPreset()
    {
        NeedsDatabase();
        var withPreset = World.Presets.Values.Where(p => p.Encyclopedia is not null).Select(p => p.Encyclopedia!.Value).ToHashSet();
        var traderByItem = TraderByItem();
        var weapons = InNamedCategories(ArenaShopCatalog.Weapons).Where(w => DescendsFrom(w, BaseClasses.WEAPON)).ToList();

        Assert.True(weapons.Count(traderByItem.ContainsKey) >= 130);
        Assert.All(weapons.Where(w => !withPreset.Contains(w)), w => Assert.False(traderByItem.ContainsKey(w)));
        Assert.DoesNotContain(Shops.Skipped, s => s.Reason.StartsWith("broken-preset", StringComparison.Ordinal));
    }

    [SkippableFact]
    public void NoRowIdIsAPresetIdOrUsedTwice()
    {
        NeedsDatabase();
        var ids = AllRows().Select(i => i.Id).ToList();

        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.Empty(ids.Intersect(World.Presets.Keys));
    }

    [SkippableFact]
    public void TheBuiltShopsPassTheValidationThatPublishesThem()
    {
        NeedsDatabase();
        var traders = SessionEconomyShopInstalledDatabase.Traders().Select(entry => entry.Trader).ToList();
        Assert.NotEmpty(traders.SelectMany(t => t.QuestAssort.Values.SelectMany(rows => rows.Keys)));

        Assert.Null(ArenaShopValidation.Problem(Shops, World.Presets.Keys, traders));
    }

    [SkippableFact]
    public void EveryOfferCostsOneRoubleIsEndlessAndHasNoBuyRestriction()
    {
        NeedsDatabase();
        var checkedRoots = 0;
        foreach (var assort in Shops.Assorts.Values)
        {
            foreach (var root in assort.Items!.Where(i => i.ParentId == "hideout" || i.SlotId == "hideout"))
            {
                checkedRoots++;
                Assert.Equal("hideout", root.ParentId);
                Assert.Equal("hideout", root.SlotId);
                // SPT's purchase reads the root's Upd without a null check.
                Assert.NotNull(root.Upd);
                Assert.True(root.Upd.UnlimitedCount);
                Assert.Equal(9_999_999, root.Upd.StackObjectsCount);
                Assert.Null(root.Upd.BuyRestrictionMax);
                Assert.Null(root.Upd.BuyRestrictionCurrent);
                var price = Assert.Single(Assert.Single(assort.BarterScheme![root.Id]));
                Assert.Equal(1, price.Count);
                Assert.Equal(Money.ROUBLES, price.Template);
                Assert.Equal(1, assort.LoyalLevelItems![root.Id]);
            }
        }

        Assert.True(checkedRoots >= 2500, $"only {checkedRoots} offers were checked");
    }

    [SkippableFact]
    public async Task BothLoadStepsPublishTheShopsOfTheInstalledDatabase()
    {
        NeedsDatabase();
        using var start = new SessionEconomyLoadStart();
        start.Settings.Excluded = World.Excluded;
        foreach (var (id, preset) in World.Presets)
            start.Globals.ItemPresets[id] = preset;
        foreach (var (id, trader) in SessionEconomyShopInstalledDatabase.Traders())
            start.Table[id] = trader;
        var before = start.Shops();
        var requirements = start.Table.Keys.Where(id => id != Traders.REF).ToDictionary(id => id, start.DescribeTrader);
        var refLocks = start.Table[Traders.REF].QuestAssort.Values.Sum(rows => rows.Count);
        Assert.True(refLocks > 0);

        await start.Load(World.Builder());

        Assert.Empty(SessionEconomyTestLogger.Lines(start.PublishLogger, "Warning"));
        Assert.All(start.Table[Traders.REF].QuestAssort.Values, Assert.Empty);
        Assert.Equal(4, start.SptLoyaltyLevel(Traders.REF));
        Assert.All(requirements, pair => Assert.Equal(pair.Value, start.DescribeTrader(pair.Key)));
        Assert.Equal(ArenaShopsOutcome.Active, ArenaSessionEconomyOutcome.Shops);
        foreach (var id in ArenaShopTraders.All)
        {
            Assert.NotSame(before[id], start.Table[id].Assort);
            Assert.Equal(4711, start.Table[id].Assort.NextResupply);
        }
        Assert.Equal(Shops.Assorts.Values.Sum(a => a.Items!.Count),
            ArenaShopTraders.All.Sum(id => start.Table[id].Assort.Items!.Count));
        Assert.Equal(SessionEconomyLoadStart.Emptied, SessionEconomyLoadStart.Describe(start.Fence));
        Assert.True(start.JaegerUnlocked(SessionEconomyLoadStart.Owner));
    }

    [SkippableFact]
    public void BuildingChangesNothingInTheDatabaseAndSharesNothingWithIt()
    {
        NeedsDatabase();
        Assert.Equal(installed.Before, World.Database());

        // A purchase writes into a row's Upd: none may be an object the presets still hold.
        var presetObjects = World.Presets.Values.SelectMany(p => p.Items)
            .SelectMany(i => new object?[] { i, i.Upd }).Where(o => o != null).ToHashSet(ReferenceEqualityComparer.Instance);
        Assert.DoesNotContain(AllRows(), row => presetObjects.Contains(row) || row.Upd is { } upd && presetObjects.Contains(upd));
    }

    [SkippableFact]
    public void ABuildFromAShuffledDatabaseIsTheSame()
    {
        NeedsDatabase();
        var shuffled = SessionEconomyShopShuffle.Of(World, seed: 3);
        shuffled.HandbookHelper.GetTemplatePrice(shuffled.Handbook.Items[0].Id);

        Assert.Equal(SessionEconomyShopWorld.Text(Shops), SessionEconomyShopWorld.Text(shuffled.Build()));
    }
}
