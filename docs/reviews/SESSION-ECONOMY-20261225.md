# Arena shops: one-rouble traders in the private Arena session

Date: 2026-12-25. Branch `feature/arena-shops` from `master` `166a5b42` (0.8.1). First of the two pull requests agreed
in [issue 4](https://github.com/maschine34675/ArenaMode/issues/4); the clean slate is the second and is not in here. Run
in the game on 2026-12-26, and again on 2026-12-30 after the last change of what is sold (see "In the game").

With the switch on, the traders of a **private Arena session** sell weapons, parts, gear, ammunition, medication and
provisions for 1 rouble each, from the weakest items at Prapor to the best at Jaeger. The switch is
`sessionEconomy.arenaShops` in `config.json`, "Arena shops" on the config page, and it is **off by default**. The code
is in `ArenaMode.Server/SessionEconomy/`.

## What did not change

- **A normal server.** Without the private ownership both load steps return at once: same traders, same Fence, same
  profile, same ping, no log line.
- **A private session with the switch off.** The same on the server. In the client only the session strip's ask is new
  (see "The ping and the session strip").
- **The real profile.** The shops exist in memory only. The only profile writes are the unlocks of Jaeger and Ref, in the
  session's own copy of the profile, where SPT then also saves the loyalty level it works out for Ref. Nothing of the private tree is written back, as before.
- **Arena kits, Gun Game and the reward payout.** The ladder's ammunition score moved into a shared method
  (`ArenaAmmoScore`), with the same formula; the Gun Game pool is unchanged.

## The gate

`ArenaPrivateSessionGate` asks `RewardOfflineSession.Owner(root)`, where `root` is the server's working directory. The
reward startup takes that ownership at priority 0, with rewards on or off, after it has compared the lease, the marker
and the folder and holds the normal tree's server lock. The lease also names the one profile of the private tree.

**The marker is not enough.** `ArenaServerInstance.IsArenaInstance` only says that an `arena-session.json` lies in the
working directory. A marker without an offline session starts an ordinary server. With a gate on the marker, a file left
behind in a normal SPT folder would change the real traders and unlock Jaeger and Ref in the real profile. Never gate a session
economy step on it.

No ownership means: do nothing. A failure while asking counts as no ownership, with one Warning for the process.

## The switch

- The steps run long before `ConfigLoader` (PostLoad+100), so `ArenaEarlySettingsReader` reads `config/config.json`
  itself. It only reads: it never writes, completes or creates the file.
- A missing file, section or key means off. A file that cannot be read means off, with one Warning.
- The file is read **once** per server start. The switch applies at the next Arena start, not at the next raid.
- The session helper copies the mod folders when it builds the private tree, so the switch has to be set before Arena
  starts. A change to the switch during a private session goes into the copy and is lost with it. The note beside the
  switch says both. The page's In-game tab differs: by the code the client writes what it is sent into its own BepInEx
  config, which the private session shares, so those changes stay.
- **The page has to be closed before START ARENA.** It is Blazor Server and holds a WebSocket (`/_blazor`) while it is open.
  `RewardReturnQuiescence` counts that as an active request, so the entry waits 45 s, gives up with
  `http-drain/timeout; active requests=1` and returns to normal SPT. Seen twice in the first in-game test. The wait is older
  than the shops, but this switch sends the player to the page right before the start, so the note beside it says so.

## The two load steps

| Step | Priority | Does |
|---|---|---|
| `ArenaShopsFenceStep` | 699999, directly before SPT's `TraderCallbacks` | Asks the gate, then the switch. If both say yes, it remembers Fence's six sizes (stock, weapon presets, equipment presets, and the same three of the discount stock) and sets them to zero. |
| `ArenaShopsPublishStep` | 850000, between `PresetCallbacks` and `RagfairCallbacks` | Runs only if the first step acted (`fence.Requested`). Builds all seven shops, checks them, looks up all seven traders, then assigns. Then it unlocks Jaeger and opens Ref. |

- **Before 700000** because `TraderController.Load` generates Fence's stock there, and his later refreshes read the same
  sizes.
- **After 700000** because the same method applies SPT's trader price multiplier to the stock it finds.
- **After 800000** because the default presets are ready then.
- **Before 900000** because the flea builds its trader offers there, so the shops are on the flea from the start.

`ArenaShopBuilder` changes nothing in the server and returns copies: a purchase writes into a row, and SPT's preset
lists hold the live presets. `ArenaShopValidation` then refuses the set if a shop is missing or empty, if a row ID is
empty, used twice, a preset ID or in any trader's `QuestAssort`, if a part has no parent, or if an offer has no price or
loyalty level.

## What is sold

| Trader | Sells |
|---|---|
| Prapor, Skier, Peacekeeper, Mechanic, Ragman, Jaeger | The handbook's weapons, weapon parts, gear and rounds and a few kinds of special equipment, in six tiers |
| Therapist | Medication and provisions only, outside the tiers |
| Fence | Nothing of his own (see "Known effects") |
| Ref | His own stock at his own prices, all of it at once (see "Ref") |
| Every other trader | What they sold before |

- **Secure containers are sold.** The handbook files them under Gear, so all nine of its entries are on sale, the waist
  pouch included.
- **Of special equipment** only rangefinders, compasses, tripwire kits and repair kits are sold, by item class. The rest of
  that category (markers, jammers, cameras, charges, the radio transmitter, amulets, the multitool) serves one quest, map or
  event each, and content mods file their quest items there. An allow-list, so that a new one is not sold by default.
- **A weapon** is its default preset. A weapon without one is not sold.
- **Two default presets** for one item (a mod can add a second): the first by ID that `ArenaPresetGuard` accepts.
- **Armor, rigs and helmets** are their default preset **without the removable plates**; built-in soft inserts stay.
  Plates are sold on their own. Gear with a required or locked slot and no default preset is not sold.
- **Everything else** is the single item, also gear without such a slot.
- **Not sold:** keys and keycards, openable packages (Christmas gifts, the pumpkin), barter items, info items, task items,
  maps, money, ammunition packs, armbands, loose built-in inserts, and any handbook category these rules do not name.
  Keys, packages, ammunition packs, armbands and built-in inserts are left out by their item class, wherever they are filed:
  the handbook has a key, the Labyrinth valve handwheel, under Special equipment, and the gifts under Storage containers.
  Opening a package hands out random items past every rule here. A content mod's items follow the same rules.

An offer costs 1 rouble at loyalty level 1 and has no buy limit. Its stock is 9,999,999, because SPT counts down even an
"unlimited" row and refuses a purchase above the stock. Row IDs are a hash of trader, item and position, so the same
database gives the same IDs. An ID must never be a preset ID: the flea would sell that preset complete, plates included.

### Exclusions

These are never sold, neither alone nor inside a preset. A preset with one excluded part is left out whole, except for a
plate, which is removed anyway.

| Rule | Reason in the log |
|---|---|
| SPT's item blacklist, both as `ItemFilterService.IsItemBlacklisted` knows it (a copy from SPT's start plus what was added through its API) and as the configured list reads now (`GetBlacklistedItems`), which content mods add to directly | `blacklisted` |
| The template's `Id` is not its key in the database, a mod's copy that kept the other item's `Id` | `id-mismatch`, `part-id-mismatch` for a part |
| `ArenaTemplateExclusions.ExclusionSet` with the configured `excludedTemplates`; this holds the Translocator | `excluded-template` |
| The game's `DO_NOT_USE` marker in the English name | `placeholder-name` |
| No model (`Prefab.path` is empty) | `no-model` |
| No handbook entry; this keeps the Molotov out | none for an item itself, `part-no-handbook-entry` for a part |
| No usable `StackMaxSize`: one purchase would never end | `no-stack-size` |

An item that needs a default preset and has none is logged as `no-default-preset`, one whose preset fails
`ArenaPresetGuard` as `broken-preset:<problem>`.

A built-in insert inside an armor needs no handbook entry. A part's reason carries the prefix `part-`. The stack size is
asked of the sold item only: parts are bought with it, one each. An item that players may not list on the flea
(`CanSellOnRagfair`) is not excluded for that.

### Counts on SPT 4.1.6

Counted on a running SPT 4.1.6 server with Arena as the only mod and the default `excludedTemplates`:
**2,960 offers** in 4,499 rows.

| Trader | Offers | of these plates |
|---|---|---|
| Prapor | 507 | 0 |
| Skier | 468 | 6 |
| Peacekeeper | 471 | 6 |
| Mechanic | 485 | 6 |
| Ragman | 478 | 6 |
| Jaeger | 467 | 13 |
| Therapist | 84 | 0 |

**39 items** of the sold categories are left out:

| Items | Reason | Which |
|---|---|---|
| 30 | `blacklisted` | SPT's list: unfinished AXMC parts, shrapnel, two 12.7x108 mm rounds, four signal flares, test items and others |
| 8 | `no-default-preset` | The SP-81 and seven signal cartridges (six RSP-30, one ROP-30) |
| 1 | `part-no-handbook-entry` | The RShG-2 rocket launcher: the rocket in its preset has no handbook entry |

SPT adds nine default presets at start (`customItemGlobalPresets` in `configs/item.json`), so the AK-50, the SCAR-H
X-17, six helmets and the 6B13 M (Christmas Edition) are sold. A count from the database files alone gives 2,951
offers and 48 left out.

Left out by class or category and not counted above: 25 armbands, 343 loose built-in inserts, four openable packages and
twelve items of special equipment.

## Tiers

The six traders are the tiers, in the order of the table above.

- **Group.** An item is ranked within its handbook sub-category, a round within its calibre.
- **Value.** The sum of the handbook prices of everything in the offer. For rounds it is the score of the Gun Game
  ladder: penetration * 2 + damage * pellets * 0.25. Penetration alone would put buckshot last.
- **Six or more items:** six even shares, `floor(rank * 6 / count)`, with rank 0 the weakest.
- **Two to five items:** stretched from Prapor to Jaeger, `floor(rank * 5 / (count - 1) + 0.5)`. The weakest is at
  Prapor, the best at Jaeger.
- **A lone item** has no rank in its group. It takes the place its value has among everything sold in the same top-level
  category (a round among all rounds). Otherwise every such item would be at Prapor.
- **Plates** go by class, then value. Class 6 and up is at Jaeger. The rest is spread evenly over Skier, Peacekeeper,
  Mechanic and Ragman. Prapor sells none.
- **Price rule.** A missing, zero, negative or non-finite price adds nothing. An offer counts as unpriced only if all
  its parts are, and then ranks below every priced one.
- **Ties** go by template ID in ordinal order, so the order of the database never matters.

The tiers are calculated, so a few places look odd. That is accepted.

## Jaeger

After the shops are in place the step sets `Unlocked` in the `TradersInfo` entry of the lease's profile, in the loaded
profile. SPT's own save writes it into the private copy. If the profile is not loaded or has no entry for him, there is
one Warning and the shops stay. `UnlockedByDefault` of the trader itself is not touched.

## Ref

Issue 4 said that Ref stays untouched. His stock, prices, price coefficients and restock do. What changed on 2026-12-30 is who can
buy from him: he sells good complete weapons for GP coins, but a new character does not have him at all, and most of his shop
waits for levels 2 to 4. In a session that opens every other shop he would be the one closed door. After the shops are in place the
step therefore:

- sets the requirements of **each of his loyalty levels** to player level 1, no sales and a standing of -1000, in memory. Writing
  a level into the profile would not last: `TraderHelper.LevelUp` works it out from these requirements at every trader list,
  purchase and sale, and the client does the same from the served list. So every profile has level 4 with him;
- empties his **quest locks** (`QuestAssort`), in memory. They hold back six of his 167 offers on SPT 4.1.6;
- **unlocks** him in the session's copy of the profile, like Jaeger.

SPT merges all quest locks into a map of its own at the first request for a shop, after every load step, so emptying his is enough.
A mod that asks for a shop during the load before 850000 would keep his six offers locked.

All of it is looked up before the first change, so he is opened or left as he was. If he is not in the server, has no usable loyalty
levels or no entry in the profile, there is one Warning that names him, and the shops stay.

## When something fails

No exception leaves either step: it would stop the server start.

1. Everything that can fail runs before the first shop is assigned. All seven are published or none.
2. On a failure SPT's traders stay as they are.
3. Fence was generated empty by then, so his six original sizes are put back **first**, and only then
   `FenceService.GenerateFenceAssorts()` runs. If that fails too, his own refresh timer fills him later.
   `GenerateFenceBaseAssorts()` must not run again: it appends to the stock he draws from. A size that another mod
   set between the two steps is overwritten by this restore.
4. There is one Warning with the reason, the ping says `failed`, and the session strip shows it.
5. If Fence could not be emptied in the first step, the second publishes nothing and takes the same path.

A failed Jaeger unlock, or a Ref who could not be opened, is not a failure of the shops.

One bad item costs that item where a rule above names it. Other broken template data from a mod, for example an empty
entry in a slot list, can stop all seven shops; the Warning shows the error.

## Log

- Info, on success: the number of offers and of skipped items.
- Debug, on success: one line per reason with the item IDs, `Arena shops skipped (<reason>): ...`. This is where to look
  for a missing item.
- Warning: shops not published, Jaeger still locked, Ref left as he was, unreadable settings, unreadable ownership.

## The ping and the session strip

The ping gets one optional object, `"sessionEconomy": {"arenaShops": "active"}` or `"failed"`. It reports what the
server **did**, never the setting. Without an attempt (no private ownership, or the switch off) the member is absent.
The client treats a missing, malformed or unknown value as absent, and an older client ignores the member.

With an outcome the strip has a second line, both at 11 pt in the same box: `ARENA SHOPS · EVERYTHING 1 ROUBLE` or
`ARENA SHOPS FAILED · SEE SERVER LOG`. Without one it stays as it was, one line at 13 pt.

**The strip asks the server itself.** Only a ping carries the outcome, and a player who goes from the main menu straight
to a trader sends none. So the visible strip asks while no answer is known, at most three times per game process and at
least 10 seconds apart. Each ask holds the main thread for at most 250 ms.

Side effect: the settings poll of the menu (`SettingsSync`, every 10 s) and its first upload wait for any successful
ping. In a private session they now start with the first menu instead of the Arena selection. This is so with the switch
off as well. The automatic ARENA selection on the side screen, which asks the server without a time limit, also relies
on that earlier answer: a private server that hangs after it holds the menu, as it holds the settings poll. A normal
session has no strip and is unchanged.

## What the shops rest on in SPT

Read in the source of 4.1.6 and 4.1.7, which behave the same here. Check these again for a new SPT version:

| SPT | What the shops need from it |
|---|---|
| `OnLoadOrder` | Profiles at 600000, traders at 700000, presets at 800000, the flea at 900000, one after another |
| `TraderController.Load` | Generates Fence from the config's sizes, and multiplies prices only there |
| `FenceService` | Reads the sizes again on every regeneration, so he stays empty |
| `TradeHelper` | Refuses more than the stock and lowers it by what was bought, whatever `UnlimitedCount` says |
| `TraderAssortHelper.ResetExpiredTrader` | A restock copies the live rows and does not refill them |
| `RagfairOfferGenerator` | One offer per root row of a trader; a row with a preset's ID becomes that preset |
| `PresetHelper` | The default presets, as live objects |
| `HandbookHelper.GetTemplatePrice` | Can throw at the first question about an item that got no price. The builder asks for each item it sells, so that the flea is not the first to ask |
| `SaveServer` | The loaded profile, saved by SPT's own timer |

**The comment on `TraderController.Load` in SPT is outdated.** It still says that a pristine copy of each trader's stock
is kept. The code has no such store any more. So nothing in SPT brings the old stock back or refills ours, and
"unlimited" can only be a very large number. An SPT update may change this without the comment showing it.

## Known effects

- **Other mods' rows.** Rows that a mod adds to these traders after our step stay, at their own price. Rows added before
  it are replaced with the rest of the shop.
- **Items added after our step** are not sold.
- **Fence** starts empty. He shows what a player sells to him until his next full regeneration. A mod that sets his
  sizes again later fills him. SVM's Fence section did not: he stayed empty with it.
- **Price discounts of other mods** still apply: with Skills Extended, Prapor's offers were served at 0.97 roubles to
  the tested profile.
- **Cost on the server.** A trader screen is about as fast as before. A large flea category takes about 4 to 9 ms
  more. At start the server used 10 to 37 MB more in these runs and up to about 50 MB in an earlier one, close to the
  spread between starts. With Arena alone the start took about 0.5 s longer, measured in steps of about 0.5 s; with the
  other mods no difference showed.
- **Jaeger** can give the session's profile repeatable tasks, since he is unlocked there.
- **Ref's purchase limits stay.** Every offer of his has one per restock, most of them 1 to 3 pieces.
- **Ref at level 4** also buys from the player at that level's rate, and quests that ask for his level can open in the session's
  profile. Offers that other mods add to him are opened too. All of it ends with the copy.
- **SPT's per-profile item blacklist.** For a profile with `BlacklistedItemTemplates`, SPT drops all parts from every
  trader's offers, so weapons and armor appear bare. The stock shops have the same fault.
- **Flea average price.** On 4.1.6 it reads -1 for an item that only traders offer. 4.1.7 corrected that.

## Checks

- **`tools/SessionEconomyChecks`:** 84 mutants, each breaks one rule of the shops and a named check has to fail; all
  are rejected. It also runs the 162 `SessionEconomy*` xunit tests. Its README lists what is real and what stands in:
  the ownership question, SPT's two Fence services and a few small types are stand-ins. The session strip is checked in
  `tools/CompactSessionUxChecks`, the ping field in `tools/NativeMenuChecks/Verify-SessionPing.ps1` (17 mutants).
- **xunit, whole suite:** 5,597 tests, 5,564 passed, 16 skipped, 17 failed. The same 17 fail on `master` on the test
  machine.
- **Verification runner, `-ChangedSince master`:** 81 harness steps, run before Ref was added; after it the steps of the shops and the ping were run again. 48 pass as they are and 7 more with the game path
  variables or run directly. 26 cannot pass on the test machine, and `master` has the same result there: fixed
  `D:\SPT41` paths, missing decompiled sources or game files beside the checkout, one missing third-party release,
  symbolic link rights, a hash that expects CRLF, and one fault of `VerificationRunnerChecks` itself.

## Server runs

The server built from this branch, on SPT 4.1.6, in a throwaway copy of an installation. Two mod sets: Arena alone,
and Arena with 13 other server mods (ABPS 2.1.0, APBS 2.4.1, ArenaMapPort 1.0.0, Dynamic Maps 1.3.1, ImNotFestive
1.1.0, SAIN 4.5.1, SVM 2.2.3, Skills Extended 3.1.4, TraderModding 2.1.2, UI Fixes 6.0.4, WTT-ContentBackport 2.0.7,
WTT-ServerCommonLib 3.0.8, spt-realism-common-lib-server 1.0.1). The private ownership was real: Arena's own code
wrote the lease and the server took it. Only the grant and the request were synthetic, as in the tests. Restock timers
were shortened to 20 s, Fence's to 15 s; the timings used the normal ones. Jaeger's save, the config page, the timings and
memory were not repeated after the ID check on preset parts. After the last change, the rules for special equipment, packages
and keys, the switch-on part was run again: offers, purchases, restock, Fence, flea and log. Ref was added after that. His own run is the last part of the table, and offers, purchases, restock, Fence, flea and log
of the seven shops were run once more.

| Checked | Result, both mod sets |
|---|---|
| Offers | 2,960 with Arena alone, 3,416 with the other mods (456 of them items of WTT-ContentBackport). The content rules held for every served row. |
| One round bought 200 times, one weapon 50 times | All accepted, 1 rouble each. With the switch off the weapon stops at SPT's limit of 5. |
| Forced restock of all seven shops | Same rows; stock is lower only by what was bought. |
| Fence | Empty at the start and after his timer. Stocked with the switch off. |
| Fence, SVM's Fence section set to 800 (other mods only) | About 1,900 items with the switch off, none with it on. |
| Flea | 19 searches, each found the Arena offer from the start, at 1 rouble and without plates. |
| Marker file without ownership | The server started, the ping has no `sessionEconomy`, and shops, Jaeger and profile are as with the switch off. |
| Jaeger | Unlocked in the served profile and in the private copy after SPT's own save. The normal tree's profile is byte-identical. |
| Forced failure (a test mod put an Arena row ID into a `QuestAssort`) | Ping `failed`, one Warning, SPT's seven shops as with the switch off, Fence stocked, Jaeger locked. Run before Ref was added; for him the harness covers it. |
| Ref, for a new character that has him locked, with a standing of -0.5 | Unlocked at level 4. Offers served: 25 with the switch off; 167 with it on, all of the database's (59 and 309 with the other mods). None of his offers seen on the flea is locked. Prices unchanged. |
| A level 4 offer of Ref bought with GP coins | Accepted. Level 4 holds after it and after a restart. The normal tree's profile is byte-identical. |
| Config page | Served with the group, the switch (it follows the setting) and the caption. |
| Log | No Error or Warning line that the run with the switch off does not have. |

With the other mods, 138 items are left out, most of them `blacklisted`: WTT-ContentBackport adds to SPT's list after
`ItemFilterService` has copied it.

| Median, switch off / on | Arena alone | With the other mods |
|---|---|---|
| Server start | 3.8 / 4.3 s | 11.3 / 11.3 s |
| Trader screen, the seven shops | 8 to 16 / 8 to 11 ms | 8 to 17 / 8 to 12 ms |
| Flea, weapons category | 61 / 65 ms | 68 / 77 ms |
| Server working set after start | 599 / 609 MB | 806 / 843 MB |

## Review

An adversarial review of the whole branch ran after the implementation. What it found and what was changed:

- **Blacklist entries that content mods add were sold** (100 items with WTT-ContentBackport). The catalog now asks
  SPT's live list too.
- A template whose `Id` is not its database key was sold under the other item's `Id`; it is skipped as `id-mismatch`.
- Of two default presets, a broken one could hide a usable one.
- Ammunition packs that a mod files under another category were sold.
- Some rules were held by no test or mutant; both were added.
- Comments, the config page's caption and this document were corrected where they said more than the code does.

## In the game

2026-12-26, SPT 4.1.6, Arena 0.8.1 with this branch at `f5b88b20`, 15 server mods in the private session, entered with
START ARENA · RESTART. The server log of the session: `Arena shops active: 3433 offers at 1 rouble, 142 items skipped; Fence is empty.`

- **Strip:** both lines fit on the character, trader, flea market and location screens.
- **Jaeger's screen** opens and sells.
- **Buying:** a 6B45 for 1 rouble, without plates, and 200 rounds of .50 BMG M903 in one purchase for 200 roubles.
- **Flea market:** the traders' offers are listed at 1 rouble. A weapon the character has not examined shows as "Unknown item".
- **One Deathmatch with own gear:** protected end completed, reward paid after the return to normal SPT.
- **Normal profile:** the same items and counts in the backups before and after the session. Only the experience of the
  match reward was added.

The test found one-purpose items and gifts on sale and led to the last change of what is sold.

2026-12-30, a second look after that change. The build was that of the follow-up branch `feature/clean-slate`, with the clean slate
switched off; the rules of what is sold are the same code. The server log: `Arena shops active: 3416 offers at 1 rouble, 138 items
skipped; Fence is empty.`

- **What is sold:** the tester looked through the shops and found no item that should not be there.
- **Fence** is empty in the Arena session. **Ref** sells his own stock.
- **Back in normal SPT,** Prapor and Fence show their usual stock and prices.

2026-12-30, a third look, at Ref, with a new level 1 character that had Jaeger and Ref locked in normal SPT. The build was again that of
`feature/clean-slate` with the clean slate switched off; what it does with Ref is the same code.

- **Ref** is unlocked at loyalty level 4, all his level tabs can be chosen, and the level 4 tab lists his offers at his GP prices.
- **Jaeger** is unlocked, at loyalty level 1.
- **Buying from him,** in a later session with the clean slate switched on for its GP coins: a level 4 rifle for 39 GP coins arrived
  in the stash, and he stayed at level 4. A second one was refused until his restock, by his own purchase limit.

## Not done

- Nothing was run on SPT 4.1.7. Only its source was compared.
- The session helper is not part of the server runs. Its handover ran in the game only.
- The client's own cost of the longer lists was not measured.
- PitFireTeam adds a trader of its own. By the code that trader is not touched; it was not run together with the shops.
