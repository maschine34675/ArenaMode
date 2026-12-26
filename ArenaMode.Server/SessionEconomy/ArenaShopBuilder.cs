using ArenaMode.Server.Services;
using ArenaMode.Shared;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Items;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Utils.Cloners;

namespace ArenaMode.Server.SessionEconomy;

/// <summary>
/// Builds the seven Arena shops from the database as it is at the call: every item template the rules sell
/// (<see cref="ArenaShopCatalog"/>), as what one purchase hands over (<see cref="ArenaShopComposition"/>), at
/// the trader its strength gives it (<see cref="ArenaShopRanking"/>). The contract is on
/// <see cref="IArenaShopBuilder"/>.
///
/// The constructor only keeps its services: SPT builds it outside the publishing step's error handling.
/// </summary>
[Injectable]
public sealed class ArenaShopBuilder(
    TemplateTable templateTable,
    PresetHelper presetHelper,
    ItemHelper itemHelper,
    HandbookHelper handbookHelper,
    ItemFilterService itemFilterService,
    LocaleService localeService,
    ICloner cloner) : IArenaShopBuilder
{
    // One thing a trader is going to sell.
    private sealed record Offer(List<ArenaShopPart> Parts, ArenaShopSection Section, ArenaShopRankKey Rank);

    /// <inheritdoc />
    public ArenaShopSet Build(ArenaShopRequest request)
    {
        var items = templateTable.Items;
        // A copy: asking SPT for a price below can fill its cache, which adds to the handbook's own list.
        var handbook = templateTable.Handbook.Items.GroupBy(entry => entry.Id)
            .ToDictionary(group => group.Key, group => group.First());
        var catalog = new ArenaShopCatalog(
            templateTable.Handbook.Categories.GroupBy(category => category.Id)
                .ToDictionary(group => group.Key, group => group.First().ParentId),
            itemHelper,
            itemFilterService,
            ArenaTemplateExclusions.ExclusionSet(request.ExcludedTemplates),
            localeService.GetLocaleDb("en"));
        var presets = DefaultPresets();

        var offers = new List<Offer>();
        var skipped = new List<ArenaShopSkip>();
        foreach (var (tpl, template) in items.OrderBy(pair => pair.Key.ToString(), StringComparer.Ordinal))
        {
            if (template.Type != "Item")
                continue;

            var entry = handbook.GetValueOrDefault(tpl);
            if (entry is null)
                continue; // no handbook entry: not an item of trade

            // By the Id, not the key: SPT's class lookup caches by Id. A key of its own it cannot find, and warns.
            var section = catalog.Section(template.Id, entry.ParentId);
            if (section == ArenaShopSection.None)
                continue;

            // A mod's copy of a template that kept the other item's Id would be offered under that Id: the same
            // row id twice, which refuses all seven shops, or a row whose item does not exist.
            if (template.Id != tpl)
            {
                skipped.Add(new ArenaShopSkip(tpl, "id-mismatch"));
                continue;
            }

            var reason = catalog.Exclusion(template);
            // A purchase takes StackMaxSize items at a time until it has them all; at 0 it never ends, under
            // the lock every purchase shares.
            if (reason is null && template.Properties?.StackMaxSize is not >= 1)
                reason = "no-stack-size";
            List<ArenaShopPart>? parts = null;
            if (reason is null)
            {
                (parts, reason) = ArenaShopComposition.Compose(
                    template,
                    weapon: itemHelper.IsOfBaseclass(tpl, BaseClasses.WEAPON),
                    gear: section == ArenaShopSection.Gear,
                    presets.GetValueOrDefault(tpl),
                    items,
                    itemHelper.IsRemovablePlateSlot,
                    cloner);
                reason ??= PartExclusion(catalog, handbook, parts!);
            }

            if (reason is not null)
            {
                skipped.Add(new ArenaShopSkip(tpl, reason));
                continue;
            }

            // SPT throws on the first question about a handbook item that got no price after its cache was
            // filled. Asked here, where a failure is ours to handle, and not first by the flea, which would
            // stop the server.
            AskPrice(tpl);
            offers.Add(new Offer(parts!, section, RankKey(catalog, handbook, template, entry, section, parts!)));
        }

        var tiers = ArenaShopRanking.Assign(
            offers.Where(offer => offer.Section != ArenaShopSection.Therapist).Select(offer => offer.Rank).ToList());
        var assorts = ArenaShopTraders.All.ToDictionary(trader => trader, _ => ArenaShopRows.Empty());
        foreach (var offer in offers)
        {
            var trader = offer.Section == ArenaShopSection.Therapist
                ? ArenaShopTraders.Therapist
                : ArenaShopTraders.Tiers[tiers[offer.Rank.Template]];
            ArenaShopRows.Add(assorts[trader], trader, offer.Parts);
        }

        return new ArenaShopSet(assorts, skipped);
    }

    // The default weapon and equipment presets by item. Not PresetHelper.GetDefaultPreset, which falls back to
    // any preset of the item, and not GetDefaultPresetsByTplKey, which throws when a mod adds a second default.
    // Of two defaults the first usable one by preset id: a mod that changes a weapon's slots can leave the old
    // default behind, broken. With none usable, the first stays, so that the skip says what is wrong with it.
    private Dictionary<MongoId, Preset> DefaultPresets()
        => presetHelper.GetDefaultWeaponPresets().Values.Concat(presetHelper.GetDefaultEquipmentPresets().Values)
            .OrderBy(preset => preset.Id.ToString(), StringComparer.Ordinal)
            .GroupBy(preset => preset.Encyclopedia!.Value)
            .ToDictionary(group => group.Key, group => group.FirstOrDefault(
                preset => ArenaPresetGuard.Problem(preset, templateTable.Items) is null) ?? group.First());

    // A preset with one excluded part is left out whole: a preset short of a part is not the default item. A
    // built-in insert is part of its armor, not something sold, so it needs no handbook entry of its own.
    private string? PartExclusion(
        ArenaShopCatalog catalog, IReadOnlyDictionary<MongoId, HandbookItem> handbook, List<ArenaShopPart> parts)
    {
        foreach (var (item, _) in parts.Skip(1))
        {
            var template = templateTable.Items[item.Template];
            // The catalog judges the Id: a blacklisted or excluded copy that kept another item's Id would pass.
            if (template.Id != item.Template)
                return "part-id-mismatch";
            if (catalog.Exclusion(template) is { } reason)
                return "part-" + reason;
            var loose = !itemHelper.IsOfBaseclass(item.Template, BaseClasses.BUILT_IN_INSERTS);
            if (loose && !handbook.ContainsKey(item.Template))
                return "part-no-handbook-entry";
        }

        return null;
    }

    private ArenaShopRankKey RankKey(
        ArenaShopCatalog catalog,
        IReadOnlyDictionary<MongoId, HandbookItem> handbook,
        TemplateItem template,
        HandbookItem entry,
        ArenaShopSection section,
        List<ArenaShopPart> parts)
    {
        var id = template.Id.ToString();
        if (section == ArenaShopSection.Rounds)
        {
            var score = ArenaAmmoScore.Of(template.Properties!).Value;
            return new ArenaShopRankKey(id, "rounds " + template.Properties!.Caliber, "rounds", ArenaShopRankKind.Round, score);
        }

        var price = ArenaShopRanking.Price(parts.Select(part => handbook.GetValueOrDefault(part.Item.Template)?.Price));
        var plate = itemHelper.IsOfBaseclass(template.Id, BaseClasses.ARMOR_PLATE);
        return new ArenaShopRankKey(
            id,
            entry.ParentId.ToString(),
            catalog.Top(entry.ParentId).ToString(),
            plate ? ArenaShopRankKind.Plate : ArenaShopRankKind.Item,
            price,
            template.Properties?.ArmorClass ?? 0);
    }

    private void AskPrice(MongoId tpl)
    {
        try
        {
            handbookHelper.GetTemplatePrice(tpl);
        }
        catch (InvalidOperationException)
        {
            // The price is now cached as 0, and the offer ranks as unpriced, like the entry says.
        }
    }
}
