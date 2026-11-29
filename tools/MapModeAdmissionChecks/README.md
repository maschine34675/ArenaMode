# Map/mode admission checks

Run `pwsh -NoProfile -File tools/MapModeAdmissionChecks/Verify.ps1 -SptRoot D:\SPT41`.
This compiles the real shared catalog/participant policy and client spawn planner
with minimal native vector/marker boundaries. It requires the installed `base.json`
of the nine ported maps (Equator, Bay5, Air Pit, Bowl, Iceberg, Chop Shop, Block, Fort, Skybridge) and of
Customs; it fails rather than silently skipping absent data.
No game process, deployment, settings or profiles are changed.

Checks cover supported mode pairs, the five distant rows a Tactical squad needs
(Equator, Iceberg, Block, Fort and Skybridge have them everywhere, Chop Shop's yard centre does not), the
PFT Zombie exclusion on Equator and Chop Shop (solo remains available; Block, Fort and Skybridge admit
every mode, solo and with a squad), bounded all-mode
ownership, exact frozen totals/team sizes, retired/wrong-map
contours and unidentified legacy populations. Installed opening markers are
planned by the production selector; safe initial starts are not the same as
Tactical multi-round capacity, which is why the centres are pinned separately
(`EQUATOR-CENTER`, `ICEBERG-CENTER`, `CHOPSHOP-YARD-CENTER`). Twenty-four compiled
faults must each fail at their intended assertion, after the positive baseline.

Installed-data pins of the spawn rows (ArenaMapPort 0.6.0, measured 2026-11-12 on the build 0.5.0+160523d):
`SPAWN-ROWS-DATA` (the base.json of Equator, Iceberg, Chop Shop, Block, Fort and Skybridge exists and has at
least 16, 17, 16, 18, 20 and 18 distinct Bot/BotPmc rows; on the published 0.5.0, with a missing
file or with a stub file without spawn rows it fails with a
sentence that names the needed build, because the Tactical admissions of 2026-11-13
were decided on those rows and a red pin on older data is not an ArenaMode defect;
for Block it names "an ArenaMapPort build that ships arena_yard": the published 0.6.0
does not, the installed 0.6.0+1d8faa8 of ArenaMapPort's feature/yard does; for Fort and Skybridge it names
"an ArenaMapPort build that ships arena_prison" or "arena_railwaystation": only the unreleased feature/v1.0.0 does,
and both maps are still being worked on),
`EQUATOR-GRID`, `ICEBERG-GRID`, `BLOCK-GRID`, `FORT-GRID` and `SKYBRIDGE-GRID` (the minimum of the production selector's
`CountUsable` over the bounding box of the map's Bot rows, 1 m steps, y of the nearest
row, is at least five; today 6, 9 and, for Block, 9; Fort and Skybridge are not measured yet, the first run
of 2026-11-29 onwards decides; if one of the GRID pins
fails the decision to admit Tactical and Zombies with a PitFireTeam squad on that map is
re-taken, the number is not re-pinned), `BLOCK-POCKETS` (that bounding box ends at the
outermost Bot rows, z 23.5 to 116.9, so the twenty start points of both pockets and three
points of the corridor between the north leaves and the room are pinned on their own:
five distant rows at each; no compiled fault), `BLOCK-PLAYER-ROWS` (Block has exactly its four
Player rows, two of them with Sides `All`, all covered by the opening-squad loop, and a
solo survivor on each keeps five distant rows; `FORT-PLAYER-ROWS`, `FORT-POCKETS`, `SKYBRIDGE-PLAYER-ROWS` and
`SKYBRIDGE-POCKETS` are the same pins for Fort and Skybridge, without corridor probes), `CHOPSHOP-GRID` (the same minimum is 1 to 4,
the evidence of the PitFireTeam refusal beside `CHOPSHOP-YARD-CENTER`; today 3) and
`EXIT-NAMES` (`ArenaTeamBoxCatalog`'s `BoothExits` equal the installed `exits[].Name`
of each of the nine ported maps as a set, in its own loop over the nine formations
because Bowl has no row in the mode matrix; only this pin notices a rename on
ArenaMapPort's side). `SPAWN-ROWS-ZONE` says that the Bot rows of the six maps lie
in one zone (the grid and the evidence pins read it), and `DATA-FILE` names a
missing installed file of any other map. Three faults raise the 25 m floor to 30 m (dies at
`EQUATOR-GRID`) and rename an Iceberg and a Bowl exit literal (both die at
`EXIT-NAMES`); the three newest give Block a refusal Chop Shop's rule would (PFT Tactical,
dies at `PFT-FULL`) or a solo Tactical refusal (dies at `FULL-MAP`) and rename its exit literal
(dies at `EXIT-NAMES`); the same three faults exist for Fort and Skybridge; the harness
project takes the production team-box catalogue and selector through
`ProductionTeamBoxCatalogSource` and `ProductionBurstSelectorSource` for them.

This is database/rule evidence, not NavMesh, physics or live round acceptance.
