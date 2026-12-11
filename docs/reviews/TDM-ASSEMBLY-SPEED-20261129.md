# Team assembly speed: probe, 0.25 s start checks, assembly timer (2026-11-29)

Branch `feature/team-assembly-speed` from `master` `4a610251`, merged into `master` as `af73d1c9` on 2026-11-30 (not pushed). The owner approved exactly three changes after an investigation of the Team DM / Domination assembly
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

Runner pass over `9ec59088` (`Run-ArenaVerification.ps1 -ChangedSince master -Parallel 6`): 86 selected steps, 83 passed,
xunit 4,965 passed and 3 known skips; `IcebergTeamBoxChecks`, `BlockTeamBoxChecks` and `SkybridgeTeamBoxChecks` failed on
the known `OfflineSessionHelperTests` parallel-load cases (one each) and passed when run again alone (`-Parallel 1`).

## Native run (2026-11-29, SPT-GPU-2)

Test build `0.7.0+74aaced3` (client and server, NoDeploy, against Core 1.0.28; ArenaMapPort `0.7.0+872db46`),
installed on the VM and both GPU hosts (backup of the previous state: `D:\SPT41-Backups\team-assembly\20261129-213940\`),
driven on SPT-GPU-2 in the Arena session (the host carries mods outside the whitelist). Nine scenarios, all passed; evidence
(ignored) under `artifacts/team-assembly-20261129/native/<run>/`. Times below are local (UTC+1); the evidence is UTC.

**A works on the real path.** Every team-bot request logged its probe line, for example (Fort 10v10, 21:44:30):
`Team Deathmatch preparation probe: request 2 (BEAR): create=12.438s = backend 0.853s (LoadBots round trip) + bundles
11.585s (134 prefab keys) + other 0.000s; frames=1309, mean frame 9.5 ms, max frame 705.7 ms; load boost active during
it.` and later `request 3 (BEAR): create=2.122s = backend 0.000s (pool hit, no backend call) + bundles 2.122s (83 prefab
keys)`. The summary of the same run: `USEC: 10 requests, create sum 73.338s max 12.886s, backend sum 0.843s (9 pool
hits), bundles sum 72.493s` and `BEAR: 9 requests, create sum 61.619s max 12.438s, backend sum 0.853s (8 pool hits),
bundles sum 60.765s`. So the backend is one LoadBots round trip per faction (0.57 to 0.85 s in every run, the first
request; all later profiles come from the pool), and **98.8 % of the preparation time is
`ObjectsFactory.LoadBundlesAndCreatePools`** for the profile's 83 to 185 prefab keys. The mean frame stayed at 9 to 17 ms
while loading. The probe stayed silent in Deathmatch (not a team call site), as designed.

**B.** Gate opening is noticed 1.23 to 1.27 s after the release in all eight team runs (before: 2.00 to 2.01 s at the same drive
scale 0.5, [the Fort/Skybridge report](../reports/2026-11/GPU-FORT-SKYBRIDGE-20261129.md)); the countdown phase line to
`Live` takes 4.25 to 4.29 s (before 5.00 to 5.01 s). About 0.75 s saved per match, as estimated. Domination on Skybridge
went through `Domination points verified` and `Domination objective routes from both opened team boxes verified`.

**C.** The HUD showed `ASSEMBLING TEAMS · 0:01` in the status and the notice line at the start of the Fort 10v10
assembly and counted on (`· 0:3x` read 28 s later).

**Two existing levers tried, neither helps** (Fort and Skybridge Team DM 10v10, set through the bridge with
`persist=false`, set back after; the `.cfg` kept its values):

| Run (local start) | Setting | Assembly (match started -> countdown) | First request per side | Later requests, median | Seconds per 100 prefab keys, median |
|---|---|---|---|---|---|
| Fort, 21:43:48 | defaults (budget x1, async priority Game) | 74.8 s | 12.4 / 12.5 s | 6.47 s | 5.75 |
| Fort, 21:47:27 | `BotLoadBoostBudget` 3 | 79.0 s | 13.5 / 13.8 s | 6.32 s (293 frames at 17.1 ms instead of 468 at 11.6 ms) | 4.18 |
| Fort, 21:50:06 | `BotLoadBoostAsyncPriority` High | 57.9 s | 9.1 / 9.1 s | 5.22 s | 3.38 |
| Fort, 21:52:31 | High again | 51.3 s | 6.0 / 7.5 s | 4.09 s | 2.83 |
| Skybridge, 21:54:37 | High | 31.8 s | 6.8 / 7.2 s | 2.06 s | 1.46 |
| Skybridge, 21:56:39 | Game (control) | 35.9 s | 8.3 / 8.7 s | 2.54 s | 1.94 |
| Fort, 21:58:31 | Game (control) | 36.9 s | 5.3 / 8.4 s | 1.22 s | 1.08 |

A larger step budget buys fewer, longer frames and no time. The async priority looked like a gain until the control
runs: with the default again, in the same warm game process, both maps assembled as fast or faster. What the runs show
instead is **warmth**: the first team raids of a fresh game process are slow (Fort 10v10 61.7 to 79.0 s), later raids in
the same process are about twice as fast (Fort 36.9 s, Skybridge 31.8 to 35.9 s), whatever the two settings say. Whether
that is the operating system's file cache or bundles EFT keeps loaded across raids is not separated. Both settings stay
at their defaults. Any comparison of assembly times needs runs in the same warm state.

Not run: a PitFireTeam squad, Tactical and Zombies (their spawn paths do not use the probe or the fast check), a cold
start per setting.

## D. Loading experiment for the assembly window (2026-12-11, developer switches, both off)

The owner's question was why the bundle loading is slow at all and whether something throttles it. It is throttled by
the game: once a raid has started `BundleLock.MaxConcurrentOperations` is 1 (TarkovApplication.cs:813, 2896, 3017 in the
decompile; unlimited again at :3071 when the raid is left), and `ObjectsFactory.LoadBundlesAndCreatePools` asks for all
bundles of one bot at once and then waits for them one after another. Each bundle is a chain of steps that cost a
frame apiece (the dependency graph's update, the file check's return to the main thread, `LoadFromFileAsync`,
`LoadAllAssetsAsync`, the token), so a cold assembly is bound by frames times bundles. The owner's word for the
experiment: build the switch and measure it on GPU-2; during the assembly the frame rate does not matter.

What was read before building (five readers, decompile and source; `artifacts/assembly-burst-20261211/study.json` in
the main checkout, ignored):

- Nothing relies on the 1 for correctness. The dependency order comes from `DependencyGraph.ProcessPendingLoads`, which
  starts a bundle only when none of its direct dependencies is unloaded or loading; the lock is a bare counter without
  a queue. The loading screen runs the same loader unlimited. Only `TarkovApplication` writes the limit, and never
  during a raid.
- `EasyBundle.LoadingCoroutine` has no `try/finally`: an exception after `Lock()` leaks a slot. At the game's limit of
  1 that blocks every later load; at a higher limit it costs one slot for as long as the limit is lifted, and blocks like at the game's own limit once the limit is handed back. The summary line below prints the counter at the
  end of the window so a leak shows.
- The frame rate does matter. A waiting step re-queues itself, so in force mode the scheduler spins on it until the
  step budget is spent (`JobScheduler.ExecuteContinuations`); a larger budget makes every wait that costs a frame cost
  a frame of that length. That is what the budget run of 2026-11-29 showed. The second switch exists to measure it
  with the limit lifted.

**The window** is `TeamDeathmatchMode.IsAssemblingTeams`: a current match, the roster not yet announced ready, phase
`Assembling`. Damage and scoring are off and the start booths are closed. The countdown is not part of it (the gates
open there). It is read from the match every frame and has no latch: a countdown, a native stop, the raid's end and a
session reset close it. A countdown that loses readiness opens it again. Team Deathmatch and Domination only; Tactical
and Zombies assemble through other paths and are untouched.

**Diagnostics/TeamAssemblyBundleLoads** (1 to 256, default 1 = the game's own, nothing written). While the window is
open the limit is lifted to this number, and handed back when it closes. `TeamAssemblyLoadPolicy` keeps the game the
owner of the number: it lifts only from the game's in-raid value 1; a hold counts as its own only while the lock still
reads what it wrote, and is forgotten without a write otherwise (the game's reset on leaving the raid is never
answered); handing back writes 1 and only over its own number. Lowering the limit never touches a load in flight.
`TeamAssemblyLoad` reads the lock through the protected `ClientApplication.BundleLock` field and fails open: a lock it
cannot read is never written, and the summary says "not readable".

**Diagnostics/TeamAssemblyStepBudget** (0 to 50, default 0 = off). Replaces Bot Load Boost Budget (range 0.25 to 3)
while the window is open; `BotLoadBoost` re-applies the budget under its own hold when the window opens or closes.

**Lines (Debug, one pair per window).** `Team assembly loading: bundle limit 1 -> 8 (0 in flight).` on a write, and when
the window closes `Team assembly loading: window 41.2s (assembly ended), 1904 frames, mean frame 21.6 ms, max frame
480 ms; bundle limit 8 (setting 8, step budget setting 0, async priority Game); a bot load in flight 97% of the time,
bundles loading 78%, at the limit 12%; peak 8 bundles at once, 0 in flight at the end.` The line is written with both
switches off as well: at the limit 1 the share "at the limit" says how much of an assembly waits behind the lock.

Not built: a higher frame rate for the window (GPU-2 runs under its limit of 120 during an assembly, so it would show
nothing there), pool building at `Immediate` priority, the dependency graph's `RETAIN_COUNT_FOR_AWAIT`.

Checks: `ArenaMode.Tests/TeamAssemblyLoadPolicyTests.cs` (the limit rules, the window sums, the line). The Unity half
has no harness; it is a developer measurement.
