# SkybridgeChecks

`Verify.ps1` runs the Skybridge integration checks against the installed ArenaMapPort data
(`user/mods/ArenaMapPort/db/arena_railwaystation/base.json`: 4 Player rows, all with Infiltration
`ArenaRailwayStation`, and at least the 18 Bot rows of the installed ArenaMapPort build (feature/v1.0.0, 2026-11-29), all in
`BotZone_Main`, the donor row `arena_railwaystation-bot-core-04` with its exact floats; no list of ids, the Tactical rule
and the default of eight are pinned in `MapModeAdmissionChecks`), the filtered Skybridge xunit
classes (`SkybridgeMapTests`, `SkybridgeTeamSpawnTests`, and the neighbour classes the Block filter
names, the other new map included) and the PFT compiled faults; it fails loudly when the installed MapPort
build ships no `arena_railwaystation`. The location id is MapPort's, the player-facing name is Skybridge (the lead's default
name of 2026-11-29, not confirmed by the owner). The sibling `tools/SkybridgeTeamBoxChecks` runs
the whole suite and the team-box oracles (the installed Player rows inside their boxes, no Bot
row inside one, the donor row exact); both are registered in `tools/verification-steps.txt`, as `BlockChecks` and
`BlockTeamBoxChecks` are.

Status: Skybridge is admitted in code, tests and these harnesses since 2026-11-29 on the branch `feature/fort-skybridge`
(the lead's decisions, not confirmed by the owner). **No native run has happened.** ArenaMapPort's `feature/v1.0.0`
(installed as `0.7.0+...`, not a release) still carries both maps, and ArenaMode detects them by the live location id,
never by the MapPort version. Nothing announces the map: README, the Forge description and the whitelist stay as they are
until an ArenaMapPort release ships it. These checks are offline evidence only (database rules, selector grid, virtual
geometry); they say nothing about the NavMesh, physics or a live round.

The installed data is a harness dependency: the check fails with "Installed Skybridge data is missing: <path>. Install an
ArenaMapPort build that ships arena_railwaystation." when the file is absent, and `MapModeAdmissionChecks` pins
`SKYBRIDGE-GRID` (the minimum of the production selector's `CountUsable` over the bounding box of the Bot rows is at least
five; an independent offline estimate on 2026-11-29 gave a minimum of 10 for Skybridge; if the harness gives less than five the decision to admit
Tactical and Zombies with a PitFireTeam squad is to be re-taken, the number is not re-pinned), `SKYBRIDGE-PLAYER-ROWS` and
`SKYBRIDGE-POCKETS` (a solo survivor on each Player row and each of the twenty start points keeps five distant rows).

## Scenarios

`scenarios/` holds six gpu-run scenario files for the native run on SPT-GPU-2, shaped like the files of
`tools/BlockChecks/scenarios`. **They are prepared and have not been run**; their literals depend on the final marker and
point coordinates and on the log wording (`Formation.DisplayName`, `TeamDescription`), so read them again once ArenaMapPort
has finished the map.

| File | What it does |
|---|---|
| `skybridge-dm.json` | Deathmatch with eight participants; waits up to 150 s for the first `Arena burst spawn: ... arrived`, then 25 s; expects no team-box, formation or Domination line, at least three bots, no `no usable spawn point` |
| `skybridge-tdm.json` | Team DM in the pockets (USEC east / BEAR west): 20 markers restored, formation ready, gates held then opened with all twenty paths revalidated, routes to both capture points and to the donor row, a test-hook death and the respawn at a marker |
| `skybridge-dom.json` | Domination 4v4 with the two capture points A and B (`Domination points verified: A=` and `; B=`), the gate sequence, objective routes from both opened pockets, 60 s of play |
| `skybridge-zombie.json` | solo Zombies under godmode, from the installed `arena_railwaystation-player-usec` row and again from the `arena_railwaystation-player-bear` row |
| `skybridge-pmc.json` | ordinary PMC raid with few bots as the isolation control; the raid ends through the exit "Skybridge West Gate", for which the scenario places the player in the exit box at (-57.0, 0.55, -2.5) in the west pocket |
| `skybridge-tactical-solo.json` | solo Tactical, three rounds (the `map` parameter defaults to `SKYBRIDGE`): five opponents live in each round, the burst spawn plan, the objective, a lost round and a round ended by the test hook |

Run from the UiBridge checkout (they need an ArenaMapPort build that ships `arena_railwaystation` and a gpu-run
that knows the tile `SKYBRIDGE`; `mapFromMenu` is set in the five Arena scenarios, so a catalog drift in gpu-run does
not stop them):

```text
node ../UiBridge/tools/gpu-run/gpu-run.mjs scenario <file> --host host2
```

**`skybridge-pmc.json` cannot start yet.** It names the map by its gpu-run catalogue key `skybridge`, and UiBridge's
`arenaCatalog.mjs` has no entry for it: UiBridge was not edited in this work (the lead's decision). Add the catalogue
entry (the tile text is "ARENA: SKYBRIDGE") before the first run. The other five scenarios use `mapFromMenu` and tolerate a
missing entry.

What the scenarios assume, as on Block:

- The BepInEx log level includes Debug. The expectations read ArenaMode's Debug lines.
- Before `skybridge-tactical-solo`, set `Tactical/BuySeconds` 5, `Tactical/RoundSeconds` 60 and
  `Tactical/ObjectiveAfterSeconds` 20 through the bridge with persist=false.
- Team DM at ten per side takes two parameters:
  `--param participants=20 --param "formationLine=Team DM formation ready: 10v10"`.
- Leave about 40 s between two Arena raids ("PitFireTeam post-raid finalization is still settling" otherwise). The first
  raid after an SPT server start can show no bots for about half a minute.
- gpu-run changes `Match/GameMode` in the saved configuration. Set it back after EFT is closed.

Coordinates used: the Team DM routes go to capture point A (9.6025, 1.40, 20.0387), capture point B (8.5455, 6.0003, -23.4783) and the donor row
(-0.9, 1.43, 30.44); the Zombies scenario places the player on the installed `arena_railwaystation-player-usec` row and later on the
`arena_railwaystation-player-bear` row. The capture-point heights are the floor values of the lead's decision, not measured.

## What the first native run must check (from the survey and the decisions, none of it measured)

- Hold the gates natively and read the held NavMesh path corners against the clipped faces: west x max -49.560 (MapPort's
  own model edge of the sealed room is -49.55, so the face lies 0.010 m inside it) and east x min 69.821 (the model's
  edge is 69.85). Block's identical situation was settled natively and held.
- `FloorAndClear` on all 20 markers (the biggest authored offset to the offline floor is 0.0082 m), anchors `east-05`
  and `west-03`, capacity 10/10 per side with 4 and 10 required.
- The donor dry run from both anchors: `arena_railwaystation-bot-core-04` (-0.9, 1.43, 30.44), then `core-02`, then
  `core-08` as the fall-back candidates the survey names.
- Domination A (9.6025, 1.40, 20.0387) and B (8.5455, 6.0003, -23.4783) projected (`Domination points verified`),
  **B first**: its light root lies 0.164 m under the waiting-lounge floor, so the catalogue height 6.0003 is the floor and
  an unprojected root height would be refused; the objective routes from both opened boxes; the pickups (`placed=`) with
  `core-08` removed by the 6 m rule.
- Gate completion timing at drive scale 0.5 and 1.0 (about 1 s and 2 s plus revalidation; the four sliding doors drive 2.0 s
  at 1.0) and the ordinary 10 s watchdog; none of the four gates has been walked with a bot through gates (3) and (4).
- The label SKYBRIDGE on the location screen (MapPort's marker position 867/300, a default the owner has not looked at)
  against the Arena panel (right edge x 416 on Block) and the right-hand panels (x 1264), and the tile under each mode.
- Solo Tactical, Zombies and Deathmatch with eight participants from a Player row of each pocket.
- Bot rows near the pockets: `core-01` is 4.55 m from the west box and `core-07` is 5.77 m from the east box; check the bot
  spawn shield and `ArenaTeamBoxCatalog.Applies` there.
- Whether a start on `Usec house (5)` (east-01, inside the exit box "Skybridge East Gate") or `Bear house (6)` (west-02,
  inside "Skybridge West Gate") starts the 8 s extraction timer.
- A look at the built mesh's small components over the pockets and at the east roof component (y 7.82).
- MapPort still has the map open (offline-draft bot rows and exits, gates not walked, a lead's default name): a changed row,
  exit or bound is a MapPort change to re-decide here, not to re-pin silently.
