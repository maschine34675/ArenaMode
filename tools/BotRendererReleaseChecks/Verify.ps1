$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot '../Invoke-ArenaSourceChecks.ps1')
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$patch=Join-Path $repo 'ArenaMode.Client/Bots/ArenaBotRendererReleasePatch.cs'
$plugin=Join-Path $repo 'ArenaMode.Client/Plugin.cs'
$reset=Join-Path $repo 'ArenaMode.Client/Respawn/ArenaRespawnDriver.cs'
function Fault($name,$path,$property,$find,$replace,$failure) { @{Name=$name;Path=$path;Property=$property;Find=$find;Replace=$replace;Failure=$failure} }
function PatchFault($name,$find,$replace,$failure) { Fault $name $patch 'PatchSource' $find $replace $failure }
# Every Find occurs exactly once (-RequireSingleSite).
$faults=@(
    (PatchFault 'nothing-removed' 'renders.Remove(player);' '' 'an activated bot''s renderer list is released'),
    (PatchFault 'removed-when-switched-off' 'if (!__1 || !(ArenaSession.IsActive' 'if (!(ArenaSession.IsActive' 'a bot that is not yet visible keeps its entry'),
    (PatchFault 'removed-only-when-switched-off' 'if (!__1 || !(ArenaSession.IsActive' 'if (__1 || !(ArenaSession.IsActive' 'switching a bot''s renderers off releases nothing'),
    (PatchFault 'not-scoped' '!(ArenaSession.IsActive || ArenaSession.ArmedForNextRaid)' 'false' 'outside an Arena raid the renderer list stays as in the game'),
    (PatchFault 'loading-raid-out-of-scope' 'ArenaSession.IsActive || ArenaSession.ArmedForNextRaid' 'ArenaSession.IsActive' 'a bot activated while the Arena raid loads is released too'),
    (PatchFault 'active-raid-out-of-scope' 'ArenaSession.IsActive || ArenaSession.ArmedForNextRaid' 'ArenaSession.ArmedForNextRaid' 'an activated bot''s renderer list is released'),
    (PatchFault 'before-the-games-switch' '[PatchPostfix]' '[PatchPrefix]' 'the game''s own switch still ran: renderers that were on are on again, one that was off stays off'),
    (Fault 'postfix-attribute-missing' $patch 'PatchSource' @'
    [PatchPostfix]
    internal static void Postfix(BotCreatorClient
'@ @'
    internal static void Postfix(BotCreatorClient
'@ 'an activated bot''s renderer list is released'),
    (PatchFault 'another-target' 'nameof(BotCreatorClient.SwitchBotVisual)' 'nameof(BotCreatorClient.StoreBotRenderers)' 'the patch targets BotCreatorClient.SwitchBotVisual(BotOwner, bool)'),
    (PatchFault 'creator-not-guarded' 'var renders = __instance?._botRenders;' 'var renders = __instance._botRenders;' 'a missing creator, owner, player or dictionary is not a failure'),
    (PatchFault 'owner-not-guarded' 'var player = __0?.GetPlayer;' 'var player = __0.GetPlayer;' 'a missing creator, owner, player or dictionary is not a failure'),
    (PatchFault 'player-not-guarded' 'if (renders == null || ReferenceEquals(player, null))' 'if (renders == null)' 'a missing creator, owner, player or dictionary is not a failure'),
    (PatchFault 'dictionary-not-guarded' 'if (renders == null || ReferenceEquals(player, null))' 'if (ReferenceEquals(player, null))' 'a missing creator, owner, player or dictionary is not a failure'),
    (Fault 'failure-escapes' $patch 'PatchSource' @'
        catch (Exception ex)
        {
            if (!_loggedFailure)
'@ @'
        catch (InvalidCastException ex)
        {
            if (!_loggedFailure)
'@ 'a failing release never escapes into the game''s code'),
    (PatchFault 'failure-reported-every-time' '_loggedFailure = true;' '' 'a failure is reported once per raid'),
    (PatchFault 'failure-never-reported' 'if (!_loggedFailure)' 'if (_loggedFailure)' 'a failure is reported once per raid'),
    (PatchFault 'latch-never-cleared' 'internal static void Reset() => _loggedFailure = false;' 'internal static void Reset() { }' 'a failure in the next raid is reported again'),
    (Fault 'enable-failure-escapes' $patch 'PatchSource' @'
            new ArenaBotRendererReleasePatch().Enable();
        }
        catch (Exception ex)
'@ @'
            new ArenaBotRendererReleasePatch().Enable();
        }
        catch (InvalidCastException ex)
'@ 'a patch that cannot be applied never stops the plugin''s start'),
    (Fault 'plugin-does-not-enable' $plugin 'PluginText' 'Bots.ArenaBotRendererReleasePatch.EnablePatch();' '' 'the plugin enables the bot renderer release once'),
    (Fault 'raid-reset-does-not-clear' $reset 'ResetText' 'Bots.ArenaBotRendererReleasePatch.Reset();' '' 'the raid reset clears the release''s failure latch')
)
Test-ArenaSourceFaults (Join-Path $PSScriptRoot 'BotRendererReleaseChecks.csproj') 'ARENA_BOT_RENDERER_RELEASE_BASELINE_PASSED' @() $faults -RequireSingleSite
Write-Output 'ARENA_BOT_RENDERER_RELEASE_CHECKS_PASSED'
