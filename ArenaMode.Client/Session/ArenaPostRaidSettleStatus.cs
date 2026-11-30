using Comfort.Common;
using EFT;
using System;

namespace ArenaMode.Session;

/// <summary>
/// Puts the settle wait's text on the DEPLOYING screen through EFT's own matching status
/// (<c>TarkovApplication.Matchmaker.UpdateMatchingStatus</c>, the channel that already shows "Local game
/// starting..." and "Preparing the game..." there; the screen's <c>ChangeStatus</c> subscribes to it).
/// No new UI. Any failure leaves the screen as it was and is only a Debug line.
/// </summary>
internal static class ArenaPostRaidSettleStatus
{
    internal static void Show(string text)
    {
        try
        {
            if (Singleton<ClientApplication<IEftSession>>.Instantiated
                && Singleton<ClientApplication<IEftSession>>.Instance is TarkovApplication application)
                application.Matchmaker?.UpdateMatchingStatus(text);
        }
        catch (Exception ex)
        {
            Plugin.ModLogger.LogDebug($"Arena settle wait status unavailable: {ex.Message}");
        }
    }
}
