# Team assembly speed: probe, 0.25 s start checks, assembly timer (2026-11-29)

Branch `feature/team-assembly-speed` from `master` `4a610251`, merged into `master` as `af73d1c9` on 2026-11-30 (pushed; part of release 0.8.0). The owner approved exactly three changes after an investigation of the Team DM / Domination assembly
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

## D. Bundle limit lifted for the assembly window (2026-12-11; ships at 8, the step budget off)

Result in one line: on SPT-GPU-2 the game's in-raid limit of one bundle at a time is most of an assembly's time. Lifted
to 8 or more for the assembly window, a Fort 10v10 assembly takes 10 to 17 s instead of 46 to 74 s (numbers and the one
open risk under "Native run of D" below). One host, one map, one mode. The bundle limit ships at 8 (the owner's decision
of 2026-12-11 after that run; 1 restores the game's own limit). The step budget stays off: every value measured was
slower (10) or no faster (0.25).

The owner's question was why the bundle loading is slow at all and whether something throttles it. It is throttled by
the game: once a raid has started `BundleLock.MaxConcurrentOperations` is 1 (TarkovApplication.cs:813, 2896, 3017 in the
decompile; unlimited again at :3071 when the raid is left), and `ObjectsFactory.LoadBundlesAndCreatePools` asks for all
bundles of one bot at once and then waits for them one after another. Each bundle is a chain of steps that cost a frame
apiece (the dependency graph's update, the file check's return to the main thread, `LoadFromFileAsync`,
`LoadAllAssetsAsync`, the token), and at the limit of 1 one bundle runs behind the other. That this queue bounds a cold
assembly was the expectation, and the run below shows it; how one bundle's time splits into frames, the disk and the
processor is not separated. The owner's word for the experiment: build the switch and measure it on GPU-2; during the
assembly the frame rate does not matter.

What was read before building (five readers, decompile and source; `artifacts/assembly-burst-20261211/study.json` in
the main checkout, ignored):

- Nothing relies on the 1 for correctness. The dependency order comes from `DependencyGraph.ProcessPendingLoads`, which
  starts a bundle only when none of its direct dependencies is unloaded or loading; the lock is a bare counter without
  a queue. The loading screen runs the same loader unlimited. Only `TarkovApplication` writes the limit, and never
  during a raid.
- `EasyBundle.LoadingCoroutine` has no `try/finally`: an exception after `Lock()` leaks a slot. At the game's limit of
  1 that blocks every later load; at a higher limit it costs one slot for as long as the limit is lifted, and blocks
  like at the game's own limit once the limit is handed back. The summary line below prints the counter at the end of
  the window so a leak shows.
- The frame rate does matter. A waiting step re-queues itself, so in force mode the scheduler spins on it until the
  step budget is spent (`JobScheduler.ExecuteContinuations`); a larger budget makes every wait that costs a frame cost
  a frame of that length. That is what the budget run of 2026-11-29 showed. The second switch exists to measure it
  with the limit lifted.

**The window** is `TeamDeathmatchMode.IsAssemblingTeams`: a current match, the roster not yet announced ready, phase
`Assembling`. Damage and scoring are off and the start booths are closed. The countdown is not part of it (the gates
open there). It is read from the match every frame and has no latch: a countdown, a native stop, the raid's end and a
session reset close it. A countdown that loses readiness opens it again. Team Deathmatch and Domination only; Tactical
and Zombies assemble through other paths and are untouched.

**Performance/TeamAssemblyBundleLoads** (1 to 16 since the owner narrowed it on 2026-12-12, 1 to 256 while it was
measured, so the runs at 32 and 64 in this record cannot be set any more; default 8; 1 = the game's own limit, nothing
written; bound under `Diagnostics` until the owner moved it on 2026-12-11, so it now shows without the F12 menu's
advanced filter, as `Team Assembly: Bundles At Once`). While the window is open the limit is lifted to this number, and
handed back when it closes. `TeamAssemblyLoadPolicy` keeps the game the owner of the number: it lifts only from the
game's in-raid value 1; a hold counts as its own only while the lock still reads what it wrote, and is forgotten without
a write otherwise (the game's reset on leaving the raid is never answered); handing back writes 1 and only over its own
number. Lowering the limit never touches a load in flight. `TeamAssemblyLoad` reads the lock through the protected
`ClientApplication.BundleLock` field and fails open: a lock it cannot read is never written, and the summary says "not
readable". After any failure nothing more is lifted in that raid, and a limit still held is handed back (one Warning per
raid).

**Diagnostics/TeamAssemblyStepBudget** (0 to 50, default 0 = off; a developer measurement, no value measured was
faster). Replaces Bot Load Boost Budget (range 0.25 to 3) while the window is open; `BotLoadBoost` re-applies the budget
under its own hold when the window opens or closes.

**Lines (Debug).** `Team assembly loading: bundle limit 1 -> 8 (0 in flight).` on every write of the limit (a pair per
assembly at the default of 8, none at 1), and when the window closes `Team assembly loading: window 17.6s (assembly
ended), 1401 frames, mean frame 12.6 ms, max frame 814 ms; bundle limit 8 (setting 8, step budget setting 0, async
priority Game); load boost 89% of the time at step budget 1; a bot load in flight 87% of the time, bundles loading 89%,
at the limit 22%; peak 8 bundles at once, 0 in flight at the end.` (a measured line, 2026-12-11). The line is written at
a limit of 1 as well: there the share "at the limit" says how much of an assembly waits behind the lock. "load boost ...
at step budget" is the share of the window in which Bot Load Boost held the scheduler and the budget it applied there;
the step budget switch acts only in that share. A failure writes one Warning per raid: `Team assembly loading failed;
nothing more is lifted in this raid: <message>`.

Not built: a higher frame rate for the window (GPU-2 runs under its limit of 120 during an assembly, so it would show
nothing there), pool building at `Immediate` priority, the dependency graph's `RETAIN_COUNT_FOR_AWAIT`.

Checks: `ArenaMode.Tests/TeamAssemblyLoadPolicyTests.cs` (the limit rules, the window sums, the line, and the shipped
defaults and ranges read from the source). The Unity half has no harness. It ran in the game on 2026-12-11 (below) with
the values set at run time; the default of 8 ran as the shipped default on SPT-GPU-1 on 2026-12-11 (section below), the
hand-back after a failure (`14c67bf5`) has not run in the game.

## Native run of D (2026-12-11, SPT-GPU-2)

Test build `0.7.0+e4937195`, installed for the run; the previous build (`0.7.0+c248c77e`) and the `.cfg` were put back
from `D:\SPT41-Backups\assembly-burst\20261211-133851` afterwards and compared by hash on the VM and on the host. Fort
Team Deathmatch 10v10 in the Arena session. Every row is one fresh Arena process (START ARENA from the normal session),
so match 1 is the first team raid of its process; the rows are numbered in the order they ran. Each match is left right
after the gates opened, with 60 s in the menu before the next. The ten rows of the table ran with
`Performance/RaidBundleRelease` Off and `Diagnostics/DeveloperMode` on, every value set through the bridge with
`persist=false`. An eleventh process (c11) ran two more matches at a limit of 16 with the release at AfterEveryMatch, to
look at other changes ([report](../reports/2026-12/GPU-ENGINEFIXES-COMPAT-LOOK-20261211.md)); they are not in the table
and count among the 24 lifted and the 28 matches named below. Assembly is `Arena match started` to `Assembling ->
Countdown`; frame numbers and shares are from the window's own summary line. Evidence (ignored, main checkout):
`artifacts/assembly-burst-20261211/native/<row>/match-<n>/` with the log export and the report of every match, the
memory timeline per row, and `scripts/` (`arena_start.sh`, `matches.sh`, `assembly-diag.json`, `burst_summary.py`,
`series_table.py`, `remaining_recompute.py`).

| Row | Bundle limit | Other setting | Assembly, match 1 / 2 / 3 | Mean frame in the window | Share of the window at the limit | Errors | Peak working set / textures of the row |
|---|---|---|---|---|---|---|---|
| c01 | 1 (the game's) | - | 73.7 / 46.2 s | 9.9 / 10.8 ms | 86 / 82 % | 0 | 16.1 / 7.4 GB |
| c06 | 1 (control) | - | 58.6 / 60.2 s | 9.5 / 10.7 ms | 86 / 85 % | 0 | 16.1 / 7.0 GB |
| c02 | 4 | - | 23.3 / 18.6 s | 12.0 / 11.0 ms | 51 / 50 % | 0 | 16.3 / 7.1 GB |
| c10 | 8 | - | 17.3 / 14.0 / 13.3 s | 12.6 / 14.1 / 12.2 ms | 22 / 25 / 15 % | 0 | 18.1 / 8.8 GB |
| c03 | 16 | - | 16.1 / 12.8 s | 16.4 / 15.2 ms | 15 / 5 % | match 2: see below | 16.8 / 7.6 GB |
| c04 | 16 | - | 12.8 / 16.4 / 11.9 s | 15.7 / 14.7 / 15.7 ms | 15 / 13 / 4 % | 0 | 19.4 / 9.5 GB |
| c05 | 64 | - | 17.0 / 10.3 / 13.7 s | 14.7 / 14.9 / 15.2 ms | 1 / 4 / 0 % | 0 | 17.3 / 8.6 GB |
| c07 | 16 | `BotLoadBoostAsyncPriority` High | 15.9 / 11.8 / 12.0 s | 14.3 / 14.1 / 14.3 ms | 13 / 5 / 5 % | 0 | 18.3 / 8.9 GB |
| c08 | 16 | `TeamAssemblyStepBudget` 10 | 20.9 / 18.1 / 16.7 s | 43.3 / 41.8 / 42.0 ms | 21 / 15 / 9 % | 0 | 18.9 / 8.8 GB |
| c09 | 16 | `TeamAssemblyStepBudget` 0.25 | 16.2 / 15.0 / 12.6 s | 11.7 / 11.0 / 12.2 ms | 5 / 12 / 6 % | 0 | 18.5 / 9.1 GB |

- **The limit is the throttle.** At the game's 1 the window stands behind the lock for 82 to 86 % of its length and
  takes 58.6 to 73.7 s in a first match and 46.2 to 60.2 s in a second. At 4 it is 23.3 and 18.6 s, at 8, 16 and 64 it
  is 12.8 to 17.3 s in a first match (mean of the four rows without another setting 15.8 s) and 10.3 to 16.4 s later
  (mean 13.2 s): about a quarter of the game's time, 40 to 50 s less per match on this host. The peak number of bundles
  loading at once reached the limit in every lifted match.
- **Nothing is gained beyond about 8.** 8, 16 and 64 overlap; at 64 the window is at the limit for 0 to 4 % of its
  length. What is left is not the lock.
- **The async upload priority changes nothing** on top of a lifted limit (c07 against c03 and c04), as on 2026-11-29.
- **The step budget does not help.** Ten times the budget makes frames of 42 ms instead of 15 and the assembly slower
  (16.7 to 20.9 s; one row of three matches). A quarter makes frames of 11 to 12 ms and an assembly time inside the
  default's spread (12.6 to 16.2 s). The owner's remark stands as far as it goes: a low frame rate during the assembly
  would be acceptable. It buys nothing, though: the waits that cost a frame get longer with the frame.
- **Frames.** The lift costs about 4 to 5 ms of mean frame time during the window, matches compared by their position in
  the process (rows without another setting: 9.5 to 10.8 ms at 1, 12.2 to 16.4 ms at 8 and above). The longest frame of
  a window is 0.7 to 1.3 s in every row, at the limit of 1 as well (711 to 1025 ms there); it is not ArenaMode's
  (below).
- **Memory.** Peaks of 16.1 to 19.4 GB working set and 7.0 to 9.5 GB of textures follow the number of matches of a row
  (two or three, release off), not the limit: c05 at 64 with three matches is below c04 at 16 with three.
- **The limit is handed back every time.** Every lifted window logs `bundle limit 1 -> N (0 in flight)` and `N -> 1 (0
  in flight)` and ends with 0 in flight (all 24 lifted matches, checked by script in the log exports): no leaked slot.
- **Warmth is not separated here.** c01 repeats the earlier picture (a second match faster than the first), the control
  c06 does not (58.6 and 60.2 s). Compare rows of the same position only.

**One match with errors; the likely cause is a bot weapon generated without a magazine.** In c03, match 2, the game
logged 382 `NullReferenceException`s (host log kept in `c03-L16/hostlog/`): `BotReload.get_MaxBulletCount` under
`SAINBotSuppressClass.CalcAmmoRatio`, `TrySuppressAnyEnemy`, `SeekCoverAction.OnSteeringTicked`,
`SAINMoverClass.ManualUpdate`. They came in three runs. Five within 0.09 s from 14:09:45.58 on, 2.6 s before the
countdown began and the limit was handed back. Then 289 at about 67 a second, starting 0.6 s after the countdown began,
and after a gap of 0.7 s another 88, until the harness left the match about 3 s after the gates opened. So 377 of the
382 were thrown with the limit back at 1, and they did not stop by themselves: how long they go on in a played match is
not known. The first five came 42 ms after USEC request 17 was admitted, which is probably a coincidence in time: that
bot was still PreActive when it was admitted, SAIN's per-frame loop holds only bots that have reached the Active state,
and when this one reached it is not logged. The game's getter dereferences the weapon's current magazine without a null
check (BotReload.cs:178-193; `BulletCount` below it does check), and SAIN calls it every frame while a bot seeks cover
and tries to suppress (the installed SAIN 4.5.1 was decompiled twice and matches the source there). A frame can show at
most one exception: the first throw ends SAIN's loop over all bots for that frame (`BotManagerComponent.ManualUpdate`
has no try/catch), so the bots after the faulty one are not ticked in such a frame, and a second bot with the same fault
would not show. What fits is a bot whose weapon had no magazine in its slot whenever SAIN asked; the trace names no bot.
It did not come back: the rows c04 to c10 read all 19 bots right after the gates opened (`assembly-diag.json`: weapon,
magazine size, reloading), and in the 18 lifted and 2 control matches read that way every bot had a readable magazine in
the weapon in its hands. One of 24 lifted matches in all and none of the 4 matches at the limit of 1, which is too few
to tell the two apart; none in any other kept log.

**What was read about the cause (2026-12-11).** A first reading (four readers on the game, SAIN and ArenaMode;
`artifacts/assembly-burst-20261211/magless-investigation.json`) found no path on which loading bundles side by side
empties a magazine slot: a profile's item tree is built from the server's answer before its bundles are requested, a
reload swaps the magazine in one step of the item model, a failed pool load can only lose a visual, and ArenaMode does
not edit bot weapons. The owner's guess was a faulty weapon of a mod, possibly WTT-Armory (installed 2026-11-21). Two
more rounds (`artifacts/assembly-burst-20261211/sain-wtt/`: notes 01 to 14, the scripts and the decompiled generator)
found this:

- The bot generator can send a weapon without a magazine. Bot weapons in this installation are built by APBS 2.4.1
  (`enableModdedWeapons` on; the Arena's Maximum difficulty is its tier 7). When no magazine of its pool is compatible
  with the parts already chosen, an optional `mod_magazine` slot stays empty: the validity check looks at required slots
  only, and nothing retries. The server says so at Debug only, as the pair `Unable to find compatible mod of type:
  mod_magazine, in slot: mod_magazine reason: Blocked` and `Unable to find magazine for weapon: <id> <name>, using mag
  template default: <id>`. The "default" in it picks the type of the spare magazines in the vest; the weapon stays as it
  is. The client takes the weapon as sent (building a profile drops an item only with an Error line, and the failing
  process has none), and `MaxBulletCount` can throw only for a missing magazine.
- In the logs that happens to the game's own AXMC (`627e14b21713922ded6f2c15`; at tier 7 in the pmcUSEC long-range pool
  as first and as second primary, weight 25 of 240, with smaller weights from tier 4 up, and in no pmcBEAR pool).
  WTT-Armory's .300 WM barrel (`68a3862e...`, `db/CustomItems/WeaponAXMC_300WM.json`) lists the game's .338 bolt
  (`62811cd7...`) as conflicting, and by the code read it is added to the barrel slot of the game's AXMC receiver and
  from there to APBS's pool for that slot (no dump of the pool at run time exists). APBS builds the pistol grip with
  chassis, receiver and barrel first, then the bolt, then the magazine (`SortModKeys` and the key order of its pool).
  With that barrel drawn the only bolt of the pool is blocked, the required slot falls back to the item database's other
  bolt (7.62x51, `62811d61...`), and the only magazine of the pool (`628120fd...`) lists that bolt as conflicting. The
  kept server logs hold the pair 8 times for the AXMC, on pmcUSEC and marksman bots, all since 2026-11-21, the day
  WTT-Armory was installed, and none in the logs before it, which go back to 2026-08-27 (how often an AXMC was generated
  before is not known); the only other weapon with it is the game's G36 on scav-type bots (521 times since 2026-08-27, a
  mount of its preset). The one kept tier-7 generation record has an AXMC on 3 of 135 bots, and one of them, a second
  primary, matches by its time the pair at 14:33:09 UTC in the Arena server log of the same day (the pair names no bot).
  That match had no exception, which says nothing either way: the bot was generated about 6 s before the harness left
  the match and may never have spawned. In the record the share is 1 of 3, in the offline model below about three of
  four builds.
- No weapon of WTT-Armory or WTT-ContentBackport itself was found faulty. All 94 have a magazine slot with a valid
  filter, an offline model of the generator filled each in 2000 of 2000 builds (it leaves out scope rules, mod limits
  and banned attachments), and about half the bots that the harness read at the Maximum difficulty carry one (197 of
  380; none of the 380 held an AXMC), each with a readable magazine in the weapon in its hands. Four have a default
  magazine type that is missing or outside the slot's filter (Marlin M1894, Serbu Super Shorty, FN F2000 FDE, IWI Tavor
  X95 9x19); that value is used for spare magazines only.
- Not shown: that the bot of c03 was such a bot. The Arena server's log and APBS's `pmc_generation.json` of that match
  are gone (the Arena server tree is rebuilt on every enter, and the record names weapons without their parts), and
  nothing on the client names the bot or its weapon. What was found is made on the server, before any bundle loads; the
  bundle limit changes when bots are created and become active, not their items.

**Built on the owner's word (2026-12-11): the check that only logs.** `ArenaBotWeaponMagazinePatch`, a postfix on
`BotGenerator.PrepareAndGenerateBot` (the target of the team armband patch: the bot is finished and APBS's inventory is
in it), writes one Warning for every weapon of a bot of a live Arena raid that needs a magazine and has none: the bot's
name, role and level, the weapon's template name and id, its equipment slot, the mode and the map. A weapon needs a
magazine when it does not reload through its barrel and its template has a `mod_magazine` slot; internal magazines are
not exempt (the AXMC has one, in a slot its template does not require). It reads only, in every mode and with a
protected team as well, and looks at no bot outside the live Arena raid of exactly this session and map. The first 25 of
a raid are Warnings, the rest Debug. The rule and its mutants are in `ArenaBotWeaponMagazineCheck` and
tools/BotWeaponMagazineChecks; no generated bot with such a weapon was kept anywhere, so the rule is checked against
hand-made bots and every weapon of the installed database.

Not built and not changed, each the owner's decision: a guard (smallest: a prefix on SAIN's `CalcAmmoRatio` in
`ArenaMode.BigBrainCompat` that answers 0 for a missing magazine, with one warning naming the bot and its weapon);
keeping the private Arena server's log and `pmc_generation.json` of every separate Arena session (there the Warning
above is in that log; a raid hosted by the normal server writes it to the normal server's log, which is kept); and
outside ArenaMode an entry for the AXMC in the `weaponBlacklist` of APBS's `blacklists.json` (it is in the pmcUSEC and
scav pools of tiers 4 to 7) or a corrected conflict list in WTT-Armory's file.

**Shipped at 8 on the owner's decision (2026-12-11, `b88b1948`).** Not done at that point: a run on Domination, on a
second map, on a slower host, and a match played to its end with the limit lifted. The run on SPT-GPU-1 at the end of
this document did those the same evening. Still not run: a host with less memory or a hard disk, a ported map on a
slower host, and the hand-back after a failure in the game. The error above has a likely cause that is made on the
server before any bundle loads, but its bot was not identified; the logging check was built afterwards (above), the
guard is not. 1 restores the game's behaviour.

**What is left at a limit of 8 or more.** Numbers over the 11 matches of the four rows without another setting (c10,
c03, c04, c05), from `scripts/remaining_recompute.py` in the evidence folder. The reading is from the log exports and
the source by two readers and a third who recomputed it (`artifacts/assembly-burst-20261211/remaining-time.json`, their
scripts in `remaining-scripts/`); they took partly other sets of matches, so their numbers differ a little from these.

- The window is two chains, one per faction, each strictly one request after the other (the single flight of
  `TeamDeathmatchPopulation`; 10 USEC and 9 BEAR requests on Fort, the next one starts 2 to 14 ms after the previous
  admission). The longer chain's summed create time is 90 % of the window (85 to 91 %). Both chains are busy at the same
  time for 70 % of it (41 to 83 %); the faster one ends a median 3.0 s before the other (0.6 to 7.3 s), so sharing the
  work evenly between the two would save a median 1.5 s.
- Of a median window of 13.7 s, about 10.8 s (79 %) is bundle loading and pool building inside `BotCreationData.Create`
  on the longer chain. A later request takes a median 0.84 s over both chains (63 frames at 13.7 ms) and 1.06 s on the
  longer chain alone; the two requests of a match that span the long frame are left out of these. The rest: 0.23 s
  before the first request, 0.6 to 0.9 s for the `LoadBots` round trip in the first request of each side, about 1.0 s
  from the last admission to the countdown (0.8 to 1.5 s: the last bot becoming active, then the next 0.25 s check), and
  one frame of 0.7 to 1.3 s.
- That one frame is not ArenaMode's. It is ArenaMapPort's indoor surface pass: `[IndoorSurface] map=arena_prison
  enabled=False meshes=0 ... elapsedMs=627` to 1277 (median 946), logged 4.3 to 5.3 s after the match start in all 28
  matches of the day, at the limit of 1 as well; the window's longest frame is that number plus 52 to 105 ms. Both
  chains stand still for it.
- Why the step budget does not help: a later request of either chain takes a median 76 / 63 / 25 frames of 9.9 / 13.7 /
  51.6 ms at a budget of 0.25 / 1 / 10, that is 0.76 / 0.84 / 1.24 s (means 1.07 / 0.94 / 1.32 s; three matches each at
  0.25 and 10). In force mode the scheduler spends its whole budget in every frame, because a waiting step queues itself
  again (JobScheduler.cs:169-195): a frame lasts about 9.6 ms plus 4 ms times the budget, and the number of frames a
  request needs does not fall in proportion. Ten times the budget is clearly slower; a quarter is inside the default's
  spread.
- Not separable from the logs: how the 10.8 s split into reading and unpacking files, waits bound to a frame, building
  the pools, and the two chains slowing each other down (requests that run alone are 20 to 30 % faster in a comparison
  by position in the chain; plausible, not shown).
- Levers, none built and none measured: ArenaMapPort's pass outside the window or over several frames (0.6 to 1.3 s,
  another repository); the first `LoadBots` answers before the match start (0.6 to 0.9 s); the requests shared between
  the lanes or more lanes per side (1.5 s from the balance alone, more is unknown, and overlapping preparations within a
  side were not approved on 2026-11-29); shorter frames during the window, pool building at `Immediate` and loading in
  the loading screen (gain unknown). A limit above 8 and a higher step budget are ruled out by the table.

**The four changes of `37771a20`** (slide, team lasers, pool-token hook, bot renderer release) were looked at in the
game in the same session, without EngineFixes: [report](../reports/2026-12/GPU-ENGINEFIXES-COMPAT-LOOK-20261211.md).

## Native run on a second, slower host (2026-12-11, SPT-GPU-1)

SPT-GPU-1 has four cores (Xeon E-2314, no hyper-threading), 32 GB RAM, an RTX A2000 with 5.6 GB of graphics memory and a
SATA SSD (SPT-GPU-2 above: 12 GB of graphics memory); that was read from the host, the evidence files hold only the core
count and the RAM. It has no Arena installation, so the map is Factory. Everything ran in the normal session, hosted by
the normal server: with the whitelist of `feature/assembly-followups` nothing installed there keeps Arena out of it
(HiredOpsMapPort is installed; three "version differs from reviewed" notes, no conflict). 10v10 (19 bot requests), each
match left right after it went live, 60 s in the menu before the next; a value other than the default was set through
the bridge with `persist=false`. Process 1 ran the installed local test build `0.7.0+c248c77e` (the release is
`0.7.0+259d6dfb`), which cannot lift the limit; processes 2 to 4 the test build `0.7.0+91671a91`, installed for
the run (the product versions of the installed files; the logs show 0.7.0 and the file's time only). The
`0.7.0+c248c77e` build and the `.cfg` were put back from
`D:\SPT41-Backups\assembly-followups\20261211-212222` afterwards and compared by hash on the VM and on both hosts.
Assembly is `Arena match started` to `Assembling -> Countdown`; frame numbers and shares are from the window's own
summary line. Evidence (ignored, main checkout): `artifacts/assembly-followups-20261211/native/<row>/match-<n>/` with
the log export and the report of every match, `hostlog/` (server log, APBS's generation record) and `scripts/`
(`matches-host1.sh`, `make_scenarios.py`, `followup_table.py`).

| Process, matches | Build | Bundle limit | Mode | Assembly, in the order run | Mean frame in the window | Share of the window at the limit |
|---|---|---|---|---|---|---|
| 1, 1-2 | release | 1 (the game's) | Team Deathmatch | 206.2 / 179.2 s | - | - |
| 1, 3-4 | release | 1 (the game's) | Domination | 154.9 / 119.6 s | - | - |
| 2, 1-3 | test | 8 (default) | Team Deathmatch | 48.4 / 46.4 / 51.8 s | 32.1 / 36.9 / 34.3 ms | 33 / 40 / 27 % |
| 2, 4-5 | test | 8 (default) | Domination | 49.2 / 35.0 s | 38.2 / 31.2 ms | 34 / 39 % |
| 2, 6-7 | test | 16 | Team Deathmatch | 43.9 / 42.2 s | 54.9 / 38.6 ms | 13 / 24 % |
| 2, 8-9 | test | 32 | Team Deathmatch | 31.1 s, then the game crashed in the next assembly | 35.0 ms | 3 % |
| 3, 1-10 | test | 8 (default) | Team Deathmatch | 39.4 / 43.2 / 38.6 / 44.2 / 39.7 / 47.8 / 45.1 / 51.5 / 47.0 / 37.8 s | 29.1 to 43.6 ms | 20 to 44 % |
| 3, 11 | test | 1 (control) | Team Deathmatch | 189.1 s | 34.3 ms | 84 % |
| 3, 12 | test | 8, match played to its end | Team Deathmatch | 45.8 s | 38.8 ms | 27 % |
| 4, 1-4 | test | 32 | Team Deathmatch | 31.4 / 54.2 / 32.4 / 34.4 s | 32.5 / 38.2 / 30.9 / 42.8 ms | 6 / 5 / 6 / 2 % |

- **The lift is worth more on the slower host.** At the game's limit an assembly takes two to three and a half minutes
  here (119.6 to 206.2 s over five matches); at 8 it takes 35.0 to 51.8 s in all 16 assemblies (Team Deathmatch: mean
  44.8 s over 14), about a quarter, 85 to 160 s less per match. The control inside process 3 (189.1 s at 1 between 37.8
  s before and 45.8 s after it, both at 8) shows that it is the limit, not the build and not the age of the process.
- **Domination behaves like Team Deathmatch**, whose flow it shares: 49.2 and 35.0 s at 8 against 154.9 and 119.6 s.
- **Frames are not longer here.** The window runs at 29 to 44 ms a frame at 8 and at 34 ms at 1, and its longest frame
  is 0.7 to 1.0 s at 8 and 0.7 s at 1 (ArenaMapPort's pass does not run on Factory).
- **Above 8.** 16 is 8 again (43.9 and 42.2 s). 32 was faster in four of five assemblies (31.1 to 34.4 s, one 54.2 s):
  at 8 the window still stands at the limit for 20 to 44 % of its length on this host, at 32 for 2 to 6 %. The longest
  frame of a window grows with the limit: 0.7 to 1.0 s at 8, 0.8 and 1.3 s at 16, 0.7 to 1.5 s at 32.
- **One crash of the game, in an assembly at 32.** In the ninth match of process 2 (7 of 19 bots admitted, 22:22:43) the
  game died with an access violation inside `UnityPlayer.dll` (offset 0x5de6b1). The stack in Player.log holds frames of
  `UnityPlayer.dll` only, no managed frame and none of the game's executable, which points to one of the engine's own
  threads; nothing unusual stands in the BepInEx log before it. EFT's own `errors.log` has a burst of `Mip 0 waiting
  timeout` lines seconds before it, but such bursts came in 22 of the evening's 29 matches, at limits of 1, 8, 16 and 32
  and with the release build as well (`hostlog/eft-errors/`), so they do not mark the crash. 2.7 GB of graphics memory
  and 6.6 GB of RAM were free before that match. It did not come back: four more assemblies at 32 in a fresh process, 16
  at 8, two at 16, and none of the 24 lifted matches on SPT-GPU-2 (8, 16 and 64) crashed. Windows records one other
  crash of the game on this host in 120 days (2026-09-05, another address). The cause was not found, and whether the
  number of loads at once has a part in it is not known. Evidence: `native/b32-tdm/crash/` (Player.log with the stack,
  BepInEx log, EFT's errors.log, the Windows error report).
- **A match played to its end** (process 3, match 12: Team Deathmatch to 25 kills, 281 s live, BEAR 25:17): the limit
  went 1 -> 8 -> 1 around a 46.1 s window as in every other match, with no Warning or Error of ArenaMode and no SAIN
  exception. The only Error lines of that match are Unity's: a video read error (`WindowsVideoMedia error 0xc00d4a3e`,
  three times during play; the same error came in a loading screen earlier in the process) and `CollisionMeshData
  couldn't be created` for the mesh of one weapon part.
- **Memory.** The automatic bundle release gave back every hold after every match of the test build ("the next raid
  would leave too little video memory free": 2.3 to 3.2 GB are free before a raid on this card). Free RAM fell from 12.7
  to 6.1 GB over the ten matches of process 3, and the process stood at 22 GB after twelve; when the release ran after
  the match played to its end, 2.2 GB of RAM and no graphics memory were free.
- **The server side.** The rifle of the incident went onto APBS's weapon blacklist in the installation that afternoon.
  In the normal server's log of the evening (29 raids) there is no AXMC (`627e14b21713922ded6f2c15`) and no `Unable to
  find magazine` pair, and APBS's record of its last 1000 PMC bots holds no AXMC. The server started with the test build
  without `Bot weapon magazine check unavailable`, the Warning its start writes when the patch cannot be enabled (no
  line shows a patch enabled by name), and the check wrote nothing in 25 raids: no weapon without a magazine came up, so
  the Warning itself was not seen in the game.
