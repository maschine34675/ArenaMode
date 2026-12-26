using System.Security.Cryptography;
using System.Text;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;

namespace ArenaMode.Server.SessionEconomy;

/// <summary>The trader rows of one offer: endless stock, 1 rouble, loyalty level 1.</summary>
internal static class ArenaShopRows
{
    /// <summary>
    /// "Unlimited" as a count: SPT's purchase refuses more than the stock and lowers it by what was bought,
    /// whatever UnlimitedCount says, so the stock itself has to be out of reach.
    /// </summary>
    internal const double Stock = 9_999_999;

    /// <summary>A shop with nothing on sale yet.</summary>
    internal static TraderAssort Empty() => new() { Items = [], BarterScheme = [], LoyalLevelItems = [] };

    /// <summary>
    /// The first 12 bytes of SHA-1("trader|template|index"), index 0 being the root: the same trader, item and
    /// position give the same id in every build. A clash with a preset id, which the flea would read as "sell
    /// that preset complete", is rejected by <see cref="ArenaShopValidation"/>.
    /// </summary>
    internal static MongoId RowId(MongoId trader, MongoId template, int index)
    {
        var seed = $"{trader}|{template}|{index}";
        return new MongoId(Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(seed)), 0, 12).ToLowerInvariant());
    }

    /// <summary>Appends one offer to <paramref name="assort"/>, the shop of <paramref name="trader"/>.</summary>
    internal static void Add(TraderAssort assort, MongoId trader, IReadOnlyList<ArenaShopPart> parts)
    {
        var template = parts[0].Item.Template;
        for (var index = 0; index < parts.Count; index++)
        {
            var (item, parent) = parts[index];
            var root = index == 0;
            assort.Items.Add(item with
            {
                Id = RowId(trader, template, index),
                ParentId = root ? "hideout" : RowId(trader, template, parent).ToString(),
                SlotId = root ? "hideout" : item.SlotId,
                Location = root ? null : item.Location,
                Upd = root ? Endless(item.Upd) : item.Upd,
            });
        }

        var id = RowId(trader, template, 0);
        assort.BarterScheme[id] = [[new BarterScheme { Template = Money.ROUBLES, Count = 1 }]];
        assort.LoyalLevelItems[id] = 1;
    }

    // Every root needs an Upd: a purchase dereferences it. A preset root keeps the rest of its own.
    private static Upd Endless(Upd? upd) => (upd ?? new Upd()) with
    {
        UnlimitedCount = true,
        StackObjectsCount = Stock,
        BuyRestrictionMax = null,
        BuyRestrictionCurrent = null,
    };
}
