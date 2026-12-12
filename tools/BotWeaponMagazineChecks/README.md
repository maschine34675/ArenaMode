# Bot weapons without a magazine

The Arena server names every bot of a live Arena raid whose weapon arrives without a magazine: one Warning per weapon
with the bot's name, role and level, the weapon's template name and id, the equipment slot, and the mode and map. The
owner asked for it on 2026-12-11, after one measured match in which SAIN threw every frame for a bot nobody could
name any more (docs/reviews/TDM-ASSEMBLY-SPEED-20261129.md, D). It reads and repairs nothing.

```
pwsh -NoProfile -File tools/Run-ArenaVerification.ps1 -Harness BotWeaponMagazineChecks -SkipUnitTests
```

## What is checked

`ArenaMode.Server/Services/ArenaBotWeaponMagazineCheck.cs` holds the rule, the line and the counter;
`ArenaMode.Server/Patches/ArenaBotWeaponMagazinePatch.cs` is the postfix on `BotGenerator.PrepareAndGenerateBot`
(the same target as the team armband patch: the bot is finished, a replacing generator such as APBS is done).

- **The rule.** A weapon in `FirstPrimaryWeapon`, `SecondPrimaryWeapon` or `Holster` of the bot's equipment needs a
  magazine when its template does not reload through the barrel (`ReloadMode` other than `OnlyBarrel`) and has a
  `mod_magazine` slot; it has one when an item with that slot id hangs under it. Internal magazines and revolver
  cylinders are items in that slot and are not exempt: the rifle of the incident (AXMC, `627e14b21713922ded6f2c15`) has
  an internal magazine in a slot its template does not require. The knife's slot, weapons carried as loot, an unknown
  template and a weapon without the slot are not reported.
- **The installed database.** Every weapon template is run bare and with something in the slot. Measured on SPT 4.1: 164
  weapons (items; the category nodes above them are left out), 148 with the slot, 15 barrel loaders (none with the
  slot), one test item with neither. A missing database fails the harness; it is never skipped.
- **The gate.** Only the live Arena raid of exactly this session on this map, in every mode and with a protected team as
  well. Any other request returns before the bot is looked at: the template lookup, the first thing that reads a weapon,
  is counted and must stay at zero. The harness stands in for the session service. The real
  `ArenaSessionService.TryGetLiveRaid` (another session, another map, armed but not started, a stale raid, one key per
  raid) is covered by the xunit class `ArenaBotWeaponMagazineCheckTests`, which `Verify.ps1` runs after the mutants;
  like its neighbours `TryGetTeamDeathmatchBotContext` and `TryGetBotTierContext` it has no mutant of its own.
- **The levels.** The first 25 weapons of a raid are Warnings, the 26th adds one line that says so, the rest is Debug;
  the next raid starts at one again. Every raid has its own count (several profiles can have a live raid on one server),
  and the last 8 raids are remembered. A failure of the check costs one Warning per server start and no bot, and so does
  a log sink that throws.

- **Read only.** The bot is compared before and after as text (ids, templates, parents, slots, equipment root, name,
  level, side, role); a JSON comparison without SPT's converters would not see a changed id.

Every mutant changes one literal of one of the two files and fails the check it names.

## What is not checked here

No generated bot with such a weapon was kept anywhere (APBS records the weapon's id and name only, and the Arena
server's log of the incident was replaced by the next session), so the bots are made by hand in the shape SPT serves
them. That the patch applies on a running server and sees APBS's finished weapons is a matter for a raid.
