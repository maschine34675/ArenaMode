using System.Security.Cryptography;
using System.Text;
using ArenaMode.Server.SessionEconomy;
using ArenaMode.Shared;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using static ArenaMode.Tests.SessionEconomyShopSyntheticDatabase;

namespace ArenaMode.Tests;

/// <summary>
/// The shop builder on hand-made items: one item per rule, so a rule that goes missing changes exactly the
/// line that names it.
/// </summary>
public sealed class SessionEconomyShopBuilderTests
{
    private static List<Item> Roots(ArenaShopSet shops, MongoId? trader = null)
        => shops.Assorts.Where(a => trader == null || a.Key == trader)
            .SelectMany(a => a.Value.Items!.Where(i => i.SlotId == "hideout")).ToList();

    private static HashSet<MongoId> Sold(ArenaShopSet shops) => Roots(shops).Select(i => i.Template).ToHashSet();

    private static string Reason(ArenaShopSet shops, TemplateItem item)
        => Assert.Single(shops.Skipped, s => s.Template == item.Id).Reason;

    /// <summary>The offer of an item: its root and everything below it.</summary>
    private static (MongoId Trader, List<Item> Rows) Offer(ArenaShopSet shops, TemplateItem item)
    {
        var (trader, assort) = Assert.Single(shops.Assorts, a => a.Value.Items!.Any(i => i.SlotId == "hideout" && i.Template == item.Id));
        var rows = new List<Item> { assort.Items!.Single(i => i.SlotId == "hideout" && i.Template == item.Id) };
        for (var index = 0; index < rows.Count; index++)
            rows.AddRange(assort.Items!.Where(i => i.ParentId == rows[index].Id.ToString()));
        return (trader, rows);
    }

    [Fact]
    public void OnlyTheNamedCategoriesAreSoldAndMedicationAndProvisionsOnlyByTherapist()
    {
        var db = new SessionEconomyShopSyntheticDatabase();
        var tiered = new[] { db.Add(Rifles), db.Add(Melee), db.Add(Magazines), db.Add(Armor),
            db.Add(Special, type: BaseClasses.COMPASS), db.Round(10, 1, 1) };
        var therapist = new[] { db.Add(Meds), db.Add(Food) };
        var unsold = new[]
        {
            db.Add(Barter), db.Add(Keys), db.Add(InfoItems), db.Add(Tasks), db.Add(Maps), db.Add(Cash), db.Add(Unknown),
            db.Add(Packs), db.Add(Ammo), db.Add(BuiltIn),
            db.Add(ArenaShopCatalog.Rounds, type: BaseClasses.AMMO_BOX), // a pack filed as rounds
            db.Add(Special, type: BaseClasses.AMMO_BOX),
            db.Add(Plates, type: BaseClasses.BUILT_IN_INSERTS), // loose built-in insert filed as gear
            db.Add(Rigs, type: BaseClasses.ARM_BAND),
        };
        db.Add(null); // not in the handbook

        var shops = db.World().Build();

        Assert.Equal(tiered.Select(i => i.Id).ToHashSet(),
            ArenaShopTraders.Tiers.SelectMany(t => Roots(shops, t)).Select(i => i.Template).ToHashSet());
        Assert.Equal(therapist.Select(i => i.Id).ToHashSet(), Roots(shops, ArenaShopTraders.Therapist).Select(i => i.Template).ToHashSet());
        Assert.Empty(shops.Skipped);
        Assert.DoesNotContain(unsold, i => Sold(shops).Contains(i.Id));
    }

    [Fact]
    public void SpecialEquipmentIsSoldOnlyAsARangefinderCompassTripwireKitOrRepairKit()
    {
        var db = new SessionEconomyShopSyntheticDatabase();
        var sold = new[]
        {
            db.Add(Special, type: BaseClasses.PORTABLE_RANGE_FINDER), db.Add(Special, type: BaseClasses.COMPASS),
            db.Add(Special, type: BaseClasses.PLANTING_KITS), db.Add(Special, type: BaseClasses.REPAIR_KITS),
        };
        // A marker, jammer, camera or charge is a plain special item; a mod's quest item can be anything.
        db.Add(Special, type: BaseClasses.SPEC_ITEM);
        db.Add(Special, type: BaseClasses.RADIO_TRANSMITTER);
        db.Add(Special, type: BaseClasses.MULTITOOLS);
        db.Add(Special);

        var shops = db.World().Build();

        Assert.Equal(sold.Select(i => i.Id).ToHashSet(), Sold(shops));
        Assert.Empty(shops.Skipped); // left out by class, like an armband
    }

    [Fact]
    public void AnOpenablePackageIsNotSoldWhereverItIsFiled()
    {
        var db = new SessionEconomyShopSyntheticDatabase();
        var control = db.Add(Rigs);
        foreach (var category in new[] { Rigs, Meds, Food, Magazines, Special, ArenaShopCatalog.Rounds })
            db.Add(category, type: BaseClasses.RANDOM_LOOT_CONTAINER); // a Christmas gift is filed under Gear

        var shops = db.World().Build();

        Assert.Equal([control.Id], Sold(shops));
        Assert.Empty(shops.Skipped);
    }

    [Fact]
    public void AKeyOrKeycardIsNotSoldWhereverItIsFiled()
    {
        var db = new SessionEconomyShopSyntheticDatabase();
        var control = db.Add(Rigs);
        foreach (var category in new[] { Rigs, Meds, Magazines, Special, ArenaShopCatalog.Rounds })
        foreach (var type in new[] { BaseClasses.KEY, BaseClasses.KEY_MECHANICAL, BaseClasses.KEYCARD })
            db.Add(category, type: type); // the valve handwheel is a key filed under Special equipment

        var shops = db.World().Build();

        Assert.Equal([control.Id], Sold(shops));
        Assert.Empty(shops.Skipped);
    }

    [Fact]
    public void EveryExclusionSkipsTheItemAndSaysWhich()
    {
        var db = new SessionEconomyShopSyntheticDatabase();
        var sold = db.Add(Meds);
        var fleaRestricted = db.Add(Meds, properties: new TemplateItemProperties { CanSellOnRagfair = false });
        var blacklisted = db.Add(Meds);
        var configured = db.Add(Meds);
        // Of a sold kind, so that the exclusion is what leaves it out.
        var translocator = db.Add(Special, type: BaseClasses.COMPASS, id: new MongoId(ArenaTranslocatorItem.TemplateId));
        var placeholder = db.Add(Meds, englishName: "!!!DO_NOT_USE!!!23x75mm");
        var noModel = db.Add(Meds, model: "");
        var noStack = db.Add(Meds, stack: null);
        var emptyStack = db.Add(Meds, stack: 0);
        var world = db.World(" " + configured.Id + " ");
        world.Blacklist.Add(blacklisted.Id);

        var shops = world.Build();

        Assert.Equal([sold.Id, fleaRestricted.Id], Roots(shops).Select(i => i.Template).ToHashSet());
        Assert.Equal("blacklisted", Reason(shops, blacklisted));
        Assert.Equal("excluded-template", Reason(shops, configured));
        Assert.Equal("excluded-template", Reason(shops, translocator));
        Assert.Equal("placeholder-name", Reason(shops, placeholder));
        Assert.Equal("no-model", Reason(shops, noModel));
        Assert.Equal("no-stack-size", Reason(shops, noStack));
        Assert.Equal("no-stack-size", Reason(shops, emptyStack));
    }

    // Both ways a mod blacklists an item after SPT's service was built.
    [Fact]
    public void AnItemBlacklistedAfterSptsServiceWasBuiltIsNotSold()
    {
        var db = new SessionEconomyShopSyntheticDatabase();
        var sold = db.Add(Meds);
        var toTheList = db.Add(Meds);
        var throughTheApi = db.Add(Meds);
        var world = db.World();
        var builder = world.Builder();
        world.Blacklist.Add(toTheList.Id); // the configured list itself, as a content mod writes it
        world.Filter!.AddItemToBlacklistCache([throughTheApi.Id]);

        var shops = builder.Build(new ArenaShopRequest(world.Excluded));

        Assert.Equal([sold.Id], Roots(shops).Select(i => i.Template).ToArray());
        Assert.Equal("blacklisted", Reason(shops, toTheList));
        Assert.Equal("blacklisted", Reason(shops, throughTheApi));
    }

    [Fact]
    public void ACopyThatKeptTheOtherItemsIdIsNotSold()
    {
        var db = new SessionEconomyShopSyntheticDatabase();
        var original = db.Add(Meds);
        var key = new MongoId("e1000000000000000000000a");
        db.Items[key] = original; // stored under a new key, the Id left as it was
        db.Entries.Add(new HandbookItem { Id = key, ParentId = Meds, Price = 100 });

        var shops = db.World().Build();

        Assert.Equal([original.Id], Roots(shops).Select(i => i.Template).ToArray());
        Assert.Equal("id-mismatch", Assert.Single(shops.Skipped, s => s.Template == key).Reason);
    }

    [Fact]
    public void ACopyInACategoryNoShopSellsIsNotLoggedAsSkipped()
    {
        var db = new SessionEconomyShopSyntheticDatabase();
        var original = db.Add(Barter);
        var key = new MongoId("e1000000000000000000000a");
        db.Items[key] = original; // stored under a new key, the Id left as it was
        db.Entries.Add(new HandbookItem { Id = key, ParentId = Barter, Price = 100 });

        var shops = db.World().Build();

        Assert.Empty(shops.Skipped);
    }

    [Fact]
    public void APresetWithAPartThatKeptAnotherItemsIdIsSkippedWhole()
    {
        var db = new SessionEconomyShopSyntheticDatabase();
        var clean = db.Add(Magazines);
        var listed = db.Add(Magazines);
        // Each under the other's key, so SPT can still tell the class of both keys.
        (db.Items[listed.Id], db.Items[clean.Id]) = (clean, listed);
        var rifle = db.Add(Rifles, type: BaseClasses.WEAPON, slots: [Slot("mod_sight")]);
        db.Default(rifle, ("mod_sight", listed)); // the listed key, which now answers with the clean item's Id
        var world = db.World();
        world.Blacklist.Add(listed.Id);

        var shops = world.Build();

        Assert.DoesNotContain(rifle.Id, Sold(shops));
        Assert.Equal("part-id-mismatch", Reason(shops, rifle));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OfTwoDefaultPresetsTheFirstUsableByIdIsSold(bool reversed)
    {
        var db = new SessionEconomyShopSyntheticDatabase();
        var barrel = db.Add(Magazines);
        var first = db.Add(Magazines);
        var second = db.Add(Magazines);
        var rifle = db.Add(Rifles, type: BaseClasses.WEAPON, slots: [Slot("mod_barrel", required: true), Slot("mod_sight")]);
        var replaced = db.Add(Rifles, type: BaseClasses.WEAPON, slots: [Slot("mod_barrel", required: true)]);
        db.Default(rifle, ("mod_barrel", barrel), ("mod_sight", first)); // the lower preset id
        db.Default(rifle, ("mod_barrel", barrel), ("mod_sight", second));
        db.Default(replaced); // left behind without the now required barrel, and the lower id
        db.Default(replaced, ("mod_barrel", barrel));
        var world = db.World();
        if (reversed)
        {
            var presets = db.Presets.Reverse().ToList();
            db.Presets.Clear();
            foreach (var (id, preset) in presets)
                db.Presets[id] = preset;
        }

        var shops = world.Build();

        Assert.Equal([rifle.Id, barrel.Id, first.Id], Offer(shops, rifle).Rows.Select(i => i.Template).ToArray());
        Assert.Equal([replaced.Id, barrel.Id], Offer(shops, replaced).Rows.Select(i => i.Template).ToArray());
    }

    [Fact]
    public void ABrokenGearPresetCostsThatItemOnly()
    {
        var db = new SessionEconomyShopSyntheticDatabase();
        var soft = db.Add(null, type: BaseClasses.BUILT_IN_INSERTS);
        var other = db.Add(Meds);
        var vest = db.Add(Armor, type: BaseClasses.ARMOR, slots:
            [Slot("Soft_armor_front", required: true, locked: true), Slot("Soft_armor_back", required: true, locked: true)]);
        db.Default(vest, ("Soft_armor_front", soft));

        var shops = db.World().Build();

        Assert.Equal($"broken-preset:required-empty:Soft_armor_back on {vest.Id}", Reason(shops, vest));
        Assert.Equal([other.Id], Roots(shops).Select(i => i.Template).ToArray());
    }

    [Fact]
    public void AnItemWithoutHandbookEntryIsNotSoldAndTheMolotovHasNone()
    {
        var db = new SessionEconomyShopSyntheticDatabase();
        db.Add(Melee);
        var molotov = db.Add(null, id: new MongoId(ArenaMolotovItem.TemplateId), englishName: ArenaMolotovItem.Name);

        var shops = db.World().Build();

        Assert.DoesNotContain(molotov.Id, Sold(shops));
    }

    [Fact]
    public void AWeaponIsItsDefaultPresetAndWithoutOneIsNotSold()
    {
        var db = new SessionEconomyShopSyntheticDatabase();
        var barrel = db.Add(Magazines);
        var sight = db.Add(Magazines);
        var rifle = db.Add(Rifles, type: BaseClasses.WEAPON, slots: [Slot("mod_barrel", required: true), Slot("mod_sight")]);
        var bare = db.Add(Rifles, type: BaseClasses.WEAPON);
        var broken = db.Add(Rifles, type: BaseClasses.WEAPON, slots: [Slot("mod_barrel", required: true)]);
        db.Default(rifle, ("mod_sight", sight), ("mod_barrel", barrel));
        db.Default(broken);

        var shops = db.World().Build();
        var (_, rows) = Offer(shops, rifle);

        Assert.Equal([rifle.Id, barrel.Id, sight.Id], rows.Select(i => i.Template).ToArray());
        Assert.Equal(["mod_barrel", "mod_sight"], rows.Skip(1).Select(i => i.SlotId!).ToArray());
        Assert.All(rows.Skip(1), part => Assert.Equal(rows[0].Id.ToString(), part.ParentId));
        Assert.Equal("no-default-preset", Reason(shops, bare));
        Assert.Equal($"broken-preset:required-empty:mod_barrel on {broken.Id}", Reason(shops, broken));
        Assert.DoesNotContain(bare.Id, Sold(shops));
        Assert.DoesNotContain(broken.Id, Sold(shops));
    }

    [Fact]
    public void GearLosesItsPlatesKeepsItsSoftInsertsAndNeedsAPresetOnlyForRequiredOrLockedSlots()
    {
        var db = new SessionEconomyShopSyntheticDatabase();
        var soft = db.Add(null, type: BaseClasses.BUILT_IN_INSERTS); // vanilla soft inserts can lack an entry
        var front = db.Add(Plates, type: BaseClasses.ARMOR_PLATE);
        var vest = db.Add(Armor, type: BaseClasses.ARMOR, slots:
            [Slot("Soft_armor_front", required: true, locked: true), Slot("Front_plate"), Slot("back_plate")]);
        db.Default(vest, ("Soft_armor_front", soft), ("Front_plate", front), ("back_plate", front));
        var requiredNoPreset = db.Add(Armor, type: BaseClasses.ARMOR, slots: [Slot("helmet_top", required: true)]);
        var lockedNoPreset = db.Add(Rigs, slots: [Slot("helmet_top", locked: true)]);
        var plainNoPreset = db.Add(Rigs, slots: [Slot("mod_front")]);

        var shops = db.World().Build();
        var (_, rows) = Offer(shops, vest);

        Assert.Equal([vest.Id, soft.Id], rows.Select(i => i.Template).ToArray());
        Assert.Equal("Soft_armor_front", rows[1].SlotId);
        Assert.Equal("no-default-preset", Reason(shops, requiredNoPreset));
        Assert.Equal("no-default-preset", Reason(shops, lockedNoPreset));
        Assert.Equal(plainNoPreset.Id, Assert.Single(Offer(shops, plainNoPreset).Rows).Template);
        // The loose plate is for sale on its own.
        Assert.Contains(front.Id, Sold(shops));
        Assert.DoesNotContain(soft.Id, Sold(shops));
    }

    [Fact]
    public void APresetWithAnExcludedPartIsSkippedWholeButAnExcludedPlateIsJustNotIncluded()
    {
        var db = new SessionEconomyShopSyntheticDatabase();
        var badPart = db.Add(Magazines, englishName: "Sight DO NOT USE");
        var listed = db.Add(Magazines);
        var unlisted = db.Add(null);
        var badPlate = db.Add(Plates, type: BaseClasses.ARMOR_PLATE);
        var withBadPart = db.Add(Rifles, type: BaseClasses.WEAPON, slots: [Slot("mod_sight")]);
        var withListed = db.Add(Rifles, type: BaseClasses.WEAPON, slots: [Slot("mod_sight")]);
        var withUnlisted = db.Add(Rifles, type: BaseClasses.WEAPON, slots: [Slot("mod_sight")]);
        var vest = db.Add(Armor, type: BaseClasses.ARMOR, slots: [Slot("front_plate")]);
        db.Default(withBadPart, ("mod_sight", badPart));
        db.Default(withListed, ("mod_sight", listed));
        db.Default(withUnlisted, ("mod_sight", unlisted));
        db.Default(vest, ("front_plate", badPlate));
        var world = db.World();
        world.Blacklist.Add(listed.Id);
        world.Blacklist.Add(badPlate.Id);

        var shops = world.Build();

        Assert.Equal("part-placeholder-name", Reason(shops, withBadPart));
        Assert.Equal("part-blacklisted", Reason(shops, withListed));
        Assert.Equal("part-no-handbook-entry", Reason(shops, withUnlisted));
        Assert.Single(Offer(shops, vest).Rows);
    }

    [Fact]
    public void ARowCostsOneRoubleIsEndlessAndHasNoBuyRestriction()
    {
        var db = new SessionEconomyShopSyntheticDatabase();
        var part = db.Add(Magazines);
        var rifle = db.Add(Rifles, type: BaseClasses.WEAPON, slots: [Slot("mod_magazine")]);
        var preset = db.Default(rifle, ("mod_magazine", part));
        preset.Items[0].Upd = new Upd
        {
            Repairable = new UpdRepairable { Durability = 90, MaxDurability = 100 },
            BuyRestrictionMax = 1, BuyRestrictionCurrent = 1, StackObjectsCount = 1,
        };
        preset.Items[1].Upd = new Upd { StackObjectsCount = 3 };

        var shops = db.World().Build();
        var (trader, rows) = Offer(shops, rifle);
        var root = rows[0];

        Assert.Equal("hideout", root.ParentId);
        Assert.True(root.Upd!.UnlimitedCount);
        Assert.Equal(9_999_999, root.Upd.StackObjectsCount);
        Assert.Null(root.Upd.BuyRestrictionMax);
        Assert.Null(root.Upd.BuyRestrictionCurrent);
        Assert.Equal(90, root.Upd.Repairable!.Durability);
        Assert.Equal(3, rows[1].Upd!.StackObjectsCount); // a part keeps its own count
        var scheme = Assert.Single(Assert.Single(shops.Assorts[trader].BarterScheme![root.Id]));
        Assert.Equal(1, scheme.Count);
        Assert.Equal(Money.ROUBLES, scheme.Template);
        Assert.Equal(1, shops.Assorts[trader].LoyalLevelItems![root.Id]);
        // One price per offer and none for the parts inside it.
        Assert.Equal(Roots(shops, trader).Select(i => i.Id).ToHashSet(), shops.Assorts[trader].BarterScheme!.Keys.ToHashSet());
    }

    [Fact]
    public void RowIdsAreTheHashOfTraderTemplateAndPosition()
    {
        var db = new SessionEconomyShopSyntheticDatabase();
        var part = db.Add(Magazines);
        var rifle = db.Add(Rifles, type: BaseClasses.WEAPON, slots: [Slot("mod_magazine")]);
        var preset = db.Default(rifle, ("mod_magazine", part));

        var (trader, rows) = Offer(db.World().Build(), rifle);

        for (var index = 0; index < rows.Count; index++)
        {
            var hash = SHA1.HashData(Encoding.UTF8.GetBytes($"{trader}|{rifle.Id}|{index}"));
            Assert.Equal(Convert.ToHexString(hash, 0, 12).ToLowerInvariant(), rows[index].Id.ToString());
        }

        // A root with a preset's id would be sold on the flea as that preset, plates and all.
        Assert.DoesNotContain(rows, row => row.Id == preset.Id);
    }

    [Fact]
    public void RoundsRankByScoreWithinTheirCalibre()
    {
        var db = new SessionEconomyShopSyntheticDatabase();
        // Ascending by score: slug 62.5, armour piercing 71, buckshot 82. By penetration alone or by price the
        // buckshot would be last or first.
        var slug = db.Round(300, 20, 90);
        var piercing = db.Round(200, 33, 20);
        var buckshot = db.Round(100, 1, 40, pellets: 8);
        // Another calibre, stronger than all of the above.
        var other = new[] { db.Round(1, 60, 100, "c2"), db.Round(2, 70, 100, "c2") };

        var shops = db.World().Build();

        Assert.Equal(ArenaShopTraders.Tiers[0], Offer(shops, slug).Trader);
        Assert.Equal(ArenaShopTraders.Tiers[3], Offer(shops, piercing).Trader);
        Assert.Equal(ArenaShopTraders.Tiers[5], Offer(shops, buckshot).Trader);
        Assert.Equal(ArenaShopTraders.Tiers[0], Offer(shops, other[0]).Trader);
        Assert.Equal(ArenaShopTraders.Tiers[5], Offer(shops, other[1]).Trader);
    }

    [Fact]
    public void AGroupIsAHandbookSubCategoryAndALoneItemRanksInItsTopCategory()
    {
        var db = new SessionEconomyShopSyntheticDatabase();
        var rifles = Enumerable.Range(1, 6).Select(i => db.Add(Rifles, price: i * 100)).ToList();
        // The only melee weapon: among the seven weapons it is the strongest.
        var melee = db.Add(Melee, price: 10_000);
        // Another top category, far dearer: neither part of the rifles' group nor of the melee weapon's pool.
        var magazines = new[] { db.Add(Magazines, price: 90_000), db.Add(Magazines, price: 80_000) };

        var shops = db.World().Build();

        Assert.Equal(ArenaShopTraders.Tiers, rifles.Select(r => Offer(shops, r).Trader));
        Assert.Equal(ArenaShopTraders.Tiers[5], Offer(shops, melee).Trader);
        Assert.Equal(ArenaShopTraders.Tiers[5], Offer(shops, magazines[0]).Trader);
        Assert.Equal(ArenaShopTraders.Tiers[0], Offer(shops, magazines[1]).Trader);
    }

    [Fact]
    public void ABundleIsRankedByThePriceOfAllItsParts()
    {
        var db = new SessionEconomyShopSyntheticDatabase();
        var cheapPart = db.Add(Magazines, price: 1);
        var dearPart = db.Add(Magazines, price: 10_000);
        var dearRoot = db.Add(Rifles, price: 500, type: BaseClasses.WEAPON, slots: [Slot("mod_magazine")]);
        var cheapRoot = db.Add(Rifles, price: 100, type: BaseClasses.WEAPON, slots: [Slot("mod_magazine")]);
        db.Default(dearRoot, ("mod_magazine", cheapPart));
        db.Default(cheapRoot, ("mod_magazine", dearPart));

        var shops = db.World().Build();

        Assert.Equal(ArenaShopTraders.Tiers[0], Offer(shops, dearRoot).Trader);
        Assert.Equal(ArenaShopTraders.Tiers[5], Offer(shops, cheapRoot).Trader);
    }

    [Fact]
    public void AnItemGivenNoPriceAfterSptsCacheWasFilledThrowsNowhereAfterTheBuild()
    {
        var db = new SessionEconomyShopSyntheticDatabase();
        var first = db.Add(Meds);
        var world = db.World();
        world.HandbookHelper.GetTemplatePrice(first.Id); // SPT fills its cache before the shops are built
        var late = db.Add(Meds, price: null);

        var shops = world.Build();

        Assert.Contains(late.Id, Sold(shops));
        Assert.Equal(0, world.HandbookHelper.GetTemplatePrice(late.Id));
    }

    private static SessionEconomyShopSyntheticDatabase Mixed()
    {
        var db = new SessionEconomyShopSyntheticDatabase();
        var soft = db.Add(null, type: BaseClasses.BUILT_IN_INSERTS);
        for (var i = 0; i < 8; i++)
        {
            db.Add(Meds, price: 10);
            db.Add(Melee, price: 50); // ties
            db.Round(10, i % 3, 20);
            db.Add(Plates, price: 100, type: BaseClasses.ARMOR_PLATE);
            var vest = db.Add(Armor, price: 100 + i, type: BaseClasses.ARMOR,
                slots: [Slot("Soft_armor_front"), Slot("Soft_armor_back")]);
            db.Default(vest, ("Soft_armor_front", soft), ("Soft_armor_back", soft));
        }

        return db;
    }

    [Fact]
    public void TwoBuildsAreEqualAndSoIsOneFromAShuffledDatabase()
    {
        var db = Mixed();
        var world = db.World();
        var first = SessionEconomyShopWorld.Text(world.Build());
        Assert.Equal(first, SessionEconomyShopWorld.Text(world.Build()));

        var shuffled = SessionEconomyShopShuffle.Of(world, seed: 7);

        Assert.Equal(first, SessionEconomyShopWorld.Text(shuffled.Build()));
    }

    [Fact]
    public void BuildingChangesNothingAndSharesNothingWithTheDatabase()
    {
        var db = Mixed();
        var world = db.World();
        world.HandbookHelper.GetTemplatePrice(db.Entries[0].Id);
        var before = world.Database();

        var shops = world.Build();
        Assert.Equal(before, world.Database());

        foreach (var row in shops.Assorts.Values.SelectMany(a => a.Items!))
        {
            row.Upd ??= new Upd();
            row.Upd.StackObjectsCount = 1;
            row.SlotId = "changed";
        }

        Assert.Equal(before, world.Database());
    }
}
