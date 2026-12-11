# The four changes of `37771a20` in the game, without EngineFixes: native look on SPT-GPU-2 (2026-12-11)

The handoff entry of the merge `37771a20` (four fixes around EngineFixes 0.30) asked for a look at team lasers, laser
brightness and one bundle release in the game before the next release, because none of its changes had run there. This
is that look. EngineFixes was **not** installed: what follows shows that ArenaMode's own side works with the changes in,
not that the clashes with EngineFixes are gone.

Build and session: test build `0.7.0+e4937195` (`feature/assembly-load-burst`, that is `master` `9c83fa80` plus the
loading experiment of [the team assembly review, D](../../reviews/TDM-ASSEMBLY-SPEED-20261129.md)), installed for the
session and replaced by the previous `0.7.0+c248c77e` afterwards (backup
`D:\SPT41-Backups\assembly-burst\20261211-133851`). Arena session on SPT-GPU-2, Fort Team Deathmatch 10v10, two matches
in one process (the eleventh of the assembly series, c11), with `Diagnostics/TeamAssemblyBundleLoads` 16 and
`Performance/RaidBundleRelease` AfterEveryMatch set through the bridge with `persist=false`. Match 1 was left 8 s after
the gates opened, match 2 after three minutes.

| Change | Seen | Read from |
|---|---|---|
| Slide (`ArenaSlideController`, prefix order) | A slide starts from a sprint (8.6 m/s) on the crouch command: `IsSliding` reads true, `_slideStarted` moves from 223.076 to 284.689, the player ends crouched. | The bridge's inspector in the running match; not in an export. The bridge's `walk ... sprint` and `ToggleDuck` actions are in the host log. |
| Team lasers (`ArenaTeamLaserColors`, draw path) | Six lasers tracked, three owners of each side; every one tinted and raised, applied intensity factor 3.0, nothing retired, no warning. | The inspector in the running match; not in an export. Two stills (`laser-colonel-1.png`, `laser-colonel-2.png`) show no beam clearly in Fort's daylight. |
| Pool-token hook (`ArenaRaidBundleHolds`, prefix and postfix) | `174 of 174 holds released in 1.3 s ... (144 worn items, 30 replaced pool tokens; ... 0 failed; loads seen 144, tokens seen 144)` after match 1 and `740 of 740 holds released in 0.6 s ... (726 worn items, 14 replaced pool tokens; ... 0 failed; loads seen 726, tokens seen 726)` after match 2. The replaced tokens are within the 6 to 39 of the earlier runs. | Host log, 15:28:04 and 15:33:22 (host time). |
| Bot renderer release (`ArenaBotRendererReleasePatch`) | Patched in (`Enabled patch ArenaBotRendererReleasePatch`); no error or warning of its own in the 28 matches of the day. Its effect (the creator's list losing the bot's renderers) was not read. | Host log and the log exports of the series. |

The host log of the process has no warning and no error from ArenaMode; its six error lines are Unity's
`CollisionMeshData couldn't be created ... "AR_Grip_MDT"`.

Not covered: everything next to EngineFixes (the clashes the changes answer exist only there, and so do the two cosmetic
limits of the laser change that the handoff entry of the merge names); colour and brightness of the lasers by eye, which
stay the owner's; a slide from the keyboard (the remote control holds the sprint, so the slide was triggered as a walk
with sprint, then the crouch command and the stop in one step).

Evidence (ignored, main checkout): `artifacts/assembly-burst-20261211/native/c11-look/` with `match-1/`, `match-2/`,
`match-2-leave/` and `hostlog/LogOutput-SPT-GPU-2-2026-12-11_15-25-48.log` (host time, one hour ahead of the exports).
