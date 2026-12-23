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

Ran on the GPU test host SPT-GPU-2 (SPT 4.1.7) with these exact binaries, Redeploy 1.1.4, PitFireTeam
1.1.4 and ArenaMapPort 1.0.1:

- A Deathmatch on Factory started, which 0.8.0 refuses on 4.1.7; death and respawn worked.
- Domination and Team Deathmatch on Factory ran to a time limit of 120 s. Both report the full time, and
  the won Team Deathmatch paid 11,000 RUB and 1,100 XP after the next server start.
- Two Tactical matches on Factory with two PitFireTeam followers. In the first the followers scored four
  kills and the server still accepted the match; without an own kill it paid nothing, as intended. In the
  second three own kills in a lost match paid 3,000 RUB and 300 XP.
- A separate Arena session was entered and left through the 0.8.1 helper, with a Team Deathmatch on
  Skybridge in it.
- An ordinary Factory raid ran with a Redeploy respawn.

Across the first three Arena matches, the separate session included, the profile file changed in two
timestamps only. No warning or error from ArenaMode, ArenaMapPort, Redeploy or Core on the client;
one ArenaMode warning on the server, about a bot's vanilla G36 without a magazine.

Not run in the game: SPT 4.1.6, Zombies, Gun Game, an own kill and a follower's kill in the same
match, a follower's death, a Tactical round won with a squad, Tactical without the capture point, a
Deathmatch that ends on its time limit, a death in the frame the time runs out, the new emblem in
the profile picker, 10v10, Block and Fort, and rewards earned in a separate session. Record:
[GPU-RELEASE-081-20261223.md](https://github.com/maschine34675/ArenaMode/blob/master/docs/reports/2026-12/GPU-RELEASE-081-20261223.md).

## Package checks

Built from `2cd03a96c8f07ac0e580801cf14c5e71a5948714`. ZIP SHA-256:
`8499eb1d90eb43d269abd927d0398239a41abd4a465380561d48e262026b0385` (7,683,231 bytes, 74 files). The
bundled Core is byte-identical to the one in Redeploy 1.1.4. The package verifier and the PitFireTeam rule
(no PitFireTeam binary or payload) passed. Tests in the isolated source snapshot: 5,431 passed, four
skipped because of their environment. The full offline register ran without its cache on the version
commit `d56753cf`: 188 of 188 steps, the suite among them (5,432 passed, three skipped). The build commit
on top of it changes documents only.

VirusTotal results below apply to these exact binaries. Five were scanned on 23 December 2026;
the result for the Core, which is unchanged since 0.8.0, is that of 12 December 2026, because a
new analysis requested on 23 December was still queued an hour later. The five DLLs had no
malicious or suspicious labels (69 to 70 engines without detection each). The unsigned helper
`maschine-ArenaMode.Session.exe` has **3 malicious labels** (CrowdStrike
`win/malicious_confidence_60% (D)`, Malwarebytes `MachineLearning/Anomalous.100%`, VirIT
`Trojan.Win32.MSIL_Heur.A`) and 67 engines without detection. Microsoft's label from the 0.8.0
scan is not among them. A manual scan of the same file with Microsoft Defender on the development
machine (signatures of 22 December 2026) reported no threat; Defender on another machine or with
later signatures may decide differently. These findings are unresolved; they are not established
false positives. No antivirus protection needs to be disabled. The helper carries the separate
Arena session: **START ARENA · RESTART**, **RETURN TO SPT · RESTART** and the direct start run
through it and stop working if an antivirus product blocks or removes the file.

| File | SHA-256 / scan |
|---|---|
| `maschine-ArenaMode.Gate.dll` | [f16bb6d80326…](https://www.virustotal.com/gui/file/f16bb6d803268dfb1011c1b58393f08e5df602660dbf949c77a559ce202f2373) |
| `maschine-ArenaMode.BigBrainCompat.dll` | [34726260040c…](https://www.virustotal.com/gui/file/34726260040c3c9883203b7ff11b32f67d49c6965fb8443b1bb2a021887a7573) |
| `maschine-ArenaMode.Client.dll` | [14cf162b9127…](https://www.virustotal.com/gui/file/14cf162b9127520756d04043af2863c0ee7540fdb3be608f24407d82a63da17d) |
| `maschine-ArenaMode.Session.exe` | [02e362dca5fa…](https://www.virustotal.com/gui/file/02e362dca5fa3a50d208bb70081d4cfef35430985f40369750766e67ca60789b) |
| `maschine-Redeploy.Core.dll` | [238d202642b9…](https://www.virustotal.com/gui/file/238d202642b9c3ec1a9895a022b3f8f0e1c4123ccb9863f86cc74f3d1f7802e5) |
| `maschine-ArenaMode.Server.dll` | [bc037a3474f3…](https://www.virustotal.com/gui/file/bc037a3474f3d33a7cc4628bcd4d15fec549253d3a9e5dafcdde80c81411ded2) |
