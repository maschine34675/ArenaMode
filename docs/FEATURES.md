# ArenaMode — complete feature inventory

Source inventory of **ArenaMode 0.8.1** (2026-12-23, no new features against 0.8.0 of 2026-12-12; 0.7.0 inventory of 2026-11-22, 0.6.0 inventory of 2026-11-15, Block added 2026-11-21; Fort and Skybridge added 2026-11-29, merged into `master` the same day), including Block, Fort, Skybridge, Chop Shop, Iceberg, the crowd
reactions, Domination, direct session start, profile recovery and the current
compatibility additions.
This lists implemented behavior, including smaller changes accumulated during development. It is not
a list of future plans or a claim that every combination has passed a recent
in-game test. Defaults below are code defaults; existing saved settings can
differ. Features apply to Arena unless an explicit exception is described.

For installation and configuration, see the [README](../README.md). For exact optional
mod versions, see [Dependencies](DEPENDENCIES.md). Asset rights are separate from
features and are recorded in [Third-party notices](../THIRD-PARTY-NOTICES.md).

Contents: [Menus](#1-native-menus-and-match-setup) ·
[Modes](#2-game-modes-and-scoring-rules) ·
[Movement](#3-player-movement-and-handling) ·
[Equipment/combat](#4-equipment-inventory-medicine-and-combat) ·
[Pickups](#5-pickups-and-powerups) ·
[Teams](#6-team-identification-and-friendly-fire) ·
[HUD/scoring](#7-scoreboard-hud-and-feedback) ·
[Audio](#8-announcer-and-sound) ·
[Replay/exit](#9-death-replay-spectating-and-exit) ·
[Maps](#10-maps-areas-and-environment) ·
[Bots/difficulty](#11-bot-behavior-and-difficulty) ·
[Protection/performance](#12-profile-protection-stability-and-performance) ·
[Configuration/tools](#13-configuration-integrations-and-authoring-tools) ·
[All mutators](#14-complete-map-screen-mutator-list) ·
[Limits](#limits-and-items-not-to-advertise-as-complete).

## 1. Native menus and match setup

- An **ARENA** character choice beside PMC and Scav; both the button and the
  character model select it.
- An Arena character preview, with own gear or illustrative supplied equipment
  reflected in the subsequent confirmation/deployment flow. The mannequin is
  not a promise of the exact randomly drawn kit. The redundant map-screen avatar
  is hidden. Preview lifetime handling avoids the earlier model jitter and
  leftover equipment appearing in later inventory previews.
- Playable modes: **Gun Game, Deathmatch, Team DM, Domination,
  Tactical (WIP), Zombies (WIP)**. New installations default to Team DM;
  existing choices are preserved. Short descriptions keep stable vertical
  alignment; details and mutator help use tooltips. Capture the Flag remains
  a disabled preview. Domination is selectable when its BigBrain support is ready.
- Native map filtering, mode-specific equipment choices, participant/team-size
  controls, time choices and match rules in the map-selection screen.
- Own gear versus Arena kits is offered for Deathmatch, Team DM, Domination
  and Zombies played alone (one saved preference per mode, Arena kits the
  default except Zombies) and for PFT Tactical, which defaults to own gear;
  only the PMC receives a kit, while companions keep their equipment. PFT
  Zombies keeps own gear automatically. Gun Game keeps its ladder and solo
  Tactical its buy economy. Invited PFT companions restrict selection to their
  two supported modes; Tactical displays the actual party size, such as 3v5
  PFT, and the Tactical and Zombies descriptions name the PitFireTeam option
  ("PFT optional") for a solo player.
- Customs area selection includes a map preview with the actual polygon
  highlighted; thumbnails remain visible without the long vanilla description.
- Bay5, Equator, Air Pit, Bowl, Iceberg, Chop Shop, Block, Fort and Skybridge have gold labels without the old `Arena:` prefix and their
  own positions on the map overview (Air Pit, Bowl, Iceberg, Chop Shop, Block, Fort and Skybridge keep ArenaMapPort's native position; since ArenaMapPort 0.3.0 its map-position integration keeps every optional marker at MapPort's native position, and Iceberg's sits under the Arena mode panel until MapPort moves it). Bay5 supports its native time choices;
  Factory and Equator use Day/Night labels; Equator's night phase retains
  its rainy weather.
- Mutators are embedded directly in the screen, with active/inactive colors
  and explanations when a feature cannot be used. They are locked once the
  raid is armed or active; unavailable settings do not silently enable a mod.
- Optional skip of the intermediate game-settings, insurance and confirmation
  screens, plus a shortened deployment countdown (1 second by default).
  The confirmation screen remains whenever PitFireTeam is installed, preserving
  its companion setup.
- Clear assembly/readiness and countdown notices. Tactical's combat-start
  announcement waits until opponents are ready, rather than firing on entry.

Sources: [native selection](../ArenaMode.Client/Session/ArenaSideSelectionView.cs),
[preview flow](../ArenaMode.Client/Session/Preview/ArenaPreviewFlow.cs),
[map layout](../ArenaMode.Client/Session/ArenaMapPanelLayout.cs),
[ported-map presentation](../ArenaMode.Client/Session/ArenaPortedMapPresentation.cs),
[mode catalog](../ArenaMode.Client/Modes/ArenaModeCatalog.cs).

## 2. Game modes and scoring rules

### Gun Game

- A kill advances the held weapon; compatible ammunition and spare magazines
  accompany the replacement. The equipment kit supplies the rest of the gear.
- A generated ladder draws weapons from increasing power bands rather than
  choosing an arbitrary unordered sequence. The shipped pool is broader than
  one match's ladder; the default generated ladder has 24 stages.
- Completing the ladder starts another cycle. Optional fresh draws on a cycle
  and an optional lost stage on death; the normal respawn retains the stage.
- Announcements for the final weapon and ladder completion.
- The first three selected, validated stages preload during the loading screen.
- Select the total participant count, including the player; Arena replaces
  casualties while respecting that total.
- Difficulty builds up over the map's ramp time. A bot's gear is fixed when its
  profile is generated, so before a PMC is requested Arena drops pooled profiles of
  that PMC type that lag more than 5 gear levels behind the ramp and has fresh ones
  generated. Scavs and bots that already exist are not touched.

### Deathmatch

- The earlier Endless and Rounds modes are combined into **Deathmatch**.
- Choose **free-for-all** or **all bots against the player**.
- Choose finite or unlimited rounds, with an optional per-round kill limit
  and/or time limit. Finite rounds need a finishing condition; without either
  limit, play is continuous rather than creating empty round breaks.
- FFA's kill limit can be reached by any participant; all-vs-player uses the
  player's kill count. Round and match results are distinct from score points.
- Arena-kit respawns, round intermissions and a configurable total population.
  Round changes can reissue equipment or only heal in place, depending on the
  advanced round-respawn preference; with own gear the reissue restores the
  entry loadout.

### Domination

- USEC/BEAR teams capture and hold points; kills do not replace objective score.
  Players respawn continuously and bots receive capture/defend assignments while
  retaining native combat and self-care. Requires BigBrain and Arena's companion.
- Factory day/night chooses three points per match from eight surveyed seeds,
  separated by at least 12 horizontal metres. Equator and Bay5 use one original
  anchor each; Air Pit, Bowl, Block, Fort and Skybridge use two (the last three are their two capture-point light roots, menu "Hold 2 points"; Fort's and Skybridge's heights are the collider floors under the roots), Iceberg three (A/B/C, the authored trigger
  centres), Chop Shop one ("X", the capture-point light root; menu "Hold 1 point"). The Lab has three points
  (A/B/C on floor 1) and The Labyrinth one (X), and each of the three Customs areas three (A/B/C), all chosen at
  match start from surveyed seeds with fallbacks and at least 15 horizontal metres between points; in a Customs
  area the team size (2 to 5 per side) is the Team Deathmatch setting
  ([vanilla maps](reviews/DOMINATION-VANILLA-MAPS-20261113.md)). Whole Customs and the other maps do not offer this mode.
- Separate score/time controls default to 300 points and ten minutes. Either
  limit can be disabled; both off permit continuous play. Rules freeze at start.
- Capture-valid, reachable bot approaches, pickups clear of objectives,
  ownership rings and one integrated score/objective HUD. Ported-map monitors
  (ArenaMapPort 0.4.0 or newer, published 2026-10-30) display objective scores. Profile
  rewards pay eligible kills since 2026-11-08 (KillsOnly, no win bonus; see Rewards).
- Optional DynamicMaps displays the live objective IDs and their neutral,
  USEC/BEAR or contested colours only during Domination. Coordinates come from
  the current round, including Factory's random layout; other modes keep their map unchanged.

Sources: [routes and options](reviews/DOMINATION-OPTIONS-ROUTES-20261027.md),
[DynamicMaps objectives](reviews/DOMINATION-MAP-MARKERS-20261101.md),
[ported anchors](reviews/DOMINATION-PORTED-20261026.md),
[The Lab, The Labyrinth and the Customs areas](reviews/DOMINATION-VANILLA-MAPS-20261113.md),
[native sweep](reports/2026-10/RELEASE-SWEEP-20261029.md).

### Team Deathmatch

- Independent **USEC vs BEAR**, without requiring PitFireTeam. Select your team
  on the map screen; the initial default follows your PMC faction. The choice
  determines allies and team starts/respawns without changing your profile or gear.
- **USEC blue / BEAR red** consistently identify teams in tracers, lasers,
  Arena lighting, friendly markers, killfeed and score accents. Other modes keep
  their configured colors.
- ArenaMapPort score monitors show **BEAR left / USEC right**, with matching
  score colors, alive counts and match clock. The integration is optional and needs
  ArenaMapPort 0.4.0 or newer (published 2026-10-30); with 0.3.0 no
  monitors appear and everything else works.
- Continuous replacement of dead participants into fixed faction slots.
- Visible protection for newly spawned bots on both teams **only in Equator,
  Bay5, Air Pit, Bowl, Iceberg, Chop Shop, Block, Fort and Skybridge Team DM and Domination**, where initial and replacement bots use fixed team
  boxes. Other maps do not grant bot spawn protection; player protection is
  unchanged. The configured duration defaults to **4 seconds** and starts in live
  combat when the bot is active. Firing, throwing a grenade or dealing outgoing
  damage ends the shield immediately.
- Team kill and time limits; defaults are **50 kills / 10 minutes**. The result
  can be a win, loss or draw. Readiness and countdown precede live combat.
- Giving up the current life awards a kill to the opposing team.
- Whole-map team sizes are selectable within map limits. Customs areas support
  **2v2 through 5v5**; Equator uses its north/south team boxes for both initial
  spawns and respawns.

### Tactical (WIP)

- Eliminate the opposing squad to win a round. Solo defaults to **1v5**;
  advanced settings can change the solo squad and timing.
- Optional **capture point** (default on, `Tactical/Objective`), solo and PitFireTeam: on
  Factory, Bay 5, Air Pit, Bowl, Block, Fort and Skybridge (Block: solo ran natively on 2026-11-21, a PitFireTeam squad did not; Fort and Skybridge ran solo natively on 2026-11-29, a PitFireTeam squad did not), and since 2026-11-13 on Equator, Iceberg and (solo) Chop Shop (there the
  point was resolved and announced in every round of the native runs of 2026-11-13; no hold was run), one
  verified point of the Domination layout appears after
  60 s of combat (`ObjectiveAfterSeconds`, 0-300); the side that holds it alone for 10 s
  (`ObjectiveHoldSeconds`, 3-60) wins the round. Both sides on the point freeze the hold, an
  empty point resets it, elimination still ends a round first and the round timer is
  unchanged. With BigBrain installed the enemy squad spreads out across the middle of the
  arena until the point appears instead of rushing the player; PitFireTeam
  companions are never driven, and in the team arena the squad leaves the point once the
  PMC is down. A ring, a beam and a `POINT` label mark the point; the status line adds
  `POINT in 23s`, `POINT you 40%`, `POINT enemy 60%`, `POINT contested`. Maps without a
  layout and areas play by elimination (`no capture point here`); the menu copy promises the
  point only where there is one. With the point on, profile rewards pay kills only (no server
  round-win reward; the in-raid roubles bonuses are unchanged), like Domination. The appear
  and hold times are read at each round start.
- **Opening rounds (2026-11-19, solo only, [contract](reviews/TACTICAL-OPENING-ROUNDS-20261119.md)):**
  the enemy squad's gear is lighter in rounds 1 and 2 and full from round 3 (Maximum, default map: bot
  equipment level about 25, 45, then 66; Reduced 15, 27, then 40; a map whose opening is less than one
  gear tier below its top level plays that round at the top level). The client reports the round over
  `/arenamode/tactical-round` (at the match start and after each round), the server writes the band of
  the last accepted round and a round's squad request waits at most 3 s for the acknowledgement, only
  where the stage changes; `ArenaTacticalFreshGearPatch` replaces pooled PMC profiles outside the
  acknowledged band (two purges per level). The buy screen shows its own line (`Enemy squad this round:
  light gear` / `medium gear`, once `Enemy squad from now on: full gear`) when the feature applies, the
  squad is PMC and the round's report is acknowledged. Protected PitFireTeam Tactical keeps native
  gear. Scav squads get the server band but no purge and no line. Played natively on 2026-11-20 at both
  steps ([report](reports/2026-11/GPU-OPENING-ROUNDS-ACCEPTANCE-20261120.md)).
- Doors a round left open are shut at the next round start (`CloseDoorsAtRoundStart`,
  default on); doors the map itself starts open, locked, broken and blocked doors and doors
  with map-script triggers are left alone.
- Solo kit buy phase, kill income, win/loss bonuses and retention of purchased
  kit selection while alive; that selected kit is refreshed for the next round.
  There is no own-gear option for solo Tactical: the gear is earned in the match.
  The buy menu reports the **front plate's** armor class. It draws the catalogue
  as cards (picture, classes, price; a kit above the purse stays visible) with
  NO PURCHASE, READY and CLOSE; the plain window is the fallback when the card
  screen cannot be built. [Contract](reviews/KIT-PICKER-20261110.md)
  Without a first purchase, the cheapest buildable starter kit is free. After
  death without a purchase, the best affordable kit is selected automatically;
  if none is affordable, the cheapest buildable kit is free again.
- Optional PitFireTeam: **player plus 1–4 invited companions against five
  enemies**, using own gear (default) or one supplied PMC kit instead of the
  solo kit economy. The menu choice never replaces companions' equipment.
- The match continues after player death; watch the remaining combatants and
  return at the next round. Fallen companions are rebuilt for subsequent rounds.
- Multiple protected team rounds; default target **three round wins**.
- At the PFT round time limit, surviving team members decide the result. Two
  consecutive drawn rounds end the match as a draw. A surviving PFT PMC retains
  the current body and gear between Tactical rounds; the dead PMC receives the
  captured entry combat loadout on return. This differs from Zombie wave refill.
- PFT round changes wait for teardown, loadout restoration and complete new
  rosters. Failed assembly ends as **no contest** instead of starting an
  incomplete team. Solo can proceed with a partially assembled opposing squad
  after its assembly timeout.
- Escape remains available during countdown and spectating.

### Zombies (WIP)

- Arena-controlled waves of EFT infected, with separate limits for simultaneous
  enemies and total wave size. Defaults: **32 alive / 50 first wave / +20 per
  wave / own gear**. The menu exposes these population settings.
- A readiness-dependent countdown before the first wave and between waves;
  default intermission **10 seconds**.
- Individual spawn requests default to **0.2 seconds** apart; **20%** of infected
  are pistol-armed shooters by default.
- Early waves favor slow melee infected; later waves vary the slow/fast mix.
  The difficulty step works on top of that (see the difficulty section below):
  at Maximum the slow share fades and the shooter share grows wave by wave, at
  Reduced the mix stays and at most 24 infected are alive at once.
- **Special waves at Maximum:** every fifth wave from wave 5 is ALL RUNNERS (no
  shooters, no slow infected; waves 5, 15, ...) or ALL SHOOTERS (every infected a
  shooter; waves 10, 20, ...), announced as text before and at the start of the
  wave. Exactly 0 % shooters never gets ALL SHOOTERS and exactly 100 % has no special
  wave at all (every wave is already all shooters); Reduced has none. The menu row
  ALIVE AT ONCE shows the effective value first at Reduced when the cap bites
  (`24 (setting 32, Reduced)`). A growth of the alive limit after wave 11 was measured
  on 2026-11-19 and is not built: the ceiling stays 32
  ([contract](reviews/ZOMBIE-ESCALATION-20261119.md)).
- **Solo has one life.** Death ends the match after any selected replay; it does
  not respawn the player into the current wave.
- Optional PFT squad with **1–4 companions**. Surviving members can finish a
  wave after the player's death. Fallen members return for the next wave; a
  complete wipe ends the match.
- Ammunition is replenished between cleared waves. Protected PFT entry gear
  and health are restored for the surviving player as well as fallen members.
- Solo own-gear play also restores the entry combat loadout; kit play refills
  the current kit instead of drawing another. A refill can move the player
  slightly to a safe replacement position. Consumed protected-container supplies
  are not duplicated by this combat-loadout refill.
- Optional shooter proportion and stuck-wave recovery controls in advanced
  settings. Zombie Crowd is a separate opt-in harder-horde setting, including
  controlled recall of distant stragglers; it is not the normal Fast Bots boost.
- Individual confirmed stuck infected are retried and replaced without kill
  credit; a replacement still belongs to the current wave. Conservative distance,
  visibility, combat and identity checks prevent ordinary combat from qualifying.
- The final stuck-wave fallback defaults to 100 seconds without an ordinary infected death while
  the wave is saturated. It clears remaining active infected administratively;
  pending spawns still run. This is not a 100-second limit on every wave.
  A zero timeout disables both recovery stages.
- Native pursuit and melee share two complete planning jobs per frame with fair
  deferral. Existing movement and attacks continue; this is not a fixed count of
  nested NavMesh searches or a measured FPS claim.
- Repetitive infected voices are budgeted, and redundant PFT work for native
  infected is reduced without removing their combat AI.

Sources: [mode implementations](../ArenaMode.Client/Modes),
[Deathmatch rules](reviews/DEATHMATCH-MODE-REVIEW.md),
[TDM match flow](reviews/TDM-MATCH-FLOW-REVIEW.md),
[variable PFT squads](reviews/PFT-SQUAD-SIZE-REVIEW.md),
[Zombie countdown/refill](reviews/ZOMBIE-WAVE-REFILL-20261015.md).

Participant totals include the human: **2–24 in DM/Gun Game**, **4–24 in Team
DM** (and in Domination on Factory, Labs and Labyrinth) in even steps, or **4–20 in Team DM and Domination on the team-box maps** (Equator,
Bay5, Air Pit, Bowl, Iceberg, Chop Shop, Block, Fort, Skybridge). Defaults are Equator 4, Chop Shop 6 (8 from 2026-11-13 to 2026-11-22; a count you saved stays), Bay5, Air Pit, Bowl, Iceberg, Block, Fort and Skybridge 8,
Labs 16, Labyrinth 8 and otherwise 10; Customs Team DM and Domination separately
default to 2v2 (the area team size, 2 to 5 per side). These are menu defaults, not hardware performance guarantees.

## 3. Player movement and handling

**FAST MOVEMENT** is the common master switch for Arena movement bonuses and
abilities. Individual preferences remain saved when it is off. Bot movement,
leg-injury penalty reduction, elite skills, medical-use speed and magazine-loading
speed have separate controls.

| Implemented change | Behavior / limit |
|---|---|
| Walking and sprinting | Defaults 1.25× walk/strafe and 1.3× sprint, with an additional 1.1× horizontal motion scale. |
| Inertia and strafing | Reduced inertia/direction-change delay, configurable strafe smoothing and quicker lean. |
| Weight | Carry-weight thresholds default to 2×, reducing overload penalties without deleting item weight. |
| Stamina | Optional unlimited movement and aiming stamina. |
| Bushes | Optional removal of bush movement slowdown. |
| Aiming | 1.5× ADS transition; default removes 70% of the native ADS movement penalty. ADS input can cancel a sprint directly. |
| Jump height | Configurable normal jump height, default 1.3×. |
| Jump reliability | A fresh tap can recover an unheld stale vault timer; 150 ms of physically witnessed ledge grace uses normal first-jump strength. |
| Double jump | One extra jump while airborne, including after walking off an edge; ledge grace preserves this separate credit. |
| Bunnyhop | Correctly timed landing jumps carry momentum and build a bounded speed bonus, up to 25%; enabled by default. No hold-to-auto-hop. |
| Air control | Steer horizontal travel while airborne; the default turn-rate control is 80 degrees/second. |
| Airborne hip fire | Supported jump hip fire, with the ready weapon position restored during sprint jumps. Reload/malfunction restrictions remain; airborne ADS is blocked. |
| Air vault | Re-enter a valid native vault/climb from the air when the obstacle is within reach; not unrestricted wall climbing. |
| Vault speed/reach | Defaults 1.6× speed / 1.3× reach. Reach geometry changes take effect on the next player body. |
| Slide | Crouch during a sprint or shortly before landing to slide. Collision-reduced momentum carries through slide/jump transitions; native headroom and stamina still apply. |
| Falling/landing | Optional no fall damage; landing slowdown duration defaults to half its native duration. |
| Draw/holster/reload | Separate animation-speed controls, each defaulting to 1.5×; alternate UIFixes reload handling is accounted for. Underbarrel-launcher reloads and malfunction repair retain native timing. |
| **Walking during surgery/splinting** | **CMS, Surv12 and leg-fracture treatment allow walking at up to 1 m/s.** Follows FAST MOVEMENT; sprinting, jumping, going prone and vaulting remain blocked during treatment. |

Movement changes follow the current local player across respawns. Disabling the
master gates its bonuses without overwriting saved individual multipliers;
already initialized vault-reach geometry changes on the next body. Collision,
obstacle reach and weapon-operation rules still matter.

Sources: [movement settings](../ArenaMode.Client/Config/Settings.cs),
[surgical walking](reviews/SURGICAL-WALK-REVIEW.md),
[air movement](reviews/AIR-MOVEMENT-REVIEW.md), [bunnyhop](reviews/BUNNYHOP-REVIEW.md),
[reload handling](reviews/RELOAD-HANDLING-REVIEW.md),
[movement implementation](../ArenaMode.Client/Movement).

## 4. Equipment, inventory, medicine and combat

- **20 supplied kits**, plus generated weapon/ammunition/attachment variants.
  Optics and useful attachments are selected within compatibility rules; empty
  scope-ring arrangements used only as reflex mounts are filtered out.
- Random kits are the default, with immediate repeats avoided when another
  buildable kit exists; fixed selection is available. Per-raid variants prefer
  CQB optics and do not add thermal/night optics or scopes above 4×. A weapon
  without a valid optic path may still use iron sights.
- The map screen's **KITS** window picks the kit of the base draw, or the random
  draw, from cards with the game's own item pictures, armour and helmet class,
  value and contents, and keeps a favourites list. A raid holds the choice it
  was armed with; the per-raid attachment draw stays.
  [Contract](reviews/KIT-PICKER-20261110.md)
- Own kits: copied from any kit and edited per slot in the KITS window from the game's
  default builds, checked by structure and engine rules before every save, priced at
  the handbook sum, issued exactly as built in every mode up to the dearest stock kit's
  price and sold in solo Tactical at any price. One file under BepInEx/config.
  [Contract](reviews/CUSTOM-KITS-20261110.md)
- Invalid/unfinished game templates are excluded from generated equipment.
  Generated item trees and required bundles are checked before use.
- Own gear is an alternative in Deathmatch, Team DM, Domination and Zombies: the
  entry loadout is captured once and restored, ammunition included, on every
  respawn and at a round break; mid-life pickups are not kept, the secure
  container is never emptied. PFT Tactical preserves the selected entry loadout
  (own gear or a supplied PMC kit), and PFT Zombies uses own gear. Gun Game and
  solo Tactical have no own-gear option.
  [Contract](reviews/OWN-GEAR-ALL-MODES-20261109.md)
- Two **RGD-5** grenades in supplied kits, placed in accessible rig/pocket space
  where possible; no automatic Zarya flash grenade. Molotov is an additional
  dedicated item, not a renamed or converted RGD-5.
- **Automatic full-auto on drawing a supported weapon**; a manual fire-mode
  choice remains respected while that weapon is held. Semi-only weapons are
  not made automatic.
- **Backpack items:** use/bind carried medicine and reload from compatible
  magazines in the backpack through normal reload controls.
  Magazine selection searches the backpack directly, not nested containers;
  loose backpack rounds are not universally accessible to the reload key.
- Supplied magazines/chambers are inspected so their ammunition information
  displays immediately; this does not examine every subsequently looted item.
- Supplied kits and weapon-only swaps halve loose reserve ammunition with total
  rounding; loaded rounds and spare detachable magazines are unchanged.
- **Automatic medical quickslots** with consistent purposes: healing on 4,
  heavy bleed on 5, light bleed on 6, fractures on 7, pain on 8 and surgery on 9.
  Rebinding after reissue respects user changes instead of taking over weapon
  or grenade keys.
- **2× medical use** by default and **2× magazine packing/unpacking**; these
  are distinct from the firearm reload-animation multiplier. Native treatment
  effects/resources and total healing remain in place.
- **3× bleeding HP loss** by default for both living players and bots; this does not make
  a health pickup cure bleeding or repair destroyed limbs.
- **50% less broken/blacked-leg walking penalty** by default, controlled
  separately from Fast Movement. The injury and native sprint restriction remain.
- Temporary elite skills and weapon mastery during Arena, restored afterwards
  instead of permanently adding skill progress.
- Optional empty/hidden secure-container contents for supplied-kit play. Own
  protected gear is exempt; originally protected items are restored on exit.
- Instant container search and automatic search of opened corpse inventories.
  Instant Search also suppresses the repeated Lucky Search jingle. The corpse-
  search integration steps aside when the standalone mod owns it.
- PMC victim names in the post-raid kill list without requiring dogtags.
- Respawn protection, default **4 seconds**, and stronger fatal-shot ragdoll
  impulses, default **5×**.

### Akimbo (WIP)

- A visual second copy of the eligible held pistol; selectable as a mutator.
- One projectile per trigger, alternating right and left. The bonus-side shot
  does not consume another cartridge, providing two shots per cartridge.
- Doubled firing cadence relative to one pistol, with side-specific shot
  presentation instead of making both copies appear to fire together.
- Supports eligible automatic pistols and handgun revolvers, not flare guns,
  launchers, shotgun revolvers or pistol-named SMGs. **Hip fire only: ADS is
  disabled while Akimbo is active.** Replicas hide during reload, sprint and
  other busy states; hand/finger posing remains WIP.
- Automatically enabled visual aiming lasers follow both pistol muzzles, including
  pistols and revolvers without an attachment rail. Green by default, or the
  friendly team color when team lasers apply. These Arena-owned visual aids do
  not add inventory attachments or native laser accuracy bonuses; they hide with
  the Akimbo presentation and stop at detected cover.
- Shares the real weapon's ammunition/reload state; it is not a second
  independently equipped inventory weapon. Off by default; unavailable in
  Zombies. Native weapon restrictions still apply.

### Molotov (WIP)

- A dedicated Arena item with a bottle model/icon, thrown presentation,
  temporary ground fire, synthesized sound and damage attribution.
- Adds one Molotov to the current equipment tree when available, without
  replacing the two regular grenades. The grenade hotkey initially prefers it;
  later manual grenade selection is respected. The mutator defaults to on.
- Requires free compatible rig/pocket space; no item eviction or backpack
  fallback. Spending it or toggling the mutator does not grant an endless refill;
  fresh kit/restored equipment receives its own allowance.
- Fire placement and damage use ground/obstruction checks. A bot escape action
  requires BigBrain plus ArenaMode's companion; without that capability the
  feature is unavailable. It is not offered in Zombies.
- Ground fire lasts six seconds, with 100 base HP damage per second. Overlapping
  fire does not stack on a victim; spawn protection and the applicable friendly-
  fire policy still apply.
- No ordinary loot/trader supply and no conversion of vanilla RGD-5s.

### Translocator (WIP)

- Optional selectable device, off by default and independent of Fast Movement.
- Fire throws one disc or recalls it; aim teleports to it, including in flight.
- Uses free rig/pocket space and a free quickslot without replacing equipment.
- Solid geometry, player clearance, living actors and Arena boundaries can reject a target; rejection keeps the disc.
- Holstering retains the disc. Dropping its device, death or round/raid exit clears it.
- No ADS, telefrag, bot usage or multiplayer support. Active slide, climb, prone and mounted transitions refuse teleport.

Contract and test boundaries: [Translocator](reviews/TRANSLOCATOR-20261115.md).

Sources: [kit supplies](../ArenaMode.Server/Services/ArenaKitSupplies.cs),
[weapon variants](../ArenaMode.Server/Services/ArenaWeaponVariants.cs), [pool preset guard](../ArenaMode.Server/Services/ArenaPresetGuard.cs) (a weapon preset the item database cannot build is left out of the Gun Game pool with a logged reason instead of dropping the whole pool to the shipped ladder),
[backpack reload](reviews/BACKPACK-RELOAD-REVIEW.md),
[default fire mode](reviews/DEFAULT-FIRE-MODE-REVIEW.md),
[skills](../ArenaMode.Client/Combat/ArenaSkills.cs),
[Akimbo](reviews/AKIMBO-REVIEW.md), [Molotov integration](reviews/MOLOTOV-NATIVE-INTEGRATION-20261015.md).

## 5. Pickups and powerups

Built-in layouts cover **every supported Arena map**, only in **Deathmatch and
independent Team DM**: Factory day/night, Labs, Labyrinth, the selected Customs
area, Equator, Bay5, AirPit, Bowl, Iceberg, Chop Shop, Block, Fort and Skybridge. Gun Game, Tactical/PFT and Zombies do not use them.

| Pickup | Effect |
|---|---|
| Health | Restore up to **150 HP**, within the existing body-part health limits; no treatment of wounds or destroyed limbs. |
| Shield | **220 temporary impact-shield points**, for up to **30 seconds**, against bullets/explosions/fragments; not a universal 220 HP increase or armor protection. |
| Double damage | **2× post-armor HP damage from ordinary firearm projectiles for 20 seconds**. |
| Jump boots | **Double jump height for 30 seconds**, with FAST MOVEMENT enabled; separate from granting the Double Jump ability. |
| Unlimited ammo | **10 seconds** without cartridge consumption in a compatible already-loaded magazine weapon. Does not fill an empty weapon; launchers/revolvers/break-actions excluded. |
| Weapon | **M60E6 FDE** with MRS, blue laser and 100 M993 rounds, based on the supplied preset; transferred into a free compatible inactive weapon slot, not automatically drawn. |

- Six pickups use eight distinct candidate spots on Factory. Other maps use
  up to sixteen positions derived from the current raid's native bot starts,
  excluding known unsafe zones and team boxes. Actual placement still requires
  floor, clearance, navigation and selected-area checks. Pickups vary between
  positions across rounds and also rotate after cooldown or 60 seconds left
  uncollected. A custom `Pickups.json` replaces the built-in layouts.
- Respawn cooldowns: Health **20 seconds**; Damage, Shield and Jump Boots
  **30 seconds**; Ammo and Weapon **45 seconds**.
- Colored models/markers, a matching vertical light beam up to **6 metres**
  (clipped below ceilings), collection sound and a HUD display of active effects
  and remaining duration.
- Walk-over collection for eligible pickups, including the weapon. Geometry,
  grounding, room and inventory checks can reject unsafe placement or transfer;
  a confirmed transfer refusal leaves the weapon available. An uncertain
  transfer is retired for the round to avoid duplicating the weapon.
- Weapon examination/bundle handling is included so unexamined M60 attachments
  do not by themselves make the pickup unusable.
- Recollection refreshes the effect/pool instead of stacking it. A character
  camping a respawn point must leave and re-enter to collect the next pickup.
  Effects end with that body; Team DM deaths do not reset pickup cooldowns.
- Bots may collect health, shield and damage powerups; deliberate pursuit of
  these objectives requires the BigBrain companion. Boots, unlimited ammo and
  the weapon are player pickups.
- Bots carrying Shield or Double Damage show a narrow blue or pink body contour,
  respectively, matching their pickup colors; spawn protection uses pale cyan.
  Opaque cover hides the occluded body contour. Simultaneous effects share one
  segmented contour, each with its own lifetime. The view remains independent of
  the HUD switch and disappears when its effect or body ends.

Sources: [pickup system](reviews/PICKUPS-REVIEW.md),
[all-map layouts](reviews/ALL-MAP-PICKUPS-20261017.md),
[current layouts](../ArenaMode.Client/Pickups/ArenaPickupLayout.cs),
[pickup implementations](../ArenaMode.Client/Pickups).

## 6. Team identification and friendly fire

- Native faction friendliness for Team DM and explicit PFT squad membership.
- Forced faction armbands in Team DM and Domination without requiring manual APBS
  changes; the same pass removes the generated bot's backpack with its contents, as
  live Arena issues none (no switch; reload magazines come from rig and pockets).
- A raised friendly diamond above living allies, with screen-position handling
  for DLSS/render scaling. No corresponding enemy wall marker.
- Team-colored tracers for **all bullets**, including normally tracerless
  ammunition, in Team DM and protected PFT modes only.
- Team-colored active visible weapon lasers. This does not turn the laser on,
  recolor flashlights or expose an infrared laser to the naked eye.
- Separate visible laser point/beam brightness controls, both default **3×**.
  Existing stronger BrightLasers values are not multiplied a second time.
- Friendly/enemy colors are configurable; defaults are **cyan/red**. Killfeed
  team colors do not depend on the tracer or laser switches being enabled.
- Friendly Fire is selected per supported mode and fixed for the raid. Defaults
  are **on in Team DM/PFT Tactical**, **off in PFT Zombies**. Self-damage remains
  possible; this is not general invulnerability. On leaves native/PFT damage
  permission in place rather than forcing allied damage past another mod's rules.
- Solo modes retain native tracer behavior and do not offer team colors or
  friendly-fire controls as if an allied team existed.

Sources: [friendly fire](reviews/FRIENDLY-FIRE-REVIEW.md),
[armbands](../ArenaMode.Server/Services/TeamDeathmatchArmbandPolicy.cs),
[friendly markers](../ArenaMode.Client/Hud/ArenaFriendlyMarkers.cs),
[laser brightness](reviews/LASER-BRIGHTNESS-REVIEW.md), [beam brightness](reviews/LASER-BEAM-REVIEW.md),
[effects implementation](../ArenaMode.Client/Effects).

## 7. Scoreboard, HUD and feedback

- **F9 scoreboard** and live Arena settings: names, roles, alive/out state,
  kills, deaths, assists, headshots and points, plus local K/D, best streak and
  elapsed time. Local/PFT totals survive their replacement bodies. Team DM and
  Domination bots sit in fixed seats: a replacement takes over the seat, its
  name and its running stats, a vacant seat stays listed as OUT; in every other
  mode, Tactical included, an ordinary replacement bot begins a new personal run.
  Team totals retain earlier lives. Non-team standings
  show the leading twelve runs and keep the player visible.
- **Hold the inventory key** (Tab by default, the bound keyboard key is read) to see
  the scoreboard tables while moving and shooting; a tap opens the inventory (under
  the default key setting on the release of the tap). No cursor, no input block, no
  controls; F9 wins over it; a mouse-bound key keeps its stock behaviour.
- The scoreboard opens for eligible round breaks/results, with Give up or
  Return to menu actions. Opening it during combat is not an invulnerability
  switch, and it does not stack over native inventory/raid menus.
- Score/status panel with match progress, local/rival information and mode
  state. Long names do not push points into a second line. X/Y offsets are
  configurable, with the default position below the quickslot area.
- Killfeed on the **left**, with an opaque-enough backing, configurable offsets,
  full killer/victim labels, distance and optional other participants' kills.
- Own uncredited deaths appear too. Icons distinguish weapon categories,
  headshots, melee, grenades, bleeding, barbed wire and fire; the obsolete `HS`
  text tag is removed.
  Other uncredited causes include falling, poison, exhaustion, dehydration,
  landmines and giving up, without inventing a killer.
- Eight generated weapon-category pictures rather than per-weapon inventory
  renders, with separately credited headshot/melee/grenade/barbed-wire symbols.
- Hitmarkers distinguish flesh, armor-only, headshot and kill contacts. The
  confirmed-kill skull **above the crosshair** is independent of subsequent
  nonlethal hits and the killfeed toggle.
- Floating damage numbers; optional combination of rapid hits on the same
  target within 0.25 seconds into one accumulating burst number. Body and armor
  damage remain separate; combining is off by default.
- Health/armor panel: current HP, armor and helmet durability, bleeding/fracture
  status and optional weight, with warnings as values fall. Armored rigs count
  as armor too.
- Weapon panel: held weapon/ammunition information, compatible spare magazines
  and loose rounds. Magazines in armored rigs are counted; immediately available
  supplies and backpack reserves are distinguished.
  The display includes caliber, fire mode, chamber/magazine capacity and
  underbarrel-launcher information when that mode is active.
- Grenade display with quantities/types, and a separate active-powerup panel.
- Configurable info-panel scale and opacity, plus info-panel, score-panel and
  killfeed offsets; native-style dark surfaces and consistent team/status colors.
- **ARENA HUD** toggles killfeed, hitmarkers/damage numbers and health/weapon
  panels together while preserving their individual preferences. Essential
  match notices, scoreboard/team markers and audio remain separately controlled.
- Quest-progress, achievement and XP-gain notifications are suppressed for
  Arena. The vanilla extraction list, including its automatic raid-start
  appearance, is suppressed as well; the numeric raid clock remains. Arena
  extraction is disabled. The combat overlay hides behind native inventory/menus.

Sources: [HUD implementation](../ArenaMode.Client/Hud),
[HUD mutators](reviews/HUD-MUTATORS-REVIEW.md),
[info panels](reviews/RAID-INFO-PANELS-REVIEW.md),
[progress notifications](../ArenaMode.Client/Notifications/ArenaProgressNotifications.cs),
[UI artwork](reviews/WEAPON-RENDERS-20261016.md).

### Points and assists

- Kill base points depend on the victim role: **100** for ordinary/other targets,
  **150** for raiders/followers, **200** for PMCs, **300** for bosses.
- Headshot bonus **50**; each fifth consecutive kill adds a **100-point** streak
  bonus. Score points are separate from the raw kills used for win conditions.
- Assists award the contributor's share of the normal kill base value, based
  on actual damage contributed. The final killer keeps the existing full kill
  reward; headshot/streak bonuses are not copied into the assist.
- Assist points do not increase kill limits or Tactical buy money.
- No persistent cross-match/global leaderboard is implemented.

Sources: [score rules](../ArenaMode.Client/Combat/ScoreRules.cs),
[assist settlement](reviews/ASSIST-SCORING-REVIEW.md),
[scoreboard](../ArenaMode.Client/Modes/ArenaScoreboard.cs).

## 8. Announcer and sound

- Multikills: **Double Kill, Triple Kill, Ultra Kill, Monster Kill**.
- Streaks: **Killing Spree, Rampage, Dominating, Unstoppable, Godlike**.
- Special events include **First Blood, Headshot, Payback, Shutdown, Last Man
  Standing, Clutch, Airborne and No Scope**; cues depend on the mode/event rules.
- **COLLATERAL** is a text-only award for two distinct enemies killed by the same
  physical bullet, including its penetration continuation. Separate rapid shots,
  shotgun pellets, fragments, ricochets, teamkills and delayed bleeding do not
  qualify. It adds no score bonus and has no recording yet.
- Headshot award uses the single-headshot-kill condition; an ordinary headshot
  hitmarker is a separate event. Airborne requires an unaimed killing shot after
  at least **0.5 seconds in the air**. No Scope is for eligible bolt-action shots.
- A verified direct own-hand-grenade death gets **NICE THROW, GENIUS!** on
  screen, with the **Embarrassing** recording. The text remains visible with
  ANNOUNCER off; the recording follows the announcer switch.
- Round preparation/start, round win/loss and match win/loss/draw/no-contest
  cues; match point/final round where applicable.
- Lead changes, time remaining, kills remaining, final Gun Game weapon and
  completed ladder cues.
- Priority handling favors an earned multikill over a simultaneous ordinary
  spree cue. A bounded pending cue and expiry prevent a backlog of stale speech.
  Results wait for an active kill callout instead of cutting it off immediately.
- One main award label is chosen per kill: Collateral → First Blood → Payback → Shutdown →
  multikill → Airborne → No Scope → spree → Headshot. These labels do not grant
  separate new point bonuses. Shot awards use the state when fired, not impact;
  delayed bleeding does not inherit the preceding shot's Airborne/No Scope.
- Independent announcer and hitmarker volume, each default **0.7**. Announcer
  output bypasses the Interface-volume setting by default, but still respects
  the overall game/listener state. A legacy Interface route remains available.
- **PMC VOICELINES** adds restrained native reload, grenade, empty-weapon and
  occasional kill speech. The announcer takes priority. In Team DM, a rotating
  faction voice (including English BEAR) stays stable through respawns; other
  modes retain the selected profile voice. Saved customization is unchanged.
  See [scope and checks](reviews/PMC-VOICELINES-20261026.md).
- Per-mode announcer preferences: default on except Zombies. The switch covers
  announcer stingers/cues and kill-award text, not essential wave/status text.
  The detailed lead/time/limit director serves DM, TDM, Tactical and Gun Game;
  it is not a full parallel set of Zombie-wave announcements.
- Separate hit/headshot/kill sound slots and a pickup collection sound. The
  current three hitmarker slots deliberately contain the same selected effect.
  Hit sounds prioritize kill over headshot over hit, independently of visible
  HUD and announcer switches; a helmet headshot sound has looser conditions
  than the single-hit lethal HEADSHOT announcement.
- Loading/retry handling for announcements across matches, rather than requiring
  a full restart after a recoverable missing-clip load.
- **Crowd reactions (ArenaMapPort maps, run on GPU-2, heard by the author on 2026-11-07):** F12 Audio
  `CrowdReactions`, default on, frozen at arm, off in Zombies. With ArenaMapPort 0.4.0 the
  spectator murmur gets louder in the final round, at match point and in the last minute or
  five kills. The reactions (own kills, awards, lead changes, own deaths, round start and
  result) need an ArenaMapPort with the reaction contract (0.5.0 or newer); that
  ArenaMapPort also roars (cheers) or boos from every stand with each reaction, so an Approve
  and a Disapprove within the same second give one reaction, the stronger. A
  complaint after a minute of live combat without a kill (Lull) needs a later ArenaMapPort that
  also ships that bank. See
  [contract and mapping](reviews/CROWD-REACTIONS-20261102.md).

Sources: [cue catalog](../ArenaMode.Client/Audio/AnnouncerCueCatalog.cs),
[award conditions](../ArenaMode.Client/Combat/ArenaCombatAwards.cs),
[shot awards](../ArenaMode.Client/Combat/ArenaShotAwardHistory.cs),
[announcement policy](../ArenaMode.Client/Audio/ArenaAnnouncementPolicy.cs),
[audio provenance/playback notes](../ArenaMode.Client/Assets/ArenaMode/docs/licenses/audio/AUDIO-LICENSES.md).

## 9. Death, replay, spectating and exit

- Killcam selection for every mode when a compatible **Killcam** is
  installed and DeathReplay is enabled. Respawn/end-of-life handling waits for
  the selected replay instead of replacing the player underneath it.
- Mode-specific replay preferences; Tactical defaults to 3 seconds,
  other modes default off. The subsequent live tail is shortened by about half
  with the supported Killcam integration.
  If no playable recording exists, there is no mandatory extra replay delay.
- Built-in third-person team spectating after death in protected Tactical and
  PFT Zombies, independent of the optional replay plugin.
- Cycle living targets with the mouse buttons; Tactical may include surviving
  opponents. The overlay identifies the observed bot and shows its HP.
- Dead-player concussion and other health post-processing no longer obscure
  replay/spectator views. Camera/model cleanup prevents retired body visuals
  leaking into later weapon previews.
- Spectator collision protection keeps the camera out of obstacles. Tactical
  can observe either side; PFT Zombies follows the surviving companion set.
- Escape remains usable while observing, allowing the native raid menu and
  protected match exit. Give-up is counted as a real death according to mode.
- Arena leave bypasses the misleading item-loss confirmation. The post-raid
  lost-items warning is hidden and the XP-gain page is skipped; required native
  result completion and profile refresh still run.

Sources: [replay selection](reviews/KILLCAM-MODES-REVIEW.md),
[spectator implementation](../ArenaMode.Client/Spectator),
[post-raid screens](reviews/POSTRAID-PAGES-REVIEW.md),
[protected exit](../ArenaMode.Client/Session/ArenaRaidExit.cs).

## 10. Maps, areas and environment

- Factory **day/night** supports all six modes. Labs and Labyrinth support
  all six modes since 2026-11-13: Domination there has three points (Labs) and one point (Labyrinth),
  without PitFireTeam, and Tactical has no capture point on either.
- Customs uses three refined polygon areas: **Industrial Center, Industrial Side,
  Customs Yard**. All six modes can select them (Domination since 2026-11-13, three points per area, without
  PitFireTeam); whole-map Customs and retired rectangular/test presets are not current menu choices.
- Polygons have **no upper or lower height cap**. Physical boundaries keep the
  player inside; spawn/path validation keeps Arena bots within the contour.
- The grid fades in near each boundary side: fully visible within 6 m, fading
  to invisible at 20 m. Invisible walls still block movement.
- Team starts, spacing, connected navigation and occupancy checks precede the
  match. Customs Yard has additional Arena-only start candidates; it does not
  overwrite normal map spawn records.
- Confirmed Arena location clones disable native transit points. Native
  extractions are also disabled throughout every Arena mode/map. Match results
  and leaving through Esc still end the raid; ordinary PMC/Scav raids retain
  normal transit and extraction behavior.
- Optional ArenaMapPort maps: **Bay5**, **Air Pit** and **Bowl** support all modes; **Equator** supports
  Gun Game, DM, TDM, Domination, solo Zombies and, since 2026-11-13, Tactical (solo and PitFireTeam;
  ArenaMapPort's rows of 2026-11-12 give it 9 distant bot markers from the atrium and at least 6
  anywhere), but no PFT Zombies, even with fewer companions. **Iceberg** supports all six modes,
  Tactical (solo and PFT) since 2026-11-13: its 17 Bot rows leave at least 9 beyond 25 m in the old
  centre. Iceberg needs an ArenaMapPort build that ships it (0.5.0 or newer; the rows that admit
  Tactical need ArenaMapPort 0.6.0, and with 0.5.0 a Tactical match can arrive short of distant rows). **Chop Shop** (`arena_autoservice`) supports Gun Game, DM,
  TDM (original pockets, USEC east / BEAR west, 2v2-10v10), Domination (one point), solo Zombies and, since
  2026-11-13, solo Tactical, but no PitFireTeam Tactical (the yard centre has 3 to 5 distant rows, and a
  PitFireTeam leader who survives there would end the match as no contest) and no PFT Zombies (1,916 m2
  main walkable component); it recommends six participants (sixteen Bot rows; eight in 0.6.0, a saved count stays, a fresh configuration starts at six). It needs
  ArenaMapPort 0.6.0 (which ships the map with the rows of 2026-11-12; 0.5.0 does not offer it) and is
  detected by the live location. It ran natively on
  GPU-2 on 2026-11-12 (menu, Deathmatch, Team DM 4v4 and 10v10, Domination, solo Zombies, PMC control;
  [report](reports/2026-11/GPU-CHOP-SHOP-20261112.md), [contract](reviews/CHOP-SHOP-INTEGRATION-20261112.md))
  and again on 2026-11-13 with the new rows (Domination placed 6 of 6 pickups, solo Zombies from the yard
  centre filled 32 of 32): the two known limits of the first cycle are gone
  ([follow-up](reviews/SPAWN-ROWS-FOLLOWUP-20261113.md)). Its gate watchdog is 15 s. The capture point of
  Tactical applies on all three maps. Tactical ran natively on them on 2026-11-13: solo on all three, with a
  PitFireTeam squad on Iceberg and Equator; the point was resolved in every round and no hold was run
  ([report](reports/2026-11/GPU-SPAWN-ROWS-20261113.md)). ArenaMode
  does not ship or install those maps itself.
- **Block** (`arena_yard`, ArenaMapPort's seventh map, Arena's own name; unrelated to the Customs Yard area) supports
  every mode, solo and with a PitFireTeam squad in Tactical and Zombies, with no refusal: Team DM from its original
  pockets (USEC south, the raised platform behind the rising gondola / BEAR north, the room behind the two gate
  leaves, 2v2-10v10), Domination with two points (A and B), eight participants by default (18 Bot rows), a 15 s gate
  watchdog. It needs an ArenaMapPort build that ships it (ArenaMapPort 0.7.0; with 0.6.0 Block is not offered and everything
  else works as with ArenaMode 0.6.0), is detected by the live location, never by version. Run natively on GPU-2 on
  2026-11-21 (pre-release build 0.6.0+fb2b3af6): Deathmatch with eight participants, Team DM 4v4 and 10v10, Domination, solo
  Zombies and solo Tactical. Not run: PitFireTeam squads, Gun Game, a match played to its result
  ([contract](reviews/BLOCK-INTEGRATION-20261121.md)).
- **Fort** (`arena_prison`) and **Skybridge** (`arena_railwaystation`), ArenaMapPort's eighth and ninth maps, are admitted
  since 2026-11-29 (`feature/fort-skybridge`, merged as `d17c06d9`; the lead's decisions, confirmed by the owner the same day). Both
  support every mode, solo and with a PitFireTeam squad in Tactical and Zombies, with no refusal: Team DM from their
  original pockets (Fort: USEC north, the corridor behind the portcullis / BEAR south, the tower room behind the gate,
  an oriented box without a gate clip; Skybridge: USEC east / BEAR west, a sealed room behind two sliding doors each;
  2v2-10v10), Domination with two points (A and B, the collider floors under the capture-point light roots as height),
  eight participants by default (20 and 18 Bot rows), the ordinary 10 s gate watchdog. They need an ArenaMapPort build
  that ships them (ArenaMapPort 1.0.0, published 2026-12-03, is the first release that does), are detected by the live location,
  never by version; the whitelist records 1.0.0 since 2026-12-07, the README and the Forge text name them in
  ArenaMode 0.8.0. **Checked offline, then natively on SPT-GPU-2 on 2026-11-29** (every mode solo, no PitFireTeam
  squad, with an unreleased ArenaMapPort build: 10/10 safe places per side, gates open 2.00 to 3.01 s after the
  release, Domination points verified, no error line;
  [report](reports/2026-11/GPU-FORT-SKYBRIDGE-20261129.md)); every PitFireTeam variant, Gun Game and a match played to
  its result are unmeasured ([contract](reviews/FORT-SKYBRIDGE-INTEGRATION-20261129.md)).
- Labs excludes bot starts behind both locked extraction gates, preserving
  ordinary player starts.
- Factory day and night exclude the known unsafe courtyard/underground bot
  starts. Protected PFT leader starts are also filtered, since companions spawn
  around the leader. Walking into such a pocket later is not prevented by a
  spawn filter.
- Loose map loot can be removed for Arena, enabled by default. This is separate
  from supplied kits and corpse inventories, not a blanket removal of containers.
- Labyrinth can be selected for Arena without a separate EnableLabyrinth
  installation; keycard requirements are waived for supported Arena entry.
  This does not globally unlock ordinary raids or reproduce the other mod's
  Scav exits.
- Labyrinth entrance gun/flame/liquid/steam traps are disabled by default. The
  toxic pool is drained and its known contact-damage zones disabled. This does
  **not** remove every spike trap, trapdoor or environmental hazard on the map.
- Labyrinth's center alarm is muted independently, without disabling the boss
  events or other sounds. The option can be switched off.
- **Way Up**, like all other exits, cannot extract the player during Arena.
- Additive round-state lighting on **every supported Arena map**:
  countdown/start feedback, late-round pressure and Tactical result colors.
  It leaves map bundles, ordinary lamps, weather and AI vision unchanged.
  Blackout/Going Dark can suppress this layer by default to avoid competition.

Sources: [map/mode matrix](MAP-MODE-COMPATIBILITY.md),
[all-mode Customs handling](reviews/CUSTOMS-ALL-MODES-REVIEW.md),
[grid visibility](reviews/AREA-GRID-VISIBILITY-REVIEW.md),
[Factory exclusions](reviews/FACTORY-SPAWNS-REVIEW.md), [Labs exclusions](reviews/LABS-SPAWN-REVIEW.md),
[Labyrinth access](../ArenaMode.Client/Session/ArenaLabyrinthAccess.cs),
[trap handling](reviews/LABYRINTH-SPAWN-TRAPS-REVIEW.md),
[exit timing](../ArenaMode.Server/Services/ArenaLocationMutator.cs),
[lighting](reviews/MAP-LIGHTING-20261017.md).

## 11. Bot behavior and difficulty

- Independently configurable bot walk/sprint speeds, both default **1.5×**.
  Added changes reduce slow starts, direction-change delay and weight penalties;
  selected native movement slowdowns are shortened rather than disabling AI.
- Fast Bots is separate from player Fast Movement. It does not give infected
  the normal bot-speed package; Zombies has its own Crowd option instead.
- Arena pursuit/search behavior keeps combatants looking for opponents; team
  pursuit after player death reduces passive waiting. BigBrain provides the
  deliberate action owner where required; SAIN adapters preserve its lifecycle.
- Optional exclusion of passive **Rat, Timmy and Coward** SAIN personalities.
- Arena bots never extract through SAIN, even with SAIN's extraction toggle on (SAIN 4.5.1+).
- Bots can be prevented from looting corpses and making gestures; weapon lights
  on corpses are turned off. Bot healing callbacks and stale action handling
  have targeted guards against the earlier dropped-Surv12/frozen-bot cases.
- DM/Gun Game refill a fixed selected population. Labyrinth can retain a boss
  slot within that total instead of adding uncontrolled native boss waves.
- **One difficulty setting, fixed strength** ([contract](reviews/DIFFICULTY-MODEL-20261118.md),
  [native acceptance on GPU-2](reports/2026-11/GPU-DIFFICULTY-MODEL-20261119.md), which also
  lists what was not run).
  Click **Difficulty** above the game modes on the Arena map screen to switch between
  **Maximum** (default) and **Reduced**. F12 uses the same setting, `[Difficulty] Step`. It is
  read once when the raid is armed, sent to the server, echoed back, and frozen
  until the raid ends; changing it during a raid changes nothing. The F9 panel
  shows the frozen value read-only. Nothing reads elapsed time, the kill streak
  or the Team DM clock for difficulty in Deathmatch, Team DM, Domination or
  Tactical (solo and PitFireTeam): the values below hold from the first spawn
  request, except the bot gear level of solo Tactical rounds 1 and 2 (see the
  Tactical section and [the contract](reviews/TACTICAL-OPENING-ROUNDS-20261119.md)).

  | Lever | Maximum | Reduced |
  | --- | --- | --- |
  | PMC AI level | impossible | hard |
  | Scav AI level (also the Labyrinth boss slot) | hard | normal |
  | Bot gear level (server band, +/-5 around it; not written in protected PitFireTeam raids) | the map's end level (default 66); solo Tactical rounds 1 and 2: 25 and 45 | 60 % of it, never below the map's start level; solo Tactical rounds 1 and 2: 15 and 27 |
  | PMCs added on top of the PMC floor (Deathmatch, Gun Game) | 4 | 2 |
  | Refill wait between ambient bursts (legacy burst path only; participant-count Deathmatch and Gun Game refill through the solo population and do not read it) | 0.5 x the map's value | 0.75 x |
  | Bot speed | the Fast Bots multipliers as set, capped at 1.5 (default 1.5) | half of the surplus over 1.0 (1.5 becomes 1.25) |
  | Position reports (`HuntPlayer` sweep interval) | as configured | 1.5 x longer |

  A PMC floor of 0 still means no forced PMC share, at both steps. The Fast Bots
  mutator remains the switch for bot speed; the step only scales its surplus.
  Hard-coded agility, the Team DM awareness refresh, the Tactical halving of the
  sweep interval and Deathmatch free-for-all are not part of the step.
- **Gun Game is the one mode that builds up**, on one ramp: the map's
  `botTierRampMinutes` (default 15). The server's gear level climbs from the map's
  start level (default 1) to the step's gear level on its wall clock since the raid
  went live. The client uses the same ramp length, read from the per-map server
  configuration (15 if absent), with the match clock: PMCs spawn at hard until 80 %
  of the ramp and then at the step's level, Scavs at normal until 50 % and then at
  the step's level, and the PMC bonus is the progress times the step's bonus,
  rounded. Kills and a finished ladder change nothing. A bot already walking is
  never re-rated; only newly spawned bots follow the climb.
- Bot equipment level is a server setting of the map (`botTierStartLevel`,
  `botTierEndLevel`, `botTierRampMinutes`, `scaleBotTier`). Outside Gun Game only
  the end level matters (it is the Maximum gear level), except in the first two rounds of
  solo Tactical, where the start level is also the floor of the lighter opening; `scaleBotTier = false`
  keeps the opt-out to native levels. It affects newly generated bots, not
  existing gear. **Protected PFT raids** keep SPT's native profile-relative
  opponent gear at both steps and receive no APBS permit; the step still decides
  their AI level, speed and position reports.
- The pooled PMC profile backup is warmed for exactly the levels the step can
  request (impossible at Maximum, hard at Reduced; in Gun Game only its opening
  level, hard). A warmed or refilled profile keeps the gear of its generation time, so in
  Gun Game, before a PMC is requested, pooled profiles of that role and difficulty
  more than 5 levels behind the current ramp level are dropped and the server
  generates a fresh batch (at most once per 30 seconds per role and difficulty; Scavs
  and bots already spawned are not covered). Solo Tactical does the same for its opening
  rounds, with a budget of two purges per level and in both directions
  (`ArenaTacticalFreshGearPatch`, a separate patch). Team DM and Domination no longer carry a match clock on their bot
  requests; their raid-start profile preload stays skipped until loading time has
  been measured natively.
- Zombies follow the step through their composition
  ([wave composition](reviews/ZOMBIE-FLOW-20261115.md) is the rhythm underneath).
  Maximum: the configured number alive from wave one; the slow share of the melee
  infected keeps 75/50/25 % in waves 1-3 and the 40/20/30 % rhythm, minus 5 points
  per wave from wave 4 on (35, 10, 15, 20, 0, 0, 5, 0, ...); the shooter share grows
  by a tenth of the setting per wave, at most twice the setting and 100 %, exact at
  0 % and 100 %. Reduced: the rhythm without the fade, a flat shooter share, and at
  most 24 alive (the lower of the setting and 24). The step is frozen at match
  start. Position reports are not slowed in Zombies at either step.
- Saved settings of the old model (`ScaleDifficulty`, `PressureRampMinutes`,
  `PressureStreakPercent`, `PressurePmcBonus`, `MaxBotDifficulty`) no longer
  exist. Once, a saved `ScaleDifficulty = false` or a `MaxBotDifficulty` below
  impossible selects Reduced; everything else keeps Maximum.
- APBS 2.4.1 has an explicit adapter; unsupported versions retain their own
  equipment-level selection instead of being modified blindly.
- Fixed participant/faction counts are not increased beyond the selected total
  by the PMC floor or its bonus.

Sources: [bot movement](reviews/BOT-MOVEMENT-REVIEW.md),
[agility](../ArenaMode.Client/Movement/ArenaBotAgility.cs),
[difficulty reader](../ArenaMode.Client/Bots/ArenaDifficulty.cs),
[difficulty policy](../ArenaMode.Shared/ArenaDifficultyPolicy.cs),
[population ownership](reviews/SOLO-POPULATION-REVIEW.md),
[APBS integration](reviews/APBS-COMPATIBILITY-REVIEW.md),
[bot implementation](../ArenaMode.Client/Bots).

## 12. Profile protection, stability and performance

- Session.exe can start Arena directly, with profile selection, remembered choice
  and a desktop shortcut. Local normal SPT prepares/saves the profile before the
  private session starts; no normal EFT launch is required.
- The desktop picker shows the ArenaMode emblem. Private EFT startup and profile loading show the
  sunlit training course. Its foreground shifts with the mouse in the private
  home menu. [Session artwork](reviews/SESSION-MENU-ART-20261109.md)
- The private home menu hides its beta banner. Arena raids hide the SPT
  version line in the lower-left corner until the raid ends.
- Entry, return and the raid end work with profile-writing mods such as Pack A Punch: Arena
  captures what SPT's write path does to the profile text and accepts the readback only when RAM
  equals the write's input, its output equals the file, and the change is a pure removal that leaves
  the reward ledger and identity untouched. Without such a mod the check is exactly the old
  exact comparison, and failed, skipped or foreign writes still fail it. A fresh Pack A Punch side
  file is kept fresh across Arena's startup profile writes.
  [Contract](reviews/PROFILE-WRITE-PIPELINE-20261120.md), [compatibility](PACK-A-PUNCH-COMPAT.md).
- Native update callbacks drain before profile restoration and saved readback,
  preventing the observed round-end hang. Missing disposable data after a stopped
  session can be discarded safely during ordinary startup. Uncertain old rewards
  are discarded automatically; ordinary profile progress is preserved.
- Rewards OFF is an ordinary opt-out, without a missing-snapshot warning.
  Helper lifecycle/failure logs remain visible; routine link detail is opt-in
  through `ARENAMODE_SESSION_DEBUG=1`.

- Optional **PROFILE REWARDS**, on by default for every profile not yet registered, including existing ones, preserving existing OFF choices for the
  selected normal profile. Arena's map menu shows consent, rates and status in
  a separate card above the map preview.
  Initial registration and subsequent payments happen at normal server startup.
  Entering a private Arena session saves and stops the supported local normal
  server before copying the profile. Returning starts it again before reopening
  EFT, including when rewards are OFF or no match was played. The private menu
  can change rewards while the normal server is stopped; the final setting is
  applied before startup payouts. Concurrent normal startup is refused while
  the private session owns the original installation.
- Eligible kills earn **1,000 RUB + 100 XP**, DM/TDM round wins (and Tactical round wins with the capture point off) **10,000 RUB + 1,000 XP**,
  capped at **200,000 RUB + 20,000 XP per match**. Gun Game, Zombies, Domination and Tactical with the capture point on (the default) award kills only.
  No-contest results do not pay. Normal exits can retain kills from an unfinished
  round without granting a win. RUB arrives as system mail; XP is credited directly
  at normal server startup and listed in the mail, with the same duplicate protection.
- Results are admitted only after positive whole-profile restoration and saved
  profile read-back. Private sessions return signed result metadata, never a
  profile copy. Permanent payment history prevents repeat delivery after mail
  collection. See [reward behavior and limits](REWARDS-RUNTIME.md).
- With Tarkova Cola 2.2.1+ on both sides, eligible Zombie results can also transfer
  research, augment/synergy progress and newly earned achievement rewards. Other
  modes retain temporary perks only. Bottle/grenade refunds and equipped-perk
  settings are not exported. The same profile-rewards setting controls transfer;
  [the Cola adapter](TARKOVA-COLA-COMPAT.md) preserves its separate persistence too.
- Profile snapshot/restore and guarded post-raid processing discard Arena loot,
  progression and quest changes and restore entry equipment. Ordinary raids
  retain their separate path; this is not a guarantee against every crash or
  conflicting mod, so profile backups remain advisable.
- PFT companion persistence is protected as well as the local PMC. Frozen squad
  membership is checked through rounds/waves; missing or inconsistent identities
  lead to a safe rejection/no-contest rather than a partially bound match.
- Fully consumed protected supplies are handled during round restoration;
  moving protected items out of their permitted ownership is not silently
  accepted as equivalent to consumption. Secure-container consumables are not
  recreated each round/wave; final raid-profile restoration is a separate step.
- Ordinary Arena respawns prefer distance from the death location and avoid
  recently used starts, with safe fallback where the map is too small. Bound
  areas and team-box spawns retain their own placement restrictions.
- Failed starts, delayed bot activations, body replacements and native exit
  teardown have explicit cleanup to avoid later accidental rounds or spawns.
- Initial kit assets can preload during the loading screen. Bot/kit resource
  loading has a bounded scheduler boost to reduce the former long assembly
  stalls; this is not a guarantee of a fixed load time.
- Bot profile construction is spread across frames with a default 3 ms budget
  for additional work. Each open batch still builds at least one profile per
  frame, so this is not a hard 3 ms limit. It reduces long single-frame parsing
  stalls at the cost of a potentially later completed batch.
- Dead-brain removal and bot FOV updates avoid redundant repeated work.
  Experimental offscreen Zombie animator/shadow switches remain off by default;
  the recorded A/B test did not show a measurable frame-time improvement.
- Old corpses can be hidden, stripped and subsequently released when no longer
  needed. PFT bodies and other still-referenced bodies have lifecycle exemptions;
  this is more than simply leaving every dead player invisible in the scene.
- DynamicMaps integration removes markers when those corpses are retired.
- Idle asset-pool growth is capped, and an optional managed-heap threshold can
  restore incremental garbage collection during long matches without a forced
  full collection.
- Zombie voice budgeting and native-infected PFT fast paths reduce redundant
  work; AI combat/navigation is retained. High populations remain dependent on
  hardware, map and other mods.
- **Automatic raid bundle release.** The game never unloads the models of gear worn in a raid, so an Arena session
  grew with every match. Arena keeps those models, measures what a raid takes at its peak, and gives the oldest
  match's back between raids when the next raid would not leave enough RAM or video memory free (the page file must
  not run out either). Nothing is released while a raid loads or runs, and ordinary raids are not touched. Three
  settings in F12, Performance: `RaidBundleRelease` (`WhenMemoryIsTight`, the default; `AfterEveryMatch`; `Off`, the
  game's own behaviour), `RaidBundleReleaseFreeRamGB` and `RaidBundleReleaseFreeVideoGB` (2 GB each, 0.5 to 32).
  [Contract and measurements](reviews/RAID-BUNDLE-RELEASE-20261130.md).
- **Faster team assembly.** Once a raid has started the game loads one asset bundle at a time; while Team DM and
  Domination teams assemble, Arena lifts that limit to `Performance/TeamAssemblyBundleLoads` loads at once (default 8,
  1 to 16; 1 keeps the game's own limit) and hands it back at the countdown. Match start is checked every 0.25 s
  instead of once a second (readiness, countdown end, gate opening), and the HUD shows the elapsed assembly time
  (`ASSEMBLING TEAMS · 0:23`, elapsed time only). The Debug log gets one probe line per bot preparation and one
  assembly summary per faction. [Contract and numbers](reviews/TDM-ASSEMBLY-SPEED-20261129.md).
- **Wait for PitFireTeam's post-raid window.** With PitFireTeam installed, an Arena raid started inside its 30 s
  post-raid protection window waits, up to 45 s, behind the loading-screen message "Arena: waiting for PitFireTeam to
  finish saving (N s)..." and starts by itself instead of ending in the cancel dialog; the server still never arms
  inside the window. [Contract](reviews/PFT-SETTLE-WAIT-20261130.md).
- **Session log archive.** Before the session helper rebuilds the private server tree it moves the old server log and
  the server-mod logs to `%LOCALAPPDATA%\maschine-ArenaMode\session\logs\<UTC time>\`; it keeps the newest 10 sessions,
  100 MB together, skips single files above 32 MB and unchanged copies of the installation's own mod logs, and never
  stops the start (it stops taking files after 2 s). [Details](ARENA-SESSION-20261021.md), [logging](LOGGING.md).
- **Server warning for a bot weapon without a magazine.** In an Arena raid the server mod logs one Warning per weapon
  that a bot receives without a magazine (bot name, weapon, slot; at most 25 per raid, further ones at Debug). It only
  reads; nothing is changed or checked outside an Arena raid.
- **SVM refusal names the hooks.** When SVM is installed and Arena refuses to start because another mod hooks the same
  raid end, the message names each unexpected hook with its method, mod assembly, version and Harmony id (up to four).
- **Maps another mod adds.** A saved map list that also holds such maps and is otherwise an earlier unedited default
  still gets Arena's new maps once through optional-map revision 8 (client `General/OptionalMapsRevision`, server
  `optionalMapsRevision`; only ids Arena knows are compared with the earlier defaults, the others are kept, a removed
  map stays removed). Tactical and Zombies with a PitFireTeam squad are refused on such a map ("This map has not been
  checked for a PitFireTeam squad; select Solo or another map."); saving the server config page no longer writes map
  entries into `config.json` that a mod only added in memory.
- Info logs focus on setup, protection and player-relevant limitations; gameplay
  (rounds, waves, results, scores) and routine internals use Debug, and detailed
  probes require DeveloperMode. Settings polling avoids the old
  repeated RequestHandler request/success spam. Real failures remain visible.

Sources: [protection services](../ArenaMode.Server/Services),
[protected consumption](reviews/TEAM-LOADOUT-CONSUMPTION-REVIEW.md),
[corpse cleanup](reviews/CORPSE-CLEANUP-REVIEW.md),
[DynamicMaps cleanup](reviews/DYNAMICMAPS-CORPSE-REVIEW.md),
[heap threshold](reviews/GC-THRESHOLD-REVIEW.md),
[pool prewarm](reviews/POOL-PREWARM-REVIEW.md), [logging policy](LOGGING.md).
See also [profile construction](reviews/PROFILE-BUILD-BUDGET-20261017.md) and
[Zombie body-culling checks](reviews/ZOMBIE-BODY-CULLING-20261017.md).

## 13. Configuration, integrations and authoring tools

- Map-screen controls for ordinary setup, F9 for scoreboard/live preferences,
  and F12 advanced configuration when the BepInEx settings UI is installed.
- Server web configuration at `/arenamode`, editable kit/ladder JSON and
  synchronized client preferences. Per-raid rules remain fixed for the active
  match; changes intended for the next raid do not rewrite its map mid-fight.
- **Arena shops** (server config page, "Arena shops"; `sessionEconomy.arenaShops`, **off by default**, private Arena
  session only). Prapor, Skier, Peacekeeper, Mechanic, Ragman and Jaeger sell weapons, parts, gear, ammunition and a few
  kinds of special equipment for 1 rouble each with a practically endless stock, from the weakest at Prapor to the best at Jaeger. Therapist
  sells only medication and provisions, Fence starts empty, and Jaeger and Ref are unlocked in the session's profile
  copy. Ref keeps his own stock and GP prices, all open at loyalty level 4. Weapons come as their default preset, armor without its removable plates. The switch is read when the private
  server starts; the config page must be closed by then. A second line in the session strip says whether the shops are active or failed; if they fail, SPT's traders stay.
  [Contract](reviews/SESSION-ECONOMY-20261225.md).
- Separate required client/server halves and the shared Redeploy.Core library;
  the complete standalone Redeploy mod is not required.
- Version-scoped optional integrations for SAIN, BigBrain, PitFireTeam, APBS,
  DynamicMaps and Killcam; optional ArenaMapPort locations. UIFixes reload,
  BrightLasers, EnableLabyrinth and overlapping search/notification features have
  specific coexistence handling, not unlimited compatibility guarantees.
- Core 1.0.12 includes the FOV Fix, Manimal ammo-loading visual and Magazine Check
  Interrupt panel fixes across body replacement. Increase Look Direction needs
  no dedicated adapter; FOV Fix's angle controls armed free-look when both are
  installed. Auto Shoulder Swap 1.1.1 remains outside the default list.
- Core (since 1.0.13) additionally transfers Accurate Circular Radar and
  Simple Crosshair to the current player/camera and protects them from late
  old-body callbacks. Reviewed versions are 1.3.4 and 1.4.0. Better BepInEx 1.0.9
  is also admitted and keeps its stock ConfigurationManager dependency. Radar
  colors represent its faction/role rules, not Arena team hostility.
- The bundled **Core 1.0.28** also includes (since 1.0.18) ImpactCue/Enemy Markers telemetry and
  camera handovers, Quick Cancel old-body cleanup and PiP optic-cache ownership.
  It is the same library shipped with standalone Redeploy 1.1.4.
- Use Items Anywhere's configured access/reload slots take precedence; Arena's
  magazine HUD uses the same query. Fast Grenade Throw keeps its selected grenade
  priority and respects Arena input locks. HUD Breakout follows the current body
  without a dedicated adapter; its own grenade/spectator semantics remain.
- Reviewed-version drift is advisory in direct play and new private sessions,
  including UIFixes. Actual identity, deny/dependency and protection/API checks
  still decide admission. The whitelist records ArenaMapPort 1.0.0 (published 2026-12-03;
  an older version only produces a version advisory) and Redeploy 1.1.4.
- RaidInfoPanels and CombatSlide functionality is incorporated; Arena's local
  full-auto, search and notification behavior does not require their separate
  reference mods. **Fika remains explicitly unsupported.**
- Opt-in area-outline drafting: capture aimed/feet positions, undo, preview and
  export a polygon JSON. A separately enabled ordinary-PMC survey path permits
  walking outside an Arena boundary without turning that raid into Arena.
- Opt-in pickup drafting: capture positions/type/cooldown and export a new JSON.
  Draft files do not automatically install a new area or activate a layout.
- Development diagnostics and offline harnesses accompany the implementation;
  they are not player-package prerequisites or substitutes for native playtests.

Sources: [dependencies](DEPENDENCIES.md),
[server config page](../ArenaMode.Server/Web/Pages/ArenaConfig.razor),
[settings sync](../ArenaMode.Client/Config/SettingsSync.cs),
[polygon drafting](reviews/POLYGON-AREA-REVIEW.md),
[pickup capture](../ArenaMode.Client/Pickups/ArenaPickupSettings.cs).

## 14. Complete map-screen mutator list

There are 23 identifiers but **22 visible slots**: Fast Bots and Zombie Crowd
share one position and are shown in their respective modes.

| Mutator | Scope / prerequisite |
|---|---|
| Fast Movement | Master for player movement bonuses and abilities, including surgery/splint walking. |
| Double Jump | Fast Movement must be on. |
| Bunnyhop | Fast Movement must be on. |
| Air Control | Fast Movement must be on. |
| Airborne Hip Fire | Fast Movement must be on. |
| Air Vault | Fast Movement must be on. |
| Slide | Fast Movement must be on. |
| Infinite Stamina | Fast Movement must be on. |
| No Fall Damage | Fast Movement must be on. |
| Backpack Items | Carried item use and backpack magazines. |
| Killcam | Compatible Killcam and DeathReplay enabled. |
| Pickups | Deathmatch/independent Team DM and a configured layout. |
| Colored Tracers | Team DM or a protected PFT squad. |
| Team Laser Colors | Team DM or a protected PFT squad. |
| Akimbo (WIP) | Eligible pistol; not active in Zombies. |
| Announcer | Per-mode choice, alongside the global audio master. |
| Friendly Fire | Team DM or a protected PFT squad. |
| Auto Quickslots | Medical quickslot binding. |
| Instant Search | Container search. |
| Arena HUD | Combat panels; also subject to the global HUD master. |
| Molotov (WIP) | BigBrain companion available; not Zombies. |
| Translocator (WIP) | Private reusable device; off by default, independent of Fast Movement. |
| Fast Bots | Non-Zombie modes. |
| Zombie Crowd | Zombies only; separate preference, default off. |

Source: [mutator selection policy](../ArenaMode.Client/Session/ArenaMutatorSelection.cs).

## Limits and items not to advertise as complete

- Tactical, Zombies, Akimbo, Molotov and Translocator remain **WIP**. The catalogue above
  describes implemented behavior, not a new certification of every scenario.
- M60 spare boxes and some large kit medical supplies still have recorded
  placement limits. See the [known follow-ups](FUTURE-WORK.md).
- No network multiplayer/Fika support, Capture the Flag, King of the Hill or
  persistent online leaderboard is implemented. Disabled previews and reserved
  flag recordings do not make those modes playable. Domination is implemented
  with the WIP scope documented above.
- More pickup layouts and general AI/navigation
  improvements remain follow-up work; native bots do not gain player vaulting
  or guaranteed pathfinding through every obstacle.
- This inventory does not publish the repository, grant new third-party asset
  rights or replace the outstanding release/package checks.
