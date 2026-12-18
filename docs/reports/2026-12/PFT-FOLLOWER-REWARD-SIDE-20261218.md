# Tactical with a PitFireTeam squad paid nothing once a follower fought, 18 December 2026

In Tactical with a PitFireTeam squad, the first kill or death of a follower made the whole reward run
void (`NoContest`), the own kills included. Found in the code while the
[deaths at the time limit](TIME-LIMIT-DEATH-REWARD-20261218.md) were worked on, then confirmed with
the recorded runs. This is the record of the defect, its evidence, the change and what stays open.
State: checked offline and reviewed; not run in the game.

## The defect

- When a round goes live, Tactical hands the reward capture its whole roster
  (`TacticalMode.ReadRewardState`): the local player and the followers as `Friendly`, the five others
  as `Opponent`.
- Every kill then registers its victim and its living killer again (`ArenaRewardCapture.Kill`),
  because in other modes a body can die in the frame it appeared. For that second registration
  `Register` worked the side out itself. It knew the local player, Team Deathmatch and Zombies; for
  everything else it answered `Opponent`, also for a follower.
- `RewardCaptureBuffer.Register` voids a run in which a known body changes its side. That check is
  right; the second answer was wrong.

The server pays nothing for a void run. The player saw "Last Arena match: no rewards (no contest or
incomplete combat evidence)." in the rewards menu. It has been so since the rewards were connected
(`74c2c3b6`, 2026-10-24), with the capture point on and off.

Not affected: solo Tactical (its roster has no second friend) and Zombies with a squad (the mode
answers for its followers, `IsRewardFriendly`).

## Evidence from recorded runs

The signed claims of the test profiles (`SPT_Runtime/user/arena-rewards`, read only) hold eight
Tactical runs with a squad. All of them had the capture point on (`KillsOnly`).

| Run | Start (UTC) | Map | Kill or death of a follower | Recorded state |
|---|---|---|---|---|
| `aa64d1f8` | 2026-11-08 17:34 | Factory | yes | NoContest |
| `5c36d87f` | 2026-11-08 17:42 | Factory | yes | NoContest |
| `c2e791e9` | 2026-11-13 08:49 | Iceberg | yes | NoContest |
| `e8787c07` | 2026-11-13 08:53 | Equator | yes | NoContest |
| `982db9ae` | 2026-11-14 11:28 | Equator | yes | NoContest |
| `f377b772` | 2026-11-19 00:03 | Factory | none, nobody died | Completed |
| `8d5ba37f` | 2026-11-20 13:59 | Customs | yes | NoContest |
| `f1a52803` | 2026-11-20 14:05 | Bay 5 | yes | NoContest |

- Their journals were played through the production `RewardCaptureBuffer`. With the old answer every
  run ends as it was recorded, and each of the seven voids at its first kill that involves a follower.
  With the side from the roster all eight end `Completed`.
- With the new rule the unchanged server code (`RewardRuntimeCoordinator`, `RewardResultValidator`)
  accepts all eight.
- The local player made no kill in any of them, so these runs lost no kill reward.
- The first two are the open question in
  [GPU-ISSUE2-POSTHUMOUS-KILLS-20261109.md](../2026-11/GPU-ISSUE2-POSTHUMOUS-KILLS-20261109.md)
  (runs 7 and 8 of that profile). The posthumous kills of issue 2 are not the cause: every killer in
  these journals belongs to its round, and five of the runs were played after that fix.

No report in `docs/` shows a paid Tactical run with a squad.

## The change

- `RewardCaptureBuffer.FixedRosterSide(body)`: the side the round has registered for the body,
  `Opponent` for a body the roster does not name, as before.
- `ArenaRewardCapture.Register` asks it for Tactical. One line; the other modes keep their order and
  their answers, and solo Tactical gets the answers it got before.

The check in the buffer stays. A roster that itself moves a body to the other side still voids the
run, because every observation registers the roster with its own sides.

The alternative was a rule in `TacticalMode` like Zombies' `IsRewardFriendly`. It would have had the
same effect, but as a second source beside the roster, and it cannot be compiled outside the game.

Nothing on the server, on the wire or in the profile changed. `ArenaMode.Server` and
`ArenaMode.Shared` are those of 0.8.0, so a 0.8.0 server accepts the new client. Outside an Arena run
with rewards on, the capture does nothing, as before. Runs already played are not paid afterwards.

## Checks

- `ArenaMode.Tests/RewardRuntimeTests.FollowerSide.cs` (6 tests): the journal of the production
  buffer through the real coordinator and settlement. Own kills stay paid through kills and deaths of
  followers, a follower can finish the round for the squad, a wiped squad loses it, a follower's kill
  in the frame of the time limit counts, and shooting a follower pays nothing. The stand-in for the
  capture in `RewardRuntimeTests.TimeLimit.cs` now registers the bodies of a Tactical kill a second
  time, as the capture does. With the old answer put back five of the six and two of the
  time-limit tests with an ally fail; the solo tests pass either way.
- `tools/RewardClientChecks`: 83 assertions, 32 source faults rejected at their named assertion (7 and
  5 of them new; `follower-is-an-opponent-in-a-kill` is the defect itself). The capture does not
  compile outside the game, so that its `Register` asks the rule is pinned as text, the whole member;
  the xunit tests cannot see that line. The Tactical reader's four roster lines are anchors in
  `Verify.ps1`.
- The client compiles (built without deploying).
- `tools/Run-ArenaVerification.ps1 -ChangedSince master` on the final code: 69 passed, 0 failed, the
  full suite among them (5,420 passed, the 3 known skips). The installed client and server files are
  unchanged.

## Review

Two independent readers.

- **Behaviour:** no defect caused by the change, and no sequence in which the new answer is wrong
  where the old one would have voided. Two risks were named that are not new. That Zombies could void
  a squad's run in the same way was checked and does not hold: the squad is bound again only in the
  phases `Rebinding` and `Staging`, and the capture records only while the squad is `Live`. The other
  one is the first point under Open.
- **Tests:** applied were an anchor for the local player's roster line, the second registration of a
  victim without a credited killer, two checks that were bundled in one, the removal of a check that
  repeated an older one, and comments that claimed more than the tests show.

## Open

- **Not run in the game.** What is missing: a Tactical match with a squad in which a follower and the
  player both kill, left normally, and the payout at the next normal server start; once with the
  capture point on and once off. No recorded run has the point off (`TeamElimination`).
- **A second death right after the deciding one** (`TeamElimination`, so only with the capture point
  off). If the last opponent dies after the mode's tick of a frame and somebody else dies before the
  next tick, the server refuses the whole report (`events-after-round-result`). Read in the code, at
  most one frame per round, never seen. It existed before, but every such run was void anyway. Same
  kind as the last point of [TIME-LIMIT-DEATH-REWARD-20261218.md](TIME-LIMIT-DEATH-REWARD-20261218.md).
