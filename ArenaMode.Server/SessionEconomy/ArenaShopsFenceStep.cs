using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Utils;

namespace ArenaMode.Server.SessionEconomy;

/// <summary>
/// The first load step of the Arena shops: in an owned private session with the switch on, Fence is emptied
/// before SPT generates him. Memory only. Without both it does nothing, and
/// <see cref="ArenaShopsPublishStep"/> then does nothing either.
/// </summary>
[Injectable(TypePriority = Priority)]
public sealed class ArenaShopsFenceStep(
    IArenaPrivateSessionGate gate,
    IArenaEarlySettings settings,
    ArenaShopsFence fence,
    ISptLogger<ArenaShopsFenceStep> logger) : IOnLoad
{
    // Directly before TraderController.Load (TraderCallbacks, 700000), which generates Fence's stock from the
    // sizes this step zeroes.
    internal const int Priority = OnLoadOrder.TraderCallbacks - 1;

    /// <summary>Never throws: an exception from a load step stops the server.</summary>
    public Task OnLoadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            if (gate.OwnedProfile() is null) return Task.CompletedTask;
            if (!settings.Read().SessionEconomy.ArenaShops) return Task.CompletedTask;
            fence.Empty();
        }
        catch (Exception exception)
        {
            logger.Warning("[ArenaMode] Arena shops stay off for this start; SPT's own traders are in place "
                + $"({exception.GetType().Name}: {exception.Message}).");
        }

        return Task.CompletedTask;
    }
}
