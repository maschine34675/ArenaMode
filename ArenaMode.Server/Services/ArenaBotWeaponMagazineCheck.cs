using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;

namespace ArenaMode.Server.Services;

/// <summary>
/// Finds the weapons a generated bot carries without a magazine. Read only: it names them, it repairs nothing.
///
/// Why it exists: a bot generator can leave the magazine slot of a weapon empty. Seen on 2026-12-11 with APBS
/// and a weapon mod: the only magazine of the pool conflicted with a part drawn before it, the slot is optional
/// on that rifle, and the generator neither tries again nor says so above Debug. SAIN reads the magazine of the
/// weapon in a bot's hands every frame and throws for such a weapon, and the bots ticked after it in that
/// frame get no SAIN update (docs/reviews/TDM-ASSEMBLY-SPEED-20261129.md, D).
///
/// The rule is that reader's question turned around. A weapon needs a magazine unless it reloads through its
/// barrel (<see cref="ReloadMode.OnlyBarrel"/>: double barrels, launchers, flares), and only a weapon whose
/// template has a <c>mod_magazine</c> slot can be given one. Internal magazines and revolver cylinders are
/// items in that slot and are not exempt: the rifle of the incident has an internal magazine and an optional
/// slot. A weapon without the slot that does not reload through its barrel is a template nobody can build
/// right; it is not reported, because that would be one line per bot for a defect of the item database.
///
/// On the installed vanilla database 148 of 164 weapons have the slot, none of those reloads through its
/// barrel, and the 15 that do have no such slot (ArenaBotWeaponMagazineCheckTests and
/// tools/BotWeaponMagazineChecks).
/// </summary>
internal static class ArenaBotWeaponMagazineCheck
{
    internal const string MagazineSlot = "mod_magazine";

    /// <summary>The equipment slots that hold a firearm. Scabbard holds the knife; weapons in a pack are loot.</summary>
    private static readonly string[] WeaponSlots = ["FirstPrimaryWeapon", "SecondPrimaryWeapon", "Holster"];

    /// <summary>A weapon in <paramref name="Slot"/> of the bot's equipment whose magazine slot holds nothing.</summary>
    internal readonly record struct Finding(string Slot, Item Weapon, TemplateItem Template);

    /// <summary>
    /// The bot's equipped firearms that need a magazine and have none, in the order of the item list. Nothing
    /// is found for input that cannot be read (no list, no equipment root, a null element, an unknown
    /// template): a diagnostic must not guess.
    /// </summary>
    internal static List<Finding> FindWeaponsWithoutMagazine(
        IReadOnlyList<Item?>? items, MongoId? equipment, Func<MongoId, TemplateItem?> template)
    {
        var found = new List<Finding>();
        if (items == null || equipment is not { IsEmpty: false } root)
            return found;

        string rootId = root.ToString();
        foreach (var item in items)
        {
            // Slot ids are compared as the game and SPT compare them, exactly; ids are hexadecimal text.
            if (item?.SlotId == null
                || Array.IndexOf(WeaponSlots, item.SlotId) < 0
                || !string.Equals(item.ParentId, rootId, StringComparison.OrdinalIgnoreCase))
                continue;

            var weapon = template(item.Template);
            if (weapon == null || !NeedsMagazine(weapon))
                continue;

            if (!HasMagazine(items, item.Id.ToString()))
                found.Add(new Finding(item.SlotId, item, weapon));
        }

        return found;
    }

    /// <summary>See the class comment: not a barrel loader, and a magazine slot to put one in.</summary>
    internal static bool NeedsMagazine(TemplateItem weapon)
        => weapon.Properties is { } properties
           && properties.ReloadMode != ReloadMode.OnlyBarrel
           && properties.Slots?.Any(slot => slot?.Name == MagazineSlot) == true;

    private static bool HasMagazine(IReadOnlyList<Item?> items, string weaponId)
    {
        foreach (var item in items)
        {
            if (item != null
                && item.SlotId == MagazineSlot
                && string.Equals(item.ParentId, weaponId, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    /// <summary>One line per weapon: who carries what where, that nothing is changed, and in which raid.</summary>
    internal static string Describe(
        Finding finding, string? nickname, string? role, int? level, string? mode, string? location)
        => $"[ArenaMode] Bot weapon without a magazine: '{nickname}' ({role}, level {level}) carries "
           + $"{finding.Template.Name} ({finding.Weapon.Template}) in {finding.Slot} with nothing in its "
           + $"{MagazineSlot} slot. The bot generator sent it that way and Arena changes nothing about it; a mod "
           + "that reads the magazine every frame (SAIN) can throw for this bot while it holds the weapon. "
           + $"Arena {mode} on {location}.";

    /// <summary>
    /// Counts the reports of each raid, so that a generator that sends every bot of a pool that way cannot
    /// flood the log: the first <see cref="FullLines"/> of a raid are Warnings, the next one adds the line
    /// that says so, and the rest is Debug. A new raid starts at one again. Several profiles can have a live
    /// raid on one server and bots are generated on several threads at once, so every raid has its own count;
    /// the last <see cref="RaidsKept"/> raids are remembered.
    /// </summary>
    internal sealed class ReportLimiter
    {
        internal const int FullLines = 25;
        internal const int RaidsKept = 8;

        private readonly object _lock = new();
        private readonly Dictionary<string, int> _counts = new(StringComparer.Ordinal);
        private readonly Queue<string> _order = new();

        /// <summary>The number of this report within its raid, starting at 1.</summary>
        internal int Next(string? raid)
        {
            string key = raid ?? string.Empty;
            lock (_lock)
            {
                if (!_counts.TryGetValue(key, out int count))
                {
                    if (_order.Count >= RaidsKept)
                        _counts.Remove(_order.Dequeue());
                    _order.Enqueue(key);
                }

                _counts[key] = ++count;
                return count;
            }
        }
    }

    internal static string DescribeOverflow()
        => $"[ArenaMode] Bot weapon without a magazine: {ReportLimiter.FullLines} listed in this raid; further "
           + "ones are written at Debug only.";
}
