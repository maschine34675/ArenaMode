namespace ArenaMode.Server.SessionEconomy;

/// <summary>How an offer is ranked.</summary>
internal enum ArenaShopRankKind
{
    /// <summary>Within its group, by value.</summary>
    Item,

    /// <summary>Within its calibre, by value; its pool is every round.</summary>
    Round,

    /// <summary>An armor plate: by class, then value, on tiers of its own.</summary>
    Plate,
}

/// <summary>What the tier rules need to know about one offer of the six tier traders.</summary>
/// <param name="Template">The item's template id; unique among the offers, and the last tie-break.</param>
/// <param name="Group">The items it is ranked against: a handbook sub-category, or a calibre.</param>
/// <param name="Pool">What it is ranked against when it is alone in its group: its top-level handbook
/// category, or all rounds.</param>
/// <param name="Kind">How it is ranked.</param>
/// <param name="Value">Higher is stronger: the bundle's price, or a round's ammunition score.</param>
/// <param name="ArmorClass">A plate's class; unused otherwise.</param>
internal readonly record struct ArenaShopRankKey(
    string Template, string Group, string Pool, ArenaShopRankKind Kind, double Value, int ArmorClass = 0);

/// <summary>
/// The price rule and the tiers of the Arena shops, as pure functions: no server, no database, no order of
/// arrival. A tier is an index into <see cref="ArenaShopTraders.Tiers"/>, 0 (the weakest items) to 5.
/// </summary>
internal static class ArenaShopRanking
{
    // The number of ArenaShopTraders.Tiers, repeated so that this class needs nothing of SPT.
    private const int TraderCount = 6;

    /// <summary>
    /// The price of a bundle: the sum of its parts' handbook prices. A missing, zero, negative or non-finite
    /// price adds nothing, so a bundle counts as unpriced (0, below every priced one) only when all its parts
    /// are: one unpriced insert must not throw a whole armor to the bottom.
    /// </summary>
    internal static double Price(IEnumerable<double?> parts) => parts.Sum(part => Usable(part) ? part!.Value : 0d);

    private static bool Usable(double? price) => price is > 0 && double.IsFinite(price.Value);

    /// <summary>
    /// The tier of every offer, by template id. A group is spread over all six traders (see
    /// <see cref="Spread"/>); a lone item takes the tier its value has among its whole pool, so that a
    /// category with one item does not always land at the first trader. Plates of class 6 and up go to the
    /// last trader and the rest over the second to the fifth, so that no trader sells the best protection from
    /// the start and the first sells no plate at all.
    /// </summary>
    internal static IReadOnlyDictionary<string, int> Assign(IReadOnlyCollection<ArenaShopRankKey> offers)
    {
        var tiers = new Dictionary<string, int>(StringComparer.Ordinal);

        var plates = offers.Where(offer => offer.Kind == ArenaShopRankKind.Plate).ToList();
        foreach (var plate in plates.Where(plate => plate.ArmorClass >= 6))
            tiers[plate.Template] = TraderCount - 1;
        var lesser = Ordered(plates.Where(plate => plate.ArmorClass < 6), byClass: true);
        for (var rank = 0; rank < lesser.Count; rank++)
            tiers[lesser[rank].Template] = 1 + rank * 4 / lesser.Count; // plates: second to fifth trader

        // The pools keep the plates: they are part of what is sold in their top-level category.
        var pools = offers.GroupBy(offer => offer.Pool, StringComparer.Ordinal)
            .ToDictionary(pool => pool.Key, pool => Ordered(pool, byClass: false), StringComparer.Ordinal);
        foreach (var group in offers.Where(offer => offer.Kind != ArenaShopRankKind.Plate)
                     .GroupBy(offer => offer.Group, StringComparer.Ordinal))
        {
            var ranked = Ordered(group, byClass: false);
            if (ranked.Count == 1)
            {
                var pool = pools[ranked[0].Pool];
                tiers[ranked[0].Template] = Spread(pool.IndexOf(ranked[0]), pool.Count);
                continue;
            }

            for (var rank = 0; rank < ranked.Count; rank++)
                tiers[ranked[rank].Template] = Spread(rank, ranked.Count);
        }

        return tiers;
    }

    /// <summary>
    /// The tier of the item at <paramref name="rank"/> (0 = weakest) of <paramref name="count"/>. Six or more
    /// split into six even shares. Fewer are stretched from the first trader to the last, so that the best of
    /// a small group is at the last trader and not somewhere in the middle. One item alone has no rank.
    /// </summary>
    internal static int Spread(int rank, int count)
    {
        if (count >= TraderCount)
            return rank * TraderCount / count;
        if (count >= 2)
            return (int)Math.Floor(rank * 5d / (count - 1) + 0.5); // small group
        return 0;
    }

    private static List<ArenaShopRankKey> Ordered(IEnumerable<ArenaShopRankKey> offers, bool byClass) =>
    [
        .. offers.OrderBy(offer => byClass ? offer.ArmorClass : 0).ThenBy(offer => offer.Value)
            .ThenBy(offer => offer.Template, StringComparer.Ordinal) // tie-break
    ];
}
