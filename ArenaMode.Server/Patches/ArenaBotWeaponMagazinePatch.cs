using System.Reflection;
using ArenaMode.Server.Services;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Generators.Bot;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Bots;

namespace ArenaMode.Server.Patches;

/// <summary>
/// Names every bot of a live Arena raid whose weapon arrives without a magazine, as a Warning with the bot's
/// name and the weapon (<see cref="ArenaBotWeaponMagazineCheck"/> holds the rule and the reason). The owner
/// asked for it on 2026-12-11: the only trace of such a bot was a pair of Debug lines of the generator.
///
/// The postfix sees the finished bot: PrepareAndGenerateBot is synchronous and returns after the inner
/// GenerateBot and a replacing generator (APBS) are done (ArenaTeamDeathmatchArmbandPatch has the same
/// target). It reads and never writes: the result is not a ref parameter, nothing of the bot is assigned.
/// It acts only for the live Arena raid of exactly this session on this map, in every mode and with a
/// protected team as well; any other request returns before the bot is looked at. Whatever fails here costs
/// one Warning per server start and no bot.
/// </summary>
public sealed class ArenaBotWeaponMagazinePatch : AbstractPatch
{
    private static ArenaBotWeaponMagazineCheck.ReportLimiter _limiter = new();
    private static int _failed;

    protected override MethodBase GetTargetMethod()
        => typeof(BotGenerator).GetMethod(nameof(BotGenerator.PrepareAndGenerateBot),
            [typeof(MongoId), typeof(BotGenerationDetails)])!;

    [PatchPostfix]
    public static void Postfix(MongoId sessionId, BotGenerationDetails botGenerationDetails, BotBase __result)
    {
        try
        {
            if (botGenerationDetails == null
                || __result == null
                || ArenaContext.Sessions?.TryGetLiveRaid(
                    sessionId, botGenerationDetails.Location, out var mode, out var raid) != true)
                return;

            // The player's own profile is not a bot of the raid.
            var inventory = __result.Inventory;
            var template = ArenaContext.FindTemplate;
            if (__result.Id == sessionId || botGenerationDetails.IsPlayerScav || inventory?.Items == null || template == null)
                return;

            var found = ArenaBotWeaponMagazineCheck.FindWeaponsWithoutMagazine(
                inventory.Items, inventory.Equipment, template);
            foreach (var finding in found)
            {
                string line = ArenaBotWeaponMagazineCheck.Describe(
                    finding,
                    __result.Info?.Nickname,
                    __result.Info?.Settings?.Role ?? botGenerationDetails.Role,
                    __result.Info?.Level,
                    mode,
                    botGenerationDetails.Location);
                int number = _limiter.Next(raid);
                if (number <= ArenaBotWeaponMagazineCheck.ReportLimiter.FullLines)
                {
                    ArenaContext.Logger?.Warning(line);
                    continue;
                }

                if (number == ArenaBotWeaponMagazineCheck.ReportLimiter.FullLines + 1)
                    ArenaContext.Logger?.Warning(ArenaBotWeaponMagazineCheck.DescribeOverflow());
                ArenaContext.Logger?.Debug(line);
            }
        }
        catch (Exception ex)
        {
            try
            {
                if (Interlocked.Exchange(ref _failed, 1) == 0)
                    ArenaContext.Logger?.Warning(
                        "[ArenaMode] Bot weapon magazine check failed; the bot is unchanged and further "
                        + $"failures are not listed: {ex.GetType().Name}: {ex.Message}");
            }
            catch (Exception)
            {
                // A log sink that throws must not cost the bot either.
            }
        }
    }

    /// <summary>Test seam only: the counters are per server start.</summary>
    internal static void ResetForTests()
    {
        _limiter = new ArenaBotWeaponMagazineCheck.ReportLimiter();
        Interlocked.Exchange(ref _failed, 0);
    }
}
