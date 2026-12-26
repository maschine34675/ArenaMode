using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Servers;

namespace ArenaMode.Server.SessionEconomy;

/// <summary>
/// The second load step of the Arena shops: builds the seven shops, checks them and only then puts them in
/// place, all seven or none; then it unlocks Jaeger, whose shop is one of them. It acts only when <see cref="ArenaShopsFenceStep"/> did, that is in an owned
/// private session with the switch on, and it reports what happened in
/// <see cref="ArenaSessionEconomyOutcome"/>. When nothing is published SPT's traders stay as they are and
/// Fence gets his stock back.
///
/// This changes what traders sell at load time, which Arena otherwise never does. It cannot reach a normal
/// raid: the gate is the private tree's ownership, not the marker file, and such a server only ever runs Arena
/// from a disposable copy of the profile. The shops are memory only; Jaeger's unlock is the one profile
/// write, to that copy, which SPT's own save persists.
/// </summary>
[Injectable(TypePriority = Priority)]
public sealed class ArenaShopsPublishStep(
    IArenaPrivateSessionGate gate,
    IArenaEarlySettings settings,
    IArenaShopBuilder builder,
    ArenaShopsFence fence,
    TradersTable traders,
    GlobalTable globals,
    SaveServer saves,
    ISptLogger<ArenaShopsPublishStep> logger) : IOnLoad
{
    // Tests: the loaded profile of an id, or null; null here reads the SaveServer.
    internal Func<MongoId, SptProfile?>? LoadedProfile { get; init; }

    // After PresetCallbacks (800000), when the presets the shops are built from are ready and SPT's trader load
    // (700000) has applied its price multiplier to the old stock, so 1 rouble stays 1 rouble. Before
    // RagfairCallbacks (900000), which builds the flea's trader offers from what the traders sell then.
    internal const int Priority = OnLoadOrder.PresetCallbacks + 50000;

    private sealed record Ready(MongoId Profile, List<(Trader Trader, TraderAssort Assort)> Shops, int Offers,
        int Skipped, List<string> SkipLines);

    /// <summary>Never throws: an exception from a load step stops the server.</summary>
    public Task OnLoadAsync(CancellationToken cancellationToken = default)
    {
        if (!fence.Requested)
            return Task.CompletedTask;

        Ready ready;
        try
        {
            ready = Prepare();
        }
        catch (Exception exception)
        {
            Fail(exception);
            return Task.CompletedTask;
        }

        // Everything that can fail has happened. From here on nothing may throw, or a part of the shops
        // would be live.
        foreach (var (trader, assort) in ready.Shops)
            trader.Assort = assort;
        ArenaSessionEconomyOutcome.Shops = ArenaShopsOutcome.Active;
        logger.Info($"[ArenaMode] Arena shops active: {ready.Offers} offers at 1 rouble, {ready.Skipped} items "
            + "skipped; Fence is empty.");
        foreach (var line in ready.SkipLines)
            logger.Debug(line);
        UnlockJaeger(ready.Profile);

        return Task.CompletedTask;
    }

    // Builds, checks and looks up. Changes nothing in the server and may throw.
    private Ready Prepare()
    {
        if (fence.Failure is { } failure)
            throw new InvalidOperationException($"Fence could not be emptied: {failure.Message}", failure);
        if (gate.OwnedProfile() is not { } profile)
            throw new InvalidOperationException("the private session's ownership is gone");

        var built = builder.Build(new ArenaShopRequest(settings.Read().ExcludedTemplates));
        if (ArenaShopValidation.Problem(built, globals.ItemPresets.Keys, traders.Values) is { } problem)
            throw new InvalidOperationException($"the built shops are not valid: {problem}");

        var shops = ArenaShopTraders.All.Select(id => (Trader: Find(id), Assort: built.Assorts[id])).ToList();
        foreach (var (trader, assort) in shops)
            assort.NextResupply = trader.Assort?.NextResupply;

        return new Ready(profile, shops,
            shops.Sum(shop => shop.Assort.Items.Count(ArenaShopValidation.IsOffer)),
            built.Skipped.Count, SkipLines(built.Skipped));
    }

    // The builder has no logger, so its reasons are written here: without them "49 items skipped" cannot be
    // traced back to a missing rifle. Built before the shops go live, so that writing them cannot fail then.
    private static List<string> SkipLines(IReadOnlyList<ArenaShopSkip> skipped) =>
    [
        .. skipped.GroupBy(skip => skip.Reason, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => $"[ArenaMode] Arena shops skipped ({group.Key}): "
                + string.Join(", ", group.Select(skip => skip.Template.ToString()).Order(StringComparer.Ordinal)))
    ];

    private Trader Find(MongoId id)
        => traders.TryGetValue(id, out var trader) && trader is not null
            ? trader
            : throw new InvalidOperationException($"trader {id} is not in the server");

    // SPT loaded the profiles at SaveCallbacks (600000), and nothing at a game start sets the flag back. The
    // shops are already in place here, so a failure only costs Jaeger.
    private void UnlockJaeger(MongoId profileId)
    {
        try
        {
            var profile = LoadedProfile is { } load ? load(profileId)
                : saves.ProfileExists(profileId) ? saves.GetProfile(profileId) : null;
            if (profile?.ProfileInfo?.InvalidOrUnloadableProfile != true
                && profile?.CharacterData?.PmcData?.TradersInfo?.TryGetValue(Traders.JAEGER, out var jaeger) == true)
            {
                jaeger.Unlocked = true;
                return;
            }

            logger.Warning("[ArenaMode] Jaeger stays locked: the session's profile is not loaded or has no entry for "
                + "him. The Arena shops are active.");
        }
        catch (Exception exception)
        {
            logger.Warning("[ArenaMode] Jaeger stays locked; the Arena shops are active "
                + $"({exception.GetType().Name}: {exception.Message}).");
        }
    }

    private void Fail(Exception exception)
    {
        ArenaSessionEconomyOutcome.Shops = ArenaShopsOutcome.Failed;
        var regeneration = fence.Restore();
        var fenceNote = regeneration is null
            ? ""
            : $" Fence's stock could not be generated again ({regeneration.GetType().Name}: {regeneration.Message}); "
                + "SPT's refresh timer tries again.";
        logger.Warning("[ArenaMode] Arena shops were not published; SPT's own traders are in place "
            + $"({exception.GetType().Name}: {exception.Message}).{fenceNote}");
    }
}
