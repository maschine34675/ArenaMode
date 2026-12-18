# Team Deathmatch time limit and rewards, 17 December 2026

[Issue 5](https://github.com/maschine34675/ArenaMode/issues/5) (opened 2026-12-17 against 0.8.0):
a Team Deathmatch that ends on its time limit can pay nothing. The report is correct. This is the
record of the check, the change, its review and what stays open. State: checked offline,
reviewed, and run once in the game on 18 December: one match on a start that the old
arithmetic reads one millisecond short was paid.

Two words used below. The *reader* is the part of a mode that hands its clock and result to the
reward capture (`ReadRewardState`, in `ArenaRewardModeState.cs`). A *floor* is a lower bound a
reader sets on the played time the capture reports (`MinimumElapsedMilliseconds`).

## The defect

1. `TeamDeathmatchMatchPolicy` stored the finish as the stamp `StartedAt + TimeLimitSeconds` in
   float32 and reported the played time as `FinishedAt - StartedAt`. Once the sum needs a larger
   exponent than the start, it rounds; the difference back then reads a rounding step below the
   limit (299.99997 s for 300 s) or above it (300.00006 s). The step is larger for a larger sum
   (7199.99951 s for a 7,200 s limit on a start at 1000.61371 s).
2. `ArenaRewardCapture.Milliseconds` truncates: 299,999 ms for the reading below, 300,000 ms for
   the reading above.
3. The server's deadline rule is exact, `ObservedDurationMilliseconds >= TimeLimitMilliseconds`
   (`RewardResultValidator`). A closed `TeamScore` round below it without a kill-target result has
   no result: `unfinished-round`, the final report is refused, and the match pays nothing, kills
   included. The rewards menu then says "No reward for the last match." and the client log holds
   "Arena rewards: the final result was not accepted (unfinished-round)".

The reporter measured eight time-limit endings in the game with a logging plugin of their own.
Recomputed here in float32, all eight come out as logged there. Two were short: the live clock
started at 491.508942 s with a 300 s limit gives 791.5089111 and 299.9999695 s, 299,999 ms, and
1537.88831 s with 600 s gives 599,999 ms. Two read above the limit (1023.11273 s and 892.467 s with
300 s: 300.00006 s, still 300,000 ms, paid). Four were exact.

Share of time-limit endings the old arithmetic lost, over **every** float32 start time of the live
clock in the window, weighted by time (`Time.time` counts from the start of the game):

| Live clock started | 300 s | 600 s (default) | 1200 s |
|---|---|---|---|
| minute 1 to 17 | 14.9 % | 14.4 % | 2.2 % |
| minute 17 to 34 | 7.3 % | 14.6 % | 25.0 % |
| minute 34 to 68 | 3.6 % | 7.3 % | 14.6 % |
| minute 68 to 136 | 1.7 % | 3.6 % | 7.3 % |

Default limit, start in minute 1 to 30: 13.0 %. The defaults are affected (time limit 600 s, kill
limit 50); a match that reaches its kill limit before the deadline was never affected.

## Other modes

Read in the code, not run:

- **Deathmatch**: not affected. `DeathmatchRules` keeps a double clock and clamps the remaining
  time to exactly 0 at a timeout, so the reader reports exactly the limit.
- **Tactical**: not affected. Its reader has had the floor since the rewards were connected, set on
  both timer-expiry branches. It was pinned by nothing until now;
  `tools/RewardClientChecks/Verify.ps1` now anchors the line.
- **Domination, Gun Game, Zombies, Team Deathmatch and Deathmatch without limits, Tactical with the
  capture point**: they pay by kills only (rule `KillsOnly`); the server has no deadline rule for
  them.

## The change

`ArenaMode.Client/Modes/TeamDeathmatchMatchPolicy.cs`:

- The played time is kept as a duration. A finish on the clock stores exactly `TimeLimitSeconds`
  (whole seconds up to 7200 are exact in float32); a kill-limit finish stores the played time of
  its frame. `FinishedAt` is gone: nothing but `Elapsed` read it.
- `TimedOut` records that the clock had reached the limit at the finish. It is also true when a
  kill limit was reached in that same update (`Reason` then names the kill limit).
- The live clock is capped at the limit. `ArenaMatch.ReportKill` hands a kill to the reward capture
  before the mode checks its limits, so in the frame the limit passed the capture could record a
  duration above the limit (300,016 ms); the finish at the limit then moved the reward clock
  backwards, which `RewardCaptureBuffer.Advance` answers by voiding the run. This second way to
  lose a match existed before and was independent of the rounding. With the cap the reading is the
  limit, the capture drops that kill as before (`at >= limit`), the mode refuses it as before, and
  the finish does not move the clock.
- The limit is decided on the same float32 value the live clock reports (one expression,
  `Played`): for one and the same time, an update leaves the match live exactly when the clock
  reads below the limit. A reader later in that frame sees the capped clock at the limit while the
  match is still live; that is the kill callback of the item above.
- `RewardMinimumElapsedMilliseconds`: the full limit once the match finished on its clock, else 0.

`ArenaMode.Client/Modes/ArenaRewardModeState.cs`: the Team Deathmatch reader passes that value as
its floor, like Tactical's. It repeats what `Elapsed` now says and exists so that the paid result
does not depend on a clock conversion. The Domination reader is unchanged.

Nothing on the server and nothing on the wire changed. A 0.8.0 client keeps the defect.

Every reader of the clock gets the corrected value: the HUD's remaining time (it could show
`00:01 left` on a finished match), the result panel and the score panel (`09:59` for a 10 minute
match), the announcer's remaining seconds and the score monitors.

This differs from the plan in one point: the plan had a highest-value memory in the reader, as
Domination has. The cap in the policy has the same effect on the reward clock and can be tested
without the game.

## Checks

- `tools/TdmMatchChecks`: 367 assertions; all 35 source faults rejected at their named assertion,
  eight of them new: `StampArithmeticBack` (the defect itself), `FinishAtFrameTime`,
  `LiveClockUncapped`, `RewardFloorLost`, `RewardFloorIgnoresTimeout`, `TimeoutNotRecorded`,
  `RewardFloorOnKillLimit`, `BothLimitsLoseTimeout`.
- `ArenaMode.Tests/TeamDeathmatchMatchPolicyTests.cs` (36 tests): the reporter's eight starts and
  two more (default limit, longest limit), a fixed walk over 28,000 start/limit pairs of which the
  old arithmetic lost about 2,250, the clock around the deadline frame by frame, both limits in one
  update, no time limit, nothing asserted before a finish. With only the finish line put back to
  the stamp arithmetic, 15 of the 39 selected tests fail (these 36 and the three server rows
  below); with the change all 39 pass.
- `ArenaMode.Tests/RewardResultTests.cs`, `TdmTimeLimitNeedsTheFullObservedDuration`: the
  server's rule at 9,999, 10,000 and 10,016 ms of a 10,000 ms limit (rejected `unfinished-round`,
  paid, paid). The server did not change; this documents why the client must report the limit.
- `tools/RewardClientChecks/Verify.ps1`: source anchors for the three call sites that no harness
  compiles: the capture's `Advance(Math.Max(..., state.MinimumElapsedMilliseconds))`, the Team
  Deathmatch reader's line (inside the non-Domination reader) and Tactical's line.
- `tools/TeamDeathmatchRuntimeChecks/Verify-Regression.ps1`: the anchor of the existing fault
  `late-time-limit` follows the reworded comparison (`played >= TimeLimitSeconds`).
- `tools/Run-ArenaVerification.ps1 -ChangedSince master`: the 81 steps the change selects (of
  187 registered) and the suite, 82 of 82 passed, on commit `7f0f2354` (the suite: 5,399 tests
  with the 3 known skips) as on the text before the review edits (5,393 tests). The commit after
  `7f0f2354` (`d382feaf`) changes comments and documents only and passed the same run, 82 of 82.

## Review

Four independent readers (the policy's arithmetic, the reward paths scenario by scenario,
integrity and scope, tests and documents), each cross-checked by a second reader. No defect in the
code, nothing that pays more than the policy's own result justifies, and one narrow case that was
paid before and is refused now (under Open, first item). Applied: the one shared clock expression
(`Played`; it stood twice), the two reporter starts that were missing from the test data, the fault
`RewardFloorIgnoresTimeout`, and corrected wording in comments, in this record, in the changelog
and in the index line. Not applied: guards for the paths under Open. A second pass over the final
texts and the last edits (two readers, cross-checked) found no wrong number and no code defect,
only wording, which is corrected.

## Run in the game

Run once, on 18 December 2026 on SPT-GPU-2: the client of this branch (`0.8.0+af4bad04`, built
without deploying, against Core 1.0.28) in place of the installed 0.8.0 client; server and Core
as installed (`0.8.0+5c32be5b`, Core `1.0.28+50c3df04`). `af4bad04` is the head of the branch;
from `7f0f2354`, the commit of the checks above, the client's code differs in comments only. One
game process, two Team Deathmatch matches on Factory, 4v4, no kill limit, time limit 5 minutes.
The local player was invulnerable and was placed, aimed and fired through the test tooling; one
kill in each match.

Rewards are paid when the server starts, not at the end of a match. Two words for that path: the
*delegation* is the signed record of a run (what the server authorised at the start and what the
client reported at the end), stored once the client's final report is accepted; the *decision* is
what the server makes of it at its next start, a verdict and the amounts.

| | Match 1 | Match 2 |
|---|---|---|
| Profile rewards | off, as found | on |
| `StartedAt` read in the game | 57.6021957 s | 495.425079 s |
| The old arithmetic for that start, recomputed | 300,000 ms, accepted | 299,999 ms, refused |
| Finish | "Time limit reached", `TimedOut` | "Time limit reached", `TimedOut` |
| Clock after the finish | 300.0 s, result panel `05:00` | 300.0 s, result panel `05:00` |
| Reward capture, observed duration | not running | 300,000 ms |
| Result | defeat, 7 : 10 | victory, 14 : 8 |

Match 2 is the case of the issue. Its start lies in the same window as the 491.508942 s the
reporter of the issue measured, and the old arithmetic, recomputed in float32 from the
`StartedAt` read in the game, gives the finish stamp 795.42505 and 299.99997 s. That a 0.8.0
client is refused on such a start was not repeated here; it is the reporter's measurement. With
this build the server accepted the client's final report: `/arenamode/rewards/capture` answered,
the capture marked the report delivered, and no Warning followed. The delegation names
300,000 ms observed of a 300,000 ms limit and the local player's kill at 16,924 ms; its kills
across the two teams count 14 and 8, the score of the result panel. At the next server start the
decision read `validated-result`, 1 eligible kill, 1 round win, 11,000 RUB and 1,100 XP. The
server log says "Arena reward: 11000 RUB delivered by mail; 1100 XP credited." and the rewards
menu "Last payout: 11,000 ₽ by mail; 1,100 XP already credited." The mod logged no Warning and no
Error in the client process, and the server log of the day holds no line that names Arena at
Warning level or above.

Match 1 shows less. Profile rewards were off on the test profile, so the capture did not run. It
shows the finish alone (reason, `TimedOut`, the clock at 300.0 s, `05:00`), and on a start the
old arithmetic reads exact as well: with a 300 s limit no start below 212 s reads short, because
start plus limit stays below 512 s.

Not shown by this run: a 0.8.0 client on such a start; a finish by kill limit, a kill in the
deadline frame, a death at the limit; a limit other than 5 minutes; Domination. It is one process
with one start of the kind the old arithmetic reads short.

The game's clock ran behind the process's own run time: the first match went live at 57.6 s of
that clock about 85 s into the process, the second at 495.4 s about 540 s in. The minutes in the
share table are minutes of the game's clock, not of a wall clock.

Afterwards the 0.8.0 client is back, byte-identical on the build machine and on the host.
`com.maschine.ArenaMode.cfg` is byte-identical to its copy from before the run: starting the
matches had changed `Match/GameMode` and `Team Deathmatch/KillLimit`, and both were set back.
Profile rewards are off again as found (the revision counter of the consent went from 19 to 21).
Game and server are stopped. Kept by the run: the payout in the test profile and the reward
records of the run. One more file differs from before:
`user/mods/ArenaMode/config/client-settings.json`, the server's mirror of the client settings,
which is rewritten with a time stamp whenever a client reports its settings. It has its old
size, and its entries for the two settings read the restored values; the other entries were not
compared one by one.

Evidence under `artifacts/issue5-tdm-time-limit-20261217/native/` (not tracked): the readings
with the recomputation, the two result screenshots, the delegation and the decision (copies with
the signature, token and key values hidden), and the installation hashes before and after.

## Open

- **A death stamped exactly at the limit** still makes the server refuse the run
  (`event-after-time-limit`): under the scoring rules it accepts no death at or after the limit.
  The capture's normal kill path cannot produce one (it drops a kill at `at >= limit`). Three other
  paths stamp a death with the current reward clock and have no such guard:
  1. the fallback for a death without a kill report (`PendingDeaths`, written in `Observe` after
     the clock advanced): a body that dies after the last observation of the live match;
  2. `LocalForfeit`: a give-up that completes in the frame the limit passed, before the mode's
     tick;
  3. the local-victim branch of `Kill` once the mode is no longer active: the local player's death
     arriving between a finish decided inside a kill callback and the next observation.

  Each needs its event within one frame of the finish. None of them was paid before either: on a
  start that read exact or above, paths 1 and 3 were refused the same way, on a start that read
  short as `unfinished-round`; path 2 read the uncapped clock above the limit and was refused or
  voided. The one exception: kill target and time limit reached in the same update, on a start
  that used to read short, with such a death in that frame. That was paid through the kill target
  (duration and death both at 299,999 ms) and is refused now, as the same situation was on every
  other start. Deathmatch and Solo Tactical have the same edge. How often such a death occurs is
  not measured; the reporter's six endings that were not short all paid. Not changed here: making
  these paths follow the kill path changes what the capture reports in every mode and needs its
  own decision and review.
  Changed afterwards (2026-12-18, [TIME-LIMIT-DEATH-REWARD-20261218.md](TIME-LIMIT-DEATH-REWARD-20261218.md)).
  Two statements above are corrected there: the fallback also caught the kills that the normal
  path had left out, and a give-up cannot reach the limit.
- **The Domination result time** has the same display artefact (`DominationMatchPolicy` casts the
  double deadline to float and subtracts the float start). Domination pays by kills only and its
  reader never lets the reported time go down, so no reward depends on it. Not changed here.
  Changed afterwards on the branch `fix/domination-time-limit-elapsed` (2026-12-18; the handoff
  has the details): the Domination played time is a duration as well.
- Matches refused before this change are not paid afterwards: the server keeps no accepted result
  for them.
- **The game's runtime.** The offline tests run on .NET with strict float32. That the game
  computes the old arithmetic the same way is shown by the reporter's in-game values. For the new
  code the one run in the game measured two finishes (clock 300.0 s; in the second the capture
  at 300,000 ms), one of them on a start the old arithmetic reads short. Beyond those it is
  reasoned: decision and reading come from one expression, and the stored limit is exact in
  float32. What the run does not show is listed in its section.
