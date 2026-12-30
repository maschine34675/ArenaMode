# Session economy (Arena shops)

The Arena shops change what traders sell while a private Arena session's server loads. This harness breaks each rule
of that feature in turn and requires a named check to fail.

```
pwsh -NoProfile -File tools/Run-ArenaVerification.ps1 -Harness SessionEconomyChecks -SkipUnitTests
```

It takes the installation from `-SptRoot` (without it, `SPT_DATABASE`). Run it through `Verify.ps1`: the script cuts
`BuildPing` out of `ArenaModeRouter.cs` and hands it to the project, so a bare `dotnet run` stops with a message.
`Verify.ps1` runs the mutants and then the `SessionEconomy*` xunit tests; a skip for a missing database fails.

## What is real and what stands in

**Real, linked from the mod:** the private session gate, the settings reader and `ArenaModeConfig`, both load steps,
Fence's state, the outcome, the builder, catalog, composition, ranking, rows and validation, the ammunition score,
the preset guard, the exclusion rules, the marker reader (`ArenaServerInstance`) and the body of `BuildPing`. SPT's
item, preset, handbook, locale and blacklist services are the real ones, over a hand-made database. That database,
the hand-made server start and the shop sets are the xunit tests' `SessionEconomy*` helper files.

**Stand-ins (`Program.cs`):**

- `RewardOfflineSession.Owner`: says who owns the private session. Linking it would pull in the rewards code. The
  real ownership behind the gate is in the xunit test `SessionEconomyGateNamesTheOwnedProfileOfThePrivateTreeOnly`.
- `FenceService` and `FenceBaseAssortGenerator`: they record which one was asked to generate Fence's stock. SPT's
  own need a whole server. This covers the call that the tests replace with `ArenaShopsFence.Regenerate`; what SPT
  then generates is not checked anywhere offline.
- `ConfigStore.ReadOptions`, `ArenaContext.Config`, and empty types for what `BuildPing` names but this feature does
  not touch.

**Not here:** SPT's injection and the installed database (xunit), and anything on screen (the session strip is in
`CompactSessionUxChecks`).

## Mutants

| Mutant | Check that fails |
|---|---|
| gate-on-the-marker-only | a lone marker does not open the gate |
| fence-step-without-gate | a lone marker changes no shop, no Fence size and no profile, and reports nothing |
| gate-failure-escapes | a failure while asking for the ownership is a no |
| default-on | the switch is off by default |
| unreadable-file-turns-on | an unreadable file leaves the switch off |
| switch-line-dropped | with the switch off nothing happens |
| no-fence-zeroing | an owned session with the switch on sets Fence's sizes to zero |
| discount-sizes-left-alone | an owned session with the switch on sets Fence's discount sizes to zero |
| no-fence-restore-on-failure | a failed publish puts Fence's sizes back |
| regenerate-with-base-generator | Fence's stock is generated again by FenceService, not by the base generator |
| regenerate-before-sizes-are-back | Fence's sizes are back before his stock is generated |
| publish-without-request | with the switch off nothing happens |
| fence-failure-ignored | a Fence that could not be emptied stops the publish |
| assign-before-validation | invalid shops leave every trader's shop as it was |
| assign-while-looking-up | a missing trader leaves every other shop as it was |
| quest-assorts-of-the-seven-only | a QuestAssort row id of a trader that keeps its shop stops the publish |
| failure-not-reported | a failed publish is reported as failed |
| jaeger-left-locked | publishing unlocks Jaeger |
| ref-top-level-left | every loyalty level of Ref asks for nothing |
| ref-standing-from-zero | a negative standing with Ref still gives level 4 |
| ref-left-locked | Ref is unlocked |
| ref-quest-locks-kept | Ref's quest locks are gone |
| ref-coefficients-changed | Ref's stock, prices and coefficients stay |
| ref-lowers-every-trader | no other trader's requirements or quest locks change |
| ref-empties-every-quest-assort | no other trader's requirements or quest locks change |
| ref-opened-after-a-failed-publish | a failed publish leaves Ref as he was |
| ref-half-open | a Ref without an entry in the profile is left as he was |
| missing-ref-unreported | a missing Ref leaves the shops active with one Warning |
| ref-exception-escapes | an exception while opening Ref costs only Ref |
| missing-shop-accepted | the validation refuses a missing shop |
| empty-shop-accepted | the validation refuses an empty shop |
| empty-id-accepted | the validation refuses an empty row id |
| duplicate-id-accepted | the validation refuses a row id used twice |
| preset-id-accepted | the validation refuses a row id that is a preset id |
| quest-assort-id-accepted | the validation refuses a row id that is a QuestAssort key |
| missing-parent-accepted | the validation refuses a part without its parent |
| missing-price-accepted | the validation refuses an offer without a price |
| missing-loyalty-level-accepted | the validation refuses an offer without a loyalty level |
| blacklist-ignored | an item on SPT's blacklist is not sold |
| later-blacklist-entries-ignored | an item a mod added to the configured blacklist is not sold |
| blacklist-additions-through-spt-ignored | an item blacklisted through SPT's service is not sold |
| id-mismatch-sold | a copy that kept the other item's id is not offered under it |
| unsold-copy-logged | a copy in a category no shop sells is not logged as skipped |
| unknown-category-sold | an item of a category the rules do not name is not sold |
| armbands-sold | an armband is not sold |
| loose-inserts-sold | a loose built-in insert is not sold |
| ammo-packs-sold | an ammunition pack filed as rounds is not sold |
| openable-packages-sold | an openable package is not sold |
| keys-sold | a key is not sold |
| all-special-equipment-sold | special equipment of no allowed kind is not sold |
| allowed-special-kind-dropped | rangefinders, compasses, tripwire kits and repair kits are sold |
| therapist-in-the-tiers | medication is sold by Therapist alone |
| exclusion-set-ignored | a configured excluded template is not sold |
| placeholder-name-sold | an item with a placeholder name is not sold |
| handbook-not-required | the Molotov has no handbook entry and is not sold |
| empty-prefab-sold | an item without a model is not sold |
| no-stack-size-sold | an item without a stack size is not sold |
| excluded-part-sold | a preset with an excluded part is not sold |
| part-outside-handbook-sold | a preset with a loose part outside the handbook is not sold |
| part-id-mismatch-sold | a preset with a part that kept another item's id is not sold |
| plates-kept | armor is sold without its plates |
| soft-inserts-dropped | armor keeps its soft inserts |
| weapon-without-preset-sold | a weapon without a default preset is not sold |
| gear-needing-parts-sold-bare | gear that cannot be used bare is not sold without a preset |
| broken-preset-sold | a broken default preset is not sold |
| broken-default-hides-a-usable-one | a broken default preset does not hide a usable one |
| lone-item-at-the-first-trader | a lone item takes its place in its top category |
| plates-from-the-first-trader | the first trader sells no plate |
| plates-by-value-alone | plates rank by class before value |
| large-group-by-position | a large group splits into six even shares |
| loyalty-level-four | an offer needs loyalty level 1 |
| buy-limit-kept | an offer has no buy limit |
| rounds-by-penetration-alone | rounds rank by what they do, not by penetration alone |
| old-small-group-formula | a small group spreads from the first trader to the last |
| no-tie-break | equal values rank by template id, whatever the order of arrival |
| unusable-price-counted | a missing, negative or non-finite price adds nothing |
| class-six-plates-spread | class 6 plates are sold by the last trader |
| finite-stock | a row is endless stock at 1 rouble |
| row-id-without-position | row ids are the SHA-1 of trader, template and position |
| row-id-is-preset-id | no row id of a built shop is a preset id |
| preset-parts-not-cloned | building shares nothing with the database |
| price-not-asked-while-building | an item given no price after SPT's cache was filled throws nowhere after the build |
| database-order-kept | a shuffled database builds the same shops |
| ping-reports-the-setting | the ping reports what happened, not the switch |
