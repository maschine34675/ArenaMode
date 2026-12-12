# Fort and Skybridge Arena integration

Date: 2026-11-29, branch `feature/fort-skybridge` (worktree `D:/SPT41/Development/ArenaMode-fort-skybridge`) from
`master` `60cbe74e`; committed on the branch (first commit `f515c3ca`); merged into `master` as `d17c06d9` on 2026-11-29 (the owner's word), pushed; part of release 0.8.0. This adds two optional ArenaMapPort
locations the way Block was added on 21 November ([contract](BLOCK-INTEGRATION-20261121.md)), after Chop Shop
([contract](CHOP-SHOP-INTEGRATION-20261112.md)) and Iceberg ([contract](ICEBERG-INTEGRATION-20261031.md)):

| Player-facing name | MapPort location id | Catalogue members | Formation |
|---|---|---|---|
| **Fort** | `arena_prison` (MapPort's stem `prison`) | `PrisonId`, `IsPrison` | `ArenaTeamBoxCatalog.Prison`, "USEC north / BEAR south" |
| **Skybridge** | `arena_railwaystation` (stem `railwaystation`) | `RailwayStationId`, `IsRailwayStation` | `ArenaTeamBoxCatalog.RailwayStation`, "USEC east / BEAR west" |

ArenaMode neither distributes nor changes either map. The location ids are MapPort's and fixed. The player-facing names
are MapPort's locale names ("Arena: Fort", "Arena: Skybridge"; MapPort's tiles read "ARENA: FORT" and "ARENA:
SKYBRIDGE"; Arena's own location row calls the second one "SkyBridge"). The C# members for Fort follow MapPort's stem
(`Prison`), the tests, harnesses and log labels follow the player-facing names (`FortMapTests`, `tools/FortChecks`,
`FORT-GRID`, ...), as Block's do.

**Status in one line.** Admission, team boxes and Domination for both maps are implemented and were first checked offline
(the xunit suite and the verification runner over 113 selected steps, see "Verification"); native acceptance then ran on
SPT-GPU-2 on 2026-11-29, once ArenaMapPort had finished both maps: thirteen scenarios passed (see "Native acceptance
(2026-11-29)" and [the report](../reports/2026-11/GPU-FORT-SKYBRIDGE-20261129.md)). The text of this document outside that
section was written before the run and says "native" where it means the plan. Every decision under "Decisions" is the
lead's; the owner confirmed them on 2026-11-29 after the native report ("Entscheidungen passen").

**MapPort requirement and detection.** Both maps exist only in an ArenaMapPort build that ships `arena_prison` and
`arena_railwaystation`. Today that is MapPort's unreleased branch `feature/v1.0.0`: its `HEAD` was `8b6b6ff` (2026-11-29
10:35) when the surveys were made, and the build installed on this machine reports client `0.7.0+3d72619` and server
`0.7.0+430c2e6`, the version string of the published ArenaMapPort 0.7.0, which ships neither map. The installed
`db/arena_prison/base.json` (written 2026-11-28 18:29) and `db/arena_railwaystation/base.json` (2026-11-28 18:43) are
byte-identical to MapPort's repository copies (surveys, `cmp`). MapPort's working tree was no longer clean when the
surveys were checked: an area-light feature was being edited (`ArenaMapDescriptor.cs`, several map sidecars, build and
validation scripts). The check found that diff touches no Fort or Skybridge spawn, gate, exit, bound or row datum, so
the data below did not move since MapPort's commits `d451188` (Fort) and `1af5a1a` (Skybridge); it does show that the
work on the maps is still going on. ArenaMode therefore detects the maps by an enabled live location with the exact
id (server: `ArenaOptionalMapPolicy` on every client-settings request; client: the MapPort plugin identity), **never by
version**. Without such a build neither map is offered. **Announcement rule:** `README.md`,
`docs/FORGE-DESCRIPTION.md` and `assets/arena-whitelist.json` stay untouched, and no ArenaMode release may announce the
maps, until an ArenaMapPort release (MapPort's plan calls it 1.0.0; the number and the form are the owner's) ships them
under a new version number. This document is a record of work on two unreleased maps, not an announcement.

## Admission

- Catalogue (`ArenaMapCatalog.cs`): `PrisonId = "arena_prison"`, `RailwayStationId = "arena_railwaystation"`,
  `IsPrison`, `IsRailwayStation`, both in `CanonicalOptionalMapId` and `AnyMapAvailable`. Unknown spellings stay
  unsupported; the xunit classes accept `ARENA_PRISON` and `ARENA_RAILWAYSTATION` and keep look-alikes out. Because the
  constants end in `Id`, the Amand's Graphics check, which counts the catalogue's id constants, now counts fourteen
  (twelve before; `tools/AmandsGraphicsSceneChecks` pins it).
- Modes: Deathmatch, Gun Game, Team DM (the team boxes below), Domination (two points each), Zombies solo and with a
  PitFireTeam squad, Tactical solo and with a PitFireTeam squad. **No mode is refused and the picker shows no hint.**
  Domination with a PitFireTeam squad keeps the generic refusal text. Both ids are appended to the explicit whole-map
  Domination list in `ArenaAreaCatalog.TryResolve` (Fort, then Skybridge, after Block), so a future port is still never
  admitted by default. The comment there names `FORT-GRID` and `SKYBRIDGE-GRID`; if either grid comes out below five
  usable rows, the PitFireTeam decision is to be re-taken, not the number re-pinned.
- Participants: default **eight** for both (`ArenaParticipantPolicy.DefaultTotal`, the group of Bay5, Air Pit, Bowl,
  Iceberg and Block). Ranges stay generic: 2-24 solo, 4-20 through the boxes (`MaximumFor`).
- Server defaults (`ArenaModeConfig.Maps`): `BotZone_Main`, `BotMax 8`, `MaxBotPerZone 8`, `BurstMinAliveBots 4` for
  both ids, as for every port. `ArenaOptionalMapPolicy.ClientConfigJson` removes each map from the client view when its
  live location is not available.
- Presentation: gold **FORT** and **SKYBRIDGE** labels (`ArenaPortedMapPresentation.DisplayName`) at MapPort's own
  marker positions (Fort 234/731, Skybridge 867/300); there is no `_reposition` entry. The label position was not looked
  at on a screen (seen on 2026-11-29: legible and overlapping nothing; see the native acceptance table, item 6); MapPort's Skybridge marker is a default the owner has not seen. Server time, no relabel
  (`UsesServerTime` is true for both in MapPort's descriptors).
- Pickups (`ArenaPickupMapLayout.Supports`, built only from the current raid's Bot/BotPmc rows), phase lighting
  (`ArenaLightingPolicy.SupportsMap`) and both PitFireTeam coverless adapters (`PitFireTeamPortedMapSpawns`,
  `PitFireTeamPortedMapCombat`) list both ids as new last links after `arena_yard`. The yard link in those two chains is
  therefore no longer the last one; the old Block faults in `tools/AirPitChecks/NegativeControls.ps1` still compile and
  match, and four new compiled faults cover the new links (the Skybridge link is the one that ends in the closing
  parentheses).
- Text: the F12 `General/Maps` description, the upgrade log line and the Tactical `Objective` description name Fort and
  Skybridge (`Settings.cs`).
- Crowd, monitors and extraction isolation need no ArenaMode change (Block's decision 19 applies): both maps are
  crowdless in MapPort (no spectator reactions), MapPort ships 12 monitors for Fort and 15 for Skybridge, and
  `ArenaExtractionIsolation` matches exits by object and exit name. Both maps have a DynamicMaps overview pack in
  MapPort (Block has none); whether ArenaMode's Domination overlay draws on it is not checked.

## Migration

Optional-map revision **8**, one revision for both maps (the lead's decision 3). New `YardDefaultClientAllowlist` =
the former `DefaultClientAllowlist` (the exact Block default); `DefaultClientAllowlist` = that plus `arena_prison` and
`arena_railwaystation`.

| Saved list | Revision | Result |
|---|---|---|
| Exact Block default (all seven ports) | < 8 | gains Fort and Skybridge, both together |
| Exact Block default | 8 or later | unchanged (Fort and Skybridge removed by the user) |
| Exact Chop Shop default (six ports) | < 7 | gains Block, Fort and Skybridge |
| Exact Chop Shop default | 7 or later | unchanged (Block removed by the user, so none of the three is added) |
| Exact Iceberg default | < 6 | gains Chop Shop, Block, Fort and Skybridge |
| Exact Iceberg default | 6 or later | unchanged (Chop Shop was removed) |
| Exact Bowl / AirPit default | < 5 / < 4 | gain everything up to Skybridge |
| Exact Bowl / AirPit default | 5 / 4 or later | unchanged (Iceberg / Bowl was removed) |
| Exact Bay5 / Equator / native defaults | their old cutoffs (< 3 / < 2 / <= 0) | gain everything up to Skybridge |
| Custom lists, including a Block default plus only one of the two new maps; disabled entries; per-map tuning | any | user-owned, unchanged |
| Malformed or future revision marker | - | Server: a malformed marker reads as the highest revision (`int.MaxValue`), so nothing is added and a removed map stays removed. Client: the marker is a typed BepInEx entry; a future revision (above 8) skips the migration, and a value that does not parse falls back to the entry's default 0, the same reading as for Block |

`ArenaMapCatalog.UpgradeOptionalClientAllowlist` has the exact Block default as its first alternative. **The exact Chop
Shop alternative now carries a `revision < 7` guard**: without it a Chop Shop default at revision 7 (Block removed)
would match the first condition and regain Block, Fort and Skybridge. The server's `ConfigStore` mirrors the table
(`yardDefault = revision < 8 && ExactMapSet(YardDefaultClientAllowlist)`; for each of the two new ids the default row is
dropped when the saved list lacks the map and none of the native, Equator, Bay5, AirPit, Bowl, Iceberg, Chop Shop or
Block default flags applies) and records revision 8. Removing a new map after the upgrade survives the next repair and
a real `ConfigStore.Reload` (`FortMapTests.RealReloadPersistsFortAndHonorsItsRemovalOnNextReload`, the Skybridge twin,
and `BlockMapTests.ExactBlockDefaultGainsFortAndSkybridgeTogether`). The client binds the same policy through the real
BepInEx `Settings.Init` (`tools/AreaConfigChecks`: new rows `fort-skybridge-release` (Block default at 7 gains both),
`fort-skybridge-removed` (Block default at 8 stays); `block-release` now means a gain of three maps; `future-version`
moved from revision 8 to 9). **None of this was read back on an installed configuration**: nothing that knows the maps
was installed.

## Team boxes

The pockets are the maps' authored TeamFight bounds (`SPAWNS/SPAWN_BOUND_*` in the TeamFight design scenes of
MapPort's packages `prison-native-v2` and `railwaystation-native-v2`; sidecars `tools/maps/prison.modes.json` and
`railwaystation.modes.json`). Each formation adds twenty private records
(`arena-prison-tdm-v1-north-01..10` USEC and `south-01..10` BEAR; `arena-railwaystation-tdm-v1-east-01..10` USEC and
`west-01..10` BEAR; infiltration `ArenaPrison` and `ArenaRailwayStation`, `BotZone_Main`, core 0) only to the protected
raid clone, USEC first, with the authored X, Y, Z and yaw in sidecar order. Marker `(n)` is point `n - 4`; markers run
5..14 on both maps. The side assignment follows MapPort's Player rows: Fort USEC is the north pocket (`Usec house`
markers, `SPAWN_BOUND_DEFENCE`), BEAR the south pocket (`Bear house`, `SPAWN_BOUND_FIGHTER`); Skybridge USEC is the east
pocket (`Usec house`), BEAR the west pocket (`Bear house`). MapPort's sidecar calls the Skybridge west pocket "north"
and the east pocket "south" (a pocket split by mean z, 1.7 m apart); the pockets are 135 m apart along x, and the names
here are east and west. No installed row starts with either record prefix.

Installed Player rows (`db/<id>/base.json`, identical to the repository copies), classified by the box that contains
them, not by their Sides (two rows per map have Sides "All"):

| Fort row | Position | Pocket | Skybridge row | Position | Pocket |
|---|---|---|---|---|---|
| `arena_prison-player-all` [All] | (1.58, 4.11, -3.67) | north USEC | `arena_railwaystation-player-all` [All] | (72.91, -0.56, -2.85) | east USEC |
| `arena_prison-player-usec` [Usec] | (2.94, 4.14, -5.7) | north USEC | `arena_railwaystation-player-usec` [Usec] | (75.09, -0.56, -5.54) | east USEC |
| `arena_prison-player-bear` [Bear] | (-4.65, -0.46, -104.34) | south BEAR | `arena_railwaystation-player-bear` [Bear] | (-58.73, 0.53, -7.28) | west BEAR |
| `arena_prison-player-south-all` [All] | (-0.9, -0.46, -107.86) | south BEAR | `arena_railwaystation-player-north-all` [All] | (-62.38, 0.54, -2.96) | west BEAR |

### Fort interiors

Each horizontal face is the authored bound inset by the 0.35 m capsule radius `FloorAndClear` uses, rounded to three
decimals, except where a gate face is used. The y values: authored, or cut as stated.

North (USEC): `SPAWN_BOUND_DEFENCE`, centre (1.9509, 6.2753, 0.6548), size 13.0538 x 7.9432 x 16.7024, yaw 179.9999 (a
180 degree flip 0.0001 degrees from exact, treated as world-aligned like Iceberg's), so the world bound is
x -4.5760 .. 8.4778, y 2.3037 .. 10.2469, z -7.6964 .. 9.0060. Catalogue:
`new Bounds(-4.226f, 8.128f, 2.3037f, 6.5f, -6.598f, 8.656f)`.

| Face | Authored bound (world) | Used | Reason |
|---|---|---|---|
| x min | -4.5760 | -4.226 | authored, inset 0.35 (-4.2260) |
| x max | 8.4778 | 8.128 | authored, inset 0.35 (exact 8.1278; the literal is 0.0002 m outward) |
| z min (gate side) | -7.6964 | **-6.598** | gate clip: the portcullis `DOORS/SPAWN_GATE_DEF` has its pocket-side face at z -6.948, and the face is that + 0.35 |
| z max | 9.0060 | 8.656 | authored, inset 0.35 (8.6560) |
| y min | 2.3037 | 2.3037 | authored |
| y max | 10.2469 | **6.5** | cut, see "Fort heights" |

Why the gate clip. The closed portcullis stands at world z -7.015 .. -6.987 (closing cube, x -1.004 .. 5.123, y 4.189 ..
9.580); the pocket is on its +z side. The authored z min lies 0.681 m past the gate's outer face and 1.098 m past
the face the rule gives (the inset face -7.3464 lies 0.331 m past the outer face, 0.748 m past the clip). Left unclipped,
the box would include about 2 m2 of open yard south of the gate. The portcullis is axis-aligned. The smallest marker
margin to the clipped face is `Usec house (9)` (north-05), 0.903 m.

South (BEAR): `SPAWN_BOUND_FIGHTER`, centre (-9.0134, 0.6316, -103.4461), size 20.9424 x 11.1386 x 33.8347, **yaw
285.2254**: the bound is rotated. Local x axis in world (0.2626, 0.9649), local z axis (-0.9649, 0.2626); footprint 708.6
m2 (its world AABB would be 1,109.9 m2, 57 percent more). It is an oriented `Bounds` as Bowl's:
`new Bounds(-10.1212f, 10.1212f, -4.9377f, 2.5f, -16.56735f, 16.56735f, -9.0134f, -103.4461f, 285.2254f)` (origin x, z,
yaw), local half sizes size / 2 - 0.35: 10.1212 and 16.56735. y: authored bottom -4.9377, top **2.5**, see "Fort
heights".

**The south box has no gate clip, on purpose.** `Bounds` can express a rotated box or a world-aligned one, not a rotated
box with a world-aligned cut. The gate leaf `DOORS/Tower_spawn_gate` is itself not axis-aligned (root euler -90, -8.72, 0:
its collider is yawed 8.72 degrees, so its pocket-side face runs from z -95.533 at x -8.88 to z -94.602 at x -2.81), so
no single world z is "the leaf face". Offline, the sealed tower room is the main component's 182.0 m2 and 38.2 m2 of yard
floor (x -21.30 .. -3.60, z -95.60 .. -90.00) lie inside the oriented box in front of the gate (survey; the check
reproduces the sum 43.7 m2 including 5.5 m2 of pocket floor a clip at z -95.883 would also cut). Those 38.2 m2 cannot lie
on a complete local path while the gate is held (MapPort's host run: "every probed gate sealed (2 probed)"), so they
cannot give a formation point a complete path; they remove pickup seeds there. The measured reach of the box in front of
the gate is small at the leaf itself (2.9 m to 0.1 m past it; the 6.6 m of the AABB corner lies 14 m west of the gate).
This is the lead's decision 12 and a native check item. A west-end clip at -95.883 would be 0.35 m from the leaf at its
west end and 1.28 m at its east end, and was not used.

### Fort heights

- North y max 6.5: the pocket floor is 4.15 .. 4.55 on the built mesh (markers 4.1083 .. 4.1793). Separate, unconnected
  ledges stand at y 6.90 .. 7.05 and a deck at 9.85 over the pocket. 6.5 is 1.95 m above the highest pocket floor, 0.40 m
  below the ledges, and above a standing body on `Usec house (7)` (4.179 + 1.8 = 5.98). The alternative cut 9.2 would
  leave the ledges inside as unreachable islands. Lower islands at y 2.31 .. 3.95 stay inside the authored bottom as
  unconnected surfaces.
- South y max 2.5: the room floor is -1.60 .. 0.70 with the floor mass at -0.50 .. -0.40 (markers -0.4587 .. -0.4457);
  decks over the room stand at 3.35 .. 4.87 (136.1, 24.3 and 18.3 m2) and higher ones at 4.05 .. 5.95. 2.5 is 2.1 m above
  the highest main-component surface (0.4), 0.85 m below the 3.35 deck, and above a standing body (1.35 above the room
  floor). The authored bottom stays.
- **Marker heights are the authored ones; no Block-style substitution.** Offline collision floors (rays through every
  mesh collider of the four scenes): the largest amount a floor stands above a marker is 0.0067 m (north-01), the largest
  a marker stands above its floor is 0.064 m (`Usec house (7)`), against `FloorAndClear`'s limits of 0.10 m (capsule
  bottom above the point) and 0.15 m (floor ray). No collider stands within 0.10 .. 2.4 m above any marker, donor or
  Player row. North y values run 4.1083 .. 4.1793, south -0.4587 .. -0.4457.
- **Known native risk, not pre-empted: `Bear house (7)` (south-03) and `Bear house (12)` (south-08).** MapPort's own mesh
  check puts the built NavMesh 0.31 m and 0.16 m above the authored y there (clearances 0.68 and 0.98 m). `Connected`
  allows 0.3 m vertically; the check's own sampling puts `(7)` right at the limit (dy +0.30) and `(12)` at +0.16. A start
  needs 10 of 10 safe connected places per side at 10v10. The first native Team DM start decides; a refusal
  `Fort team-box capacity: USEC|BEAR x/10 safe connected places` would be the Block signal for a wrong height, and the
  fix would be a measured floor in the catalogue, not a looser `FloorAndClear`. A proposed height near -0.32 for `(7)`
  is arithmetic only (floor ray |-0.458 - (-0.32)| = 0.138 < 0.15; `Connected` 0.13 < 0.3).
- Marker margins pinned in `FortTeamSpawnTests.SmallestMarkerMarginToItsOwnBoxIsPinned`, computed from the literals:
  north 0.903 m (horizontal, the gate clip, from `Usec house (9)`) and 1.8046 m vertically; south 2.9457 m (vertical, the
  top cut above `Bear house (7)`) and 3.3677 m horizontally, in the oriented box's local axes.
- The north pocket is a 7 m wide corridor of about 67 m2 on the built mesh (Arena's own mesh 46.4 m2); the south pocket is
  a room of about 182 m2 (survey reading; the check measured 175.6 m2 behind the gate). Ten players in the north pocket are the densest formation of any port (survey inference); the 10v10
  start there is the case to test first. Only the built mesh the surveys read holds all twenty markers; the installed
  NavMesh and scene bundles are encrypted containers the surveys could not read, so every mesh reading is unverified
  against them.

### Skybridge interiors

All four faces except the gate faces are the authored bound inset 0.35 m, rounded to three decimals; y is authored and
**no cut is needed** (no separate walkable deck lies inside either band).

West (BEAR), `SPAWN_BOUND_FIGHTER (1)`, centre (-58.396, 2.4817, -3.9713), size 18.6286 x 5.5884 x 21.1593, yaw 0, so the
world bound is x -67.7104 .. -49.0817, y -0.3125 .. 5.2759, z -14.5509 .. 6.6084.
`new Bounds(-67.360f, -49.560f, -0.3125f, 5.2759f, -14.201f, 6.258f)`.

| Face | Authored bound | Used | Reason |
|---|---|---|---|
| x min | -67.7104 | -67.360 | authored, inset 0.35 (-67.3604) |
| x max (gate side) | -49.0817 | **-49.560** | gate clip: sliding-door leaf pocket-side face -49.210, minus 0.35 (the inset alone would be -49.432) |
| z min | -14.5509 | -14.201 | authored, inset 0.35 (-14.2009) |
| z max | 6.6084 | 6.258 | authored, inset 0.35 (6.2584) |
| y min / max | -0.3125 / 5.2759 | -0.3125 / 5.2759 | authored band |

East (USEC), `SPAWN_BOUND_FIGHTER`, centre (76.0205, 0.8517, -7.3035), size 14.827 x 5.5884 x 14.0423, **yaw 90**
(rotation `[0, 0.7071, 0, 0.7071]`): a rotation by 90 degrees maps the box onto an exact world-aligned box, so no origin
or yaw is needed; the world bound is x 68.9993 .. 83.0416, y -1.9425 .. 3.6459, z -14.7170 .. 0.1100.
`new Bounds(69.821f, 82.692f, -1.9425f, 3.6459f, -14.367f, -0.240f)`.

| Face | Authored bound | Used | Reason |
|---|---|---|---|
| x min (gate side) | 68.9993 | **69.821** | gate clip: leaf pocket-side face 69.471 + 0.35 (the inset alone, 69.349, lies on the hall side of the closed leaf, whose hall-side face is 69.439) |
| x max | 83.0416 | 82.692 | authored, inset 0.35 (82.6916) |
| z min | -14.7170 | -14.367 | authored, inset 0.35 |
| z max | 0.1100 | -0.240 | authored, inset 0.35 (-0.2400) |
| y min / max | -1.9425 / 3.6459 | -1.9425 / 3.6459 | authored band |

The gate clip: each pocket is a sealed room behind two sliding doors (west gates (1) and (2) at x -49.16, east (3) and (4)
at x 69.49; two leaves each, 0.031 m thick). The authored west bound reaches 0.128 m past its leaf's pocket-side face
(into the frame), the east bound 0.472 m. The other faces stand 1.4 .. 2.6 m (frames) and 2.9 .. 4.0 m (leaves) from
the bounds' z faces, so no gate sits in a z end. The authored bounds also reach past the rooms' walls (west about 1.4
m behind the storefront at x -66.0, east 1.3 .. 1.6 m behind the east wall); the strip between wall and face cannot lead
out of the sealed room, so a held path corner there counts as inside.

**West x max is the one face to measure first.** MapPort's own sealed-room model (region model, closed gates, port
colliders; not the built mesh with the real carvers) puts the west mesh edge at x -49.55, which lies 0.010 m outside
the clipped face -49.560: a held path corner there would count as outside, the Block trap in miniature (Block's 0.026 m
was settled natively and held). The east model edge 69.85 is 0.029 m inside 69.821. Whether the held mesh really reaches
-49.55 needs the native hold.

### Skybridge heights

- Authored band 5.5884 m tall in both pockets, no cut. West: the only layer-18 floor is the hall floor at y 0.534
  (Arena NavMesh 0.553); the hall ceiling underside is 10.18 .. 10.47 m; benches at y 4.51 / 4.54 along the long walls
  are not walkable on Arena's mesh. East: floor -0.5577 (NavMesh -0.53 .. -0.50); the ceiling underside is 4.3058
  almost everywhere (0.660 m above the band top) and 3.2328 in the south-west strip at z about -13.5, where the band top
  lies 0.41 m inside the ceiling slab (a ceiling, not a floor, so no cut). The built mesh has a separate 252.2 m2 roof
  component at y 7.82 (x 69.3 .. 86.0, z -8.4 .. 6.7) directly above the east pocket, 4.2 m above the band top, so the
  authored band excludes it.
- **No Block floor trap, offline.** West markers stand +0.0002 .. +0.0082 m above the floor, two (`Bear house (13)` and
  `(14)`) 0.0068 m below it; all ten east markers stand 0.0050 m below the floor. The largest "floor above the point" is
  0.0068 m. No collider touches the 0.10 .. 1.80 m capsule box at any of the twenty markers (the survey's own triangle
  test, not `FloorAndClear`). Heights are the authored ones: west y 0.5273 .. 0.5423, east all -0.5627.
- Marker margins pinned (`SkybridgeTeamSpawnTests.SmallestMarkerMarginToItsOwnBoxIsPinned`): east 1.3798 m vertically
  (the floor above the box bottom) and 1.6079 m horizontally (`Usec house (12)` from the z max face); west 0.8398 m
  vertically and 3.2798 m horizontally (`Bear house (12)` from the x min face). No marker is near a clipped gate face
  (nearest 5.695 m west, 3.094 m east).
- Both pockets lie below the hall floor (y 1.43): the east pocket about 2 m below it. The built-mesh clearance of the
  weakest markers is 0.88 m (east `Usec house (6)`) and 1.23 .. 1.53 m (west (8), (12), (13)).

### Donor, destination, anchors, exits

| | Fort | Skybridge |
|---|---|---|
| Donor and outside destination | installed `arena_prison-bot-core-01` (5.45, 4.14, -45.82) | installed `arena_railwaystation-bot-core-04` (-0.9, 1.43, 30.44) |
| Row fields (exact floats pinned) | `BotZone_Main`, categories Bot/BotPmc, core 0, delay 4, collider `SpawnSphereParams` radius 25, infiltration "", Sides [Savage] | the same |
| Why | one of Arena's own AI core points; the largest built-mesh edge clearance of the 20 rows (3.22 m; Block's donor had 5.23); floor 4.126 under it; inside neither box; 7.9 m from A | an unmoved native core point on the hall level, inside neither box (53.75 m from the west authored bound, 76.20 m from the east authored bound), the most evenly placed of the hall-level rows; clearance 2.74 m |
| Runner-ups the surveys name | `core-10` (-19.52, 2.18, -37.16), `core-08` (-45.68, 2.04, -42.96) | `core-02` (-42.04, 1.43, 12.9), `core-08` (13.57, 6.02, -25.72) |
| USEC anchor | `north-05` (index 4, `Usec house (9)`, MapPort `player-usec`) | `east-05` (index 4, `Usec house (9)`, `player-usec`) |
| BEAR anchor | `south-02` (index 11, `Bear house (6)`, `player-bear`) | `west-03` (index 12, `Bear house (7)`, `player-bear`) |
| MapPort's "All" rows | `Usec house (5)` (north-01), `Bear house (9)` (south-05) | `Usec house (10)` (east-06), `Bear house (9)` (west-05) |
| `BoothExits` (USEC first) | "Fort North Gate", "Fort South Gate" | "Skybridge East Gate", "Skybridge West Gate" |

The donor rows are pinned by id and exact floats; MapPort's rows freeze at its publication and neither map's donor is
chosen by MapPort ("ArenaMode's entry and pin are the user's", `PENDING_DONOR_MAPS` holds both), so a later row change
fails `FortTeamSpawnTests`, `SkybridgeTeamSpawnTests`, `FortTeamBoxChecks` and `SkybridgeTeamBoxChecks`. The test for the
installed files compares the anchors with the installed Player rows within 0.006 m (MapPort rounds those to 0.01).
Donor choice for Skybridge is a judgment: Block's clearance rule would pick `core-07` or `core-02`, but both stand in
front of one pocket's gate (a short or trivial path for one team). The runtime anchor check needs `FloorAndClear`, a
NavMesh sample within 0.4 m and at most 0.3 m horizontally and vertically from the anchor.

Exits (data only; `ArenaExtractionIsolation` matches by object and exit name; all `Individual`, 8 s, chance 100, box 4 x 3
x 4 m): Fort North Gate (1.45, 4.17, 1.15), box x -0.55 .. 3.45, z -0.85 .. 3.15, inside the north pocket, **contains
`Usec house (10)` and `(11)` (north-06, north-07)**; Fort South Gate (-12.5, -0.42, -99.95), box x -14.5 .. -10.5,
z -101.95 .. -97.95, inside the oriented south box, contains no marker (`Bear house (12)` is 0.146 m outside). Skybridge
West Gate (-57.0, 0.55, -2.5), box x -59 .. -55, z -4.5 .. -0.5, contains `Bear house (6)` (west-02); Skybridge East Gate
(78.5, -0.53, -10.5), box x 76.5 .. 80.5, z -12.5 .. -8.5, contains `Usec house (5)` (east-01). The exit positions are
MapPort's sidecar values; `base.json` has no exit positions. Whether standing on a formation point inside an exit box
extracts in an Arena raid was not run on Block either.

## Gates

Fort: `opened_barriers` and `start_gates` are `DOORS/SPAWN_GATE_DEF` (north portcullis, local y -3.692 -> -1.290, a rise
of 2.402 m, **2.1 s linear**) and `DOORS/Tower_spawn_gate` (south gate, local y -8.300 -> -6.400, a rise of 1.900 m,
**2.0 s linear**, yawed 8.72 degrees); `held_gates` is empty, so nothing stays closed after a release. Skybridge: the
same two lists hold `DOORS/Sliding_Doors (1)` .. `(4)`; each gate has two leaves sliding local -0.993 and +0.993 m (the
world slide is 1.058 m at gates (1) and (2), whose scale is 1.0653), **2.0 s linear**, eight leaves in all. MapPort's
default drive scale is 0.5 (so about half those times) and its maximum 1.0. Open lanes: Fort north 2.38 m of clearance,
**Fort south 1.88 .. 1.94 m** (capsule top 1.8 m, so path corners under it pass by 0.08 .. 0.14 m, "the tightest number
of the map" in MapPort's record); Skybridge lanes 2.116 m (west) and 1.986 m (east), offline arithmetic from the leaf
positions. MapPort's host runs (ArenaMode absent): Fort drove both parts open in 1.1 s at scale 0.5 and walked the 114.4
m between the two Player rows after the release; Skybridge drove eight parts in 1.0 s, every probed gate sealed during a
25 s hold and open afterwards, and walked its two Player rows joined (146.2 m, 31.2 s). The south gates of Skybridge,
(3) and (4), have not been walked by a bot there.

`MinimumGateOpeningSeconds` is 0 (every MapPort build that ships the maps exposes `GatesOpen`/`GatesOpened`) and
`GateOpeningTimeoutSeconds` is the ordinary **10 s** for both: no new branch in `ArenaTeamBoxCatalog`, only an extended
comment. The longest drive is 2.1 s at scale 1.0; the match flow polls once a second, so ten seconds leave several polls
(Chop Shop and Block needed 15 s because their drive is 8 s). The completion contract still requires `GatesOpen` and all
twenty complete outside paths with floor and capsule checks before combat. `tools/SpawnGateChecks` holds a Fort and a
Skybridge opening (no abort at 9.99 s with `realtimeSinceStartup` 300, fail closed at 10 s, live at 2.5 s with complete
paths, one release only); it passed in the runner pass. The bot spawn shield and the 20-participant cap follow from
`ArenaTeamBoxCatalog.Applies`. Bot rows near a gate: Skybridge `core-01` (4.55 m from the west authored bound, 4.41 m from gate (2))
and `core-07` (5.77 m from the east authored bound); a bot born there stands in front of a pocket gate (native check item).

## Domination

Two points each, like Air Pit, Bowl and Block (`DominationMapLayout.Fort`, `.Skybridge`, point ids "A" and "B", menu
text "Hold 2 points"). X and Z are the light roots' own; the height of each point is the collider floor under its
root, kept in one named constant per point (the one place to change after the native projection run). The shared
projection (`SamplePosition` within 0.75 m, |dy| <= 0.5, support ray, capsule clearance) is not loosened, X/Z are not
moved and no relocation is added, so a refused point keeps aborting the protected match.

| Point | Object (scene design stuff) | Light root | Floor used | Constant |
|---|---|---|---|---|
| Fort A | `CAPTURE_POINT/PRISON_CAPTURE_POINT_LIGHT` | (1.1455, 3.9562, -52.4013) | (1.1455, **4.126**, -52.4013), `Prison_castle_01_indoor` | `FortControlPointAY` |
| Fort B | `PRISON_CAPTURE_POINT_LIGHT (1)` | (-36.2265, 1.6662, -55.9183) | (-36.2265, **2.052**, -55.9183), `Canteen_indoor_02` (a ballistic copy at 2.069) | `FortControlPointBY` |
| Skybridge A | `CAPTURE_POINT/YARD_CAPTURE_POINT_LIGHT_02` | (9.6025, 1.3962, 20.0387) | (9.6025, **1.40**, 20.0387), `Passenger_platform` | `SkybridgeControlPointAY` |
| Skybridge B | `YARD_CAPTURE_POINT_LIGHT_02 (1)` | (8.5455, 5.8362, -23.4783) | (8.5455, **6.0003**, -23.4783), `Railway_Station_Waiting_Louge` | `SkybridgeControlPointBY` |

(Skybridge's objects keep the Block map's `YARD_` prefix.) **Why the floor and not the root.** Fort's roots lie 0.170 m
(A) and 0.386 m (B) below their floors; the projection allows |dy| <= 0.5, so with the root height B would have 0.07 m
of margin (the check: dy 0.434 from the root y to the built mesh, 0.19 for A). Skybridge A's root is 0.004 m under its
floor, B's 0.164 m under it, and the check found that at B's root height the 0.10 .. 1.80 m clearance capsule box would
intersect the waiting-lounge floor collider (top 6.0003), the Block failure pattern; this matters only if the point were
tested unprojected. Block kept the root height and was projected by +0.042 m; here the lead chose the floor from the
start, so a native "Domination points verified" line is the check, **Skybridge B first**.

**Why not the centroids.** Both sidecar `capture_point` values are the centroid of the two lights. Fort's, (-17.5405,
2.8112, -54.1598), is 18.7 m from each light inside a building, with no floor under it (nearest built-mesh sample about
1.7 .. 1.9 m away). Skybridge's, (9.074, 3.6162, -1.7198), hangs between the floors 1.43 and 6.0 (5.05 m from the nearest
Arena polygon). Fort has no `Capture_Zone` object (`capture_zones []`); Skybridge's `Capture_Zone` root (-186.1073,
18.0384, -23.5941) carries Air Pit's numbers. Each light has its own pair of ring decals (Fort A 7.99 m and 4.28 m wide,
B 7.11 m and 4.28 m; Skybridge A 7.01 m and 4.29 m, B 8.79 m and 5.51 m; the decal centres lie 0.03 .. 0.56 m from the
roots in x/z). Distances A to B: Fort 37.54 m horizontal, Skybridge 43.52 m in z (43.76 m in 3D between the light roots,
which are 4.44 m apart in height; the floors under them are 4.60 m apart).

**The 6 m pickup rows.** The existing rule removes Bot rows within 6 m of a point as pickup seeds. Fort A has two:
`core-02` (0.62, 8.07, -52.6), 0.56 m away horizontally but 3.94 m above A on the catwalk deck, and `core-07` (2.67, 4.14,
-47.02), 5.59 m away; B has none (nearest 15.17 m). Skybridge B has one, `core-08`, 5.50 m away; A has none (nearest
13.99 m). Block had none removed and placed 6 of 6 with three "another pickup within 3 m" refusals; one or two fewer rows is
not expected to block it, but the native `placed=` line has not been seen on either map. At Fort the main walkable
component also holds samples at y 8.12 within 0.75 m of A (the catwalk deck), so the projection must take the
3D-nearest sample; the 4.15 floor wins and |dy| <= 0.5 filters the deck (the check's inference).

## Decisions

Every decision below is the lead's. **The owner confirmed them on 2026-11-29** ("Entscheidungen passen", after reading the native
report). The owner's own instruction was "bitte
schonmal die beiden neuen maps Fort und Skybridge in Arena aufnehmen. mit ingame tests aber warten bis die arbeiten an
den maps abgeschlossen sind" (German; admit both maps now, run the in-game tests only after the work on the maps is
finished). On the names: the owner's request names the maps Fort and Skybridge, and MapPort's
plan records the author's "Namen passen" of 2026-11-29 as settling "Arena: Fort" and "Arena: Skybridge"
(`D:/ArenaMapPort/docs/PLAN-1.0.0.md`, status of 2026-11-29). That settles the names, not the ArenaMode decisions.

1. **Names.** Ids `arena_prison` and `arena_railwaystation`; player-facing names Fort and Skybridge; C# members
   `PrisonId`/`IsPrison`/`ArenaTeamBoxCatalog.Prison`/`DominationMapLayout.Fort` and
   `RailwayStationId`/`IsRailwayStation`/`ArenaTeamBoxCatalog.RailwayStation`/`DominationMapLayout.Skybridge`; tests and
   harnesses carry the player-facing names. Argument: the ids are fixed by MapPort; the code members follow the id, as
   `YardId` does, and "Prison" / "RailwayStation" collide with nothing in this code base, whereas a player-facing member
   would hide which MapPort id it is.
2. **Detection by the live location, not by version.** Argument: the build that carries the maps reports `0.7.0`, the
   version of the published ArenaMapPort 0.7.0 without them; the rule is Block's.
3. **One optional-map revision, 8, for both maps.** Argument: both maps arrive in the same MapPort build; two revisions
   would add a migration level and a test table, at the price that a user cannot be offered one without the other by
   migration (a user who removes one keeps that choice). An Iceberg or Chop Shop default stays unchanged where a later
   map was removed, as for every earlier admission.
4. **Every mode admitted, no refusal and no picker hint, solo and with a PitFireTeam squad.** Argument: 20 (Fort) and 18
   (Skybridge) Bot/BotPmc rows on main walkable components of 4,162.1 m2 and 4,294.4 m2 on MapPort's built meshes
   (Block 4,548.2, Iceberg 4,788, Bowl 4,987, Chop Shop 1,915.6; methods not confirmed identical); MapPort's own coverage
   check (`spawn_coverage.py --check`, ArenaMode's 25 m rule, 1 m cells outside the pockets) found minimum 10 distant
   rows on both maps (median 16.0 and 15.0), at least five for every cell, 0 violations. The harness stage's own offline
   estimate (a Python re-implementation of `BurstSpawnPointSelector.CountUsable`, which does not model
   `ArenaBotSpawnFilter.IsExcludedPoint`) gave a grid minimum of 11 for Fort (near -16.8, -61.0) and 10 for Skybridge
   (near -31.5, 13.6), and at least 16 usable rows over the twenty start points of both maps; the same script reproduced
   Block's documented 9. `FORT-GRID`, `SKYBRIDGE-GRID`, `FORT-POCKETS`, `SKYBRIDGE-POCKETS`, `FORT-PLAYER-ROWS` and
   `SKYBRIDGE-PLAYER-ROWS` in `MapModeAdmissionChecks` pin ArenaMode's real selector at five distant rows; they ran
   offline with grid minimums 11 (Fort) and 10 (Skybridge), see Verification. If a grid minimum comes out below five, the PitFireTeam decision in `ArenaAreaCatalog` is re-taken,
   not the number re-pinned. Neither mode ran on any PitFireTeam squad on these maps, and none has run on a map with
   Skybridge's three floors (the survey's inferred risk).
5. **Both PitFireTeam adapter chains list both ids** (`PitFireTeamPortedMapSpawns`, `PitFireTeamPortedMapCombat`),
   because both PFT modes are admitted.
6. **Default eight participants.** Argument: 20 and 18 Bot rows leave thirteen and eleven spare after seven bots, on
   components of Block's order. A menu default, not a performance guarantee. Fort's 67 m2 north pocket is the tightest
   formation at 10v10.
7. **Server defaults** `BotZone_Main`, `BotMax 8`, `MaxBotPerZone 8`, `BurstMinAliveBots 4`, as every port (MapPort's own
   `base.json` carries `MaxBotPerZone 4`).
8. **Gate timing: minimum 0, watchdog 10 s** for both (see "Gates").
9. **Time panel: server time, no relabel** (`UsesServerTime` is true for both maps in MapPort's descriptors).
10. **Lighting and pickups:** both ids are added to `ArenaLightingPolicy.SupportsMap` and `ArenaPickupMapLayout.Supports`.
11. **Team-box interiors:** authored bounds inset 0.35 m on every horizontal face; gate-face clips at Fort north z -6.598,
    Skybridge west x max -49.560 and east x min 69.821; **no gate clip on Fort's oriented south box**; Fort north top cut at
    6.5 and south top cut at 2.5; Skybridge bands authored (arguments under "Team boxes").
12. **The Fort south box without a clip is accepted, with 38.2 m2 of yard inside it that can lie on no complete held
    path.** Argument: `Bounds` cannot cut an oriented box with a world-aligned plane, the leaf is yawed 8.72 degrees,
    option (B) of the survey (a derived world-aligned box around the sealed room, not an authored bound) rests on a
    reading of the built mesh only, and option (C) (extending `Bounds`) is a code change in shared geometry for one
    face. The cost is lost pickup seeds in the yard strip and a classification of those points as inside; neither
    touches the formation, whose points, anchors and exit lie in the room. A native item.
13. **Authored marker heights for all forty points**, no substitution (offline floors within 0.007 m; the known risk
    `Bear house (7)` and `(12)` is not pre-empted).
14. **Donor and outside destination:** Fort `arena_prison-bot-core-01`, Skybridge `arena_railwaystation-bot-core-04`
    (arguments under "Donor, destination, anchors, exits").
15. **Anchors** MapPort's `player-usec` and `player-bear` rows: Fort `north-05` and `south-02`, Skybridge `east-05` and
    `west-03`.
16. **Domination:** two points each at the light roots' own X/Z, with the collider floor as height in one constant per
    point; the centroids are not used; the 6 m rule removes the Bot rows near A (Fort) and B (Skybridge) as pickup seeds.
17. **Gold labels FORT and SKYBRIDGE at MapPort's native marker positions, no `_reposition`.**
18. **Installed map data is a harness dependency.** `tools/FortChecks`, `tools/FortTeamBoxChecks`,
    `tools/SkybridgeChecks`, `tools/SkybridgeTeamBoxChecks`, the new xunit classes (which read
    `db/<id>/base.json` under `D:\SPT41\SPT_Runtime\user\mods\ArenaMapPort`; the path has no override) and
    `ArenaPickupChecks` (and through it every full run) fail loudly without an ArenaMapPort build that ships the maps
    ("Installed Fort data is missing: <path>. Install an ArenaMapPort build that ships arena_prison."; likewise
    Skybridge). `SoloTacticalSpawnChecks` lists both ids among its optional ports and does not require them. The four
    harness folders are registered in `tools/verification-steps.txt`.
19. **Announcement.** `README.md`, `docs/FORGE-DESCRIPTION.md` and `assets/arena-whitelist.json` stay untouched (see the
    introduction). The only player-facing text is the CHANGELOG "Unreleased" entry, which says the maps are offered only
    when an ArenaMapPort build ships them.
20. **No native pre-survey, no deploy, no install change, no UiBridge change, no MapPort change.** The owner asked for the
    in-game tests to wait. The gpu-run catalogue has no entry for the two tiles (see "Native checks pending").

## Native checks pending

Nothing in this list had been measured when it was written; the state of each item after the native run is in "Native
acceptance (2026-11-29)" below. It was complete for a first native run once ArenaMapPort said both maps were
finished; every item that depends on MapPort data must first re-read the settled build's rows, exits, bounds and gates,
because MapPort still has bot rows, exits and gate numbers open ("a changed row, exit or bound is a MapPort change to
re-decide here, not to re-pin silently"). Prepared scenarios: `tools/FortChecks/scenarios/` and
`tools/SkybridgeChecks/scenarios/` (`*-dm`, `*-tdm`, `*-dom`, `*-zombie`, `*-tactical-solo`, `*-pmc`, shaped like Block's;
none had run then; all twelve ran on 2026-11-29).

Both maps:

1. A native pre-survey before any ArenaMode build that knows the maps, as Block's `floors-run` and `rays-run`: stand the
   body on every one of the 20 markers, the donor and both capture points and read the settled height, then cast one ray
   down from the camera for the first collider hit. The surveys' mesh readings come from MapPort's build files, not the
   installed encrypted bundles.
2. `FloorAndClear` / `Connected` on all 20 points, anchors, capacity 10 of 10 per side at 4 and 10 required; a start refused
   with `x/10 safe connected places` points at heights.
3. Gates held then released: the held NavMesh path corners against the clipped faces, timing at drive scale 0.5 and 1.0,
   all twenty formation paths revalidated, the 10 s watchdog.
4. The donor dry run from both anchors.
5. Domination points A and B projected (`Domination points verified`), the objective routes from both opened boxes, the
   pickups (`placed=`) with the rows within 6 m removed.
6. The label (FORT, SKYBRIDGE) on the location screen against the Arena panel (right edge x 416 on Block) and the right-hand
   panels (x 1264 on Block), and the tile under each mode. MapPort's own host measurements: the Fort toggle `[446,201
   201x33]` (30 px right of the Arena panel), the Skybridge toggle `[947,542 271x32]`; no look with the Arena panel open
   exists for either.
7. Deathmatch with eight participants, solo Tactical and solo Zombies from a Player row of each pocket; **a PitFireTeam
   squad in Tactical and in Zombies on both maps** (never run on these maps).
8. Whether a start inside an exit box starts the 8 s extraction timer: Fort `Usec house (10)` / `(11)`
   (north-06, north-07), Skybridge `Usec house (5)` (east-01) and `Bear house (6)` (west-02).
9. Whether ArenaMode's Domination overlay draws on the two maps' DynamicMaps packs; Gun Game; a match played to its
   result; anything heard (gate sounds, announcer, monitors).

Fort:

10. The height of every formation point, **especially `Bear house (7)` (south-03) and `(12)` (south-08)**, and `Usec
    house (5)`, `(6)`, `(7)`.
11. The north gate clip z -6.598 against the held path corners (the carve edge is about 0.3 m off the leaf, 0.05 .. 0.09 m
    outside the clip on the survey's arithmetic, as on Chop Shop, where it passed).
12. **The south box without a clip:** the hold passes, the formation is complete, and the pickup seeds lost in the 38.2 m2
    yard strip.
13. The height cuts, north top 6.5 and south top 2.5; the north corridor at 10v10 and the south yard strip during a hold.
14. The south gate's open clearance (1.88 .. 1.94 m against the 1.8 m capsule): the revalidation paths under it.
15. Domination A and B (heights 4.126 and 2.052), the 6 m rule at A (`core-02`, `core-07`).

Skybridge:

16. The west x max -49.560 against the held mesh (MapPort's model edge -49.55, 0.010 m outside) and the east x min 69.821
    (model edge 69.85).
17. **Domination B first** (6.0003, root 0.164 m under the floor), then A (1.40); pickups with `core-08` removed.
18. The donor `core-04`, then `core-02` and `core-08` as fall-backs.
19. Bot rows near the pockets (`core-01` 4.55 m from the west authored bound, `core-07` 5.77 m from the east authored bound): the spawn shield and
    `ArenaTeamBoxCatalog.Applies`; gates (3) and (4) walked with a bot.
20. A look at the built mesh's small components over the Skybridge pockets (the survey read only the eight largest
    components; 179 small ones are unread) and at the east roof component (y 7.82).

UiBridge: the gpu-run catalogue (`arenaCatalog.mjs`) has no entry for the tiles "ARENA: FORT" and "ARENA: SKYBRIDGE".
`fort-pmc.json` and `skybridge-pmc.json` name the map by the catalogue keys `fort` and `skybridge` and cannot start until
they exist; the other five scenarios per map use `mapFromMenu`. UiBridge was not edited. (Closed on 2026-11-29: UiBridge `c9df9bc`, local, not pushed, carries the entries.)

## Native acceptance (2026-11-29)

The native cycle ran on SPT-GPU-2 on 2026-11-29 after ArenaMapPort finished both maps, at the owner's word ("die maps
sind jetzt auch fertig und können ingame getestet werden"). The lead first re-read the installed data against MapPort's
repository (byte-identical `base.json` files, no pinned value changed), then installed the test build
`0.7.0+2c236aff` over MapPort `0.7.0+872db46a` (`feature/v1.0.0`, unreleased). Thirteen scenarios ran, seven on Fort and
six on Skybridge, all steps ok; no exported log holds an error-level line and no scenario window holds a warning from
ArenaMode or ArenaMapPort. The full record, with the decisive log lines, the gate timing and the warnings counted per
run, is [GPU-FORT-SKYBRIDGE-20261129.md](../reports/2026-11/GPU-FORT-SKYBRIDGE-20261129.md). The state of each item of
"Native checks pending" (the numbers are that list's):

| # | State | What the run showed |
|---|---|---|
| 1 | **Open** | No pre-survey (body or ray on each marker) was run; the settled heights were not read. |
| 2 | **Closed** | USEC 10/10 and BEAR 10/10 safe connected places on both maps, with 4 required (Fort 4v4, both Domination runs) and with 10 required (both 10v10 runs), counted under the hold; no refusal. |
| 3 | **Closed** | Every probed gate sealed during the hold (2 parts Fort, 8 Skybridge), open after the release, all twenty paths revalidated; gates open 2.00 to 2.01 s after the release at drive scale 0.50 and 3.01 s at 1.0, against the 10 s watchdog. Corners not read one by one. |
| 4 | **Partly open** | The route from the BEAR start to the donor-row point was accepted on both maps (Fort 78.1 m and 70.0 m, Skybridge 79.5 m); no dry run from the USEC anchor. |
| 5 | **Closed** | Fort `A=(1.145, 4.126, -52.401); B=(-36.227, 2.069, -55.918)`, Skybridge `A=(9.602, 1.400, 20.039); B=(8.546, 6.000, -23.478)`; objective routes from both opened boxes verified on both; pickups `placed=6/6` on every run. |
| 6 | **Closed** | FORT and SKYBRIDGE legible on the location screen with the Arena panel open, overlapping nothing; the tile offered under all five modes. |
| 7 | **Closed**, PitFireTeam **open** | Deathmatch with 8, solo Tactical (5 opponents live in rounds 1 to 3) and solo Zombies (32 of 32 alive at both rows) passed on both maps; no PitFireTeam squad ran. |
| 8 | **Open** | No Arena run stood inside an exit box; both PMC controls extracted through their map's own exit. |
| 9 | **Partly open** | `Arena DynamicMaps: Domination objective overlay ready.` on both maps; nothing drawn was looked at. Gun Game, a match played to its result and anything heard are open. |
| 10 | **Closed in effect** | BEAR 10/10 at 10 required accepted all ten south points, `Bear house (7)` and `(12)` among them, with the authored heights; no substitution. No individual height was read. |
| 11 | **Closed in effect** | USEC 10/10 under the hold at 4 and 10 required; the held corners were not read. |
| 12 | **Closed** for the hold and the formation | The south box without a clip passed: sealed, BEAR 10/10, formation complete. The pickup seeds lost in the 38.2 m2 yard strip were not read (`placed=6/6` on every Fort run). |
| 13 | **Partly open** | 10 USEC bots in the north pocket at 10v10 after the release; the yard strip during a hold was not read. |
| 14 | **Closed in effect** | The revalidation of all twenty paths passed with the south gate open; no path under it was read separately. |
| 15 | **Closed** | Fort A at y 4.126 (the constant), B at **2.069** against the constant 2.052 (+0.017 m, the ballistic copy of the same floor). |
| 16 | **Closed in effect** | BEAR 10/10 (west) and USEC 10/10 (east) under the hold; the 0.010 m margin at the west face was not read directly. |
| 17 | **Closed** | Skybridge B verified at y 6.000 (constant 6.0003) although its light root lies 0.164 m under the floor; A at 1.400. |
| 18 | **Closed in effect** | The route to the donor-row point (-0.9, 1.43, 30.44) was accepted (79.5 m); no fall-back needed. |
| 19 | **Open** | No bot spawn at `core-01` or `core-07` was read; gates (3) and (4) were not walked by a bot. |
| 20 | **Open** | The small mesh components and the east roof component were not looked at. |
| UiBridge | **Closed** | The catalogue entries exist as UiBridge `c9df9bc` (local, not pushed); `fort-pmc.json` and `skybridge-pmc.json` ran with them. |

One thing the run showed that the contract did not expect: UiBridge's dry-run sweep rejected Skybridge capture point B as
`crosses_geometry` (a stair ramp, `Train_mainzone_stairs_COLLIDER`, surface normal (0.00, 0.89, 0.46)) although the path
was complete; a limit of the sweep, not of ArenaMode (the report's section "The UiBridge sweep false positive"). The
Decisions above are unchanged by the run; the owner confirmed them afterwards (2026-11-29, "Entscheidungen passen"). The longest
observed gate opening, 3.01 s, stayed well inside the 10 s watchdog (decision 8). The test build stays installed; the branch was merged into `master` as `d17c06d9` on 2026-11-29 (the owner's word), pushed; part of release 0.8.0.

## Verification

Offline only; every dotnet call used `tools/AirPitChecks/NoDeploy.targets` and the absent `SPTUserMods` sentinel
`D:\no-arena-deploy\mods`.

- **Code stage.** `ArenaMode.Tests` builds with 0 errors. The first full run, after the production change with the old
  tests, failed 33 and passed 4,533 (4 skipped, 4,570 total); the stage then moved the existing tests that pin the
  revision and the map lists to the new boundary (the list of changed test files is in the stage report; the 33 names
  were not recorded here). The final run of that stage: 0 failed, 4,663
  passed, 4 skipped, 4,667 total (2 m 31 s).
- **Test stage.** Four new test files, `FortMapTests`, `FortTeamSpawnTests`, `SkybridgeMapTests` and
  `SkybridgeTeamSpawnTests`: the migration table above and the real `ConfigStore.Reload`; the admission matrix and a
  parity test against Block for every mode, PitFireTeam and area; Domination; default eight; the server default row; the
  discovery order (Fort is `calls[^2]`, Skybridge `calls[^1]`); the 20-point literal tables, the installed `base.json`
  comparison (donor, destination, anchors, infiltration, exits), the margin and face pins, Fort's rotated south box
  through world points built from its local axes, the north gate clip, the south yard-strip probes, Skybridge's two gate
  clips and height bands, the private record shape and the mutator rejection matrices with foreign markers of every other
  map. Existing neighbour tests were moved to the new boundary (revision 8, nine ports); `BlockMapTests` gained
  `ExactBlockDefaultGainsFortAndSkybridgeTogether` (revisions 7, 6, 8, 9) and `MapModeAccessTests`
  `FortAndSkybridgeAdmitSoloAndSquadFormatsInEveryMode`. Filter `FullyQualifiedName~Fort|FullyQualifiedName~Skybridge`: 0
  failed, 306 passed, 0 skipped, 306 total (an earlier run of the same filter had two failures, both in the new tests
  themselves and fixed). Full suite once: **0 failed, 4,929 passed, 4 skipped, 4,933 total (2 m 37 s)**. The four skips
  are the known environment skips, `ArenaAreaGeometryTests.InstalledFactoryCandidateHasSeparatedGroundSpawns`, two
  `RewardRecoveryTests.IsolatedRealBaseline...` cases and one `BotTierScalePatchTests.InstalledApbsUses...` case; they were
  skipped from the first run and not examined.
  The boundary pins passed against production on the first run and were not mutation-tested, so they pin the current
  catalogue but have not been shown to catch a regression. Lighting, pickup layout, the PitFireTeam adapter chains, the
  presentation labels and the Domination layouts are Unity client code that `ArenaMode.Tests` does not compile; the
  harnesses below carry that part. The client-side migration (`Settings.cs` marker parsing) has no unit test; the
  server `ConfigStore` and the shared `UpgradeOptionalClientAllowlist` do.
- **Harness stage.** Compiled with 0 errors (run later in the runner pass below): `AmandsGraphicsSceneChecks` (pin 12 to 14), `AreaConfigChecks`,
  `AreaMapPreviewChecks`, `ArenaExtractionChecks`, `ArenaLightingChecks`, `ArenaPickupChecks`, `CompactModeUxChecks`,
  `DominationAdmissionChecks`, `DominationRuntimeChecks`, `EquatorTeamSpawnChecks`, `MapModeAdmissionChecks`,
  `NativeMenuChecks`, `ParticipantMenuChecks`, `PftPortedMapChecks`, `PortedCoverChecks`, `SainExtractGuardChecks`,
  `SoloTacticalSpawnChecks`, `SpawnShieldScopeChecks`, `TeamDeathmatchRuntimeChecks`; `SpawnGateChecks` cannot build alone
  because its `Flow.cs` is generated by its `Verify.ps1`, so it was compiled against a stub with the same members kept
  outside the repository (generated `Flow.cs` untested). The new and changed `Verify.ps1` files and `NegativeControls.ps1`
  parse; the twelve new scenario JSONs parse. New and changed pins, confirmed by the runner pass below:
  `MapModeAdmissionChecks` 24 compiled faults (three each for Fort and Skybridge copied from Block: PFT Tactical refused,
  solo Tactical refused, exit literal renamed; `minimumRows` Fort 20 and Skybridge 18, `*-PLAYER-ROWS`, `*-POCKETS`,
  `*-GRID`); `DominationAdmissionChecks` "22 compiled mutants"; `DominationRuntimeChecks` four lifted-point mutants (A and B
  per map) and the exact floats of the four points, now measured at 1,263 assertions and 42 rejected source faults
  (Block-era baseline 1,127 and 38); four new compiled faults in `NegativeControls.ps1`; `AreaConfigChecks` migration rows; `NativeMenuChecks`
  checking both maps against `YardDefaultClientAllowlist` as the former default. Four harness folders are registered:
  `FortChecks`, `FortTeamBoxChecks`, `SkybridgeChecks`, `SkybridgeTeamBoxChecks`.
- **Runner pass (over `f515c3ca`).** `tools/Run-ArenaVerification.ps1 -ChangedSince 60cbe74e` with six workers selected
  113 of 180 registered steps plus the xunit suite: 112 passed, 2 failed. The xunit step passed (4,930 passed, 3 known
  skips, 4,933 total). The two red steps, `EquatorMapChecks` and `BlockTeamBoxChecks`, run the whole xunit suite
  themselves and both failed on one case,
  `OfflineSessionHelperTests.AnEnterRefusedBeforeTheNormalServerIsTouchedReopensTheNormalGameAndSaysWhy(ownRecordsWiped:
  False)` (1 of 4,933), the known parallel-load trap of these wrappers; run again alone
  (`-Harness EquatorMapChecks,BlockTeamBoxChecks -SkipUnitTests -Parallel 1`), both passed. Nothing came from the cache:
  MapPort's client and server DLLs in the installation changed during the run (MapPort's own work; the two maps'
  installed `base.json` files are unchanged, dated 2026-11-28). Measured: `MapModeAdmissionChecks` 1,288 assertions and
  24 compiled faults rejected, `FORT-GRID` "Grid minimum 11 near (-16.8, -61.0)", `SKYBRIDGE-GRID` "Grid minimum 10 near
  (-31.5, 13.6)" (both at least five, so the PitFireTeam decision stands; Block 9, Iceberg 9, Chop Shop 3);
  `DominationAdmissionChecks` 22 compiled mutants and 8 wiring controls; `DominationRuntimeChecks` 1,263 assertions and
  42 source faults rejected; `AreaConfigChecks` 462 assertions (real BepInEx bind, save, reload); `ArenaPickupChecks`
  561 assertions and 43 compiled faults; `AmandsGraphicsSceneChecks` 83 assertions and 22 source faults; `SpawnGateChecks`,
  `FortChecks`, `FortTeamBoxChecks`, `SkybridgeChecks` and `SkybridgeTeamBoxChecks` passed. The runner printed
  "UNREGISTERED tools/AirPitChecks changed": `NegativeControls.ps1` there is a helper the registered steps call, not a step
  of its own (`FortChecks` and `SkybridgeChecks` ran it, 14 compiled faults rejected in each).

### Deviations from the lead's decisions

Where a source or a constraint gave a different number or placement than the decision text:

- The 3-decimal face literals are the decision's roundings of the exact derived values (Fort north x max 8.1278 is
  carried as 8.128, 0.0002 m outward; Skybridge west x min -67.3604, z -14.2009 and 6.2584, east x max 82.6916). Block's
  precedent is also three decimals. The sidecar-derived Skybridge west gate clip is -49.5604, pinned at -49.560.
- Fort's oriented south half size in local z is 16.56735 (size / 2 - 0.35), not the 16.5673 of the decision text; the
  check file gives 16.56735.
- In `DominationMapLayout.ControlPointCount` the new links are inserted before `IsYard`, not appended after it, so the
  text anchors of the mutants in the `Verify.ps1` of `CompactModeUxChecks` and `DominationRuntimeChecks` stay valid.
- The Fort and Skybridge Domination point heights are the decision's floor values; the survey's alternatives (root height,
  mesh height) were not used.

## Not claimed

(Written before the native run of 2026-11-29; what that run did not cover is listed in its report under "Not run".)

- **Everything native.** No ArenaMode build that knows either map was installed or started; the team boxes, the gates, the
  heights, the Domination projection, the pickups, every mode and every PitFireTeam variant are offline arguments.
- The 40 authored marker heights, Fort's `Bear house (7)` and `(12)`, the Fort south box without a clip (and the 38.2 m2
  yard strip), the north and south height cuts, and Skybridge's west x max (0.010 m inside MapPort's model edge) and B's
  floor.
- The 0.007 m offline-floor figure, the 38.2 m2 yard strip and the 0.68 m past-gate figure in the catalogue comments come
  from the surveys, not from a measurement of the code stage; the surveys' mesh numbers come from MapPort's build files,
  not the installed encrypted bundles.
- **The harnesses are offline models.** `FORT-GRID` and `SKYBRIDGE-GRID` run ArenaMode's selector over the installed
  rows, not over a live raid; the team-box harnesses check the catalogue and the installed rows, not the game's physics
  (`FloorAndClear` and `Connected` need the game).
- The migration was not read back on an installed configuration (read back on 2026-11-29: optional-map revision 7 to 8,
  arena_prison and arena_railwaystation added to General/Maps); the client `Settings.cs` path has no unit test.
- Nothing was heard or looked at: labels, gate sounds, crowd, monitors, the DynamicMaps overlay; Fika, the killcam and
  AmandsGraphics were not run on these maps.
- **MapPort release:** neither map may be announced in an ArenaMode release before an ArenaMapPort release ships it under a
  new version number; the whitelist (which pins ArenaMapPort `0.7.0` for client and server), the Forge text and the
  release notes move together when it does. Data dependency: MapPort freezes row ids and floats at its publication and
  appends only afterwards, and MapPort's working tree was still changing on 2026-11-29, so a later change to a row, an
  exit, a bound or a gate before then fails the pins here and is to be re-decided, not re-pinned.
