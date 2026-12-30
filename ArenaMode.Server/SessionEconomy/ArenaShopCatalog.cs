using ArenaMode.Shared;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Services.Items;

namespace ArenaMode.Server.SessionEconomy;

/// <summary>Which of the Arena shops' rules apply to an item, by its handbook category.</summary>
internal enum ArenaShopSection
{
    /// <summary>No shop sells it.</summary>
    None,

    /// <summary>Therapist: medication and provisions, outside the tiers.</summary>
    Therapist,

    /// <summary>The tier traders: weapons, weapon parts and special equipment.</summary>
    Tiered,

    /// <summary>The tier traders, sold as a default preset without its plates.</summary>
    Gear,

    /// <summary>The tier traders, ranked by ammunition score.</summary>
    Rounds,
}

/// <summary>
/// What the Arena shops sell, and what they never sell. One per build: it holds the handbook's category tree
/// and the English names of that moment.
/// </summary>
/// <param name="categories">Handbook category to parent category.</param>
/// <param name="itemHelper">SPT's item classes.</param>
/// <param name="itemFilter">SPT's blacklist.</param>
/// <param name="excluded">The exclusion set (<see cref="ArenaTemplateExclusions.ExclusionSet"/>).</param>
/// <param name="english">The English global locale, for the placeholder marker. Read only: SPT's own table.</param>
internal sealed class ArenaShopCatalog(
    IReadOnlyDictionary<MongoId, MongoId?> categories,
    ItemHelper itemHelper,
    ItemFilterService itemFilter,
    IReadOnlySet<string> excluded,
    IReadOnlyDictionary<string, string> english)
{
    // SPT has no constants for the handbook's category ids.
    internal static readonly MongoId Weapons = new("5b5f78dc86f77409407a7f8e");
    internal static readonly MongoId WeaponParts = new("5b5f71a686f77447ed5636ab");
    internal static readonly MongoId Gear = new("5b47574386f77428ca22b33f");
    internal static readonly MongoId SpecialEquipment = new("5b47574386f77428ca22b345");
    internal static readonly MongoId Medication = new("5b47574386f77428ca22b344");
    internal static readonly MongoId Provisions = new("5b47574386f77428ca22b340");
    internal static readonly MongoId Rounds = new("5b47574386f77428ca22b33b");

    /// <summary>
    /// Which rules the item of this handbook category falls under. Only the categories named here are sold:
    /// a category the rules do not know, a content mod's own included, is not. Loose built-in inserts,
    /// armbands, ammunition packs, openable packages, keys and keycards are not sold wherever a mod files them;
    /// of special equipment only the kinds of <see cref="IsSoldSpecialEquipment"/> are sold; rounds are the
    /// Rounds category alone.
    /// </summary>
    internal ArenaShopSection Section(MongoId template, MongoId category)
    {
        if (itemHelper.IsOfBaseclass(template, BaseClasses.BUILT_IN_INSERTS))
            return ArenaShopSection.None;
        if (itemHelper.IsOfBaseclass(template, BaseClasses.ARM_BAND))
            return ArenaShopSection.None;
        if (itemHelper.IsOfBaseclass(template, BaseClasses.AMMO_BOX))
            return ArenaShopSection.None;
        // Christmas gifts and the pumpkin: opening one hands out random items past every rule of these shops.
        if (itemHelper.IsOfBaseclass(template, BaseClasses.RANDOM_LOOT_CONTAINER))
            return ArenaShopSection.None;
        // Keys and keycards. The handbook files the valve handwheel, a key, under Special equipment.
        if (itemHelper.IsOfBaseclass(template, BaseClasses.KEY))
            return ArenaShopSection.None;
        if (category == Rounds)
            return ArenaShopSection.Rounds;

        var top = Top(category);
        if (top == Medication || top == Provisions)
            return ArenaShopSection.Therapist;
        if (top == Gear)
            return ArenaShopSection.Gear;
        if (top == SpecialEquipment && !IsSoldSpecialEquipment(template))
            return ArenaShopSection.None;
        return top == Weapons || top == WeaponParts || top == SpecialEquipment
            ? ArenaShopSection.Tiered
            : ArenaShopSection.None;
    }

    // An allow-list: the other special items (markers, jammers, cameras, charges, the radio transmitter, the
    // amulet, the multitool) each serve one quest, map or event, and content mods file their quest items there.
    private bool IsSoldSpecialEquipment(MongoId template)
        => itemHelper.IsOfBaseclass(template, BaseClasses.PORTABLE_RANGE_FINDER)
            || itemHelper.IsOfBaseclass(template, BaseClasses.COMPASS)
            || itemHelper.IsOfBaseclass(template, BaseClasses.PLANTING_KITS) // the tripwire kit
            || itemHelper.IsOfBaseclass(template, BaseClasses.REPAIR_KITS);

    /// <summary>The top handbook category above <paramref name="category"/>.</summary>
    internal MongoId Top(MongoId category)
    {
        var seen = new HashSet<MongoId>();
        while (seen.Add(category) && categories.TryGetValue(category, out var parent) && parent is { IsEmpty: false } up)
            category = up;
        return category;
    }

    /// <summary>
    /// Why no shop may hand this template out, on its own or inside a preset, or null. Flea restrictions
    /// (CanSellOnRagfair) are not a reason: they are about what players may list.
    /// </summary>
    internal string? Exclusion(TemplateItem template)
    {
        var name = english.TryGetValue($"{template.Id} Name", out var localised) ? localised : template.Name;
        // IsItemBlacklisted reads SPT's copy from its start, plus what was added through its API. A content mod
        // can add to the configured list itself, which only the second call reads.
        if (itemFilter.IsItemBlacklisted(template.Id) || itemFilter.GetBlacklistedItems().Contains(template.Id))
            return "blacklisted";
        if (excluded.Contains(template.Id.ToString()))
            return "excluded-template";
        if (ArenaTemplateExclusions.IsPlaceholderName(name))
            return "placeholder-name";
        if (string.IsNullOrEmpty(template.Properties?.Prefab?.Path))
            return "no-model";
        return null;
    }
}
