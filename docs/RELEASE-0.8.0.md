# ArenaMode 0.8.0

12 December 2026. SPT 4.1.x. Single-player only. Successor of
[0.7.0](https://github.com/maschine34675/ArenaMode/blob/v0.8.0/docs/RELEASE-0.7.0.md).
Bundles shared **Redeploy.Core 1.0.28**, identical to the Core in Redeploy 1.1.4.

This release adds the maps Fort and Skybridge, shortens how long Team Deathmatch and Domination
teams take to assemble, limits how much memory an Arena session keeps from match to match, and
supports PitFireTeam 1.1.3 and 1.1.4. It is made for ArenaMapPort 1.0.0. What ran in the game
before the release ran on development builds: the validation section says what ran, when and on
which build, and what did not run. What the release binaries themselves ran is in the native
release check below.

## New

- **Fort and Skybridge** through ArenaMapPort 1.0.0 (`arena_prison` and `arena_railwaystation`,
  Arena's own names for the maps): Gun Game, Deathmatch, Team DM, Domination, Tactical and
  Zombies (20 and 18 bot spawn points), with eight participants by default. A PitFireTeam squad
  exists only in Tactical and Zombies, as on every map; no squad has run on either map. Team DM
  uses the maps' original pockets as team boxes (Fort: USEC north, BEAR south; Skybridge: USEC
  east, BEAR west) for 2v2 to 10v10, and Domination has two capture points, A and B, on each
  map. With them Arena has nine ported maps. The saved map list gains both once, through
  optional-map revision 8: only a list that equals an unedited earlier default is extended, an
  edited list stays as it is. The map screen shows them as gold FORT and SKYBRIDGE labels.
  [Contract](https://github.com/maschine34675/ArenaMode/blob/v0.8.0/docs/reviews/FORT-SKYBRIDGE-INTEGRATION-20261129.md).
- **Team Deathmatch and Domination teams assemble in less time.** Once a raid has started, the
  game loads one asset bundle at a time, and both teams' bots wait in that queue. Arena now lets
  up to 8 load at the same time while the teams assemble and hands the game's limit back at the
  countdown (F12, Performance, `Team Assembly: Bundles At Once`, key
  `Performance/TeamAssemblyBundleLoads`, 1 to 16, default 8; 1 keeps the game's own limit and
  changes nothing). Measured in Fort 10v10 Team DM on the faster test host: 13 to 17 s at 8
  against 46 to 74 s at the game's limit, with the mean frame time about 3 ms longer while it
  lasts. On a slower host (four cores, 5.6 GB of graphics memory) in Factory 10v10: Team DM 38 to
  52 s against 179 to 206 s, Domination 35 to 49 s against 120 to 155 s, with frames not longer.
  Above 8 nothing was gained on the faster host; on the slower host 32 was faster in four of five
  assemblies, and the game crashed once at 32 (cause not found; none of 16 assemblies at 8
  crashed there). The range ends at 16 on the owner's decision after those runs. Every assembly
  writes one `Team assembly loading` line to the Debug log; `Diagnostics/TeamAssemblyStepBudget`
  is a developer measurement and stays off.
  [Contract and numbers](https://github.com/maschine34675/ArenaMode/blob/v0.8.0/docs/reviews/TDM-ASSEMBLY-SPEED-20261129.md).
- **Match start is checked every 0.25 s** in Team Deathmatch and Domination instead of once a
  second: the countdown starts at the next quarter second once both teams are complete and
  active, the countdown end releases the spawn gates at the next quarter second, and the match
  goes live as soon as the gates are open. Refilling, retiring and validating bots, relations
  and the scoreboard stay at once a second, a lost bot still resets the countdown, and the
  countdown is still 3 seconds. Measured: about 0.75 s less per match. While a match is
  assembling, the HUD shows how long it has been assembling, `ASSEMBLING TEAMS · 0:23` (elapsed
  time only, no estimate). Debug only: every team-bot preparation writes one `Team Deathmatch
  preparation probe` line and the end of the assembly one `assembly summary` line per faction.
- **Arena no longer grows without end in one game session.** The game never unloads the models
  of the gear worn in a raid, so an Arena session grew by 1.5 to 3 GB per 10v10 match; those same
  models are also why later matches assemble faster. Arena now keeps them while the machine can
  afford it and gives the oldest match's back, between raids, when the next raid would not leave
  enough RAM or video memory free (it measures what a raid takes). `Performance/RaidBundleRelease`:
  `WhenMemoryIsTight` (default), `AfterEveryMatch` (least memory, every match assembles like the
  first) or `Off` (the game's own behaviour); `RaidBundleReleaseFreeRamGB` and
  `RaidBundleReleaseFreeVideoGB` (2 GB each, shown as `Release Raid Models ...` in F12) say how
  much should stay free at a raid's peak. Nothing is released while a raid loads or runs, and
  ordinary raids are not touched (checked offline; see the validation section).
  [Contract and measurements](https://github.com/maschine34675/ArenaMode/blob/v0.8.0/docs/reviews/RAID-BUNDLE-RELEASE-20261130.md).
- **The Arena session keeps the server logs of earlier sessions.** Every START ARENA rebuilt the
  private server tree and deleted the previous session's server log and server-mod logs with it
  (such as APBS's `pmc_generation.json`). The session helper now moves them first to
  `%LOCALAPPDATA%\maschine-ArenaMode\session\logs\<UTC time>\` and keeps the newest 10 sessions,
  at most 100 MB together (a single file above 32 MB is not kept; unchanged copies of the
  installation's own mod logs are left out). Best effort: the archive never stops or holds up the
  start of a session, and nothing of the profile is touched.
  [Details](https://github.com/maschine34675/ArenaMode/blob/v0.8.0/docs/ARENA-SESSION-20261021.md)
  (section 6, step 3, "Log archive").
- **The server log names a bot weapon without a magazine.** ArenaMode's server mod writes one
  Warning per such weapon of an Arena raid, with the bot's name, the weapon and its slot (at most
  25 per raid, further ones at Debug). In one test installation the bot generator sent such a
  weapon; the generator says so only at Debug, and SAIN can throw every frame for that bot while
  it holds the weapon. Arena only reads: the bot is not changed, and nothing is checked outside
  an Arena raid.

## Fixed

- **PitFireTeam 1.1.3 and 1.1.4:** both dispatch saved companions through a path that bypassed
  Arena's spawn hooks. Arena now binds that dispatch, so saved companions are placed on Arena's
  spawn markers again in bounded areas, and later rounds wait for each companion's own native
  registration before the next squad is accepted. PitFireTeam 1.1.2 and older keep their earlier
  flow. The default whitelist now names 1.1.4 on both sides.
  [Report](https://github.com/maschine34675/ArenaMode/blob/v0.8.0/docs/reports/2026-12/PITFIRETEAM-114-20261212.md).
- **PitFireTeam, start right after an Arena raid:** with PitFireTeam installed, an Arena raid
  started shortly after the previous Arena raid ended no longer ends in the blocking "Arena start
  cancelled to protect your profile ... retry shortly" dialog. PitFireTeam's post-raid protection
  window (30 s) is unchanged and the server still never arms inside it; the loading screen now
  shows "Arena: waiting for PitFireTeam to finish saving (N s)..." and the raid starts by itself
  when the window is over (the wait is capped; if the server still refuses, the same message as
  before follows). Ordinary raids, raids with Fika and starts outside the window are untouched.
  The client reads the remaining time from an optional number in the server's ping answer; an
  old server never sends it.
  [Contract](https://github.com/maschine34675/ArenaMode/blob/v0.8.0/docs/reviews/PFT-SETTLE-WAIT-20261130.md).
- **EngineFixes 0.30** (odt1's mod, not on the default whitelist) and Arena got in each other's
  way in three places, found by reading its source. Each is changed so that Arena behaves the same
  with and without it. (1) **Slide:** EngineFixes handles the vault key itself and skips the
  game's own handling of it; Arena took the skipped key for an unknown state and cancelled a
  running slide at every press and release. A vault key now only ends the slide's held input, as
  it always did without EngineFixes. (2) **Team lasers and laser brightness:** EngineFixes
  redraws distant beams from the values of an earlier frame; Arena's colours and brightness now
  reach that drawing and survive the redraws. (3) **Released raid models:** EngineFixes keeps the
  old pool token and releases the new one; Arena now keeps a token only once the pool has really
  lost it. EngineFixes itself has never run next to Arena.
- **Bot renderer list:** the game keeps the renderer list of every bot it created until the raid
  ends, and with it the bot itself. In an Arena raid that list is now let go as soon as the bot
  has been made visible (the correction EngineFixes makes for all raids). Ordinary raids are not
  touched.
- **Maps another mod adds:** a saved map list that also holds maps another mod added (for example
  BEAQO's) still gets the new maps: only the ids Arena knows are compared with the earlier
  unedited defaults, and the extra ids are kept after them; a map you removed stays removed. With
  a PitFireTeam squad, Tactical and Zombies cannot be picked on such a map ("This map has not
  been checked for a PitFireTeam squad; select Solo or another map."). Saving the server config
  page no longer writes map entries into `config.json` that a mod only added in memory (unless
  you changed them there), and the refusal for such a map whose server data is missing no longer
  names ArenaMapPort.
- **SVM refusal:** when SVM is installed and Arena refuses to start because another mod hooks the
  same raid end ("SVM compatibility failed ... unreviewed outer hook topology"), the message now
  names each unexpected hook with its method, mod assembly, version and Harmony id (up to four).
- **Button names in texts:** the refusal of an ordinary raid in an Arena session says "RETURN TO
  SPT · RESTART" (it said "RETURN TO NORMAL SESSION"), and the package's INSTALL text says
  "START ARENA · RESTART" (it said "START ARENA SESSION"), as the menu shows them.
- **`Performance/BotLoadBoost` description:** it said that a frame over the scheduler's budget
  advances loading by one pass per frame; the game makes one pass every fourth frame there. Text
  only, no behaviour change.

## Compatibility

- **Shared Core 1.0.28** (identical to Redeploy 1.1.4), the bundled and the minimum Core, as in
  0.7.0: this ArenaMode disables its driver with a startup error when Core 1.0.27 or older is
  installed. There is no new Redeploy release with this one.
- **Reviewed whitelist versions** and what kind of review each had: - PitFireTeam 1.1.4 (1.1.3 is
  recognized too): run in the game on 2026-12-12 on native maps in an isolated copy, with a
  candidate build, and checked offline against the released assemblies of 1.0.0, 1.1.2, 1.1.3 and
  1.1.4 (see the validation section). 1.1.2 and older keep their earlier flow. - Dynamic Maps
  1.3.1, Better BepInEx 1.0.9, HUD Breakout 1.4.2 (the main plugin; on standalone SPT without its
  separate `HudBreakout-FikaPatch.dll`), WebOverlay 1.14.0, Brighter Interiors 1.1.2 and Tarkova
  Cola 4.0.2: a review of release metadata, published assemblies and offline harnesses on
  2026-12-12. None of these six versions had run in the game with Arena before the native release
  check; WebOverlay 1.14.0 was loaded in it, and nothing of it was used on purpose. Tarkova Cola
  4.1.3 is not reviewed: its new server route for returning items is not covered by Arena's
  server patch, and its author warns that its startup migration can remove items without the
  content package. Stay on 4.0.2 or older with Arena. - ArenaMapPort 1.0.0: the entry follows the
  release; before this release Fort and Skybridge ran only with an unreleased build of it (see
  the validation section and the native release check). - BEAQO 1.1.0 (Sankese's map pack,
  `com.sankese.CWMapPort`): admitted from a review of its source; nothing of it has run next to
  Arena. It adds its maps through ArenaMode's internal code, so a later ArenaMode version can
  make them drop out. Domination is refused on those maps.
  [Report](https://github.com/maschine34675/ArenaMode/blob/v0.8.0/docs/reports/2026-11/BEAQO-11-REVIEW-20261130.md).
  - HiredOpsMapPort 0.1.0: this author's unreleased prototype, admitted on the author's word
  without a test of Arena next to it; it was loaded in the native release check, where none of
  its locations was entered. Its locations are not Arena maps and Arena never offers them.
  [Forge review](https://github.com/maschine34675/ArenaMode/blob/v0.8.0/docs/reports/2026-12/WHITELIST-FORGE-AUDIT-20261212.md),
  [PitFireTeam](https://github.com/maschine34675/ArenaMode/blob/v0.8.0/docs/reports/2026-12/PITFIRETEAM-114-20261212.md).
- **EngineFixes** (odt1) is not on the default whitelist. Three hooks and a renderer patch of
  Arena were changed for it (see Fixed); next to EngineFixes itself none of them has run.
- **ArenaMapPort 1.0.0** is the version this release is made for. It adds Fort and Skybridge to
  the seven earlier ported maps. With the older ArenaMapPort 0.7.0 the two maps are not offered
  and everything else works as with ArenaMode 0.7.0; older versions behave as described in the
  [notes of 0.7.0](https://github.com/maschine34675/ArenaMode/blob/v0.8.0/docs/RELEASE-0.7.0.md#compatibility).
  ArenaMode does not detect the ArenaMapPort version: it offers each optional map when the map's
  own enabled live location with the exact id exists. Install 1.0.0.
- **PitFireTeam 1.1.4** is the version the whitelist names; 1.1.3 works with the new path, and
  1.1.2 and older keep their earlier flow (an installed 1.1.2 now shows the whitelist's
  version-differs note).
- The whitelist (71 mod entries, 5 deny entries; 0.7.0: 69 and 5) records ArenaMapPort 1.0.0,
  Redeploy 1.1.4, PitFireTeam 1.1.4, Tarkova Cola 4.0.2 and DynamicMaps 1.3.1, and gains BEAQO
  1.1.0 and HiredOpsMapPort 0.1.0. A differing recognized version stays advisory, and user policy
  is preserved. **Changing the whitelist is unsupported:** the shipped `arena-whitelist.json`
  says so in a `_comment` member, as do the README and the Forge description. Editing the list or
  using your own whitelist file (above all `"unlisted": "allow"`) is at your own risk; Arena
  problems in such a setup get no support, and errors are very likely.
- Fika is not supported.

See the [versioned changelog](https://github.com/maschine34675/ArenaMode/blob/v0.8.0/CHANGELOG.md#080---2026-12-12) for the full list.

## Installation

Close game and server first, back up your profile, then extract
**ArenaMode-0.8.0.zip** into the SPT root, merging `BepInEx/` and `SPT_Runtime/`.
Keep one copy of each Arena DLL and the supplied **Redeploy.Core 1.0.28**. The same
Core is bundled in Redeploy 1.1.4; the standalone Redeploy client/server are
optional. Never replace a newer Core with an older copy, and note that this version
refuses Core 1.0.27 or older. BigBrain, its prerequisites and ArenaMapPort are separate
downloads; install **ArenaMapPort 1.0.0** for Fort and Skybridge. Existing F12 settings,
whitelist choices, kits and ladder are preserved.

Upgrade notes. Update the client and the server together: the maps, the map list and the wait for
PitFireTeam's window depend on both sides. The package carries the same files under the same
names as 0.7.0. The shipped `arena-whitelist.json` is replaced by the update; personal choices
belong in `BepInEx/config/com.maschine.ArenaMode.whitelist.json`, which is never shipped or
overwritten.

Four new settings appear at their defaults on the first start: `Performance/RaidBundleRelease`
(`WhenMemoryIsTight`), `RaidBundleReleaseFreeRamGB` and `RaidBundleReleaseFreeVideoGB` (2 each,
range 0.5 to 32) and `Performance/TeamAssemblyBundleLoads` (8, range 1 to 16; 1 restores the
game's own limit), plus the developer setting `Diagnostics/TeamAssemblyStepBudget` (0, off). No
existing setting changed its default, range or section. With the defaults, Arena lifts the game's
one-bundle-at-a-time limit while Team Deathmatch and Domination teams assemble, and gives back the
models of the oldest earlier match between raids when RAM or video memory would run short; set
`TeamAssemblyBundleLoads` to 1 and `RaidBundleRelease` to `Off` for the game's own behaviour. The
map screen's per-map participant counts (section `Map participants`, not shown in F12) gain four
entries, `arena_prison_solo`, `arena_prison_team`, `arena_railwaystation_solo` and
`arena_railwaystation_team`, at their default of 8.

Your saved map list gains Fort and Skybridge once (client `General/OptionalMapsRevision` and
server `optionalMapsRevision` go from 7 to 8), but only if it equals an unedited earlier default;
an edited list, or one where you removed a map, stays as it is. Each time an Arena session is
started, the session helper moves the old private server's logs to
`%LOCALAPPDATA%\maschine-ArenaMode\session\logs\<UTC time>\` first, within the limits named
under New. Nothing else new is written to your disk.

## Validation and remaining limits

Runs below are dated evidence for the builds their records name, not for the release binaries
(those follow in the native release check below). Unless noted, they were native, in the game,
and the records say what was not run. SPT-GPU-2 is the faster test host (12 GB of graphics
memory), SPT-GPU-1 the slower one (four cores, 5.6 GB of graphics memory).

- **Fort and Skybridge** were run on 2026-11-29 on SPT-GPU-2 with the ArenaMode build
  `0.7.0+2c236aff`, Core `1.0.28+50c3df04` and an unreleased ArenaMapPort build
  (`0.7.0+872db46a`, branch `feature/v1.0.0`; the record notes that the published 0.7.0 carries
  the same version string and has neither map), not with the published 1.0.0. Thirteen scenarios
  ran, all steps ok: Team DM 4v4 and 10v10 on Fort and 10v10 on Skybridge (no separate 4v4; its
  Domination 4v4 start goes through the same team-box start), Domination 4v4 on both, Deathmatch
  with eight, solo Zombies and solo Tactical on both, and an ordinary PMC raid on each. The gates
  opened 2.00 to 2.01 s after the release at ArenaMapPort's gate drive scale 0.5 and 3.01 s at
  1.0 (set at run time for the two 10v10 runs); pickups were placed 6 of 6 in every team and
  Deathmatch run; no error line and no ArenaMode or ArenaMapPort warning in any run window. The
  map list read back as migrated (revision 7 to 8). Solo Tactical lost round 1 26.4 s (Fort) and
  12.8 s (Skybridge) after it went live; the log does not name the cause. Not run: any
  PitFireTeam squad on either map, Gun Game, Deathmatch above eight, the local player on a USEC
  formation point (the test profile was placed as BEAR), a match played to its result and reward,
  a player walking into a held gate, and anything heard. For ArenaMapPort 1.0.0 see the native
  release check below, which ran its published server DLL with a later client build. Records:
  [native report](https://github.com/maschine34675/ArenaMode/blob/v0.8.0/docs/reports/2026-11/GPU-FORT-SKYBRIDGE-20261129.md),
  [contract](https://github.com/maschine34675/ArenaMode/blob/v0.8.0/docs/reviews/FORT-SKYBRIDGE-INTEGRATION-20261129.md).
- **The 0.25 s start checks, the HUD timer and the preparation probe** were run on 2026-11-29 on
  SPT-GPU-2 with the test build `0.7.0+74aaced3` (ArenaMapPort `0.7.0+872db46`): nine scenarios
  passed. The gate opening was noticed 1.23 to 1.27 s after the release in all eight team runs
  (before: 2.00 to 2.01 s) and the countdown line reached `Live` after 4.25 to 4.29 s (before:
  5.00 to 5.01 s), about 0.75 s per match. The HUD read `ASSEMBLING TEAMS · 0:01` at the start
  of a Fort 10v10 assembly and counted on. The probe showed one `LoadBots` round trip per faction
  (0.57 to 0.85 s) and 98.8 % of the preparation time in `ObjectsFactory.LoadBundlesAndCreatePools`.
  Not run: a PitFireTeam squad, Tactical and Zombies (their paths use neither the probe nor the
  fast check) and a cold start per setting. Record:
  [team assembly](https://github.com/maschine34675/ArenaMode/blob/v0.8.0/docs/reviews/TDM-ASSEMBLY-SPEED-20261129.md).
- **The lifted bundle limit** was run on 2026-12-11. On SPT-GPU-2 (test build `0.7.0+e4937195`,
  Fort Team DM 10v10, 28 matches in eleven fresh Arena processes, 24 of them with a lifted limit
  and 4 at the game's limit, every value set at run time without being saved): 46.2 to 73.7 s at
  the game's limit, 13.3 to 17.3 s at 8, 10.3 to 17.0 s at 16 and 64; mean frame 12.2 to 14.1 ms at
  8 against 9.5 to 10.8 ms at 1; the limit was handed back with 0 loads in flight in all 24 lifted
  matches. One of the 24 matches logged 382 SAIN `NullReferenceException`s from a bot whose
  magazine could not be read; the bot was not identified, and the record cannot tell the limit from
  chance (none in the 4 matches at the game's limit). On SPT-GPU-1 (Factory 10v10, 29 matches in
  four game processes, normal session; process 1 on `0.7.0+c248c77e` at the game's limit, processes
  2 to 4 on `0.7.0+91671a91`): Team DM 206.2 and 179.2 s and Domination 154.9 and 119.6 s at the
  game's limit (189.1 s for a control in the middle of a run at 8); 35.0 to 51.8 s in all 16
  assemblies at 8 (Team DM and Domination; one Team DM was played to its end, 25 kills, and handed
  the limit back without a Warning); 31.1 to 54.2 s at 32, where the game crashed once (access
  violation inside `UnityPlayer.dll`, ninth match of that process; the cause was not found, and
  whether the loads at once have a part in it is not known). Domination was measured on SPT-GPU-1
  only. In these runs the default of 8 as a shipped default ran on SPT-GPU-1 only; on SPT-GPU-2 8
  was a run-time value. Not run: the hand-back of the limit after a failure, a host with a hard
  disk or less memory, a ported map on the slower host, and the range 1 to 16 as shipped (the owner
  set it on 2026-12-12; 32 and 64 were measured with a wider range and cannot be set any more).
  Records:
  [team assembly, D](https://github.com/maschine34675/ArenaMode/blob/v0.8.0/docs/reviews/TDM-ASSEMBLY-SPEED-20261129.md).
- **The automatic raid bundle release** was run on 2026-11-30 (release after every match) and
  2026-12-07 (automatic release) on SPT-GPU-2, Fort Team DM 10v10, one fresh Arena process per
  series; the record gives no build stamp (it names branch `feature/raid-bundle-release`). With
  every match's models kept, four matches took asset bundles from 98 to 1,750, textures from 0.9
  to 8.0 GB and the working set from 8.1 to 19.3 GB; released after every match, after four
  matches: 571 bundles, 2.2 GB and 15.0 GB. The last series ran with 2 GB of RAM and 1.5 GB of
  video memory wanted free (the shipped default is 2 GB for both; it first ran on this host in
  the native release check below): raids kept after matches 1 to 6 were 1, 2, 2, 3, 2 and 2, and
  assemblies took 76.8, 53.5, 48.1, 49.7, 47.4 and 58.8 s, against 56.2 to 77.1 s when everything
  was released. The Windows-managed page file grew from 3 to 12.4 GB by itself in six matches
  without an error; a Deathmatch and a Zombies raid on Fort after partial releases showed no
  Error line. On 2026-12-11 on SPT-GPU-1 (`0.7.0+91671a91`) the release gave back every hold
  after every match, because the next raid would have left too little video memory free (2.3 to
  3.2 GB free before a raid on that card); the record does not say which setting values that run
  used; two of its matches were Domination. Not run with the automatic release in these runs: Gun
  Game (it ran in the native release check below), Tactical, a PitFireTeam squad, an ordinary
  raid in the same process after Arena raids with kept models (covered offline only: it pauses
  every release), a page file of fixed size (offline only) and Wine. Record:
  [bundle release](https://github.com/maschine34675/ArenaMode/blob/v0.8.0/docs/reviews/RAID-BUNDLE-RELEASE-20261130.md).
- **Waiting for PitFireTeam's window** was run on 2026-11-30 on SPT-GPU-2 with the test build
  `0.7.0+c248c77e`, PitFireTeam installed, Fort Team DM raids left at once and the next started
  without a pause. Starts 26.9 and 27.7 s after the raid's end (the real 30 s window) waited 4.1
  and 3.3 s and started by themselves; with a test-only 43 s window, starts 26.7 and 28.7 s after
  the end waited 17.4 and 15.3 s. No error, refusal or dialog in the four runs. Not run: a wait
  reaching the 45 s cap, leaving the loading screen during the wait, and a PitFireTeam squad in
  the raid. Record:
  [settle wait](https://github.com/maschine34675/ArenaMode/blob/v0.8.0/docs/reviews/PFT-SETTLE-WAIT-20261130.md).
- **The weapon-without-magazine warning** had never been seen in the game before the native
  release check, where it appeared once (see below). The rule was loaded in the server of the
  SPT-GPU-1 run of 2026-12-11 (`0.7.0+91671a91`; the server started without the Warning that
  reports it unavailable, though no log line names the patch as enabled) and stayed silent in 25
  raids, because no such weapon came up. The rule is checked offline against hand-made bots and
  every weapon of the installed database (33 mutants rejected). The finding it rests on (the bot
  generator leaving an optional magazine slot empty) comes from the server's Debug log of one
  test installation; no generated bot with such a weapon was kept. Record:
  [team assembly review](https://github.com/maschine34675/ArenaMode/blob/v0.8.0/docs/reviews/TDM-ASSEMBLY-SPEED-20261129.md).
- **The session log archive** was checked offline only before the native release check: the
  helper's archive ran against stand-in runtimes (four helper tests, 31 checks, 38 mutants
  rejected), with no start of a real Arena session. It then ran once at the start of a real Arena
  session with the release's helper (see the native release check below). The unchanged-copies
  filter described under New is part of the shipped behaviour. Record of the offline check:
  [handoff](https://github.com/maschine34675/ArenaMode/blob/v0.8.0/docs/HANDOFF.md).
- **The EngineFixes changes and the bot renderer patch** were looked at on 2026-12-11 on
  SPT-GPU-2 with the test build `0.7.0+e4937195`, Fort Team DM 10v10, two matches, **without
  EngineFixes installed**. A slide started from a sprint and `IsSliding` read true; six team
  lasers were tracked, tinted and raised (factor 3.0) without a warning; the pool-token hook
  released 174 of 174 and 740 of 740 holds (30 and 14 replaced tokens, none failed); the renderer
  patch was loaded and ran in the 28 matches of that day without an error or warning of its own,
  but its effect was not read. Laser colour and brightness were not judged by eye. Next to
  EngineFixes (0.21.4 and 0.30.0 were read as source only) nothing has run. Record:
  [native look](https://github.com/maschine34675/ArenaMode/blob/v0.8.0/docs/reports/2026-12/GPU-ENGINEFIXES-COMPAT-LOOK-20261211.md).
- **PitFireTeam 1.1.3 and 1.1.4** were run on 2026-12-12 on SPT-GPU-1 in an isolated copy of the
  installation, with an uncommitted candidate build on top of `8d7fe1ae` that was committed
  afterwards as `0b349208` (the record does not show that the committed tree equals the tested
  one). With 1.1.4: Tactical on Customs (Industrial Side) with two companions through rounds 1 to
  3, a controlled death in round 2 with both new followers passing the registry check again, and
  Zombies on Factory with one companion, whose new body registered after a death and wave 2
  started with the exact team. With 1.1.3: Tactical with two companions and Zombies with four.
  The profile changed only at its Hideout timestamp. Offline: 122 checks each for 1.1.3 and 1.1.4
  against the released assemblies, 24 fault injections and 29 placement mutants rejected. Not
  run: ported maps, three companions, a cancellation at a given frame of actor creation; the
  record calls its observations of stalled pursuit no conclusion about navigation or balance.
  Record:
  [PitFireTeam](https://github.com/maschine34675/ArenaMode/blob/v0.8.0/docs/reports/2026-12/PITFIRETEAM-114-20261212.md).
- **The six refreshed whitelist entries** were reviewed on 2026-12-12 from published assemblies,
  release metadata and offline harnesses (74 runner steps, 5,348 passing unit tests; Forge
  returned 65 matched rows across 63 listings); no game, server or deployment ran for that
  review, so none of the six versions ran in the game with Arena. Tarkova Cola 4.0.2's progression
  and body paths match 4.0.0, which is the version the native test of 2026-11-22 covered. The
  record lists what should be retested in the game for Dynamic Maps, Better BepInEx, WebOverlay
  and Brighter Interiors. Record:
  [Forge review](https://github.com/maschine34675/ArenaMode/blob/v0.8.0/docs/reports/2026-12/WHITELIST-FORGE-AUDIT-20261212.md).
- **BEAQO 1.1.0 and maps another mod adds:** nothing of BEAQO was installed or run; the
  review read its text sources only. The handling of foreign map ids, the PitFireTeam refusal on
  such maps and the config page change are checked offline (5,102 passing unit tests, 95 of 95
  runner steps) against a stand-in for BEAQO's patch. An in-game check is open. **HiredOpsMapPort
  0.1.0** was admitted without a test; the installation of 2026-12-11 had it installed during 29
  Arena raids on SPT-GPU-1, and the record says nothing about what it did. Record:
  [BEAQO review](https://github.com/maschine34675/ArenaMode/blob/v0.8.0/docs/reports/2026-11/BEAQO-11-REVIEW-20261130.md).
- **The SVM refusal text, the whitelist `_comment` and the button names in texts** were checked
  offline only (a probe against real Harmony patch information and the session-client and
  version harnesses); the SVM text has not been seen with real hooks.

What had never run in the game before the native release check: the session log archive, the
server warning for a weapon without a magazine, the hand-back of the bundle limit after a
failure, the range 1 to 16 and its description as shipped, BEAQO 1.1.0 and its map handling,
HiredOpsMapPort's scenes, Tarkova Cola 4.0.2 and 4.1.3 with ArenaMode, Dynamic Maps 1.3.1, Better
BepInEx 1.0.9, HUD Breakout 1.4.2, WebOverlay 1.14.0 and Brighter Interiors 1.1.2 as released
versions with Arena, the SVM refusal text with real hooks, EngineFixes in any version, any
PitFireTeam squad on Fort or Skybridge, PitFireTeam 1.1.3 or 1.1.4 on a ported map, and the 0.8.0
build itself. Of these, the native release check below ran the session log archive, the server
warning, the 0.8.0 build itself, the bundle limit at its shipped default with the range read back
as 1 to 16 (not its description in the menu, nor another value), and Fort and Skybridge matches
with PitFireTeam 1.1.4 installed (no squad); WebOverlay 1.14.0 was loaded and not used. The rest
is still open.

What had run only as a run-time setting or on a development build before the native release check:
the bundle limit at 1, 4, 8, 16, 32 and 64 (set without being saved; 8 as a build default only on
SPT-GPU-1); the automatic bundle release (`AfterEveryMatch` as a run-time setting on 2026-12-11;
`WhenMemoryIsTight` on a prototype with 1.5 GB of video memory wanted free, not the shipped 2 GB);
Fort and Skybridge on an unreleased ArenaMapPort build with the gate drive scale raised at run
time for two runs; the wait for PitFireTeam's window against a test-only 43 s window in two of
four starts; and PitFireTeam's saved companions on an uncommitted candidate build, in an isolated
copy, on native maps only. The native release check below ran the bundle limit 8 and
`WhenMemoryIsTight` with 2 GB each as shipped defaults on SPT-GPU-2.

Tactical, Zombies, Akimbo, Molotov and the Translocator remain WIP, and the limits of
[0.4.0](https://github.com/maschine34675/ArenaMode/blob/v0.8.0/docs/RELEASE-0.4.0.md#validation-and-remaining-limits)
still apply. Fika is not supported.

## Native release check

The check ran on the GPU test host SPT-GPU-2 (SPT 4.1.6) with these exact binaries, Redeploy
1.1.4, PitFireTeam 1.1.4 and ArenaMapPort 1.0.0 as installed there: the published server DLL and
a client DLL built one code commit after the 1.0.0 tag. The published ArenaMapPort client did not
run with these binaries, so where this document or the changelog points here for the published
1.0.0, that part is still open. HiredOpsMapPort 0.1.0 and WebOverlay 1.14.0 were loaded beside
them; none of HiredOpsMapPort's locations was entered and nothing of WebOverlay was used on
purpose. At start-up the new settings read their shipped defaults: the bundle limit 8 with the
range 1 to 16, the release mode `WhenMemoryIsTight` with 2 GB each of RAM and video memory wanted
free (read back from the running game's configuration; their descriptions were not looked at in
the F12 menu). Seven raids, the first five in one game process:

- Team Deathmatch on Fort, 4v4 from the pockets: all twenty box markers restored, the teams
  assembled in 9.2 s at the shipped limit of 8 bundles at once, the gates open 1.25 s after the
  release with every formation path revalidated, both factions alive, and an Arena respawn
  through Core 1.0.28 into the south pocket. A second Fort match later in the same process
  assembled in 8.1 s.
- Domination on Skybridge, 4v4: the log reports both points and the objective routes from both
  opened pockets as verified, the teams assembled in 7.3 s, the gates opened, and seven of seven
  bots were alive after a minute.
- Deathmatch and Gun Game ran on Factory with six participants each. While the server generated
  the Deathmatch's bots, its new warning for a bot weapon without a magazine appeared once, for a
  vanilla G36: the first time it was seen in the game. The client's log has no error line in that
  raid.
- The automatic release of raid models with its shipped values: it kept everything after the
  first three matches (86, 236 and 391 holds) and released the oldest kept raid's holds twice
  after the fourth match (86 and 150 holds) and once after the fifth (155), each time because the
  next raid would have left too little video memory free. In the Gun Game match that followed the
  first two releases, five bots were alive when read, and a still shows the HUD, the scoreboard
  line and the first weapon's model.
- A private Arena session was forced for this test with a user whitelist file that denied one
  installed plugin, and was entered and left through the 0.8.0 session helper
  (`START ARENA · RESTART` and `RETURN TO SPT · RESTART`; a new game process was in the main menu
  64.8 s and 64.1 s after the confirm). On entering, the helper moved the six log files of the
  previous Arena session into `session\logs\20261212T194705Z`: the first real run of the log
  archive. Team Deathmatch on Skybridge ran in that session, 4v4 from the pockets with an Arena
  respawn, the teams assembled in 10.4 s; the private server's log has no error.
- A normal Factory raid ran with a Redeploy respawn near the corpse (`Respawn complete.`).
  ArenaMode wrote no log line of its own in that raid.

No warning or error from ArenaMode, ArenaMapPort, Redeploy or Core on the client in the three
game sessions of the run, and no error in either SPT server's log. Unity logged 24 missing-script
warnings while kit bundles loaded in the two Factory matches (they are in earlier records as
well), one Animator note at the end of the second Fort match and one collider note in the normal
Factory raid. Across four of the Arena matches the profile file changed in one value, SPT's own
hideout timestamp; across the session round trip in two timestamps. After the run one remembered
setting that the test recipes had changed (the participant count for Factory) was set back in the
settings file, and the test whitelist file was removed.

Not run: Tactical, Zombies and any PitFireTeam squad with these binaries (Fort and Skybridge
included), a match to its limit or reward, the wait for PitFireTeam's post-raid window (two
matches were started right after the previous one, but the server saw their starts 43 s and 32 s
after the end of the previous raid, which is after PitFireTeam's 30 s window), the hand-back of
the bundle limit after a failure, any bundle limit but 8, the release modes `AfterEveryMatch` and
`Off`, a release because of RAM or commit, 10v10, Fort and Skybridge in any mode but Team
Deathmatch (both) and Domination (Skybridge), BEAQO, HiredOpsMapPort's scenes, Tarkova Cola,
EngineFixes, the SVM refusal, the reviewed versions that differ from the installed ones, the
published ArenaMapPort client, and anything in the game on the second test host. Record:
[GPU-RELEASE-080-20261212.md](https://github.com/maschine34675/ArenaMode/blob/master/docs/reports/2026-12/GPU-RELEASE-080-20261212.md).

## Package checks

Built from `5c32be5b08bc520c943628593ee41293af3e0d1e`. ZIP SHA-256:
`66577952fd83cf73a9601b92781f1a53f59521c5445fba4c6cd66066b19918d2` (7,507,657 bytes, 74 files).
The package manifest records Core 1.0.28 from Redeploy `50c3df0` as a verified input; the bundled
Core is byte-identical to the one in Redeploy 1.1.4. Package contents, paths, hashes, defaults,
31 notice links and 41 audio provenance records passed the package verifier, and the PitFireTeam
rule (no PitFireTeam binary, no byte-identical reference payload) passed against 335 reference
hashes.

Fresh checks in the isolated source snapshot: 5,353 passed with four environment-dependent skips
(two reward-recovery fixtures, the installed-APBS probe and the installed-PitFireTeam
transaction-target probe). The full offline verification register ran as the release gate,
without its cache, on the version commit `66788eaf`: 188 of 188 steps passed, the test suite
among them (5,357 tests, 5,354 passed, three skipped: the two reward-recovery fixtures and the
installed-APBS probe). The documents commit on top of it, the build commit, changes no code; the
17 steps its files select and the test suite passed on it again. No credential scan tool was run.
The 90 commits from 0.7.0 to the build commit were searched for keys, tokens and binaries, and
none was found. The commits first published with this release were also searched for private
addresses, and none was found; two native records published earlier name the test hosts' LAN
addresses.

VirusTotal results below apply to these exact binaries (12 December 2026). The five DLLs had no
malicious or suspicious labels: 69 engines without detection each for the client, the server DLL
and the Core, and 64 each for the gate and the BigBrain compat DLL, where five more engines timed
out. The unsigned helper `maschine-ArenaMode.Session.exe` has **5 malicious labels** (Microsoft
`Trojan:Win32/Wacatac.B!ml`, CrowdStrike `win/malicious_confidence_70% (D)`, Elastic
`malicious (moderate confidence)`, VirIT `Trojan.Win32.MSIL_Heur.A`, APEX `Malicious`) and 64
engines without detection. The helper of every earlier release with a recorded scan (0.3.0 to
0.7.0) had three or four generic labels of this kind; none of them was Microsoft's, which is new
with this build. A manual scan of the same file with Microsoft Defender on the development
machine (signatures of 12 December 2026, real-time and cloud-delivered protection on) reported no
threat; Defender on another machine or with later signatures may decide differently. These
findings are unresolved; they are not established false positives. No antivirus protection needs
to be disabled. The helper carries the separate Arena session: **START ARENA · RESTART**,
**RETURN TO SPT · RESTART** and the direct start run through it and stop working if an antivirus
product blocks or removes the file.

| File | SHA-256 / scan |
|---|---|
| `maschine-ArenaMode.Gate.dll` | [50f4fbd2e7ee…](https://www.virustotal.com/gui/file/50f4fbd2e7ee75bfaba2e617d6581c8823d37ec9e33992dab56cd14095138da4) |
| `maschine-ArenaMode.BigBrainCompat.dll` | [9729051ef8a2…](https://www.virustotal.com/gui/file/9729051ef8a26838f5b42d627b52bcb61b471424f3e419b68207995ec0c91ec6) |
| `maschine-ArenaMode.Client.dll` | [b69464fbed62…](https://www.virustotal.com/gui/file/b69464fbed62ab6bfd98c8e168937558d52f892e4215ed0d765e31f867dfd37b) |
| `maschine-ArenaMode.Session.exe` | [17cfaa0cce4a…](https://www.virustotal.com/gui/file/17cfaa0cce4ae4ad08126b05187f9def6c65953d36509912d08fa4a6c4a1377e) |
| `maschine-Redeploy.Core.dll` | [238d202642b9…](https://www.virustotal.com/gui/file/238d202642b9c3ec1a9895a022b3f8f0e1c4123ccb9863f86cc74f3d1f7802e5) |
| `maschine-ArenaMode.Server.dll` | [8617612a917e…](https://www.virustotal.com/gui/file/8617612a917e829f0cbd2ecda061b7321dd8bf044d03eba4239cbfdfd3589da9) |
