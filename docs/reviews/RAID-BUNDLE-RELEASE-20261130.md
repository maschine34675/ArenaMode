# Arena raid bundle release (prototype)

Date: 2026-11-30, branch `feature/raid-bundle-release` from `master` `f769305d`. Not merged, not pushed, not installed. The
owner approved building and measuring a prototype. Setting `Performance/ReleaseRaidBundles`, **default off**.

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

## What the prototype does

Files: `ArenaMode.Client/Performance/RaidBundleHoldLedger.cs` (rules, no Unity types), `ArenaRaidBundleHolds.cs` (gate,
hooks, tick), `ArenaRaidBundleHoldReport.cs` (measurement).

- **Capture.** A prefix and finalizer on `SlotView.CreateItemAsync` mark the synchronous part of one load; a postfix on
  `GetAllBundleTokens` keeps the token while that mark is set. A prefix on `Pools.AddToken` keeps the token that is
  about to be overwritten. Kept only for the body of a `Player` (found through the hierarchy, and it must be that player's own
  body) whose `GameWorld` is this Arena raid's: it owns bundles and pools, is the world singleton, and either the server has
  confirmed the arm for exactly this map or it is the exact active raid. Menu, preview, icon, hideout and in-raid
  inventory models have no such player. Ordinary raids track, keep and release nothing.
- **Release.** Nothing while the world lives (an unload is `AssetBundle.Unload(true)`). `Plugin.Update` sees the world object
  destroyed (EFT destroys it right after `GameWorld.Dispose`, TarkovApplication.cs:2686-2692), waits three frames and
  releases each kept token once, at most 32 tokens or 400 bundle holds per frame. An unfinished token is never released (its
  loading task would never end); after 60 s it is left as the game leaves it. A token somebody else released is left alone.
- **Switch.** The setting is read when a token would be kept; what was kept is released even if it is switched off later.
- **Failure.** A drifted signature or an exception costs this feature only (one warning) and never reaches the game's loading.
- **Report (Debug).** One line per raid, and 10 s later what still holds the released bundles, taken apart into loaded
  parents, pool tokens, list tokens and unlisted holders. Nothing is logged at Info.

## Native measurement (SPT-GPU-2, 2026-11-30)

Two fresh Arena-session processes with the same build, one with the setting off and one with it on, Fort Team DM 10v10, each
match left right after the gates opened; values 45 s after the return to the menu. Evidence:
`ArenaMode/artifacts/bundle-leak-20261130/native/{off,on}`.

| After match | Bundles off | on | Textures GB off | on | Unity heap GB off | on | Working set GB off | on | Assembly s off | on |
|---|---|---|---|---|---|---|---|---|---|---|
| fresh | 98 | 98 | 0.94 | 0.94 | 4.97 | 4.97 | 8.1 | 8.1 | | |
| 1 | 876 | 401 | 3.98 | 1.54 | 7.95 | 5.53 | 14.8 | 13.6 | 77.0 | 79.6 |
| 2 | 1295 | 525 | 5.93 | 1.89 | 9.51 | 5.73 | 16.7 | 14.2 | 66.6 | 71.8 |
| 3 | 1609 | 550 | 7.32 | 1.97 | 10.33 | 5.77 | 17.9 | 14.8 | 42.8 | 65.3 |
| 4 | 1750 | 571 | 8.01 | 2.16 | 10.98 | 5.83 | 19.3 | 15.0 | 36.7 | 70.0 |
| 5 | | 561 | | 2.12 | | 5.83 | | 15.4 | | 74.8 |

- **The release works.** Bundles level off at about 560 (gear and ammunition pools legitimately survive two raids), texture
  memory at about 2.1 GB. The hooks saw every load (151 of 151, 144 of 144, ...), all kept tokens were released in 1.5 to 2.3 s,
  none failed, none was still loading. Pool entries without a pool: 0 in every raid (the cancelled-load leak the
  review suspected does not occur here). A full five-minute deathmatch with respawns kept 788 tokens over 1237 bundles; all were
  released.
- **It costs the warm-up.** Without the release later matches assemble faster (77 s, then 67, 43, 37 s) because the game
  still has the previous matches' models loaded. With the release every match assembles in 65 to 80 s. **The leak was the
  warmth** that TDM-ASSEMBLY-SPEED-20261129 measured.
- **It costs about 4 s on leaving.** Leaving the raid took 32 s against 28 s; the result screens ran at 16 to 24 fps for
  about 3 s while the bundles were unloaded, against 60 fps without the release (one pair of deathmatches in one process).
- **What still grows** is small: render textures (+22 per match, GPU Instancer's Hi-Z textures, in both series), materials
  (blood drops, muzzle flashes, tracer cartridges), about 0.4 GB working set per match. Not from this leak.
- **The first match is unchanged**: 8 to 14 GB in one step.
- Checked by eye after five releases: bots with full gear and optics, corpses, the player's own weapon and hands, a
  respawn, a killcam replay with the killer's weapon, the menu. No pink or missing model, no Error line in any run. The
  `jet-material-missing` (DeveloperMode only) and `extractor_smoke` lines also appear in runs without this change.
- An ordinary Factory PMC raid in the normal session with the setting on kept and released nothing (no line at all); the profile
  (402 items, experience) was identical before and after. An ordinary raid in the same process after an Arena raid was not
  run: the Arena session restarts the game for that.

Not established: whether texture memory filling the 12 GB card caused the device-removed error of an earlier census run
(texture memory was 5.9 GB after match 2 there, the error came while match 3 loaded); it did not happen in this session,
with either setting.

## Open decision

Memory against assembly time. Options: leave it off (as now), switch it on for players with little memory, or an automatic
middle way: keep a raid's holds (assembly stays warm) and give them back only when memory gets tight, oldest raid first. The
ledger keeps its holds per raid, so the middle way needs only a different release moment. Not built.

## Checks

`tools/RaidBundleReleaseChecks` (real Harmony against stand-ins with a queueing dependency graph, 111 rejected source faults)
and `ArenaMode.Tests/RaidBundleHoldLedgerTests.cs`. Native only, and seen there: the token hook is not inlined away (tokens seen
equals loads seen in every raid), real unload timing, frame cost.

Runner over `119f6d97` (`-ChangedSince f769305d`, 72 steps, xunit 5030 with the 3 known skips): 64 passed, 8 failed, all 8 green in
a sequential rerun. Five had failed because the new worktree had no decompiled PitFireTeam (`tools/Decompile-PitFireTeam.ps1` is
needed once per worktree), three in the known parallel-load flake of `OfflineSessionHelperTests`.
