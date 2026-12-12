# Arena raid bundle release

Dates: 2026-11-30 (prototype, release after every raid) and 2026-12-07 (automatic release, the owner's choice: "gerne die
automatische freigabe umsetzen"). Branch `feature/raid-bundle-release`. Merged into `master` (`12893fa3`,
2026-12-11), pushed, part of release 0.8.0.
Setting `Performance/RaidBundleRelease`, **default `WhenMemoryIsTight`**.

## The problem (measured)

In one EFT process every Arena match leaves memory behind and nothing gives it back. Fort Team DM 10v10, left right after
the gates opened, SPT-GPU-2 (32 GB RAM, RTX 4070 Ti 12 GB): asset bundles 98 -> 876 -> 1295 -> 1609 -> 1750 in four
matches, none ever unloaded; textures 0.9 -> 8.0 GB; working set 8.1 -> 19.3 GB.

## The cause (decompile, confirmed in the game)

1. `PlayerBody.SlotView.CreateItemAsync` (EFT/PlayerBody.cs:262-268) passes `item.GetAllBundleTokens()`
   (EFT.InventoryLogic/ItemExtensions.cs:610, a plain Retain) into a wait and never keeps the token: every worn item of
   every body holds its bundles until the process ends.
2. `ObjectsFactory.LoadBundlesAndCreatePools` (EFT/ObjectsFactory.cs:712-776) looks for an existing pool before it awaits the
   retain; two overlapping loads of one key both retain and `Pools.AddToken` overwrites the first token. Confirmed: 6 to
   39 overwritten tokens per match.

Both are in the game without mods; Arena only multiplies them (twenty fresh bots per match, respawns).

**The leak is also the warm-up.** Later matches assemble faster (77 s, then 67, 43, 37 s) only because the models of the
earlier matches are still loaded. Giving everything back after every raid keeps memory flat and makes every match
assemble like the first (65 to 80 s). That is why the release is automatic: keep what the machine can afford.

## What it does

Files: `ArenaMode.Client/Performance/RaidBundleHoldLedger.cs` (the holds of each raid, no Unity types),
`RaidBundleReleasePolicy.cs` (the decision and the page-file rule, no Unity types), `ArenaRaidBundleHolds.cs` (gate, hooks,
tick, memory readings), `SystemMemory.cs` (Windows calls), `ArenaRaidBundleHoldReport.cs` (measurement, DeveloperMode).

- **Capture.** A prefix and finalizer on `SlotView.CreateItemAsync` mark the synchronous part of one load; a postfix on
  `GetAllBundleTokens` keeps the token while that mark is set. A prefix on `Pools.AddToken` notes the live token the
  entry holds and a postfix keeps it once the entry has really lost it (2026-12-11: another mod may keep the existing
  token and release the incoming one instead, as EngineFixes 0.30 does; the pool then still owns the old token and it
  is the pool's to release, in either order of the two mods' patches). Kept only while an Arena raid is armed or active, for the body of a `Player` (found through the
  hierarchy, and it must be that player's own body) whose `GameWorld` is this Arena raid's: it owns bundles and pools, is
  the world singleton, and either the server has confirmed the arm for exactly this map or it is the exact active raid.
  Menu, preview, icon, hideout and in-raid inventory models have no such player. Ordinary raids track, keep and release
  nothing; outside an Arena raid the hooks cost two flag reads per worn-item load.
- **Release.** A raid's holds are kept at least until its world object is destroyed (EFT destroys it right after
  `GameWorld.Dispose`, TarkovApplication.cs:2686-2692; an unload is `AssetBundle.Unload(true)`). Raids are released oldest
  first, one at a time, each token once, at most 32 tokens or 400 bundle holds per frame. An unfinished token is never
  released (its loading task would never end); it is left as the game leaves it. A token somebody else released is left
  alone. A raid for which nothing was held is dropped at once.
- **Never while a raid is prepared or runs**, Arena's or an ordinary one: from the game's own flag (`InGameStatus.InRaid`,
  set by `TarkovApplication.GamePrepare` before the raid loads, cleared by `OnGameEnd`) or a bundle-owning world until the
  raid is over. A release that has begun pauses and goes on afterwards. An unload is a hitch, and the raid being loaded is
  about to ask for much of it again.
- **Modes** (`Performance/RaidBundleRelease`):
  - `WhenMemoryIsTight` (default): keep, and give the oldest raid's holds back when the next raid would not leave enough
    memory free (below).
  - `AfterEveryMatch`: every raid's holds are given back three frames after its world is gone, in the black screen. Least
    memory, every match assembles like the first. This is what the prototype did.
  - `Off`: the game's own behaviour. Nothing is tracked and nothing is given back, not even what is kept at that moment.
- **Failure.** A drifted signature or an exception costs this feature only (one warning) and never reaches the game's loading.
- **Log.** Debug only: one "holds kept" or "release" line per decision with the readings behind it; a warning when the
  hooks saw loads but no token, or when no memory value could be read. In DeveloperMode a follow-up 10 s after a release
  says what still holds the released bundles (loaded parents, pool tokens, list tokens, holds kept for other raids,
  unlisted holders).

## The automatic decision

A raid takes far more at its peak than it leaves behind: on the test machine a Team DM 10v10 on Fort took 3.1 to 4.3 GB of
textures and 5.8 to 6.9 GB of commit above the level in the menu, for seconds to minutes, while one kept raid costs about
1.5 GB. A limit on what is free in the menu cannot know that (the first version had one: 4 GB free memory, textures under
40 % of the card; it was replaced the same day). So the decision estimates the next raid's peak:

- **What a raid takes is measured.** While an Arena raid is prepared, runs and is torn down, the lowest free memory is
  noted every 2 s; it is compared with the reading in the menu before that raid. The larger of the last two measured raids
  counts. Until a raid was measured (the first Arena raid of a process never is: there is no reading before it) the
  measured Fort values are assumed: RAM 2 GB, commit 6 GB, video memory 4 GB.
- **The memory between raids is read only once the main menu is back** (`MenuUI` exists again, for 5 s): the game rebuilds
  it after it has unloaded the raid's scenes and unused assets (`ComebackToMainMenu`); before that the finished raid still
  counts. Then every 10 s, and 10 s after a release has finished.
- **Three values**, each "free now minus what a raid takes, against what is wanted free at the peak":
  - **RAM**: free physical memory; wanted `RaidBundleReleaseFreeRamGB`, default 2 GB.
  - **Video memory**: the card's memory minus the loaded textures; wanted `RaidBundleReleaseFreeVideoGB`, default 2 GB.
  - **Commit** (what Windows can still promise: RAM plus page file): only with a page file of fixed size, and then free
    commit plus what the file may still grow by must cover the raid plus 0.5 GB. A page file Windows manages grows as
    needed and is no limit (below). The page-file setting is read once from the registry
    (`Session Manager\Memory Management\PagingFiles`); if it cannot be read, free commit counts as it stands.
- **One raid per answer**, the oldest. The newest raids, whose models the next match is most likely to use again, stay
  longest. If no value can be read at all, holds are given back after every raid (one warning).

## Native measurements (SPT-GPU-2)

### 2026-11-30: everything kept against everything released

Two fresh Arena-session processes, Fort Team DM 10v10, each match left right after the gates opened; values 45 s after the
return to the menu. Evidence: `ArenaMode/artifacts/bundle-leak-20261130/native/{off,on}`.

| After match | Bundles kept | released | Textures GB kept | released | Working set GB kept | released | Assembly s kept | released |
|---|---|---|---|---|---|---|---|---|
| fresh | 98 | 98 | 0.94 | 0.94 | 8.1 | 8.1 | | |
| 1 | 876 | 401 | 3.98 | 1.54 | 14.8 | 13.6 | 77.0 | 79.6 |
| 2 | 1295 | 525 | 5.93 | 1.89 | 16.7 | 14.2 | 66.6 | 71.8 |
| 3 | 1609 | 550 | 7.32 | 1.97 | 17.9 | 14.8 | 42.8 | 65.3 |
| 4 | 1750 | 571 | 8.01 | 2.16 | 19.3 | 15.0 | 36.7 | 70.0 |
| 5 | | 561 | | 2.12 | | 15.4 | | 74.8 |

The hooks saw every load, every kept token was released, none failed. Pool entries without a pool: 0 in every raid. A full
five-minute deathmatch with respawns kept 788 tokens over 1237 bundles; all were released. Leaving took about 4 s longer
when everything was released in the black screen (one pair of deathmatches). What still grows without this leak is small:
render textures (+22 per match), materials (blood drops, muzzle flashes, cartridges), about 0.4 GB working set per match.
The first match's step (8 to 14 GB) is not from this leak. Checked by eye after five releases: bots with full gear and
optics, corpses, the own weapon and hands, a respawn, a killcam replay, the menu.

### 2026-12-07: the automatic release

Fort Team DM 10v10 as above, one fresh Arena-session process per series, values 60 s after the return to the menu, with a
memory timeline from the game (textures, working set) and from Windows (free RAM, free commit, commit limit, page file).
Evidence: `ArenaMode/artifacts/bundle-leak-20261130/native-auto/`.

| Series | Raids kept after matches 1..n | Assembly s | Textures in the menu GB | Working set GB |
|---|---|---|---|---|
| Limits on the menu level (first version; folder `default-4gb-40pct`, `default-more`) | 1, 1, 1, 1, 1, 1 | 78.8, 55.2, 65.1, 51.6, 53.0, 51.4 | 3.96 to 4.57 | 15.2 to 17.2 |
| Measured need, commit always a limit (`need-2gb-1.5gb`) | 0, 0, 0, 0, 0 | 77.1, 72.9, 69.3, 56.2, 58.0 | 1.61 to 1.95 | 14.1 to 15.5 |
| Measured need, page-file rule (`pagefile-rule`; RAM 2 GB, video 1.5 GB wanted) | 1, 2, 2, 3, 2, 2 | 76.8, 53.5, 48.1, 49.7, 47.4, 58.8 | 4.10, 5.87, 5.60, 7.10, 6.19, 6.48 | 15.0, 16.8, 17.2, 18.5, 19.7, 20.1 |

- **What a raid took** (measured by the mod): RAM 0.3 to 2.1 GB, commit 5.8 to 6.9 GB, video memory 3.1 to 4.3 GB. The
  textures in the raid peaked at 5.9, 7.7, 8.8, 8.6, 9.9 and 9.3 GB of the card's 11.7 GB in the last series.
- **Commit was the scarce value on this machine, and it is no limit there.** The page file is managed by Windows. With
  one raid kept, free commit fell to 1.1 GB at a raid's peak (page file 8 GB); counted as a limit it released everything
  after every match (second series). In the last series the page file was at 3 GB after the restart and grew by itself to
  12.4 GB as raids asked for more (commit limit 34.1 -> 43.2 GB; free commit down to 0.3 GB for a moment); six matches,
  no error. Hence the page-file rule.
- **The last series is the shipped rule**, except that the video default was then raised from 1.5 to 2 GB: with three
  raids kept only 1.8 GB of the card were free of textures at the peak, little for render targets and meshes. With 2 GB
  the log's own numbers give two kept raids (4.9 GB free minus 3.1 GB is under 2 GB). **Not run with 2 GB.**
- **Releases in the menu** took 0.1 s for 150 to 170 holds (the unloads follow in the next frames); they came 10 to 12 s
  after the raid's world was gone in these runs, where the result screens are clicked through at once. The frame rate in
  the menu during them was not measured.
- **Seen after partial releases** (the oldest raid released, two kept): a Deathmatch on Fort (bots with gear and
  backpacks, the own weapon with its optic) and a Zombies raid on Fort (32 infected, clothing and knives). No Error line in
  any series. Two `Arena damage exception` lines in the Zombies raid (zombie melee on the test player under the test's
  godmode, thrown in `EFT.BotMemory.GoalTargetBeingHitAction`) have nothing to do with models.
- The installation was put back afterwards (client, server, configuration byte-equal to the backup
  `D:\SPT41-Backups\bundle-auto\20261207-111837`); the profile's items and experience were unchanged.

## Not established, known gaps

- The device-removed error of a census run on 2026-11-30 (match 3 loading) is not explained. Commit was at its limit in
  comparable runs and the page file grew without a failure, so commit alone does not explain it.
- A page file of fixed size was not tested natively (the rule for it is covered offline only). Wine was not tested.
- An ordinary raid in the same process after Arena raids with kept holds was not run natively (the Arena session restarts
  the game for an ordinary raid); offline it pauses every release and is not captured.
- Gun Game, Domination and Tactical were not run with the automatic release; a PitFireTeam squad neither.
- The need of a raid is measured from whole raids of the same kind. A raid left at once, a much larger map or far more
  participants than the two raids before it are estimated too low or too high for one decision.
- Tokens overwritten before the raid's world is the singleton (the loading-screen preload) are not captured and stay
  loaded as in the game itself.
- After a failed ordinary raid start the game's flag can stay set (it is cleared only at a raid's end); nothing is given
  back until the next raid has ended.

## Checks

`tools/RaidBundleReleaseChecks` (real Harmony against stand-ins with a queueing dependency graph; source faults in
`Verify.ps1`), `ArenaMode.Tests/RaidBundleHoldLedgerTests.cs`, `RaidBundleReleasePolicyTests.cs` (policy and page-file
rule). Native only, and seen there: the token hook is not inlined away (tokens seen equals loads seen in every raid), real
unload timing, the page file growing.

Three reviews of the automatic release (signals, state machine, lifetime of kept tokens; 2026-12-07) found no way for a
kept or late-released token to break a model. Their findings were built in: no look and no release while a raid loads, the
memory read only when the menu is back, the follow-up report only in DeveloperMode, one flag read instead of a component
lookup outside Arena raids.

Runner over the prototype `119f6d97` (`-ChangedSince f769305d`, 72 steps, xunit 5030 with the 3 known skips): 64 passed, 8
failed, all 8 green in a sequential rerun (five for a missing PitFireTeam decompile in the new worktree,
`tools/Decompile-PitFireTeam.ps1` is needed once per worktree; three in the known parallel-load flake of
`OfflineSessionHelperTests`).

Runner over the automatic release `7e5e3796` (`-ChangedSince master`, 72 steps, xunit 5,260 with the 3 known skips,
`RaidBundleReleaseChecks` with 270 rejected source faults): 60 passed, 12 failed. Eleven had one cause: `AreaConfigChecks` and
`TdmMatchMenuChecks` compile the whole production `Settings.cs`, which now names the release mode and its limits, and did not
link `RaidBundleReleasePolicy.cs` (the map checks and `DeathmatchMenuChecks` run those two). Both projects link it now; the
twelfth was the known `OfflineSessionHelperTests` flake. All twelve passed in a sequential rerun.

