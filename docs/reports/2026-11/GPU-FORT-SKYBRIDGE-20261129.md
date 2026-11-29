# Fort and Skybridge native acceptance - 2026-11-29

Host: SPT-GPU-2 (`192.168.178.109`, `C:\SPT41`), test profile `SPT-GPU-2` (its profile side is USEC; Arena gave the
local player BEAR in every team run), 1920x1080, SPT 4.1.6. Driven from this machine through the UiBridge plugin and
proxy `0.10.1` (`0.10.1+8f58ec77`) and gpu-run of the local UiBridge checkout (`main`; the Fort/Skybridge catalogue
entry was written during the cycle and committed afterwards as UiBridge `c9df9bc`, local, not pushed; the Arena
scenarios pick the tile from the menu, only the two PMC scenarios needed the entry). Branch under test:
`feature/fort-skybridge` (head `2c236aff`, admission commit `f515c3ca`), not merged, not pushed. Contract and offline
checks: [FORT-SKYBRIDGE-INTEGRATION-20261129.md](../../reviews/FORT-SKYBRIDGE-INTEGRATION-20261129.md). Raw evidence
(scenario reports, stills, log exports, the digest `FACTS.md`) is under the ignored
`artifacts/fort-skybridge-20261129/native/<run>/`. All times are local (UTC+1) unless a column says UTC; the evidence
is UTC. Both maps ship only with an unreleased ArenaMapPort build; this report records work on them and is not an
announcement.

EFT was started at 18:50 local with gpu-run `start` (79 s; the lead read 17/17 maschine plugins identical). Every
Arena-session scenario's status step read "build 16/16 identical"; the two PMC control runs (normal session) read
"build 17/17 identical", as the lead's 17/17 reading at EFT start did. The one-plugin difference follows the session
(Arena 16, normal 17); which plugin it is was not checked. The owner's request that
started the branch was to admit the maps now and to run the in-game tests after the work on the maps was done; the
request of this cycle was to create the UiBridge tiles and button names, the maps being finished, and to explain the
gate wait (see "Gate timing").

## Installed for the run

Copied by the lead to `D:\SPT41` and carried by Syncthing; gpu-run `deploy-wait` confirmed both GPU hosts identical
(host 2 after 4.2 s, host 1 after 4.4 s). The ArenaMode builds were compiled with `NoDeploy.targets` and a nonexistent
`SPTUserMods`, with `RedeployCoreBuiltAgainst=1.0.28` (Redeploy checkout `863b3a6`).

| Component | Version | SHA-256 |
|---|---|---|
| ArenaMode client `maschine-ArenaMode.Client.dll` (with its `.pdb`) | `0.7.0+2c236affd7d35520023c71d8979510f57531600a` | `8ad184ca9b9800c74aec0c113b52b6f889427dbe2e8d3ff8c5af5b0ca9c209ce` |
| ArenaMode server `maschine-ArenaMode.Server.dll` | `0.7.0+2c236aff` | `28f463ca49744d278588f2390cd15f79bb9aa4cec5602c3c0e51380071dbcb36` |
| Redeploy.Core, unchanged, the same hash before and after the build | `1.0.28+50c3df04` | `238d202642b9c3ec1a9895a022b3f8f0e1c4123ccb9863f86cc74f3d1f7802e5` |
| ArenaMapPort client, unchanged (branch `feature/v1.0.0`, unreleased; the published 0.7.0 carries the same version string and has neither map) | `0.7.0+872db46aad66177544749a2890fde6fbd767c397` | `1d67634d642858c10dde829640a4ff0348d55bebeb6a0c8a628a36fdba41fe6b` |
| ArenaMapPort server, unchanged, the same build | `0.7.0+872db46aad66177544749a2890fde6fbd767c397` | `560aca3065c7b30c06f9ad7c44c331656b0a1e8b34591aa2a05c2c2b6e2ac0f8` |

The ArenaMode installed before was the 0.7.0 release (`0.7.0+259d6dfb`). The Arena Gate, the Session helper,
BigBrainCompat and the shipped whitelist were not replaced (unchanged since 0.7.0 apart from the whitelist's
`_comment`, which stays the 0.7.0 file in the installation). The state before the build (binaries, ArenaMode and
ArenaMapPort configuration, profiles, `SHA256SUMS.txt`) is kept in
`D:\SPT41-Backups\arena-fort-skybridge\20261129-184632\`.

## MapPort data re-check, before the run

The installed `base.json` files of `arena_prison` and `arena_railwaystation` are byte-identical to MapPort's
repository copies, which last changed in MapPort `af41b7b` (2026-11-28). MapPort's sidecars `tools/maps/prison*.json`
last changed in `d451188` (2026-11-28) and `railwaystation*.json` too, except `tools/maps/railwaystation.json`, which
gained one area-light line in `872db46` (2026-11-29 15:15, native area lights); nothing ArenaMode pins is in it. No
pinned value had to change, so the contract's numbers stand as they were.

## The Arena session

The normal session showed "MOD CONFLICT · Restart with filtered mods" on the ARENA toggle (the host carries mods
outside the whitelist), as on earlier cycles. The Arena runs therefore ran in the Arena session (START ARENA ·
RESTART, 62.4 s to the main menu) and the two PMC control runs in the normal session (RETURN TO SPT · RESTART, 71.7 s).
The first Fort Team DM attempt failed at the ARENA toggle before that; no raid started and its folder was replaced by
the successful run (`fort-tdm-4v4`). The raw PMC logs show the whitelist's reason in the normal session ("Arena side
button disabled: Arena runs only with whitelisted mods. Not on the whitelist: maschine-HiredOpsMapPort,
SamSWAT.TimeWeatherChanger.").

## Migration read-back (first start of the new build)

`com.maschine.ArenaMode.cfg` against the backup: `OptionalMapsRevision` went 7 to 8 and `General/Maps` gained
`arena_prison,arena_railwaystation`, the list before being the exact Block default of revision 7 (the native proof
of the migration), and four new participant keys appeared, `arena_prison_solo`, `arena_prison_team`,
`arena_railwaystation_solo` and `arena_railwaystation_team`, at their default 8. The server `config.json` was not read
back in this cycle.

## Runs

Thirteen scenarios ran (all steps ok, no step failed): seven on Fort, six on Skybridge. Skybridge has no separate Team DM
4v4 run: its Domination 4v4 start goes through the same team-box start and stands in for it. The drive scale of the two
10v10 runs was raised by the lead (see "Gate timing"). Times in the first column are the scenario start, UTC.

| Run | Start (UTC) | Folder | Steps |
|---|---|---|---|
| Fort Team DM 4v4 | 17:52:14 | `fort-tdm-4v4` | 22 |
| Fort Team DM 10v10, drive scale 1.0 | 17:55:02 | `fort-tdm-10v10-scale1` | 22 |
| Skybridge Team DM 10v10, drive scale 1.0 | 17:57:32 | `skybridge-tdm-10v10-scale1` | 22 |
| Fort Domination 4v4 | 18:00:01 | `fort-dom` | 15 |
| Skybridge Domination 4v4 | 18:02:58 | `skybridge-dom` | 15 |
| Fort Deathmatch, 8 participants | 18:06:16 | `fort-dm` | 14 |
| Skybridge Deathmatch, 8 participants | 18:08:23 | `skybridge-dm` | 14 |
| Fort Zombies solo | 18:10:34 | `fort-zombie` | 15 |
| Skybridge Zombies solo | 18:13:11 | `skybridge-zombie` | 15 |
| Fort Tactical solo | 18:15:48 | `fort-tactical-solo` | 20 |
| Skybridge Tactical solo | 18:19:30 | `skybridge-tactical-solo` | 20 |
| Fort PMC control | 18:24:39 | `fort-pmc` | 12 |
| Skybridge PMC control | 18:26:25 | `skybridge-pmc` | 12 |

## Results, Fort (`arena_prison`)

| Run | Result | Key lines |
|---|---|---|
| Team DM 4v4 (`fort-tdm-4v4`, 22 steps) | **passed** | `Fort Team DM: restored 20 box markers (USEC north / BEAR south).`; MapPort `hold requested (ArenaMode team-box TDM assembling): 2 gate part(s) registered, 0 re-closed, 2 parked part(s) back in the closed pose, navmesh not installed yet`, `navmesh installed: 2 carver(s) over 2 movement collider(s) of 2 gate part(s) (2 carver(s) in place, 0 held-gate part(s))`, `navmesh probe: every probed gate sealed (2 probed)`; `Fort team-box capacity: USEC 10/10 safe connected places, 4 required.` and `BEAR 10/10 safe connected places, 4 required.`; `Fort Team DM formation ready: 4v4, USEC north / BEAR south.`; `Team Deathmatch: 4v4, local BEAR, 3 friendly / 4 opposing bot slots; no PFT followers.`; MapPort `released (ArenaMode Fort TDM countdown finished): 0 leaf(s) slid 1.38 m in 1.0 s, 0 gate part(s) switched off, 2 carver(s) removed, drove 2 part(s) to the open pose in 1.1 s (scale 0.50), 0 park carver(s) in place`, `drive frames: 125 frame(s) in 1.1 s, mean 8.5 ms, max 21.5 ms`, `navmesh probe: every probed gate open (2 probed)`; `Fort Team DM gates open: all twenty formation paths revalidated; 2.01s since release (MapPort GatesOpen).`; right after it 4 USEC bots in the north pocket (115.7 to 119 m from the player, e.g. (2.9, 4.2, 3.0) and (4.2, 4.1, 6.2)) and 3 BEAR in the south room (e.g. (-0.9, -0.4, -111.4), (-5.6, -0.4, -94.9)); 6 bots listed 20 s later, USEC ones at (14.3, 1.2, -56.2), (-4.0, 4.1, -50.6) and (2.0, 4.1, -50.5), i.e. out of the pocket and across the field; routes from the south start (-1.3, -0.5, -112.6), all accepted, no wall found: capture point A 73.2 m / 12 corners (11 of 11 stretches swept), B 88.8 m / 15 corners (14 of 14), donor row (5.45, 4.14, -45.82) 78.1 m / 14 corners (13 of 13); test-hook death, `Fort team player respawn: arena-prison-tdm-v1-south-07, (-1.30, -0.46, -112.54).` and the player read back at (-1.3, -0.5, -112.5); pickups `placed=6/6`, 8 alternatives, `refusals=[another pickup is within 3m=2]`; no error line, no ArenaMode or ArenaMapPort warning in the window. Stills: `tdm-gates-open.png`, `tdm-after-respawn.png`. |
| Team DM 10v10, MapPort drive scale 1.0 (`fort-tdm-10v10-scale1`, 22 steps; ArenaMode remembered `participants fort (team) 8 -> 20`) | **passed** | `Fort team-box capacity: USEC 10/10 safe connected places, 10 required.` and `BEAR 10/10 safe connected places, 10 required.`; `Fort Team DM formation ready: 10v10, USEC north / BEAR south.`; `Team Deathmatch: 10v10, local BEAR, 9 friendly / 10 opposing bot slots; no PFT followers.`; the local player held at (-15.3, -0.4, -98.0) inside the south room; release `drove 2 part(s) to the open pose in 2.1 s (scale 1.00)`, `drive frames: 216 frame(s) in 2.1 s, mean 9.7 ms, max 16.1 ms`; `Fort Team DM gates open: all twenty formation paths revalidated; 3.01s since release (MapPort GatesOpen).`; 10 USEC bots in the north pocket right after (95.4 to 103.8 m from the player for the five nearest, e.g. (1.7, 4.1, -3.7), (3.8, 4.2, 4.4)) and 9 BEAR in the south room (e.g. (-14.1, -0.5, -98.2), (-3.8, -0.5, -100.8)); 19 of 19 in the field 20 s later (BEAR ones at (-12.5, -0.3, -77.9), (3.6, 2.5, -90.5), (-13.4, 4.2, -58.5)); routes from the south start (-15.1, -0.4, -97.5): A 65.0 m / 11 corners, B 79.5 m / 16, donor row 70.0 m / 13, all accepted, no wall found (10 of 10, 15 of 15, 12 of 12 stretches); respawn `Fort team player respawn: arena-prison-tdm-v1-south-07, (-1.30, -0.46, -112.54).`, read back (-1.3, -0.5, -112.5); pickups 6/6, 8 alternatives, 2 refusals "within 3m"; no error, no ArenaMode or ArenaMapPort warning. Per-request bot preparation in the log ran up to `BotCreationData.Create=12.493s`. |
| Domination 4v4 (`fort-dom`, 15 steps; ArenaMode remembered `participants fort (team) 20 -> 8` and `GameMode teamdeathmatch -> domination`) | **passed** | `Domination points verified: A=(1.145, 4.126, -52.401); B=(-36.227, 2.069, -55.918)`; capacity USEC 10/10 and BEAR 10/10, 4 required; `Fort Team DM formation ready: 4v4, USEC north / BEAR south.`; release `drove 2 part(s) to the open pose in 1.1 s (scale 0.50)`, `drive frames: 126 frame(s) in 1.1 s, mean 8.3 ms, max 9.9 ms`; `Fort Team DM gates open: all twenty formation paths revalidated; 2.00s since release (MapPort GatesOpen).`; `Domination objective routes from both opened team boxes verified.` 1 ms later; `Arena DynamicMaps: Domination objective overlay ready.`; pickups `placed=6/6`, 7 alternatives, `refusals=[another pickup is within 3m=1]`; `Domination ownership: A/B=neutral/neutral; USEC 0, BEAR 0.` at the gates, `A/B=USEC/neutral` 18.5 s later, `A/B=USEC/USEC; USEC 4, BEAR 0.` at 22.8 s; the local BEAR player stood at (-19.2, -0.5, -100.6) after the minute of play; 7 of 7 bots listed; no error, no ArenaMode or ArenaMapPort warning (12 Unity warnings, see "Warnings and errors"). |
| Deathmatch, 8 participants (`fort-dm`, 14 steps; ArenaMode remembered `GameMode domination -> deathmatch`) | **passed** | generic admission: the scenario's expectations found no `Team DM formation ready`, no `team-box capacity`, no `Domination points` line, and no `no usable spawn point`; `Arena solo population` requests 1 to 8 all `native=True`, the first `Arena burst spawn: pmcBEAR arrived` 8.3 s after `Arena match started (Deathmatch).`, `alive=7 ... pending=0` at 18:07:08 UTC; 7 of 7 bots read after the 25 s settle (nearest 21 m); player at (2.9, 4.1, -5.7); pickups `placed=6/6` from 16 candidates, 8 alternatives, 2 refusals "within 3m"; no error line. 42 Unity warnings in the window (see below). |
| Zombies solo, godmode (`fort-zombie`, 15 steps; `GameMode deathmatch -> zombie`) | **passed** | `Zombie match started: wave 1 of 50, +20/wave, max alive 32, spawn every 0.2s, intermission 10s, shooter share 20%, difficulty maximum.`; `Arena burst spawn plan: zone BotZone_Main, requested 1, profiles 1, points 12 preferred + 6 distant, selected 1 from the player at (2.94, 4.18, -5.70).`; 32/32 infected alive after the 35 s first-wave wait at the north row (nearest 0.7 m) and 32/32 again 20 s after the body moved to (-4.7, -0.4, -104.3) in the south room (nearest 16.1 m); `no usable spawn point` absent both times; `Arena crowd off: Zombies has no crowd reactions or murmur intensity.`; `Arena zombie PFT fast path: installed=True enabled=True calls=38995 skipped=38993 standbyFallbacks=2 layerChecks=65 shapeFallbacks=0 errors=0.`; the log also holds `Arena zombie native bridge: BotsEventsController.Activate() ran a second time for this same raid's GameWorld before its flag could be restored — harmless, ...` (the line's own text calls it harmless and the root cause not pinned; the same line appears on Skybridge); no error, no warning in the window. Still `zombie-south.png`. |
| Tactical solo (`fort-tactical-solo`, 20 steps; `GameMode zombie -> tactical`) | **passed** | rounds 1 to 3 each `live: 5 active opponents, 0 already eliminated.`; `Arena burst spawn plan: zone BotZone_Main, requested 5, profiles 5, points 11 preferred + 9 distant, selected 5 from the player at (-0.90, -0.46, -107.86).` (round 1, the player in the south room), `points 12 preferred + 6 distant ... (2.94, 4.14, -5.70)` (round 2, the north), `points 11 preferred + 8 distant ... (-4.65, -0.46, -104.34)` (round 3, the south room); `Tactical round 1 objective: point at (-36.2, 2.1, -55.9), 5 opening lane(s), bots on the objective layer.` (B), round 2 `(1.1, 4.1, -52.4)` (A), round 3 `(-36.2, 2.1, -55.9)`; the log line `Tactical objective: capture point after 60s of combat, hold 10s` shows that the objective timing was the 60 s default, not a shortened value; whether Tactical/BuySeconds 5 and
RoundSeconds 60 of the scenario's note were set is not in the evidence; `Tactical round 1 lost — 0-1, 330,000 roubles.` 26.4 s after the round went live (before the capture point could appear; the log does not name the cause), round 2 ended by the test-hook death (`round 2 lost — 0-2, 118,000 roubles.`), round 3 reached live and the export ended there; `no usable spawn point` and `no partial squad dispatched` absent; no error, no warning in the window. Still `tactical-round3.png`. |
| Ordinary PMC raid, bots low (`fort-pmc`, 12 steps) | **passed** | after the raid's NavMesh install no ArenaMode line (the expectations found no `Team DM`, `Domination`, `Arena pickup` or `team-box` text); MapPort `[Exfil] authored exit 'Fort North Gate': box (4.00, 3.00, 4.00) at floor (1.5, 4.2, 1.2) (NavMesh-sampled within 1 m, 0.0 m from authored)` and `'Fort South Gate' ... at floor (-12.5, -0.4, -100.0) ... 0.0 m from authored`, both `time=8s`; 5 bots (one USEC, one BEAR, three scavs); the scenario placed the player in the South Gate box at (-12.5, -0.4, -99.9) and the raid ended by extraction through it; no error, no warning in the window. |

## Results, Skybridge (`arena_railwaystation`)

| Run | Result | Key lines |
|---|---|---|
| Team DM 4v4 | **not run as such** | the 4v4 start of the Domination run below used the same team-box start. |
| Team DM 10v10, MapPort drive scale 1.0 (`skybridge-tdm-10v10-scale1`, 22 steps; ArenaMode remembered `participants skybridge (team) 8 -> 20`) | **passed** | `Skybridge Team DM: restored 20 box markers (USEC east / BEAR west).`; MapPort `hold requested (ArenaMode team-box TDM assembling): 8 gate part(s) registered, 0 re-closed, 8 parked part(s) back in the closed pose, navmesh not installed yet`, `navmesh installed: 8 carver(s) over 8 movement collider(s) of 8 gate part(s) (8 carver(s) in place, 0 held-gate part(s))`, `navmesh probe: every probed gate sealed (8 probed)`; `Skybridge team-box capacity: USEC 10/10 safe connected places, 10 required.` and `BEAR 10/10 safe connected places, 10 required.`; `Skybridge Team DM formation ready: 10v10, USEC east / BEAR west.`; `Team Deathmatch: 10v10, local BEAR, 9 friendly / 10 opposing bot slots; no PFT followers.`; the local player held at (-57.8, 0.5, -10.6) in the west room; release `0 leaf(s) slid 1.38 m in 1.0 s, 0 gate part(s) switched off, 8 carver(s) removed, drove 8 part(s) to the open pose in 2.0 s (scale 1.00), 8 park carver(s) in place`, `drive frames: 236 frame(s) in 2.0 s, mean 8.5 ms, max 11.5 ms`, `navmesh probe: every probed gate open (8 probed)`; `Skybridge Team DM gates open: all twenty formation paths revalidated; 3.01s since release (MapPort GatesOpen).`; 10 USEC bots in the east room right after (124.1 to 135 m from the player for the five nearest, e.g. (66.1, -0.6, -4.8), (77.1, -0.6, -6.4)) and 9 BEAR in the west room (e.g. (-61.5, 0.6, -8.6), (-56.7, 0.6, 2.5)); 16 of 16 bots read 20 s later (BEAR ones already at (-23.2, 5.9, -13.7), (-3.7, 6.1, -23.5), (-5.3, 1.5, 16.8)); routes from the west start (-57.8, 0.5, -10.6): A (9.6025, 1.40, 20.0387) accepted, 80.9 m / 14 corners, no wall found (13 of 13); donor row (-0.9, 1.43, 30.44) accepted, 79.5 m / 14 corners (13 of 13); **B (8.5455, 6.0003, -23.4783) rejected as `crosses_geometry`** although connected and complete (80.0 m / 12 corners), see "The UiBridge sweep false positive"; respawn `Skybridge team player respawn: arena-railwaystation-tdm-v1-west-08, (-64.08, 0.54, 0.13).`, read back (-64.1, 0.5, 0.1); pickups `placed=6/6`, 7 alternatives, `refusals=[another pickup is within 3m=1]`; no error, no ArenaMode or ArenaMapPort warning. |
| Domination 4v4 (`skybridge-dom`, 15 steps; ArenaMode remembered `participants skybridge (team) 20 -> 8`) | **passed** | `Domination points verified: A=(9.602, 1.400, 20.039); B=(8.546, 6.000, -23.478)`; capacity USEC 10/10 and BEAR 10/10, 4 required; `Skybridge Team DM formation ready: 4v4, USEC east / BEAR west.`; release `drove 8 part(s) to the open pose in 1.0 s (scale 0.50)`, `drive frames: 120 frame(s) in 1.0 s, mean 8.3 ms, max 8.4 ms`; `Skybridge Team DM gates open: all twenty formation paths revalidated; 2.00s since release (MapPort GatesOpen).`; `Domination objective routes from both opened team boxes verified.` (step 7 passed); `Arena DynamicMaps: Domination objective overlay ready.`; pickups `placed=6/6`, 7 alternatives, 6 geometry probes, `refusals=[control point or its 2m clearance=1]`; `Domination ownership: A/B=neutral/neutral; USEC 0, BEAR 0.` at the gates and `A/B=neutral/USEC` 22.0 s later (no later ownership line in the window; the export ends 39.9 s after it, at 18:04:55 UTC); 7 of 7 bots after the minute of play, nearest 33.3 m, most of the listed ones on the layer `Arena Combat Domination`; the local BEAR player at (-54.7, 0.5, 0.8); no error, no warning in the window. |
| Deathmatch, 8 participants (`skybridge-dm`, 14 steps) | **passed** | no `Team DM formation ready`, `team-box capacity` or `Domination points` line, no `no usable spawn point`; `Arena solo population` requests 1 to 8 `native=True`, the first arrival 10.4 s after `Arena match started (Deathmatch).`, `alive=7 ... pending=0` at 18:09:15 UTC and a ninth request (`pmcUSEC`, a replacement) at 18:09:19; 6 of 6 bots read after the settle; player at (-62.4, 0.5, -3.0); pickups `placed=6/6`, 6 alternatives, `refusals=[]`; no error, no warning in the window. |
| Zombies solo, godmode (`skybridge-zombie`, 15 steps) | **passed** | same `Zombie match started: wave 1 of 50, +20/wave, max alive 32, ...` line; `Arena burst spawn plan: ... points 7 preferred + 10 distant, selected 1 from the player at (75.09, -0.53, -5.54)` (east row); 32/32 infected after the 35 s wait (nearest 0.7 m) and 32/32 again 20 s after the move to (-58.7, 0.6, -7.3) in the west room (nearest 75 m, the infected were still crossing the map); `no usable spawn point` absent both times; `Arena zombie PFT fast path: installed=True enabled=True calls=53534 skipped=53532 standbyFallbacks=2 layerChecks=66 shapeFallbacks=0 errors=0.`; no error, no warning in the window. Still `zombie-west.png`. |
| Tactical solo (`skybridge-tactical-solo`, 20 steps) | **passed** | rounds 1 to 3 each `live: 5 active opponents, 0 already eliminated.`; plans `points 7 preferred + 10 distant ... from the player at (72.91, -0.56, -2.85)` (round 1, the east), `9 preferred + 8 distant ... (-58.73, 0.53, -7.28)` (round 2, the west room), `7 preferred + 10 distant ... (75.09, -0.56, -5.54)` (round 3); objectives `(8.5, 6.0, -23.5)` (B), `(9.6, 1.4, 20.0)` (A), `(8.5, 6.0, -23.5)`; `Tactical round 1 lost — 0-1, 330,000 roubles.` 12.8 s after live (cause not named), round 2 ended by the test-hook death (`lost — 0-2, 118,000 roubles.`), round 3 live at the end of the export; the same 60 s objective timing line as on Fort; no `no usable spawn point`, no `no partial squad dispatched`; no error; one Unity warning (`Calling Animator.GotoState on Synchronize layer`). |
| Ordinary PMC raid, bots low (`skybridge-pmc`, 12 steps) | **passed** | no ArenaMode line after the raid's NavMesh install; MapPort `[Exfil] authored exit 'Skybridge West Gate': box (4.00, 3.00, 4.00) at floor (-57.0, 0.6, -2.5) (NavMesh-sampled within 1 m, 0.0 m from authored)` and `'Skybridge East Gate' ... at floor (78.5, -0.5, -10.5) ... 0.0 m from authored`, both `time=8s`; 5 bots (two USEC, three scavs); the scenario placed the player in the West Gate box at (-57.0, 0.6, -2.5) and the raid ended by extraction through it; no error, no warning in the window. |

## The location screen

`menu/arena-map-selection.png`, taken at 18:29:42 UTC in the Arena session after a further restart (the snapshot's
process started 18:28:59 UTC), with the Arena panel open and Tactical selected: the gold labels **FORT** (about (456,
218), above ICEBERG) and **SKYBRIDGE** (about (957, 558), between CHOP SHOP and AIR PIT) are shown, legible,
overlapping nothing. Each tile was offered under Team DM, Domination, Deathmatch, Zombies and Tactical, since each scenario
picked it from the menu under that mode. The top-left bar reads "ARENA SESSION · FILTERED MODS".

## Gate timing

The owner's question, as asked: "wie ist das mit der wartezeit bei den toren, die sind nach 2 s offen, aber arena wartet
die ganzen 10 s? ließe sich das nicht koppeln?"

**Arena does not wait the 10 s, it is already coupled.** `TeamDeathmatchMode` ticks once a second and, after the 3 s
countdown, calls `ArenaTeamBoxRuntime.TryOpenForCombat`, which releases MapPort's hold and on every later tick asks
MapPort's `GatesOpen` signal and revalidates all twenty formation points; the match goes live on the first tick on
which both hold. `GateOpeningTimeoutSeconds` (10 s here) is only the watchdog that fails the match closed if the boxes
never reconnect; it did not come near being used. Measured:

| Run | Drive scale | Countdown phase line to the release log line (written when the drive has finished: the 3 s countdown plus the drive time) | Parts driven, drive time | Drive frames | Release to "gates open" line | Countdown phase line to `Live` |
|---|---|---|---|---|---|---|
| Fort Team DM 4v4 | 0.50 | 4.06 s | 2, 1.1 s | 125 in 1.1 s, mean 8.5 ms, max 21.5 ms | **2.01 s** | 5.01 s |
| Fort Domination 4v4 | 0.50 | 4.05 s | 2, 1.1 s | 126 in 1.1 s, mean 8.3 ms, max 9.9 ms | **2.00 s** | 5.00 s |
| Fort Team DM 10v10 | 1.00 | 5.12 s | 2, 2.1 s | 216 in 2.1 s, mean 9.7 ms, max 16.1 ms | **3.01 s** | 6.03 s |
| Skybridge Domination 4v4 | 0.50 | 4.00 s | 8, 1.0 s | 120 in 1.0 s, mean 8.3 ms, max 8.4 ms | **2.00 s** | 5.00 s |
| Skybridge Team DM 10v10 | 1.00 | 5.02 s | 8, 2.0 s | 236 in 2.0 s, mean 8.5 ms, max 11.5 ms | **3.01 s** | 6.02 s |

(The two interval columns that start at the "Assembling -> Countdown" phase line are differences of the log
timestamps of that run.) The difference between "release to gates open" and the drive time is 0.9 s (Fort) and 1.0 s
(Skybridge, the drive time is printed to 0.1 s): it is the once-a-second poll, at most one tick. The extra second
at 10v10 is the longer drive (2.1 and 2.0 s at scale 1.0 against 1.1 and 1.0 s at 0.50): MapPort logs the release
line after the drive, so the column is the 3 s countdown plus the drive time (3.0 + 1.1 = 4.1, 3.0 + 2.1 = 5.1). The
"since release" figure counts from the start of the release, so it is not added to the previous column; the live line
follows the release log line by 0.91 to 1.0 s (the table's differences). Earlier maps: Block 5.01 s at drive scale 0.50 and 8.03 s at
1.0 ([GPU-BLOCK-20261121.md](GPU-BLOCK-20261121.md)); Iceberg 3.01 s and Chop Shop 5.0 s (drive 4.0 s) as the earlier cycles recorded them. A finer poll
during the opening could save up to about one second; it was not done and is an offer to the owner.

**What takes long is the assembling, not the gates.** From `Arena match started` to the `Assembling -> Countdown` phase
line the runs took: Fort Team DM 4v4 36.1 s, Fort Domination 21.5 s, Fort 10v10 61.7 s, Skybridge Domination 26.7 s,
Skybridge 10v10 56.6 s (differences of the log timestamps). In that stretch the team bots are prepared one by one; the
preparation lines show `BotCreationData.Create` up to 14.094 s for one request (Skybridge Domination; Fort Team DM 4v4 13.205 s, Skybridge 10v10 12.926 s, Fort 10v10
12.493 s) and 9.111 s and 9.255 s for the first two requests of the Fort Domination run. The gates are held during all of it and need 2.0 to 3.0 s after the release.

For the two 10v10 runs the lead set `maschine-ArenaMapPort` `Spawns/SpawnGateDriveScale` 0.5 -> 1 through the bridge with
`persist=false` (the `.cfg` kept 0.5) and set it back to 0.5 after them; the three team-box runs at 0.50 used the saved value.

## Native items of the contract, closed or open

Numbers refer to "Native checks pending" of the contract. "Closed" means the production check or the log line the item
asked for was observed; where the item asked for a measured floor or corner that no run read, it says so.

| # | Item | State |
|---|---|---|
| 1 | Pre-survey (body on each marker, ray down) | **Not run.** No floor was read by a body or a ray; the formation checks below stand in for the decision, the settled heights were not measured. |
| 2 | `FloorAndClear` / `Connected`, capacity 10 of 10 per side | **Closed on both maps.** USEC 10/10 and BEAR 10/10 with 4 required (Fort 4v4, Fort and Skybridge Domination) and with 10 required (both 10v10). No `x/10 safe connected places` refusal. The capacity lines come after `every probed gate sealed` and before the release, so they were counted under the hold. |
| 3 | Gates held, then released; timing at 0.5 and 1.0; watchdog | **Closed.** Sealed during the hold (2 gate parts probed on Fort, 8 on Skybridge), open after the release, all twenty paths revalidated; 2.00 to 2.01 s at 0.50, 3.01 s at 1.0 against the 10 s watchdog. The held path corners against the clipped faces were not read one by one, only their result (item 11 and 16). |
| 4 | Donor dry run from both anchors | **Partly.** A dry run from the BEAR start to the donor-row point was accepted on both maps (Fort 78.1 m and 70.0 m, Skybridge 79.5 m); no dry run from the USEC anchor was made. The `core-02` and `core-08` fall-backs were not needed. |
| 5 | Domination projection, routes, pickups | **Closed.** Fort `A=(1.145, 4.126, -52.401); B=(-36.227, 2.069, -55.918)`, Skybridge `A=(9.602, 1.400, 20.039); B=(8.546, 6.000, -23.478)`; `Domination objective routes from both opened team boxes verified.` on both; pickups `placed=6/6` on every run, from 16 candidates on both maps. Which Bot rows the 6 m rule removed is not in the log. |
| 6 | Labels and tiles | **Closed.** See "The location screen": legible, overlapping nothing, with the Arena panel open; each tile offered under all five modes. |
| 7 | Deathmatch 8, solo Tactical, solo Zombies; PitFireTeam | **Closed without PitFireTeam** (see the result tables). A PitFireTeam squad in Tactical or Zombies on either map is **still open**. |
| 8 | Start inside an exit box and the 8 s timer | **Open.** No Arena run stood inside an exit box; the PMC controls used the exits of an ordinary raid (both extracted). |
| 9 | DynamicMaps overlay, Gun Game, a match to its result, anything heard | **Partly.** `Arena DynamicMaps: Domination objective overlay ready.` on both maps; what is drawn was not looked at. Gun Game, a played match to its result and anything heard are open. |
| 10 | Height of every formation point, above all Fort `Bear house (7)` (south-03) and `(12)` (south-08) | **Closed in effect, not measured.** BEAR 10/10 at 10 required means the check accepted all ten south points, including those two; no marker needed a Block-style substituted floor. The log names the spawn row only for some bot spawns, so no individual height of `(7)` or `(12)` was read. |
| 11 | Fort north gate clip z -6.598 against the held corners | **Closed in effect.** USEC 10/10 under the hold at both 4 and 10 required; the corners themselves were not read. |
| 12 | Fort south box without a clip | **Closed for the hold and the formation.** The hold probed sealed, BEAR 10/10 at 4 and 10 required, the formation complete, the local player and bots inside the room. The pickup seeds lost in the 38.2 m2 yard strip were not read (`placed=6/6` on every Fort run). |
| 13 | Fort height cuts; north corridor at 10v10; south yard strip during a hold | **Partly.** USEC 10/10 at 10v10 in the north pocket with 10 bots standing there after the release (z -3.7 to 4.4 for the five nearest listed); nothing was read of the yard strip during a hold. |
| 14 | Fort south gate's open clearance (1.88 to 1.94 m against the 1.8 m capsule) | **Closed in effect.** The revalidation of all twenty paths passed with the gate open, and BEAR bots were in the field 20 s later; no path under the gate was read separately. |
| 15 | Fort Domination A and B heights, 6 m rule at A | **Closed.** A verified at y 4.126 (constant 4.126), B at **2.069** against the constant's authored 2.052 (+0.017 m, the ballistic copy of the same floor the contract names); X and Z unchanged within printing. Pickups placed 6/6 on Fort Domination (`refusals=[another pickup is within 3m=1]`); the log does not say which rows the 6 m rule removed. |
| 16 | Skybridge west x max -49.560 and east x min 69.821 against the held mesh | **Closed in effect.** BEAR 10/10 (west) and USEC 10/10 (east) under the hold at 4 and 10 required; the 0.010 m margin at the west face was not read directly, it did not refuse. |
| 17 | Skybridge Domination B first, then A | **Closed.** B verified at y 6.000 (constant 6.0003, the floor) although its light root lies 0.164 m under it; A at 1.400; pickups placed 6/6 with the one refusal `control point or its 2m clearance=1`. |
| 18 | Donor `core-04`, fall-backs | **Closed in effect.** The route to the scenario's donor-row point (-0.9, 1.43, 30.44) was accepted from the west start (79.5 m, no wall); no fall-back was needed. |
| 19 | Bot rows near the pockets; gates (3) and (4) walked with a bot | **Open.** No bot spawn at `core-01` or `core-07` was read, and nobody was followed through gates (3) and (4); the revalidation and the 16 bots in the field 20 s later are all there is. |
| 20 | Small mesh components over the Skybridge pockets, east roof component | **Open.** Not looked at. |
| UiBridge | Catalogue entries for the two tiles | **Closed.** UiBridge `c9df9bc` (local, not pushed) carries them; the two PMC scenarios ran with them. |
| MapPort data | Re-read of rows, exits, bounds and gates | **Closed.** See "MapPort data re-check". |

## The UiBridge sweep false positive

In the Skybridge 10v10 run, step "routes", UiBridge's dry run rejected capture point B (8.5, 6.0, -23.5) as
`crosses_geometry` although its path was complete (80.0 m, 12 corners, connected yes). The straight 1.3 m sweep line of
the stretch from (-25.3, 4.1, -9.8) to (-21.2, 6.0, -24.4) hit `Train_mainzone_stairs_COLLIDER` (layer 18
`LowPolyCollider`, `UnityEngine.MeshCollider`, concave mesh) at (-24.2, 6.0, -13.9) with a surface normal of (0.00, 0.89,
0.46): a stair ramp, not a wall. This is a limit of UiBridge's sweep (it tests a straight line between path corners at
1.3 m against static colliders), not an ArenaMode finding. ArenaMode's own `Domination objective routes from both opened
team boxes verified.` passed on Skybridge in the Domination run, and Skybridge B was verified at (8.546, 6.000, -23.478).
The scenario `skybridge-tdm` continued past the rejected point (`onFail: continue`).

## Warnings and errors

Counted from the exported logs, per scenario window (scenario start to the export step, UTC). Each export holds the
last 5000 lines or, where the buffer had dropped nothing, the whole log; in every run the first line of the window
follows the scenario start by 1.1 to 1.5 s, so the window is complete from the scenario start to the export step. The
export step comes before the cleanup (leaving the raid, the result screens, and for the PMC runs the extraction), so the
cleanup is not covered by any export; the extraction itself is known from the cleanup steps (`extracted ok`). gpu-run's
"warnings 0; errors 0" in the raid step counts up to the raid start only.

| Run | Window lines | Export ends (UTC) | Error | Warning by source |
|---|---|---|---|---|
| `fort-tdm-4v4` | 937 | 17:53:47 | 0 | none |
| `fort-tdm-10v10-scale1` | 829 | 17:56:53 | 0 | none |
| `skybridge-tdm-10v10-scale1` | 832 | 17:59:19 | 0 | none |
| `fort-dom` | 666 | 18:01:52 | 0 | Unity Log 12 |
| `skybridge-dom` | 704 | 18:04:55 | 0 | none |
| `fort-dm` | 538 | 18:07:11 | 0 | Unity Log 42 |
| `skybridge-dm` | 485 | 18:09:20 | 0 | none |
| `fort-zombie` | 538 | 18:11:57 | 0 | none |
| `skybridge-zombie` | 523 | 18:14:33 | 0 | none |
| `fort-tactical-solo` | 746 | 18:18:15 | 0 | none |
| `skybridge-tactical-solo` | 730 | 18:21:47 | 0 | Unity Log 1 |
| `fort-pmc` | 447 | 18:25:35 | 0 | none |
| `skybridge-pmc` | 372 | 18:27:12 | 0 | none |

No exported log of the cycle holds an error-level line, and no window holds a warning from ArenaMode or ArenaMapPort.
The Unity warnings are `The referenced script ... is missing!` (Fort Deathmatch 42: 14 for a null object, 5 each for
`MultiFlare` and `MultiFlareLight`, 5 each for the objects `MultiFlare` and `NewMultiFlareLight`, 4 for an unknown
script, 4 for `extractor_smoke`; Fort Domination 12 of the same kind: 4 null, 2 each for `MultiFlare`,
`MultiFlareLight` and the two objects) and, on Skybridge Tactical, one `Calling Animator.GotoState on Synchronize
layer`. The same missing-script and Animator warnings appeared on Block's cycle. The exports also hold HarmonyX start-up
warnings where they reach back to a game start (they lie outside the windows).

## Profile and configuration

- `com.maschine.ArenaMode.cfg` differs from the backup only by the migration (`OptionalMapsRevision` 7 -> 8,
  `General/Maps` with the two maps) and the four new participant keys at their default 8 (the two 10v10 runs set the
  team ones to 20 through the scenario, later runs set them back to 8). `Match/GameMode` had been moved from zombie to
  tactical by the runs; the lead set it back to zombie through the bridge, after which the VM and host 2 file are
  identical (SHA-256 prefix `2dbfb7b4a6bf7c97`). `com.maschine.ArenaMapPort.cfg` is unchanged (`85b4e77b...`). The
  MapPort drive scale was never saved (see "Gate timing").
- Profile `6ab7db1c64f04b565cf78be9`: inventory unchanged (403 items before and after, the same item ids); experience
  3926 -> 4126 and level 2 -> 3, from the two PMC control raids (ordinary raids). Both PMC raids ended by extraction
  through the map's own exit (Fort South Gate, Skybridge West Gate), so no gear was lost. No Arena match was played to its
  result.

## What stays installed

The test build (ArenaMode `0.7.0+2c236aff`) stays installed on the VM and both GPU hosts, as Block's did until its
release; GPU-1 was not driven. After the cycle the lead quit EFT and stopped the SPT server on host 2. The branch was
merged into `master` as `d17c06d9` on 2026-11-29 (the owner's word), not pushed.

## Not run

- Anything with a PitFireTeam squad on either map (Tactical, Zombies, Team DM followers).
- Gun Game (it takes the Deathmatch path); Deathmatch above 8 participants.
- A local player on a USEC (north / east) formation point in Team DM or Domination: the profile is always placed BEAR.
- A match played to its result screen and its reward; a held gate walked into by a player; the north corridor or the
  south yard strip walked during a hold.
- A pre-survey with a body or a ray on every marker (items 1 and 10 above), and a dry run from the USEC anchor.
- A start inside an exit box in an Arena raid (item 8); bots at Skybridge `core-01` / `core-07`; gates (3) and (4).
- Skybridge Team DM 4v4 as a run of its own.
- Nothing was listened to (gate sounds, crowd, announcer) and no monitor was read by a person.
- Night, weather, a long session, performance beyond MapPort's drive-frame lines; the killcam, Fika, AmandsGraphics.

## Decisions, confirmed by the owner after the run

Unchanged by this run. The owner confirmed them after reading this report (2026-11-29, "Entscheidungen passen"): all modes on both maps including
PitFireTeam; default 8 participants; one optional-map revision 8 for both; the 10 s watchdog (no map case; the longest
observed opening was 3.01 s); two Domination points per map at the light roots with the collider floor height (Fort B
verified at 2.069 against the constant 2.052); the donors `arena_prison-bot-core-01` and
`arena_railwaystation-bot-core-04`; Fort's rotated south box without a gate clip; the authored marker heights. Not part
of this branch: master got `a29b506a` (the Arena session button names in the server refusal and the INSTALL text).
Release rule unchanged: `README.md`, `docs/FORGE-DESCRIPTION.md` and `assets/arena-whitelist.json` stay untouched until
ArenaMapPort 1.0.0 is released.
