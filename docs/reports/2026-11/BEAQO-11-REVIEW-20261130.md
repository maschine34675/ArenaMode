# BEAQO 1.1.0: source review and whitelist entry

30 November 2026, branch `feature/beaqo-whitelist` from `master` `4a610251` (unreleased state after 0.7.0), merged into `master` as
`518d2892` on the owner's word, not pushed. The owner's
request (German): the author reduced BEAQO to a pure map pack; look whether adaptations on our side make sense, then put
the mod on the whitelist.

## What was read, and what was not

BEAQO 1.1.0 (Sankese, <https://gitlab.com/Sankese/BEAQO-1.1>, one commit `bd232f4` of 2026-11-28, MIT for the code). Only
text sources and the map data (`base.json`) were read. The DLLs, bundles and banners are Git LFS objects and were not
downloaded, so whether the shipped DLLs match the sources is not known. **Nothing of BEAQO was installed, built or run.**
The author's changelog says of 1.1.0 "Not tested in game", the README names Arena on ArenaMode 0.7.0, zombies mode and one
ordinary raid as tested; both say the mod is not maintained after 1.1. The map contents are third-party works and not
covered by the MIT line (BEAQO's CREDITS and README); the whitelist entry ships none of them.

Five readers and three adversarial verifiers went through the sources; the points marked **(checked)** were read again by
the lead in the code, in the decompile or recomputed from the data. An independent fact-check of this report found eight
inaccuracies, all corrected here.

## The entry

`{ "guid": "com.sankese.CWMapPort", "name": "BEAQO", "kind": "mod", "clientVersion": "1.1.0", "serverVersion": "1.1.0" }`,
70 entries in `mods` (69 before). One GUID covers the client plugin and the server mod, both state 1.1.0 **(checked:**
`Plugin.cs`, `ModMetadata.cs`**)**. All plugin dependencies are soft, there is no preloader patcher. The JSON layouts under
`BepInEx/plugins/SPZombies_Maps/` carry no plugin and need no entry. As for every entry, admission is by identity; another
version is a note, not a refusal.

Two things keep the entry from helping a user by itself: BEAQO's README still requires "Arena Whitelist Off", a preloader
patcher that writes `"unlisted": "allow"` into the user's whitelist file (its source was read on 2026-11-20, the current one
was not), and that line stays after the patcher is removed; and SPZombies (`com.kennerz.zmcore`, promoted by the
README) is not on the list, so a user who has it still gets the mod conflict.

In an Arena session the server mod's folder is copied into the private tree each time (about 52 MiB of map JSON plus about
7 MB of banners and DLL; the time it takes was not measured), the client files load in place.

Offline: the xunit suite (4,930 passed, 3 known skips), `ArenaGateChecks`, `ArenaSessionClientChecks` (174 source faults
rejected) and `DeployLayoutChecks` (126 checks) passed with the entry; these are the steps that read the list. The other
steps the runner selects only compile the test project and were not run.

## What BEAQO uses of ArenaMode (checked: every member exists with the assumed signature on `4a610251`)

| Side | Member | Use |
|---|---|---|
| Client, server | `ArenaMapCatalog.CanonicalOptionalMapId(string locationId)` | postfix: 31 of its 32 map ids answer as optional maps (Deadzone is left out); Harmony binds the parameter by name |
| Client | `ArenaMenuSelection.IsMapConfigured(string)`, `Settings.IsArenaMap`, `ArenaClientConfig.IsMapEnabledOnServer` | postfix: lifts "ArenaMapPort must be loaded" for its own ids only |
| Client | `Settings.Maps` | appends its 31 keys once |
| Client | `ArenaParticipantSettings.Entries`, `._file`, `ArenaParticipantPolicy.DefaultTotal` | 62 participant entries (default 10) |
| Client | `ArenaPortedMapPresentation.Create`, `._target`, `.Refresh` | keeps its markers' positions |
| Client | `ArenaMenuSelection.IsSelectedFor`, `.IsSelected`, `ArenaLocationSelectionPatch.IsArena` | its map list, its raid map filter, the region picture |
| Client | `ArenaSession.IsActive`, `.ArmedForNextRaid` | no exit smoke in Arena, also while a raid is armed |
| Server | `ConfigStore.Reload`, `ArenaContext.Config.Maps`, `ArenaMapConfig` (four properties) | adds its map entries in memory |

Nothing on our side refuses foreign Harmony patches on these members. The list is also in `docs/AREA-RULES.md`.

## What each mode does on these maps (from our code; nothing run)

Deathmatch, Gun Game, Team DM, Tactical and Zombies are admitted on the generic paths, Tactical and Zombies also with a
PitFireTeam squad. Domination is refused by `ArenaAreaCatalog.TryResolve` (explicit list of maps). There are no team boxes, gates, pickups,
Tactical capture point or PitFireTeam ported-map adapters there; the readers found table fallbacks and no exception, not
every table was traced.

Spawn rows against the fixed 25 m minimum distance **(checked, recomputed from all `base.json` files)**: Bot rows beyond
25 m from each of the map's Player rows. Below five on Shipment for 16 of 52 Player rows (minimum 0), Pool Party 18 of 64
(minimum 2), Rust 4 of 103 (minimum 3) and Nuketown Desolated 2 of 36 (minimum 4); on every other map at least 6. Player
rows are not every place a player can stand. With fewer than five, solo Tactical starts a smaller squad after its 45 s wait;
PitFireTeam Tactical needs exactly five and ends the match as no contest (the rule that keeps Chop Shop refused).

## Findings

1. **Our saved map list (defect on our side, checked; fixed, proposal A).** `UpgradeOptionalClientAllowlist` upgrades only a list that EQUALS an
   unedited earlier default, and `Settings` records revision 8 either way. A list with BEAQO's keys appended equals none, so
   a user with BEAQO and ArenaMapPort who updates from 0.7.0 never gets Fort and Skybridge, nor any later map, until they
   add it in F12 by hand. The server's config is only affected when BEAQO's in-memory entries were saved to `config.json`
   (a Save on the config page does that). Now: foreign ids (none of the ids of `DefaultClientAllowlist`, decided from the literal
   ids by `ArenaMapCatalog.IsOwnMap`) are ignored in the comparison and kept, on the client and in the server's `ExactMapSet`.
2. **ArenaMapPort's start time (clash between BEAQO and ArenaMapPort, checked in both sources and in EFT's `InitWeather`).**
   BEAQO kept ArenaMapPort's time-of-day prefix, which acts on every id that starts with `arena_` but knows only its own
   maps. For an ArenaMapPort map it therefore takes the legacy branch (on by default, hidden in F12) and seeds the game's
   per-location time with 12:00; ArenaMapPort's own prefix returns early for its server-time maps and leaves that entry.
   `InitWeather` prefers the entry over the chosen CURR/PAST time, so with both mods ArenaMapPort's server-time maps should
   always start at noon (Equator depends on the prefix order). Not run. ArenaMode cannot repair that; ArenaMapPort, the
   owner's own mod, can (1.0.0 is being prepared): for a server-time map drop a foreign entry for its id, in a prefix that
   runs last. Or BEAQO's prefix asks its own map list.
3. **Second clash with ArenaMapPort (checked: identical source).** Both transpile `BloomAndFlares.OnRenderImage`; the second one finds
   no match, logs a warning and leaves its muzzle-flare exclusion off. BEAQO's own exclusion is inert (it belongs to Equator,
   which BEAQO does not register), so if BEAQO patches first it is ArenaMapPort's Equator exclusion that is lost. Cosmetic,
   not run.
4. **Outside its own maps** BEAQO also switches bots' weapon lights and lasers off between 06:00 and 20:00 on every map (on
   by default), has a photo mode on F8 (hides every panel until pressed again) and writes a lighting entry into
   AmandsGraphics' table for a scene without one. Its minimap hook is written for the DynamicMaps 1.2.1 interface and switches itself off with a warning otherwise;
   ArenaMapPort needed a separate branch for 1.3.0 (the whitelisted version), so no minimap is to be expected there. Not run.
5. **No integrity finding.** The readers found no code that touches profile, inventory, health or rewards, no process start, no
   outside network access, no telemetry. It writes its two BepInEx cfg files (and once a copy of an older one), `regions.json`
   in the plugin folder, `config/deadzone.json` in the server mod's folder and, as a developer option, a noise export; its
   only request goes to its own server mod's status route. ArenaMode finds ArenaMapPort's interfaces only by ArenaMapPort's plugin id and type names, so it cannot
   bind to BEAQO's copies.
6. **Cosmetic on our server (fixed, proposal D).** A BEAQO map whose data folder is missing is still listed, and
   its refusal named ArenaMapPort (an external map now gets a neutral text); a Save on the config page wrote BEAQO's in-memory
   map entries into `config.json` (the written copy no longer carries entries that are not ours, not in the file and unedited).

## Proposals for our side (A to D implemented, E open)

The owner approved A to D on 30 November 2026 ("bitte A bis D umsetzen, ingame-test später"). They are on
`feature/beaqo-whitelist`, checked offline: the xunit suite (5,102 passed, 4 known skips; new classes `ForeignMapListTests`,
`ExternalMapPackContractTests`, `ExternalMapPitFireTeamTests`, `ConfigSaveFilterTests`) and `AreaConfigChecks` (real BepInEx
binding of a saved list with foreign ids, plus a mutant that drops them). The Harmony tests use a stand-in postfix, not
BEAQO. **None of it has been run in the game, and BEAQO itself was still neither installed nor run.** The in-game check is E.
Runner over `57fd47ea` (`-ChangedSince master`, master `f769305d`): 95 of 95 selected steps passed, xunit 5,103 passed with 3 known
skips. By hand: 14 faults in the production change and 17 renamed or changed client members were each caught by the new tests.
Two existing cases (`Fort`/`SkybridgeMapTests`: the exact Block default plus `custom-map` at revision 7 stays unchanged) encoded
the old behaviour and were removed on purpose; `ForeignMapListTests` owns that case now.

- **A. Saved map list (done):** the client's `UpgradeOptionalClientAllowlist` and the server's `ExactMapSet` ignore ids that are
  none of ours and keep them. Client: a token is foreign when its trimmed text is non-empty and not an own map; the own part (the
  other tokens, blanks included, joined by `,`) is compared with the defaults exactly as before (ordinal, same cutoffs, revision 8
  unchanged); an upgrade yields the current default followed by the foreign tokens in their original order and spelling,
  otherwise the original string comes back unchanged. Without a foreign token the result is the old one. Deliberate change:
  an otherwise unedited default plus unknown ids now counts as unedited. Limit: a list that an earlier build already stamped at its
  revision while foreign ids were present is not rescued. Server: `ExactMapSet` looks only at the own keys of `maps`.
- **B. Contract test (done):** `ExternalMapPackContractTests` pins the members of the table above; `CanonicalOptionalMapId` got
  `[MethodImpl(NoInlining)]`, and a Harmony postfix test shows the catalog follows it and that it can be removed again.
- **C. PitFireTeam (done):** Tactical and Zombies with a squad are refused on an external map in `ArenaAreaCatalog.TryResolve`, next
  to the Chop Shop and Equator refusals; solo and our own maps are unaffected. The map is "external" by `IsExternalMap`, which
  never asks the patched lookup whether an id is ours.
- **D. Server wording and Save filter (done):** see finding 6. A missing file counts as a file without entries (the first save
  drops unedited in-memory additions too); an unreadable or unparseable file keeps everything.
- **E. Native check on GPU-2 (open):** one raid per mode on a BEAQO map and one with ArenaMapPort beside it; needs BEAQO's files
  (about 4.7 GB of Git LFS objects) downloaded and installed, with the owner's consent.

For the author: the README no longer needs "Arena Whitelist Off" once a release ships the entry; the time-of-day prefix
(finding 2) should ask its own map list.
