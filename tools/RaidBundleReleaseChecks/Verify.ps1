$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot '../Invoke-ArenaSourceChecks.ps1')
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$holds=Join-Path $repo 'ArenaMode.Client/Performance/ArenaRaidBundleHolds.cs'
$ledger=Join-Path $repo 'ArenaMode.Client/Performance/RaidBundleHoldLedger.cs'
$report=Join-Path $repo 'ArenaMode.Client/Performance/ArenaRaidBundleHoldReport.cs'
$policy=Join-Path $repo 'ArenaMode.Client/Performance/RaidBundleReleasePolicy.cs'
$memory=Join-Path $repo 'ArenaMode.Client/Performance/SystemMemory.cs'
$plugin=Join-Path $repo 'ArenaMode.Client/Plugin.cs'
$settings=Join-Path $repo 'ArenaMode.Client/Config/Settings.cs'
$menu=Join-Path $repo 'ArenaMode.Client/Config/ArenaConfigMenuLayout.cs'
function Fault($name,$path,$property,$find,$replace,$failure) { @{Name=$name;Path=$path;Property=$property;Find=$find;Replace=$replace;Failure=$failure} }
function HoldsFault($name,$find,$replace,$failure) { Fault $name $holds 'HoldsSource' $find $replace $failure }
function LedgerFault($name,$find,$replace,$failure) { Fault $name $ledger 'LedgerSource' $find $replace $failure }
function ReportFault($name,$find,$replace,$failure) { Fault $name $report 'ReportSource' $find $replace $failure }
function PolicyFault($name,$find,$replace,$failure) { Fault $name $policy 'PolicySource' $find $replace $failure }
function MemoryFault($name,$find,$replace,$failure) { Fault $name $memory 'MemoryText' $find $replace $failure }
$faults=@(
    # Which worlds count: the Arena raid's, armed and loading this map or the exact active raid, owning bundles and pools.
    # Every Find occurs exactly once (-RequireSingleSite).
    (HoldsFault 'no-armed-check' 'if (!loading && !ArenaSession.IsExactActiveRaid(game, world)) return false;' 'if (false) return false;' 'an active session with another world than the started one captures nothing'),
    # Not a mutant: 'ArenaSession.ArmedForNextRaid &&' in the loading test and the latched world's answer (true, no recheck) are redundant behind Idle
    # (not active and not armed never gets that far), so removing either changes nothing that can be observed.
    (HoldsFault 'pending-arm-ignored' '&& ArenaServerClient.HasPendingArm' '' 'an arm the server has not confirmed captures nothing'),
    (HoldsFault 'arm-token-ignored' '&& !string.IsNullOrEmpty(ArenaServerClient.PendingArmToken)' '' 'an arm without a token captures nothing'),
    (HoldsFault 'map-not-compared' '&& string.Equals(ArenaSession.ArmedMap, world.LocationId, StringComparison.OrdinalIgnoreCase);' ';' 'an armed session for another map captures nothing'),
    (HoldsFault 'map-compared-case-sensitive' 'StringComparison.OrdinalIgnoreCase' 'StringComparison.Ordinal' 'the armed map is compared ignoring case'),
    (HoldsFault 'active-session-is-also-loading' 'bool loading = !ArenaSession.IsActive && ' 'bool loading = ' 'an active session that is not this raid''s is not the armed phase'),
    (HoldsFault 'exactness-reduced-to-active' '!ArenaSession.IsExactActiveRaid(game, world)' '!ArenaSession.IsActive' 'an active session with another world than the started one captures nothing'),
    (HoldsFault 'world-singleton-identity-removed' '|| !ReferenceEquals(Singleton<GameWorld>.Instance, world)' '' 'a world that is not the game''s world singleton is not captured (another world)'),
    (HoldsFault 'bundle-control-not-required' '|| !_controlsBundles(world)) return false;' ') return false;' 'a world that does not own bundles and pools (hideout, narrate) is not captured'),
    # Which bodies count.
    (HoldsFault 'destroyed-body-counts' 'if (body == null) return null;' 'if (false) return null;' 'a destroyed body counts as no player''s body'),
    (HoldsFault 'no-player-body-match' 'ReferenceEquals(player.PlayerBody, body)' 'true' 'a body whose player''s PlayerBody is another body is not captured'),
    (HoldsFault 'body-without-player-uses-singleton' '? player.GameWorld : null;' '? player.GameWorld : Singleton<GameWorld>.Instance;' 'a menu or preview body without a player is not captured'),
    (HoldsFault 'owner-world-is-the-singleton' '? player.GameWorld :' '? Singleton<GameWorld>.Instance :' 'a body of a player that belongs to another world is not captured'),
    # The scope of CreateItemAsync.
    (Fault 'no-scope-check' $holds 'HoldsSource' @('if (view == null || token == null || Idle) return;','var world = OwnerWorld(view);') @('if (token == null || Idle) return;','var world = view == null ? Singleton<GameWorld>.Instance : OwnerWorld(view);') 'a token fetched outside CreateItemAsync (WeaponPreview) is not captured'),
    (HoldsFault 'scope-lost-after-nested-load' 'return outer;' 'return null;' 'a load nested in another one keeps the outer one''s scope'),
    (HoldsFault 'finalizer-missing' '[PatchFinalizer]' '' 'the scope is cleared after a load'),
    (Fault 'scope-restored-outside-the-finally' $holds 'HoldsSource' @'
                Ledger.CountLoad(world, _scopeSawToken);
        }
        catch (Exception ex) { Fail(ex); }
        finally
        {
            _scope = outer;
            _scopeSawToken = false;
        }
'@ @'
                Ledger.CountLoad(world, _scopeSawToken);
            _scope = outer;
        }
        catch (Exception ex) { Fail(ex); }
'@ 'the scope is cleared even when leaving it fails'),
    # The pool path.
    (HoldsFault 'pool-captures-the-new-token' '=> ArenaRaidBundleHolds.AfterPoolToken(__instance, __0, __state);' '=> ArenaRaidBundleHolds.AfterPoolToken(__instance, __0, __1);' 'a replaced pool token is captured'),
    (HoldsFault 'pool-null-token-not-guarded' 'return replaced == null || replaced._released ? null : replaced;' 'return replaced._released ? null : replaced;' 'a pool token without a world singleton is not captured and is no failure'),
    (Fault 'pool-hook-attribute-missing' $holds 'HoldsSource' @'
        [PatchPrefix]
        internal static void Prefix(ObjectsFactory.Pools
'@ @'
        internal static void Prefix(ObjectsFactory.Pools
'@ 'a replaced pool token is captured'),
    (HoldsFault 'pool-kept-token-captured' 'if (pools.PoolsDictionary.TryGetValue(key, out var data) && ReferenceEquals(data?.BundleToken, replaced)) return;' '' 'the same token added again is not captured'),
    (Fault 'pool-postfix-attribute-missing' $holds 'HoldsSource' @'
        [PatchPostfix]
        internal static void Postfix(ObjectsFactory.Pools
'@ @'
        internal static void Postfix(ObjectsFactory.Pools
'@ 'a replaced pool token is captured'),
    # Settings, thread, failure latch.
    (HoldsFault 'tick-never-releases' 'if (!Ledger.IsEmpty)' 'if (false)' 'a captured hold is released after the raid''s world is destroyed'),
    (HoldsFault 'no-thread-check' 'private static bool OffThread => Thread.CurrentThread.ManagedThreadId != _mainThread;' 'private static bool OffThread => false;' 'a load on another thread is not captured'),
    (HoldsFault 'enter-load-ignores-the-thread' 'if (OffThread) return null;' '' 'an overlapping load on another thread leaves the main thread''s scope alone'),
    (HoldsFault 'leave-load-ignores-the-thread' 'if (OffThread) return;' '' 'an overlapping load on another thread leaves the main thread''s scope alone'),
    (Fault 'tick-failure-escapes' $holds 'HoldsSource' @'
FollowUp();
        }
        catch (Exception ex) { Fail(ex); }
'@ @'
FollowUp();
        }
        catch (Exception ex) when (false) { Fail(ex); }
'@ 'a failing step of the tick never escapes into the game''s code'),
    (Fault 'tick-failure-not-reported' $holds 'HoldsSource' @'
FollowUp();
        }
        catch (Exception ex) { Fail(ex); }
'@ @'
FollowUp();
        }
        catch (Exception) { }
'@ 'a failing step of the tick is reported once'),
    (HoldsFault 'failure-reaches-the-game' 'Plugin.ModLogger.LogWarning($"Arena raid bundle release stopped capturing: {ex.Message}");' 'Plugin.ModLogger.LogWarning($"Arena raid bundle release stopped capturing: {ex.Message}"); throw ex;' 'a failing hook never escapes into the game''s code'),
    (Fault 'failure-not-latched' $holds 'HoldsSource' @'
        _failed = true;
        Plugin.ModLogger.LogWarning($"Arena raid bundle release stopped capturing
'@ @'
        Plugin.ModLogger.LogWarning($"Arena raid bundle release stopped capturing
'@ 'after a hook failure nothing more is captured and nothing more is reported'),
    (Fault 'enable-failure-not-latched' $holds 'HoldsSource' @'
            _failed = true;
            Plugin.ModLogger.LogWarning($"Arena raid bundle release unavailable
'@ @'
            Plugin.ModLogger.LogWarning($"Arena raid bundle release unavailable
'@ 'after a failed Enable nothing is captured'),
    (HoldsFault 'enable-failure-escapes' 'bundles stay loaded as in the game itself: {ex.Message}");' 'bundles stay loaded as in the game itself: {ex.Message}"); throw;' 'Enable never throws'),
    # Hooks and wiring.
    (HoldsFault 'token-hook-wrong-target' 'nameof(ItemExtensions.GetAllBundleTokens)' '"GetAllBundleTokens2"' 'the token patch targets ItemExtensions.GetAllBundleTokens(Item)'),
    (Fault 'token-hook-attribute-missing' $holds 'HoldsSource' @'
        [PatchPostfix]
        internal static void Postfix(BundleToken __result)
'@ @'
        internal static void Postfix(BundleToken __result)
'@ 'a worn item of a raid player in the armed loading phase is captured'),
    (Fault 'scope-hook-prefix-binding-broken' $holds 'HoldsSource' @('out PlayerBody.SlotView __state)','=> __state = ArenaRaidBundleHolds.EnterLoad(__instance);') @('out PlayerBody.SlotView state)','=> state = ArenaRaidBundleHolds.EnterLoad(__instance);') 'Enable applies the three hooks without a warning'),
    (HoldsFault 'tracking-skipped' 'Ledger.Track(world);' '' 'a worn item of a raid player in the armed loading phase is captured'),
    (HoldsFault 'world-cache-keyed-by-map' 'if (ReferenceEquals(_world, world)) return true;' 'if (!ReferenceEquals(_world, null) && _world.LocationId == world.LocationId) return true;' 'two worlds of one map alive at once each keep their own holds'),
    (HoldsFault 'cost-ignored' 'token => token.Nodes.Count);' 'token => 1);' 'the holds released per tick are bounded by their bundle count (one token may pass the bound)'),
    (HoldsFault 'world-not-forgotten' 'if (!ReferenceEquals(_world, null) && (UnityEngine.Object)_world == null) _world = null;' '' 'the destroyed raid world is dropped by the latch at once, while its holds are still kept'),
    # The report and the measurement.
    (HoldsFault 'summary-logged-at-info' @'
Plugin.ModLogger.LogDebug(
                $"Arena raid bundle release: {summary.Released}
'@ @'
Plugin.ModLogger.LogInfo(
                $"Arena raid bundle release: {summary.Released}
'@ 'the Info log level is never used'),
    (HoldsFault 'nothing-held-logged-at-info' @'
Plugin.ModLogger.LogDebug(
                $"Arena raid bundle holds: nothing was held
'@ @'
Plugin.ModLogger.LogInfo(
                $"Arena raid bundle holds: nothing was held
'@ 'the Info log level is never used'),
    (HoldsFault 'silence-never-warned' 'if (summary.LoadsSeen > 0 && summary.TokensSeen == 0)' 'if (false)' 'loads without tokens give exactly one warning'),
    (HoldsFault 'silence-warned-without-loads' 'if (summary.LoadsSeen > 0 && summary.TokensSeen == 0)' 'if (summary.TokensSeen == 0)' 'a raid without slot-view loads gives no silence warning'),
    (HoldsFault 'loads-not-counted' 'Ledger.CountLoad(world, _scopeSawToken);' '_ = _scopeSawToken;' 'loads without tokens give exactly one warning'),
    (HoldsFault 'token-seen-not-noted' '_scopeSawToken = true;' '' 'a raid whose hooks fired logs no warning'),
    (HoldsFault 'follow-up-immediately' 'private const float FollowUpSeconds = 10f;' 'private const float FollowUpSeconds = 0f;' 'ten seconds later one line says how many released bundles are still held'),
    (HoldsFault 'released-bundles-not-noted' 'foreach (var node in token.Nodes) _releasedNodes.Add(node);' '_ = token;' 'ten seconds later one line says how many released bundles are still held'),
    # The ledger.
    (LedgerFault 'release-while-the-world-lives' 'if (!_isGone(entry.World)) continue;' 'if (false) continue;' 'nothing is released while the raid''s world lives'),
    (LedgerFault 'no-settle-wait' 'bool settled = entry.GoneTicks >= SettleTicks || ++entry.GoneTicks >= SettleTicks;' 'bool settled = ++entry.GoneTicks >= 0;' 'nothing is released before the third tick after the world is noticed gone'),
    (LedgerFault 'settle-one-tick' 'internal const int SettleTicks = 3;' 'internal const int SettleTicks = 1;' 'nothing is released before the third tick after the world is noticed gone'),
    (LedgerFault 'no-budget' '_releasesLeft > 0 && ' '' 'at most 32 holds are released per tick'),
    (LedgerFault 'budget-raised' 'internal const int ReleasesPerTick = 32;' 'internal const int ReleasesPerTick = 1000;' 'at most 32 holds are released per tick'),
    (LedgerFault 'cost-budget-not-checked' '&& _costLeft > 0)' ')' 'a token past the cost budget ends the tick for the tokens after it'),
    (LedgerFault 'cost-budget-raised' 'internal const int CostPerTick = 400;' 'internal const int CostPerTick = 1000000;' 'the holds released per tick are bounded by their bundle count (one token may pass the bound)'),
    (LedgerFault 'cost-not-subtracted' '_costLeft -= _cost?.Invoke(token) ?? 1;' '_costLeft -= 0;' 'the holds released per tick are bounded by their bundle count (one token may pass the bound)'),
    (LedgerFault 'no-first-token-allowance' 'if (_releasesLeft > 0 && _costLeft > 0)' 'if (_releasesLeft > 0 && _costLeft > 0 && (_cost?.Invoke(token) ?? 1) <= _costLeft)' 'a token whose bundle count alone exceeds the cost budget is still released'),
    (LedgerFault 'released-callback-failure-counted' 'if (!wasReleased) entry.Summary.Failed++;' 'entry.Summary.Failed++;' 'a released callback that throws is no failed release'),
    (LedgerFault 'release-unfinished' 'else if (_isFinished(token))' 'else if (true)' 'an unfinished token is never released while it loads'),
    (LedgerFault 'limit-zero' 'internal const float UnfinishedLimitSeconds = 60f;' 'internal const float UnfinishedLimitSeconds = 0f;' 'an unfinished token is still waited for before the limit'),
    (LedgerFault 'limit-never' 'internal const float UnfinishedLimitSeconds = 60f;' 'internal const float UnfinishedLimitSeconds = 1e9f;' 'the limit is reported as abandoned'),
    (LedgerFault 'released-elsewhere-not-checked' 'if (_isReleased(token))' 'if (false)' 'a token somebody else released is not released again'),
    (Fault 'retry-after-a-throw' $ledger 'LedgerSource' @('settled = true;
                        _releasesLeft--;','entry.Summary.Released++;','if (!wasReleased) entry.Summary.Failed++;
                    settled = true;') @('_releasesLeft--;','entry.Summary.Released++;
                        settled = true;','if (!wasReleased) entry.Summary.Failed++;') 'defensive: a release that throws is counted once as failed and never retried'),
    (LedgerFault 'duplicate-token-kept-twice' '|| !entry.Known.Add(token)' '' 'a token seen twice is kept once'),
    (LedgerFault 'worlds-keyed-by-equality' 'if (ReferenceEquals(entry.World, world)) return entry;' 'if (Equals(entry.World, world)) return entry;' 'two worlds of one map alive at once each keep their own holds'),
    (LedgerFault 'released-callback-not-called' 'released?.Invoke(token);' '' 'ten seconds later one line says how many released bundles are still held'),
    (LedgerFault 'token-seen-always-counted' 'if (tokenSeen) entry.Summary.TokensSeen++;' 'entry.Summary.TokensSeen++;' 'a raid for which nothing was held is reported as that, with the loads and tokens seen'),
    (LedgerFault 'summary-never-returned' 'summary = entry.Summary; // no younger raid is touched in this call' 'summary = null;' 'one summary names what the raid''s holds came to'),
    # Constants, pinned exactly.
    (LedgerFault 'settle-two-ticks' 'internal const int SettleTicks = 3;' 'internal const int SettleTicks = 2;' 'nothing is released before the third tick after the world is noticed gone'),
    (LedgerFault 'settle-four-ticks' 'internal const int SettleTicks = 3;' 'internal const int SettleTicks = 4;' 'the holds are released in the third tick after the world is noticed gone'),
    (LedgerFault 'budget-lowered' 'internal const int ReleasesPerTick = 32;' 'internal const int ReleasesPerTick = 31;' 'at most 32 holds are released per tick'),
    (LedgerFault 'budget-33' 'internal const int ReleasesPerTick = 32;' 'internal const int ReleasesPerTick = 33;' 'at most 32 holds are released per tick'),
    (LedgerFault 'cost-budget-399' 'internal const int CostPerTick = 400;' 'internal const int CostPerTick = 399;' 'the cost budget is exactly 400 bundles per tick: 399 and 1 pass it and the next token waits'),
    (LedgerFault 'cost-budget-401' 'internal const int CostPerTick = 400;' 'internal const int CostPerTick = 401;' 'the cost budget is exactly 400 bundles per tick: 399 and 1 pass it and the next token waits'),
    (LedgerFault 'limit-30' 'internal const float UnfinishedLimitSeconds = 60f;' 'internal const float UnfinishedLimitSeconds = 30f;' 'an unfinished token is still waited for before the limit'),
    (LedgerFault 'limit-61' 'internal const float UnfinishedLimitSeconds = 60f;' 'internal const float UnfinishedLimitSeconds = 61f;' 'the limit is reported as abandoned'),
    # Outcomes the graph itself causes.
    (LedgerFault 'already-released-counted-as-released' 'entry.Summary.AlreadyReleased++;' 'entry.Summary.Released++;' 'a token cancelled and released by the graph itself is counted as already released'),
    (LedgerFault 'finished-state-failure-retried' @'
if (!wasReleased) entry.Summary.Failed++;
                    settled = true;
'@ @'
if (!wasReleased) entry.Summary.Failed++;
'@ 'a token whose finished state cannot be read counts as failed once and settles'),
    (LedgerFault 'expired-token-ignores-the-budget' 'if (_releasesLeft > 0 && _costLeft > 0)' 'if ((_releasesLeft > 0 && _costLeft > 0) || expired)' 'an expired unfinished token is not abandoned in a tick whose budget is already spent'),
    (LedgerFault 'gone-world-kept' 'entry.World = null; // the managed shell of a destroyed world is not worth keeping' '' 'a load after the world was noticed gone is not counted'),
    (HoldsFault 'finished-means-loaded' 'token => token.Finished,' 'token => token.Finished && token.Nodes.TrueForAll(n => n.Data.LoadState.Value == ELoadState.Loaded),' 'the token of a bundle that failed to load is finished and released'),
    (HoldsFault 'follow-up-not-rescheduled' '_followUpAt = _releasedNodes == null ? -1f : Time.realtimeSinceStartup + FollowUpSeconds;' 'if (_followUpAt < 0f) _followUpAt = _releasedNodes == null ? -1f : Time.realtimeSinceStartup + FollowUpSeconds;' 'the follow-up of two raids is not due ten seconds after the first one''s summary'),
    # The report (ArenaRaidBundleHoldReport.Describe, compiled for real against the stand-in graph).
    (ReportFault 'report-counts-unloaded-parents' 'if (node.Data.LoadState.Value == ELoadState.Unloaded) continue;' '' 'the report counts only bundles that are not unloaded as loaded'),
    (ReportFault 'report-ignores-unloading-parents' 'node.Data.LoadState.Value == ELoadState.Unloaded) continue;' 'node.Data.LoadState.Value != ELoadState.Loaded) continue;' 'an unloading parent still counts as a holder of its dependencies'),
    (ReportFault 'report-counts-released-pool-tokens' @'
if (token == null || token._released || !seen.Add(token)) continue;
            poolTokens++;
'@ @'
if (token == null || !seen.Add(token)) continue;
            poolTokens++;
'@ 'the report counts the pool tokens that are not released, in every category'),
    (ReportFault 'report-counts-released-list-tokens' @'
if (token == null || token._released || !seen.Add(token)) continue;
            listTokens++;
'@ @'
if (token == null || !seen.Add(token)) continue;
            listTokens++;
'@ 'the report counts the list tokens that are not released'),
    (ReportFault 'report-ignores-pool-entries-without-a-pool' 'if (data.Source == null)' 'if (false)' 'the report counts pool entries without a pool and the bundle holds of their tokens'),
    (ReportFault 'report-counts-one-hold-per-pool-entry-without-a-pool' 'poolNodesWithoutPool += token.Nodes.Count;' 'poolNodesWithoutPool += 1;' 'the report counts pool entries without a pool and the bundle holds of their tokens'),
    (ReportFault 'report-unlisted-all-counted-as-released' 'released.Contains(entry.Node)' 'true' 'the report leaves the holds of loaded parents, pool tokens and list tokens out of the unlisted holders'),
    (ReportFault 'report-held-counts-the-unheld' 'released.Count(node => node.RefCount > 0)' 'released.Count(node => node.RefCount >= 0)' 'the report counts the released bundles that are still held and those that are loaded'),
    (ReportFault 'report-names-not-capped' 'private const int NamesShown = 40;' 'private const int NamesShown = 4000;' 'at most 40 holders are named'),
    (ReportFault 'report-names-always' 'if (names)' 'if (true)' 'the holders are named only when asked'),
    (ReportFault 'report-names-in-ascending-order' '.OrderByDescending(entry => entry.Extra)' '.OrderBy(entry => entry.Extra)' 'the holders held most come first'),
    (ReportFault 'report-needs-both-singletons-weakened' 'Instantiated || !Singleton<ObjectsFactory>' 'Instantiated && !Singleton<ObjectsFactory>' 'without the asset graph the report is its first line'),
    (ReportFault 'report-pending-unloads-ignored' 'foreach (var node in graph._pendingUnloads)' 'foreach (var node in Enumerable.Empty<Node<IEasyBundle>>())' 'an unloaded parent on the unload list still explains the hold on its dependencies'),
    (ReportFault 'report-pending-unloads-not-filtered' 'if (node.Data.LoadState.Value != ELoadState.Unloaded) continue;' '' 'an unloading parent still counts as a holder of its dependencies'),
    (ReportFault 'report-pool-token-counted-per-key' @'
|| !seen.Add(token)) continue;
            poolTokens++;
'@ @'
) continue;
            poolTokens++;
'@ 'a token listed under several keys, in several pools and in the list is one hold'),
    (ReportFault 'report-list-token-counted-again' @'
|| !seen.Add(token)) continue;
            listTokens++;
'@ @'
) continue;
            listTokens++;
'@ 'a token listed under several keys, in several pools and in the list is one hold'),
    (ReportFault 'kept-holds-not-counted-as-explained' @'
keptTokens++;
            foreach (var node in token.Nodes) Count(explained, node);
'@ @'
keptTokens++;
'@ 'the holds kept for other raids explain the released bundles they share, nobody else is listed'),
    (ReportFault 'kept-holds-released-ones-counted' 'if (token == null || token._released || !seen.Add(token)) return;' 'if (token == null || !seen.Add(token)) return;' 'the holds kept for other raids explain their bundles: released ones, null ones and doubles are not counted'),
    (ReportFault 'kept-holds-counted-again' '|| !seen.Add(token)) return;' ') return;' 'the holds kept for other raids explain their bundles: released ones, null ones and doubles are not counted'),
    (ReportFault 'kept-holds-never-visited' 'visitKept?.Invoke(token =>' 'visitKept?.Invoke(_ => { }); _ = new Action<DependencyGraph<IEasyBundle>.Token>(token =>' 'the holds kept for other raids explain the released bundles they share, nobody else is listed'),
    (ReportFault 'report-fewer-subtracted-from-sum' 'int missing = unexplained.RemoveAll(entry => entry.Extra < 0);' 'int missing = unexplained.Count(entry => entry.Extra < 0);' 'bundles with fewer holds than listed are counted on their own and are not taken off the unlisted holds'),
    (ReportFault 'report-fewer-not-counted' 'int missing = unexplained.RemoveAll(entry => entry.Extra < 0);' 'unexplained.RemoveAll(entry => entry.Extra < 0); int missing = 0;' 'bundles with fewer holds than listed are counted on their own and are not taken off the unlisted holds'),
    # Wiring that cannot be linked.
    (Fault 'plugin-does-not-enable' $plugin 'PluginText' 'Performance.ArenaRaidBundleHolds.Enable();' '' 'the plugin enables the raid bundle release once'),
    (Fault 'plugin-does-not-tick' $plugin 'PluginText' 'Performance.ArenaRaidBundleHolds.Tick();' '' 'the plugin ticks the raid bundle release once per frame'),
    (Fault 'plugin-tick-commented-out' $plugin 'PluginText' 'Performance.ArenaRaidBundleHolds.Tick();' '// Performance.ArenaRaidBundleHolds.Tick();' 'the plugin ticks the raid bundle release once per frame'),
    (Fault 'plugin-enable-commented-out' $plugin 'PluginText' 'Performance.ArenaRaidBundleHolds.Enable();' '/* Performance.ArenaRaidBundleHolds.Enable(); */' 'the plugin enables the raid bundle release once'),
    (Fault 'plugin-tick-outside-update-runtime' $plugin 'PluginText' @('Performance.ArenaRaidBundleHolds.Tick();','if (_runtimeStarted) UpdateRuntime();') @('','if (_runtimeStarted) { UpdateRuntime(); Performance.ArenaRaidBundleHolds.Tick(); }') 'the plugin ticks the raid bundle release inside UpdateRuntime'),
    (Fault 'plugin-enable-outside-the-load-method' $plugin 'PluginText' @('Performance.ArenaRaidBundleHolds.Enable();','private void StartRuntime() => ArenaBigBrainLibrary.Initialize(ModLogger, Info.Location);') @('','private void StartRuntime() { ArenaBigBrainLibrary.Initialize(ModLogger, Info.Location); Performance.ArenaRaidBundleHolds.Enable(); }') 'the plugin enables the raid bundle release inside InitializeRuntime'),
    # The automatic release (RaidBundleReleasePolicy, the evaluation in ArenaRaidBundleHolds, the one-raid-at-a-time ledger).
    (HoldsFault 'release-without-asking' 'Ledger.Tick(now, _reason != RaidBundleReleaseReason.Keep, !quiet, NoteReleased)' 'Ledger.Tick(now, true, !quiet, NoteReleased)' 'plenty of memory keeps the holds of a finished raid'),
    (HoldsFault 'request-not-sticky' 'if (Ledger.IsReleasing || summary != null) _reason = RaidBundleReleaseReason.Keep;' '_reason = RaidBundleReleaseReason.Keep;' 'AfterEveryMatch releases on the settle tick, without the main menu, as the prototype did'),
    (HoldsFault 'request-never-cleared' 'if (Ledger.IsReleasing || summary != null) _reason = RaidBundleReleaseReason.Keep;' 'if (false) _reason = RaidBundleReleaseReason.Keep;' 'free memory is low: the next raid is not released before the recheck delay of 10 s'),
    # The quiet: no raid prepared or running; the game's flag, the ledger's live worlds, the bundle-owning world singleton.
    (HoldsFault 'flag-ignored-in-quiet' 'if (InGameStatus.InRaid) return false;' '' 'from GamePrepare on (the game''s flag set) nothing is looked at or released, before the next raid''s world exists'),
    (HoldsFault 'ledger-live-world-ignored' 'if (Ledger.HasLiveWorld) return false;' '' 'nothing is looked at or released while the ledger knows a living raid world'),
    (HoldsFault 'singleton-world-ignored' 'return world == null || !_controlsBundles(world);' 'return true;' 'nothing is looked at or released while an ordinary raid world exists'),
    (HoldsFault 'hideout-world-blocks' 'return world == null || !_controlsBundles(world);' 'return world == null;' 'a hideout or menu world does not block the look'),
    (HoldsFault 'paused-not-passed-to-the-ledger' 'Ledger.Tick(now, _reason != RaidBundleReleaseReason.Keep, !quiet, NoteReleased)' 'Ledger.Tick(now, _reason != RaidBundleReleaseReason.Keep, false, NoteReleased)' 'a release in progress pauses while the game''s flag is set'),
    (HoldsFault 'untaken-request-kept-across-the-quiets-end' '_reason = RaidBundleReleaseReason.Keep; // a request the ledger had not taken ends with the quiet' '' 'an untaken request is dropped when the quiet ends: nothing is released when the quiet returns'),
    (HoldsFault 'menu-timer-not-reset' @'
ends with the quiet
                _menuSince = -1f;
'@ @'
ends with the quiet
'@ 'the menu timer restarts after a raid: no look before the menu has been back for 5 s'),
    (HoldsFault 'menu-gone-not-noticed' 'if (!MonoBehaviourSingleton<MenuUI>.Instantiated) _menuSince = -1f;' 'if (!MonoBehaviourSingleton<MenuUI>.Instantiated) { }' 'the menu timer starts anew when the menu comes back'),
    (HoldsFault 'menu-not-required-in-when-memory-is-tight' '(_menuSince < 0f || now - _menuSince < MenuSettleSeconds)' '(now - _menuSince < MenuSettleSeconds)' 'WhenMemoryIsTight does not look at the memory while the main menu does not exist, however long'),
    (HoldsFault 'menu-settle-0' 'private const float MenuSettleSeconds = 5f;' 'private const float MenuSettleSeconds = 0f;' 'WhenMemoryIsTight does not look before the main menu has been there for 5 s'),
    (HoldsFault 'menu-settle-4' 'private const float MenuSettleSeconds = 5f;' 'private const float MenuSettleSeconds = 4f;' 'the first look at the memory is not before 5 s after the main menu is back'),
    (HoldsFault 'menu-settle-6' 'private const float MenuSettleSeconds = 5f;' 'private const float MenuSettleSeconds = 6f;' 'the first look at the memory comes 5 s after the main menu is back'),
    (HoldsFault 'idle-check-removed-from-leave-load' 'if (_scope != null && !Idle && OwnerWorld(_scope)' 'if (_scope != null && OwnerWorld(_scope)' 'outside an Arena raid the worn item hooks look up no body owner'),
    (HoldsFault 'idle-check-removed-from-slot-view-token' 'token == null || Idle) return;' 'token == null) return;' 'outside an Arena raid the worn item hooks look up no body owner'),
    (Fault 'idle-check-removed-from-pool-token' $holds 'HoldsSource' @('if (Idle || pools == null || token == null) return null;','if (replaced == null || Idle || pools == null) return;') @('if (pools == null || token == null) return null;','if (replaced == null || pools == null) return;') 'outside an Arena raid a replaced pool token looks at no world'),
    (HoldsFault 'follow-up-without-developer-mode' 'if (!ArenaLog.DeveloperEnabled) return;' '' 'the released bundles are noted in developer mode only'),
    (HoldsFault 'interval-9' 'private const float EvaluationSeconds = 10f;' 'private const float EvaluationSeconds = 9f;' 'later looks at the memory are not before 10 s after the last one'),
    (HoldsFault 'interval-11' 'private const float EvaluationSeconds = 10f;' 'private const float EvaluationSeconds = 11f;' 'later looks at the memory come every 10 s'),
    (HoldsFault 'recheck-dropped' '_nextEvaluationAt = now + RecheckSeconds;' '_nextEvaluationAt = now;' 'free memory is low: the next raid is not released before the recheck delay of 10 s'),
    (HoldsFault 'recheck-9' 'private const float RecheckSeconds = 10f;' 'private const float RecheckSeconds = 9f;' 'free memory is low: the next raid is not released before the recheck delay of 10 s'),
    (HoldsFault 'recheck-11' 'private const float RecheckSeconds = 10f;' 'private const float RecheckSeconds = 11f;' 'free memory is low: one more raid is released after the recheck delay when the memory is still tight'),
    (HoldsFault 'kept-seen-not-lowered-after-a-summary' '_keptSeen = Math.Min(_keptSeen, Ledger.KeptRaids);' '' 'a raid right after a release is noticed as just ended and measured like any other raid: its need releases it'),
    (HoldsFault 'first-look-before-any-arena-raid-ended' 'if (!_arenaRaidSeen) return;' '' 'with the menu up for 120 s and an arm pending before any Arena raid ended no memory is read'),
    (HoldsFault 'kept-baseline-not-updated' '_keptSeen = kept;' '' 'later looks at the memory come every 10 s'),
    (HoldsFault 'setting-ignored' 'private static RaidBundleReleaseMode Mode => Settings.RaidBundleRelease?.Value ?? RaidBundleReleaseMode.Off;' 'private static RaidBundleReleaseMode Mode => RaidBundleReleaseMode.AfterEveryMatch;' 'with the mode Off nothing is captured'),
    (HoldsFault 'unset-setting-captures' '?? RaidBundleReleaseMode.Off;' '?? RaidBundleReleaseMode.AfterEveryMatch;' 'an unset setting captures nothing and is no failure'),
    (HoldsFault 'off-captures' '_failed || Mode == RaidBundleReleaseMode.Off || OffThread' '_failed || OffThread' 'with the mode Off nothing is captured'),
    (HoldsFault 'unknown-memory-warns-every-time' '_warnedUnknown = true;' '' 'unknown memory warns exactly once, however many raids it releases'),
    (HoldsFault 'unknown-memory-never-warned' 'if (_reason == RaidBundleReleaseReason.MemoryUnknown && !_warnedUnknown)' 'if (false)' 'unknown memory warns once'),
    (HoldsFault 'video-memory-unit-wrong' 'SystemInfo.graphicsMemorySize * 1024L * 1024L' 'SystemInfo.graphicsMemorySize * 1024L' 'the kept line comes once per raid end and names the memory'),
    (HoldsFault 'texture-memory-not-read' '(long)Texture.currentTextureMemory' '0L' 'video memory is full: only the oldest raid is released at the look'),
    (HoldsFault 'kept-raids-not-reported' '{Ledger.KeptRaids} raids still kept' '0 raids still kept' 'free memory is low: the report says how many raids are still kept'),
    (HoldsFault 'reason-not-reported' 'reason: {_reasonText}' 'reason: none' 'free memory is low: the report names the reason and the memory'),
    (HoldsFault 'kept-line-at-every-look' 'if (_raidJustEnded && _reason == RaidBundleReleaseReason.Keep)' 'if (_reason == RaidBundleReleaseReason.Keep)' 'the kept line comes once per raid end and names the memory'),
    (HoldsFault 'kept-line-at-info' 'Plugin.ModLogger.LogDebug($"Arena raid bundle holds: {Ledger.KeptHolds}' 'Plugin.ModLogger.LogInfo($"Arena raid bundle holds: {Ledger.KeptHolds}' 'the Info log level is never used'),
    (LedgerFault 'youngest-first' 'for (int i = 0; i < _entries.Count; i++)' 'for (int i = _entries.Count - 1; i >= 0; i--)' 'free memory is low: only the oldest raid is released at the look'),
    (LedgerFault 'two-raids-per-request' 'if (oldestSeen) continue;' 'if (false) continue;' 'only the oldest raid is released for one request, the younger one keeps every hold'),
    (LedgerFault 'begun-release-stops-without-the-flag' 'if (!entry.Releasing)' 'if (!entry.Releasing || !releaseOldest)' 'a release in progress goes on after the next raid, without a new request'),
    (LedgerFault 'release-before-settle' 'bool settled = entry.GoneTicks >= SettleTicks || ++entry.GoneTicks >= SettleTicks;' 'bool settled = true;' 'nothing is released before the third tick after the world is noticed gone'),
    (LedgerFault 'ledger-ignores-paused-for-a-start' 'if (!settled || paused) continue;' 'if (!settled || (paused && entry.Releasing)) continue;' 'a ledger call that is paused begins no release, whatever the request says'),
    (LedgerFault 'ledger-ignores-paused-for-a-begun-release' 'if (!settled || paused) continue;' 'if (!settled || (paused && !entry.Releasing)) continue;' 'a ledger call that is paused does not go on with a release that has begun'),
    (LedgerFault 'empty-raid-kept-until-asked' 'if (settled && !entry.Releasing && entry.Tokens.Count == 0)' 'if (false)' 'a raid for which nothing was held is reported as that, with the loads and tokens seen'),
    (LedgerFault 'empty-raid-dropped-before-it-settled' 'if (settled && !entry.Releasing && entry.Tokens.Count == 0)' 'if (!entry.Releasing && entry.Tokens.Count == 0)' 'a raid that holds nothing is not dropped before it settled'),
    (LedgerFault 'kept-seconds-zero' 'entry.Summary.KeptSeconds = entry.ReleaseStartedAt - entry.GoneAt;' 'entry.Summary.KeptSeconds = 0;' 'free memory is low: the report says how long the holds were kept and how long the release took'),
    (LedgerFault 'seconds-from-the-world-end' 'entry.Summary.Seconds = now - entry.ReleaseStartedAt;' 'entry.Summary.Seconds = now - entry.GoneAt;' 'free memory is low: the report says how long the holds were kept and how long the release took'),
    (LedgerFault 'kept-raids-count-live-ones' 'internal int KeptRaids => Count(gone: true, out _);' 'internal int KeptRaids => Count(gone: false, out _);' 'free memory is low: the report says how many raids are still kept'),
    (LedgerFault 'kept-holds-count-live-ones' 'Count(gone: true, out int holds); return holds;' 'Count(gone: false, out int holds); return holds;' 'the kept line comes once per raid end and names the memory'),
    (LedgerFault 'live-world-counts-gone-ones' 'internal bool HasLiveWorld => Count(gone: false, out _) > 0;' 'internal bool HasLiveWorld => Count(gone: true, out _) > 0;' 'the oldest raid is released once the raid world is gone'),
    (HoldsFault 'menu-required-in-after-every-match' '_reason = RaidBundleReleasePolicy.Decide(mode, RaidBundleMemory.Unknown, RaidBundleNeed.Unmeasured, 0f, 0f);' 'if (_menuSince < 0f || now - _menuSince < MenuSettleSeconds) return; _reason = RaidBundleReleasePolicy.Decide(mode, RaidBundleMemory.Unknown, RaidBundleNeed.Unmeasured, 0f, 0f);' 'AfterEveryMatch releases on the settle tick, without the main menu, as the prototype did'),
    (HoldsFault 'memory-read-in-every-mode' '_reason = RaidBundleReleasePolicy.Decide(mode, RaidBundleMemory.Unknown, RaidBundleNeed.Unmeasured, 0f, 0f);' '_reason = RaidBundleReleasePolicy.Decide(mode, ReadMemory(), RaidBundleNeed.Unmeasured, 0f, 0f);' 'AfterEveryMatch does not read the memory, warns of nothing and keeps nothing'),
    (HoldsFault 'recheck-set-after-the-report' @'
                    if (summary.Captured > 0) _nextEvaluationAt = now + RecheckSeconds;
                    Report(summary);
'@ @'
                    Report(summary);
                    if (summary.Captured > 0) _nextEvaluationAt = now + RecheckSeconds;
'@ 'the recheck delay of 10 s holds when writing the report line throws'),
    (HoldsFault 'recheck-set-for-an-empty-raid' 'if (summary.Captured > 0) _nextEvaluationAt = now + RecheckSeconds;' '_nextEvaluationAt = now + RecheckSeconds;' 'an empty raid''s summary does not delay the next look'),
    (HoldsFault 'interval-dropped' @'
_nextEvaluationAt = now + EvaluationSeconds;
        var free = ReadMemory();
'@ @'
_nextEvaluationAt = now;
        var free = ReadMemory();
'@ 'later looks at the memory are not before 10 s after the last one'),
    (HoldsFault 'ram-setting-ignored' 'float freeRamGB = Settings.RaidBundleReleaseFreeRamGB?.Value ?? RaidBundleReleasePolicy.DefaultFreeRamGB;' 'float freeRamGB = RaidBundleReleasePolicy.DefaultFreeRamGB;' 'the free RAM floor comes from the setting (8 GB, 9.5 GB free: release)'),
    (HoldsFault 'video-setting-ignored' 'float freeVideoGB = Settings.RaidBundleReleaseFreeVideoGB?.Value ?? RaidBundleReleasePolicy.DefaultFreeVideoGB;' 'float freeVideoGB = RaidBundleReleasePolicy.DefaultFreeVideoGB;' 'the free video memory floor comes from the setting (3 GB, 6.5 GB free: release)'),
    (HoldsFault 'video-floor-passed-as-ram-floor' 'Decide(mode, free, need, freeRamGB, freeVideoGB)' 'Decide(mode, free, need, freeVideoGB, freeVideoGB)' 'the free RAM floor is the RAM''s and the free video memory floor the video memory''s (RAM)'),
    (HoldsFault 'ram-floor-passed-as-video-floor' 'Decide(mode, free, need, freeRamGB, freeVideoGB)' 'Decide(mode, free, need, freeRamGB, freeRamGB)' 'the free RAM floor is the RAM''s and the free video memory floor the video memory''s (video memory)'),
    (HoldsFault 'need-not-passed-to-the-policy' 'var need = RaidBundleNeed.Largest(_need, _needBefore);' 'var need = RaidBundleNeed.Unmeasured;' 'a RAM dip while the raid runs is part of what a raid takes: a need above the assumed one releases'),
    (HoldsFault 'only-last-need-used' 'var need = RaidBundleNeed.Largest(_need, _needBefore);' 'var need = _need;' 'the larger of the last two needs is used, value by value'),
    (HoldsFault 'first-need-never-pushed-out' '_needBefore = _need;' '_needBefore = RaidBundleNeed.Largest(_needBefore, _need);' 'a third raid pushes the first one''s need out: the larger of the last two needs is used'),
    (HoldsFault 'measured-need-not-stored' '_need = RaidBundleReleasePolicy.Measure(' 'var unused = RaidBundleReleasePolicy.Measure(' 'the second raid is measured against the look before it, each value on its own'),
    (HoldsFault 'first-raid-measured-against-the-look-after-it' @'
var free = ReadMemory();
        if (_sampling)
'@ @'
var free = ReadMemory();
        _between = free; _betweenKnown = true;
        if (_sampling)
'@ 'the first Arena raid of the process is not measured: the assumed need decides'),
    (HoldsFault 'aborted-start-measured' 'if (_raidJustEnded && _betweenKnown)' 'if (_betweenKnown)' 'a start that never became a raid measures nothing: the earlier need stays in place'),
    (HoldsFault 'sampling-not-ended-at-the-look' @'
            _sampling = false;
            if (_raidJustEnded && _betweenKnown)
'@ '            if (_raidJustEnded && _betweenKnown)' 'the sampling ends at the first look after the menu is back'),
    (HoldsFault 'sampling-not-dropped-by-a-mode-switch' @'
            _sampling = false;
            return;
'@ '            return;' 'the mode switched away from WhenMemoryIsTight drops the sampling'),
    (HoldsFault 'sampling-in-an-ordinary-raid' 'if (quiet || !arena) return;' 'if (quiet) return;' 'an ordinary raid is not sampled'),
    (HoldsFault 'sampling-starts-while-quiet' 'if (quiet || !arena) return;' 'if (!arena) return;' 'an Arena raid that is armed while the game is quiet is not sampled before the raid is prepared'),
    (HoldsFault 'teardown-not-sampled' 'if (now < _nextSampleAt) return;' 'if (now < _nextSampleAt || quiet) return;' 'the sampling goes on through the teardown, while the game is quiet again, until the first look after the menu is back'),
    (HoldsFault 'sample-interval-0' 'private const float RaidSampleSeconds = 2f;' 'private const float RaidSampleSeconds = 0f;' 'the memory is sampled every 2 s while an Arena raid is prepared, runs and is torn down'),
    (HoldsFault 'sample-interval-1' 'private const float RaidSampleSeconds = 2f;' 'private const float RaidSampleSeconds = 1f;' 'the memory is sampled every 2 s while an Arena raid is prepared, runs and is torn down'),
    (HoldsFault 'sample-interval-3' 'private const float RaidSampleSeconds = 2f;' 'private const float RaidSampleSeconds = 3f;' 'the memory is sampled every 2 s while an Arena raid is prepared, runs and is torn down'),
    (HoldsFault 'sample-restart-keeps-the-lowest' @'
_lowest = RaidBundleMemory.Unknown;
            _nextSampleAt = now;
'@ '_nextSampleAt = now;' 'a third raid pushes the first one''s need out: the larger of the last two needs is used'),
    (HoldsFault 'between-not-updated-at-the-look' @'
        _between = free;

'@ '' 'the next raid is measured against the latest look, taken while nothing was kept'),
    (HoldsFault 'look-skipped-when-nothing-is-kept' 'if (_menuSince < 0f || now - _menuSince < MenuSettleSeconds) return;' 'if (kept == 0 || _menuSince < 0f || now - _menuSince < MenuSettleSeconds) return;' 'after the first Arena raid the menu is looked at every 10 s, with nothing kept'),
    (HoldsFault 'tick-early-return-removed' 'if (Ledger.IsEmpty && !_arenaRaidSeen && !_sampling && !arena && _followUpAt < 0f) return;' '' 'before an Arena raid ended the tick does not even look at the game''s singletons, in every mode'),
    (HoldsFault 'tick-early-return-too-wide' 'Ledger.IsEmpty && !_arenaRaidSeen && !_sampling' 'Ledger.IsEmpty && !_sampling' 'after the first Arena raid the menu is looked at every 10 s, with nothing kept'),
    (HoldsFault 'arena-raid-never-seen' '_arenaRaidSeen = true;' '' 'after the first Arena raid the menu is looked at every 10 s, with nothing kept'),
    (HoldsFault 'free-video-not-clamped' 'Math.Max(0L, video - (long)Texture.currentTextureMemory)' 'video - (long)Texture.currentTextureMemory' 'free video memory is the video memory minus the textures, never below zero'),
    (HoldsFault 'video-memory-zero-is-known' 'video > 0 ? ' 'video >= 0 ? ' 'free video memory is unknown when the card reports no video memory'),
    (HoldsFault 'ram-and-commit-swapped' 'new(ram, commit, video' 'new(commit, ram, video' 'low RAM alone releases with the RAM reason'),
    (PolicyFault 'off-releases' 'if (mode != RaidBundleReleaseMode.WhenMemoryIsTight) return RaidBundleReleaseReason.Keep;' 'if (mode != RaidBundleReleaseMode.WhenMemoryIsTight) return RaidBundleReleaseReason.AfterEveryMatch;' 'Off releases nothing, not even what was kept before, and does not read the memory'),
    (PolicyFault 'unknown-memory-keeps' 'if (!free.AnyKnown) return RaidBundleReleaseReason.MemoryUnknown;' 'if (!free.AnyKnown) return RaidBundleReleaseReason.Keep;' 'unknown memory releases the oldest raid'),
    (PolicyFault 'need-ignored-in-decide' '=> free - (need >= 0 ? need : defaultNeed);' '=> free;' 'a RAM dip while the raid loads is part of what a raid takes: a need above the assumed one releases'),
    (PolicyFault 'default-need-used-although-measured' '=> free - (need >= 0 ? need : defaultNeed);' '=> free - defaultNeed;' 'a raid that left the memory as it was took nothing: a measured need of nothing keeps (RAM)'),
    (PolicyFault 'unmeasured-need-counts-as-zero' '=> free - (need >= 0 ? need : defaultNeed);' '=> free - Math.Max(need, 0);' 'free RAM minus the assumed need one byte under the floor releases'),
    (PolicyFault 'ram-check-dropped' 'if (free.FreeRamBytes >= 0 && AtPeak(' 'if (false && AtPeak(' 'low RAM alone releases with the RAM reason'),
    (PolicyFault 'commit-check-dropped' 'if (free.FreeCommitBytes >= 0 && AtPeak(' 'if (false && AtPeak(' 'low commit alone releases with the commit reason'),
    (PolicyFault 'video-check-dropped' 'if (free.FreeVideoBytes >= 0 && AtPeak(' 'if (false && AtPeak(' 'low video memory alone releases with the video memory reason'),
    (PolicyFault 'unknown-ram-decides' 'if (free.FreeRamBytes >= 0 && AtPeak(' 'if (AtPeak(' 'unreadable RAM with plenty of commit and video memory keeps and does not warn'),
    (PolicyFault 'unknown-commit-decides' 'if (free.FreeCommitBytes >= 0 && AtPeak(' 'if (AtPeak(' 'unreadable commit with plenty of RAM and video memory keeps and does not warn'),
    (PolicyFault 'unknown-video-decides' 'if (free.FreeVideoBytes >= 0 && AtPeak(' 'if (AtPeak(' 'unreadable video memory with plenty of RAM and commit keeps and does not warn'),
    (PolicyFault 'commit-floor-removed' 'internal const long CommitFloorBytes = BytesPerGB / 2;' 'internal const long CommitFloorBytes = 0;' 'free commit minus the assumed need one byte under the fixed floor releases'),
    (PolicyFault 'commit-floor-1gb' 'internal const long CommitFloorBytes = BytesPerGB / 2;' 'internal const long CommitFloorBytes = BytesPerGB;' 'free commit minus the assumed need equal to the fixed floor keeps'),
    (PolicyFault 'order-commit-before-ram' 'DefaultRamNeedBytes) < Floor(freeRamGB, DefaultFreeRamGB))' 'DefaultRamNeedBytes) < Floor(freeRamGB, DefaultFreeRamGB) && !(free.FreeCommitBytes >= 0 && AtPeak(free.FreeCommitBytes, need.CommitBytes, DefaultCommitNeedBytes) < CommitFloorBytes))' 'with RAM and commit low the RAM is named as the reason'),
    (PolicyFault 'order-video-before-ram' 'DefaultRamNeedBytes) < Floor(freeRamGB, DefaultFreeRamGB))' 'DefaultRamNeedBytes) < Floor(freeRamGB, DefaultFreeRamGB) && !(free.FreeVideoBytes >= 0 && AtPeak(free.FreeVideoBytes, need.VideoBytes, DefaultVideoNeedBytes) < Floor(freeVideoGB, DefaultFreeVideoGB)))' 'with RAM and video memory low the RAM is named as the reason'),
    (PolicyFault 'order-video-before-commit' 'DefaultCommitNeedBytes) < CommitFloorBytes)' 'DefaultCommitNeedBytes) < CommitFloorBytes && !(free.FreeVideoBytes >= 0 && AtPeak(free.FreeVideoBytes, need.VideoBytes, DefaultVideoNeedBytes) < Floor(freeVideoGB, DefaultFreeVideoGB)))' 'with commit and video memory low the commit is named as the reason'),
    (PolicyFault 'ram-comparison-reversed' 'DefaultRamNeedBytes) < Floor(freeRamGB, DefaultFreeRamGB)' 'DefaultRamNeedBytes) > Floor(freeRamGB, DefaultFreeRamGB)' 'plenty of memory keeps the holds of a finished raid'),
    (PolicyFault 'commit-comparison-reversed' 'DefaultCommitNeedBytes) < CommitFloorBytes' 'DefaultCommitNeedBytes) > CommitFloorBytes' 'plenty of memory keeps the holds of a finished raid'),
    (PolicyFault 'video-comparison-reversed' 'DefaultVideoNeedBytes) < Floor(freeVideoGB, DefaultFreeVideoGB)' 'DefaultVideoNeedBytes) > Floor(freeVideoGB, DefaultFreeVideoGB)' 'plenty of memory keeps the holds of a finished raid'),
    (PolicyFault 'ram-limit-inclusive' 'DefaultRamNeedBytes) < Floor(freeRamGB, DefaultFreeRamGB)' 'DefaultRamNeedBytes) <= Floor(freeRamGB, DefaultFreeRamGB)' 'free RAM minus the assumed need equal to the floor keeps'),
    (PolicyFault 'commit-limit-inclusive' 'DefaultCommitNeedBytes) < CommitFloorBytes' 'DefaultCommitNeedBytes) <= CommitFloorBytes' 'free commit minus the assumed need equal to the fixed floor keeps'),
    (PolicyFault 'video-limit-inclusive' 'DefaultVideoNeedBytes) < Floor(freeVideoGB, DefaultFreeVideoGB)' 'DefaultVideoNeedBytes) <= Floor(freeVideoGB, DefaultFreeVideoGB)' 'free video memory minus the assumed need equal to the floor keeps'),
    (PolicyFault 'measure-allows-negative' 'Math.Max(0, before - lowest)' 'before - lowest' 'a raid that left more free than the level before it took nothing: a measured need of nothing keeps (RAM)'),
    (PolicyFault 'measure-reversed' 'Math.Max(0, before - lowest)' 'Math.Max(0, lowest - before)' 'a RAM dip while the raid runs is part of what a raid takes: a need above the assumed one releases'),
    (PolicyFault 'measure-measures-unknown-readings' 'before < 0 || lowest < 0 ? -1' 'before < 0 && lowest < 0 ? -1' 'a value that could not be read at the look before the raid is not measured: the assumed need decides'),
    (PolicyFault 'lowest-takes-the-higher' 'a < 0 ? b : b < 0 ? a : Math.Min(a, b)' 'a < 0 ? b : b < 0 ? a : Math.Max(a, b)' 'a RAM dip while the raid runs is part of what a raid takes: a need above the assumed one releases'),
    (PolicyFault 'lowest-unknown-wins' 'a < 0 ? b : b < 0 ? a : Math.Min(a, b)' 'Math.Min(a, b)' 'a RAM dip while the raid loads is part of what a raid takes: a need above the assumed one releases'),
    (PolicyFault 'largest-ram-takes-the-smaller' 'Math.Max(a.RamBytes, b.RamBytes)' 'Math.Min(a.RamBytes, b.RamBytes)' 'the larger of the last two needs is used, value by value'),
    (PolicyFault 'largest-commit-takes-the-smaller' 'Math.Max(a.CommitBytes, b.CommitBytes)' 'Math.Min(a.CommitBytes, b.CommitBytes)' 'the larger of the last two needs is used, value by value'),
    (PolicyFault 'largest-video-takes-the-smaller' 'Math.Max(a.VideoBytes, b.VideoBytes)' 'Math.Min(a.VideoBytes, b.VideoBytes)' 'the larger of the last two needs is used, value by value'),
    (PolicyFault 'floor-clamp-lower-removed' 'Math.Min(Math.Max(freeGB, MinFreeGB), MaxFreeGB)' 'Math.Min(freeGB, MaxFreeGB)' 'a free RAM floor below the range counts as the lowest value (0.5 GB: 2.49 GB free releases)'),
    (PolicyFault 'floor-clamp-upper-removed' 'Math.Min(Math.Max(freeGB, MinFreeGB), MaxFreeGB)' 'Math.Max(freeGB, MinFreeGB)' 'a free RAM floor above the range counts as the highest value (32 GB: 34 GB free keeps)'),
    (PolicyFault 'floor-nan-not-defaulted' 'if (float.IsNaN(freeGB)) freeGB = defaultGB;' '' 'a free RAM floor that is no number counts as the default (2 GB: 3 GB free releases)'),
    (PolicyFault 'default-ram-floor-3' 'DefaultFreeRamGB = 2f,' 'DefaultFreeRamGB = 3f,' 'free RAM minus the assumed need equal to the floor keeps'),
    (PolicyFault 'default-video-floor-1-5' 'DefaultFreeVideoGB = 2f;' 'DefaultFreeVideoGB = 1.5f;' 'an unset free video memory floor counts as the default (2 GB: 5.9 GB free releases)'),
    (PolicyFault 'min-floor-1' 'MinFreeGB = 0.5f,' 'MinFreeGB = 1f,' 'a free RAM floor below the range counts as the lowest value (0.5 GB: 2.5 GB free keeps)'),
    (PolicyFault 'max-floor-64' 'MaxFreeGB = 32f,' 'MaxFreeGB = 64f,' 'a free RAM floor above the range counts as the highest value (32 GB: 34 GB free keeps)'),
    (PolicyFault 'default-ram-need-3' 'DefaultRamNeedBytes = 2 * BytesPerGB' 'DefaultRamNeedBytes = 3 * BytesPerGB' 'free RAM minus the assumed need equal to the floor keeps'),
    (PolicyFault 'default-commit-need-5' 'DefaultCommitNeedBytes = 6 * BytesPerGB' 'DefaultCommitNeedBytes = 5 * BytesPerGB' 'free commit minus the assumed need one byte under the fixed floor releases'),
    (PolicyFault 'default-video-need-3' 'DefaultVideoNeedBytes = 4 * BytesPerGB' 'DefaultVideoNeedBytes = 3 * BytesPerGB' 'free video memory minus the assumed need one byte under the floor releases'),
    (PolicyFault 'low-ram-text-changed' 'return "the next raid would leave too little RAM free";' 'return "the next raid would leave too little memory free";' 'low RAM alone releases with the RAM reason'),
    (PolicyFault 'assumed-marker-removed' '(need >= 0 ? string.Empty : " (assumed)")' 'string.Empty' 'the first Arena raid of the process is not measured: the assumed need decides'),
    (PolicyFault 'not-a-limit-text-changed' '? "not a limit or unknown"' '? "unknown"' 'unknown memory is reported as the reason'),
    (PolicyFault 'page-file-managed-line-treated-as-fixed' 'if (!TryFixedMaximum(line, out long megabytes)) return -1;' 'if (!TryFixedMaximum(line, out long megabytes)) continue;' 'a page file whose size Windows manages is no limit'),
    (PolicyFault 'page-file-growth-not-added' 'return freeCommitBytes + Math.Max(0L, maximumBytes - Math.Max(0L, currentPageFileBytes));' 'return freeCommitBytes;' 'a fixed page file adds what it may still grow by'),
    (PolicyFault 'page-file-growth-added-at-its-maximum' 'return freeCommitBytes + Math.Max(0L, maximumBytes - Math.Max(0L, currentPageFileBytes));' 'return freeCommitBytes + maximumBytes;' 'a fixed page file at its maximum adds nothing to the free commit'),
    (PolicyFault 'page-file-negative-growth-allowed' 'return freeCommitBytes + Math.Max(0L, maximumBytes - Math.Max(0L, currentPageFileBytes));' 'return freeCommitBytes + (maximumBytes - Math.Max(0L, currentPageFileBytes));' 'a current page file size above the maximum adds nothing'),
    (PolicyFault 'page-file-null-lines-treated-as-managed' 'if (pagingFiles == null) return freeCommitBytes;' 'if (pagingFiles == null) return -1;' 'page-file lines that could not be read leave the free commit as it stands'),
    (PolicyFault 'page-file-last-file-only' 'maximumBytes += megabytes * BytesPerMB;' 'maximumBytes = megabytes * BytesPerMB;' 'two fixed page files add up their maxima'),
    (PolicyFault 'page-file-blank-line-treated-as-managed' 'if (string.IsNullOrWhiteSpace(line)) continue;' '' 'blank page-file lines are skipped'),
    (PolicyFault 'page-file-unknown-free-commit-grows' 'if (freeCommitBytes < 0) return -1;' '' 'a free commit that could not be read stays unknown'),
    (PolicyFault 'page-file-zero-sizes-fixed' 'return initial > 0 && megabytes > 0;' 'return true;' 'sizes of zero or no numbers count as a page file Windows manages'),
    (PolicyFault 'page-file-question-mark-path-fixed' 'if (text.StartsWith("?", StringComparison.Ordinal)) return false;' '' 'a page file whose size Windows manages is no limit'),
    (PolicyFault 'page-file-tabs-not-split' 'new[] { '' '', ''\t'' }' 'new[] { '' '' }' 'tabs between the fields of a page-file line are read'),
    (MemoryFault 'memory-import-from-another-library' '[DllImport("kernel32.dll", SetLastError = true)]' '[DllImport("user32.dll", SetLastError = true)]' 'SystemMemory imports GlobalMemoryStatusEx from kernel32'),
    (MemoryFault 'registry-import-from-another-library' '[DllImport("advapi32.dll", CharSet = CharSet.Unicode)]' '[DllImport("user32.dll", CharSet = CharSet.Unicode)]' 'SystemMemory imports RegGetValueW from advapi32'),
    (MemoryFault 'memory-commit-without-the-page-file-rule' @'
freeCommitBytes = RaidBundlePageFile.FreeCommit((long)status.AvailPageFile,
                    (long)status.TotalPageFile - (long)status.TotalPhys, PagingFiles());
'@ 'freeCommitBytes = (long)status.AvailPageFile;' 'SystemMemory answers free physical memory and, through RaidBundlePageFile.FreeCommit, the commit that can still be had'),
    (MemoryFault 'memory-ram-from-the-page-file' 'freeRamBytes = (long)status.AvailPhys;' 'freeRamBytes = (long)status.AvailPageFile;' 'SystemMemory answers free physical memory and, through RaidBundlePageFile.FreeCommit, the commit that can still be had'),
    (MemoryFault 'memory-current-page-file-is-the-total' '(long)status.TotalPageFile - (long)status.TotalPhys' '(long)status.TotalPageFile' 'SystemMemory answers free physical memory and, through RaidBundlePageFile.FreeCommit, the commit that can still be had'),
    (MemoryFault 'memory-page-file-lines-read-every-time' 'if (_pagingFilesRead) return _pagingFiles;' '' 'SystemMemory reads the page-file lines once'),
    (MemoryFault 'memory-page-file-lines-never-marked-read' '_pagingFilesRead = true;' '' 'SystemMemory reads the page-file lines once'),
    (MemoryFault 'memory-registry-value-not-multi-string' 'RegistryMultiString = 0x00000020;' 'RegistryMultiString = 0x00000002;' 'SystemMemory reads the registry value PagingFiles as a multi-string'),
    (MemoryFault 'memory-failure-not-latched' '_unavailable = true;' '' 'SystemMemory remembers a failed memory call'),
    (MemoryFault 'memory-failure-tried-again' 'if (_unavailable) return;' '' 'SystemMemory answers -1 for both after a failed memory call and does not try it again'),
    (MemoryFault 'memory-commit-not-minus-one-after-failure' 'freeCommitBytes = -1;' 'freeCommitBytes = 0;' 'SystemMemory answers -1 for both after a failed memory call and does not try it again'),
    (MemoryFault 'memory-structure-size-missing' 'Length = (uint)Marshal.SizeOf(typeof(MemoryStatusEx))' 'Length = 0' 'SystemMemory sizes the status structure'),
    (Fault 'default-mode-changed' $settings 'SettingsText' 'Performance.RaidBundleReleaseMode.WhenMemoryIsTight,' 'Performance.RaidBundleReleaseMode.AfterEveryMatch,' 'the release mode is WhenMemoryIsTight by default'),
    (Fault 'default-ram-floor-changed' $settings 'SettingsText' 'Performance.RaidBundleReleasePolicy.DefaultFreeRamGB,' '2.5f,' 'the free RAM floor defaults to the policy''s default'),
    (Fault 'default-video-floor-changed' $settings 'SettingsText' 'Performance.RaidBundleReleasePolicy.DefaultFreeVideoGB,' '1f,' 'the free video memory floor defaults to the policy''s default'),
    (Fault 'ram-range-widened' $settings 'SettingsText' @'
Performance.RaidBundleReleasePolicy.MaxFreeGB)));

        RaidBundleReleaseFreeVideoGB = config.Bind(
'@ @'
1000f)));

        RaidBundleReleaseFreeVideoGB = config.Bind(
'@ 'the free RAM floor has the policy''s range'),
    (Fault 'video-range-widened' $settings 'SettingsText' @'
Performance.RaidBundleReleasePolicy.MaxFreeGB)));

        MaxCorpses = config.Bind(
'@ @'
1000f)));

        MaxCorpses = config.Bind(
'@ 'the free video memory floor has the policy''s range'),
    (Fault 'off-text-changed' $settings 'SettingsText' 'nothing is given back, not even what is kept at that moment.' 'nothing is given back.' 'the setting text says that Off gives nothing back, not even what is kept'),
    (Fault 'running-text-changed' $settings 'SettingsText' 'while a raid loads or runs, and ordinary' 'after a raid, and ordinary' 'the setting text says that nothing is released while a raid loads or runs'),
    (Fault 'measured-text-changed' $settings 'SettingsText' 'measures how much memory a raid takes at its ' 'keeps most of the memory at its ' 'the setting text says that the release is measured against what a raid takes at its peak'),
    (Fault 'ram-text-changed' $settings 'SettingsText' 'how much RAM should still be free at the peak of the next raid.' 'how much RAM should still be free.' 'the free RAM setting text names the peak of the next raid'),
    (Fault 'video-text-changed' $settings 'SettingsText' '"at the peak of the next raid. Arena gives an earlier match''s models back while less than " +' '"at the end. Arena gives an earlier match''s models back while less than " +' 'the free video memory setting text names the peak of the next raid'),
    (Fault 'mode-without-menu-entry' $menu 'MenuText' 'I("RaidBundleRelease", "Release Raid Models"),' '' 'the release mode has its menu entry'),
    (Fault 'free-ram-without-menu-entry' $menu 'MenuText' 'I("RaidBundleReleaseFreeRamGB", "Release Raid Models: Free RAM At A Raid''s Peak (GB)"),' '' 'the free RAM floor has its menu entry'),
    (Fault 'free-video-without-menu-entry' $menu 'MenuText' 'I("RaidBundleReleaseFreeVideoGB", "Release Raid Models: Free Video Memory At A Raid''s Peak (GB)"),' '' 'the free video memory floor has its menu entry')
)
Test-ArenaSourceFaults (Join-Path $PSScriptRoot 'RaidBundleReleaseChecks.csproj') 'ARENA_RAID_BUNDLE_RELEASE_BASELINE_PASSED' @() $faults -RequireSingleSite
Write-Output 'ARENA_RAID_BUNDLE_RELEASE_CHECKS_PASSED'
