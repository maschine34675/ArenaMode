using ArenaMode.Server.SessionEconomy;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace ArenaMode.Tests;

/// <summary>
/// Hand-made results of the shop builder, for the tests of the validation and of the publishing step: each
/// of the seven shops sells one offer of two rows.
/// </summary>
internal static class SessionEconomyShopSets
{
    /// <summary>The id of one row: shop = index in <see cref="ArenaShopTraders.All"/>, row 0 = the root.</summary>
    internal static MongoId Row(int shop, int row) => new($"d{shop:x2}{row:x21}");

    internal static ArenaShopSet Valid(params ArenaShopSkip[] skipped)
        => new(ArenaShopTraders.All.Select((trader, shop) => (trader, Shop(shop)))
            .ToDictionary(pair => pair.trader, pair => pair.Item2), skipped);

    /// <summary>A global table that holds no presets.</summary>
    internal static GlobalTable Globals() => new()
    {
        Configuration = null!,
        LocationInfection = null!,
        BotPresets = null!,
        BotWeaponScatterings = null!,
        ItemPresets = [],
    };

    internal static TraderAssort Shop(int shop) => new()
    {
        Items =
        [
            new Item { Id = Row(shop, 0), Template = new MongoId("a00000000000000000000001"), ParentId = "hideout", SlotId = "hideout" },
            new Item { Id = Row(shop, 1), Template = new MongoId("a00000000000000000000002"), ParentId = Row(shop, 0).ToString(), SlotId = "mod_barrel" },
        ],
        BarterScheme = new() { [Row(shop, 0)] = [[new BarterScheme { Count = 1, Template = new MongoId("5449016a4bdc2d6f028b456f") }]] },
        LoyalLevelItems = new() { [Row(shop, 0)] = 1 },
    };
}
