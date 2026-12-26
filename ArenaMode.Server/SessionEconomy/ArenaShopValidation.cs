using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;

namespace ArenaMode.Server.SessionEconomy;

/// <summary>
/// The check between building the shops and publishing them. It runs while nothing has changed yet, so a
/// defect costs the Arena shops and never leaves half of them in the server. Pure: it reads its arguments,
/// changes nothing and logs nothing.
/// </summary>
internal static class ArenaShopValidation
{
    /// <summary>
    /// Why these shops must not be published, or null when they may be.
    /// </summary>
    /// <param name="shops">The builder's result.</param>
    /// <param name="presetIds">The ids of the global presets. The flea sells a row with such an id as that
    /// preset, complete, plates included.</param>
    /// <param name="traders">Every trader of the server, not only the seven: SPT merges all QuestAssort maps
    /// into one and hides any row whose id is in it until the quest is done.</param>
    internal static string? Problem(ArenaShopSet shops, IEnumerable<MongoId> presetIds, IEnumerable<Trader> traders)
    {
        var presets = presetIds.ToHashSet();
        var questRows = traders.SelectMany(trader => trader.QuestAssort?.Values.SelectMany(rows => rows.Keys) ?? [])
            .ToHashSet();
        // Across all shops: the flea keeps the offers of all traders side by side.
        var seen = new HashSet<MongoId>();

        foreach (var traderId in ArenaShopTraders.All)
        {
            if (!shops.Assorts.TryGetValue(traderId, out var shop)) return $"missing-shop {traderId}";
            if (!shop.Items.Any(IsOffer)) return $"empty-shop {traderId}";
            var rows = shop.Items.Select(row => row.Id.ToString()).ToHashSet(StringComparer.Ordinal);

            foreach (var row in shop.Items)
            {
                if (row.Id.IsEmpty) return $"bad-id in {traderId}";
                if (!seen.Add(row.Id)) return $"duplicate-id {row.Id}";
                if (presets.Contains(row.Id)) return $"preset-id {row.Id}";
                if (questRows.Contains(row.Id)) return $"quest-assort-id {row.Id}";
                if (!IsOffer(row) && !rows.Contains(row.ParentId ?? "")) return $"missing-parent {row.Id}";
                if (IsOffer(row) && !HasPrice(shop, row.Id)) return $"no-price {row.Id}";
                if (IsOffer(row) && !shop.LoyalLevelItems.ContainsKey(row.Id)) return $"no-loyalty-level {row.Id}";
            }
        }

        return null;
    }

    /// <summary>True for the root row of an offer; the other rows are its parts.</summary>
    internal static bool IsOffer(Item row) => row.ParentId == "hideout";

    private static bool HasPrice(TraderAssort shop, MongoId row)
        => shop.BarterScheme.TryGetValue(row, out var scheme) && scheme is [[{ Count: > 0 }, ..], ..];
}
