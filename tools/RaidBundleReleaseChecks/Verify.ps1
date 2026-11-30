$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot '../Invoke-ArenaSourceChecks.ps1')
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$holds=Join-Path $repo 'ArenaMode.Client/Performance/ArenaRaidBundleHolds.cs'
$ledger=Join-Path $repo 'ArenaMode.Client/Performance/RaidBundleHoldLedger.cs'
$report=Join-Path $repo 'ArenaMode.Client/Performance/ArenaRaidBundleHoldReport.cs'
$plugin=Join-Path $repo 'ArenaMode.Client/Plugin.cs'
$settings=Join-Path $repo 'ArenaMode.Client/Config/Settings.cs'
$menu=Join-Path $repo 'ArenaMode.Client/Config/ArenaConfigMenuLayout.cs'
function Fault($name,$path,$property,$find,$replace,$failure) { @{Name=$name;Path=$path;Property=$property;Find=$find;Replace=$replace;Failure=$failure} }
function HoldsFault($name,$find,$replace,$failure) { Fault $name $holds 'HoldsSource' $find $replace $failure }
function LedgerFault($name,$find,$replace,$failure) { Fault $name $ledger 'LedgerSource' $find $replace $failure }
function ReportFault($name,$find,$replace,$failure) { Fault $name $report 'ReportSource' $find $replace $failure }
$faults=@(
    # Which worlds count: the Arena raid's, armed and loading this map or the exact active raid, owning bundles and pools.
    # Every Find occurs exactly once (-RequireSingleSite).
    (HoldsFault 'no-armed-check' 'if (!loading && !ArenaSession.IsExactActiveRaid(game, world)) return false;' 'if (false) return false;' 'an ordinary raid captures nothing'),
    (HoldsFault 'armed-flag-ignored' 'ArenaSession.ArmedForNextRaid && ArenaServerClient.HasPendingArm' 'ArenaServerClient.HasPendingArm' 'a session that is not armed captures nothing'),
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
    (Fault 'no-scope-check' $holds 'HoldsSource' @('if (view == null || token == null || Off) return;','var world = OwnerWorld(view);') @('if (token == null || Off) return;','var world = view == null ? Singleton<GameWorld>.Instance : OwnerWorld(view);') 'a token fetched outside CreateItemAsync (WeaponPreview) is not captured'),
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
    (HoldsFault 'pool-captures-the-new-token' 'Ledger.Add(world, replaced, RaidBundleHoldSource.ReplacedPoolToken)' 'Ledger.Add(world, token, RaidBundleHoldSource.ReplacedPoolToken)' 'the replaced token is released and the pool''s own token is not'),
    (HoldsFault 'pool-same-token-captured' 'replaced == null || ReferenceEquals(replaced, token) || replaced._released' 'replaced == null || replaced._released' 'the same token added again is not captured'),
    (HoldsFault 'pool-null-token-not-guarded' 'if (replaced == null || ReferenceEquals' 'if (ReferenceEquals' 'a pool token without a world singleton is not captured and is no failure'),
    (Fault 'pool-hook-attribute-missing' $holds 'HoldsSource' @'
        [PatchPrefix]
        internal static void Prefix(ObjectsFactory.Pools
'@ @'
        internal static void Prefix(ObjectsFactory.Pools
'@ 'a replaced pool token is captured'),
    # Settings, thread, failure latch.
    (HoldsFault 'setting-ignored' '_failed || Settings.ReleaseRaidBundles?.Value != true' '_failed' 'with the setting off nothing is captured'),
    (HoldsFault 'tick-gated-on-the-setting' @'
            if (!Ledger.IsEmpty)
            {
'@ @'
            if (!Ledger.IsEmpty && !Off)
            {
'@ 'the setting switched off mid-raid still releases what was kept'),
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
    (HoldsFault 'token-hook-attribute-missing' '[PatchPostfix]' '' 'a worn item of a raid player in the armed loading phase is captured'),
    (Fault 'scope-hook-prefix-binding-broken' $holds 'HoldsSource' @('out PlayerBody.SlotView __state)','=> __state = ArenaRaidBundleHolds.EnterLoad(__instance);') @('out PlayerBody.SlotView state)','=> state = ArenaRaidBundleHolds.EnterLoad(__instance);') 'Enable applies the three hooks without a warning'),
    (HoldsFault 'tracking-skipped' 'Ledger.Track(world);' '' 'a worn item of a raid player in the armed loading phase is captured'),
    (HoldsFault 'world-cache-keyed-by-map' 'if (ReferenceEquals(_world, world)) return ArenaSession.IsActive || ArenaSession.ArmedForNextRaid;' 'if (!ReferenceEquals(_world, null) && _world.LocationId == world.LocationId) return true;' 'a raid that starts while the last one''s holds still wait is tracked on its own'),
    (HoldsFault 'latched-world-not-rechecked' 'return ArenaSession.IsActive || ArenaSession.ArmedForNextRaid;' 'return true;' 'a latched world captures nothing more once the session is neither active nor armed'),
    (HoldsFault 'latched-world-ignores-the-armed-phase' 'return ArenaSession.IsActive || ArenaSession.ArmedForNextRaid;' 'return ArenaSession.IsActive;' 'a latched world goes on being captured while the session is armed'),
    (HoldsFault 'cost-ignored' 'token => token.Nodes.Count);' 'token => 1);' 'the holds released per tick are bounded by their bundle count (one token may pass the bound)'),
    (HoldsFault 'world-not-forgotten' 'if ((UnityEngine.Object)_world == null) _world = null;' '' 'the raid world is forgotten with the summary'),
    # The report and the measurement.
    (HoldsFault 'summary-logged-at-info' @'
Plugin.ModLogger.LogDebug(
            $"Arena raid bundle release: {summary.Released}
'@ @'
Plugin.ModLogger.LogInfo(
            $"Arena raid bundle release: {summary.Released}
'@ 'the Info log level is never used'),
    (HoldsFault 'silence-never-warned' 'if (summary.LoadsSeen > 0 && summary.TokensSeen == 0)' 'if (false)' 'loads without tokens give exactly one warning'),
    (HoldsFault 'silence-warned-without-loads' 'if (summary.LoadsSeen > 0 && summary.TokensSeen == 0)' 'if (summary.TokensSeen == 0)' 'a raid without slot-view loads gives no silence warning'),
    (HoldsFault 'loads-not-counted' 'Ledger.CountLoad(world, _scopeSawToken);' '_ = _scopeSawToken;' 'loads without tokens give exactly one warning'),
    (HoldsFault 'token-seen-not-noted' '_scopeSawToken = true;' '' 'a raid whose hooks fired logs no warning'),
    (HoldsFault 'follow-up-immediately' 'private const float FollowUpSeconds = 10f;' 'private const float FollowUpSeconds = 0f;' 'ten seconds later one line says how many released bundles are still held'),
    (HoldsFault 'released-bundles-not-noted' 'foreach (var node in token.Nodes) _releasedNodes.Add(node);' '_ = token;' 'one summary names what the raid''s holds came to'),
    # The ledger.
    (LedgerFault 'release-while-the-world-lives' 'if (!_isGone(entry.World)) continue;' 'if (false) continue;' 'nothing is released while the raid''s world lives'),
    (LedgerFault 'no-settle-wait' 'if (++entry.GoneTicks < SettleTicks) continue;' 'if (++entry.GoneTicks < 0) continue;' 'nothing is released in the frame the world is noticed gone'),
    (LedgerFault 'settle-one-tick' 'internal const int SettleTicks = 3;' 'internal const int SettleTicks = 1;' 'nothing is released in the frame the world is noticed gone'),
    (LedgerFault 'no-budget' '_releasesLeft > 0 && ' '' 'at most 32 holds are released per tick'),
    (LedgerFault 'budget-raised' 'internal const int ReleasesPerTick = 32;' 'internal const int ReleasesPerTick = 1000;' 'at most 32 holds are released per tick'),
    (LedgerFault 'budget-per-raid-instead-of-per-call' 'bool expired = now - entry.GoneAt >= UnfinishedLimitSeconds;' @'
bool expired = now - entry.GoneAt >= UnfinishedLimitSeconds;
        _releasesLeft = ReleasesPerTick;
        _costLeft = CostPerTick;
'@ 'at most 32 holds are released per tick over all raids'),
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
    (LedgerFault 'released-callback-not-called' 'released?.Invoke(token);' '' 'one summary names what the raid''s holds came to'),
    (LedgerFault 'token-seen-always-counted' 'if (tokenSeen) entry.Summary.TokensSeen++;' 'entry.Summary.TokensSeen++;' 'the summary says that loads were seen and no token'),
    (LedgerFault 'summary-never-returned' 'return entry.Summary; // at most one per call; the next raid''s list waits for the next call' 'continue;' 'one summary names what the raid''s holds came to'),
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
    (ReportFault 'report-fewer-subtracted-from-sum' 'int missing = unexplained.RemoveAll(entry => entry.Extra < 0);' 'int missing = unexplained.Count(entry => entry.Extra < 0);' 'bundles with fewer holds than listed are counted on their own and are not taken off the unlisted holds'),
    (ReportFault 'report-fewer-not-counted' 'int missing = unexplained.RemoveAll(entry => entry.Extra < 0);' 'unexplained.RemoveAll(entry => entry.Extra < 0); int missing = 0;' 'bundles with fewer holds than listed are counted on their own and are not taken off the unlisted holds'),
    # Wiring that cannot be linked.
    (Fault 'plugin-does-not-enable' $plugin 'PluginText' 'Performance.ArenaRaidBundleHolds.Enable();' '' 'the plugin enables the raid bundle release once'),
    (Fault 'plugin-does-not-tick' $plugin 'PluginText' 'Performance.ArenaRaidBundleHolds.Tick();' '' 'the plugin ticks the raid bundle release once per frame'),
    (Fault 'plugin-tick-commented-out' $plugin 'PluginText' 'Performance.ArenaRaidBundleHolds.Tick();' '// Performance.ArenaRaidBundleHolds.Tick();' 'the plugin ticks the raid bundle release once per frame'),
    (Fault 'plugin-enable-commented-out' $plugin 'PluginText' 'Performance.ArenaRaidBundleHolds.Enable();' '/* Performance.ArenaRaidBundleHolds.Enable(); */' 'the plugin enables the raid bundle release once'),
    (Fault 'plugin-tick-outside-update-runtime' $plugin 'PluginText' @('Performance.ArenaRaidBundleHolds.Tick();','if (_runtimeStarted) UpdateRuntime();') @('','if (_runtimeStarted) { UpdateRuntime(); Performance.ArenaRaidBundleHolds.Tick(); }') 'the plugin ticks the raid bundle release inside UpdateRuntime'),
    (Fault 'plugin-enable-outside-the-load-method' $plugin 'PluginText' @('Performance.ArenaRaidBundleHolds.Enable();','private void StartRuntime() => ArenaBigBrainLibrary.Initialize(ModLogger, Info.Location);') @('','private void StartRuntime() { ArenaBigBrainLibrary.Initialize(ModLogger, Info.Location); Performance.ArenaRaidBundleHolds.Enable(); }') 'the plugin enables the raid bundle release inside InitializeRuntime'),
    (Fault 'setting-on-by-default' $settings 'SettingsText' @'
            "ReleaseRaidBundles",
            false,
'@ @'
            "ReleaseRaidBundles",
            true,
'@ 'the setting ReleaseRaidBundles is off by default and experimental'),
    (Fault 'setting-without-menu-entry' $menu 'MenuText' 'I("ReleaseRaidBundles", "Release Raid Models After The Match (Experimental)"),' '' 'the setting has its menu entry')
)
Test-ArenaSourceFaults (Join-Path $PSScriptRoot 'RaidBundleReleaseChecks.csproj') 'ARENA_RAID_BUNDLE_RELEASE_BASELINE_PASSED' @() $faults -RequireSingleSite
Write-Output 'ARENA_RAID_BUNDLE_RELEASE_CHECKS_PASSED'
