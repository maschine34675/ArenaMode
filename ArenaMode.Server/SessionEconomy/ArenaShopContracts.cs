using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;

namespace ArenaMode.Server.SessionEconomy;

// What the Arena shops' builder and the step that publishes them agree on. The builder turns the server's
// database into seven plain shop objects and changes nothing; the publishing step validates them, looks up the
// traders and assigns. Keeping the two apart is what lets the step publish all seven shops or none.

/// <summary>The traders the Arena shops replace. Ref, Fence and every other trader keep SPT's stock; Ref's is
/// opened in full by <see cref="ArenaShopsPublishStep"/>.</summary>
public static class ArenaShopTraders
{
    /// <summary>The traders that split the gear into tiers, weakest first: an item's tier is its index here.</summary>
    public static readonly IReadOnlyList<MongoId> Tiers =
        [Traders.PRAPOR, Traders.SKIER, Traders.PEACEKEEPER, Traders.MECHANIC, Traders.RAGMAN, Traders.JAEGER];

    /// <summary>Sells medication and provisions only, outside the tiers.</summary>
    public static readonly MongoId Therapist = Traders.THERAPIST;

    /// <summary>All seven shops, each of which the builder returns.</summary>
    public static readonly IReadOnlyList<MongoId> All = [.. Tiers, Therapist];
}

/// <summary>What the publishing step tells the builder; everything else the builder reads from the server.</summary>
/// <param name="ExcludedTemplates">The configured "excludedTemplates"
/// (<see cref="ArenaEarlySettings.ExcludedTemplates"/>), as configured: the builder applies
/// <c>ArenaTemplateExclusions.ExclusionSet</c> itself.</param>
public sealed record ArenaShopRequest(IReadOnlyList<string> ExcludedTemplates);

/// <summary>An item of a sold category that is not on sale: excluded by a rule, or not buildable into an offer.
/// </summary>
/// <param name="Template">The item.</param>
/// <param name="Reason">Why, short and stable, for the log and the tests (for example "no-default-preset").</param>
public sealed record ArenaShopSkip(MongoId Template, string Reason);

/// <summary>The built shops, not yet anywhere in the server.</summary>
/// <param name="Assorts">One entry per <see cref="ArenaShopTraders.All"/>.</param>
/// <param name="Skipped">Items left out although their category is sold.</param>
public sealed record ArenaShopSet(
    IReadOnlyDictionary<MongoId, TraderAssort> Assorts,
    IReadOnlyList<ArenaShopSkip> Skipped);

/// <summary>Builds the Arena shops.</summary>
public interface IArenaShopBuilder
{
    /// <summary>
    /// Builds all shops from the server's database as it is at the call.
    ///
    /// Every call returns new objects that share nothing mutable with the database (preset parts are deep
    /// clones: a purchase writes into a row's Upd) and changes nothing in the server. Each
    /// <see cref="TraderAssort"/> has non-null Items, BarterScheme and LoyalLevelItems and no NextResupply.
    /// One offer is a root item (ParentId and SlotId "hideout") followed by its parts (ParentId = the id of
    /// the parent row). The root has an Upd with UnlimitedCount, StackObjectsCount 9 999 999 and no buy
    /// restriction, a barter scheme of 1 rouble and loyalty level 1. A row id is the first 12 bytes of
    /// SHA-1("trader|template|index") in lower-case hex, index 0 being the root, so two builds give the same
    /// ids.
    ///
    /// May throw: the caller treats that as a failed build and publishes nothing. The caller, not the builder,
    /// validates the result against the server (unique ids, no preset or QuestAssort id, parents, prices,
    /// empty shops).
    /// </summary>
    ArenaShopSet Build(ArenaShopRequest request);
}
