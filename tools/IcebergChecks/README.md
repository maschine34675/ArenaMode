# IcebergChecks

`Verify.ps1` runs the Iceberg integration checks against the installed ArenaMapPort data
(`user/mods/ArenaMapPort/db/arena_iceberg/base.json`, 4 Player and 17 Bot rows since ArenaMapPort 2026-11-12, 9 before), the filtered
Iceberg xunit classes; it fails loudly when the installed MapPort
build ships no `arena_iceberg`. Contract: `docs/reviews/ICEBERG-INTEGRATION-20261031.md`.

Since 2026-12-12 neither this harness nor `tools/IcebergTeamBoxChecks` reruns another registered step.
The console programs this one repeated (`NativeMenuChecks`, `AreaConfigChecks`, `AreaMapPreviewChecks`, `ParticipantMenuChecks`,
`PftPortedMapChecks`, `PortedCoverChecks`, `ArenaLightingChecks`, `SpawnShieldScopeChecks`,
`ArenaExtractionChecks`, `ArenaPickupChecks`), the PFT compiled faults of the ported maps (`tools/AirPitChecks/NegativeControls.ps1`, the same fourteen
faults for every map) and what the team-box sibling repeated
(`EquatorTeamSpawnChecks`, `SpawnGateChecks`, `MapModeAdmissionChecks`, `TeamDeathmatchRuntimeChecks`,
several of the programs above and the Release builds) are registered steps or parts of them: a pass runs them as steps of their own (EquatorMapChecks and a few other steps not changed here still
repeat some of them), and `-ChangedSince` selects each by its own sources. A check of the map by hand
through `-Harness` names them next to these two (the list is in `docs/TRAPS.md`, "A registered step does not
rerun another registered step").

## Native scenarios (gpu-run)

`scenarios/iceberg-dm.json`, `scenarios/iceberg-tdm.json` and `scenarios/iceberg-pmc.json`
are the gpu-run scenarios of the GPU-2 cycle of 31.10.2026
(`docs/reports/2026-10/GPU-ICEBERG-20261031.md`). Run them from `../UiBridge/tools/gpu-run`
with `node gpu-run.mjs scenario <file> --host host2 --out <dir>`; the Team DM file takes
`--param participants=20 --param "formationLine=Team DM formation ready: 10v10"` for the
10v10 run. They need gpu-run with the "Mode description" readback (UiBridge `1f0a7ae` or
later) and an installed ArenaMapPort build that ships `arena_iceberg`. Domination and Tactical (admitted solo and with a
PitFireTeam squad since 2026-11-13; it was refused until then) are single `gpu-run raid --mode <mode> --map-from-menu --map ICEBERG`
calls; the report quotes the expected outcome of each.
