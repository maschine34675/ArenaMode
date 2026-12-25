using ArenaMode.Server.Services;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils.Cloners;

namespace ArenaMode.Server.SessionEconomy;

/// <summary>One item of an offer, still with the ids of the preset it came from.</summary>
/// <param name="Item">The caller's own copy: a purchase writes into a row's Upd.</param>
/// <param name="Parent">The parent's index in the offer, -1 for the root at index 0.</param>
internal readonly record struct ArenaShopPart(Item Item, int Parent);

/// <summary>What one purchase hands over: an item alone, or a default preset.</summary>
internal static class ArenaShopComposition
{
    /// <summary>
    /// The parts of the offer of <paramref name="template"/>, root first and every parent before its
    /// children, or the reason there is none. A weapon is its default preset. Gear is its default preset
    /// without the removable plate slots, so that plates stay a choice of their own; gear that cannot be
    /// used bare (a required or locked slot) needs that preset. Everything else is the item alone.
    ///
    /// The order of the parts, and with it their row ids, does not depend on the order of the preset's list.
    /// </summary>
    internal static (List<ArenaShopPart>? Parts, string? Reason) Compose(
        TemplateItem template,
        bool weapon,
        bool gear,
        Preset? preset,
        IReadOnlyDictionary<MongoId, TemplateItem> items,
        Func<string, bool> isPlateSlot,
        ICloner cloner)
    {
        if (weapon && preset is null)
            return (null, "no-default-preset"); // weapon without default preset
        if (gear && preset is null && NeedsParts(template))
            return (null, "no-default-preset");
        if (preset is null || !(weapon || gear))
            return ([new ArenaShopPart(new Item { Id = template.Id, Template = template.Id }, -1)], null);

        // Also the guarantee the walk below rests on: one root, unique ids, no orphan and no cycle.
        if (ArenaPresetGuard.Problem(preset, items) is { } problem)
            return (null, "broken-preset:" + problem);

        var copies = cloner.Clone(preset.Items)!;
        var children = copies.Where(item => item.ParentId is not null)
            .ToLookup(item => item.ParentId!, StringComparer.OrdinalIgnoreCase);
        var parts = new List<ArenaShopPart> { new(copies.Single(item => item.ParentId is null), -1) };
        for (var index = 0; index < parts.Count; index++)
        {
            foreach (var child in children[parts[index].Item.Id.ToString()]
                         .OrderBy(item => item.SlotId, StringComparer.Ordinal)
                         .ThenBy(item => item.Template.ToString(), StringComparer.Ordinal)
                         .ThenBy(item => item.Id.ToString(), StringComparer.Ordinal))
            {
                var removed = gear && isPlateSlot(child.SlotId!); // plates removed, soft inserts kept
                if (!removed)
                    parts.Add(new ArenaShopPart(child, index));
            }
        }

        return (parts, null);
    }

    private static bool NeedsParts(TemplateItem template)
        => template.Properties?.Slots?.Any(slot => slot.Required == true
            || slot.Properties?.Filters?.Any(filter => filter.Locked == true) == true) == true;
}
