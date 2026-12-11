using ArenaMode.Session;
using EFT;
using HarmonyLib;
using SPT.Reflection.Patching;
using System;
using System.Reflection;

namespace ArenaMode.Bots;

/// <summary>
/// Lets go of a bot's renderer list once the bot has been made visible.
///
/// The game (decompile-verified, ../_decompiled/BotCreatorClient.cs): <c>CreateBot</c> stores every enabled
/// renderer of a new bot in <c>_botRenders</c> (<c>StoreBotRenderers</c>, :192) and switches them off
/// (<c>SwitchBotVisual(bot, false)</c>, :143), so the body is not seen while it is set up. Activation
/// (<c>method_3</c>, :188) switches them on again with <c>SwitchBotVisual(bot, true)</c>. Nothing reads the
/// entry after that and nothing removes it. The creator lives as long as the raid's game
/// (EFT/LocalGame.cs:171), so until the raid ends it keeps every bot that was ever created: the player
/// object with all it references, and the list of its renderers. An Arena raid creates far more bots than
/// an ordinary one.
///
/// The correction is the one EngineFixes makes (odt1/SPT-EngineFixes, MIT): after the renderers were
/// switched on, the entry is removed. A later <c>SwitchBotVisual</c> for that bot finds no entry and does
/// nothing, as the game's own code does for a player it never stored. Removing an entry twice is harmless,
/// so both mods can do it.
///
/// Scope: an Arena raid, armed and loading or active. A bot whose activation failed before its renderers
/// were switched on keeps its entry until the raid ends, as in the game. Fails open: any exception leaves
/// the entry where it was.
/// </summary>
internal sealed class ArenaBotRendererReleasePatch : ModulePatch
{
    private static bool _loggedFailure;

    /// <summary>Per raid, so a failure in one raid is reported again in the next.</summary>
    internal static void Reset() => _loggedFailure = false;

    /// <summary>Behind its own guard like its siblings: a signature that drifted costs this correction only.</summary>
    internal static void EnablePatch()
    {
        try
        {
            new ArenaBotRendererReleasePatch().Enable();
        }
        catch (Exception ex)
        {
            Plugin.ModLogger.LogWarning(
                $"Arena bot renderer release unavailable; every bot's renderer list stays held until the raid ends, as in the game: {ex.Message}");
        }
    }

    protected override MethodBase GetTargetMethod()
        => AccessTools.Method(typeof(BotCreatorClient), nameof(BotCreatorClient.SwitchBotVisual),
            new[] { typeof(BotOwner), typeof(bool) });

    /// <summary>Bound by position, so the binding does not rest on the game's parameter names.</summary>
    [PatchPostfix]
    internal static void Postfix(BotCreatorClient __instance, BotOwner __0, bool __1)
    {
        if (!__1 || !(ArenaSession.IsActive || ArenaSession.ArmedForNextRaid))
            return;

        try
        {
            var renders = __instance?._botRenders;
            var player = __0?.GetPlayer;
            // By reference: a destroyed player is still the key its entry was stored under.
            if (renders == null || ReferenceEquals(player, null))
                return;

            renders.Remove(player);
        }
        catch (Exception ex)
        {
            if (!_loggedFailure)
            {
                _loggedFailure = true;
                Plugin.ModLogger.LogWarning(
                    $"Arena bot renderer release skipped; this bot's renderer list stays held as in the game: {ex.Message}");
            }
        }
    }
}
