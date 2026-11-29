# Team assembly speed: probe, 0.25 s start checks, assembly timer (2026-11-29)

Branch `feature/team-assembly-speed` (worktree `D:\SPT41\Development\ArenaMode-assembly`, cut from `master` `4a610251`),
not merged. The owner approved exactly three changes after an investigation of the Team DM / Domination assembly
(`artifacts/team-assembly-20261129/analysis.json`): 89 to 98 % of the 20 to 60 s from "Arena match started" to the
"Assembling -> Countdown" phase line is EFT's `BotCreationData.Create` per bot, one bot after another per faction. Not
approved and not done: starting the countdown before the last bot is in, overlapping preparations, any change to
`TeamDeathmatchPopulation`'s single flight.

## A. Preparation probe (no behaviour change)

Files: `ArenaMode.Client/Bots/TeamPreparationProbe.cs` (hooks, records), `TeamPreparationProbePolicy.cs` (pure text and
sums, linked by `ArenaMode.Tests`), the call site in `BurstSpawnService.SpawnPair`, `BotLoadBoost` (counters, one Debug
line, per-frame sample).

What actually runs (decompile-verified, `_decompiled/`): the call site passes `spawner._botCreator`, a `BotCreatorClient`
(`EFT/LocalGame.cs:163-171`), not a `BotProfileClient`. `BotCreationData.Create` (`BotCreationData.cs:64-95`) takes
`FillCreationDataWithProfiles` only for a `BotProfileClient`; otherwise it loops `count` times (1 on the TDM path) over
`botCreator.GenerateProfile`. `BotCreatorClient.GenerateProfile` (`BotCreatorClient.cs:211-218`) awaits
`_creatorProfile.CreateProfile`; `BotProfileClient.CreateProfile` (`BotProfileClient.cs:162-210`) calls
`GetNewProfile(data, withDelete)` (`ABotProfileCreator.cs:164-171`, virtual, not overridden by the profile client: pool
draw via `data.ChooseProfile`, null on a miss). A miss awaits `_backEndSession.LoadBots`, then calls `data.ChooseProfile`
again; both paths end in `ObjectsFactory.LoadBundlesAndCreatePools(PoolsCategory, ..., ICollection<ResourceKey>, ...)`
(`ObjectsFactory.cs:778`; the call passes a `ResourceKey[]`, which binds to this overload, not to the `Pools` one at :715).
`FillCreationDataWithProfiles` and `BotCreationData.AddProfiles` are never reached, so the first version of the probe (hooks on
them) would have printed `n/a` on every line.

Hook chain: prefix `BotProfileClient.CreateProfile(BotCreationData, CancellationToken, bool)` (binds request to data);
postfix `ABotProfileCreator.GetNewProfile(BotCreationData, bool)` (`__result == null` = miss, otherwise pool hit);
postfix `BotCreationData.ChooseProfile(List<Profile>, bool)` (on a recorded miss with a non-null result: end of the backend
round trip and hand-off owner for the bundle call); prefix on the `PoolsCategory` `LoadBundlesAndCreatePools` overload.

Attribution: no AsyncLocal, no wrapped or continued EFT task. The call site announces the request
(`TeamPreparationProbe.Begin`) right before `Create` and closes the ambient binding right after `Create` returned its
task (`SyncReturned`, in a `finally`); `Create`'s synchronous part runs up to the `CreateProfile` prefix, which binds the
request to that exact `BotCreationData`. The second `ChooseProfile` (LoadBots continuation) is followed synchronously by the
bundle call, so the bundle hook takes the record that call just chose for; a null result or a pool-hit `ChooseProfile`
never sets the owner, so no stale owner can be consumed by the other faction. On a pool hit everything up to the bundle call
is synchronous inside `Create`, where the ambient binding still names the request. The end of `Create` is the call site's
own `await`; the probe line is written there. Every hook starts with `ArenaSession.IsActive` and a null check of two static
slots that only `Begin` fills (explicit-faction preparation of an armed raid). `ArenaMode.Tests` pins the targets on the
source and rejects a re-target to `FillCreationDataWithProfiles`/`AddProfiles`; the hooks themselves still need a GPU run.

Lines (Debug; request ids match `Team Deathmatch preparing USEC request 3.` and `Team Deathmatch preparation request 3
(pmcUSEC): ...`):

```
Team Deathmatch preparation probe: request 3 (USEC): create=12.431s = backend 11.208s (LoadBots round trip) + bundles 1.020s (36 prefab keys) + other 0.203s; frames=734, mean frame 16.9 ms, max frame 61.2 ms; load boost active during it.
Team Deathmatch preparation probe: request 7 (BEAR): create=0.812s = backend 0.000s (pool hit, no backend call) + bundles 0.700s (20 prefab keys) + other 0.112s; frames=40, mean frame 20.3 ms, max frame 33.4 ms; load boost not active during it.
Team Deathmatch assembly summary USEC: 5 requests, create sum 34.210s max 14.103s, backend sum 28.001s (3 pool hits), bundles sum 5.100s.
Arena load boost engaged 4.2s into loading (step budget x1.00 per frame).
```

The summary pair (USEC, BEAR) is written once, when the match goes live. Frames are `Time.frameCount` deltas; the mean
is the real time over them; the maximum is the longest `unscaledDeltaTime` seen by `BotLoadBoost.Tick`, which already
runs every frame. "Load boost active" means held when the Create began or engaged while it ran.

Known limits: the "prefab keys not yet loaded" count is not read (`ObjectsFactory._loadedBundlesPaths` is value-keyed, a
linear scan per key inside a loading frame); the backend part includes the frame the continuation waited for; a Create
that throws leaves its record until the next request of that faction or the raid reset; a request whose `Create` did not
pass the profile client reports `backend n/a`.

## B. 0.25 s start checks

`TeamDeathmatchMode.Tick` keeps its 1 Hz tick (`_nextTick`) for everything. Between two such ticks `TickFastMatchStart`
runs every `TeamDeathmatchStartCadence.FastSeconds` (0.25 s of simulation time) and does exactly one thing:
`EvaluateMatchStart`, the match-start half the 1 Hz tick used to inline: the ready expression (moved verbatim), then
`TickMatchStart(ready)` (phase transition, countdown end -> `TryOpenForCombat` and its polling, Domination
`VerifyTeamPaths`/`UpdateStart`), then the one-time live announcement and summary. Refill, `Retire`,
`ValidateActivations`, the roster removal, the unowned-body sweep, relation reconcile, scoreboard sync and the stall
report stay on the 1 Hz tick.

Safety: the fast check runs only when the last 1 Hz tick ran every validation to its end (`_lastFullTickClean`; every
early return, failure or unreadable roster leaves it false) and only in the phases Assembling and Countdown; any event
that sets `_nextTick = 0f` (arrival, respawn, local death) makes the next frame a full tick anyway. The ready expression
reads live state; the only state a fast check can see stale is the `_bots` list and activation bookkeeping, and stale
can only make the roster look not ready (counts are alive-filtered, a dead or non-Active body blocks), never ready.
Faction/group checks, unowned bodies and scoreboard drift ran at most one second earlier and fail the match at the next
full tick. A lost readiness resets the countdown to Assembling at the fast check (the policies are unchanged); the
countdown is never shortened (it is 3 s of simulation time from the transition); `TryOpenForCombat` is entered no earlier
than the countdown end, uses `Time.time` as before and throws at its watchdog as before (the fast path fails the match
with the same message as the full tick). Expected gain: up to about one second per match at each of the two waits.

## C. Assembly timer

HUD status line and match notice heading while assembling: `ASSEMBLING TEAMS` becomes `ASSEMBLING TEAMS · 0:23` (minutes
and whole seconds of simulation time since assembly began, `m:ss`, minutes keep counting past 59). Elapsed time only; no
estimate. The clock starts at the first tick past the arena-area gate and keeps running if readiness is lost during the
countdown. The counts line is unchanged. Readers of the old text: only the repository's own harnesses
(`TeamDeathmatchRuntimeChecks`, `TeamGiveUpChecks`) compared the heading with `==`; they now use `StartsWith`. Nothing in
`UiBridge/tools/gpu-run`, its README or its tests reads `ASSEMBLING TEAMS`, `START IN` or the phase line.

## Checks

xunit `TeamAssemblySpeedTests` (cadence decision, elapsed formatting, probe lines and sums);
`TeamDeathmatchRuntimeChecks/AssemblyCadenceChecks.cs` (fast ready, countdown never shortened, gate polling, refill stays
at 1 Hz, clean-tick gate, timer text for Team DM and Domination, one summary) with seven mutants in
`Verify-Regression.ps1`; `BurstIntegration` pins the probe's bracket around `Create` (two mutants).
