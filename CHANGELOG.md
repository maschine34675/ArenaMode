# Changelog

Notable changes since **v0.1.0**, reconstructed from the Git history and published
release notes. Dates below are GitHub publication dates.

Released entries describe the behavior **at that release**. Several compatibility
adapters were subsequently removed or moved to Redeploy.Core, as noted under
0.2.0. See [Dependencies and compatibility](docs/DEPENDENCIES.md) for the current
state. Allowing a mod through the whitelist is not a compatibility guarantee.

## Unreleased

- **Arena shops: everything for 1 rouble in the private Arena session.** A new switch on the server's config page, off by
  default. With it on, Prapor, Skier, Peacekeeper, Mechanic, Ragman and Jaeger sell weapons, weapon parts, gear and
  ammunition for 1 rouble each with a practically endless stock, from the weakest items at Prapor to the best at Jaeger.
  Therapist sells medication and provisions, Fence starts empty, and Jaeger and Ref are unlocked for the session.
  Ref keeps his own stock and GP prices, all open at loyalty level 4 whatever your level with him is.
  Weapons come as their default preset. Armor comes without plates, which are sold on their own. Keys, gifts and
  quest or event items are not sold. Set the switch, save and close the page before you start Arena: it applies from that start, and a change to the switch during a private session is not kept. It works only in
  the private session. Your normal traders and your real profile are not touched, and what you buy lasts for that session. A
  second line in the session strip says whether the shops are active; if they could not be set up, SPT's own traders stay
  and the server log says why. Run in the game with SPT 4.1.6, except for the change to Ref. Requested in
  [issue 4](https://github.com/maschine34675/ArenaMode/issues/4). [Record](docs/reviews/SESSION-ECONOMY-20261225.md)

## [0.8.1] - 2026-12-23

ArenaMode 0.8.1 is needed on **SPT 4.1.7**, where ArenaMode 0.4.0 to 0.8.0 cannot start an Arena raid. It also runs on
SPT 4.1.6. Besides that it corrects rewards that were lost at a time limit and with a PitFireTeam squad. Nothing changes
in settings, maps or kits, the shared **Core 1.0.28** is the one of 0.7.0 and 0.8.0, and there is no new Redeploy
release with this one. Where an entry below says what was run in the game, it describes development builds before the
release; what the release binaries themselves ran is in the native release check of the
[release notes](docs/RELEASE-0.8.1.md).

- **Arena runs on SPT 4.1.7.** Every version from 0.4.0 to 0.8.0 accepts only SPT 4.1.6: on 4.1.7 no Arena raid can be
  started ("Arena profile protection unavailable") and no rewards are paid. Arena protects your profile by pausing what
  SPT writes in the background, and it does that only on server versions that were read for it. 4.1.7 was compared with
  4.1.6 and is admitted now. One thing had to be added for it: since 4.1.7 SPT writes your connected time into the
  profile every few minutes. If that had happened in the moment Arena saves the restored profile, the end of the raid
  would have hung until the server was restarted. That write now waits for the next time. The time you spend in an Arena
  match does not count towards SPT's connected time, because the profile goes back to its state before the match. SPT's
  new config presets are not copied into the separate Arena session. SPT's
  own profile page also no longer believes you are still in a raid after an Arena match. A flea offer of yours that
  expires during a match comes back with the next server start, not at once. SPT 4.1.0 to 4.1.5 are not supported and
  have not been since 0.4.0; the texts said "4.1.x". Checked on an isolated 4.1.7 server before the release.
  [Record](docs/reviews/SPT-417-NATIVE-REVIEW-20261223.md)
- **A Team Deathmatch that ends on its time limit no longer loses its rewards to a rounding error.** Such a match could
  end without any reward, kills included: depending on the moment the match began, its played time was reported one
  millisecond short of the limit, and the server did not take the round as finished. The only signs were "No reward for
  the last match." in the rewards menu and the log line "Arena rewards: the final result was not accepted
  (unfinished-round)". With the default limit of 10 minutes this hit about one in eight of the matches that ended on
  the time limit and began in the first half hour after the game was started. The share depends on the limit and on how
  long the game has been running: for a 20 minute limit in a match that began 17 to 34 minutes after the game was
  started it was about one in four. The match clock now reads exactly the limit after such an end, never above it while
  the match is live and never runs backwards, and the reward report states the full limit. The result panel shows the
  full time as well (it could read one second short, `09:59`). A kill reported in the very frame the limit passed could
  void the reward run through a clock reading above the limit; that is closed with it. Matches already played are
  not paid afterwards. The rounding affected no reward in Deathmatch, Tactical, Domination, Gun Game or Zombies.
  Reported with an in-game proof in [issue 5](https://github.com/maschine34675/ArenaMode/issues/5). Checked offline and run once in the
  game on SPT-GPU-2: one match with a 5 minute limit, on a start that the old arithmetic reads one millisecond short,
  ended on the limit, showed `05:00` and was paid (one kill and the win).
  [Record](docs/reports/2026-12/TDM-TIME-LIMIT-REWARD-20261217.md)
- **A death in the very frame the time runs out no longer costs the match its rewards.** In Team Deathmatch and
  Deathmatch with a time limit, and in Tactical without the capture point, the server could refuse the whole match
  because of one such death, kills included ("Arena rewards: the final result was not accepted (event-after-time-limit)"
  in the log). Such a death is now treated the way the mode treated it: it no longer counts once the match or round is
  decided by the clock, and in Tactical with a squad it counts as a death when the survivors are compared. This is rare
  (the death has to fall into one frame) and was found in the code, not in a report. A 0.8.0 server accepts it. Checked
  offline. [Record](docs/reports/2026-12/TIME-LIMIT-DEATH-REWARD-20261218.md)
- **Tactical with a PitFireTeam squad now pays its rewards when the followers fight.** The first kill or death of a
  follower made the whole match unpaid, your own kills included; the rewards menu then read "Last Arena match: no
  rewards (no contest or incomplete combat evidence)." The reward record listed a follower as a friend at the start of
  the round and as an enemy in a kill, and that contradiction voided the match. It has been like that since rewards
  exist, with the capture point on and off. Now your own kills also pay when the followers fight, and with the capture
  point off a round won by the squad pays its bonus, also when a follower finishes it. Kills by followers still pay
  nothing. Solo Tactical and Zombies with a squad were not affected. Matches already played are not paid afterwards. A
  0.8.0 server accepts it. Found in the code and confirmed with the records of eight test matches (the seven in which
  a follower killed or died had paid nothing); checked offline before the release.
  [Record](docs/reports/2026-12/PFT-FOLLOWER-REWARD-SIDE-20261218.md)
- **A Domination match that ends on its time limit shows the full time.** Depending on the moment the match began, the
  result panel and the time on the score line could show one second less than the limit (`09:59` for 10 minutes): the
  result time was read back from a rounded clock stamp, the same rounding as in the Team Deathmatch entry above. It is
  now exactly the limit after such an end, the match clock never reads above the limit while the match is live, and a
  match that ends on its point limit keeps the time it was reached at. Display only: Domination pays by kills, and no
  reward depended on the result time. Checked offline before the release.
- **The ArenaMode launcher shows the ArenaMode emblem** as its file icon in Windows and in the title bar of the profile
  picker, instead of the default program icon.

## [0.8.0] - 2026-12-12

ArenaMode 0.8.0 is made for **ArenaMapPort 1.0.0**, which adds the maps Fort and Skybridge to the
seven earlier ported maps (nine in all). Fort and Skybridge need it. With ArenaMapPort 0.7.0 they
are not offered and everything else works as in ArenaMode 0.7.0; older versions behave as described
under 0.7.0 and 0.6.0. ArenaMode does not detect the ArenaMapPort version; it offers each optional
map when the map's own enabled location is live, so install 1.0.0. The package bundles shared
**Core 1.0.28**, unchanged since 0.7.0 and identical to the Core in Redeploy 1.1.4; there is no new
Redeploy release with this one. This release refuses Core 1.0.27 or older. Where an entry below says
what was run in the game, it describes development builds before the release; what the release
binaries themselves ran is in the native release check of the
[release notes](docs/RELEASE-0.8.0.md).

### Maps

- Added optional **Fort** and **Skybridge** support (ArenaMapPort ids `arena_prison` and `arena_railwaystation`) in
  every mode: Gun Game, Deathmatch, Team Deathmatch, Domination, Tactical and Zombies (20 and 18 bot spawn points). A
  PitFireTeam squad exists only in Tactical and Zombies, as on every map, and no squad has run on either map. Default is
  eight participants. Team DM and Domination use the maps' original pockets (Fort: USEC north / BEAR south, Skybridge:
  USEC east / BEAR west) for 2v2-10v10, and Domination has two capture points, A and B, on each map. The maps need
  **ArenaMapPort 1.0.0** (published 2026-12-03), which the whitelist now records; with an older ArenaMapPort they are
  not offered and nothing changes. The saved map list gains both once through optional-map revision 8 (only a list that
  equals an unedited earlier default; an edited list stays as it is). Checked offline and run in the game on SPT-GPU-2
  on 2026-11-29 (Team Deathmatch, Domination, Deathmatch with 8, Zombies and Tactical solo, plus an ordinary PMC raid)
  with an unreleased ArenaMapPort build (`0.7.0+872db46a`); for the published 1.0.0 see the native release check in the
  [release notes](docs/RELEASE-0.8.0.md). Not run: any PitFireTeam squad, Gun Game, Deathmatch above 8 and a match
  played to its result. [Contract](docs/reviews/FORT-SKYBRIDGE-INTEGRATION-20261129.md)
- A saved map list that also holds maps another mod added (for example BEAQO's) now still gets the new maps: only
  the ids Arena knows are compared with the earlier unedited defaults, and the extra ids are kept after them. A map
  you removed from the list still stays removed.
- With a PitFireTeam squad, Tactical and Zombies cannot be picked on a map that another mod adds to Arena ("This map
  has not been checked for a PitFireTeam squad; select Solo or another map."). Solo and Arena's own maps are
  unchanged.
- Saving the server config page no longer writes map entries into `config.json` that a mod only added in memory
  (unless you changed them there); the refusal for such a map whose server data is missing no longer names
  ArenaMapPort.

### Team assembly and match start

- **Team Deathmatch and Domination teams assemble faster: Team Deathmatch in about a quarter of the time, Domination in
  about a third.** Once a raid has started the game loads one asset bundle at a time, and both teams' bots wait in that
  queue. Arena now lets up to 8 load at the same time while the teams assemble and hands the game's limit back at the
  countdown (F12, Performance, `Team Assembly: Bundles At Once`, key `Performance/TeamAssemblyBundleLoads`, 1 to 16,
  default 8; 1 restores the game's own behaviour and changes nothing). Measured on a fast host (SPT-GPU-2) in Fort 10v10
  Team Deathmatch: 13 to 17 s at 8 against 46 to 74 s at the game's limit, with the mean frame time about 3 ms longer
  while it lasts (12.2 to 14.1 ms against 9.5 to 10.8 ms). On a slower host (SPT-GPU-1: four cores, 5.6 GB of graphics
  memory) in Factory 10v10: 38 to 52 s against 179 to 206 s in Team Deathmatch and 35 to 49 s against 120 to 155 s in
  Domination (Domination was measured on this host only); frames were not longer there. Above 8 nothing was gained on
  the fast host; on the slower host 32 was faster in four of five assemblies, and the game crashed once at 32 (cause not
  found; none of 16 assemblies at 8 crashed there). The setting ends at 16: that range is the owner's decision after
  these runs. The range as shipped and the hand-back of the limit after a failure have not run in the game, and the
  default of 8 as a shipped default ran on SPT-GPU-1 only. One of 24 measured matches with a lifted limit had a bot
  error (a flood of SAIN `NullReferenceException`s from a bot whose magazine could not be read); the bot could not be
  identified. Nothing found links it to the limit. What was found is that the server's bot generator can send a rifle
  without a magazine in some mod setups (seen in the server's Debug log of the test installation), which produces this
  error. `Diagnostics/TeamAssemblyStepBudget` is a developer measurement and stays off (no value was faster). Every
  assembly writes one `Team assembly loading` line to the Debug log.
  [Numbers](docs/reviews/TDM-ASSEMBLY-SPEED-20261129.md)
- Team Deathmatch and Domination now check **match start every 0.25 s instead of once a second**: the countdown starts
  at the next quarter second once both teams are complete and active, the countdown end releases the spawn gates (and
  polls their opening) at the next quarter second, and the match goes live as soon as the gates are open. Refilling,
  retiring and validating bots, relations and the scoreboard stay at once a second, a lost bot still resets the
  countdown, and the countdown is still 3 seconds. Measured: about 0.75 s less per match (the gates were noticed 1.23
  to 1.27 s after release instead of 2.00 to 2.01 s; countdown to live took 4.25 to 4.29 s instead of 5.00 s).
- While a Team Deathmatch or Domination match is assembling, the HUD now shows how long it has been assembling:
  `ASSEMBLING TEAMS · 0:23` (elapsed time only, no estimate; the bot counts are unchanged).

### Memory

- **Arena no longer grows without end in one game session.** The game never unloads the models of the gear worn in a
  raid, so an Arena session grew by 1.5 to 3 GB per 10v10 match; those same models are also why later matches assemble
  faster. Arena now keeps them while the machine can afford it and gives the oldest match's back, between raids, when
  the next raid would not leave enough RAM or video memory free (it measures what a raid takes).
  `Performance/RaidBundleRelease`: `WhenMemoryIsTight` (default), `AfterEveryMatch` (least memory, every match assembles
  like the first) or `Off` (the game's own behaviour); `RaidBundleReleaseFreeRamGB` and `RaidBundleReleaseFreeVideoGB`
  (2 GB each) say how much should stay free at a raid's peak. Nothing is released while a raid loads or runs, and
  ordinary raids are not touched (covered offline only). On the test machine (32 GB RAM, 12 GB card), in a series with a
  wanted free video memory of 1.5 GB, it kept two to three matches: later matches assembled in 47 to 59 s instead of 56
  to 77 s with everything released. The shipped default of 2 GB has not run on that machine. On the slower test host
  (5.6 GB card) the release gave every match's models back after every match, because the next raid would have left too
  little video memory free (the record does not name the values set there). Not run with the automatic release: Gun
  Game, Tactical, a PitFireTeam squad, an ordinary raid in the same process after Arena raids with kept models, and a
  page file of fixed size. [Contract and measurements](docs/reviews/RAID-BUNDLE-RELEASE-20261130.md)
- The game keeps the renderer list of every bot it ever created until the raid ends, and with it the bot itself. In an
  Arena raid that list is now let go as soon as the bot has been made visible (the correction EngineFixes makes for all
  raids). Ordinary raids are not touched. Checked offline; on 2026-12-11 the patch was loaded in the game (SPT-GPU-2,
  without EngineFixes) and ran without a fault of its own, but its effect was not measured.

### Sessions and logs

- **The Arena session keeps the server logs of earlier sessions.** Every START ARENA rebuilt the private server tree and
  deleted the previous session's server log and server-mod logs with it (such as APBS's `pmc_generation.json`), so a
  problem seen in a match could no longer be traced once the next session had started. The session helper now moves them
  first to `%LOCALAPPDATA%\maschine-ArenaMode\session\logs\<UTC time>\` and keeps the newest 10 sessions, at most 100 MB
  together (a single file above 32 MB is not kept; unchanged copies of the installation's own mod logs are left out).
  Best effort: the archive never stops or holds up the start of a session, and nothing of the profile is touched. Before
  this release it was checked offline only (against stand-in runtimes, no start of a real Arena session); for a start of
  a real session with the release's helper see the native release check in the [release notes](docs/RELEASE-0.8.0.md).
  [Details](docs/ARENA-SESSION-20261021.md) (section 6, step 3, "Log archive").
- With PitFireTeam installed, an Arena raid started shortly after the previous Arena raid ended no longer ends in the
  blocking "Arena start cancelled to protect your profile ... retry shortly" dialog. PitFireTeam's post-raid protection
  window (30 s) is unchanged and the server still never arms inside it; the loading screen now shows "Arena: waiting
  for PitFireTeam to finish saving (N s)..." and the raid starts by itself when the window is over (one wait, then the
  normal start; if the server still refuses, the same message as before follows). Ordinary raids, raids with Fika and
  starts outside the window are untouched. Checked offline and run in the game on SPT-GPU-2: starts 26.9 and 27.7 s
  after the raid's end waited 4.1 and 3.3 s (the real 30 s window); with a 43 s test window, starts 26.7 and 28.7 s
  after the end waited 17.4 and 15.3 s; all four started by themselves. Not run: a wait reaching the cap of 45 s,
  leaving the loading screen during the wait, and a PitFireTeam squad in the raid.
  [Contract](docs/reviews/PFT-SETTLE-WAIT-20261130.md)

### Compatibility

- The default whitelist now names PitFireTeam 1.1.4 on both sides, with support for 1.1.3 and 1.1.4 in squad play:
  saved companions are placed on Arena's spawn markers in bounded areas again, and later rounds wait for each
  companion's own registration; 1.1.2 and older keep their earlier flow. Run on 2026-12-12 in an isolated copy on
  SPT-GPU-1 with both versions: Tactical on Customs (Industrial Side, two companions) and Zombies on Factory (one
  companion with 1.1.4, four with 1.1.3), with a candidate build on top of `8d7fe1ae` that was committed afterwards as
  `0b349208` (the record does not show that the committed tree equals the tested one). Not run: ported maps, three
  companions.
- Updated the reviewed versions to Dynamic Maps 1.3.1, Better BepInEx 1.0.9, HUD Breakout 1.4.2 (main plugin, without
  its separate Fika patch DLL), WebOverlay 1.14.0, Brighter Interiors 1.1.2 and Tarkova Cola 4.0.2. A review of release
  metadata, assemblies and offline harnesses; none of the six versions ran in the game with Arena, and a differing
  recognized version stays advisory. Tarkova Cola 4.1.3 is not reviewed: its new server route for returning items is not
  covered, and its author warns that its startup migration can remove items without the content package. Stay on 4.0.2
  or older with Arena. [Forge review](docs/reports/2026-12/WHITELIST-FORGE-AUDIT-20261212.md).
- Changing the whitelist is unsupported: the shipped `arena-whitelist.json` says so in
  a `_comment` member, and so do the README and the Forge description. Editing that list
  or using your own whitelist file (above all `"unlisted": "allow"`) is at your own
  risk; Arena problems in such a setup get no support, and errors are very likely.
- Added BEAQO 1.1.0 (Sankese's map pack, client and server GUID `com.sankese.CWMapPort`) to the default whitelist.
  It adds its maps to Arena through ArenaMode's internal code, so a later ArenaMode version can make them drop out.
  Admitted from a review of its source; nothing of it has run next to Arena.
  [Report](docs/reports/2026-11/BEAQO-11-REVIEW-20261130.md)
- Added HiredOpsMapPort 0.1.0 (this author's Hired Ops map port, a prototype that is not released; client and server
  GUID `com.maschine.HiredOpsMapPort`) to the default whitelist, so that an installation that holds it no longer needs
  the separate Arena session. Admitted on the author's word, without a test of Arena next to it. Its locations
  (`hops_bay5`, `hops_terminal3`) are not Arena maps and Arena never offers them.
- When SVM is installed and Arena refuses to start because another mod hooks the same
  raid end ("SVM compatibility failed ... unreviewed outer hook topology"), the message
  now names each unexpected hook with its method, mod assembly and version and Harmony
  id (up to four), so the log shows which mod it is.
- Three places where **EngineFixes 0.30** (odt1's mod, not on the default whitelist) and Arena got in each other's way,
  found by reading its source. Each is fixed so that Arena behaves the same with and without it. Checked offline and,
  on 2026-12-11, in the game on SPT-GPU-2 without EngineFixes installed; next to EngineFixes nothing has run:
  - **Slide.** EngineFixes handles the vault key itself and skips the game's own handling of it. Arena took a skipped
    key for an unknown state and cancelled a running slide at every press and release of the vault key. A vault key now
    only ends the slide's held input, as it always did without EngineFixes. The slide ran in the game without
    EngineFixes.
  - **Team lasers and laser brightness.** EngineFixes draws laser beams itself and redraws distant ones from the values
    of an earlier frame. Arena's colours and brightness now reach that drawing (Arena's hook runs first), survive the
    redraws, and the brightened light spot no longer falls back to normal on redrawn frames. Without EngineFixes lasers
    look as before; the team-laser state ran in the game without it, but colour and brightness were not judged by eye.
  - **Released raid models.** EngineFixes 0.30 repairs the game's overwritten pool tokens in its own way: it keeps the
    old token and releases the new one. Arena would have taken the token the pool still owns for an orphan and released
    it after the raid. Arena now keeps a token only once the pool has really lost it. The hook ran in the game without
    EngineFixes (174 of 174 and 740 of 740 holds released, 30 and 14 replaced tokens).
  [Report](docs/reports/2026-12/GPU-ENGINEFIXES-COMPAT-LOOK-20261211.md)

### Texts and diagnostics

- Diagnostics (Debug log only, no behaviour change): every team-bot preparation writes one `Team Deathmatch preparation
  probe` line (total, backend round trip or pool hit, bundle loading, frames, mean and longest frame, load boost) and
  the end of the assembly writes one `assembly summary` line per faction; the load boost logs once per raid when it
  engages. [Contract](docs/reviews/TDM-ASSEMBLY-SPEED-20261129.md)
- ArenaMode's server mod now names a bot of an Arena raid whose weapon arrives without a magazine: one Warning per
  weapon in the server log, with the bot's name, the weapon and its slot (at most 25 per raid, further ones at Debug).
  In one test installation the bot generator sent such a weapon (seen in the server's Debug log); the generator says so
  only at Debug, and SAIN can throw every frame for that bot while it holds the weapon. Arena only reads: the bot is
  not changed, and nothing is checked outside an Arena raid. The check was loaded in 25 raids and stayed silent; the
  warning itself has never been seen in the game.
- Texts that still named the Arena session buttons by their old names now use the names
  the menu shows: the refusal of an ordinary raid in an Arena session says "RETURN TO
  SPT · RESTART" (it said "RETURN TO NORMAL SESSION"), and the package's INSTALL text
  says "START ARENA · RESTART" (it said "START ARENA SESSION").
- The description of `Performance/BotLoadBoost` said that a frame over the scheduler's budget advances loading by one
  pass per frame; the game makes one pass every fourth frame there. Text only, no behaviour change.

### Upgrade notes

- Update the client and the server together and keep exactly one copy of each Arena DLL and the supplied Core 1.0.28
  (the same Core as in 0.7.0). The only change on the wire is an optional number in the ping answer that carries the
  PitFireTeam wait described above; an old server never sends it, and the maps and that wait work only with both sides
  at 0.8.0.
- New settings, created with their defaults on the first start (no existing setting changed its default, range or
  section): F12, Performance: `Performance/RaidBundleRelease` (`WhenMemoryIsTight`),
  `Performance/RaidBundleReleaseFreeRamGB` and `Performance/RaidBundleReleaseFreeVideoGB` (2 each, 0.5 to 32) and
  `Performance/TeamAssemblyBundleLoads` (8, 1 to 16; 1 restores the game's own limit); and the developer entry
  `Diagnostics/TeamAssemblyStepBudget` (0, off).
- The saved map list gains Fort and Skybridge once (optional-map revision 7 to 8, client and server), but only if it
  equals an unedited earlier default; an edited list, or one where you removed a map, stays as it is, and the ids of
  maps added by other mods are kept. The server's `config.json` gains the two default map entries only for such an
  unedited list.
- The default whitelist file `arena-whitelist.json` is replaced by every update, so edits to it are lost. Changing the
  whitelist is unsupported (see Compatibility).
- Each start of an Arena session now moves the old private server's logs to
  `%LOCALAPPDATA%\maschine-ArenaMode\session\logs\<UTC time>\` (newest 10 folders, at most 100 MB together). The
  settings file also gains the participant entries of the two new maps (section `Map participants`, not shown in F12,
  default 8). Nothing else new is written to your disk.
- There is nothing to migrate by hand.

## [0.7.0] - 2026-11-22

ArenaMode 0.7.0 is made for **ArenaMapPort 0.7.0**, which adds the map Block. Block needs it. With
the older ArenaMapPort 0.6.0 Block is not offered and everything else works as in ArenaMode 0.6.0;
with 0.5.0 Chop Shop is not offered either, and Tactical on Equator and Iceberg has too few distant
spawn points (as described under 0.6.0). ArenaMode does not detect the ArenaMapPort version; it
offers each optional map when the map's own enabled location is live, so install 0.7.0. The package
bundles shared **Core 1.0.28**, identical to the Core in Redeploy 1.1.4; this release and its
drivers refuse Core 1.0.27 or older.

### Maps

- Added optional **Block** support through ArenaMapPort 0.7.0 (Arena's own name for the map; ArenaMapPort id
  `arena_yard`) in every mode: Gun Game, Deathmatch, Team Deathmatch, Domination, Tactical and Zombies, solo and
  with a PitFireTeam squad (18 bot spawn points). Default is eight participants. Team DM and Domination use the
  map's original pockets, USEC south / BEAR north, for 2v2-10v10, and Domination has its two capture points A and
  B. The map needs ArenaMapPort 0.7.0, which ships it; the saved map list gains it once through optional-map
  revision 7 (only a list that equals the exact previous default; an edited list stays as it is). Checked offline
  and in raids on one test host with a pre-release ArenaMapPort build (Deathmatch, Team DM, Domination, Zombies
  and Tactical solo); PitFireTeam squads on this map have not been run.
  [Contract](docs/reviews/BLOCK-INTEGRATION-20261121.md)
- Chop Shop recommends **six** participants again (eight since 0.6.0). A count you
  already saved for the map stays as it is; the map screen shows the new recommendation
  beside it, and a fresh configuration starts at six.

### Difficulty

- Choose **Maximum** or **Reduced** directly on the Arena map screen. The Combat
  mutator list now leaves room for the full **TRANSLOCATOR (WIP)** label on narrow screens.
- Bots now fight at full strength from the first spawn. Deathmatch, Team Deathmatch, Domination and Tactical no longer start easy and get harder with time, with the length of the match or with your kill streak; Scavs spawn at hard and PMCs at impossible, and the bot equipment level is the map's top level (66 by default) from the first bot (except in PitFireTeam Tactical, where opponent gear stays relative to your profile, and in the first two rounds of solo Tactical, see below).
- New setting **Difficulty > Step** with **Maximum** (default) and **Reduced**. Reduced lowers everything one step: PMCs at hard and Scavs at normal, bot equipment at about 60 % of the top level, two instead of four extra PMCs on top of the PMC floor, a slower refill, half of the extra bot speed (the default 1.5x becomes 1.25x) and position reports to the bots 1.5 times less often. The step is fixed when the raid starts; changing it during a raid takes effect with the next one. The F9 panel shows it read-only. Client and server must be updated together.
- Gun Game is the one mode that still builds up, on a single ramp over the map's ramp time (15 minutes by default): bot equipment climbs from level 1 to the step's level, PMCs switch to the step's level at 80 % of the ramp and Scavs at 50 %, and the extra PMCs grow with it. Your kills and a finished ladder no longer change anything.
- In Gun Game, enemy PMCs now follow the gear build-up more closely: pooled PMC bot profiles that fell more than 5 levels behind it are replaced by freshly generated ones, instead of lagging minutes behind (Scavs are not affected).
- Team Deathmatch and Domination bot requests no longer carry a match clock, and the pooled PMC profiles are warmed only for the level the step asks for at the start (hard in Gun Game).
- Removed the settings Scale Difficulty, Pressure Ramp Minutes, Pressure Streak Percent, Pressure PMC Bonus and Max Bot Difficulty, with their menu rows and the F9 toggle. When the game starts, a saved Scale Difficulty of off, or a Max Bot Difficulty below impossible, selects Reduced once; nothing else in your configuration changes.

### Tactical

- Solo Tactical: the enemy squad's gear is lighter in the first two rounds and full from round 3, so the first rounds are not decided by what a starting budget cannot afford. On the default map the bot equipment level is about 25 in round 1 and 45 in round 2 at Maximum (15 and 27 at Reduced), then the map's top level; a map whose top level is less than a gear tier above an opening level simply plays that round at the top level. The buy screen says what applies, in its own line: "Enemy squad this round: light gear" (round 1), "...medium gear" (round 2) and, once, "Enemy squad from now on: full gear" (round 3). The client reports the round to the server, which is why client and server must be updated together (an old server simply keeps the full level). Pooled PMC profiles that lie outside the round's gear band are replaced by freshly generated ones, with a budget of two purges per level. Scav squads get the lighter band from the server too, but no pool purge and no buy-screen line. Protected PitFireTeam Tactical and every other mode are unchanged.
- The Tactical start money setting now describes the real kit prices (about 180k to 670k; 250k buys one of the five cheapest) instead of 180k to 590k.

### Zombies

- Zombies follow the step through their composition, not their number: at Maximum the horde keeps the configured number alive from wave one, the share of slow walkers fades by 5 points per wave from wave 4 (none left in waves 8 and 9, 5 % once more in wave 10, none from wave 11) and the shooter share grows by a tenth of the setting per wave from wave 2, up to twice the setting and never above 100 % (0 % and 100 % stay exact); every fifth wave is then replaced by a special wave (next entry). At Reduced the mix stays as before with a flat shooter share and at most 24 infected alive at once. Position reports to the bots are not slowed in Zombies.
- Zombie waves no longer stall in the later waves of a long raid: the game stored reloaded bot profiles twice and the second copy could not be used, so spawn requests came back empty. In the test raid (Zombies, 32 alive, no kills) waves 5 to 12 filled at 2.4 to 2.7 infected per second, where waves 5 to 7 had stalled at 0.6 to 0.7. The correction applies to every Arena mode; only Zombies were measured.
- Zombies: the game could put an infected's sound container back into its pool twice when that infected died, after which two infected shared one sound container for the rest of the raid and, rarely, the game's audio failed every frame (`Can't handle not proposed occlusion test : Combined` in the log, with some shots and impacts silent) until one infected died. In an Arena raid a container that is already in the pool is no longer put in a second time; normal raids are unchanged.
- Zombies at Maximum get a landmark every fifth wave from wave 5: waves 5, 15, 25, ... are ALL RUNNERS (no shooters and no slow infected, everything runs at you) and waves 10, 20, ... are ALL SHOOTERS (every infected is a shooter). The screen says NEXT: ALL RUNNERS (or SHOOTERS) when the break before the wave starts, WAVE 5: ALL RUNNERS when it starts, and the status line names the wave. A shooter share of exactly 0 never gets ALL SHOOTERS, and at exactly 100 there are no special waves (every wave is already all shooters). Reduced has no special waves. The log (Debug) gets one line per wave with the number of slow, fast and shooting infected it sent.
- The Zombie menu row ALIVE AT ONCE now shows what the raid will use at the Reduced step: with a setting above 24 it reads `24 (setting 32, Reduced)`; otherwise it shows the setting as before. The slider and the saved value stay the setting.
- Zombies can recover individual confirmed stuck enemies without awarding kills or losing the replacement slot.
- Zombie pursuit and melee share a fair budget of two native planning jobs per frame, preserving attacks and existing movement.
- Zombie waves vary the mix of native slow and fast melee enemies while preserving the configured shooter chance and population limits.

### Movement and devices

- Optional Translocator device: select it, fire to throw/recall one disc, aim to teleport to a clear ground or airborne destination. Disabled by default; Arena only.
- Translocator throws and flight ignore invisible spawn helpers and broad movement volumes, fixing false blocks on Factory while preserving physical walls and destination clearance.
- Improved jump input around ledges and slide transitions, while preserving native collision and separate double-jump credit.
- Landing slides retain collision-reduced momentum; slide jumps keep their direction without adding a second movement impulse.
- Sprint jumps restore the normal hip-fire weapon position. Aiming down sights remains disabled in the air.

### Sessions and rewards

- Entering Arena, returning from it and the end of an Arena raid now work when a mod such as Pack A Punch changes what is written to your profile file (before, Arena declined the start with "save-not-confirmed" or could not finish the raid end). Arena checks the save against what the game's own write produced; without such a mod nothing changes.
- Arena's startup profile writes no longer make Pack A Punch set its data aside as a ".stale" file at the next start. If your Pack A Punch data went missing after Arena 0.6.0, see the recovery steps in docs/PACK-A-PUNCH-COMPAT.md.
- One broken weapon preset (for example from a weapon mod that changed the weapon's slots) no longer makes Arena fall back to the short built-in Gun Game ladder: that preset is left out of the pool, the server log says which one and why (one Warning per start), and the other weapons stay. Thanks to Sankese, whose ArenaMode-WeaponPoolFix add-on supplied the failure analysis and the idea.
- SPT now starts when Arena reward data has a problem. Rewards pause for that start with a Warning in the server log that says why and what to do, no reward is paid, and the next start tries again from the records (Arena itself does not start a new session while the last one may be unsettled; with no Arena session on record it stays usable). A Tarkova Cola reward file problem pauses rewards the same way instead of stopping SPT. Only a still-running Arena server or another SPT server stops the start.
- A file in a profile's reward history that Arena did not write (a sync tool's conflict copy, a backup, a copy) no longer stops that profile's rewards silently. The server log names the file in one Warning per start and says what to do (stop SPT, move the file out of the SPT folder), the reward card says "Rewards are off for this profile: a file in its reward history needs attention" instead of "temporarily unavailable", and the finished Arena matches stay queued and are paid at the next start. Such a file can also no longer shift the numbering of a new reward.
- After Arena, if SPT starts but cannot settle the Arena session yet, the helper no longer reports that SPT could not be reopened: the game opens against the running SPT and one dialog says that rewards are paused, the session is kept and is retried at the next SPT start, with the reason code and, should the pause come back after a restart, what to report. Starting Arena again while that session is unsettled is refused with its own message instead of the generic one.
- SPT now starts after the installation was moved or copied to another folder or drive, as long as every earlier Arena session was finished. If one was not, the message names the folder that can finish it (start SPT from there once, or move the folder back). The startup error now also shows the reason in parentheses.
- The first Arena start after the SPT folder was moved no longer stops on the old private session folder. If the earlier Arena session was finished, Arena starts as usual; if it was not, the message says that this folder was moved, which folder to move it back to, and that deleting the leftover Arena folder is the last resort (unreturned Arena results of that session are then lost).
- The session helper's dialogs now say in plain words what happened, whether your profile was changed (only where that is certain), what to do next and where the logs are, and end with a short code you can quote in a report. A declined start (for example "preflight-save/save-not-confirmed") now names its reason and what usually causes it instead of "Arena startup could not finish".

### Compatibility

- Add Tarkova Cola 4.0.0's research and achievement catalog while preserving older
  reward records. Block Arena-generated Tombstone offering mails and preserve
  pending ordinary offerings. [Protection details](docs/reviews/TARKOVA-COLA-4-20261122.md).
- Record Tarkova Cola 4.0.0, Fontaine FOV Fix 5.0.1 and SPT Realism Common Lib 0.1.0
  in the development whitelist. Core 1.0.28 adds Common Lib controller handoff and
  selective Cola body-state cleanup. Verified standalone and in protected Arena
  with the [documented native scope](docs/reports/2026-11/COLA-FOV-NATIVE-20261122.md).
- Refresh the reviewed whitelist versions for StashFilter 1.1.0, UIFixes 6.0.4, give-ui 5.0.1, Better BepInEx 1.0.4, HUD Breakout 1.4.1, WebOverlay 1.12.0 and ArmorClassIcon 1.1.1 after reviewing current Forge releases. [Complete audit](docs/reports/2026-11/WHITELIST-FORGE-AUDIT-20261121.md).
- Add WTT Armory's installed 2.0.5 client/server identities to the default whitelist. Core 1.0.27 repairs its retained-player Hyperburst state after respawn; the distribution is labelled 3.0.0 upstream.
- Review the installed WTT Content Backport 2.0.7 and CommonLib 3.0.8 versions in the default client/server whitelist.
- Restore Domination objective markers with DynamicMaps 1.3.0 while retaining
  1.2.1 support. Changing DynamicMaps' marker pack keeps the objective diamonds.
  [Integration details](docs/reviews/DOMINATION-MAP-MARKERS-20261101.md).
- Review DynamicMaps 1.3.0 in the default client/server whitelist and corpse-marker advisory. The 1.2.1 minimum remains unchanged. Core 1.0.26 refreshes active map quest/key subscriptions after respawn.
- Review PitFireTeam 1.1.2 and TarkovaCola 3.0.1 for the default whitelist, with
  updated squad lifecycle/persistence contracts and protected new Cola state.
  Older supported PFT versions and Cola reward receipts retain their behavior.
- Add VisualAssist 1.2.0 to the default whitelist. Core 1.0.25 preserves its
  preview through body replacement; Arena guards quick throws from stale
  prediction data. [Integration details](docs/reviews/MOD-REFRESH-20261120.md).

### Upgrade notes

- Upgrade note for edited server configurations: `botTierEndLevel` of a map is now the bot equipment level from the first bot in every mode but Gun Game (Maximum), and, from round 3, in solo Tactical (rounds 1 and 2 are lighter), and `botTierStartLevel` / `botTierRampMinutes` act only in Gun Game (start level and ramp length; at Reduced the start level is also the floor), the start level also being the floor of the Tactical opening rounds. Lower `botTierEndLevel` if you want softer bots than the default 66.

## [0.6.0] - 2026-11-14

ArenaMode 0.6.0 is made for **ArenaMapPort 0.6.0**, which adds the map Chop Shop and more bot
spawn points on every ported map. Chop Shop needs it, and Tactical on Equator and Iceberg works properly only with it. With
ArenaMapPort 0.5.0 Chop Shop is not offered; Gun Game, Deathmatch, Team Deathmatch, Domination
and Zombies on Equator, Bay5, Air Pit, Bowl and Iceberg work as in 0.5.0, but Tactical on Equator
and Iceberg is offered with too few distant spawn points there (Equator 10, Iceberg 9): a solo
squad can arrive short or late, and a PitFireTeam Tactical match can end without a result.
ArenaMode does not detect the ArenaMapPort version, so install 0.6.0. The package bundles shared
**Core 1.0.24**, identical to the Core in Redeploy 1.1.3.

### Maps

- Added optional **Chop Shop** support through ArenaMapPort 0.6.0 in Gun Game, Deathmatch, Team
  Deathmatch, Domination and solo Zombies, **without PitFireTeam Zombies** (a very small walkable
  area), and in solo Tactical (see Tactical). Team DM and Domination use the map's original pockets,
  USEC east / BEAR west, for 2v2-10v10, and Domination has its one capture point. The default is
  eight participants; the saved map list gains the map once through optional-map revision 6.
  It ran on a test machine on 2026-11-12 (menu, Deathmatch, Team Deathmatch 4v4 and 10v10,
  Domination, solo Zombies); its gates get a 15 s watchdog because the match flow polls the opening
  once a second. With ArenaMapPort's 16 bot spawn points on the map, Domination placed 6 of 6
  pickups and solo Zombies from the yard centre filled 32 of 32 on a test machine on 2026-11-13.
  [Contract](docs/reviews/CHOP-SHOP-INTEGRATION-20261112.md),
  [native report](docs/reports/2026-11/GPU-CHOP-SHOP-20261112.md)
- ArenaMapPort 0.6.0 also moves the two exits of each ported map inside the team start areas (data
  only; extraction stays disabled in Arena). Arena now refuses to start, with the reason in the menu
  and at raid start, when its map-exit blocking failed to install: an exit right at the team start
  positions could otherwise end an Arena raid about 8 s after spawning. Ordinary raids are unchanged.
  [Contract](docs/reviews/EXTRACTION-HARDENING-20261113.md)
- With SAIN's bot extraction switched on in its preset (off by default), Arena bots no longer leave
  a match through a map exit; ordinary raids keep SAIN's setting.
  [Contract](docs/reviews/EXTRACTION-HARDENING-20261113.md)

### Domination

- Domination now runs on **The Lab** (three points, A/B/C on floor 1), **The Labyrinth** (one point, X) and in the
  three **Customs areas** (Industrial Center, Industrial Side, Customs Yard; three points A/B/C each, team size
  2 to 5 per side chosen like Team Deathmatch's), without PitFireTeam; whole Customs stays without it. The points
  come from a new layout kind: measured seeds with ordered fallbacks, proved again against the loaded scene at
  match start (floor, clearance, complete paths both ways from the layout's own navigation network, 15 m between
  points, inside the area's contour and, in an area, connected to the starts of both factions); if no candidate of
  a point passes, the match stops instead of playing a smaller layout. Tactical still has no capture point on these
  maps. The refusal text for maps and areas without Domination changed with the list.
  [Contract](docs/reviews/DOMINATION-VANILLA-MAPS-20261113.md)
- Domination: on the vanilla maps the point's letter is now readable from afar (a bold white letter with a dark
  edge on a chip in the owner's colour, at a constant apparent size); on the ported maps, which already have
  the ring and the map markers, the world letter is no longer drawn.
  [Native runs](docs/reports/2026-11/GPU-PRE-RELEASE-POLISH-20261113.md)
- In Domination on the ported maps bots now have the same spawn protection as in Team Deathmatch; it was
  armed but never took effect.
- Domination now earns profile rewards for eligible kills (1,000 RUB + 100 XP each under the default policy, capped per match), like Gun Game and Zombies; there is no match-win bonus, because point ownership has no server-verifiable proof. The rewards card no longer says "No profile rewards in Domination". Existing reward choices are kept. Run natively on GPU-2 on 2026-11-08 (one kill paid at the next normal server start).
- Team DM and Domination tables have fixed seats, as in live Arena: a replacement bot takes over the seat, the name and the running stats of the body it replaces (shown under that name in the scoreboard, killfeed and death notices; the bot profile is not written), and a vacant seat stays on the table as OUT until the replacement arrives. Before, every replacement started a new row under a new name. [Details](docs/reviews/FORK-QUICK-WINS-20261108.md)
- Generated Team DM and Domination bots carry no backpack any more (live Arena issues none); the armband pass removes it with its contents. Their reload magazines always came from the rig and pockets, so they fight as before; only loot, meds, grenades and loose ammo that had landed in the backpack are gone. No switch.
- A refused native bot arrival in Team DM and Domination now names the gate it failed in the retire Warning (stale request, faction, duplicate profile, capacity, group, registration) instead of one generic text.
- Hold the inventory key (Tab by default; the bound keyboard key is read, a mouse-bound key keeps its stock behaviour) in any Arena raid to see the scoreboard tables while you keep moving and shooting; a tap still opens the inventory, under the default key setting on the release of the tap rather than on the press (at most a quarter second later). The F9 panel with its live settings is unchanged and wins over the held table.

### Tactical

- Tactical now runs on **Equator and Iceberg**, solo and with a PitFireTeam squad, and on **Chop Shop**
  solo; the Chop Shop default is **eight** participants. ArenaMapPort 0.6.0's new bot spawn points
  (Equator 16 instead of 10, Iceberg 17 instead of 9, Chop Shop 16) removed the
  reason for the three refusals and for the default of six, so they were decided again against the
  installed data: from the middle of Equator at least six spawn points lie beyond the 25 m safety
  distance (nine from the atrium), on Iceberg at least nine, on Chop Shop 11 to 13 from every player
  start. Chop Shop keeps refusing Tactical with a PitFireTeam squad, because a surviving leader in the
  yard centre can have only three to five distant spawn points and the match would end without a result;
  squad Zombies stay refused on Equator and Chop Shop (too little space). The picker hints follow.
  Played natively on 2026-11-13 on all three maps (three solo rounds each; a PitFireTeam squad on Iceberg and
  Equator); no match was played to its end.
  [Contract](docs/reviews/SPAWN-ROWS-FOLLOWUP-20261113.md),
  [native runs](docs/reports/2026-11/GPU-SPAWN-ROWS-20261113.md)
- Solo Tactical now calls the round's opponents only after you have been moved to the round's start
  point (or have respawned there). Their spawn points keep 25 m from where you actually start: before,
  a fast profile load could measure that distance from the spot you were leaving, and on a small map such
  as Chop Shop, Bay 5 or Equator the squad could appear 10 to 15 m from your new start. The "assembling"
  message and the 45 s wait for the squad now start with the real request.
  [Contract](docs/reviews/SOLO-TACTICAL-SPAWN-REVIEW.md),
  [native runs](docs/reports/2026-11/GPU-SOLO-SQUAD-ORDER-20261113.md)
- Tactical (solo and PitFireTeam) gets an optional **capture point** (default on, F12 `Tactical/Objective`): on Factory and the six ported maps (Equator, Bay 5, Air Pit, Bowl, Iceberg, Chop Shop) one verified point of the Domination layout appears 60 s into the round's combat (`ObjectiveAfterSeconds`, 0-300); the side that holds it alone for 10 s (`ObjectiveHoldSeconds`, 3-60) wins the round, both sides on it freeze the hold, an empty point resets it, elimination still ends a round first and the round timer is unchanged. With BigBrain installed the enemy squad spreads out across the middle of the arena until the point appears instead of rushing you (without BigBrain the squad plays as before); PitFireTeam companions are never driven, and in the team arena the squad leaves the point once the PMC is down. A ring, a beam and a `POINT` label mark the point, the Tactical status line adds `POINT in 23s` / `POINT you 40%` / `POINT contested`; maps without a layout and areas play by elimination (`no capture point here`), and the menu copy promises the point only where there is one. With the point on, profile rewards pay kills only (no server round-win reward; the in-raid roubles bonuses are unchanged), like Domination; the server admits that rule for Tactical. The appear and hold times are read at each round start, so a live F12 change applies from the next round; a Warning names an appear plus hold time beyond the round timer. Adapted from the fork survey's TeamFight objective. [Details](docs/reviews/TACTICAL-OBJECTIVE-20261108.md)
- Tactical shuts the doors a round left open at the next round start (`Tactical/CloseDoorsAtRoundStart`, default on); doors the map itself starts open, locked, broken and blocked doors and doors with map-script triggers are left alone.
- The Tactical and Zombies descriptions in the map screen name the PitFireTeam option again
  ("PFT optional", as the row labels abbreviate it): since the compact copy of 2026-10-26 a solo player
  had no visible hint that both modes can be played as a squad.

### Zombies

- Zombies: when an infected spawn request fails (no usable spawn point), the wave now waits two seconds
  before the next attempt instead of retrying every pacing interval. The slot is still retried. On a build whose map had no usable
  spawn point in the Chop Shop yard centre this took the dropped requests and warnings from 133 in 30 s to
  18 in 36 s.
  [Contract](docs/reviews/CHOP-SHOP-INTEGRATION-20261112.md)

### Kits and gear

- The KITS window's top-right button now reads **DONE** instead of BACK. Kit window buttons no longer flash
  white when they are built (the buttons of the selected kit, the editor's buttons, the kit cards and the Tactical
  buy screen's NO PURCHASE button): each starts on the colour of its state at once, resting or disabled, and keeps
  the fade only for later changes.
- Build your own kits: COPY TO MY KITS on any kit in the KITS window makes an own kit, and the
  editor changes it slot by slot (weapon, ammunition, armour, rig, helmet, headset, backpack) from
  lists of what each slot takes, every item arriving as the game's own default build and a weapon
  loaded with its rounds. Every change is checked (slot rules, conflicts, required parts, supplies
  fitting) and saved at once. An own kit costs the handbook sum of its items; it is handed out in
  every mode when it costs no more than the dearest stock kit, and solo Tactical sells it at its
  price either way. Own kits come exactly as built (no attachment draw, no extra grenades) and are
  kept in `BepInEx/config/com.maschine.ArenaMode.custom-kits.json`, the same file in a normal and an
  Arena session. The config page's "Reload from disk" no longer leaves every stock kit at price 0.
  [Contract](docs/reviews/CUSTOM-KITS-20261110.md)
- Pick your kit: **KITS** on the Arena map screen opens the catalogue as cards, cheapest first, with
  the game's own picture of each weapon, the armour and helmet class, the value and the full contents
  of the card the pointer rests on (crossing other cards on the way to COPY TO MY KITS keeps the
  kit). Pick one kit for every life or keep the random draw, and mark favourites. A picked kit
  keeps its per-raid attachment draw. The choice is the F12 pair `Kits/RandomKit` and
  `Kits/SelectedKit` as before; a raid now keeps the choice it started with (an F12 edit made in a
  raid counts from the next one). New F12 key `Kits/FavoriteKits`.
  Solo Tactical's buy phase shows the same cards with prices, the purse and the countdown: a kit you
  cannot afford stays visible, NO PURCHASE takes a purchase back, READY starts the round, CLOSE lets
  you walk. The plain buy window remains as the fallback, and during a buy phase the panel hotkey
  reopens the buy screen instead of also opening the scoreboard.
  [Contract](docs/reviews/KIT-PICKER-20261110.md),
  [native runs](docs/reports/2026-11/GPU-KIT-PICKER-20261110.md)
- Bring your own gear in Deathmatch, Team DM and Domination: the EQUIPMENT row of the map screen
  offers "Arena kits" or "Own gear" there as it did for Zombies and PitFireTeam Tactical, one saved
  preference per mode (new F12 keys `Deathmatch/OwnGear`, `Team Deathmatch/OwnGear`,
  `Domination/OwnGear`, all off by default). With own gear your real, protected equipment replaces
  the kit: it is restored with full ammunition on every respawn and at Deathmatch's round break, the
  secure container stays as it is, nothing is lost or gained, and items picked up in a life are not
  kept across a restore. Gun Game keeps its ladder (the ladder is the loadout) and solo Tactical its
  buy economy (the gear is earned in the match).
  [Contract](docs/reviews/OWN-GEAR-ALL-MODES-20261109.md). Run natively on GPU-2 on 2026-11-09: Deathmatch
  (raid start, death respawn, round break) and Team DM (three respawns) each restored the entry loadout
  with full ammunition ([report](docs/reports/2026-11/GPU-OWN-GEAR-20261109.md)). The corpse cleanup leaves
  the retained slots and the pockets on the player's own corpse since that run: a round-start clear had
  stripped the bayonet before a held Tactical respawn read it, which the restore rightly refused.
- Spare magazines that hold more than one stack of their round are handed out full: the PKM/PKP
  and M60 boxes came with 40 of 100 rounds, the RPD box with 60 of 100, and 50-round and 75-round
  drums short the same way, in full kits and in Gun Game weapon swaps alike. Loose reserve rounds
  never form a stack larger than the round allows (only the MSGL's 40 mm grenades were affected).

### Rewards and sessions

- Leaving an Arena match whose reward capture holds no combat round (solo Tactical's first buy
  phase, or a match whose first round ended before it went live) no longer logs a reward
  Warning on both sides (`reward-capture-identity` in the game, `reward-final-report-missing` on
  the server) or shows "No reward for the last match." in the menu: the server now accepts such a
  final report without a round as an ordinary no-pay end. Nothing was paid before and nothing is
  paid now; the profile restoration and its proof are unchanged.
- Fixed profile rewards stopping for good after one Arena raid whose end the server could not
  confirm before it stopped (`return-profile-save-not-confirmed`): at every later normal start the
  reward pass for that profile stopped at `reward-checkpoint-profile-mismatch` (a Debug line), so
  queued rewards were never paid and new ones only queued up. The server now closes such a
  restoration without payment, as it already did for other unproven ones, and the profile's other
  rewards pay again at the next normal start. [Report](docs/reports/2026-11/REWARD-UNPROVABLE-CHECKPOINT-20261110.md)
- Fixed a multi-round match paying nothing ("no contest or incomplete combat evidence") when
  EFT credited a kill to a body of an earlier round: a tripwire or grenade of a life that
  ended before the round. On Labyrinth in Deathmatch this was close to certain in every match
  with more than one round, because the map re-arms its tripwires for every Shadow of
  Tagilla life and credits a trap to its planter; a bot's grenade that goes off after a round
  change did the same on any map. Such a kill is now captured as a death without a killer: it
  pays nobody, the match stays valid, and the game's own scoring of it is unchanged.
  Single-round matches were never affected. Reported with
  the analysis and a tested fix in
  [maschine34675/ArenaMode#2](https://github.com/maschine34675/ArenaMode/issues/2). Run natively
  on GPU-2 on 2026-11-09: a three-round Labyrinth Deathmatch met the case in round 2 and completed.
- A wiped profile, a restored pre-enrollment backup or a moved installation whose Tarkova Cola reward history is complete is now archived and enrolled again at the next normal server start, like any other such profile; the reward choice is kept (this needs a runtime-managed enrollment with a saved reward choice, as the automatic archive always did; otherwise the Warning now says so). Before, any Cola history kept rewards off for good with a Warning at every start, and only the documented manual rename helped. An unfinished or unreadable Cola reward history still keeps the quarantine, and an unfinished Cola reward still stops startup with the real cause.
- The private Arena home menu hides the orange beta notice. During a confirmed
  Arena raid the HUD hides the lower-left version line, including when playing
  Arena directly from a normal SPT process.
- The private Arena session shows a sunlit indoor training course during
  EFT startup and profile loading. In the home
  menu the foreground moves subtly with the mouse. [Details](docs/reviews/SESSION-MENU-ART-20261109.md)
- The direct-start launcher's compact header shows the ArenaMode emblem.

### Compatibility

- **Shared Core 1.0.24** (identical to Redeploy 1.1.3; Core 1.0.21 to 1.0.23 were never released on
  their own, so this is the first release that carries them) adds optional body handovers for
  Climbable Ladders 1.0.4, P.L.A.T.E. 1.6.0, Loot In Vicinity 3.0.6 and Skills Extended 3.1.4
  (1.0.21), Amand's Sense Updated 3.1.0 (1.0.22), Dynamic External Resolution Patch 1.1.2 and
  Player Encumbrance Bar 1.3.0 (1.0.23), and ORBIT 3.1.1, Questing Bots 1.2.0 and ISB SOF Notifier
  2.0.4 (1.0.24). Redeploy's compatibility records say what ran where. The Climbable Ladders,
  P.L.A.T.E., Loot In Vicinity and Skills Extended handovers were validated offline only, with
  in-game verification of those combinations pending. Amand's Sense ran in the game in a Factory
  Arena Deathmatch (Arena respawn only; standalone Redeploy and own-Scav continuation were not
  exercised there). The Dynamic External Resolution Patch and Player Encumbrance Bar passed scoped
  checks in the game (see the four-mod entry below). ORBIT, Questing Bots and ISB SOF Notifier ran
  in the game in standalone Redeploy only, through a PMC respawn and an own-Scav continuation with
  ArenaMode disabled; these are standalone body fixes, ArenaMode's existing mod exclusions remain
  unchanged and the Arena combinations were not tested. `RespawnApi` is unchanged (version 1). A
  client built from this source refuses Core 1.0.23 or older.
- Admit Bot Callsigns Reloaded 2.0.6, Player Encumbrance Bar 1.3.0,
  Auto Shoulder Swap 1.1.1 and Dynamic External Resolution Patch 1.1.2.
  Arena guards Shoulder Swap's unsafe non-firearm callbacks and displays
  Arena's effective carry limits in Encumbrance Bar. The shared Core (from 1.0.23 on; 1.0.24
  is bundled) corrects the encumbrance and resolution mods' body references after respawn.
  Scoped Factory checks passed through actual Arena respawn and standalone
  Redeploy's PMC-to-own-Scav continuation. No third-party binaries are bundled.
  [Scope](docs/reviews/FOUR-MOD-COMPAT-20261113.md),
  [native checks](docs/reports/2026-11/GPU-FOUR-MOD-COMPAT-20261113.md)
- Allow Caliber Under Ammo Name 1.2.0, Compatibility Highlighter 1.3.2 and both
  halves of Trader Modding and Improved Weapon Building 2.1.2 in Arena sessions.
  [Compatibility checks](docs/reports/2026-11/GPU-INVENTORY-UI-MODS-20261110.md)
- Amand's Graphics now starts on every Arena map, not only on Labyrinth. Arena uses the running map's lighting settings
  whenever Graphics cannot find its own, and leaves a lookup that works alone. Before, the ported ArenaMapPort maps had the
  same startup failure as Labyrinth had, so the starting kit and every respawn were refused with Graphics installed. Covered
  by code and offline checks; the ported maps have not been run in the game with Graphics yet. Graphics treats them like the
  hideout, which can change the ambient colours (known open point).
- Add Amand's Graphics 1.8.0 to the Arena whitelist. Its Labyrinth lighting
  initializes before the starting kit is handed out, and its ON/OFF setting
  survives respawns. [Native test](docs/reports/2026-11/GPU-AMANDS-20261108.md)
- The whitelist records ArenaMapPort 0.6.0, Redeploy 1.1.3 and PitFireTeam 1.1.1; a
  differing recognized version stays advisory, user policy is preserved.

## [0.5.0] - 2026-11-07

Iceberg and the crowd reactions need **ArenaMapPort 0.5.0** (published 2026-11-07); with
0.4.0 the map is not offered and only the crowd murmur follows the match. The package
bundles shared **Core 1.0.20**, identical to the Core in Redeploy 1.1.2.

### Maps

- Added optional **Iceberg** support through ArenaMapPort in Gun Game, Deathmatch,
  Team DM and solo and PitFireTeam Zombies, with the gold map label, lighting and pickup
  placement and eight participants by default. Tactical (solo and PitFireTeam) is not
  offered on Iceberg: its centre leaves too few distant bot spawn points for five
  opponents. Existing custom map allowlists are preserved; the exact previous default
  list gains Iceberg once. [Details](docs/reviews/ICEBERG-INTEGRATION-20261031.md)
- Team DM on Iceberg uses the original USEC west / BEAR east pockets for 2v2–10v10;
  combat waits for the spawn gates to open, and the gates stay open for respawns.
  [Details](docs/reviews/ICEBERG-INTEGRATION-20261031.md#team-boxes-commit-b)
- Domination on Iceberg with three original points (A/B/C) in the same pockets.
  [Details](docs/reviews/ICEBERG-INTEGRATION-20261031.md#domination-commit-c)
- Documentation for the Iceberg integration, its migration and its native-test
  boundary. [Details](docs/reviews/ICEBERG-INTEGRATION-20261031.md#not-claimed)

### Domination

- Added live Domination objectives on optional **DynamicMaps 1.2.1 or newer**: the current
  round's points appear on the map and the minimap as diamonds with their letter (A/B/C on
  Factory and Iceberg, A/B on Air Pit and Bowl, the original X on Equator and Bay5), light
  grey while neutral, blue for USEC, red for BEAR, yellow while contested, placed from the
  round's verified floors (Factory's random layout included) and only while a Domination
  match is live; they leave at the score or time limit, on a map change and at every stop.
  The diamonds and labels are fifty percent larger than first drawn, after the first GPU run
  found the native dot unreadable. Without DynamicMaps nothing happens, an incompatible
  version disables only this overlay, and no match rule, profile or DynamicMaps setting
  changes. Run natively on Factory (GPU-1) and Iceberg (GPU-2) on 2026-11-01.
  [Details](docs/reviews/DOMINATION-MAP-MARKERS-20261101.md)
- Domination leaves WIP: the mode row reads DOMINATION, and the default score limit is
  300 points instead of 200 (an existing F12 value is kept; the row's choices are
  unchanged). The default time limit stays ten minutes.

### Crowd

- Added an optional link to the spectator crowd of ArenaMapPort maps (F12 Audio,
  **Crowd Reactions (ArenaMapPort Maps)**, default on, frozen when the raid is armed; not in
  Zombies). The crowd murmur gets louder in the final round, at match point and in the last
  minute or the last five kills; this works with ArenaMapPort 0.4.0. With **ArenaMapPort
  0.5.0** the crowd also cheers your kills, awards and leads, jeers your deaths, groans at a
  lost lead and calls round starts and results, and every reaction makes the whole crowd roar
  or boo from all stands; a later ArenaMapPort can also let it complain when a match goes a
  minute without a kill. Because of that roar, a kill and a death in the same moment (within
  a second) give one reaction, the stronger. No game rules, scores or profiles change. Run in
  the game on 2026-11-02 and 2026-11-07 and heard by the author.
  [Details](docs/reviews/CROWD-REACTIONS-20261102.md)

### Rewards and sessions

- Fixed profile rewards being switched off at every server start, without naming a
  cause, when another server mod's startup step also used `OnLoadOrder.Watermark + 1`
  (BetterFlea 2.4.1 and 2.5.0 do, for a step that only snapshots the item table).
  Since 0.3.0 Arena's reward step refused the whole start for any other step in that
  priority range, before or after it; no profile was enrolled, nothing was recorded or
  paid, the normal session said "temporarily unavailable" and the Arena session's card
  said "Activation pending — return to the normal session, then re-enter Arena"
  forever. The reward step now runs at the earliest slot (`Watermark`, 0) and refuses
  only a step that really runs before it in SPT's order, the Warning names each such
  step with its type, assembly and priority, every refusal that recurs while the
  installation stays as it is says "Rewards are off: …" in both sessions, and the
  Arena session's card shows the reason instead of the round trip. Reported in
  [maschine34675/ArenaMode#1](https://github.com/maschine34675/ArenaMode/issues/1).
  [Details](docs/reviews/REWARD-STARTUP-ORDER-20261105.md)
- Failed session switches now report whether disk readback differs from RAM,
  RAM changed during readback, or both, plus a profile alias, up to three safe
  section labels and the final resume permission. One warning per failed attempt;
  no profile contents or extra success logging. Save protection is unchanged.

### Compatibility

- Fixed the Arena map screen stuttering: it dropped to about 48 FPS with one long frame
  every 0.2 s, because each refresh checked optional-mod compatibility four times and
  every check of a mod that is not installed rescanned all patched game methods. The
  screen now checks once per refresh, the adapters of absent mods no longer rescan, and
  clicks, the claim and the raid start still check fresh. Measured on the GPU test host
  on 2026-10-31: the screen went from 48 to about 60 FPS. The adapter fix lives in the
  shared Core (1.0.19, shipped here inside **Core 1.0.20**); this ArenaMode refuses an
  older Core. [Details](docs/reviews/MAP-MENU-ADMISSION-20261031.md)
- **Shared Core 1.0.20** (identical to Redeploy 1.1.2): Raid Review 1.10.0 records every
  physical life separately, HollywoodFX 3.0.0 refreshes its caches after a replacement and
  Hands Are Not Busy 1.7.1 keeps its hands reset off retired bodies; the handovers apply to
  Arena respawns as well as to Redeploy's. All three were validated offline only, not in the
  game. A client built from this source refuses Core 1.0.19 or older.
- **PitFireTeam 1.1.1** is a reviewed baseline (no advisory warning; 1.0.0, 0.10.3 and 0.10.0
  stay reviewed). Every member Arena reflects on is unchanged, but 1.1.1 fetches the saved
  follower settings asynchronously before it creates the companions, which broke Arena's
  follower respawn of rounds 2 and later in Tactical and Zombies; Arena now serves that
  preflight from the first round's result. The kill-report guard also covers 1.1.1's new
  SendKillReport overload, and the protected-stop fallback mirrors its two new resets. A
  companion wounded in a normal raid is refused by 1.1.1 at the Arena start; heal it in
  PitFireTeam's menu first. Builds below 1.1.0 are bound exactly as before. See
  [the review](docs/reviews/PITFIRETEAM-111-20261107.md).
- The whitelist records ArenaMapPort 0.5.0, Redeploy 1.1.2 and PitFireTeam 1.1.1; a
  differing recognized version stays advisory, user policy is preserved.

## [0.4.1] - 2026-10-29

Hotfix for [v0.4.0](https://github.com/maschine34675/ArenaMode/releases/tag/v0.4.0).

### Profile rewards and server startup

- A wiped or hand-edited profile, a backup restored from before rewards were
  enrolled, or a moved or copied installation no longer breaks Arena entry.
  In 0.4.0, START ARENA SESSION closed EFT and left the normal SPT server paused
  when the profile's reward data no longer matched its reward folder. Entry now
  checks reward authority before the normal server pauses. Such a session runs
  without rewards, and a Warning names the profile and the remedy.
- At the next normal start, the old reward folder of such a profile is renamed
  to `<profileId>.archived-<UTC yyyyMMddTHHmmssZ>-<8 hex>` (never deleted) and the profile is enrolled
  again, provided nothing in its records is unsettled. The reward choice is kept;
  an opt-out stays off. For a moved install the old ledger block is saved in the
  archive and then removed from the profile; payments already made stay in its
  mail. Records that are not settled keep the profile quarantined, reported as a
  Warning and in the menu.
- A wiped profile, a deleted profile file or a moved or copied installation whose
  Tarkova Cola reward history is complete no longer stops SPT at startup on every
  machine that shares the profile. In 0.4.0 the server died with "needs
  companion-file recovery" because the wiped profile no longer held the ledger it
  had to compare against (a moved installation, because the reward folder is
  bound to the old installation root). Startup now continues, the profile stays
  withheld from rewards and no reward or Tarkova Cola file is changed. For a
  wiped profile or a moved installation one Warning says why; a deleted profile
  file is logged at Debug level only. A Cola plan that was prepared but never paid
  and a stray temporary file in the plan folder do not stop startup. If a Cola
  reward was still being completed, or a file cannot be read, startup still
  stops, now with the real cause and the remedy that fits: a profile backup taken
  after that reward for a reward still being completed, the original
  installation for a moved one, a copy of the reward records for damaged ones.
- SPT no longer refuses to start when the SPT folder or a parent folder is a
  junction, symbolic link or mount point, or when the reward folder cannot be
  used. ArenaMode then skips rewards for that start, writes no reward data and
  logs one Warning. A held lock, a running private session or an unresolved
  Arena session record still stops SPT.
- A file error that can clear on its own (another program holding the profile,
  access denied) while the entry reads the reward data declines the entry before
  the normal server pauses; the helper reopens the normal game, and the next
  attempt can succeed. A missing profile file starts the session without rewards.
- If the entry proof cannot be written after the normal server paused, the
  server saves, shuts down and tells the helper, which asks you to start SPT
  again, instead of waiting on a server that stays paused.
- Returning from a session no longer stops normal startup over a damaged or
  oversized `enrollment.json`.
- The menu says "Rewards are off" with a pointer to the server log for a reward
  folder that cannot be used. With rewards switched off, you see the ordinary
  "rewards are off" text while old records stay unsettled.

### Sessions with several SPT installations

- A finished Arena session of one SPT installation no longer blocks Arena
  sessions of another installation of the same Windows user with a false
  "still running" message. Only a server actually running from the other
  installation's session, or a session there that is not closed, blocks; an
  unclosed session is refused before the normal server is touched, with a
  message naming the other installation.
- When an enter fails before the private session opens, the normal game reopens
  and the helper says why Arena did not start.
- Limit: if the other installation was deleted while its session was still open,
  the message names that installation's private session folder, which you delete
  by hand. Arena results that were never returned from it are lost with it.

### Compatibility

- Bundle shared Redeploy.Core **1.0.18**, identical to Redeploy **1.1.1**'s
  Core. It hands Recoil Rework Legacy and Fontaine FOV Fix over to Redeploy's
  Continue as Scav body like an ordinary respawn; Arena respawns behave as with
  1.0.17.
- The whitelist records Redeploy **1.1.1**; Redeploy 1.1.0 still loads with a
  version advisory.

### Documentation

- README, INSTALL.txt and the release notes state that profile rewards are on by
  default and that the server adds a small data block to each profile file at
  the next normal start; switch rewards off in the Arena map menu.
- Statements that need ArenaMapPort 0.4.0 say that it is not yet published. The
  Domination tooltip names its BigBrain requirement.

## [0.4.0] - 2026-10-29

### Domination and teams

- Add Domination (WIP), with continuous USEC/BEAR respawns, bot capture/defence
  assignments and configurable point/time limits. BigBrain is required.
- Factory day/night chooses three separated control points each match. Equator
  and Bay5 use one original point each; Air Pit and Bowl use two. Bot approaches
  must be capture-valid and reachable. Domination does not award profile rewards.
- Integrate objective status into the main score panel, improve ownership rings
  and keep pickups clear of objectives. ArenaMapPort monitors display scores
  (ArenaMapPort 0.4.0 or newer, not yet published; 0.3.0 works without monitors).
- Choose USEC or BEAR for Team DM/Domination; team colors and killfeed follow
  the selected side through death/respawn without changing the saved PMC faction.
- Add optional native PMC action voicelines and rotating TDM faction voices.
  Disable accidental native extractions during Arena matches.

### Sessions and profile handling

- Start directly from Session.exe, select/remember a profile or create a desktop
  shortcut, without opening normal EFT first.
- Harden restart acknowledgement, process isolation and return to normal SPT
  after safely refused entry. Failed shutdown stages remain visible in logs.
- Fix round-end stalls from concurrent hideout updates during restoration;
  verify the complete saved profile before releasing the protected end.
- Automatically discard uncertain old rewards and recover normal startup after
  stopped sessions lose disposable data, preserving normal-profile progress.
- Remove the false missing-snapshot warning when rewards are switched off.

### Menus and logging

- Shorten mode/mutator copy, keep one session-return control and put details in
  tooltips. Preserve a short character description and stable mode-text alignment.
- Default new installations to Team DM. Show Day/Night for Factory and Equator;
  keep the session indicator and HUD within their Arena contexts.
- Avoid repeated map-row compatibility scans that stalled the map menu.
- Move routine helper link cleanup to opt-in debug output; preserve lifecycle,
  retry and failure messages.

### Compatibility

- Bundle shared Redeploy.Core **1.0.17**, identical to Redeploy **1.1.0**'s Core.
  Includes ImpactCue/Enemy Markers, Quick Cancel and PiP body/camera fixes.
- Compose Use Items Anywhere access/reload settings and Fast Grenade Throw
  priority/input locks. Review HUD Breakout without adding an unnecessary adapter.
- Add the reviewed mods to the default whitelist; record ArenaMapPort **0.4.0**
  and Redeploy **1.1.0**. Recognized version differences remain advisory in both
  direct Arena play and new private sessions, including UIFixes.
- Keep identity, deny/dependency and protection/API checks. Amand's Graphics
  remains unlisted because its separate Labyrinth setup problem is unresolved.

See [release notes](docs/RELEASE-0.4.0.md), [dependencies](docs/DEPENDENCIES.md)
and the [native test report](docs/reports/2026-10/RELEASE-SWEEP-20261029.md) for scope and limits.

## [0.3.0] - 2026-10-25

### Profile rewards and private sessions

- Add optional normal-profile rewards, enabled by default for eligible profiles;
  existing OFF choices stay OFF. The Arena map screen shows the switch, rates and
  payment status. Eligible kills award 1,000 RUB + 100 PMC XP; DM/TDM/Tactical round
  wins award 10,000 RUB + 1,000 XP, capped at 200,000 RUB + 20,000 XP per match.
  Gun Game/Zombies currently award kills only; no-contest results do not pay.
- Validate results after saved profile restoration. Returning from a private
  session starts normal SPT and settles rewards before opening EFT: RUB arrives
  as mail and XP is already credited. Direct Arena play pays at the next normal
  server start. Permanent payment records prevent duplicate rewards.

- Stop the supported local normal server when entering a private Arena session,
  after native save/read-back and before copying the profile. Rewards can still
  be switched inside Arena. Returning starts normal SPT and recovers the final
  choice and signed results before loading profiles. Concurrent normal starts
  cannot open the same profiles while the private session owns them.
- Protect Tarkova Cola's separate progress during Arena. With both parts of
  Tarkova Cola 2.2.1+ installed and rewards enabled, eligible Zombie results can
  transfer research/augment/synergy progress and newly earned achievement rewards.
  No bottle/grenade refunds or equipped-perk settings are transferred; other
  modes keep temporary perks without permanent Cola progress.

### Compatibility and setup

- Bundle and require shared Redeploy.Core **1.0.13** in this release. Its new
  body-replacement fixes cover Fontaine FOV Fix, Manimal Ammo Loading Animations
  and Magazine Check Interrupt; the full standalone Redeploy mod is not required.
- Preserve Accurate Circular Radar and Simple Crosshair through player/camera
  replacement using shared Core adapters. Review versions 1.3.4 and 1.4.0,
  together with Better BepInEx 1.0.0, for the default whitelist. The new F12 menu
  still requires the stock ConfigurationManager.
- Add tested Fontaine FOV Fix 4.1.0, Manimal 2.0.0, Increase Look Direction 1.3.0
  and Magazine Check Interrupt 1.1.1 to the default list. Auto Shoulder Swap 1.1.1
  remains unlisted after a native knife/lean error; ordinary raids are unchanged.
- Document seven further mod reviews without adding them to the whitelist:
  Use Items Anywhere, ImpactCue, Enemy Markers, Amand's Graphics, HUD Breakout,
  Manimal's Quick Cancel and Picture in Picture Disabler. Use Items Anywhere's
  competing magazine-query patches already conflict during normal plugin loading;
  a later Arena admission check does not resolve that overlap.
- Adapt PitFireTeam's profile-protection contracts to 1.0.0, including both
  companion databases and the new recruitment, karma, insurance and cargo paths.
  Older supported versions keep their existing guards. Record 1.0.0 as reviewed
  in the shipped policy and adapter after the bounded native checks, removing
  its stale version warning and exclusion from version-filtered sessions.
- Offer an Arena session when an installed mod differs from its reviewed version.
  This option omits that mod on both sides, together with its hard dependents,
  for this session only. Direct Arena entry still treats version differences as
  advisory; the normal installation and user policy are not changed.
- Show a shared client/server version note once, even when the two components
  use different display names. Preserve genuinely different version warnings.
- Show the server's actual Arena-start refusal reason and remove the duplicate
  message caused by EFT also displaying inner exceptions.

### Gameplay and loading

- Disable native transit points in confirmed Arena raids. Ordinary raids and
  normal extracts retain their behavior.
- Preload the first three selected and validated Gun Game weapons during loading.
- Halve loose-ammunition reserves in Arena kits and weapon-only swaps, rounding
  the total. Loaded rounds and spare detachable magazines remain unchanged.

[Release notes and verification limits](docs/RELEASE-0.3.0.md).

## [0.2.1] - 2026-10-25

### Fixes

- **Arena session with content mods left out.** When the session left out a mod that adds
  items, clothing or traders and the profile held such records, SPT's shipped settings
  (`removeModItemsFromProfile` and `removeInvalidTradersFromProfile` off) marked the private
  profile copy invalid: the session's game failed to load and closed itself after about a
  minute, without a reason on screen. The private server's copy of `core.json` now switches
  SPT's own clean-up on, so those records are deleted from the disposable copy only (a modded
  weapon you carry is missing in the session and back afterwards). Your `core.json` and your
  real profile are not changed.

[Release notes and verification limits](docs/RELEASE-0.2.1.md).

## [0.2.0] - 2026-10-24

### Arena sessions and mod policy

- Added **START ARENA SESSION** to restart into an isolated Arena session when
  the normal session contains mods that are not allowed for Arena. The session
  uses a filtered client, a private SPT server and a disposable copy of the
  selected profile. Returning to the normal session restores the regular setup.
  Installations containing only allowed mods can still enter Arena directly.
- Added a shared whitelist for client plugins, server mods and preloader patchers,
  with user allow/deny overrides and an optional blacklist mode. Unknown mods are
  excluded by default; explicitly denied dependencies also exclude their dependents.
- Moved the exclusions for **ORBIT, Questing Bots, Adaptive Bot Culling,
  ISB Special Forces and ISB Aishi** into the default policy. They remain excluded
  by default, without preventing normal PMC/Scav play.
- Refresh the policy after file edits and check it again when starting a session.
  Refusal messages name each mod only once. A missing or unusable default policy,
  mismatched client/server policy, or excluded plugins/patchers already loaded
  prevent Arena entry. Invalid user overrides fall back to the default policy
  with a warning.
- Require the session helper to acknowledge a switch before closing the game;
  a missing or failed helper leaves the current game running. Confine the private
  server's profile backups and logs to its own tree, prevent competing helper
  instances, and stop that server when its Arena game exits or crashes.

### Maps

- Added optional **Bowl** support through ArenaMapPort in all five modes, including
  PitFireTeam Tactical and Zombies, with a map preview, lighting and pickup placement.
- Bowl defaults to **eight participants** in Deathmatch, Gun Game and Team DM.
  Independent Team DM uses its original east/west team boxes for **2v2–10v10**.
  Combat waits for the spawn gates to open and all exit routes to pass safety
  checks; gates stay open for respawns. Other modes retain generic map spawns.
  Existing custom map allowlists are preserved.
- Team DM now consumes ArenaMapPort's gate-completion signal on all four ported
  maps. Bowl no longer waits the old fixed 13.5 seconds when its faster animation
  has finished; complete exit paths and safe spawn positions remain mandatory.
  Older MapPort builds keep the previous fallback timing.

### Compatibility changes

- Moved general body-replacement fixes for **Recoil Rework Legacy, Continuous Load
  Ammo and Continuous Healing** into **Redeploy.Core** (1.0.9), sharing them with
  standalone Redeploy. Arena bundles and requires at least **Core 1.0.10**, the
  library of Redeploy 1.0.1, and no longer installs duplicate hooks for those mods.
- Added Recoil Rework Legacy 2.0.0 and Continuous Load Ammo 1.2.0 to the default
  whitelist after native body-replacement checks. Continuous Healing was already
  listed. These checks do not cover every configuration or asynchronous operation;
  Recoil's server component was not part of those tests.
- Removed Arena-owned adapters for **MoreBotsAPI, AI Limit, Looting Bots,
  Remove The Dead, Smoothie, Late To The Party, Classic Movement, StatTrack,
  Deminvincibility, Skills Extended, Pause Continued, and EFT Effects Manager /
  Broken Limbs Don't Heal**. Session filtering replaces those workarounds;
  admitting one of these mods does **not** restore its former adapter behavior.

### Development

- Consolidated verification into one entry point, repaired outdated harnesses,
  and retired obsolete checks and one-off probes. Fixed test builds accidentally
  deploying files and added detection of unintended installation changes during
  verification.

Details: [Arena sessions](docs/ARENA-SESSION-20261021.md),
[Bowl team boxes](docs/reviews/BOWL-TEAM-BOXES-20261023.md),
[shared body-replacement fixes](docs/reviews/SHARED-BODY-COMPAT-20261023.md).

[Release notes and verification limits](docs/RELEASE-0.2.0.md).

## [0.1.3] - 2026-10-20

### Compatibility

- Added **Recoil Rework Legacy** component/cache handoff across respawns, preventing
  its old singleton from destroying the replacement player.
- Isolated **Skills Extended** Signals reward receipts and initial-player medical
  and weapon-mastery XP callbacks from protected Arena matches.
- Prevented new **Pause Continued** pause activations in Arena and displayed an
  explanation, without changing normal raids or saved settings.
- Transferred **EFT Effects Manager / Broken Limbs Don't Heal** effect ownership
  across replacement bodies while preserving separately owned temporary skill effects.
- Blocked Arena with **ISB Special Forces** or **ISB Aishi** client/server components
  because their separate progression stores were not protected. Normal PMC/Scav
  raids remained available.

### Documentation

- Expanded the mod compatibility review and translated the dependency overview
  into English.

[Release notes and verification limits](docs/RELEASE-0.1.3.md).

## [0.1.2] - 2026-10-20

### Interface and fixes

- Added a visible character-selection notice explaining why Arena is unavailable,
  including missing/outdated Redeploy.Core, incompatible mods and failed admission
  checks. Kept it above the native character description.
- Fixed protected early exits during the initial raid introduction, including
  exits before the first Zombie wave.

### Compatibility

- Blocked Arena entry with **Adaptive Bot Culling** while leaving normal raids available.
- **Continuous Healing:** guarded callbacks from retired player bodies and preserved
  healing on the current body.
- **Late To The Party:** protected uncollected Arena weapon-pickup sources from
  simulated looting; ordinary loot and collected weapons retained normal behavior.
- **Classic Movement:** preserved Arena movement-state ownership. Nostalgia Mode
  remained unsupported.
- **StatTrack:** excluded protected Arena activity from persistent statistics.
- **Continuous Load Ammo:** rebound magazine operations after player replacement
  and prevented retired operations from interfering with the new body.
- **SVM 2.2.3+:** preserved protected Arena endings alongside raid-end and
  loot-retention settings.
- **Deminvincibility:** preserved Arena death/respawn despite immortality,
  Second Chance and minimum-health rules, while retaining its other multipliers.

[Release notes and verification limits](docs/RELEASE-0.1.2.md).

## [0.1.1] - 2026-10-19

### Gameplay and fixes

- Allowed slow walking while splinting a leg, using the same Fast Movement
  requirement and **1 m/s** limit as surgical-kit walking.
- Changed the four-kill HUD callout to **Ultra Kill** to match its recording,
  while retaining existing audio filenames for custom announcer packs.
- Fixed pickup labels failing to initialize when their marker started hidden.
- Made failed skill/mastery restoration retryable and kept its original baseline
  protected from subsequent boosts.
- Synchronized the BigBrain companion's version with the client during builds.

### Compatibility

- **MoreBotsAPI:** protected Arena spawn identities, team relationships and persistent
  revenge state from cross-mode interference.
- **AI Limit:** paused its limiting component only in the protected Arena world.
- **Looting Bots:** paused autonomous Arena looting while preserving authenticated
  PitFireTeam commands.
- **Remove The Dead:** paused corpse removal while Arena owned the bodies and
  pickup sources.
- **Smoothie:** protected moving pickup markers and suppressed its optional GC
  pause in Arena while retaining other optimizations.
- Blocked Arena with active **Questing Bots** or loaded **ORBIT**, without blocking
  ordinary PMC/Scav raids. Questing Bots could remain installed when fully disabled
  in its server configuration.

[Release notes and verification limits](docs/RELEASE-0.1.1.md).

## [0.1.0] - 2026-10-19

Baseline for this changelog: the currently published `v0.1.0` tag at
[`9708949`](https://github.com/maschine34675/ArenaMode/commit/9708949).
The release archive was refreshed on 2026-10-19 without changing its version;
earlier same-version archives are not reconstructed here. Features already in
this baseline are documented in its
[feature inventory](https://github.com/maschine34675/ArenaMode/blob/v0.1.0/docs/FEATURES.md).

[0.2.1]: https://github.com/maschine34675/ArenaMode/compare/v0.2.0...v0.2.1
[0.2.0]: https://github.com/maschine34675/ArenaMode/compare/v0.1.3...v0.2.0
[0.1.3]: https://github.com/maschine34675/ArenaMode/compare/v0.1.2...v0.1.3
[0.1.2]: https://github.com/maschine34675/ArenaMode/compare/v0.1.1...v0.1.2
[0.1.1]: https://github.com/maschine34675/ArenaMode/compare/v0.1.0...v0.1.1
[0.1.0]: https://github.com/maschine34675/ArenaMode/releases/tag/v0.1.0
[0.3.0]: https://github.com/maschine34675/ArenaMode/compare/v0.2.1...v0.3.0
