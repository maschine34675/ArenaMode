# Default Arena whitelist review, 12 December 2026

Compared all 71 rows in [the shipped policy](../../../assets/arena-whitelist.json)
at `43f46b6c` with public Forge releases for SPT 4.1. Six rows changed, eight
version fields in total. The five denies, GUIDs, patcher filenames, review sides,
tiers and all user overrides are unchanged. The review used published assemblies,
source comparisons and offline tests. No game, server or deployment ran for this audit.

## Which versions to use

| Plugin | Previous | Reviewed now | Scope |
|---|---|---|---|
| [Dynamic Maps](https://github.com/acidphantasm/SPT-DynamicMaps/releases/tag/1.3.1) | 1.3.0 | 1.3.1 | Client and server. The server assembly still reports 1.0.4.0, its SPT metadata reports 1.3.1. |
| [Better BepInEx](https://github.com/JoelHauser/BetterBepInEx/releases/tag/v1.0.9) | 1.0.4 | 1.0.9 | Client. Keep ConfigurationManager installed. |
| [HUD Breakout](https://github.com/Niharkanta1/SPT.HudBreakout/releases/tag/1.4.2) | 1.4.1 | 1.4.2 | Main client only. Omit the separate Fika plugin on standalone SPT. |
| [Anvil-WebOverlay](https://github.com/maschine34675/WebOverlay/releases/tag/v1.14.0) | 1.12.0 | 1.14.0 | Client. Existing public API retained. |
| [Brighter Interiors](https://github.com/7Bpencil/SPT.BrighterInteriors/releases/tag/1.1.2) | 1.1.1 | 1.1.2 | Client. Preserve the case of `7Bpencil.BrighterInteriors`. |
| [Tarkova Cola](https://github.com/Yendaxddd/TarkovaCola/releases/tag/4.0.2) | 4.0.0 | 4.0.2 | Client and server. The existing 4.0.0 reward catalog still applies. |

**Two current releases need integration work.** A version difference gives a warning.
It does not prevent the mod from loading in direct play or in a new private session.
The independent identity, API and profile checks still apply.

### PitFireTeam

Update after this audit: the [saved follower integration](PITFIRETEAM-114-20261212.md)
supersedes the recommendation below. The new policy targets 1.1.4.

Keep 1.1.2 for squads. In [1.1.3](https://github.com/pitAlex/SPT-PitFireTeam/releases/tag/1.1.3)
and [1.1.4](https://github.com/pitAlex/SPT-PitFireTeam/releases/tag/1.1.4),
`SpawnBossFollower` and `SpawnGroupBots` both call `SpawnSavedFollower`, which
calls `BotCreatorClient.CreateBot` directly. Only the debug spawn still calls
`ActivateBotAtPosition`. Its signature still matches. Checking for that method
alone gave a false positive, even with 112 passing checks on 1.1.4.

Arena's [area reservation](../../../ArenaMode.Client/Compat/PitFireTeamAreaSpawns.cs)
and [round activation tracking](../../../ArenaMode.Client/Compat/PitFireTeamRoundLifecycle.cs)
both depend on the missing calls. Placement inside the selected area and the
activation count on later rounds are therefore at risk. Before raising the review,
cover the new asynchronous activation path, including cancellation and late spawns.
Test a bounded area and a second round with retained and replaced leaders.
The mismatch is established in released IL. Its in-game outcome was not measured.

### Tarkova Cola

4.0.2 changes the optional map-marker integration and version reporting. The
released progression and body paths still match 4.0.0. The comparison covered
135 research records and 127 achievements, pending offerings, refunds and
the client replacement seams. Keep the existing reward receipt identifiers.
Redeploy.Core 1.0.28 has its own 4.0.0 body baseline and can still warn on 4.0.2.
The [earlier native test](../2026-11/COLA-FOV-NATIVE-20261122.md) covered 4.0.0.

[4.1.3](https://github.com/Yendaxddd/TarkovaCola/releases/tag/4.1.3) retains
those catalog fingerprints. Its source tag points at the same commit as the
4.0.2 tag, so the following findings rely on the shipped DLLs.

- The new `/tarkovacola/mule/send` route calls `MuleSend.Send` and can update the
  stash, mail and insurance. [Arena's server patch](../../../ArenaMode.Server/Compat/ArenaTarkovaColaState.cs)
  covers the existing offering and refund methods. This new method is separate.
  The normal client skips the APEX tick and the ordinary death path while it
  recognizes Arena. A write during protected play has **not** been observed.
  Verify server-side suppression and late callbacks around entry and exit.
- Review new `ApexFx` and `MuleKick` transient references and timers in
  Redeploy.Core for death and live-body replacement. Preserve raid-wide allowances.
- Independently of Arena, the [author's migration warning](https://sp-mod.com/mod/3088/tarkova-cola)
  applies at server startup. Without the separate content package, 4.1.3 can
  remove BO7 inventory content from profiles and mail compensation. Use isolated
  profile copies for a future native test.

## Other findings

- Dynamic Maps keeps the corpse, quest, locked-door and map-marker contracts
  used by Arena and Core. Its new player marker reads the current player or
  Freecam. Its internal creation signature changes are outside the bound API.
  The 1.2.1 minimum stands. Retest the new raid canvas, minimap drag input,
  corpse cleanup, Domination markers and quest subscriptions across respawn.
- Better BepInEx changes field layout, default-value comparisons and key capture.
  Its player input blocker is unchanged. Check key binding and cursor release
  with the game menu open during a transition.
- HUD Breakout's root still reads the current player. The separately packaged
  `HudBreakout-FikaPatch.dll` has its own GUID and hard Fika dependency. In a
  normal standalone launch it can cause a loader warning before Arena evaluates
  plugin identities. Its GUID stays outside the policy. Overlapping HUDs remain possible.
- WebOverlay's public changes are additive. The cursor bridge and WebView2 loader
  remain unchanged. Check focus and quit with an active overlay during session switches.
- Brighter Interiors now adjusts registered stencil shadows and restores their
  original colors when removed. The target methods exist in EFT. Check visual
  contrast and scene transitions with other lighting mods.
- [Mod Profiler 1.5.0](https://github.com/maschine34675/ModProfiler/releases/tag/v1.5.0)
  counts exceptions via a timing finalizer and extends frame and memory reporting.
  Its tool entry remains unversioned.

## Verification

- `tools/Run-ArenaVerification.ps1 -ChangedSince 43f46b6c` passed all 74 steps
  for the implementation and test changes with no cache hits. The 73 selected
  harnesses passed. xUnit passed 5,348 tests and skipped two private reward
  baseline cases and one installed APBS case. A separate comparison checked
  the inventory and the session specification against all 71 policy rows.
- Forge returned 65 matched rows across 63 listings. The Content Backport patcher
  and ImpactCue Web Config each share the parent publication. Lookups used
  `/api/v0/mod/{id}?include=versions,source_code_links` and GUID and name queries
  with legacy listings included. The table uses the highest published numeric
  version in the SPT 4.1 line. Two 4.0 backports appeared later than their
  4.1 versions. Content Backport 2.0.6 has a timestamp one minute after 2.0.7.
  The higher 4.1 release takes precedence in all three cases.
- For changed releases, the ZIP sizes matched Forge and the SHA-256 digests
  matched the author releases. The review used the shipped BepInPlugin and SPT
  metadata and compared the affected methods.
  The previous [WTT Armory review](../2026-11/WTT-ARMORY-20261121.md) and
  [Healing Autocancel review](../2026-11/WHITELIST-FORGE-AUDIT-20261121.md)
  still apply to the same packages. No version was inferred for the six rows
  without an identifiable public listing. Keep ArenaMapPort's newer development baseline.
- `PitFireTeam100Checks` now requires matching release versions and calls from
  both real companion paths. 1.1.2 passed 114 checks. Both 1.1.3 and 1.1.4
  failed the new check at `SpawnBossFollower` as expected. The independent IL
  comparison confirmed the second path as well.
- `ColaReleaseChecks` passed on 3.0.1 (171 checks), 4.0.0 and 4.0.2 (212 each).
  A 4.0.2 client paired with a 4.0.0 server failed the offline digest check as
  expected. All eleven injected faults were detected against 4.0.2. The digest
  check belongs to the release harness only.
- `DynamicMapCorpseChecks/Verify-InstalledContracts.ps1 -MapPath` passed against
  the unpacked 1.3.1 client and local EFT metadata. The Domination marker check
  also passed with the full plugin directory, including `Markers/dot.png`.
  The marker warning threshold follows the new review. Later builds still
  require the same reflected APIs.

### Release ZIPs examined

| Package | SHA-256 |
|---|---|
| Tarkova Cola 4.0.2 | `57d056fe9aeecc3d2842d5d6f8268f10fa3843fca09f604da0dbd30bd3ce6ce6` |
| Tarkova Cola 4.1.3 | `771ae5f62a8b1fe725caef164e1c6bf25b9458ce247107ec1bc2cd19a5ca9eed` |
| PitFireTeam 1.1.3 | `bc3f346dd6f04facb9b9aead9547a6f3e360aef7e2bcf9cd071bdf835ae9ed25` |
| PitFireTeam 1.1.4 | `4fee130b1101b0182aac7706bde76eae88fc211e57c260efb6147f60b26a6a64` |
| Dynamic Maps 1.3.1 | `1a2fe7f5cd608418ed18f3058941fb1938d24f718a4c99557e6b4d53f9d821f4` |
| Better BepInEx 1.0.9 | `387d96208fbb938efc54f0f3ee2767f92dd63272bb075741106cbc4a7a24370b` |
| HUD Breakout 1.4.2 | `c2883276564f6956be2ffade375d644f1a6c02a8712b635d38590eed6bb02324` |
| WebOverlay 1.14.0 | `3beebb0eaf9ecd5bfbd578a67a2894ebcc35595abb4c2ec3251d35510cd6db4a` |
| Brighter Interiors 1.1.2 | `c54124d4b168a3e2ef09b760c13ebc773a50ee088509e5dca63fa12b93fc2ca3` |
| Mod Profiler 1.5.0 | `2deef057fcdda913774716584dc180780746e660cf4d8fff2ffc760838d6cda9` |

## Full inventory

A dash means no review field on that side or no corresponding publication.
The publication column is the Forge package version. Client and server show
the effective reviewed versions in the repository after this audit.

| # | Entry | Forge | Client / server | Disposition |
|---|---|---|---|---|
| 1 | [Tarkova Cola](https://sp-mod.com/mod/3088/tarkova-cola) | 4.1.3 | 4.0.2 / 4.0.2 | 4.0.2 reviewed, 4.1.3 deferred |
| 2 | [SAIN](https://sp-mod.com/mod/791/sain-solarints-ai-modifications-full-ai-combat-system-replacement) | 4.5.1 | 4.5.1 / 4.5.1 | Matches |
| 3 | [APBS](https://sp-mod.com/mod/1594/apbs-acids-progressive-bot-system) | 2.4.1 | – / 2.4.1 | Matches |
| 4 | [ABPS](https://sp-mod.com/mod/2097/abps-acids-bot-placement-system) | 2.1.0 | 2.1.0 / 2.1.0 | Matches |
| 5 | [BigBrain](https://sp-mod.com/mod/902/bigbrain) | 1.5.0 | 1.5.0 / – | Matches |
| 6 | [Waypoints](https://sp-mod.com/mod/827/waypoints-expanded-navmesh) | 1.9.0 | 1.9.0 / – | Matches |
| 7 | [ArenaMapPort](https://sp-mod.com/mod/3166/arena-map-port) | 0.7.0 | 1.0.0 / 1.0.0 | Development build ahead of Forge |
| 8 | [BEAQO](https://sp-mod.com/mod/3406/better-expanded-arena-quality-overhaul) | 1.1.0 | 1.1.0 / 1.1.0 | Matches |
| 9 | HiredOpsMapPort | – | 0.1.0 / 0.1.0 | No listing found |
| 10 | [Killcam](https://sp-mod.com/mod/3174/killcam) | 1.0.1 | 1.0.1 / – | Matches |
| 11 | [Redeploy](https://sp-mod.com/mod/3173/redeploy) | 1.1.4 | 1.1.4 / 1.1.4 | Matches |
| 12 | [AutoCorpseSearch](https://sp-mod.com/mod/2730/auto-corpse-search) | 2.2.0 | 2.2.0 / – | Matches |
| 13 | [DefaultAutoFireMode](https://sp-mod.com/mod/2740/default-auto-fire-mode) | 2.0.0 | 2.0.0 / – | Matches |
| 14 | [DualSideDoorBreach](https://sp-mod.com/mod/2752/dual-side-door-breach) | 2.0.2 | 2.0.2 / – | Matches |
| 15 | [LinkedSearchInStash](https://sp-mod.com/mod/2731/linked-search-in-stash) | 2.0.1 | 2.0.1 / – | Matches |
| 16 | [LowAmmoCue](https://sp-mod.com/mod/3046/low-ammo-cue) | 1.0.0 | 1.0.0 / – | Matches |
| 17 | [RaidMenuCleanupFix](https://sp-mod.com/mod/2733/raid-menu-cleanup-fix) | 2.0.0 | 2.0.0 / – | Matches |
| 18 | [StashFilter](https://sp-mod.com/mod/2907/stash-filter) | 1.1.0 | 1.1.0 / – | Matches |
| 19 | SurroundAudio | – | 1.0.0 / – | No listing found |
| 20 | [UnloadAllMagazines](https://sp-mod.com/mod/2739/unload-all-magazines) | 2.2.1 | 2.2.1 / – | Matches |
| 21 | [PitFireTeam](https://sp-mod.com/mod/2676/pit-fireteam) | 1.1.4 | 1.1.2 / 1.1.2 | 1.1.3 and 1.1.4 deferred |
| 22 | [DynamicMaps](https://sp-mod.com/mod/1431/dynamic-maps) | 1.3.1 | 1.3.1 / 1.3.1 | Updated |
| 23 | [UIFixes](https://sp-mod.com/mod/1342/ui-fixes) | 6.0.4 | 6.0.4 / 6.0.4 | Matches |
| 24 | [WTT-CommonLib](https://sp-mod.com/mod/2310/wtt-commonlib) | 3.0.8 | 3.0.8 / 3.0.8 | Matches |
| 25 | [WTT-ContentBackport](https://sp-mod.com/mod/2512/wtt-content-backport) | 2.0.7 | 2.0.7 / 2.0.7 | Matches |
| 26 | [WTT-Armory](https://sp-mod.com/mod/2246/wtt-armory) | 3.0.0 | 2.0.5 / 2.0.5 | Runtime metadata |
| 27 | [WTT-ContentBackport patcher](https://sp-mod.com/mod/2512/wtt-content-backport) | 2.0.7 | – / – | Filename only |
| 28 | [SVM](https://sp-mod.com/mod/236/server-value-modifier-svm) | 2.2.3 | – / 2.2.3 | Matches |
| 29 | [give-ui](https://sp-mod.com/mod/1617/give-ui) | 5.0.1 | – / 5.0.1 | Matches |
| 30 | [ContinuousHealing](https://sp-mod.com/mod/1884/continuous-healing) | 1.6.3 | 1.6.3 / – | Matches |
| 31 | [Continuous Load Ammo](https://sp-mod.com/mod/2112/continuous-load-ammo) | 1.2.0 | 1.2.0 / – | Matches |
| 32 | [Recoil Rework Legacy](https://sp-mod.com/mod/2190/recoil-rework-legacy) | 2.0.0 | 2.0.0 / – | Matches |
| 33 | [Fontaine FOV Fix](https://sp-mod.com/mod/701/fontaines-fov-fix) | 5.0.1 | 5.0.1 / – | Matches |
| 34 | [SPT Realism Common Lib](https://sp-mod.com/mod/3135/spt-realism-common-lib) | 0.1.0 | 0.1.0 / – | Matches |
| 35 | [Manimal Ammo Loading Animations](https://sp-mod.com/mod/2681/manimals-ammo-loading-animations) | 2.0.0 | 2.0.0 / 2.0.0 | Matches |
| 36 | [Increase Look Direction](https://sp-mod.com/mod/2121/increase-look-direction) | 1.3.0 | 1.3.0 / – | Matches |
| 37 | [Auto Shoulder Swap](https://sp-mod.com/mod/2639/auto-shoulder-swap) | 1.1.1 | 1.1.1 / – | Matches |
| 38 | [Dynamic External Resolution Patch](https://sp-mod.com/mod/2200/dynamic-external-resolution-patch-derp) | 1.1.2 | 1.1.2 / – | Matches |
| 39 | [Player Encumbrance Bar](https://sp-mod.com/mod/1374/player-encumbrance-bar) | 1.3.0 | 1.3.0 / – | Matches |
| 40 | [Bot Callsigns Reloaded](https://sp-mod.com/mod/1873/bot-callsigns-reloaded) | 2.0.6 | – / 2.0.6 | Matches |
| 41 | [Magazine Check Interrupt](https://sp-mod.com/mod/2643/magazine-check-interrupt) | 1.1.1 | 1.1.1 / – | Matches |
| 42 | [Accurate Circular Radar](https://sp-mod.com/mod/1100/accurate-circular-radar) | 1.3.4 | 1.3.4 / – | Matches |
| 43 | [Simple Crosshair](https://sp-mod.com/mod/1387/simple-crosshair) | 1.4.0 | 1.4.0 / – | Matches |
| 44 | [Better BepInEx](https://sp-mod.com/mod/3207/better-bepinex) | 1.0.9 | 1.0.9 / – | Updated |
| 45 | [Use Items Anywhere](https://sp-mod.com/mod/2386/use-items-anywhere) | 2.1.6 | 2.1.6 / – | Matches |
| 46 | [ImpactCue-UI-MOD](https://sp-mod.com/mod/3029/impactcue-ui-mod) | 2.0.3 | 2.0.3 / – | Matches |
| 47 | [ImpactCue Web Config](https://sp-mod.com/mod/3029/impactcue-ui-mod) | 2.0.3 | – / 2.0.3 | Bundled with ImpactCue |
| 48 | [Amand's Graphics](https://sp-mod.com/mod/592/amandss-graphics) | 1.8.0 | 1.8.0 / – | Matches |
| 49 | [Enemy Markers](https://sp-mod.com/mod/1858/enemy-markers) | 1.4.0 | 1.4.0 / – | Matches |
| 50 | [Fast Grenade Throw](https://sp-mod.com/mod/2783/fast-grenade-throw) | 2.0.0 | 2.0.0 / – | Matches |
| 51 | [VisualAssist](https://sp-mod.com/mod/2213/jankys-visual-assist) | 1.2.0 | 1.2.0 / – | Matches |
| 52 | [Manimal's Quick Cancel](https://sp-mod.com/mod/2969/manimals-quick-cancel) | 2.0.0 | 2.0.0 / – | Matches |
| 53 | [HUD Breakout](https://sp-mod.com/mod/3148/hud-breakout) | 1.4.2 | 1.4.2 / – | Updated |
| 54 | [Picture in Picture Disabler](https://sp-mod.com/mod/2667/picture-in-picture-disabler) | 2.1.0 | 2.1.0 / – | Matches |
| 55 | [Freecam](https://sp-mod.com/mod/164/freecam) | 1.4.8 | 1.4.8 / – | Matches |
| 56 | [DoorDash](https://sp-mod.com/mod/2214/doordash) | 1.2.0 | 1.2.0 / – | Matches |
| 57 | [Anvil-WebOverlay](https://sp-mod.com/mod/2879/weboverlay) | 1.14.0 | 1.14.0 / – | Updated |
| 58 | [ArmorClassIcon](https://sp-mod.com/mod/2934/armor-class-icon) | 1.1.1 | 1.1.1 / – | Matches |
| 59 | [Caliber Under Ammo Name](https://sp-mod.com/mod/2586/caliber-under-ammo-name) | 1.2.0 | 1.2.0 / – | Matches |
| 60 | [Compatibility Highlighter](https://sp-mod.com/mod/2859/compatibility-highlighter) | 1.3.2 | 1.3.2 / – | Matches |
| 61 | [Trader Modding and Improved Weapon Building](https://sp-mod.com/mod/1283/trader-modding-and-improved-weapon-building) | 2.1.2 | 2.1.2 / 2.1.2 | Matches |
| 62 | [BetterAmmoLoadingList](https://sp-mod.com/mod/2221/ball-better-ammo-loading-list) | 1.1.1 | 1.1.1 / – | Matches |
| 63 | [BrighterInteriors](https://sp-mod.com/mod/2613/brighter-interiors) | 1.1.2 | 1.1.2 / – | Updated |
| 64 | [DevBalaclavaFix](https://sp-mod.com/mod/1937/dev-balaclava-fix) | 1.2.0 | 1.2.0 / – | Matches |
| 65 | [HealingAutoCancel](https://sp-mod.com/mod/1274/healing-autocancel) | 5.0.1 | 1.1.0 / – | Runtime metadata |
| 66 | [SmajlecLights](https://sp-mod.com/mod/2601/smajlecs-lights) | 1.3.0 | 1.3.0 / – | Matches |
| 67 | UiBridge | – | – / – | Local tool |
| 68 | [ModProfiler](https://sp-mod.com/mod/2952/mod-profiler) | 1.5.0 | – / – | Unversioned tool |
| 69 | LogTools | – | – / – | Local tool |
| 70 | ConsoleToMonitor | – | – / – | Local tool |
| 71 | LogTools patcher | – | – / – | Local tool, filename only |
