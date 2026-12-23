# SPT 4.1.7: native contracts reviewed, version gates raised, the keepalive writer gated

Date: 2026-12-23. Branch `fix/spt-417-reviewed` from `master` `da2377c1` (0.8.0 plus the unreleased reward fixes).
Trigger: SPT 4.1.7 of 2026-12-18. The EFT client assembly is the one of 4.1.6; only the server changed.

## What was wrong

**Every release from 0.4.0 to 0.8.0 refuses all Arena raids on SPT 4.1.7.** Three places compared the server assembly
with exactly 4.1.6.0. Two of them only defer rewards. The third, `RewardReturnQuiescence.TryEnable`, installs the gates
that drain SPT's background profile writers, and since 0.4.0 (`4b813721`) the protected raid end depends on them. So
`/arenamode/raid-start` answers `armed: false`, "Arena profile protection unavailable", and a session switch is refused
with `native-gates-disabled`. The refusal is right (without the gates a restored profile cannot be proven); the comment
beside the first pin, "they do not make Arena unavailable", had been wrong since 0.4.0 and is corrected.

The same is true below 4.1.6: no release since 0.4.0 runs on 4.1.0 to 4.1.5, although the texts said "SPT 4.1.x".
README, the Forge text, DEPENDENCIES and the package note now name 4.1.6 and 4.1.7.

Shown on an isolated copy of the installed 4.1.7 server with a fresh profile: the released 0.8.0 DLL refuses, this
branch arms, starts and ends the raid.

## Review of 4.1.6 against 4.1.7

Source of both tags compared, the installed assemblies identified by MVID: SPT.Server
`261b2895-54f9-4ead-851a-829aca328c60`, Core `406d0cdd-5664-4fd8-a8da-60767512224c`, DI
`51f77008-9772-4f7e-9cda-e4c60f59fe41`, all 4.1.7.0. (The NuGet packages `SPTushonka.*` 4.1.7 carry the assembly version
4.1.5.0; the gates read the installed server, so this only matters for tests.)

| Contract | 4.1.7 |
|---|---|
| `SaveServer`, `HttpServer`, `SptHttpListener`, `SPTStartupHostedService`, `SaveCallbacks`, `BackupService`, `FileUtil`, `OnLoadOrder` | unchanged |
| Pre-load callbacks before `app.RunAsync`, in DI list order, priority 0 to 200000 | unchanged; `Program` verifies the shipped files earlier and applies config presets before the callbacks |
| New `IOnLoad` steps | `ConfigPresetAfterModsLoad` and `DisabledModdedContentService` run last, after the profiles are loaded; none before the reward step |
| Hosted services, `IOnUpdate` set | unchanged (nine callbacks gated) |
| Native idle `inraid: {}`, raid timestamp format, level and trader calculation at login | unchanged |
| `ProfileMigrationService` | no longer rejects a profile with content of a missing mod |
| `ProfileActivityService.AddKeepAlive` | **new writer on the live profile**, see below |
| `LocationLifecycleService` start/end | sets and clears an in-memory "in raid" flag, see below |

## The keepalive writer

Every client keepalive (140 s) now adds the connected seconds to `info.totalInGame` of the live profile, on the request
path and so outside the gated update callbacks. If one lands between the restore of an Arena profile and the comparison
with the saved file, the comparison fails, and it fails for good: each retry saves the same restored object and compares
it with the same detached witness. The raid end stays in `FinalizingEnd` until the server is restarted. Raising the
version alone would have shipped that.

The writer now takes the gate of the update callbacks (`ResolveKeepAliveWriter`, `KeepAlivePrefix`): a running one is
drained before the restore, a new one is skipped while the window is open. One skipped keepalive loses no time, SPT adds
the whole gap with the next one (up to 300 s); after two in a row, when a raid end keeps failing, SPT drops the gap. The
connected time of the match itself is not kept in any case, the restore brings back the value from when the raid was
armed. The method must exist from 4.1.7 on; 4.1.6 has none.

Measured on the isolated server with six threads sending keepalives without a pause and raids ended back to back:

| Build | Raid ends |
|---|---|
| this branch with the prefix removed | 16 completed, the 17th failed and so did all five retries (`ramStableDuringReadback=false; fieldSample=[ram:info]`) |
| this branch | 130 of 130 completed |

The rate is artificial; with one keepalive in 140 s the window of some 10 ms is hit rarely, but then the session is stuck.

## Smaller points

- **SPT's web profile editor writes live profiles (accepted).** New in 4.1.7: `ProfileEditorService.SaveEditsAsync` and
  `GrantPrestigeAsync`, `ItemGiveService`, and save, reload, clear messages and delete on the profile page. They run as
  page events, outside both gates. An edit made during an Arena match is undone at its end, like every other change. One
  that lands in the window of some 10 to 100 ms between restore and comparison would fail that raid end as the keepalive
  did, a reload there would bring back the state of the last save during the match. Each needs a click by the server's
  owner in that moment, so there is no gate for it. Found by the independent review of this branch.
- **Flea offers that expire during a match (known limitation).** 4.1.7 returns every expired player offer with the next
  flea update (`RagfairOfferService.ReturnExpiredPlayerOffers`), 4.1.6 only from 1400 expired offers on. The return
  removes the offer from the server's list and mails the items; the restore then brings the offer back into the profile
  and drops the mail. Until the server is restarted the offer is shown as the player's but is not on the flea; the start
  adds it again and the items come back normally. Nothing is lost for good, and an offer sold during a match has always
  behaved like this. Found by the second review.
- **In-raid flag.** The native end that Arena replaces would clear it. Left set, SPT's profile editor refuses to push
  edits to the running game. `ResetNonProfileLifecycle` clears it (reflection, a failure is a Debug line).
- **Content of missing mods.** 4.1.7 sets it aside in `disabledModdedContent` when the profiles are loaded, which
  replaces the two clean-up flags the session helper switches on in the private tree's core config. The helper keeps
  switching them on: 4.1.6 needs them, 4.1.7 ignores them. Snapshot, restore and save keep the block exactly
  (`ContentSetAsideForMissingModsSurvivesSnapshotRestoreAndSave`, and with sections built in memory against the 4.1.7
  package). A private tree built by the helper's real code from the 4.1.7 copy started, set an unknown item aside and
  completed a raid.
- **Config presets.** 4.1.7 applies the active presets of `user/config-presets` at the start. The private tree has no
  copy of them, so a session runs with the plain config files, as before.
- **Version notes and policy hash.** 4.1.6 and 4.1.7 both count as reviewed for SPT's client units. The reviewed
  version is part of the policy hash, so its pinned test values changed; old and new values were recomputed with an
  independent FNV-1a implementation.

## Checks

- `ArenaMode.Tests` against the referenced 4.1.0 packages, and its reward, session and whitelist tests against the 4.1.7
  packages. There one test fails by design: it expects SPT to reject a profile whose item template is missing, which
  4.1.7 no longer does.
- Isolated 4.1.7 server: enrollment at the second start, raids with and without content of a missing mod, a raid on the
  helper's private tree, the reported 999999 experience never reached the profile.

- The patched keepalive writer is tested against a stand-in; the test fails without the finalizer and with a gate that
  lets the call through.
- Two independent reviews. The first found the profile editor and an overstated claim about the connected time, the
  second read the changed files of the server core (all but some handlers of the missing-mod service) and found the
  flea offers and the missing test of the patch wiring. Neither found a further writer that a raid end can meet without
  a click by the owner.
- `Run-ArenaVerification.ps1 -ChangedSince master`: 74 of 74 steps passed, none cached (suite 5432 passed, 3 known
  skips).

Not checked: anything in the game. Open for the native cycle before a release: session switch, one match, payout and
return on 4.1.7.

## Next SPT version

A version that is not listed switches Arena off again, not only its rewards. Compare the files of the table above and
search the new source for writers on the live profile outside `IOnUpdate`, then extend `ReviewedNativeVersions` and
`ArenaSessionContract.SptReviewedVersions` (a test keeps the two equal).
