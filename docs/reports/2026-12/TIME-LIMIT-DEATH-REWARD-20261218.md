# Deaths in the frame of the time limit and rewards, 18 December 2026

The open point of [TDM-TIME-LIMIT-REWARD-20261217.md](TDM-TIME-LIMIT-REWARD-20261217.md) ("A death
stamped exactly at the limit"): one death recorded at the time limit makes the server refuse the
whole final report, and the match pays nothing. This is the record of the analysis, the change, its
review and what stays open. State: checked offline and reviewed; not run in the game.

## The defect

The server (`RewardResultValidator`) accepts no death at or past the limit under the scoring rules
(`TeamScore`, `FreeForAllScore`, `LocalTarget`, `SoloElimination`) and none past it under
`TeamElimination`. Otherwise it refuses the final report with `event-after-time-limit`. Affected are
Team Deathmatch and Deathmatch with a time limit and Tactical without the capture point. Every other
mode pays by kills only, with limit 0.

The client's reward capture (`ArenaRewardCapture`) records a death on four paths. Only the first
looked at the limit. Under `TeamElimination` "refused" and "left out" in the column Before apply past
the limit only; a death exactly at it was recorded and accepted.

| Path | Before | Now, from the limit on |
|---|---|---|
| A kill while the round runs (`Kill`) | left out, then caught by the fallback | scoring rules: left out; `TeamElimination`: recorded at the limit |
| The fallback for a body whose death the journal does not know (`PendingDeaths`, written by `Observe`) | recorded with the clock's time, refused | the same as a kill |
| The own death after the mode's result (`Kill` when the round is no longer active) | recorded with the clock's time, refused | left out |
| A give-up (`LocalForfeit`) | recorded with the clock's time | the run is void (`NoContest`) |

**The fallback was the wide one.** The earlier report describes it as the path for deaths without a
kill report. It also caught the kills that `Kill` had just left out. `Player.OnDead` reports the kill
in its first statement; after it, the capture's own patch on `OnDead` queues the body if the journal
can register it and does not know its death. A kill left out at the limit was therefore queued in the
same call, and the next observation recorded it at the limit. So any death between the moment the
clock reached the limit and the mode's tick of that frame could cost the rewards, not only an
unreported one. Read in the code; not reproduced in the game.

**The give-up cannot get there.** The earlier report calls this path open. `TryBeginLocalGiveUp` asks
`CheckMatchLimits` first, which ends the match on its clock in that frame and refuses the give-up;
reservation, death and completion then run in one call. The guard is for the case that this ever
changes.

How often a death falls into that window is not measured. It is at most about one frame per match or
round. Whether native deaths arrive before the mode's tick of a frame depends on Unity's update order
and was not checked.

## Why each path is decided this way

The client must never report more than the mode decided.

- **Scoring rules: left out.** From the limit on, the mode settles the match or round by its clock
  before it counts anything else, so it did not count the death. Moving the death just below the
  limit would report something the mode refused; in solo Tactical the last opponent's death would
  become an elimination win where the mode called a loss (pinned by a test).
- **`TeamElimination`: recorded at the limit**, the last time the server accepts. The mode compares
  the survivors when its timer expires, after the deaths of that frame. Leaving such a death out
  would report a dead body as a survivor, and a draw could be paid as a win. Before the change this
  did not happen, because the fallback recorded the death past the limit and the run was refused.
- **After the result: left out.** The mode had already counted.
- **A give-up: void, never left out.** The mode scores it for the opponents. Without it, 1:0 would be
  paid as a win where the mode had a draw.

## The change

- `ArenaMode.Client/Session/RewardCaptureBuffer.cs`: `TimeDeath(rule, limit, at, live)`, the one
  rule, without game types: keep the time, record at the limit, or drop.
- `ArenaMode.Client/Session/ArenaRewardCapture.cs`: the four paths ask it, with the rule and limit
  frozen at the start of the run. A queued death now carries whether its round was still running,
  read before the native death; a later notice of the same death cannot take that back.

Nothing on the server, on the wire or in the profile changed. The server's reward code and the wire
types are those of 0.8.0, so a 0.8.0 server accepts the new client. Outside an Arena run with
rewards on, the capture does nothing, as before.

## Checks

- `ArenaMode.Tests/RewardRuntimeTests.TimeLimit.cs` (18 tests): what the client's journal sends,
  through the real coordinator and settlement, per rule and path: accepted, and paid as the mode
  decided. With every death keeping its own time (the old fallback and the old own-death path) 16 of
  the 18 fail. With late team deaths left out 2 fail, with a team death after the result counted 1,
  with a late give-up left out 1.
- `tools/RewardClientChecks`: 76 assertions, 27 source faults rejected at their named assertion (22
  of them new). The capture needs the game's types and does not compile here, so its call sites are
  pinned as text: whole statement blocks, without comments. The anchors that stood in `Verify.ps1`
  moved into the program, so faults can now test them. These checks prove that the call sites are
  unchanged, not how the game drives them.
- The client compiles (built without deploying).
- `tools/Run-ArenaVerification.ps1 -ChangedSince master` on the committed mod and test code: 67 steps
  and the suite, 68 of 68 passed (5,417 tests, the 3 known skips). After that run only documents and
  the text checks of `tools/RewardClientChecks` changed; the two steps that read them
  (RewardClientChecks, VerificationRunnerChecks) ran again and passed.

## Review

Two independent readers. One looked for a way to be paid more than the mode decided, or for a
normally finished run that goes unpaid, and found none. The other checked tests and comments. Applied:

- the later notice of the own death could overwrite that its round was still running;
- under `TeamElimination` a death after the result was still kept at exactly the limit;
- a wrong comment about which notice comes first;
- the text checks matched fragments, so a commented-out guard passed them; they now compare whole
  blocks, with faults for exactly these edits.

A third reader went over the result. No defect; a table cell and a wording in this record were
corrected, and the text checks pin more of the capture.

Following up the order of the notices showed that the fallback also caught reported kills (above).

## Open

- **Not run in the game.** The window is one frame and cannot be hit on purpose with the test
  tooling.
- **PvP Team Arena followers.** `Register` classes a follower in a kill as an opponent, against the
  fixed roster, and the run becomes void. This existed before and has its own task. Until it is
  fixed, it also voids a run through a follower's kill or death in the expiry frame, which the kill
  path used to leave out (the fallback then had the run refused). Fixed on the same day:
  [PFT-FOLLOWER-REWARD-SIDE-20261218.md](PFT-FOLLOWER-REWARD-SIDE-20261218.md).
- **Solo Tactical, the last frame before the limit.** The mode looks for an elimination only in its
  tick and checks the timer first. If the last opponent dies after the last tick before the limit,
  the mode calls the round lost, while the server sees an elimination below the limit and pays a win.
  This is the one case found in which more is paid than the mode decided. It existed before, needs the death
  within one frame, and is not changed here.
- **An own death after a kill-limit finish**, before the next observation, is recorded below the
  limit and refused as `events-after-round-result`. The modes block damage after the result, so it
  needs two deaths in one frame. It existed before and is not changed here.
