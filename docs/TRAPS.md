# ArenaMode traps

Each of these cost a debugging session, and they recur. The first part is the trap list of `AGENTS.md` as it stood on
2026-10-29 (preceded by the xunit list from its Tests section; its `ModulePatch` naming rule now lives in `AGENTS.md`);
the second part collects the pitfalls that the working handoff of 2026-10-29 (`handoff-archive/HANDOFF-2026-10-29.md`)
recorded. Three of them apply to every change: never mutate `GlobalConfiguration` (two argued exceptions, below), keep
exactly one `Profile.Clone()` in the repository, and never call `GC.Collect`/`GC.GetTotalMemory(true)` from Arena code.

When you fall into a new one, add it here with symptom, cause and remedy, and name the review that argues the fix.

## Traps from AGENTS.md

The xunit tests exist because these are the things that broke repeatedly and quietly:

- **Kit catalogue invariants** — unique ids, one root, one primary weapon, no orphaned
  parents, no slot filled twice, every template real. The client REFUSES a kit that
  breaks these, so the symptom is a player respawning naked mid-raid rather than an
  error at build time.
- **Ladder draw** — the right number of rungs, still ordered weakest to strongest, and
  every ammunition site on a weapon holding the same cartridge. A revolver whose camoras
  disagreed with its chamber shipped once and threw nothing.

- **A profile save is not what SPT was asked to save, and a prefix on an `async` method runs early (2026-11-20)** —
  symptom: Arena entry declined with `preflight-save/save-not-confirmed` (Forge issue 3), or the raid end never
  completing, with Pack A Punch loaded. Cause: PaP strips its data in a Harmony prefix on
  `FileUtil.WriteFileAsync(string, string, ...)`, so disk never equals RAM. Four facts to keep when touching the capture
  (`ProfileWriteProof`, `ArenaProfileWriteCapturePatches`): (1) the string overload is `async` but encodes the text and calls
  the `byte[]` overload before its first `await`, so the inner call's prefix runs in the same synchronous segment on the same
  thread; the input is taken at the string overload with `Priority.First` and the output at the `byte[]` overload with
  `Priority.Last`, and anything else (a direct `byte[]` writer, a mod at First or Last) makes the pair differ and fails
  closed; (2) cleanup must be a Harmony **finalizer**, not a postfix: a postfix does not run when an earlier prefix skips
  the original or throws, which would leak the thread slot into the next write; (3) bind parameters by position
  (`__0`, `__1`), the installed SPT may name them differently from the reference source; (4) PaP's side file survives a
  restart only while it is at most two minutes older than the profile (strictly `>` 2:00 is stale), and every direct
  profile write by Arena moves the profile mtime, so `RewardStartupFiles.WriteAtomic` carries a fresh side file to the
  staged file's time just before the move (`PapSideFileGuard`; not `UtcNow`, not after the move, never backwards, never
  creating or reviving). Also: compare profiles with `ExactSameProfile`, never the patchable `SameProfile`. Argued in
  docs/reviews/PROFILE-WRITE-PIPELINE-20261120.md.
- **`AddToTargetBackup` is first-write-wins, and the game pools every reloaded bot profile twice (2026-11-19,
  rewritten 2026-11-20)** — `BotSpawner.AddToTargetBackup` adds a (role, difficulty) target only when none
  exists (`BotProfileBackuploader.cs:257-263`), so a pool cannot be raised mid-raid and a second call is
  ignored without a sign; the target is whatever the match start registered. That part stands. The backup
  loader's stock check (`CacheSimpleProfilesChecker`) computes `int num4 = 100 / num3;`, which is 0 for more
  than 100 wanted profiles and clamps every pair's `Limit` to 1; that changes only the `Limit` field, because
  SPT rounds every requested pair up to `presetBatch` (30 for an infected role, 15 for a PMC, 45 for assault).
  It is not why Zombie waves stalled. The real cause: `BotProfileClient` builds its loader with `LoadProfiles`
  as the load delegate and `LoadedByBackup` as the callback, `LoadProfiles` already appends the answer to
  the pool and the callback appends it again, so every reloaded profile is in the pool twice as the same object.
  The second copy, when drawn, is found in the static `BotCreationData._generatedHash` and left out: the creation
  data comes back with Count 0, no exception and no request, which Arena logs as `no profiles for <role> ...
  request dropped` and, in Zombies, handles as a failed dispatch with a pause. The symptom looks like an empty
  pool, and the stock count of the loader counted both copies. `ArenaBackupProfileDuplicatePatch` removes the
  second copy in the exact active Arena raid. Also true: a real miss (no entry for the pair) asks the server at
  once for three and SPT answers with a whole `presetBatch`; `AddProfileForBackup` has no 50 s gate (only the
  loader's `Update` has); at most two loads run at a time; `_loadsProcess` is not decremented when a load
  throws, so two failed loads stop the loader for the raid while the miss path keeps working. Do not plan on a
  pool being larger than its target, and a bigger target is no remedy. Argued in
  docs/reviews/ZOMBIE-ESCALATION-20261119.md and docs/reports/2026-11/GPU-ZOMBIE-PROFILE-POOL-20261120.md.
- **An absent managed Unity log line proves nothing until the line is known to arrive (2026-11-20)** — the
  game's `Debug.LogError` was assumed to reach the BepInEx log, and the absence of `generate profile with same id`
  there was used as an argument in the first doc comment of the patch. Managed exceptions and engine warnings do reach that
  log; whether `Debug.LogError` does was never checked. Before an absent line is evidence, make the game write
  one on purpose and look for it.
- **`Can't handle not proposed occlusion test : Combined` is the game's audio pool handing one container out twice
  (2026-11-20)** — the main `MultiSourceSpatialAudioOccluder` keeps one-shot containers under the id they had when
  registered; `PoolWithoutAlloc.PutObject` does not check for an object it already holds. When a container is pooled
  twice, a one-shot and a bot's first audio registration can draw the two copies in one frame, and the occluder then
  throws from `OnUpdate` every frame (and skips the rest of `SpatialAudioSystem.Update`, muting later one-shots) until
  the bot that holds it dies. Confirmed by the code and the log shape (no `OnLateUpdate` stack; the bursts end two
  frames after the holder's death). The double return: the audio limiter (infected only, `IsAiUseSimpleSkeleton`)
  pauses and resumes a bot's spine container, and the resume adds it to `_activeSoundContainers`, so at the bot's death
  the dead-player coroutine and `method_26` both return it. Seen natively the same day (each of 6 such containers lay in
  two pool slots after its holder died), and the duplicate then lives on: two new infected share the object, both
  return it, and so on to the raid's end. The throw itself did not come in 39 retirements of that check.
  It is a game bug that a normal raid with infected shares; Arena's other code touches no audio container, and the
  watchdog's mass retirements only make the coincidence likelier. Do not chase it in Arena code, and do not "fix" it by
  spreading retirements or with a finalizer; the options are argued in
  docs/reports/2026-11/AUDIO-OCCLUDER-EXCEPTION-20261120.md. The guard that was built, `ArenaAudioContainerReturnGuardPatch`
  (contract docs/reviews/AUDIO-CONTAINER-GUARD-20261120.md), skips a return whose container the pool already holds,
  in the exact Arena raid only; a normal raid keeps the bug.
- **A test double or seam that replaces a Config-derived value turns an anchored mutant equivalent
  (2026-11-19)** — `ZombieCompositionChecks` kills `alive-limit-ignores-step` by replacing the line
  `ArenaDifficultyPolicy.ZombieMaxAlive(_step, Settings.ZombieMaxAlive.Value)` in `ZombieMode`. A
  per-wave delegate that recomputed the base limit from the step would make that mutant equivalent: it
  would survive and the harness would fail with "not killed". If an alive-limit growth is ever built (stage
  Z2 of the Zombie escalation was measured on 2026-11-19 and not built, the ceiling stays 32), grow on top of
  the existing config value instead, and re-anchor the two mode mutants that read the frozen step and the
  limit when a line near them moves.
- **Shooting infected do not stop at 15 m (2026-11-19)** — `InfectedAttackLayer.GetSlowShootingZombieDecision`
  shoots from place when the enemy is visible and closer than 15 m, but shoots **while moving** (`attackMoving`)
  at any other distance with a line of fire; 15 m is not an engagement limit. An earlier design leaned on it
  to soften an all-shooter wave; the walking speed is the only real mitigation.

- **Pooled bot profiles keep the gear of their generation time (2026-11-19)** — SPT rounds
  every requested (role, difficulty) pair up to `presetBatch` and the client serves spawns
  from `BotProfileClient._simpleProfiles` before it asks the server, so a ramping gear band
  (Gun Game) only reaches bots whose profile is generated late. Measured: PMCs of the first
  nine minutes had level 2..7 where the ramp stood at 41. `ArenaGunGameFreshGearPatch` drops
  stale unused PMC entries; anything else that ramps with time needs the same, not a
  server-side change. Solo Tactical's opening rounds move the band by ROUND and have the same
  problem (the pool made at the raid start is the round 1 band): `ArenaTacticalFreshGearPatch`,
  a sibling in its own file, drops pooled profiles outside the acknowledged round's band on both
  sides with a budget of two purges per centre; Gun Game's 30 second interval would skip round
  3's purge after a short round 2. Do not merge the two patches.

- **A hold in Solo Tactical's `TickLive` must return before `SoloTacticalSpawnPolicy.Evaluate`
  (2026-11-19)** — once the dispatch gate has released, `Waiting()` is false, nothing is requested
  (`StartRound` zeroed the count) and the deadline is the previous round's, so
  `Evaluate(0, 0, ...)` answers `Retry` and `RequestSoloSquad(retry: true)` sends the request
  ahead of whatever the hold waits for, and again after it. The opening rounds' band hold
  (`_bandHeldRound`) is pinned before `Evaluate` by a source assertion and a mutant; any new hold
  between the dispatch and the request has the same trap.

- **The Tactical round is not monotonic and the report is not the ack (2026-11-19)** — the server
  orders reports by `seq`, never by round (a restart reports round 1 again), the client's `seq`
  is a process-wide counter, and the client expects the last ACKNOWLEDGED round: a lost ack leaves
  the server one stage ahead of the client. The server must reset round and seq where a raid
  STARTS and not where an aborted native end resumes the same raid.

- **Location mutation** — raid time, bot cap, boss handling, and that every generated
  wave names exactly ONE real zone. The engine matches a zone by exact string, so a
  comma-separated list matches nothing and the wave is dropped in silence; that shipped,
  and it emptied the Lab.

- **Doors and other world interactive objects in a local raid (2026-11-08)** —
  `GameWorld.WorldInteractiveObjects()` throws a NullReferenceException in a local game: it
  reads the `World` component, which the local game world does not carry. And
  `LocationScene.GetAllObjects<Door>()` answers an empty list without an error: the scenes
  register their doors under `WorldInteractiveObject[]`, and `GetObjects<T>` answers from a
  dictionary keyed by the exact registered type. Enumerate
  `LocationScene.GetAllObjects<WorldInteractiveObject>()` and keep the `Door`s, as
  `Modes/ArenaRoundDoorReset.cs` does; log what the walk saw, because a reset that finds
  nothing looks exactly like one that had nothing to do (docs/reviews/TACTICAL-OBJECTIVE-20261108.md).
- **A NORMAL ArenaMode build deploys the Redeploy checkout's Core; a no-deploy build does
  not (2026-11-08, corrected 2026-11-14)** — the `ProjectReference` to `Redeploy.Core`
  (in the client since 2026-08-27) builds that project, and its own `SPTClientDeploy`
  (Redeploy `Shared.props`, `SPTModType=Client` pinned by the Core project) installs
  `maschine-Redeploy.Core.dll` flat into `BepInEx\plugins`, from whatever commit the Redeploy
  checkout is on (1.0.21 on 2026-11-08, while the hosts ran 1.0.20; Syncthing mirrored it).
  The client is stamped against that checkout's `CoreVersion.props` and its `CoreVersionGate`
  refuses an older Core, so the release bytes cannot simply be copied back. Check
  `git -C ..\Redeploy log -1` and the installed Core's ProductVersion before any normal build
  and record both in the run's report.
  **`tools/AirPitChecks/NoDeploy.targets` does cover the Core.** It reaches the referenced
  project as a global property (`CustomAfterMicrosoftCommonTargets`, absolute path), and its
  empty `SPTClientDeploy` replaces Redeploy's. This entry first said the opposite, from the
  2026-11-08 Tactical session: it saw the Core at 1.0.20 before its builds and at 1.0.21 after
  its 15:06 deploying build and blamed the no-deploy build of 14:17 as well. The record cannot
  separate the two, the deploying build alone explains it, and a Redeploy session was
  committing Core 1.0.21 the same day (a normal Redeploy build installs the Core as well).
  `xcopy /F` also keeps the SOURCE file's time, so the installed
  Core's file time is the compile time of the DLL in `Redeploy.Core\bin`, which any build
  that compiles the Core (a no-deploy one too) sets, not the time of an install. Nothing
  relevant changed after that day: `NoDeploy.targets` has overridden `SPTClientDeploy` since
  2026-10-17, and between Redeploy `bebf49b0` (Core 1.0.21) and today the build files differ
  only in the version numbers.
  Measured 2026-11-14 without touching `D:\SPT41`: the documented solution build (`-c Release`,
  `-p:CustomAfterMicrosoftCommonTargets=<repo>\tools\AirPitChecks\NoDeploy.targets`, an absent
  `SPTUserMods`) plus `-p:SPTPath` and `-p:SPTUserPath` on a scratch root (junctions to the
  game's `Managed`, `BepInEx\core`, `BepInEx\plugins\spt`). MSBuild's own log: `Target
  "SPTClientDeploy" in project "Redeploy\Shared.props" is overridden by target
  "SPTClientDeploy" from project "ArenaMode\tools\AirPitChecks\NoDeploy.targets"` (the
  Arena `Shared.props`, `DeployToSpt`, `DeployArenaAudioAssets`, `DeployArenaGate` and
  `DeployArenaSessionHelper` likewise); no `xcopy` and no `Deploy-Arena*.ps1` ran, the scratch
  root received nothing, and the live listing (103 files: the Core with SHA-256 and file time,
  the plugin folder, patcher, server mod) was identical before and after. The deploying build
  was not repeated, by instruction; its effect rests on the reading above and on 2026-11-08.
  **A hash comparison alone cannot show it** when `Redeploy.Core\bin` already holds the
  installed bytes (after a release): compare the file time (a deploy rewrites it to the
  `bin` file's) or read MSBuild's override lines.
- **UiBridge godmode does not survive a Tactical body swap (2026-11-08)** — the hook protects
  the Player object it was set on; a round start that hands the player a new body (a kit,
  the respawn after a death) leaves the new body mortal. Set it again after every round start
  in a test, or expect the death.

**`MongoId` is a struct.** `FirstOrDefault()` on an empty sequence returns twenty-four
zeroes, never null. A null check will not fire and you will write a node referencing a
template that does not exist.

**Max-armorClass over a preset counts parts you are about to remove.** Bit us twice:
bare plate carriers scored class 6 (the plate slots' filter, not the contents), and the
Maska helmet scored class 6 for a face shield the generator drops. Always compute over
the nodes that survive. Same for a plate carrier at runtime — its own template is class 0.

**Any item conjured at runtime needs its bundles preloaded.** `ObjectsFactory` returns
null for a template with no prefab pool, the NRE lands *after* the weapon-change
operation opened and before anything closes it, `IsChangingWeapon` stays latched, and the
player has empty hands — no weapon, no meds, no grenades — for the rest of the raid.
`KitBundlePreloader` exists for this. Cache by TEMPLATE, never by kit id: Gun Game names
merged kits `basekit+rung`, so an id-keyed cache never hits.

**`GlobalConfiguration` is shared with bots.** Never mutate it. The two exceptions are
argued in place: the deploy countdown (one reader) and the vaulting limits (bots have no
vaulting component at all — `InitVaultingComponent` returns immediately for AI).

**Server: only prefixes on async methods.** A postfix fires at the first suspension
point, not at completion. "After the raid" logic lives in its own route.

**Server: `TypePriority` is a sort key, not a slot.** SPT 4.1.6 runs the pre-load
`IOnLoad` callbacks (priority 0 up to, not including, 200000) in the order of its DI list,
a stable sort by priority over the registration order (SPT.Server, Reflection, Web, the
mods by GUID, Core last); negative priorities never run, and `Watermark + 1` is any mod's
natural "run first" value. Refusing a priority range instead of reading the position in
that list switched rewards off for every BetterFlea user for as long as 0.3.0 to 0.4.1
were installed (maschine34675/ArenaMode#1). Verify such claims in the installed IL
(`ilspycmd -t <Type> <dll>`), not in the reference source.

**Server: an SPT version pin on the profile protection is a pin on the whole mod.** The gates of
`RewardReturnQuiescence` began as reward plumbing and later became a condition of the protected raid
end, and their exact comparison with 4.1.6.0 then refused every Arena raid on 4.1.7. A new SPT version
needs the review in docs/reviews/SPT-417-NATIVE-REVIEW-20261223.md before it is listed. Look for new writers on the
live profile outside `IOnUpdate`: 4.1.7's keepalive was one, and a single write between the restore and
the readback leaves the raid end failing on every retry. Read versions from the installed assemblies;
the NuGet packages of 4.1.7 say 4.1.5.0.

**The session helper parses the lease with a fixed member count.** `ArenaMode.Session`
(`HelperOfflineSession.ParseLease`, `Parse(bytes, 17)`) refuses a lease with an added
member, and the dialog it then shows says "Arena is waiting for SPT to finish saving",
which points nowhere near the cause. New data for the private session goes into a file
of its own in the session directory (`authority-unavailable.json` is the first), never
into `lease.json`; found natively on 2026-11-05 after an adversarial review of 49 agents
had not read the helper.

**`OperationResult<T>` is not a bool.** Discarding it means the container mutates but
nothing is notified — items stay visible, models stay in the pool. Call `RaiseEvents`.

**BSG's own flags lie.** `IsBoss()` is true for PMCs, exUsec, arenaFighter and more —
use `IsPureBoss()`. `ShallBossAttack == true` means "do NOT attack". `ActivateBotsByWave`
is a boss spawn path despite the name.

**An enum's `default` is a real value, not "none".** `EBoundItem.default` is
`ItemG` — the grenade slot — so a `FirstOrDefault` over quick slots cannot say
"nothing found", and acting on the result writes over the grenade picker. Same
family as the MongoId trap above: check the count, do not compare to default.

**Loading is bound by frames, not CPU, once a frame is over budget.** Every bundle load
and pool build is a chain of `JobScheduler.Yield` steps. Under budget (frame < 1000 /
framerate limit, measured from the previous frame's end so VSync and limiter waits count)
the scheduler keeps passing over the queue for the slack that is left, up to half the
budget; over budget it makes ONE pass and stops, so every chain moves one step per frame.
A machine held at 60 fps under the 120 limit is over budget on every frame: it loaded a
bot in 13-54 s and the kit catalogue in 5.5 minutes where the other took 0.4-2 s and 19 s,
with only 1.7-1.8x between them on plugin and map load. `BotLoadBoost` re-enables the
scheduler's force mode while bots or kits load. Passes only help CPU-bound steps: an
asynchronous wait costs at least one frame whatever the multiplier, because the engine
integrates such an operation in a per-frame step. A bundle load's whole OPENING is of
that kind — a `Task.Yield` lock spin, a `Task.Run` consistency check, then
`LoadFromFileAsync` and `LoadAllAssetsAsync` — which is why shortening the boost's delay
bought nothing measurable; force mode earns its keep in the asset scan and the pool build.
How much the integration step gets is `Application.backgroundLoadingPriority`, which
`Streamer` drops to Low on maps that carry it — measured as BelowNormal (Unity's default)
on Customs on both machines, so no arena map streams and that lever ships off.
And `MovingAverage` exists twice in Assembly-CSharp: the bare name is the global one, `Diz.Jobs.MovingAverage` must be
spelled out.

**The loading screen has a seam, and it is not where it looks.** The obvious place to
warm a kit early, the player-prefab preload in `TarkovApplication.LocalGameMatching`,
runs BEFORE `LocalRaidStarted` and so before the arena is armed; a hook there fires
for nothing. The first moment that is armed AND has the raid's `GameWorld` with its
raid pools registered (`GameWorld.InitLevel` inside `LoadMapAndData`) is the
continuation of the `LocalRaidStarted` task in `ArenaLocalRaidStartedPatch.ObserveLocalStart`,
which resumes on the main thread (the HTTP layer completes on it, and nothing in the
game uses `ConfigureAwait`). From there until `OnGameStarted` the game's force mode is
on and the bundle lock unlimited. Bookkeeping traps around it:
`ResetSession` runs at the start of the raid the preload was made for, so anything keyed on the preloader's
epoch or warm set is wiped — adopt after it, explicitly; `ObjectsFactory.DefaultCancellationToken`
is a static that raid teardown cancels and REPLACES, so read it at call time and read it
again at the end, because a load cancelled while filling pools completes as if it had
succeeded; the Raid `Pools` object is never unregistered and is no identity for a raid,
the `GameWorld` (fresh per raid, `Singleton<GameWorld>.Instance` already the raid's at
that seam) is; and two concurrent `LoadBundlesAndCreatePools` for the same key both
retain the bundle and only one token is ever released — vanilla does this to itself,
but do not add to it: wait for a load in flight instead of asking again.

**BSG ships placeholders, marked only in the display name.** Eight templates in the
4.1 database are unfinished duplicates whose English name says `!!!DO_NOT_USE!!!` (one
of them `!!!DO NOT USE!!!`): a 23x75 round with a full set of ballistic numbers and no
handbook entry, a 40 mm smoke round, six AXMC parts. Their internal names look ordinary
and their properties rank like anything else — the Cheremukha round was drawn as Gun
Game ammunition and did not fire. `ArenaTemplateEligibility` is the one answer to "may
this template be handed out": the pool generator and the offline script apply its name
rule and the configured list, the attachment draw and the per-raid cartridge draw
refuse the ids they are handed at every raid, the Arena shops of a private session apply
the name rule and the list when their server starts, and `excludedTemplates` in the config
is where the next one goes.

**`Profile.Clone()` turns "knows every item" into "knows none".** The clone runs through
`ProfileDescriptor`, whose encyclopedia copy answers a NULL dictionary with an EMPTY one —
and those are opposites: `Profile.Examined(templateId)` returns true for null and
`ContainsKey` for empty. PitFireTeam's stored teammates ship a null encyclopedia, so a
cloned follower silently stopped knowing anything. Almost nothing notices, because
`InventoryController.Examined` short-circuits on `Item.ExaminedByDefault`, which nearly
every template sets. The M60E6 does not. The consequence was a follower paralysed with no
error anywhere: `IsAtReachablePlace` requires `Examined`, `Player.TryProceed` answers an
unreachable item by DIVERTING to `SetFirstAvailableItem`, a companion with no sidearm gets
EFT's default bayonet, a knife takes `UpdateHandsController`'s melee branch — which sets
`Selector.IsWeaponReady` but never `BotWeaponManager.IsReady` — and `BotOwner.UpdateManual`
leaves `PreActive` only on the latter. `BotWeaponSelector.OnWeaponTaken` schedules no retry
either, because the melee branch reported success AND its fallback excludes `PreActive`.
Nine native steps, one flipped null, zero log lines. `TryPreserveEncyclopediaUnsafe`
restores the source's null; the whole chain is asserted against `../_decompiled/` in
`PitFireTeamRoundLifecycleChecks`. There is exactly one `Profile.Clone()` in this
repository — keep it that way, or repeat this.

**The client caches server answers per game process.** Bot difficulties are fetched once
and never again. Anything that must vary per raid cannot live there.

**EFT switches the garbage collector off for the raid.** `BaseLocalGame.PrepareSession`
sets `InGameMemoryManagement.GCEnabled = false` on machines with at least
`GigabytesRequiredToDisableGCDuringRaid` GB of RAM (SPT serves 25), so the managed heap
is the raid's total allocation — 7 MB/s in a Labyrinth deathmatch — and a growing heap is
not a leak. The only collections are forced and BLOCKING (raid end, menu): 0.5 to 0.9 s
each on the GPU host. Never call `GC.Collect` or `GC.GetTotalMemory(true)` from Arena
code, not even for diagnostics. `GcThresholdMonitor` switches the incremental collector
back on past `GcHeapThresholdGB`; see `docs/reviews/GC-THRESHOLD-REVIEW.md`.

**A Harmony patch that asks for `__originalMethod` on a method declared on a generic
type throws on every call, before the patch body ever runs — even for a closed
instantiation.** First hit patching `ComponentSystem<MuzzleManager, MuzzleSystem>.Update`
(`RespawnLeakProbe.Timing.MethodTimer.IsPatchable`): HarmonyX/the CLR cannot resolve a
`MethodBase` for a method handle whose declaring type still carries an open type
parameter, and the error is "Cannot resolve method ... because the declaring type of the
method handle ... is generic". Hit again patching `AbstractAssetsPool<T>.ExpandPool`
(`Performance.PoolPrewarmMonitor`, one prefix shared across seven closed `T`s via
`AccessTools.DeclaredMethod(typeof(AbstractAssetsPool<>).MakeGenericType(t), ...)`). The
fix both times was the same: never declare `MethodBase __originalMethod` in the patch
signature — use `object __instance` cast to whatever public interface the type exposes,
and by-name pass-through parameters spelled EXACTLY as the concrete implementation spells
them, not as an interface it implements may spell them (`IAssetPool.ExpandPool`
misspells `objectsCount` as `objectsCoun`; Harmony binds by name against the method it
actually patched). See `docs/reviews/POOL-PREWARM-REVIEW.md`, "The Harmony recipe".

**SAIN's `RunToEnemyUpdate` prefix returns `false` for every bot SAIN does
not own.** Its trailing, unconditional `return false;` skips Harmony's
call to the ORIGINAL method for any excluded bot — all four generic
infected roles included — so a Zombie-mode infected's native melee swing
never ran (25 minutes, zero player damage, first GPU raid 2026-10-06).
Never patch SAIN or race its patch order; instead patch one call site up
(`OneMeleeAttackNode.UpdateNodeByBrain`) and drive the real native body
through a Harmony reverse patch (`Harmony.CreateReversePatcher`), which
copies the original IL into a patch-chain-free `MethodInfo` SAIN's prefix
never sees. See `ZombieMeleePatch` and docs/reviews/ZOMBIE-MODE-REVIEW.md, "Native melee
is suppressed by SAIN's global prefix".

**A cached live-body reference goes stale, silently, for any body swap that
is not the one event you listen for.** `ZombieMode._local` was refreshed only
by the real death-respawn event (`OnLocalRespawn`), but the raid-start kit
swap AND the wave-intermission refill's own live-body swap
(`LiveKitRespawn.AtRaidStart`/`AtRoundBreak`/`AtRoundBreakOwnGear`, all
through the shared `SwapRoutine`) replace the live body too and destroy the
old one WITHOUT raising that event. `EFT.Player : MonoBehaviour`, so Unity's
overridden `==`/`!=` makes `_local != null` read false forever for the
destroyed body on the very next tick — no exception, no log line, just a
feature (the wave-intermission refill) that silently stops firing after its
first live-body swap. A desktop-CLR xunit test cannot reproduce this; it is
Unity-specific object identity, not a logic bug a pure test layer can see.
The fix is to poll the authoritative source (`_world.MainPlayer`) and heal
the cached reference when it changes, guarded on `!ArenaRespawnDriver.
IsRespawnInProgress` so the heal fires only once a replacement body is fully
wired — `TeamDeathmatchMode.Tick` already did this for its own cached
reference; `ZombieMode.Tick` now does too. Any new per-mode code that caches
a live `Player`/`BotOwner` reference across ticks must self-heal the same
way, not just subscribe to the one event that happens to be named for it.

**The player's own corpse is the source of the next body, and a corpse sweep
can get to it first.** `CorpseCleanupService` strips first-level gear from
trimmed corpses, and a round-start clear (`ClearAllSoon`, Tactical's
`StartRound`) trims the player's own newest corpse too, before the held respawn
reads it: Redeploy's EquipmentSurgeon carries the secure container, scabbard and
armband from the dead tree to the replacement, and the own-gear restore
(`TeamArenaLoadoutSnapshot`) refuses when one of those or a special pocket slot
is gone ("1 originally protected items left or disappeared from protected
slots" over the bayonet, GPU-2 2026-11-09, in the own-gear Tactical attempt that
was withdrawn the same day; it ended the match through the verified-owner
abort). The strip leaves those slots and the pockets on an own
corpse now (`StripGear(corpse, own)`); any new path that takes something from
the dead body at respawn time has to check what the sweep may have done to it
first, and a respawn that is held (Tactical, a killcam) widens that window from
a frame to seconds. See docs/reviews/OWN-GEAR-ALL-MODES-20261109.md.

**Do not detour constructed generic inventory queries on Mono.** Patching
`GetReachableItemsOfTypeNonAlloc<Magazine>` also replaced Ammo and ThrowWeap
calls with the Magazine wrapper. The original scanner then threw
`ArrayTypeMismatchException` before the postfix could check the runtime types,
breaking the weapon HUD, internal reload and G. Patch non-generic consumers and
replace only their exact Magazine calls instead. A desktop-CLR test of a postfix
cannot certify Mono generic detours. See `docs/reviews/BACKPACK-RELOAD-REVIEW.md`.

## From the handoff (snapshot of 2026-10-29)

Working notes of 2026-10-29 that carry a still-valid constraint: verbatim excerpts, or restatements where marked Quoted:/Rule:/Durable form:. Line numbers refer to `handoff-archive/HANDOFF-2026-10-29.md`.

Limits that remain: the patcher test is a search for
  the name `TargetDLLs` in the DLL (BepInEx's own rule; a file that cannot be read counts as a patcher); an unregistered
  server without a marker is not killed (`enter` refuses and `helper.log` names its pid, end it by hand); a patcher the gate cannot place
  is named by type name, not by file; the helper looks at the request file about twice a second.

*(handoff lines 440-443)*

Removing the temporary Skills package exposed its persisted foreign enum
entries in three profiles. Independently reviewed cleanup removed only the
two zero-progress foreign rows from each profile, preserving every other
byte and archiving all originals. This is not a whole-profile rollback or a
general uninstaller. See the GPU report for the recovery and final startup
verification, and AGENTS for the expanded pre-install backup requirement.

*(handoff lines 608-613)*

Recoil Rework Legacy 2.0.0+ also receives a physical-body component/cache
handoff: the published foreign Awake destroys the new player's whole object
when an old singleton still exists. Both singleton guards must be transferred
before the original initialization, and old components are retained until
authoritative rewire/recovery. See [adapter](reviews/RECOIL-REWORK-COMPAT-20261020.md)
and [published-package audit](reviews/RECOIL-REWORK-REVIEW-20261020.md); the latter also
records an independent server JSON-shape concern, not fixed by this adapter.

*(handoff lines 614-620)*

'The real ISB server was not installed because its published profile-load and quest-list hooks can mutate existing profiles outside raids.' Do not install the ISB Special Forces server mod on the synchronized test installations, even temporarily. ISB/Aishi are now refused only by the default deny list (com.samc137.isbspecialforces, com.samc137.aishi).

*(handoff lines 630-634)*

For native model/preview faults, the accepted repair built replay bodies from visual components only, with 'no native script cloning or global Unity logger muting'. Do not silence Unity's global logger to hide native NREs. No such rule exists in docs/LOGGING.md or AGENTS.md, and no Arena code touches unityLogger/filterLogType today.

*(handoff lines 843-845)*

A harness whose Verify.ps1 redirects BaseIntermediateOutputPath per probe still globs generated obj/bin sources left by an earlier direct build, unless its csproj adds `obj/**;bin/**` to DefaultItemExcludes. `47f5e51` fixed this for TacticalPolishChecks; only 2 harness csproj files carry the exclusion, while 29 tools scripts redirect the intermediate path. Pinned announcer text-manifest checks accept CRLF or LF (`029034c`), but audio hashes stay byte-exact.

*(handoff lines 1023-1025)*

Dead-code audits produce false positives. `ArenaEquipmentChoiceState.Label` looks unused in production but is asserted by two xunit tests (ArenaEquipmentChoiceTests.cs:182,184). Test-only fixtures and framework entry points must be kept. Every removal needs a fresh consumer/overload check that includes tests and harnesses (docs/reports/2026-10/DEAD-CODE-REVIEW-20261016.md).

*(handoff lines 1303-1305)*

A profile comparison can show explicitly added StackObjectsCount=1 fields (18 in the 2026-10-07 Akimbo run) and energy/water reset to 100, with no isolated cause. Do not count such a comparison as byte-identical. Repeat it (the following DM comparison was identical in all seven protected areas) and record the difference. Details: docs/reports/2026-10/GPU-AKIMBO-ALTERNATING-RESULTS-20261007.md.

*(handoff lines 2033-2036)*

A whole-profile before/after comparison counts only after the final synchronized write. An early post-raid snapshot (the Bay5 'arena-after-gg.profile.json') still differed under /characters/pmc/Skills/Common, while the flushed snapshot matched except the hideout `sptUpdateLastRunTimestamp`. Wait for the flush before declaring profile preservation (BAY5-MAP-REVIEW.md 140-150).

*(handoff lines 3046-3050)*

MapPort's EQUATOR DEBUG button starts an ordinary PMC raid and cannot certify Arena integration. Test optional maps through the native Arena mode buttons (EQUATOR-MAP-REVIEW.md 90, 121).

*(handoff lines 3077-3079)*

Expect SAIN's "Player Null from ID" lines to remain (native, a dead planter's
tripwire), and two `TriggerZone` NREs at raid teardown (pre-existing).

*(handoff lines 3186-3188)*

Factory Side is still spelled 'East' in code: ArenaAreaCatalog.CustomsFactoryEastPolygonId holds "customs-factory-side-polygon-v2", and its harness is tools/CustomsEastAreaChecks/ (the user's original draft 20260913-090513 plus its byte-hash fixture in Fixtures/). The old "customs-factory-east-polygon-v1" exists only as a saved-config migration in Settings.cs AreaSelectionValues.Clamp. It is never a valid wire ID.

*(handoff lines 3640-3651)*

The exact pre-declared GPU log signatures that are counted but do not stop a run are defined in docs/reports/2026-09/GPU-RESPAWN-STAGE0-TEST-INSTRUCTIONS-r4.md (lines ~33-60): (1) the raid-end meds-callback NRE family, whose first frame is BotSurgicalKit+CG_ApplyToCurrentPart, BotFirstAid+CG_ApplyToSelf or BotStimulators+CG_TryApply (method_0/method_1), with MedsInHandsOperation.Finish in the stack and within 15 s of native Stop/Confirm Leave; (2) the SAIN pair 'Updated player scav bot to use: bossKilla brain' + 'Init SAIN ERROR, Disposing'; (3) the profile delta /characters/pmc/Hideout/sptUpdateLastRunTimestamp. Reuse these definitions instead of widening stop exceptions.

*(handoff lines 3724-3727)*

A single Unity error 'Coroutine couldn't be started because the the game object 'MenuScreen' is inactive!' with no exception stack and no Arena/Redeploy/PitFireTeam frame appeared in menu flows (r2, 2026-09-13). It is counted but does not stop a run while the menu stays usable. Its cause is still open.

*(handoff lines 3761-3763)*

- **Bot Surv12 drop diagnosis (2026-09-12):** the user sees PMC bots start a
  Surv12, stop, and leave it on the ground (Arena). Two verified mechanisms,
  neither in Arena/Redeploy code: (1) ContinuousHealing 1.6.3
  (`com.lacyway.ch`, installed 5./6.9.) keeps a static `CancelRequested` set
  by the LOCAL player's heal cancel and applies it in its
  `MedsInHandsOperation.OnEffectRemoved` prefix to every player before its
  `IsYourPlayer` check, so bot surgeries end at their next effect removal
  until the player starts a new heal; (2) SPT `pmc.json
  forceHealingItemsIntoSecure = true` (honoured by APBS) puts PMC healing
  items into the secure container, and EFT's `BotRandomPlanItemDropper`
  (bear/usec `DO_RANDOM_DROP_ITEM`) throws a random secure-container item on
  every peaceful-move start — i.e.

*(handoff lines 3768-3779)*

To attribute a recurrence of bots dropping or abandoning meds, use the log-only plugin maschine-BotDropDiag (repo ../BotDropDiag, HEAD 696d100). It is not installed in D:\SPT41\BepInEx\plugins today. It logs THROW (with container path), DROPPER, SURGERY-START and MEDS-FINISH (with CH.CancelRequested), each with its stack, and changes nothing in the game. Install it only for a diagnosis and remove it afterwards.

*(handoff lines 3780-3782)*

Do NOT set `Patrol.DO_RANDOM_DROP_ITEM` on an arena bot's
`Settings.FileSettings`: `BotSettingsComponents.Copy()` is shallow and
`Patrol` is a process-wide cached instance per (difficulty, role), so the
change would leak into normal raids.

*(handoff lines 3797-3801)*

**Restart the game**, since healthy announcer PCM remains cached between
matches; no server restart is needed. Native listening remains for the user.

*(handoff lines 3915-3917)*

Native GPU evidence is valid only for the exact client/server hashes it recorded. A documentation-only commit leaves an already built DLL's identity unchanged, but any rebuild after it changes the hash, because ProductVersion embeds the commit. Example: Core FA452E5A was rebuilt at docs-only Redeploy 287c2d9 (lines 3880-3881). Rebind instructions to the new hashes before comparing evidence across builds.

*(handoff lines 3966-3971)*

"`0be7f7a` (friendly diamonds projected through applied native SSAA state into final DLSS output)", review pointer FRIENDLY-MARKERS-REVIEW.md (line 4097). Durable form: under SSAA/DLSS upscaling the game camera renders into a smaller native viewport, so Camera.WorldToScreenPoint does not return final display pixels for the ScreenSpaceOverlay HUD. Screen-space markers must remap through the applied SSAA state; see docs/reviews/FRIENDLY-MARKERS-REVIEW.md.

*(handoff lines 4062-4063)*

The installed server
  matches the current Debug artifact, not the separate Release artifact; do not
  substitute a Release hash for the actual installed file. The later server
  commit changes the weapon ladder draw, with builds predating that commit.
  Independent read-only review matched the installed server's CodeView identity
  to its portable PDB and its LadderPicker document hash to current `939d564`
  source: the last production change is included despite the older embedded id.

*(handoff lines 4107-4113)*

Implementation `3010346e23f802ae40d58669d12b4327fa86b1fe` detaches from known
active screens before native Close; fallback hide/destroy callbacks defer
structural work to the independent guard. New attachments drain old cleanup
before snapshotting native flags and preserve their already-admitted widget
request. Destroyed Unity hosts fail open. Camera/posing/gameplay/audio unchanged.

*(handoff lines 4125-4129)*

"A bounded legacy-id audit also found and fixed the missed canonical Deathmatch admission for point/beam laser brightness (`2066950`). Exact raid/body ownership, unknown-mode refusal and absence of solo team tint remain." Durable form: any per-mode whitelist must admit the canonical DeathmatchSelection.ModeId, not just the legacy endless/rounds ids, which still parse but are saved as deathmatch. A legacy-only list silently disables the feature. Keep unknown-mode refusal (see DEATHMATCH-MENU-REVIEW.md, 'Canonical Deathmatch laser brightness follow-up').

*(handoff lines 4165-4167)*

- **Quick-slot ledger survives the protected 5v5 rebuild (2026-09-12):**
  pre-existing defect from an adversarial review. `AutoQuickSlots` remembered
  its own bindings as `Item` references and counted a key as player-cleared
  only while that object was still on the body. `TeamArenaLoadoutSnapshot`
  reissues rig/pocket/backpack items under fresh ids between rounds and
  carries the FastAccess bindings over to the new instances, so a key the
  player cleared after a round rebuild read as "item gone" and refilled
  within a second; a key the player had filled themselves from a protected
  special pocket slot was never the service's and stayed cleared, hence the
  visible asymmetry. New pure `Kits/AutoQuickSlotLedger<TSlot>` (linked into
  the tests like `BotLoadBoostPolicy`): ids instead of objects, an occupied
  key adopts its current occupant, a key that empties is a clear iff the
  remembered id is still on the body. `ArenaRespawnDriver.RespawnProtectedTeamPlayer`
  settles the ledger against the dead body before `TryCommit` (the poll stops
  at the death, so its last second is unjudged) and remaps ids with
  `NextRuntimeByPreviousRuntimeId` only after a settled commit. The first
  review found that remapping an unsettled ledger turned a medkit used up in
  the last second before the death into a permanent player clear, because
  the map names every entry-loadout item; the settle closes that. Solo modes
  unchanged except one edge: an item the player bound over an owned key and
  later used up no longer counts as a clear. 17 ledger tests; mutants verified
  (adoption off: 2 red; emptied keys kept owned: 8 red).

*(handoff lines 4253-4274)*

The final unchanged-delivery check FAILED: client `7965FEB2...` and server
`4F8453B4...` replaced the initial files. Their recorded 07:10:49/07:10:58 UTC
write times are after both raid ends and the 07:06:06 main-menu image. This
supports attribution to the process started on the verified baseline but is
not a measurement of loaded assemblies; the later DLLs receive no GPU
acceptance here. `cbfc582` concerns protected-container handling and leaves
the killfeed/HUD/team-registry source unchanged. Preserve the report's drift
caveat and separate any later test rather than retroactively changing its hash.

*(handoff lines 4306-4313)*

"A normal deploying build's DeployArenaAudioAssets is consistent with this replacement ... The audition is therefore mixed until explicitly reapplied or fully rolled back" (also 4231-4233 "after deployment restored three original voices" and 4394-4396 "Deploying a later build can overwrite three trial clips but leaves the two added clips behind"). Durable form: every normal deploying build runs DeployArenaAudioAssets -> tools/Write-ArenaAssets.ps1, which rewrites every tracked owned asset in BepInEx/plugins/maschine-ArenaMode whose bytes differ and leaves untracked extra files in place. A local-only installed audio/asset override is therefore silently reverted by the next build, while files added by hand stay behind. Assets that must survive go into the repo; otherwise use NoDeploy.targets.

*(handoff lines 4314-4319)*

QuestTracker/startup RenderTexture, SAIN teardown and BotWeaponSelector errors
do not establish UI causation; no speculative fix to them is included.

*(handoff lines 4445-4446)*

- **GPU panel/native UI failures corrected (2026-09-11):** test report
  `734af45` and the user's follow-up log reject the original UI delivery.
  Independent native diagnosis found two separate regressions: inactive-parent
  TMP construction in ArenaInfoPanels, and rejected duplicate CanvasGroup
  additions on PointsPanel (1,826 lines in the captured user log). Build the
  panels synchronously while active, hide before returning; borrow and restore
  the existing list group's alpha/enabled values instead of adding a component.
  Missing/failing native groups now fail open and are quarantined per list/raid;
  once-only full exceptions and construction/masking markers aid diagnosis.
  Both regression harnesses now model the previously missed Unity contracts.
  Panel tests still substitute TMP views and do not certify rendering.

*(handoff lines 4574-4584)*

- **Grenade pick after widened reach (2026-09-11):** fixes the pre-existing
  defect handed over by the grenade-row review. A grenade bound and drawn from
  outside the tracked rig/pocket top level (the backpack without the installed
  UseItemsAnywhere mod; nested pouches with it) stayed
  `Equipment.TopPriorityGrenade` after it was thrown, so every tap of G fell back
  to the weapon until hold-G. `ArenaReachPatches.cs` adds a postfix on
  `FastAccessGrenadeItemView.OnItemRemoved` (the pick, or a container holding it,
  left and is no longer reachable: run the view's own `SetNewTopPriorityGrenade`)
  and a void prefix on `PlayerInputTranslator.vmethod_1` (clear an undrawable pick
  so the native no-pick branch runs).

*(handoff lines 4600-4610)*

Native clips top out at 1.30m vertical travel;
  Arena had admitted up to 1.70m. Additional airborne Climb now waits for at most
  1.31m remaining height, so held input can retry as the jump rises. Standing
  reach and Vault preference remain unchanged. This corrects a proven unsupported
  range, not a proven explanation for all eight drops. See AIR-MOVEMENT-REVIEW.md
  for native asset/grid-coordinate evidence and the frozen log hash.

*(handoff lines 4828-4834)*

Installed UIFixes routes R through native PullOutMag/InsertMag operations if
there is no free magazine slot in the rig. Those two exact operation types were
excluded from both speed and diagnostics; they are now included. Native swap
inventory/callback behavior remains, with owned speed restored before all five
completion/reset boundaries. No UIFixes dependency or setting change. This also
accelerates the same explicit inventory magazine actions inside Arena. Direct
chamber/cartridge work, unknown types, malfunctions, AI and normal raids remain
excluded. Additional native swap transitions can still make it slower overall.

*(handoff lines 4864-4872)*

All 47 detailed mantle dispatch refusals showed a valid Jump_Move/Sprint owner,
no transition, IsJumping=true and Landing=false, but FallingDown=true. The native
MovePlayerState can leave this bool set during a genuine jump; only FallDown.Exit
clears it. Removed only that unreliable bool guard; exact managed Jump/animator
ownership, landing, geometry, stamina and hands guards remain. Real FallDown
stays excluded and the bool is not modified. Alternating queue/refusal reasons
now have separate log throttles instead of consuming all 100 lines immediately.
See both movement/reload review documents for native sources and evidence.

*(handoff lines 4873-4881)*

The user subsequently confirmed reload acceleration works. Their fast/slow
weapon list compared different kits at one fixed setting, not matching reloads
at 1 versus 3. Weight does not appear in the inspected native reload-speed path;
weapon/magazine/mastery/skill and reload variant preserve native differences.
Both slow/fast groups bind SpeedReload. No speculative timing replacement was
made. New bounded `Arena reload diagnostic` lines record weapon template,
factor, original/written/readback values, real Unity hands speed multiplier,
refusals and completion. F12 is live; web config is not polled in active Arena.
Compare the SAME weapon/magazine/reload type with F12 1 and 3 before comparing
different kit weights. See `RELOAD-HANDLING-REVIEW.md`.

*(handoff lines 4918-4928)*

**Airborne mantle still fails:** this run uses UnityAnimatorWrapper, so the
previous FastAnimator-only fix rejected every logged attempt before queuing.

*(handoff lines 5105-5106)*

- **Movement correction and bot-log diagnosis (2026-09-09, later follow-up):**
  the user explicitly reports airborne mantle still fails, including a second
  Space press held after jumping. This supersedes the earlier broad acceptance
  below: absence of errors never proved an actual Jump-to-Climb transition.
  The installed animator graph has no Jump-to-Climb/Vault edges.

*(handoff lines 5124-5128)*

Known Customs invalid-nav spot `(464.91, 1.05, -43.64)`. It is not a spawn, and it lies inside today's Customs Factory Center polygon, about 25 m from the border. Bots were repeatedly stranded there for about 182 s while cached SAIN OnNavMesh reported on-mesh (the sampled NavMesh hit was about 0.94 m away). The geometry issue was kept open (lines 5064-5066, DURATION-DIFFICULTY-REVIEW.md line 92-95). Do not remove a spawn, shift the border or teleport bots on that evidence. An active-search stall there still needs SAIN ActivePath/corner diagnostics.

*(handoff lines 5150-5158)*

The sole error is a SAIN `BotComponent.OnDisable` NRE during
  native pool/world unloading at 12:42:17.339, after profile persistence; no
  movement hook is in that stack. Its precise null/cause remains unattributed.
  Retain the isolated activation and unload findings for follow-up, without
  speculative patches.

*(handoff lines 5181-5185)*

In the ordinary PMC control raid of a GPU acceptance, ending with LEFT loses gear and changes progression natively. Record that separately and never count it as an Arena profile-protection failure (also lines 5417-5418; GPU-RETEST-2026-09-08.md, GPU-ACCEPTANCE-2026-09-08.md).

*(handoff lines 5367-5369)*

**Build and dependency traps**

- Keep the normal layout when practical: `<SPT>/Development/ArenaMode`, sibling
  `Redeploy`, `_decompiled`, and the needed private `_reference` sources.
  ArenaMode does not contain those other repositories or game DLLs.

*(handoff lines 5855-5859)*

- The client references `../Redeploy/Redeploy.Core` relative to the Arena repo.
  Verified Redeploy checkout at handoff: `c938f5c43cb311a8a9ba1f81b2eb10573b99b936`,
  clean (stage 0 of the respawn hardening; older Core builds refuse nothing). Transfer compatible source separately if building; do not assume a DLL
  alone satisfies the project reference.

*(handoff lines 5860-5863)*

- `Shared.props` resolves the game root two directories above the repo and the
  server root under `SPT_Runtime`. In a different layout, verify/override both
  `SPTPath` and `SPTUserPath`. Local `Shared.props.user` is imported and ignored by
  Git, so it must be configured separately on a new machine. Redeploy has its own
  props/deployment target. Check its effective paths too. With both repos under
  `C:\SPT41\Development`, relative defaults already resolve to C:; only override
  where necessary, and inspect mirrored `.user` files for stale D: paths.

*(handoff lines 5864-5870)*

- Builds auto-deploy, including the server build triggered by `dotnet test`.
  A generic `DeployToSpt=false` switch is not honored by the current Arena targets.
  Do not build from an arbitrary worktree until paths, references and deployment
  ownership are settled. Never run concurrent builds into the same installation
  or shared Redeploy output. Prefer Release; rebuild the client last if another
  check rebuilt the shared dependency in Debug.

*(handoff lines 5871-5876)*

Many harnesses use local `_decompiled` sources, native DLLs or D: defaults;
inspect their parameters before running elsewhere. Set `SPT_DATABASE` to the
actual `SPT_Runtime/SPT_Data/database` **directory** for server tests. This is
separate from a harness's `-Database` parameter pointing at `templates/items.json`;
the nested server tests do not automatically inherit that parameter. Require
the expected tests to run, not silently skip. On the GPU host the environment
variable is `C:\SPT41\SPT_Runtime\SPT_Data\database`.

*(handoff lines 5881-5887)*

- Keep licensed audio and attribution together with client assets; use the
  build's asset deployment or a complete verified package, not a guessed DLL set.
  The full solution also needs the installed BigBrain reference DLL. Optional
  runtime BigBrain/PFT/SAIN dependencies must match the actual compatibility
  checks; re-read source and installed versions rather than trusting old notes.

*(handoff lines 5888-5892)*

## Verification runner (2026-11-13)

`tools/Run-ArenaVerification.ps1` keeps a result cache (`tools/ArenaVerificationInputs.ps1`, proved by
`tools/VerificationRunnerChecks`). Its argued exceptions, each a place where a wrong rule would return a stale PASS:

- **What a key leaves out.** Records under `docs/` (everything but `docs/licenses/`) that no reached file names by
  a docs/ path, a unique file name or a quoted "docs" segment; harness folders the step does not reach (a bare
  folder word reaches the whole folder, a folder plus a file path that file); loose `tools/*` entry scripts that
  nothing reaches; ignored files (build output, or regenerated per run); path literals in production code and in
  the xunit sources (test data); the runtime state mods write into their installed folders (logs, APBS
  `wwwroot`, Redeploy's `data`, PitFireTeam teammate databases, SAIN `EditorDefaults.json`). The reviewed payload
  scripts (`$ArenaPayloadLayoutFiles`) name the payload's docs folder, not records, and their enumerations walk
  payloads. `docs/README.md` is a record although two files name it, because both mean the payload copy of the
  root README (`$ArenaPayloadOnlyRecordNamers`); any other mention makes it an input again.
- **A reached file that enumerates directories makes its step wide** (every folder and record in the key), about
  50 of 220 folders. That is deliberate: an enumeration of the checkout cannot be told apart from one of an
  installation. `tools/Verify-PitFireTeamDeployment.ps1` walks the whole checkout (`git ls-files`, every project
  file); the adversarial review of 2026-11-14 found it wrongly listed as a payload script. Only the xunit sources
  can make every step wide; a shared helper does so for the steps that reach it.
- **Fixtures under `artifacts/` are inputs only when registered** (`$ArenaArtifactInputs`): PitFireTeam100Checks
  (the PFT release fixtures), PortedCoverChecks (the decompiled installation),
  `artifacts/optional-mod-releases` (the exact Cola and VisualAssist release DLLs), SvmCompatChecks and
  UseItemsAnywhereChecks (downloaded releases). Every other `artifacts/` path is output; keying output folders
  that gain a GUID folder per run would make those steps uncacheable. A harness that starts reading a fixture
  from `artifacts/` registers its prefix there.
- **Paths outside the key's literal scan**: a variable that names a path (`ARENA_APBS_TEST_ROOT`,
  `SPT_REWARD_RECOVERY_BASELINE`) keys that path's content; a quoted absolute path may contain spaces
  (`'C:\Program Files\Unity\...'`; a folder over 20 000 files makes the step uncacheable); the tools python, node,
  ffmpeg, ilspycmd and mono count by the file they resolve to; `Directory.Build.*`, `NuGet.Config` and `global.json`
  above the checkout and the user's NuGet configuration count by their bytes. Ignored `*.user` files are not
  read by any CLI build here and are not keyed.
- **Found by the first real pass with these rules (2026-11-14):** every one of 62 steps was uncacheable, because
  `BotEffectShaders/Build.ps1` names the Unity editor folder (over 20 000 files) and an asset's provenance
  manifest made that script shared. External paths now count for every step only where shared files name them,
  and an installed application under Program Files counts by its top three levels (a new Unity version is a new
  folder). The new register `tools/verification-steps.txt` names 144 harness folders and, reached as a shared
  file, pulled them all into every key: it is in no key now (`$ArenaNotStepInputs`), and the runner's own files
  are not followed, so `AirPitChecks/NoDeploy.targets`, which the runner passes to every build, is named
  explicitly (`$ArenaRunnerInputs`).
- **Registered fixtures travel with the workers.** A worker mirrors only non-ignored files; IcebergChecks and
  ChopShopChecks run PortedCoverChecks, which reads `artifacts/pft-installed`, and failed in every worker. The sync
  copies the registered `artifacts/` prefixes from the checkout under test. A checkout without the fixture fails
  those steps as before (`tools/Decompile-PitFireTeam.ps1` recreates it).
- **Changing these rules**: add a case to `tools/VerificationRunnerChecks/Verify.ps1` that changes the input and
  expects a rerun, and a fault that removes the input and must fail that case.
- **The key and the selection differ on purpose.** The key is coarse (every shared file, so any production change
  reruns every step) because a miss there is a stale PASS. `-ChangedSince` is fine-grained (evaluated MSBuild
  items of the step's projects, production paths its scripts name, the production projects it builds or tests)
  and only advisory, like a hand-made selection; a selection miss costs a check that did not run, never a
  stale PASS. The register `tools/verification-steps.txt` lists what may be selected; an unregistered harness
  folder that changed is reported, not run. The register is no step's input, so a step registered as it is
  changes no file that selects it; `-ChangedSince` therefore compares the register with the one at the revision
  and selects every entry that is new (SELECT reason "newly registered"; every entry when the register did not
  exist then; a new `Folder:Stage` line is new even when the folder was registered).
- **The runner's own files name paths only to state the rules** (`$ArenaKeyInfrastructureFiles`): their mentions
  are not followed. Following them once pulled 165 harness folders into the reach of VerificationRunnerChecks
  and made `docs/README.md` an input of every step.

Parallel steps and mutants (`-Parallel`, `tools/ArenaVerificationWorkers.ps1`, `Test-ArenaSourceFaults`):

- **Never run two steps side by side in one checkout.** About 30 harnesses run `dotnet test` on ArenaMode.Tests,
  13 build ArenaMode.sln and 9 build ArenaMode.Client through `DoubleJumpChecks/Build-Staged.ps1`, all into the
  production projects' own obj/ and bin/; several write fixed `artifacts/` paths. The workers are separate
  worktrees for that reason, and they must be SIBLINGS of the checkout: 31 harness paths leave the repository
  relatively (`..\..\..\..\BepInEx`, `..\_decompiled`, `..\Redeploy`). Only `../Redeploy` stays shared, and only
  its sources: a build of the client or the solution builds Redeploy.Core through the project reference, and in a
  worker its obj/ and bin/ go to `artifacts\redeploy-build` of that worker (`tools/ArenaWorkerRedeploy.props`).
  Until 2026-11-19 such steps took the mutex `Global\ArenaVerification-RedeployCore` instead; 49 of 162 steps
  matched (most only by naming the client or the solution), and their chain was the whole 52-minute wall time of
  a full pass. Three deploying scripts read `../Redeploy/Redeploy.Core/bin/Release` by path (ArenaAreaChecks:Build,
  PreviewDiagnosticsChecks/Build-Deploy.ps1, SainPersonalityChecks/Verify-Deployment.ps1): in a worker they would
  compare the shared, possibly older DLL, but they deploy, so the live-install guard fails them there anyway
  (Package-TestRelease.ps1 builds a copy under its own folder, which the redirect does not match). The sync
  restores with the worker's variables only while the worker's `artifacts\redeploy-build` is new; if a Redeploy
  project changes its packages later, a `--no-restore` build of it fails with NETSDK1004 (loud, never a PASS):
  delete that folder in the workers.
- **Redirecting another checkout's build output needs the earliest MSBuild hook.** `CustomBeforeDirectoryBuildProps`
  (an environment variable is a property) is imported by `Microsoft.Common.props` before `BaseIntermediateOutputPath`
  gets its default; `CustomBeforeMicrosoftCommonProps` comes after it and is too late. A
  `-p:BaseIntermediateOutputPath` on the command line is a global property and still wins. The project's own obj/
  and bin/ stop being the excluded output folders, so an earlier in-place build's generated sources would be
  compiled a second time (CS0579): the props adds `obj\**;bin\**` to `DefaultItemExcludes`. The import has no
  existence condition: a worker without the props file fails every build there instead of building in place.
- **A worker step's environment is per process.** The steps of all workers run in thread jobs of one runner
  process; a variable set with `$env:` there reaches every worker. The runner starts each step (and the sync's
  `dotnet restore`) through `ProcessStartInfo` with the worker's variables, and merges standard output and error
  into the log in arrival order. Nested processes inherit them, so a nested runner's builds stay in the worker.
- **`Start-ThreadJob` runs at most five jobs at a time** unless `-ThrottleLimit` says otherwise; further jobs wait in
  its queue. Until 2026-11-19 `-Parallel 6` therefore kept one worker idle all the time (5.0 busy workers of 6 in
  every minute of a full pass, 33.8 min); with the limit set to the number of workers the same pass took 30.1 min
  (4 workers: 35.8 min; 6 is the default since). VerificationRunnerChecks `parallel-six` pins it.
- **A process started from a thread job does not stop with the job.** The native call `& $exe` it replaced was
  stopped by `Stop-Job`; a `Process` waited on in one .NET call kept `Stop-Job` waiting until the step ended (40 s in
  a test) and could leave it running in a worker the next run syncs. `Invoke-ArenaWorkerProcess` waits in 250 ms
  slices, so the stop gets through, and kills the process tree in its `finally`.
- **A file whose disk bytes differ from what git checks out is copied on every sync.** With `core.autocrlf=true` a
  worker checks out CRLF; a file written with LF in the checkout under test then differs, and the sync copies it
  with a fresh write time on every run. An MSBuild import copied that way rebuilds every project that imports it
  (the props above, written with LF at first, rebuilt Redeploy.Core in every worker on every run). Write files with
  the checkout's own line endings.
- **The checks after a worker step run in its thread job** (since 2026-11-19): whether the step's inputs moved (its
  scope files, the external and environment fingerprints, the key) and whether its worker still matches the checkout
  under test (the drift check before the worker's next step). In the runner's one thread they cost about 2.3 s a
  step, 6 minutes of a full pass, while every other finished step and every free worker waited. A job runs the
  helper code the runner read at its start (an edit of the checkout during a run does not reach half the jobs) and
  copies the runner's small-file hashes instead of reading their store (several MB) again. A PASS is cached only
  when the job reports that its check ran and found nothing; an error or a missing report keeps it uncached and
  syncs the worker again (two layers, so that removing one alone stays safe). `Invoke-ArenaGitLines` switches the
  process-wide console encoding for its call, now from several jobs at once; the runner decodes step output with
  the encoding it read at its start, and a git path with non-ASCII characters decoded wrongly fails safe (a resync,
  "not cached").
- **A copied file keeps its old write time.** `File.Copy` preserves it, and a source file edited yesterday is older
  than a worker's obj/ output from this morning, so MSBuild would call the stale build current. The sync sets the
  write time of every file it copies to now.
- **The machine's process list is shared by every worker.** The session helper tells a running game and a possible
  private server by process NAME on the whole machine, and the tests that prove it start real stand-ins. The runner
  starts the whole xunit suite in several workers at the same instant: its own step and the wrappers that run `dotnet
  test` on the project without `--filter` (in the pass of 2026-12-12 Block-, Fort-, Iceberg- and SkybridgeTeamBoxChecks,
  EquatorMapChecks and the PftTacticalKit integration; more scripts under tools/ do the same and are not steps of their
  own). So the same test runs at the same moment in several hosts: one host's helper refused over another host's
  stand-in game ("An EFT process is already running"), or took another host's `SPT.Server` stand-in, alive but
  unreadable for some milliseconds while it ends, for a possible private server ("Offline Arena session proof is missing
  or changed"). That was the "known parallel-load flake of `OfflineSessionHelperTests`" from 2026-10 to 2026-12-12; two
  worker logs of 2026-12-11 show one test from 23:44:47.7 to 23:44:49.6 in both hosts. Since then a stand-in game has a
  file name of its own, and the two classes that share the server's name take `MachineProcessGate`
  (`ArenaMode.Tests/MachineProcessGate.cs`, one lock file under `%TEMP%\arena-mode-tests`):
  `ArenaSessionHelperProcessTests` as holders of stand-ins (together), `OfflineSessionHelperTests` alone.
  RewardTransferChecks takes it alone around the stop that reaches the scan, and around its watchdog stop, which ends
  before the scan today. Six hosts started together on the two classes: 10 of 12 runs failed before (always the two
  enter tests), none of 60 after. The price: such a round takes about 160 s instead of 41 s, because the tests that take
  the gate alone run one host after the other; in a full runner pass (75 of 75, 34.8 min, 2026-12-12) the four
  `*TeamBoxChecks` steps took 824 to 836 s each instead of 481 to 750 s the day before, and all steps together 11736 s
  instead of about 10570 s, about three minutes more at six workers. A NEW test class needs the attribute on the class
  when it starts a process named `SPT.Server`, or reaches one of the helper's scans by name
  (`Process.GetProcessesByName` in ArenaMode.Session: `RequireNoRunningGame`, `ProbePrivateServer` and
  `RequirePrivateAbsent`, `ReturnStoppedSessionRewards`, `FindNormalServer`), which `StopArenaServer`,
  `StopServerCommand`, `StopAfterGameExit`, `StartNormal`, `Enter`, `Leave`, a rebuild over a discarded tree and
  `HelperDirectStart` do. `MachineProcessGateTests` refuses a test source that starts processes and names the server's
  exe without being listed there; it cannot see a scan reached without the name. What the gate cannot cover: a checkout
  older than 2026-12-12 (a worker of another branch's runner) is not gated and can still disturb, and be disturbed by, a
  gated one; so is a pass under another user account or with another `TEMP`; stand-ins of a test host that was killed
  live on for up to two minutes outside the gate; a process id the tests hand over as "the old game, gone" can be given
  to a new process at once.
- **A registered step runs the xunit suite only through the runner's own step.** The step "ArenaMode.Tests (xunit,
  once)" runs every test once per pass (`-SkipUnitTests` alone leaves it out). Until 2026-12-12 six registered wrappers
  ran all 5340 tests again (Block-, Fort-, Iceberg- and SkybridgeTeamBoxChecks, EquatorMapChecks,
  `PftTacticalKitChecks/Verify-Integration.ps1`): nothing argued it, each had started when the whole suite was the
  feature's tests (Equator: 662 tests in 2026-09), and at the gate above every extra host queued, so the suite took 514
  to 520 s inside each `*TeamBoxChecks` step. They now pass `--filter` with their own classes and judge the TRX with
  `Assert-ArenaTestRun -RequireFamilies`, one family per class they name. Both halves matter: `dotnet test` exits 0 when
  the filter matches nothing (VSTest writes a TRX with total 0, which `Assert-ArenaTestRun` refuses), and a misspelled
  class among several leaves a run that is not empty and passes without the family check (a family proves one passing
  test of its class, not the class's size; the runner's own step still runs every test). A filter on a FILE name can
  match nothing: `EquatorMapTests.cs` holds the class `EquatorMapConfigTests`, and Equator's server tests sit in the
  partial class `ArenaAreaServerTests` (`EquatorPftAdmissionTests.cs`). A registered wrapper that needs xunit gets the
  same shape. Measured on the same 2026-12-12 selection (`-ChangedSince 5b656aa3 -NoCache`, six workers): the four
  `*TeamBoxChecks` 261 to 288 s instead of 785 to 797 s, EquatorMapChecks 85 s instead of 214 to 288 s, the PFT
  integration 56 s instead of about 262 s; the filtered runs take 1 s of test time (633 to 676, 624 and 192 tests).
  All steps together about 9 000 s instead of 11 480 to 11 736 s, the pass 24.6 min instead of 33.6 to 34.8 min (six
  steps of it failed early on fixtures the fresh worktree lacked; the sum counts them at their length in the rerun,
  1 110 s, the wall time does not). The runner's own step was not faster (270 s; 257 to 392 s in the passes before). Scripts that are not steps still run the whole suite (ApbsCompatibilityChecks, Bowl- and
  ChopShopTeamBoxChecks, CustomsContourChecks:Integration, CustomsAreaRefreshChecks/Verify-Server.ps1, the
  `*-Regression(s).ps1` of ArenaPickup-, Assist- and ArenaLightingChecks, TdmMatchChecks/Run-Regressions.ps1,
  TeamDeathmatchChecks/Verify-ExistingModes.ps1, WeaponLaserIntegrationChecks, `Verify-EntryRestartHardening.ps1`,
  OfflineStartupChecks:Regression through a nested runner, and the release gate in `Package-TestRelease.ps1`, which
  should); naming one of them in a pass beside the runner's step puts a second host at the gate.
- **A registered step does not rerun another registered step.** Until 2026-12-12 the four registered
  `*TeamBoxChecks` (Block, Fort, Iceberg, Skybridge) ran, after their own oracles and classes, EquatorTeamSpawnChecks
  and SpawnGateChecks through their `Verify.ps1`, the programs of ParticipantMenu-, NativeMenu-,
  TeamDeathmatchRuntime-, SpawnShieldScope-, MapModeAdmission- and ArenaPickupChecks, and Release builds of the
  client, the companion and the server; the five map wrappers (Block-, Fort-, Iceberg-, Skybridge-, ChopShopChecks)
  ran the programs of NativeMenu-, AreaConfig-, AreaMapPreview-, ParticipantMenu-, PftPortedMap-, PortedCover-,
  ArenaLighting-, SpawnShieldScope-, ArenaExtraction- and ArenaPickupChecks and AirPitChecks' `NegativeControls.ps1`
  (fourteen compiled PFT faults, the same for every map, registered nowhere). Every one of those harnesses is a
  registered step that runs the same program, most of them with mutants on top; the builds are made by
  EquatorMapChecks (DoubleJumpChecks' `Build-Staged.ps1`, a Release compile of the client project against a staged
  install), the PFT integration (companion), SvmCompatChecks and the xunit project's reference (server). Nothing argued the repetition: BowlTeamBoxChecks (2026-10-23, not registered, so it
  had to carry everything) had it, and each new map copied it. Measured on 2026-12-12, per pass: 233 to 253 s inside
  each TeamBox step (EquatorTeamSpawnChecks 63 to 71 s, SpawnGateChecks 129 to 142 s), 57 to 60 s of programs and 105
  to 112 s of PFT faults inside each map wrapper, about 1 700 s of step time together; afterwards, on warm workers,
  the TeamBox steps took 38 to 40 s, the map wrappers 7 to 8 s and the fault step 107 s. Since then these nine
  wrappers run only their own part, and the PFT faults are the step `tools/AirPitChecks/NegativeControls.ps1`. No
  guard is lost: after every step the runner reads the same installed snapshot as the TeamBox wrappers did, plus four
  live files, and fails the steps that ran meanwhile; the wrappers' sentinel check was weaker still (the server's
  deploy target skips an SPTUserMods path that does not exist, so the sentinel is never created). `-ChangedSince`
  selects each harness by its own sources; a wrapper no longer reruns when only a harness it used to call changed.
  ArenaPickupChecks' `Verify.ps1` took `-SptPath`, so the runner never forwarded an explicit `-SptRoot` to it (only
  the wrappers' calls did); it takes `-SptRoot` now, with `-SptPath` as an alias. And `-ChangedSince` did not select
  a newly registered step whose own files did not change (the register is no step's input, `$ArenaNotStepInputs`
  in `tools/ArenaVerificationInputs.ps1`): over this change it ran the nine wrappers but not the fault step, which was
  named with `-Harness`. Since 2026-12-13 it selects every entry the register did not hold at the revision
  (`Get-ArenaNewlyRegisteredSteps`, see "The key and the selection differ on purpose"). Two more consequences: a map checked by hand through `-Harness` names the steps
  itself, for example `-Harness BlockChecks,BlockTeamBoxChecks,tools/AirPitChecks/NegativeControls.ps1,
  EquatorTeamSpawnChecks,SpawnGateChecks,MapModeAdmissionChecks,TeamDeathmatchRuntimeChecks,NativeMenuChecks,
  AreaConfigChecks,AreaMapPreviewChecks,ParticipantMenuChecks,PftPortedMapChecks,PortedCoverChecks,
  ArenaLightingChecks,SpawnShieldScopeChecks,ArenaExtractionChecks,ArenaPickupChecks,EquatorMapChecks` (one argument,
  no spaces; the last one for the client's Release build); and the registered script path counts the folder AirPitChecks as registered, so a change to the
  unregistered AirPit wrapper `tools/AirPitChecks/Verify.ps1` selects the fault step (a script step's scope is its
  whole folder) instead of printing UNREGISTERED. Not registered and unchanged: BowlChecks, BowlTeamBoxChecks,
  ChopShopTeamBoxChecks, AirPitChecks. Not examined: a scan of the register on 2026-12-12 found about twenty more
  steps whose scripts name other registered harnesses (among them DeathmatchMenuChecks, EquatorMapChecks, the PFT
  integration, `Verify-RewardIntegration.ps1` of TdmMatchMenuChecks, the Customs and polygon area stages); some
  link their sources or run them with mutants, which is not a rerun.
- **The live-install guard is shared.** A deploy fails every step that ran since the last clean check, and the
  steps still running when it was seen, even if someone restores the file before they end; the verdict names
  them all.
- **A mutant costs process start, not compilation**: about 2.9 s per `dotnet run`, of which the compiler takes
  0.17 s and the program 0.12 s. The helper restores once (the baseline `dotnet run`), then builds each mutant
  with `--no-restore` into its own `IntermediateOutputPath`/`OutDir` and runs the DLL, `ARENA_MUTANT_PARALLEL` at
  a time (default 8; the runner sets cores / (2 x workers)). Side by side cannot let a survivor through: each
  mutant still needs its own non-zero exit and its own `FAIL: <name>`.
- **A per-mutant environment variable needs a per-process environment.** `$env:` is process-wide and the mutants
  run in runspaces of one process, so a variable set for one mutant would reach its neighbours. The helper starts
  each mutant's build and program through `ProcessStartInfo` with the variable in that process only
  (ArenaSessionClientChecks pins five sources through variables). A variable the harness sets with `$env:` before
  the call reaches every process, which is what a repository root like `ARENA_REPO_ROOT` needs.
- **A `Prepare` block runs inside the helper.** PowerShell scopes are dynamic: a script block invoked in
  `Test-ArenaSourceFaults` resolves `$fault`, `$copy`, `$directory`, `$source` or `$text` to the helper's own
  variables before the script's. TdmMatchChecks therefore names its extractor `$arenaExtractor`.
- **A mutant that does not compile is never a kill.** With a raw failure text (`-FailurePrefix ''`), a compiler
  error that happens to contain the phrase would have counted; the hand-written loops checked for `error CS` for
  that reason, and the helper now refuses every mutant whose build failed.
- **PowerShell names are case-insensitive.** `$worker = Get-ArenaRepoSnapshot $Worker` inside a function with a
  `[string]$Worker` parameter assigns to the PARAMETER, and the type constraint turns the snapshot into a string.
- **Never start the runner inside a worker for a parallel run.** A worker checkout runs its steps sequentially,
  and a worker is never synced onto the checkout under test: the first version took slot vw2 for itself when it
  was started in ArenaMode-vw2, and the sync's `checkout --force` and `clean` wiped the uncommitted work there
  (review 2026-11-14). Edit and commit in your own checkout, never in a worker.
- **A fresh worker has no restore.** Several harnesses run `dotnet test ... --no-restore` on ArenaMode.Tests or
  `dotnet run --no-restore` on their own project; the sync restores those projects in a worker when their
  `obj/project.assets.json` is missing or older than the project file.
- **A step that does not start is a FAIL.** `$LASTEXITCODE` keeps the value of the last native command (0 from a
  git call), so a missing executable would have read as a PASS and been cached (review 2026-11-14). The runner
  sets it to -1 before every step, and a thread job reports an explicit exit code or -1.
- **VerificationRunnerChecks runs its baseline and its faults side by side** (2026-11-15: ~1 555 s one after
  another, 386 s with four faults beside the baseline; six or all 47 at once are no faster, the baseline is the
  longest path). Each is a child process with its own sandbox, cache and worker checkouts. No toy step counts as
  a Redeploy build (checked by holding `Global\ArenaVerification-RedeployCore` while the parallel cases ran); a toy
  that builds `ArenaMode.Client`/`ArenaMode.sln` or calls `dotnet test` would make the sandboxes queue on that
  machine-wide mutex and wait behind the client builds of a real run. A fault counts only against a green
  baseline and must report exactly once. Side by side makes unrelated failures likelier (a toy build that breaks
  under load), and a fault whose named assertion such a failure also trips would count as killed untested: those
  faults carry their own symptom (`Evidence`), and `parallel-guard` waits for the deploy instead of racing it
  (review 2026-11-15). Do not split the cases across sandboxes to go faster: they run on the
  cache state the cases before them left, and in a fresh sandbox a "reruns the step" assertion passes for a
  step that never ran there.

Traps met while building it:

- **PowerShell passes `$null` to a .NET string parameter as `""`.** `[Environment]::SetEnvironmentVariable($k, $null)`
  therefore leaves an EMPTY variable behind instead of deleting it, and a child process inherits it. Use
  `Remove-Item Env:$k`; the environment fingerprint counts an empty variable as absent.
- **The comma binds before `+`.** `'-p:' + $name + '=' + $copy, "-p:Other=x"` is `'-p:' + $name + '=' + ($copy, "-p:Other=x")`:
  a single argument with both values joined by a space. Parenthesise the concatenation.
- **A function's `Write-Output` is its return value.** A helper that prints a verdict and returns `$true` used as
  `if (Helper)` swallows the verdict line; return the text and let the caller print it.
- **Installed folders move during a test day.** Mods and the server write logs and state into their own folders,
  ArenaMapPort deploys assets several times a day, and Syncthing mirrors both from the GPU hosts. A key over whole
  installed folders went stale every few minutes; the runtime-state pattern above is what was observed
  (`Get-ChildItem -Recurse | Where LastWriteTime -gt ...`), and the verdict of a rerun names the installed part that moved.

## Rewards on the synchronized GPU hosts (2026-11-20)

- **GPU-1 and GPU-2 are one reward installation.** Syncthing mirrors the `installationId` and both run from
  `C:\SPT41\SPT_Runtime`, so every normal server start on either host settles the reward queue of every enrolled
  profile, the GPU-2 test profile included. If both settle while Syncthing has not reconciled them, both write the same
  receipts with their own sequence numbers, and Syncthing keeps one side and renames the other to
  `*.sync-conflict-*-<device>.json` (the device of the WINNING change, not of the copy). The profile then stops paying:
  since 2026-11-13 with `invalid-result-history` at Debug only, from the fix `da490c56` (on `master` since the merge `bc1d912f`) with
  `result-history-foreign-entry` and a Warning. Before a reward test, check that no normal server ran on the other host
  since the last reconcile (`gpu-run server status`, Syncthing completion 100 %), and run normal servers on one host at a
  time. The profile file gets conflict copies the same way (seven on `6ab7db1c` from 2026-11-13 to 2026-11-15).
- **Recovery** moves the copies out of the synchronized tree, never deletes them: all servers off, Syncthing idle, backup,
  then the scoped archive script with a hash check per copy and a canonical sibling required
  ([report](reports/2026-11/REWARD-HISTORY-CONFLICT-20261120.md),
  [remedy](REWARDS-RUNTIME.md#foreign-files-in-the-reward-history)). The next start settles the whole queue at once: on
  2026-11-20 100 receipts, 24 of them paid (433,000 RUB, 43,300 XP) on the test profile.
- **Host logs are UTC, file times on the VM are local.** The 10:26 and 12:15 writers above appear as 09:26 and 11:15 in
  the host logs; match on seconds, not on the hour.

## Team assembly speed (2026-11-29)

- **Do not time EFT's async methods by wrapping their Task.** The continuation of a wrapper resumes through Unity's sync
  context, which can add a frame to the very wait being measured. The probe times the call site's own await and marks
  phases with synchronous hooks keyed by the `BotCreationData` object (`BotProfileClient.CreateProfile` prefix,
  `ABotProfileCreator.GetNewProfile` and `BotCreationData.ChooseProfile` postfixes, the non-async `LoadBundlesAndCreatePools`
  overload prefix). `LoadBundlesAndCreatePools` also has an
  async `Pools` overload that the other one calls: hook only the `PoolsCategory` one.
- **`BotCreationData.Create` with `spawner._botCreator` never reaches `FillCreationDataWithProfiles` or `AddProfiles`.** The
  creator is a `BotCreatorClient`, and `Create` only takes the Fill path for a `BotProfileClient`; ArenaMode's call goes
  `BotCreatorClient.GenerateProfile` -> `BotProfileClient.CreateProfile` -> `GetNewProfile` (pool, null on a miss) ->
  `LoadBots` -> `ChooseProfile` -> bundle call. Hooks on Fill/AddProfiles bind nothing (every probe line reads `n/a`) and
  nothing offline notices; check the creator type in `_decompiled/EFT/LocalGame.cs` before hooking a `BotCreationData` method.
- **Harness pins sit on neighbouring lines.** `AudioContainerGuardChecks` pins that `Plugin.Load` enables the audio guard
  directly after the backup profile patch and that the raid reset resets it directly after; a new enable or reset line goes
  after those, not between.
- **The fast start check is not a second tick.** Anything it did besides `EvaluateMatchStart` (refill, retirement,
  validation) would run unvalidated between two full ticks; the `fast-start-refill` mutant pins that.

- **Team assembly times depend on how warm the game process is (2026-11-29).** In one EFT process the first Team DM
  10v10 assemblies took 61.7 to 79.0 s on Fort, later ones 36.9 s, and Skybridge 31.8 to 35.9 s; a setting tried between
  them (`BotLoadBoostAsyncPriority` High) looked like a 25 % gain until a control run with the default in the same warm
  state was as fast. Compare assembly timings only between runs in the same state (both cold after a fresh start, or both
  after a warm-up raid), and run a control. See docs/reviews/TDM-ASSEMBLY-SPEED-20261129.md, "Native run".
- **The warm-up is a leak (2026-11-30).** Later raids assemble faster because the game never gives the previous raids'
  worn models back (`PlayerBody.SlotView.CreateItemAsync` drops its bundle token, `Pools.AddToken` overwrites tokens of
  overlapping loads). Releasing them (docs/reviews/RAID-BUNDLE-RELEASE-20261130.md, `RaidBundleRelease` = `AfterEveryMatch`) keeps memory flat and
  every assembly as slow as the first: 65 to 80 s for 10v10 on Fort against 77 down to 37 s. Anything that changes what stays
  loaded between raids has to be measured on both sides.
  In the series of 2026-12-11 (release off, two matches per row at the game's limit) one row got faster from its first
  to its second match (73.7 and 46.2 s) and the control did not (58.6 and 60.2 s): two matches do not show the warm-up.
- **A raid takes far more memory at its peak than it leaves behind (2026-12-07).** Team DM 10v10 on Fort: 3 to 4 GB of
  textures and 6 to 7 GB of commit above the menu level, for the length of the raid, against 1.5 GB a kept raid costs. A
  limit on what is free in the menu says nothing about whether the next raid fits; measure the lowest free memory during a
  raid. Read the menu level only once `MenuUI` exists again: before that the finished raid's scenes are still loaded.
- **Free commit is not a limit when Windows manages the page file.** On SPT-GPU-2 free commit fell to 0.3 GB at a raid's
  peak and the page file grew from 3 to 12 GB by itself, without an error. `GlobalMemoryStatusEx` reports commit against
  the page file's current size only; the registry's `PagingFiles` lines say whether the size is fixed.
- **`Settings.cs` is compiled whole by two harnesses.** `tools/AreaConfigChecks` and `tools/TdmMatchMenuChecks` (and through
  them the map checks and `DeathmatchMenuChecks`) compile the unchanged production file: a setting whose type or default
  lives in another production file needs that file linked in both projects, or eleven steps fail to compile while the
  client itself builds.
- **In a raid the game loads one asset bundle at a time, and that is what bounds a team assembly (2026-12-11, read in
  the decompile and measured).** `TarkovApplication` sets `BundleLock.MaxConcurrentOperations = 1` right before
  `GameWorld.OnGameStarted` (TarkovApplication.cs:813, 2896, 3017) and back to `int.MaxValue` when the raid is left
  (:3071). `EasyBundle.LoadingCoroutine` (Diz.Resources/EasyBundle.cs:85-176) waits with `Task.Yield` while the lock is
  taken and holds it for its whole load (file check, `LoadFromFileAsync`, `LoadAllAssetsAsync`). Both teams' preparation
  lanes queue behind it; a loading screen does not (unlimited there, and force mode x3). EngineFixes 0.30 does not touch
  the lock. ArenaMode lifts it to 8 for the assembly window of a Team Deathmatch or Domination match and hands it back
  at the countdown (`Performance/TeamAssemblyBundleLoads`, default 8 since 2026-12-11, 1 to 16 since 2026-12-12 and 1 to
  256 before; 1 = the game's own): a `Team assembly loading: bundle limit 1 -> 8` Debug line in every assembly is that
  default, not a changed setting. Lifted, a Fort 10v10 assembly on SPT-GPU-2 took 10 to 17 s at 8, 16 and 64 and 19 to
  23 s at 4, against 46 to 74 s at the game's own limit; a Factory 10v10 assembly on the slower SPT-GPU-1 (four cores, a
  6 GB card) took 35 to 52 s at 8 against 120 to 206 s. Nothing is gained beyond about 8 on SPT-GPU-2; on SPT-GPU-1 32
  was a little faster, and the one crash of the game in that run (an access violation inside `UnityPlayer.dll`, no
  managed frame in its stack, cause not found) came in an assembly at 32. Neither the async upload priority nor the
  scheduler's step budget adds anything (ten times the budget is slower). One of 24 lifted matches had 382 SAIN
  exceptions; no path from the lift to them was found, and their likely cause is made on the server ("SAIN stops
  ticking" and "A bot weapon can arrive without a magazine" below). Compare assembly times only between matches of the
  same position in a fresh game process. Numbers and the open points: [review,
  D](reviews/TDM-ASSEMBLY-SPEED-20261129.md).
- **The longest frame of a Fort assembly is ArenaMapPort's (2026-12-11).** Its indoor surface pass runs in one frame 4.3
  to 5.3 s after the match start and takes 0.6 to 1.3 s there (`[IndoorSurface] map=arena_prison enabled=False meshes=0
  ... elapsedMs=...`, in 28 of 28 matches), with every setting of ArenaMode. A "max frame" of about a second in a probe
  or in the assembly summary on Fort is that line plus 52 to 105 ms, not bundle loading.
- **SAIN stops ticking the bots behind a bot whose magazine it cannot read.** `BotReload.MaxBulletCount`
  (BotReload.cs:178-193) dereferences the weapon's current magazine without a null check, SAIN's
  `SAINBotSuppressClass.CalcAmmoRatio` calls it every frame in SeekCover, and `BotManagerComponent.ManualUpdate` has no
  try/catch around its loop: such a bot throws in every frame in which SAIN asks, and the bots after it in the loop get
  no SAIN tick in those frames (read in the source). Seen once (2026-12-11): 382 exceptions at up to 67 a second, until
  the match was left; the bot was not identified. A log full of `get_MaxBulletCount` traces is this, not a broken build.
- **A bot weapon can arrive without a magazine, and the bot generator says so only at Debug (2026-12-11).** APBS (2.4.1)
  leaves an optional `mod_magazine` slot empty when every magazine of its pool conflicts with a part already on the
  weapon. `Unable to find magazine for weapon: <id> <name>, using mag template default: <id>` in the server log marks
  such a weapon; the "default" in it is only the type of the spare magazines. With WTT-Armory installed this happens to
  the game's own AXMC (seen at APBS tier 7, the Arena's Maximum difficulty; the AXMC is in the pmcUSEC pools from tier 4
  up): WTT's .300 WM barrel lists the game's .338 bolt as conflicting and, by the code read, is added to the game's
  receiver; the bolt taken instead blocks the only magazine of the pool. No WTT weapon itself was found faulty. It is
  the likely source of the SAIN exceptions above, and it is made on the server before any bundle loads, by neither
  ArenaMode's code nor the bundle limit. Naming the bot needs the server side: since 2026-12-11 ArenaMode's server mod
  writes `Bot weapon without a magazine: '<name>' ... carries <weapon> ...` as a Warning for every such weapon of a live
  Arena raid (`docs/LOGGING.md`), and nothing on the client names it. That line is in the log of the server that hosts
  the raid. The normal server keeps its logs; in a separate Arena session it is the private server's log, and that tree
  (`%LOCALAPPDATA%\maschine-ArenaMode\session\server`) is rebuilt on every enter. A helper with the log archive (in
  `master` since 2026-12-12, in 0.8.0, not in 0.7.0) moves `user\logs\spt\arena-spt-*.log` and
  `user\mods\acidphantasm-progressivebotsystem\logs\pmc_generation.json` to `...\session\logs\<UTC stamp>\` on the
  next enter, paths below the tree kept (the newest 10 sessions, 100 MB); with an older helper installed, copy both from
  the tree before the next enter, or it deletes them. [Review,
  D](reviews/TDM-ASSEMBLY-SPEED-20261129.md), [log archive](ARENA-SESSION-20261021.md) (section 6, step 3).
- **The scheduler's slow-frame count is 6, not 0 (2026-12-11).** The decompile shows `SlowFrames { get; set; }` without
  a value; the constructor's IL sets `_slowFrames = 6` and `_frameTicks = 160000`. Over budget and without force mode
  the scheduler therefore makes one pass every fourth frame, not one per frame. Read constructor defaults from the IL
  (Mono.Cecil over `Assembly-CSharp.dll`), not from the decompile.
- **EngineFixes' loading changes end where the raid starts (0.30.0, read as source).** Its loading section is gated on
  its own loading scope, which closes at `GameWorld.OnGameStarted`, and the 500 ms wait it removes is in
  `BotProfileClient.LoadBots`, which only the raid-start wave preload calls and Arena never reaches
  (`ArenaProfilePreloadPatch` clears the waves). Nothing of it acts on a team assembly.
- **`InGameStatus.InRaid` is the only flag that is set before a raid loads** (`TarkovApplication.GamePrepare`): the raid's
  `GameWorld` becomes the singleton only after `InitLevel`, the longest part of loading, and Arena is armed in between.
  A failed ordinary start can leave the flag set until the next raid ends.

## PitFireTeam post-raid wait (2026-11-30)

- **The guard's `IsProtected` is true for three different windows.** An armed window, a running-raid window (refreshed on
  every access of a live session, the 5-minute boundary refresh) and the 30 s post-raid window all answer "protected". Only
  the last one is a countdown a client may wait out; the guard marks it (`ProtectionWindow.PostRaid`) and the session must
  be Idle. A remaining time read from the expiry of any window would report a refreshed leak limiter as "wait 5 minutes".
- **A Prefix that returns an async task still gets the Postfix.** `ArenaLocalRaidStartedPatch.Postfix` wraps the task of an
  armed or ordinary start; a waiting task is safe only because nothing is armed, pending or ordinary at that point
  (`ArenaPostRaidSettleWait.Plan` takes those as inputs). Re-entering `LocalRaidStarted` from the continuation passes the
  Prefix again: the one-shot mark (bound to the same `LocalRaidSettings`, consumed by the first call that looks) is the only
  thing that stops a second wait, so never key it on a counter or a time.
- **EFT cannot cancel the start.** `TarkovApplication.LocalGameCreate` awaits `LocalRaidStarted` without a token and a local
  raid never offers the abort button, so the wait polls its own abort signals (newer negotiation, selection, `InRaid`).
  A wait superseded by a newer negotiation must not touch the flag, the compatibility state or any arm: the new negotiation
  owns them.

## Other mods on the same game methods: EngineFixes (2026-12-11)

Read from the source of EngineFixes 0.30.0 (odt1, Harmony id `com.odt.enginefixes`); it is not on the default whitelist and
was never run here. The review that led to these is `artifacts/enginefixes-review-20261207/` (ignored, main checkout).

- **A prefix of another mod can replace the game's method.** EngineFixes does it on `LaserBeam.LateUpdate` (it draws
  itself, redraws distant beams from the values an earlier call left in the property blocks and does not write the light
  on those calls), on the input translator for `ECommand.Vaulting` and `VaultingEnd`, and on
  `ObjectsFactory.Pools.AddToken` (it keeps the existing live token and releases the incoming one). A hook that assumes
  "my prefix ran, so the game's code ran" or "what I wrote before the call is consumed by this call" is wrong next to
  it. Look in the prefix, act in a postfix or finalizer on what the call really left behind
  (`ArenaRaidBundleHolds.AfterPoolToken`), keep per-call draw state alive between calls (`ArenaTeamLaserColors.Begin`),
  and treat a skipped original as an unknown state only where the hook really builds on what the original does
  (`ArenaSlideTransitions.AfterCommand`: not for the vault commands).
- **The game's Harmony and the harnesses' Harmony skip prefixes differently.** The game runs HarmonyX 2.9.0
  (`BepInEx/core/0Harmony.dll`, `HarmonyManipulator.WritePrefixes`): every prefix is called, in priority order, and the
  bool results are only and-ed into "run the original". The harnesses use Lib.Harmony 2.3.3, which after a prefix
  returned false skips every later prefix it takes to change the call (a bool return, a ref or out argument, or any
  argument of a class type other than `__instance` and `__state`). A harness scenario with "another mod's prefix"
  therefore shows the Lib.Harmony order only. Write the hook so that both answers are right: the pool hook is (a skipped
  prefix leaves no state and nothing is kept; a prefix that ran sees in its postfix what the entry holds).
- **`[HarmonyPriority]` and `[HarmonyBefore]` work on a `ModulePatch` method** (SPT builds a `HarmonyMethod` from it).
  The laser prefix is `Priority.First` and before `com.odt.enginefixes` by name, because a prefix that replaces
  `LateUpdate` draws from the blocks and the light intensity it finds at that moment. The harness can only pin the
  attributes; the order itself is HarmonyX's.
- **`tools/TeamLaserChecks` has no `Verify.ps1`.** The folder step runs the program only; its mutant scripts are steps of
  their own. Until 2026-12-11 only the folder was registered, and two expectations of `Verify-Beam.ps1` had been stale
  since 2026-09 (commit `20669505` added an earlier check that rejects those mutants first) without any run noticing.
  `tools/TeamLaserChecks/Verify-Beam.ps1` (it runs Brightness and Regression first) and `Verify-Contracts.ps1` are now
  registered. Its scripts compare anchors with `Contains` on the CRLF text: a mutant anchor must be a single line.
- **A harness pin on "exactly one `[PatchPostfix]`" breaks when a file gains a second one.** With `-RequireSingleSite` a
  short anchor (an attribute alone) stops being unique; anchor on the attribute plus the method line.
