# ArenaMode 0.8.1

23 December 2026. SPT 4.1.6 and 4.1.7. Single-player only. Successor of
[0.8.0](https://github.com/maschine34675/ArenaMode/blob/v0.8.1/docs/RELEASE-0.8.0.md).
Bundles shared **Redeploy.Core 1.0.28**, identical to the Core in Redeploy 1.1.4.

**On SPT 4.1.7 you need this version.** ArenaMode 0.4.0 to 0.8.0 accept only SPT 4.1.6 and refuse
every Arena raid on 4.1.7 ("Arena profile protection unavailable"). Your profile was never at risk
from that: Arena did not start. The release also corrects rewards that were lost at a time limit
and with a PitFireTeam squad. There are no new maps, modes or settings.

## Fixed

- **Arena runs on SPT 4.1.7.** Arena protects your profile by pausing what SPT writes in the
  background while it saves the restored profile, and it does that only on server versions that
  were read for it. 4.1.7 was compared with 4.1.6 and is admitted now. One thing had to be added:
  since 4.1.7 SPT writes your connected time into the profile every few minutes. In the moment
  Arena saves the restored profile, that would have hung the end of the raid until the server was
  restarted; the write now waits for the next time. SPT's own profile page also no longer believes
  you are still in a raid after an Arena match.
  [Review](https://github.com/maschine34675/ArenaMode/blob/v0.8.1/docs/reviews/SPT-417-NATIVE-REVIEW-20261223.md).
- **A Team Deathmatch that ends on its time limit keeps its rewards.** Depending on the moment the
  match began, its played time was reported one millisecond short of the limit; the server then did
  not take the round as finished and paid nothing, kills included. With the default limit of 10
  minutes this hit about one in eight of the matches that ended on the limit and began in the first
  half hour after the game was started. The result panel shows the full time as well. Reported in
  [issue 5](https://github.com/maschine34675/ArenaMode/issues/5).
  [Record](https://github.com/maschine34675/ArenaMode/blob/v0.8.1/docs/reports/2026-12/TDM-TIME-LIMIT-REWARD-20261217.md).
- **Tactical with a PitFireTeam squad pays its rewards when the followers fight.** The first kill or
  death of a follower made the whole match unpaid, your own kills included. Now your own kills also
  pay when the followers fight, and with the capture point off a round won by the squad pays its bonus.
  Kills by followers still pay nothing. Solo Tactical and Zombies with a squad were not affected.
  [Record](https://github.com/maschine34675/ArenaMode/blob/v0.8.1/docs/reports/2026-12/PFT-FOLLOWER-REWARD-SIDE-20261218.md).
- **A death in the very frame the time runs out** no longer costs the match its rewards (Team
  Deathmatch, Deathmatch with a time limit, Tactical without the capture point). Rare, found in the
  code. [Record](https://github.com/maschine34675/ArenaMode/blob/v0.8.1/docs/reports/2026-12/TIME-LIMIT-DEATH-REWARD-20261218.md).
- **A Domination match that ends on its time limit shows the full time** instead of one second less
  (`09:59` for 10 minutes). Display only.

Matches already played are not paid afterwards.

## Changed

- **The ArenaMode launcher shows the ArenaMode emblem** as its file icon in Windows and in the title
  bar of the profile picker.
- **Supported SPT versions are named exactly.** Arena starts on SPT 4.1.6 and 4.1.7 and on no other
  version. Earlier texts said "4.1.x", but 4.1.0 to 4.1.5 have not worked since 0.4.0. When a newer
  SPT version appears, Arena stays off on it until a release names it.

## Known limits on SPT 4.1.7

- The time you spend in an Arena match does not count towards SPT's connected time, because the
  profile goes back to its state before the match.
- A flea offer of yours that expires during a match comes back with the next server start, not at
  once. Nothing is lost.
- SPT 4.1.7's config presets (`user/config-presets`) are not copied into the separate Arena session
  that START ARENA · RESTART opens; it runs with the plain config files.

The limits of [0.8.0](https://github.com/maschine34675/ArenaMode/blob/v0.8.1/docs/RELEASE-0.8.0.md) apply unchanged.

## Installation

Close game and server first, back up your profile, then extract **ArenaMode-0.8.1.zip** into the SPT
root, merging `BepInEx/` and `SPT_Runtime/`. Update the client and the server together. The package
carries the same files under the same names as 0.8.0; your F12 settings and your own whitelist file
are not in it. If you edited `kits.json` or `ladder.json` in `SPT_Runtime/user/mods/ArenaMode/config`,
keep your copies: the package carries the defaults. Keep one copy of each Arena DLL and the supplied
**Redeploy.Core 1.0.28**; this version refuses Core 1.0.27 or older, and a newer Core should never
be replaced with an older one.

## Validation

Before the release: the full offline register and the test suite, an isolated SPT 4.1.7 server
(130 raid ends in a row while SPT wrote the connected time without a pause; without the correction
the 17th hung), and two independent reviews of the 4.1.7 change. SPT 4.1.6 was not run again in the
game for this release. The code added for 4.1.7 does nothing there; the reward and clock corrections
apply to both versions.

## Native release check

Pending.

## Package checks

Pending.
