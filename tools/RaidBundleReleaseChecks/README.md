# Raid bundle release checks

Run `pwsh -NoProfile -File tools/RaidBundleReleaseChecks/Verify.ps1` from the repo (or the harness through
`tools/Run-ArenaVerification.ps1 -Harness RaidBundleReleaseChecks`). Nothing here builds into or touches the game.

The program compiles the production `ArenaRaidBundleHolds`, `RaidBundleHoldLedger` and `ArenaRaidBundleHoldReport` against the
stand-ins in `Stubs.cs`.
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

Covered: a worn item of a raid player is captured in the armed loading phase, in the active phase and across the change from
one to the other; an ordinary raid, an armed session for another map, an unarmed, unconfirmed, token-less or mismatching arm,
an active session of another game or world, a world that does not own its bundles (hideout, narrate), a world that is not the
game's singleton, a menu or preview body without a player, a body that is not its player's `PlayerBody`, a destroyed body, a
player of another world, a token fetched outside `CreateItemAsync`, another thread and the setting off or unset capture
nothing, and an ordinary raid is bit-identical (same token, same retain counts, nothing released, nothing logged); the
setting switched off mid-raid still releases what was kept; a replaced pool token is captured, the pool's own token, the
same token added again, an already released one and a key without a token are not; reference counts after the raid equal
those of a leak-free control run and never go below zero, no token is released twice; nothing is released while the world
lives or before the third tick after it is noticed gone, 32 per tick over all raids (two gone raids share one
budget), a cost budget of exactly 400 bundles per tick over all raids (a 399 and a 1 pass, the next token waits) (a token costs its bundle count; one token may pass the budget, so a token
that alone exceeds it is still released, and it ends the tick for the tokens after it), an unfinished token waits and is released when it finishes,
is left alone (never released) at exactly 60 s (59.5 s still waits), and an expired one is abandoned only in a tick that has budget
left; a token the graph cancelled and released itself counts as already released and is not released again, a Failed bundle's
(finished) token is released, a token whose finished state cannot be read counts as failed once, a load after the world was
noticed gone is not counted, a retain and a release of one bundle queued in the same graph update never unload it, a token somebody else released and a release that throws are counted and not
retried, a released callback that throws is no failed release (the token is settled once), a token seen twice is kept once; two raids of one map in a row and alive at once keep their own lists; a hook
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
ticking inside `UpdateRuntime`, the setting's default and its menu entry.

Not covered, native run only (`docs/reviews/RAID-BUNDLE-RELEASE-20261130.md`): the game itself (what `Dispose` of a world
releases, the real `Retain` and the real, asynchronous load and unload timing, the AssetBundle numbers), whether the JIT inlines a
patched target (the stand-ins are `NoInlining`), the frame cost of a release tick, a real `ObjectsFactory` load with overlapping
keys, and what the follow-up line reads in a real raid. The report's numbers are checked against the stand-in graph, not the
game's: whether the real unload timing leaves the parent holds as modelled is for that run too.

Equivalent mutants without a kill, on purpose: in `RaidBundleHoldLedger.Add` the `_isGone(world)` and `_isReleased(token)` guards
are shadowed in the harness by `world != null` (Unity's destroyed-is-null) and `replaced._released` in the hooks; either alone can
be removed without a change of behaviour here, and the ledger's own unit tests
(`ArenaMode.Tests/RaidBundleHoldLedgerTests.cs`) pin them. `Add` has no test of an entry's gone flag any more: `Find` never
returns a gone entry, because `Tick` clears the entry's world when it notices it gone (the mutant `gone-world-kept` pins that).
Likewise `!string.IsNullOrEmpty(ArenaSession.ArmedMap)` is implied by the map comparison next to it. No production mutant
exists for a retain and a release of one bundle queued in one update: that scenario pins the stand-in graph's order (counts
applied before loads and unloads are decided) against the ledger's queue-only release.

`Verify.ps1` runs the baseline and then the mutants through `Test-ArenaSourceFaults`; the program prints every failed check,
so each mutant must trip the check it names.
