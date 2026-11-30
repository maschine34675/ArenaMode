# Arena waits out PitFireTeam's post-raid window

Date: 2026-11-30, branch `feature/pft-settle-wait` (worktree `D:/SPT41/Development/ArenaMode-settle`) from `master`
`4a610251`. Not merged, not pushed, nothing installed. The owner approved the behaviour ("Arena should wait shortly and
start by itself instead") after the failure below.

## The failure (live, 2026-11-30)

With PitFireTeam installed, an Arena raid start about 15 s after the previous Arena raid ended was refused. The server
answered `/arenamode/raid-start` with `{"armed":false,"state":"Idle","reason":"PitFireTeam post-raid finalization is
still settling; retry shortly"}` (`ArenaModeRouter.HandleRaidStartLocked`, `Sessions.IsExternalProfileWriteProtected`).
The window is `PitFireTeamPersistenceGuard.PostRaidFinalizationWindow` = 30 s, started when the native end is finalized
(`ArenaSessionService.CompleteNativeEndFinalization` and `BeginPostRaidFinalization`). The client prefix threw, and EFT
showed its blocking error dialog "Arena start cancelled to protect your profile. ... retry shortly" on the DEPLOYING
screen; the player had to click OK and start over.

## What did not change (the protection)

- The server never arms inside the window, the window is still 30 s, and the raid-start refusal stays exactly as it was.
  It is the fallback of every path below. `IsExternalProfileWriteProtected` is not touched.
- PitFireTeam's late follower and teardown writes stay blocked by the same guard for the same time. Nothing in this
  change shortens, restarts or reads-and-extends a window. "The profile is sacred": no profile protection is weaker.

## Server: the remaining time

- `PitFireTeamPersistenceGuard` marks the window opened by `BeginPostRaidFinalization` (`ProtectionWindow.PostRaid`).
  `BeginArmed`, `BeginRaid` and every refresh of a live session write an unmarked window over it. New read-only
  `PostRaidFinalizationRemaining(sessionId)` returns the time left only for a marked window.
- `ArenaSessionService.GetPostRaidSettleRemaining(sessionId)` adds the state rule: the session must exist and be `Idle`.
  An armed or running session refreshes its guard window on every access (the 5-minute boundary refresh in
  `IsExternalProfileWriteProtected`), and that countdown is a leak limiter, never something a client may wait out, so it
  is never reported. Another session, an unknown session, PitFireTeam absent (no window is opened) and an expired
  window report nothing.
- The answer travels as an additive integer member `postRaidSettleMs` of the ping (`Protocol.PostRaidSettleField`),
  built by `ArenaModeRouter.BuildPing(sessions, sessionId)` from the session id of the request. It is present only while
  that session is Idle inside the window, rounded up to a whole millisecond (a sub-millisecond rest never reads 0), and
  absent otherwise, so the ping of every other state is byte-for-byte what it was. The ping was chosen over `/status`
  because the Arena start already pings once (`ArenaServerClient.RefreshAvailability`) and the answer needs no extra
  round trip; `/status` would have been a second request on every Arena start.
- Compatibility: an older client ignores the member; an older server never sends it, which the new client reads as "no
  wait" (today's path).

## Client: the wait

Real call path (decompile `D:/SPT41/Development/_decompiled`):

1. `TarkovApplication.cs:1408` `await (_raidSettings.Local ? LocalGameMatching(...) : ...)` inside a `try` whose
   `catch (Exception e)` calls `HandleError(...)`: this is the blocking dialog the player saw for any faulted start task.
   Transit raids reach `LocalGameMatching` from `:2178` and `:2432`.
2. `LocalGameMatching` (`:2518`): right after showing the DEPLOYING screen it sets `Matchmaker.MatchingAbortAvailability =
   false` (`:2526`; again at `:2576`), loads, calls `cancellationTokenSource.Token.ThrowIfCancellationRequested()`
   (`:2575`), awaits `GamePrepare()` (sets `InGameStatus.InRaid = true`, `:2802`) and then `LocalGameCreate`. For a local
   raid the player can never back out of the DEPLOYING screen (`CG_ShowTimeHasComeScreen.method_0` returns at once when
   abort is unavailable).
3. `LocalGameCreate` (`:2963`) `await base.Session.LocalRaidStarted(_localRaidSettings)` (`:2991`) and nothing else
   reads a token there: **no cancellation token reaches this await**, so EFT cannot cancel the wait either. It simply
   awaits whatever task the patched method returns, on the main thread's synchronization context.
4. `EftClientBackendSession.LocalRaidStarted` is `async`; `ArenaLocalRaidStartedPatch` patches it with a Prefix that can
   return `false` plus a task in `__result` (the existing refusal already does this) and a Postfix that still runs.

Flow:

- At the top of the Prefix a call that is not the wait's own marked second pass calls `ArenaPostRaidSettleWait.Supersede()`
  (new negotiation: every older wait ends). Right after `RefreshAvailability()` (the ping that carries the member) and
  before anything is armed, `ArenaPostRaidSettleWait.Plan(...)` decides. A plan exists only for an ARENA start (this
  branch is after the ordinary-raid return and the Fika refusal), with a positive remaining time whose total (remaining
  plus a 1 s margin) is at most the 45 s cap, on the first pass, and with no arm, armed flag or ordinary lifecycle in
  play. At that point `ArenaSession.ClearArmed` and the pending-arm cancellation of the earlier lines have run (a failed
  cancellation throws as today), so `ArenaSession.ArmedForNextRaid`, `ArenaServerClient.HasPendingArm` and
  `HasOrdinaryLifecycle` are false; `Plan` takes them as inputs and refuses to wait otherwise, which also keeps the
  outer Postfix (`ArmedForNextRaid || HasPendingArm` or `HasOrdinaryLifecycle`) from wrapping the waiting task. If
  they were not false there would be no wait and today's path.
- With a plan the Prefix returns `false` and `__result = WaitThenStartAsync(...)`: an `async` method that waits in
  one-second `Task.Delay` slices (no sleep, no spin; the continuation resumes on the Unity context the Prefix ran on,
  like `ArenaPmcVoice`'s `Task.Delay`), then marks one pass for exactly these `LocalRaidSettings`
  (`AllowOnePass`), calls `__instance.LocalRaidStarted(settings)` again so the complete patched path (Prefix, original,
  Postfix) runs normally, and revokes the mark as soon as that synchronous call returns.
- The second pass: the Prefix consumes the mark (`ConsumeOnePass`: any call consumes it, only the matching settings
  inherit it) and so can never wait again; the ping inside it is the one it always made. If the window is over, the
  start runs as if the player had waited by hand. If the server still refuses, the Prefix throws exactly today's
  exception and the wait's task faults with it: same message, same cleanup (the compatibility cleanup, the exact
  failed-start cancellation, `InGameStatus.InRaid = false`), same state afterwards.
- Abort conditions, polled before every slice and once at the end (`SettleWaitAborted`): a newer negotiation began
  (the epoch moved), the Arena selection ended, or `InGameStatus.InRaid` is gone (what `OnGameEnd` and the refusal path
  reset). The wait then starts nothing, arms nothing and faults with "Arena start cancelled while waiting for
  PitFireTeam to finish saving the previous raid." (cause `OperationCanceledException`). A wait superseded by a newer
  negotiation touches no shared state at all (that negotiation owns the flag, the compatibility state and any arm); an
  aborted wait of the current negotiation does what the refusal does without a server arm to cancel (none exists).
  Leaving the loading screen is not possible at this point (item 2); quitting the application ends the process; a
  second raid started during the wait is the supersede case.
- The text on the DEPLOYING screen: EFT's own matching status, the line that shows "Local game starting..." and
  "Preparing the game..." there (`TarkovApplication.Matchmaker.UpdateMatchingStatus`, bound by
  `MatchmakerTimeHasCome.ChangeStatus`). `ArenaPostRaidSettleStatus` writes "Arena: waiting for PitFireTeam to finish
  saving (N s)..." once per second; a failure is a Debug line. No new UI.
- Logging: one Debug line when a wait starts; a Warning when one ends without starting. Only Debug for anything that
  describes play.

What takes today's path unchanged, with no additional request: ordinary raids (the wait is after the ordinary
return), raids with Fika, an Arena start whose ping has no member (no window, an older server, a session that is not
Idle), a remaining time above the cap, and the second pass of a wait.

## Checks

- xunit `PostRaidSettleRemainingTests` (server: idle plus window, idle without window, not Idle with the refreshed guard
  window, another and an unknown session, expiry clock edges and rounding, the window still 30 s and the refusal
  agreeing with the reported time, read-only, the ping member) and `PostRaidSettleWaitTests` (client logic: cap and its
  edge, one pass, supersede, slices and countdown, no blocking, abort at every poll, exactly one start, a failed start
  leaves no mark, bounded re-entry, a failing status sink).
- `tools/ArenaStartErrorChecks` (real Prefix, Postfix and ping parser; Harmony emulated by a re-entrant stand-in):
  ping parsing (absent, zero, negative, float, string, null, big number), wait then arm, nothing armed or requested while
  waiting, the outer Postfix leaving the task alone, cap, refusal after a wait equals today's refusal state and exact
  cancellation, no endless re-entry, ordinary and windowless and Fika starts, abort by raid flag and by selection,
  supersede by a newer negotiation. 11 new compiled mutants, each rejected on its named assertion: no cap, wait on an
  ordinary raid, arming during the window, endless re-entry (three ways), a swallowed cancel, no supersede, a superseded
  wait that clobbers the newer negotiation, zero and overflowing ping values.
- `NativeMenuChecks` stand-in `EftClientBackendSession` gained an optional `OnLocalRaidStarted` hook (unset it still
  throws as before). The sources of `ArenaPostRaidSettleWait` are linked into `NativeMenuChecks` and
  `CompactSessionUxChecks`, which compile the patch.

## Native run (2026-11-30, SPT-GPU-2)

Test build `0.7.0+c248c77e` (local test merge of `feature/team-assembly-speed` and this branch, client and server, NoDeploy,
Core 1.0.28; not for release), in the Arena session of the test host, PitFireTeam installed, driven by gpu-run: one Fort
Team DM raid, left at once, the next started without a pause (gpu-run reaches the native start 26 to 29 s after the previous end).

| Server window | Raid end | Next start asked at | Wait logged | Armed | Match started |
|---|---|---|---|---|---|
| 43 s (test-only server, never committed) | 13:17:37.8 | 13:18:04.5 (26.7 s later) | 17.4 s | 13:18:22.2 | 13:18:30.7 |
| 43 s (the same) | 13:20:13.6 | 13:20:42.3 (28.7 s later) | 15.3 s | 13:20:57.9 | 13:21:06.7 |
| 30 s (the normal server) | 13:26:18.8 | 13:26:45.7 (26.9 s later) | 4.1 s | 13:26:49.9 | 13:26:58.4 |
| 30 s (the normal server) | 13:28:42.0 | 13:29:09.7 (27.7 s later) | 3.3 s | 13:29:13.1 | 13:29:22.0 |

(Local times, UTC+1; the two last rows are 26.9 and 27.7 s after the end, so the builds before this change refuse both.)
The DEPLOYING screen showed `Arena: waiting for PitFireTeam to finish saving (15 s)... (00:07)`; no Error line, no refusal,
no dialog in any of the four runs. The test server was put back to the normal one (30 s) afterwards and the last two rows ran on it.
Earlier the same day a start 29.5 s after the end was refused with the dialog (the old build), which is what this change replaces.

## Not done

- A wait that reaches the 45 s cap, an abort by leaving the loading screen and a real PitFireTeam squad were not run in
  the game.
- The dialog for a refusal that still happens (a window longer than the cap, a server whose window moved, a real PFT
  contract mismatch) is unchanged.
