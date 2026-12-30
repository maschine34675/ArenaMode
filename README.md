# ArenaMode

**0.8.1 for SPT 4.1.6 and 4.1.7** — fast arena matches against AI, with instant respawns,
equipment kits and six modes. Select **ARENA** beside PMC and Scav. Single-player;
**Fika is not supported**.

[Download](https://github.com/maschine34675/ArenaMode/releases/tag/v0.8.1) ·
[Changelog](CHANGELOG.md) · [Release notes](docs/RELEASE-0.8.1.md) ·
[Full feature inventory](docs/FEATURES.md)

## Modes

| Mode | Play |
|---|---|
| **Team DM** | USEC vs BEAR, continuous respawns and team kill/time limits. Default for new installations. |
| **Domination** | Capture and hold control points. Separate point/time limits, continuous team respawns and bot capture/defence assignments. Requires BigBrain and the bundled Arena companion. |
| **Gun Game** | Each kill advances your weapon; the ladder repeats after its final stage. Losing a stage on death is optional. |
| **Deathmatch** | Free-for-all or all bots against you, optional kill/time limits, finite or unlimited rounds. |
| **Tactical (WIP)** | Elimination rounds with a kit buy phase. Optional PitFireTeam squad play with 1–4 companions. |
| **Zombies (WIP)** | Increasing infected waves, ammunition refills and own gear or supplied kits. Optional PitFireTeam squad survival. |

Choose USEC or BEAR for Team DM and Domination. Team colors and the killfeed
follow your selection; your saved PMC faction stays unchanged.

## Maps

- Factory day/night, Labs, Labyrinth and three bounded Customs areas support
  Gun Game, Deathmatch, Team DM, Domination, Tactical and Zombies.
- [ArenaMapPort](https://github.com/maschine34675/ArenaMapPort/releases/latest)
  adds Equator, Bay5, Air Pit, Bowl, Iceberg, Chop Shop, Block, Fort and
  Skybridge. It requires your own supported Arena installation. Equator excludes
  PitFireTeam Zombies. Team DM and Domination score/timer monitors need
  ArenaMapPort 0.4.0 or newer; 0.3.0 works without monitors.
- ArenaMode 0.8.0 and 0.8.1 are made for **ArenaMapPort 1.0.0**, which adds Fort
  (`arena_prison`) and Skybridge (`arena_railwaystation`) to the seven earlier
  maps. With ArenaMapPort 0.7.0 Fort and Skybridge are not offered and everything
  else works as with ArenaMode 0.7.0. With 0.6.0 Block is not offered either, and
  with 0.5.0 Chop Shop is not offered; Equator, Bay5, Air Pit, Bowl and Iceberg
  keep working in Gun Game, Deathmatch, Team DM, Domination and Zombies. Tactical
  on Equator and Iceberg is offered, but 0.5.0 has too few distant spawn points
  there: a solo squad can arrive short or late and a PitFireTeam match can end as
  No Contest. ArenaMode offers each map only when the game has it and does not
  check the ArenaMapPort version, so install 1.0.0. Block is Arena's own name for
  its map `Arena_Yard`.
- Iceberg needs ArenaMapPort 0.5.0 or newer; with 0.4.0 Arena does not offer the
  map. Its Team DM and Domination use the original USEC west / BEAR east pockets.
  The crowd reactions on ArenaMapPort maps need 0.5.0 or newer as well.
- Tactical runs on Equator and Iceberg, solo and with PitFireTeam. Chop Shop
  supports Gun Game, Deathmatch, Team DM, Domination, solo Tactical and solo
  Zombies, with six participants recommended; PitFireTeam Tactical and Zombies
  are excluded there. Block supports every mode, solo and with PitFireTeam, with
  eight participants by default; its Team DM and Domination use the original
  USEC south / BEAR north pockets for 2v2 to 10v10. Fort and Skybridge support
  every mode, solo and with PitFireTeam, with eight participants by default. Their
  Team DM and Domination use the original pockets for 2v2 to 10v10: Fort USEC north /
  BEAR south, Skybridge USEC east / BEAR west. A PitFireTeam squad, possible in
  Tactical and Zombies, has not been run in the game on Block, Fort or Skybridge.
  Tactical's optional capture point exists on Factory and the nine ported maps
  only.
- Domination supports Factory day/night, all nine ported maps, Labs, Labyrinth
  and the three Customs areas (Industrial Center, Industrial Side, Customs Yard);
  never with PitFireTeam and not on whole Customs. Factory picks three separated
  points each match; Equator/Bay5/Chop Shop use one original point each, Air
  Pit/Bowl/Block/Fort/Skybridge two (Block, Fort and Skybridge: A and B) and
  Iceberg three (A/B/C). Labs and each Customs area have three points (A/B/C),
  Labyrinth one; the Customs areas use team sizes of 2 to 5.

## Features

- Faster movement/handling, double jump, bunnyhops, sliding and configurable
  stamina, medical and reload speeds.
- Twenty kits, picked in the **KITS** window of the map screen, plus your own
  kits built in its editor; a generated weapon ladder, backpack item/reload
  access and configurable player spawn protection.
- Your own gear as an alternative to supplied kits in Deathmatch, Team DM,
  Domination and solo Zombies.
- Health, shield, damage, movement, ammunition and weapon pickups; bots can seek
  useful pickups with BigBrain.
- Scoreboard, killfeed, health/armor/ammo panels, hitmarkers, damage numbers and
  announcer audio. Domination objectives share the main score panel.
- Bots fight at full strength from the first spawn. One difficulty step,
  **Maximum** (default) or **Reduced**, is chosen on the Arena map screen; only
  Gun Game still builds up over time.
- Team DM and Domination teams assemble faster: while they assemble, Arena lets
  up to 8 asset bundles load at once (F12, Performance, **Team Assembly: Bundles
  At Once**, 1 to 16; 1 is the game's own behaviour), and the HUD shows the
  elapsed time. Fort 10v10 Team DM took 13 to 17 s at 8 against 46 to 74 s at
  the game's limit on the faster test host.
  [Measurements](docs/reviews/TDM-ASSEMBLY-SPEED-20261129.md).
- Arena keeps the models of worn gear while the machine can afford it and
  releases them between raids when memory is tight (F12, Performance,
  **Release Raid Models**: `WhenMemoryIsTight` by default, `AfterEveryMatch` or
  `Off`). [Contract](docs/reviews/RAID-BUNDLE-RELEASE-20261130.md).
- Optional Akimbo and Molotov mutators, and an optional Translocator device
  (disabled by default, Arena only), all WIP. Molotov requires BigBrain; Akimbo and
  Molotov are not available in Zombies.
- Optional integrations for AI, maps, replay and body/camera replacement.
  [Reviewed versions and limits](docs/DEPENDENCIES.md).

Gameplay settings and the compact mutator controls are in the Arena menus;
advanced options remain in F12. Existing saved choices are preserved. Arena
match HUD and session indicators stay within their own Arena contexts.

## Install or update

1. Close EFT and SPT. Back up your profile and customized Arena files.
2. Extract **ArenaMode-0.8.1.zip** into the SPT installation root, merging
   `BepInEx/` and `SPT_Runtime/`.
3. Keep one copy of each Arena DLL and **Redeploy.Core 1.0.28**. This shared
   library is included; the standalone Redeploy mod is optional. Redeploy 1.1.4
   ships the same Core. ArenaMode 0.8.1 refuses to start with an older Core
   (1.0.27 or older), and you should never replace a newer Core with an older
   copy.
4. Start SPT and EFT, then select **ARENA**, or use the direct start below.

The Arena client, companion and helper belong in
`BepInEx/plugins/maschine-ArenaMode/`; the gate belongs in
`BepInEx/patchers/maschine-ArenaMode/`; the server belongs in
`SPT_Runtime/user/mods/ArenaMode/`. Core is directly under `BepInEx/plugins/`.

When upgrading a much older installation, remove duplicate flat Arena DLLs
from `BepInEx/plugins/`. Merge the former `BepInEx/plugins/ArenaMode/` folder
into `maschine-ArenaMode/`, preserving custom pickups/drafts. Preserve customized
`kits.json` and `ladder.json` before overwriting their supplied defaults. User
settings and profiles are not included in the ZIP.

BigBrain **1.5.0** is the reviewed baseline for Domination, directed bot pickup
pursuit and Molotov. Install BigBrain and its own prerequisites separately.
Arena's bundled companion remains inactive when BigBrain is absent. Other
optional mods and ported maps are separate downloads.

## Arena sessions and direct start

If your normal mod set prevents Arena play, **START ARENA · RESTART** restarts EFT
with the allowed plugins and a private local server/profile copy. The supported
local normal server saves and stops first. **RETURN TO SPT · RESTART** restores the normal
server/game launch. Closing EFT also asks the helper to stop the private server.

You can start without opening normal EFT first: run
`BepInEx/plugins/maschine-ArenaMode/maschine-ArenaMode.Session.exe`, select a
profile and choose **START ARENA**. The picker can create a desktop shortcut.
A brief normal-server start followed by the private-server start is expected:
normal SPT prepares and saves the profile before transfer, even with rewards off.
The direct helper requires the local SPT installation; it does not manage a
server running on another machine. [Direct-start details](docs/reviews/DIRECT-START-20261028.md).

**Arena shops** (optional, off by default): in this private session the traders can sell
weapons, gear and ammunition for 1 rouble each, the weakest items at Prapor and the best at Jaeger.
Ref keeps his own stock and GP prices, all open at loyalty level 4.
Switch it on at `https://127.0.0.1:6969/arenamode` **before** you start Arena,
save, and close that page: while it is open, Arena cannot switch over. Your normal
traders do not change, and what you buy lasts only for that session.
[Details](docs/reviews/SESSION-ECONOMY-20261225.md).

The shipped `arena-whitelist.json` records reviewed mods and versions. Recognized
versions that differ are still attempted in direct play and new private sessions;
the tooltip/log advisory does not exclude them. Identity, dependencies, deny
rules and mandatory protection/API checks still apply.

For squad play, use **PitFireTeam 1.1.4** on both client and server. Arena also supports
the earlier spawn flow through 1.1.2. For **Tarkova Cola**, stay on **4.0.2** or an earlier reviewed
build. Arena does not yet cover the new item return path in 4.1.3. On standalone SPT,
use HUD Breakout 1.4.2 without its separate `HudBreakout-FikaPatch.dll`.
[Version review and known issues](docs/reports/2026-12/WHITELIST-FORGE-AUDIT-20261212.md).

Put personal allow/deny choices in
`BepInEx/config/com.maschine.ArenaMode.whitelist.json`; updates preserve it.
`"unlisted": "allow"` permits unlisted mods except explicit denies. The shipped
denies are ORBIT, Questing Bots, Adaptive Bot Culling, ISB Special Forces and
Aishi. An explicit user allow can lift a default deny. Whitelisting is not a
compatibility guarantee. [Policy details](docs/ARENA-SESSION-20261021.md).

**Changing the whitelist is unsupported.** Editing the shipped list or using your
own file (above all `"unlisted": "allow"`, which switches the whitelist off) is at
your own risk: Arena problems in such a setup get no support, and errors are very
likely.

The helper log is `%LOCALAPPDATA%\maschine-ArenaMode\session\helper.log`.
Routine link details require `ARENAMODE_SESSION_DEBUG=1`; failures and lifecycle
events remain visible. [Logging](docs/LOGGING.md).

Each **START ARENA** moves the server logs of the previous session to
`%LOCALAPPDATA%\maschine-ArenaMode\session\logs\<UTC time>\` before the private
server tree is rebuilt. The newest 10 sessions are kept, at most 100 MB together.
A start shortly after a raid, with PitFireTeam installed, waits for PitFireTeam's
30 s post-raid window instead of showing the cancel dialog.
[Details](docs/ARENA-SESSION-20261021.md) · [Changelog](CHANGELOG.md).

With the server mod, an Arena raid whose bot receives a weapon without a magazine
produces a Warning in the server log naming the bot, the weapon and its slot.

## Profile and rewards

Arena restores your entry profile after each protected raid. Temporary kits,
loot and ordinary raid progression are discarded. Use the supported raid exit
or session return controls.

Optional **PROFILE REWARDS** are on by default for every profile that is not yet
registered, including existing ones; existing OFF choices stay off. At the next
normal server start ArenaMode.Server adds a small data block to the profile file.
It credits RUB mail and PMC XP only after Arena matches. Switch it off with the
rewards card in the Arena map menu. Eligible kills award **1,000 RUB + 100 PMC XP**;
DM/TDM wins add **10,000 RUB + 1,000 XP**, capped at **200,000 RUB +
20,000 XP per match**; Tactical round wins add the same only with its capture point
off. Gun Game/Zombies/Domination, and Tactical with the capture point on (the
default), award kills only. Private-session return processes accepted rewards
before normal EFT opens; direct play pays at the next normal server start.
RUB arrives by mail; XP is already credited and is not granted again on collection.

Uncertain old reward records are automatically discarded during normal startup.
This does not reset the normal profile. Recovery also handles stopped sessions
whose disposable data went missing. After a profile wipe, a backup restored from before rewards
were enrolled or a moved or copied install, the old reward folder (`user/arena-rewards/<profile>`) is renamed to `.archived-...`,
never deleted, and your reward choice is kept. [Reward details](docs/REWARDS-RUNTIME.md) ·
[Stopped-session recovery](docs/reviews/OFFLINE-STARTUP-RECOVERY-20261028.md).

Tarkova Cola **2.2.1+**, installed on both sides, can additionally transfer eligible
Zombie progress and newly earned achievements through the same reward switch.
ArenaMode includes the **4.0.0** catalog and protects its deferred Tombstone
item returns; older reward records remain valid. [Scope](docs/TARKOVA-COLA-COMPAT.md).

The whitelist also records **Fontaine FOV Fix 5.0.1** and its
**SPT Realism Common Lib 0.1.0** dependency. Bundled Core **1.0.28** handles their
physical-player state during replacement. Standalone Redeploy and protected Arena
body changes, aiming/firing and Cola offering protection passed the
[bounded native checks](docs/reports/2026-11/COLA-FOV-NATIVE-20261122.md).

Fail-soft startup: a problem with reward data pauses rewards with a server-log
Warning instead of stopping SPT, and a moved or copied installation starts as long
as every earlier Arena session was finished.

## Verification and known limits

The [29 October native sweep](docs/reports/2026-10/RELEASE-SWEEP-20261029.md) exercised all six
modes, all four ported maps, direct entry/return and standalone Redeploy on two
hosts. It covers representative short scenarios, not every mod combination,
full Tactical match, Gun Game ladder or long Zombie session.

ArenaMode accepts only SPT versions whose server was read for the profile
protection: 4.1.6 and 4.1.7. On any other version Arena refuses to start a raid
until a release names it; versions 0.4.0 to 0.8.0 accept 4.1.6 only. On 4.1.7 a
flea offer of yours that expires during a match comes back with the next server
start, and SPT's config presets do not apply in the separate Arena session
([review](docs/reviews/SPT-417-NATIVE-REVIEW-20261223.md)). No PitFireTeam squad has run on Block, Fort or Skybridge,
and Gun Game, Deathmatch above eight and a match played to its result have not
run on Fort or Skybridge. One EFT crash occurred with the bundle limit at 32 on
a slower host; the cause was not found, and the setting now ends at 16. What the
release binaries themselves ran is in the native release check of the
[release notes](docs/RELEASE-0.8.1.md).

A single native BotFirstAid exception occurred at one round end without a hang;
its exact cause remains unresolved and it did not recur in the final check.
Ported-map missing Books impact sounds and intermittent audio noise are recorded
in the limits of the published ArenaMapPort 0.4.0. WIP features remain WIP. See
the release page for final package hashes and any hash-specific scanner results;
older scans do not describe new binaries.

## License

Code is MIT. Audio, artwork and bundled notices have their own terms; retain
`docs/licenses/` with the installed package. See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
