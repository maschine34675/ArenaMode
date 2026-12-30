using ArenaMode.Server.SessionEconomy;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace ArenaMode.Tests;

/// <summary>A hand-made database for the shop builder: the item classes and handbook tree, and no items yet.</summary>
internal sealed class SessionEconomyShopSyntheticDatabase
{
    // The handbook categories of the items the tests add, by a short name.
    internal static readonly MongoId Rifles = Category(1), Melee = Category(2), Magazines = Category(3),
        Armor = Category(4), Rigs = Category(5), Plates = Category(6), Special = Category(7),
        Meds = Category(8), Food = Category(9), Barter = Category(10), Keys = Category(11), Packs = Category(12),
        BuiltIn = Category(13), Unknown = Category(14), Ammo = Category(15), InfoItems = Category(16),
        Tasks = Category(17), Maps = Category(18), Cash = Category(19);

    private static readonly MongoId InventoryBase = new("e0000000000000000000ffff");

    private int _next;

    public Dictionary<MongoId, TemplateItem> Items { get; } = new();
    public List<HandbookItem> Entries { get; } = [];
    public List<HandbookCategory> Categories { get; } = [];
    public Dictionary<MongoId, Preset> Presets { get; } = new();
    public Dictionary<string, string> English { get; } = new();

    public SessionEconomyShopSyntheticDatabase()
    {
        Node(BaseClasses.ITEM, default);
        foreach (var type in new[]
                 {
                     BaseClasses.WEAPON, BaseClasses.ARM_BAND, BaseClasses.ARMOR_PLATE, BaseClasses.AMMO,
                     BaseClasses.HEADWEAR, BaseClasses.VEST, BaseClasses.ARMOR, BaseClasses.AMMO_BOX, InventoryBase,
                     BaseClasses.SPEC_ITEM, BaseClasses.COMPASS, BaseClasses.PORTABLE_RANGE_FINDER,
                     BaseClasses.PLANTING_KITS, BaseClasses.REPAIR_KITS, BaseClasses.RADIO_TRANSMITTER,
                     BaseClasses.MULTITOOLS, BaseClasses.RANDOM_LOOT_CONTAINER, BaseClasses.KEY,
                 })
            Node(type, BaseClasses.ITEM);
        Node(BaseClasses.BUILT_IN_INSERTS, BaseClasses.ARMOR_PLATE);
        Node(BaseClasses.KEY_MECHANICAL, BaseClasses.KEY);
        Node(BaseClasses.KEYCARD, BaseClasses.KEY);

        foreach (var (category, top) in new[]
                 {
                     (Rifles, ArenaShopCatalog.Weapons), (Melee, ArenaShopCatalog.Weapons),
                     (Magazines, ArenaShopCatalog.WeaponParts), (Armor, ArenaShopCatalog.Gear),
                     (Rigs, ArenaShopCatalog.Gear), (Plates, ArenaShopCatalog.Gear),
                     (Special, ArenaShopCatalog.SpecialEquipment), (Meds, ArenaShopCatalog.Medication),
                     (Food, ArenaShopCatalog.Provisions), (Ammo, Category(100)), (ArenaShopCatalog.Rounds, Category(100)),
                     (Packs, Category(100)), (Barter, Category(101)), (Keys, Category(102)),
                     (BuiltIn, Category(103)), (Unknown, Category(104)), (InfoItems, Category(105)),
                     (Tasks, Category(106)), (Maps, Category(107)), (Cash, Category(108)),
                 })
        {
            Categories.Add(new HandbookCategory { Id = category, ParentId = top, Icon = "", Color = "", Order = "" });
            if (Categories.All(c => c.Id != top))
                Categories.Add(new HandbookCategory { Id = top, Icon = "", Color = "", Order = "" });
        }
    }

    private static MongoId Category(int n) => new($"c{n:x23}");

    private void Node(MongoId id, MongoId parent)
        => Items[id] = new TemplateItem { Id = id, Parent = parent, Type = "Node", Name = "node", Properties = new() };

    /// <summary>An item template, with a handbook entry unless <paramref name="category"/> is null.</summary>
    public TemplateItem Add(MongoId? category, double? price = 100, MongoId? type = null, MongoId? id = null,
        string model = "model.bundle", int? stack = 1, string? englishName = null, IEnumerable<Slot>? slots = null,
        TemplateItemProperties? properties = null)
    {
        var tpl = id ?? new MongoId($"d{++_next:x23}");
        var props = properties ?? new TemplateItemProperties();
        props.Prefab = new Prefab { Path = model, Rcid = "" };
        props.StackMaxSize = stack;
        props.Slots ??= slots ?? [];
        var item = new TemplateItem { Id = tpl, Parent = type ?? InventoryBase, Type = "Item", Name = "item_" + tpl, Properties = props };
        Items[tpl] = item;
        if (category is { } c)
            Entries.Add(new HandbookItem { Id = tpl, ParentId = c, Price = price });
        English[$"{tpl} Name"] = englishName ?? "Item " + tpl;
        return item;
    }

    public static Slot Slot(string name, bool required = false, bool locked = false) => new()
    {
        Name = name,
        Required = required,
        Properties = new SlotProperties { Filters = [new SlotFilter { Locked = locked }] },
    };

    public TemplateItem Round(double price, int penetration, double damage, string caliber = "c1", double? pellets = null)
        => Add(ArenaShopCatalog.Rounds, price, BaseClasses.AMMO, stack: 60, properties: new TemplateItemProperties
        {
            PenetrationPower = penetration, Damage = damage, Caliber = caliber, ProjectileCount = pellets,
        });

    /// <summary>A default preset of <paramref name="root"/> with the parts as its children, by slot name.</summary>
    public Preset Default(TemplateItem root, params (string Slot, TemplateItem Item)[] parts)
    {
        var rootRow = PresetRow(root, null, null);
        var items = new List<Item> { rootRow };
        items.AddRange(parts.Select(p => PresetRow(p.Item, rootRow.Id, p.Slot)));
        return Preset(root.Id, items);
    }

    public Item PresetRow(TemplateItem template, MongoId? parent, string? slot) => new()
    {
        Id = new MongoId($"a{++_next:x23}"), Template = template.Id, ParentId = parent?.ToString(), SlotId = slot,
    };

    public Preset Preset(MongoId encyclopedia, List<Item> items)
    {
        var preset = new Preset
        {
            Id = new MongoId($"f{++_next:x23}"), Name = "preset", Parent = items[0].Id,
            Items = items, Encyclopedia = encyclopedia,
        };
        Presets[preset.Id] = preset;
        return preset;
    }

    public SessionEconomyShopWorld World(params string[] excluded) => new()
    {
        Items = Items,
        Handbook = new HandbookBase { Items = Entries, Categories = Categories },
        Presets = Presets,
        English = English,
        Excluded = [.. excluded],
    };
}
