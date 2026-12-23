<!-- ArenaMode description draft of 0.8.1 (Redeploy.Core 1.0.28, identical to the copy in Redeploy 1.1.4). Post it only together with the 0.8.1 package. Keep it short: lists and test details belong in the repository, this text links to them. -->
## {.tabset}

### Overview

ArenaMode adds arena matches against AI to SPT 4.1.6 and 4.1.7. Select **ARENA**
next to PMC and Scav, then choose a mode, map, equipment and mutators in the raid setup menu.

- Six modes: Team DM (the default for new installations), Domination, Gun Game,
  Deathmatch, Tactical (WIP) and Zombies (WIP).
- Bots fight at full strength from the first spawn; one difficulty step, **Maximum**
  (default) or **Reduced**, is chosen on the Arena map screen.
- Arena kits chosen in a KITS window, your own kits, a weapon ladder and own gear
  in Deathmatch, Team DM, Domination, Zombies and PitFireTeam Tactical.
- Scoreboard, assists, killfeed, hitmarkers, health/armor and weapon panels.
- Profile restoration on exit: Arena loot, XP and quest changes are not kept.
- Optional profile rewards, **on by default**: RUB mail and PMC XP for eligible kills
  and round wins (see *Profile rewards*).
- Single-player only. **Fika is not supported**; with Fika installed Arena stays unavailable.
- Arena runs only with **whitelisted mods**; with other mods installed it restarts the
  game into a filtered Arena session (see *Whitelist*).
- **Direct start:** run `maschine-ArenaMode.Session.exe`, choose a profile and start
  Arena without opening normal EFT first.

Repository, full documentation and release notes:
[github.com/maschine34675/ArenaMode](https://github.com/maschine34675/ArenaMode).

### Modes

- **Gun Game:** each kill advances your weapon. Respawn at the current stage;
  the ladder repeats after the final weapon.
- **Deathmatch:** free-for-all or all bots against you. Choose rounds, a
  per-round kill/time limit, or continuous play without limits.
- **Team DM:** USEC against BEAR (choose your side), with respawns and team
  kill/time limits.
- **Domination:** capture and hold control points for team score, with continuous
  team respawns and separate score/time limits (300 points / ten minutes by default).
  One to three points depending on the map. Optional DynamicMaps shows the live points
  on the map and minimap. **Requires BigBrain 1.5.0 or newer.**
- **Tactical (WIP):** round-based elimination. Solo defaults to 1v5 with a card-style
  kit buy menu; the enemy squad's gear is lighter in rounds 1 and 2. With PitFireTeam,
  bring 1–4 companions against five opponents. An optional capture point, on by
  default, can decide a round.
- **Zombies (WIP):** increasing waves with special waves at Maximum, ammunition
  replenished between waves. Solo death ends the match; a PitFireTeam squad can keep
  fighting after your death.

### Maps and mutators

#### Maps

- Factory (day and night), Labs, Labyrinth, and the Customs areas Industrial Center,
  Industrial Side and Customs Yard (whole Customs is not offered).
- With **ArenaMapPort 1.0.0** (separate download): Equator, Bay5, Air Pit, Bowl,
  Iceberg, Chop Shop, Block, Fort and Skybridge. A few mode limits apply on the small maps
  (no PitFireTeam Zombies on Equator and Chop Shop, no PitFireTeam Tactical on Chop Shop).
  Use 1.0.0: Arena does not check the ArenaMapPort version, and older versions lack the
  newer maps or give Tactical on Equator and Iceberg too few spawn points (late arrivals,
  No Contest).
- Choose participant totals and team sizes on the map screen, within each map's
  limits. Team DM and Domination on the ported maps start each team in a fixed team
  box, 2v2 to 10v10. Team DM teams assemble in about a quarter of the time
  (Performance > *Team Assembly: Bundles At Once*, default 8).

#### Mutators

- Movement: faster movement, double jump, bunnyhop, air control, sliding, airborne
  hip fire and vaulting, behind one master switch.
- Handling: faster drawing, reloading, magazine packing and medical use; backpack
  items and magazines, automatic medical quickslots, instant search.
- Arena HUD and announcer, kill skull, burst damage, detailed panels and a
  scoreboard with damage-share assists; team tracer/laser colours and friendly fire.
- Pickups in Deathmatch and Team DM: health, shield, double damage, jump boots,
  unlimited ammo and an M60.
- Visible bot spawn protection in the team boxes of the ported maps.
- Akimbo pistols (WIP), an additional Molotov (WIP) and an optional Translocator
  (WIP, disabled by default).
- Killcam replays with Killcam installed; team spectating works without it.

The complete feature list is in the repository's
[feature inventory](https://github.com/maschine34675/ArenaMode/blob/master/docs/FEATURES.md).

### Setup and controls

- Requires **SPT 4.1.6 or 4.1.7**. On any other SPT version Arena refuses to start a raid.
- Close the game and server, then extract the release into the SPT folder containing
  `EscapeFromTarkov.exe`, keeping its directory structure. Client and server are both
  required: the client lands in `BepInEx/plugins/maschine-ArenaMode/` (its session gate in
  `BepInEx/patchers/maschine-ArenaMode/`), the server in `SPT_Runtime/user/mods/ArenaMode/`.
- When updating, keep your settings and custom files and remove duplicate old Arena
  DLLs. Keep exactly one `maschine-Redeploy.Core.dll` (the supplied Core 1.0.28) in
  `BepInEx/plugins/`; with a missing or older Core Arena disables itself at startup, so
  fix the file and restart. The full Redeploy mod is not required.
- Install optional mods (ArenaMapPort, BigBrain, PitFireTeam, ...) separately, with
  their own prerequisites.
- Start server and game, select ARENA, then configure and enter the match. Invite
  1–4 PitFireTeam companions first if using a squad mode. With PitFireTeam installed, a
  start right after a raid waits for its saving instead of showing the cancel dialog.
- Over a session Arena manages the memory of worn-gear models itself (Performance >
  *Release Raid Models*). Changes of 0.8.1:
  [CHANGELOG](https://github.com/maschine34675/ArenaMode/blob/master/CHANGELOG.md).

Default controls:

- **F9:** scoreboard and live Arena settings.
- **Backspace:** give up the current life; ends solo Zombies.
- **Escape:** raid menu / leave match.
- **Left/right mouse** while spectating: cycle targets.
- **F12:** advanced settings, if a BepInEx configuration UI is installed.

Most switches are in the map-screen Mutators panel. Server settings are also
available at the SPT server's HTTPS address plus `/arenamode`.

### Whitelist

Many third-party mods break Arena raids, so Arena runs only with mods on its whitelist.
The list ships with the release (`arena-whitelist.json`, next to the client DLL) and
names each allowed mod with its reviewed version; a different recognised version is still
attempted, with a warning, while identity, dependency and protection checks still apply. It also denies ORBIT, Questing Bots, Adaptive Bot Culling, ISB Special Forces
and Aishi. **Current list:**
[arena-whitelist.json](https://github.com/maschine34675/ArenaMode/blob/master/assets/arena-whitelist.json)
in the repository (your download carries the list of your version).

- **Only whitelisted mods installed:** Arena plays directly on your normal server.
- **Other mods installed:** the ARENA button shows `MOD CONFLICT`, names the mods on
  hover and offers **START ARENA · RESTART** (click twice). The game restarts (about two
  minutes) with only the whitelisted mods, against a private copy of the SPT server and a
  **disposable copy of your profile**; **RETURN TO SPT · RESTART** brings your full setup
  back. Profile changes made in the session are discarded (rewards are paid separately,
  see *Profile rewards*). Items and traders of mods the session leaves out are missing from
  that copy only and are back afterwards. Closing the game by hand also ends the private
  server.
- Session switching needs a local SPT server in `SPT_Runtime` beside the game. Your normal
  server saves and stops while the session runs (a short start and stop before the private
  server is expected). The first start is slow while the server is copied; the copy and the
  helper log live in `%LOCALAPPDATA%\maschine-ArenaMode\session`, which you delete when
  uninstalling. The session keeps the server logs of earlier sessions there.

**Changing the whitelist is unsupported.** The shipped list is replaced by every update.
Editing it or using your own
`BepInEx/config/com.maschine.ArenaMode.whitelist.json` (above all `"unlisted": "allow"`,
which switches the whitelist off) is at your own risk: Arena problems in such a setup
get no support, and errors are very likely. How the session and the user file work:
[README, Arena sessions](https://github.com/maschine34675/ArenaMode#arena-sessions-and-direct-start).

### Compatibility

Main integrations (optional unless marked):

- **BigBrain 1.5.0+:** required for Domination; also used for bot pickups and Molotov.
- **PitFireTeam 0.10.0 or 0.10.3+** (not 0.10.1/0.10.2): 1–4 companions in Tactical and
  Zombies (reviewed 1.1.4; saved companions of 1.1.3 and 1.1.4 are supported, 1.1.2 and
  older keep working).
- **SAIN 4.5.1+**, **APBS 2.4.1+:** bot behaviour and equipment adapters.
- **ArenaMapPort 1.0.0:** the nine ported maps.
- **Killcam 1.0.0:** death replays (DeathReplay enabled).
- **DynamicMaps 1.2.1+:** live Domination objectives and corpse-marker cleanup.
- **SVM 2.2.3+:** its raid-end settings do not bypass Arena's protected raid end.
- **Tarkova Cola 2.2.1+:** temporary perks and protected Zombie research transfer. Stay on
  4.0.2 or older with Arena; 4.1.3 is not covered.
- **HUD Breakout 1.4.2:** the main plugin, without its separate Fika patch DLL.
- Many HUD, camera and handling mods (FOV Fix, VisualAssist, WTT Armory, Recoil Rework
  Legacy, Continuous Healing, ...) stay attached to the player after a respawn through
  the bundled Redeploy.Core.

Every integration with its versions, what was tested in the game and its limits:
[Dependencies and compatibility](https://github.com/maschine34675/ArenaMode/blob/master/docs/DEPENDENCIES.md#optional-features-and-targeted-adapters).
Whitelisting a mod is not a compatibility guarantee, and a mod you allow yourself runs
without any adapter.

### Profile rewards

Profile rewards are **on by default** for every profile that is not yet registered
(an existing OFF choice stays OFF). Switch them off with the rewards card in the Arena
map menu. At the next normal server start the server mod adds a small data block to the
profile file; back up your profile first.

- Per eligible kill: 1,000 RUB + 100 XP. Per DM/TDM round win (and Tactical round win
  with its capture point off): 10,000 RUB + 1,000 XP. At most 200,000 RUB + 20,000 XP
  per match.
- Gun Game, Zombies, Domination and Tactical with the capture point on pay kills only;
  no-contest results do not pay.
- With Tarkova Cola installed on both sides, Zombie research and achievements can
  transfer to the normal profile.
- RUB arrives as mail and XP is credited when you return to the normal session, or at
  the next normal server start after direct play. After a profile wipe or a restored
  backup the old reward folder is renamed to `.archived-...`, never deleted. Details:
  [README, Profile and rewards](https://github.com/maschine34675/ArenaMode#profile-and-rewards).

### Notes and credits

- In Arena raids quest, achievement and XP notifications, the extraction list, the
  item-loss warning and the post-raid XP page are suppressed on purpose.
- Known limits: some kits cannot fit large spare magazines (M60 boxes, the Enforcer
  Grizzly); Amand's Graphics can change the ambient colours on the ported maps; optional
  HUDs and sounds can overlap with Arena's, configure them separately. PitFireTeam squads
  on Block, Fort and Skybridge have not been run in the game. High bot counts
  depend on hardware, map and installed AI mods; defaults are not a performance guarantee.
- The unsigned `maschine-ArenaMode.Session.exe` has a few unresolved generic VirusTotal
  detections; the exact reports and hashes are on the
  [GitHub release page](https://github.com/maschine34675/ArenaMode/releases). They are not
  confirmed false positives; an antivirus block can prevent session switching and direct
  start.
- Report problems with the mode, map/area, versions and relevant client/server logs.
  Remove private information before sharing; do not post full profiles.
- Original code/documentation: MIT. Media licenses are separate; keep the
  supplied notices when redistributing.
- Adapted HUD behavior: Drexira's DragonDen.Hitmarker and DragonDen.Killfeed,
  MIT. Shared respawn library: Redeploy.Core by maschine, MIT.
- Icons: [Lorc and Skoll / game-icons.net](https://game-icons.net/), CC BY 3.0.
- Customs preview: [Shebuka / Tarkov.dev](https://github.com/the-hideout/tarkov-dev-svg-maps),
  ground layer via acidphantasm's DynamicMaps, adapted to grayscale by maschine;
  CC BY-NC-SA 4.0.
- Audio: [IENBA](https://freesound.org/people/IENBA/sounds/762911/) and
  [User391915396](https://freesound.org/people/User391915396/sounds/570335/), CC0.
  Announcer recordings were supplied from an ElevenLabs Creator workflow for
  ArenaMode; they are not a CC/MIT voice pack for separate reuse.
- Weapon-category pictures were generated with OpenAI; the remaining original
  symbols and Molotov presentation are ArenaMode work. Full sources and terms
  are listed in `THIRD-PARTY-NOTICES.md` and the asset notices.

Unofficial mod; not affiliated with or endorsed by Battlestate Games.

{.endtabset}
