# Raid bundle release checks

Run `pwsh -NoProfile -File tools/RaidBundleReleaseChecks/Verify.ps1` from the repo (or the harness through
`tools/Run-ArenaVerification.ps1 -Harness RaidBundleReleaseChecks`). Nothing here builds into or touches the game.

The program compiles the production `ArenaRaidBundleHolds`, `RaidBundleHoldLedger`, `RaidBundleReleasePolicy` and
`ArenaRaidBundleHoldReport` against the stand-ins in `Stubs.cs`. The memory the automatic release looks at is controllable:
`SystemMemory` (a stand-in with `Read(out freeRam, out freeCommit)`, controllable `FreeRam` and `FreeCommit`, a call counter and the clock of
every call; the real file is not compiled, it is read as text instead: the kernel32 `GlobalMemoryStatusEx` and advapi32 `RegGetValueW`
imports, free RAM and the commit through `RaidBundlePageFile.FreeCommit`, -1/-1 after a failed memory call that is not tried again,
the page-file lines read once), `UnityEngine.Texture.currentTextureMemory` and `UnityEngine.SystemInfo.graphicsMemorySize` (free video
memory is the card's memory minus the textures), plus the three settings (`RaidBundleRelease`, `RaidBundleReleaseFreeRamGB`,
`RaidBundleReleaseFreeVideoGB`). `At` tells the tick's two kinds of memory read apart: a sample of a raid moves the next-sample time, a
look between raids does not (`Samples`, `Looks`, `SampleTimes`, `LookTimes`). The scenarios that are about the hooks and the release itself run in `AfterEveryMatch` (the
prototype's behaviour: release on the settle tick); the scenarios of the automatic release choose their mode, set the game's flag and the menu singleton like the game does (`Raid` =
`GamePrepare`: flag set, menu gone; `EndRaid`: flag cleared, menu back) and use exact quarter-second frames (`At`, `RunTo`), so that
the delays are pinned to the frame. Stand-ins added for the quiet: `EFT.InGameStatus.InRaid`, `EFT.UI.MenuUI` with the global
`MonoBehaviourSingleton<T>.Instantiated`, `ArenaLog.DeveloperEnabled`, and counters (`Component.LookupCalls`, `Singleton<T>.Reads`).
The stand-ins copy the game's shapes from the decompile: a `DependencyGraph` that only queues (`Retain` fills
`_inputRetains` and `_tokensToAdd`, `Token.Release` fills `_inputReleases`) and does everything else in `Update()`
(`UpdateRefCounts`, `ProcessRefCountChanges` including the "Ref less than zero" throw, `ProcessPendingLoads` with the Loading
state and dependency-first order, `ProcessPendingUnloads`, a token's `vmethod_0` that finishes it or, when cancelled, releases
it itself); the test decides when a bundle finishes loading or unloading (`StubAssets.HoldLoad`, `FailKeys`, `DeferUnloads`); `PlayerBody.SlotView.CreateItemAsync` as an
async method that fetches `item.GetAllBundleTokens()` (a plain retain) and drops it; `ObjectsFactory.Pools.AddToken`, which
overwrites the token of a key; `GameWorld` with `_controlBundlesAndPools` and Unity's "destroyed equals null" comparison;
`Player` with its `PlayerBody` and `GameWorld`. For the report the graph has `Nodes`, `Dependencies` and `LoadState`; a node that leaves Unloaded takes one hold on each
dependency, and an unloading parent gives it back only when it has reached Unloaded and the graph's next update has run
(`StubAssets.DeferUnloads` and `CompleteUnloadsOnly` stand in for the asynchronous unload, so that a parent can sit Unloaded on
`_pendingUnloads`); `Singleton<IEasyAssets>` and `Singleton<ObjectsFactory>` carry `_pools`, `_loadedBundles`,
`PoolsDictionary` and an entry's `Source` and `BundleToken`. The three hooks are applied by a stand-in `ModulePatch` with real Harmony
(Lib.Harmony 2.3.3, so the project targets net8.0: that Harmony version fails on the net10.0 runtime), so the binding of
`__instance`, `__state`, `__result`, `__0`, `__1` and the finalizer are exercised for real. The tick is driven by hand with a
fake clock and every pumped tick is followed by the graph's own `Update` (`StubAssets.Frame`), where the game would run it;
every `Hygiene` call settles the graph and asserts that no update threw, no count is negative and no token was released twice.
The static state of the production class is reset between scenarios by reflection.

Covered, the redesigned decision (a raid takes more at its peak than it leaves behind: free minus what the last raids took against a
floor per value). Scenarios `measured need releases` (each of RAM, commit and video memory dips in each phase, loading, running, teardown
before the menu is back, menu before the look: a need above the assumed one releases where the assumed one keeps), `measured need of
nothing keeps` and `... of a risen memory keeps` (never negative), `larger of the last two needs` (value by value, the third raid pushes
the first out), `aborted start measures nothing`, `looks between raids` (before any Arena raid no memory read and no singleton read in any
mode; afterwards a look every 10 s with nothing kept, the next raid measured against the latest look), `sampling cadence` (every 2 s from
the first not-quiet tick of an armed or active raid through the teardown to the first look, not while armed but quiet, not in an ordinary
raid, never in AfterEveryMatch and Off), `mode switched during a raid`, `video memory` (minus the textures, clamped at zero, unknown when
the card reports none), `cascade` (three kept raids, each release raises the free RAM, the releases stop exactly at the floor; one byte
short continues), `empty raid does not delay the look` (a real release does, by 10 s), `unreadable readings are not measured`, `limits`
(every floor at its exact boundary, clamps, NaN, unset, the fixed commit floor, the order RAM, commit, video memory) and `page file rule`
(the real `RaidBundlePageFile`). The first Arena raid of the process is never measured; the assumed needs decide after it.

Covered, the automatic release (the real hooks, the real ledger and the real policy; real Harmony). The quiet: a look or a
release can happen only while no raid is prepared or running, Arena's or an ordinary one. Three things end the quiet: the
game's own flag `EFT.InGameStatus.InRaid` (set by `GamePrepare` long before the raid's world is the singleton or a body is
built; the scenario holds it for 400 s with the menu still around and memory tight), a world the ledger has not seen gone yet
(also when the game's singleton is something else) and a bundle-owning `GameWorld` singleton (an ordinary raid); a hideout or
menu world does not block. While it is not quiet the ledger is ticked paused (worlds are still seen gone and settle, nothing
begins, a release that has begun stops and goes on afterwards without a new request: harness scenarios `release pauses with
the flag` and `release in progress when the next world appears`; `ledger paused directly` calls the compiled ledger with a
paused request, because the caller never makes one), an untaken request is dropped (scenario `untaken request is dropped`: the
request of the first quiet tick waits for the settle tick, the next raid is prepared, the quiet returns and nothing happens
until the policy asks again at its next look) and the menu timer is reset. `WhenMemoryIsTight` (and `Off`) look at the memory
only while `MenuUI` exists (`MonoBehaviourSingleton<MenuUI>.Instantiated`, a stand-in singleton the test sets) and 5 s after it
appeared (scenario `menu gate`: no look however long the result screens last, a look 5 s after the menu appears, the timer
restarts after every raid and whenever the menu is gone); `AfterEveryMatch` needs no menu and asks as soon as a raid ended and
releases on the settle tick. The timeline of a raid's end in the scenarios: tick A sees the world gone (paused), tick B is the
first quiet one (the policy sees one more kept raid, the menu timer starts), tick C is the ledger's settle tick. With plenty of
memory the holds of several raids are all kept (nothing released, one "kept" Debug line per raid end naming the memory, no Info
line); the looks are 5 s after the menu timer started, then every 10 s (`EvaluationSeconds`), and 10 s after a finished release
(`RecheckSeconds`, also when writing the report line throws: scenario `tick guard`); the three constants and `MenuSettleSeconds`
are pinned to the frame. With free memory under the limit only the oldest raid is released at the look, one more after the
recheck delay while it is still under, none once it is back above (the same for the video memory share), the report names the
reason, the memory, the raids still kept and the seconds the holds were kept (and no longer the bundle count); with both signals
the free memory is the reason named; `Off` captures nothing, releases nothing and reads no memory, and holds kept before a
switch to `Off` stay kept until the mode is changed back (to `WhenMemoryIsTight`, which then releases when tight, and to
`AfterEveryMatch`); a switch from `WhenMemoryIsTight` to `AfterEveryMatch` with three kept raids releases them one after
another, oldest first, 10 s apart; unknown memory releases and warns exactly once, one readable value is enough to decide and
does not warn; the two limits come from the settings, are clamped to their ranges (below, above, NaN, unset), and equal values
keep (one byte under or over releases); an ordinary raid between Arena raids (not armed, not active, same process, kept Arena
holds, memory tight) captures nothing, releases nothing while it loads and runs, leaves its own tokens and counts alone, and the
oldest Arena raid is released in the menu afterwards; an ordinary raid alone is bit-identical in every mode. Outside an Arena
raid (not active, not armed) the capture hooks do not look up a body's owner (`Component.GetComponentInParent` calls are
counted) and do not read the world singleton (`Singleton<T>.Reads`), armed they do. A raid for which nothing was held is
reported ("nothing was held for this raid (loads seen N, tokens seen M)") on its settle tick without any request and not
before it, and warns once when loads were seen and no token. The follow-up measurement exists in developer mode only: outside
it no released-node set is kept and no follow-up line is written; in it the second line counts the holds the ledger still keeps
for other raids as explained (hand-computed for one kept raid that shares a bundle with the released one: no unlisted holder).
`_world` is dropped as soon as the world is destroyed (read by reflection; it is not observable otherwise).

Covered, the hooks and the release itself: a worn item of a raid player is captured in the armed loading phase, in the active phase and across the change from
one to the other; an ordinary raid, an armed session for another map, an unarmed, unconfirmed, token-less or mismatching arm,
an active session of another game or world, a world that does not own its bundles (hideout, narrate), a world that is not the
game's singleton, a menu or preview body without a player, a body that is not its player's `PlayerBody`, a destroyed body, a
player of another world, a token fetched outside `CreateItemAsync`, another thread and the mode `Off` or unset capture
nothing, and an ordinary raid is bit-identical (same token, same retain counts, nothing released, nothing logged); the
mode switched to `Off` mid-raid keeps what was kept (and releases it once the mode is changed back); a replaced pool token is captured, the pool's own token, the
same token added again, an already released one and a key without a token are not; reference counts after the raid equal
those of a leak-free control run and never go below zero, no token is released twice; nothing is released while the world
lives or before the third tick after it is noticed gone, 32 per tick (one raid is touched per request, the next one
waits for the recheck delay), a cost budget of exactly 400 bundles per tick (a 399 and a 1 pass, the next token waits) (a token costs its bundle count; one token may pass the budget, so a token
that alone exceeds it is still released, and it ends the tick for the tokens after it), an unfinished token waits and is released when it finishes,
is left alone (never released) at exactly 60 s (59.5 s still waits), and an expired one is abandoned only in a tick that has budget
left; a token the graph cancelled and released itself counts as already released and is not released again, a Failed bundle's
(finished) token is released, a token whose finished state cannot be read counts as failed once, a load after the world was
noticed gone is not counted, a retain and a release of one bundle queued in the same graph update never unload it, a token somebody else released and a release that throws are counted and not
retried, a released callback that throws is no failed release (the token is settled once), a token seen twice is kept once; two raids of one map in a row and alive at once keep their own lists (nothing is released while the other lives); a hook
failure (token hook, leaving the scope, pool hook, `Enable`) never reaches the game's code, is reported once, stops capturing
and still lets earlier holds be released; a failing step of `Tick` never escapes, is warned once and the next ticks go on
releasing; an overlapping `CreateItemAsync` on another thread inside a main-thread scope leaves that scope alone
(`EnterLoad` and `LeaveLoad` each); a latched world captures only while the session is active or armed (a start the server
turned down goes on as an ordinary raid and captures nothing more, what was kept is still released at its end); the scope is cleared after a load, nested loads and an exception inside the
synchronous part; one summary line per raid, one follow-up line ten seconds later (two raids released before it share one follow-up,
ten seconds after the second summary, over the bundles of both), exactly one warning when loads were seen
and the token hook stayed silent, no warning otherwise; the Info level is never used (the developer line only in developer
mode); `ArenaRaidBundleHoldReport.Describe`, the real file, against a graph with parents, dependencies, pool entries (with and
without a pool, released, without a token, null) in two pool categories and listed tokens: the held and loaded counts of the
released bundles, loaded (and unloading, not unloaded) parents counted as one hold per dependency, pool tokens, pool entries
without a pool and the bundle holds of their tokens, list tokens, released tokens ignored in both places, a token listed under several keys, in several pools and in the list counted once, a
parent that is Unloaded but still on the unload list explaining the holds on its dependencies, unlisted holds (positive extras
only) in total and among the released bundles, bundles with fewer holds than listed counted on their own and not taken off the
sum, names only when asked and capped at 40 with the most held first, a missing
`IEasyAssets` or `ObjectsFactory` singleton gives only the first line, and nothing is retained, released or changed; the Harmony targets, `Plugin.cs` (comments stripped before matching) enabling inside `InitializeRuntime` and
ticking inside `UpdateRuntime`, the release mode's default, the two limits' defaults and ranges and the three menu entries.

Not covered, native run only (`docs/reviews/RAID-BUNDLE-RELEASE-20261130.md`): the game itself (what `Dispose` of a world
releases, the real `Retain` and the real, asynchronous load and unload timing, the AssetBundle numbers), whether the JIT inlines a
patched target (the stand-ins are `NoInlining`), the frame cost of a release tick, a real `ObjectsFactory` load with overlapping
keys, and what the follow-up line reads in a real raid. The report's numbers are checked against the stand-in graph, not the
game's: whether the real unload timing leaves the parent holds as modelled is for that run too.

Equivalent mutants without a kill, on purpose: the old evaluation's `_betweenKnown` guard (an unknown `_between` measures as unmeasured
anyway), `RaidBundleMemory.Lowest(_lowest, free)` with the look's own reading (the samples every 2 s in the five seconds before the look
already carry it), and the latched-world and loading-test redundancies below; the mutants of the previous release design (video share,
smaller of RAM and commit, `latched-world-ignores-the-armed-phase`) are gone. Since the production fix `_keptSeen = Math.Min(_keptSeen, Ledger.KeptRaids)` after a summary, a release that empties the ledger followed by a raid start before the next quiet tick no longer hides that raid's end; the scenarios `raid right after a release, measured` (the raid starts in the tick after the summary, dips the RAM, and is measured: its need releases it), `short raid right after a release` (its look comes 5 s after the menu, not after the 10 s recheck window, and its kept line comes) and the second raid of `after every match` (released on its own settle tick) pin it; the mutant `kept-seen-not-lowered-after-a-summary` trips all of them. Scenario `no look before the first Arena raid` pins the `_arenaRaidSeen` guard of the evaluation: with the menu up for 120 s and an arm pending while it is quiet (armed, the game's flag not set) no memory is read and no look or sample is recorded, and the first Arena raid is then not measured (the assumed need decides; mutant `first-look-before-any-arena-raid-ended`). The default video floor is 2 GB (mutant `default-video-floor-1-5`, pinned by 5.9 GB free releasing and 6 GB keeping with the floor unset or NaN). No mutant became equivalent through these changes, so none was removed; the 270 mutants all match once. the release budget is reset once per call, and with one raid touched per call that is
also once per raid (the old mutant that reset it per raid is gone); `IsReleasing` is also kept true by the sticky request until
the raid's summary, so the guard in the evaluation that asks for it is shadowed; in `RaidBundleHoldLedger.Add` the `_isGone(world)` and `_isReleased(token)` guards
are shadowed in the harness by `world != null` (Unity's destroyed-is-null) and `replaced._released` in the hooks; either alone can
be removed without a change of behaviour here, and the ledger's own unit tests
(`ArenaMode.Tests/RaidBundleHoldLedgerTests.cs`) pin them. `Add` has no test of an entry's gone flag any more: `Find` never
returns a gone entry, because `Tick` clears the entry's world when it notices it gone (the mutant `gone-world-kept` pins that).
Likewise `!string.IsNullOrEmpty(ArenaSession.ArmedMap)` is implied by the map comparison next to it. Since the capture paths
return early on `Idle` (not active and not armed), `ArenaSession.ArmedForNextRaid &&` in the loading test and the latched
world's recheck (`return ArenaSession.IsActive || ArenaSession.ArmedForNextRaid;`) can no longer be reached with a false value;
the mutants that removed them are gone (the checks stay: they pass through `Idle`). The ledger's `paused` is only ever true
together with a cleared request in the real caller, so the two ledger-level mutants (`ledger-ignores-paused-for-a-start`, `...-for-a-begun-release`) are
killed by the scenario that calls the compiled ledger directly (and by the xunit tests). No production mutant
exists for a retain and a release of one bundle queued in one update: that scenario pins the stand-in graph's order (counts
applied before loads and unloads are decided) against the ledger's queue-only release.

`Verify.ps1` runs the baseline and then the mutants through `Test-ArenaSourceFaults`; the program prints every failed check,
so each mutant must trip the check it names.
