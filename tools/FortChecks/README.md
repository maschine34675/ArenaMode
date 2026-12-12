# FortChecks

`Verify.ps1` runs the Fort integration checks against the installed ArenaMapPort data
(`user/mods/ArenaMapPort/db/arena_prison/base.json`: 4 Player rows, all with Infiltration
`ArenaPrison`, and at least the 20 Bot rows of the installed ArenaMapPort build (feature/v1.0.0, 2026-11-29), all in
`BotZone_Main`, the donor row `arena_prison-bot-core-01` with its exact floats; no list of ids, the Tactical rule
and the default of eight are pinned in `MapModeAdmissionChecks`), the filtered Fort xunit
classes (`FortMapTests`, `FortTeamSpawnTests`, and the neighbour classes the Block filter
names, the other new map included); it fails loudly when the installed MapPort
build ships no `arena_prison`. The location id is MapPort's, the player-facing name is Fort (the owner's own
name; MapPort records the author's "Namen passen" of 2026-11-29). The sibling `tools/FortTeamBoxChecks` runs
the team-box xunit classes (every `*TeamSpawnTests`, `FortMapTests`, `MapModeAccessTests`; until 2026-12-12 the
whole suite, which the runner's own step runs once per pass) and the team-box oracles (the installed Player rows inside their boxes, no Bot
row inside one, the donor row exact); both are registered in `tools/verification-steps.txt`, as `BlockChecks` and
`BlockTeamBoxChecks` are.

Since 2026-12-12 neither this harness nor `tools/FortTeamBoxChecks` reruns another registered step.
The console programs this one repeated (`NativeMenuChecks`, `AreaConfigChecks`, `AreaMapPreviewChecks`, `ParticipantMenuChecks`,
`PftPortedMapChecks`, `PortedCoverChecks`, `ArenaLightingChecks`, `SpawnShieldScopeChecks`,
`ArenaExtractionChecks`, `ArenaPickupChecks`), the PFT compiled faults of the ported maps (`tools/AirPitChecks/NegativeControls.ps1`, the same fourteen
faults for every map) and what the team-box sibling repeated
(`EquatorTeamSpawnChecks`, `SpawnGateChecks`, `MapModeAdmissionChecks`, `TeamDeathmatchRuntimeChecks`,
several of the programs above and the Release builds) are registered steps or parts of them: a pass runs them as steps of their own (EquatorMapChecks and a few other steps not changed here still
repeat some of them), and `-ChangedSince` selects each by its own sources. A check of the map by hand
through `-Harness` names them next to these two (the list is in `docs/TRAPS.md`, "A registered step does not
rerun another registered step").

Status: Fort is admitted in code, tests and these harnesses since 2026-11-29 on the branch `feature/fort-skybridge`
(the lead's decisions, confirmed by the owner on 2026-11-29). **Native acceptance ran on SPT-GPU-2 on 2026-11-29 and passed** ([report](../../docs/reports/2026-11/GPU-FORT-SKYBRIDGE-20261129.md); evidence in the ignored `artifacts/fort-skybridge-20261129/native/`). ArenaMapPort's `feature/v1.0.0`
(installed as `0.7.0+...`, not a release) still carries both maps, and ArenaMode detects them by the live location id,
never by the MapPort version. Nothing announces the map: README, the Forge description and the whitelist stay as they are
until an ArenaMapPort release ships it. These checks are offline evidence only (database rules, selector grid, virtual
geometry); they say nothing about the NavMesh, physics or a live round.

The installed data is a harness dependency: the check fails with "Installed Fort data is missing: <path>. Install an
ArenaMapPort build that ships arena_prison." when the file is absent, and `MapModeAdmissionChecks` pins
`FORT-GRID` (the minimum of the production selector's `CountUsable` over the bounding box of the Bot rows is at least
five; an independent offline estimate on 2026-11-29 gave a minimum of 11 for Fort; if the harness gives less than five the decision to admit
Tactical and Zombies with a PitFireTeam squad is to be re-taken, the number is not re-pinned), `FORT-PLAYER-ROWS` and
`FORT-POCKETS` (a solo survivor on each Player row and each of the twenty start points keeps five distant rows).

## Scenarios

`scenarios/` holds six gpu-run scenario files for the native run on SPT-GPU-2, shaped like the files of
`tools/BlockChecks/scenarios`. **All six ran natively on SPT-GPU-2 on 2026-11-29 and passed** (the 10v10 Team DM run with `--param participants=20`); their literals depend on the marker and
point coordinates and on the log wording (`Formation.DisplayName`, `TeamDescription`), so read them again if MapPort changes the map.

| File | What it does |
|---|---|
| `fort-dm.json` | Deathmatch with eight participants; waits up to 150 s for the first `Arena burst spawn: ... arrived`, then 25 s; expects no team-box, formation or Domination line, at least three bots, no `no usable spawn point` |
| `fort-tdm.json` | Team DM in the pockets (USEC north / BEAR south): 20 markers restored, formation ready, gates held then opened with all twenty paths revalidated, routes to both capture points and to the donor row, a test-hook death and the respawn at a marker |
| `fort-dom.json` | Domination 4v4 with the two capture points A and B (`Domination points verified: A=` and `; B=`), the gate sequence, objective routes from both opened pockets, 60 s of play |
| `fort-zombie.json` | solo Zombies under godmode, from the installed `arena_prison-player-usec` row and again from the `arena_prison-player-bear` row |
| `fort-pmc.json` | ordinary PMC raid with few bots as the isolation control; the raid ends through the exit "Fort South Gate", for which the scenario places the player in the exit box at (-12.5, -0.42, -99.95) in the sealed south tower room |
| `fort-tactical-solo.json` | solo Tactical, three rounds (the `map` parameter defaults to `FORT`): five opponents live in each round, the burst spawn plan, the objective, a lost round and a round ended by the test hook |

Run from the UiBridge checkout (they need an ArenaMapPort build that ships `arena_prison` and a gpu-run
that knows the tile `FORT`; `mapFromMenu` is set in the five Arena scenarios, so a catalog drift in gpu-run does
not stop them):

```text
node ../UiBridge/tools/gpu-run/gpu-run.mjs scenario <file> --host host2
```

**`fort-pmc.json` needs a catalogue entry.** It names the map by its gpu-run catalogue key `fort`; UiBridge's
`arenaCatalog.mjs` got the entry (the tile text is "ARENA: FORT") during the native cycle, committed as UiBridge `c9df9bc`
(local, not pushed), and the scenario ran with it. The other five scenarios use `mapFromMenu` and tolerate a
missing entry.

What the scenarios assume, as on Block:

- The BepInEx log level includes Debug. The expectations read ArenaMode's Debug lines.
- Before `fort-tactical-solo`, set `Tactical/BuySeconds` 5, `Tactical/RoundSeconds` 60 and
  `Tactical/ObjectiveAfterSeconds` 20 through the bridge with persist=false.
- Team DM at ten per side takes two parameters:
  `--param participants=20 --param "formationLine=Team DM formation ready: 10v10"`.
- Leave about 40 s between two Arena raids ("PitFireTeam post-raid finalization is still settling" otherwise). The first
  raid after an SPT server start can show no bots for about half a minute.
- gpu-run changes `Match/GameMode` in the saved configuration. Set it back after EFT is closed.

Coordinates used: the Team DM routes go to capture point A (1.1455, 4.126, -52.4013), capture point B (-36.2265, 2.052, -55.9183) and the donor row
(5.45, 4.14, -45.82); the Zombies scenario places the player on the installed `arena_prison-player-usec` row and later on the
`arena_prison-player-bear` row. The capture-point heights are the floor values of the lead's decision; the native run of 2026-11-29 read A y 4.126 and
B y 2.069 (the constant is 2.052, +0.017 m), and the scenario's route points keep the constants.

## What the first native run had to check (the plan from the survey and the decisions, written before the run)

The run of 2026-11-29 closed most of this list; the closed and open items are in the report. Still open after it: a body-and-ray
survey of the marker heights (capacity 10/10 per side passed without one), a start on `Usec house (10)` or `(11)` inside
the exit box, the yard strip during a hold, the dry run from the USEC anchor, and every PitFireTeam variant.

- The height of every formation point (`Usec house (n)` and `Bear house (n)`): a body stood on the point, ray down.
  Known risk: `Bear house (7)` (south-03) and `(12)` (south-08), where MapPort's built NavMesh lies about +0.31 m and
  +0.16 m above the authored y and `Connected` allows 0.3 m; also `Usec house (5)`, `(6)`, `(7)`. The first native run
  failing with `X 0/10 safe connected places` is the signal for wrong heights. The authored heights are kept (no Block-style
  substitution) until a run says otherwise.
- `FloorAndClear` / `Connected` per side (10 of 10), including the north corridor at 10v10.
- The north gate clip (z -6.598 = the portcullis leaf's pocket-side face -6.948 + 0.35) against the held NavMesh path
  corners (the carve edge is about 0.3 m off the leaf), and **the south box, which has no gate clip**: it is a rotated box
  (yaw 285.2254), `Bounds` cannot put a world-aligned cut on it and the gate leaf itself is yawed 8.72 degrees. About
  38.2 m2 of yard in front of the south gate lie inside the oriented box and cannot be on a complete local path while the
  gate is held; check that the hold still passes and whether pickup seeds there are lost.
- The height cuts: north top 6.5, south top 2.5 (below the separate ledges and the upper storey).
- The north corridor and the south yard strip during a hold.
- The donor `arena_prison-bot-core-01` (5.45, 4.14, -45.82): a path from both pockets (about 64.6 m and 126.0 m coarse).
- Domination A (1.1455, 4.126, -52.4013) and B (-36.2265, 2.052, -55.9183) projected (`Domination points verified`);
  the heights are the collider floors under the light roots (the roots lie 0.17 m and 0.386 m below them), one constant per
  point in `DominationMapLayout`; the 6 m pickup rule at A removes `core-02` and `core-07` from the pickup seeds.
- Whether a start on `Usec house (10)` or `(11)` (north-06, north-07) inside the exit box "Fort North Gate" starts the 8 s
  extraction timer (not run on Block either).
- Gate timing at drive scale 0.5 and 1.0 (north portcullis 2.1 s, south gate 2.0 s) and the ordinary 10 s watchdog.
- The label FORT on the location screen at MapPort's marker position (234/731) next to the Arena panel.
- The installed NavMesh and scene bundles are encrypted: the surveys read MapPort's build files, not the installed ones,
  so every NavMesh reading (bands, areas, `Bear house (7)` dy, clearances) is unverified against the installed bundle.
