# Offline checks of the Arena session helper's log archive (docs/ARENA-SESSION-20261021.md, section 6, step 3, "Log archive").
#
#   pwsh -File tools/ArenaSessionLogArchiveChecks/Verify.ps1
#
# 1. Runs Program.cs against the production sources (SessionLogArchive.cs and SessionFileSystem.cs compiled unchanged, the
#    runner's call pinned by text): every check works in its own folder below %TEMP%, never in a game installation or the
#    real session root.
# 2. Runs one mutant per fault below through Test-ArenaSourceFaults (tools/Invoke-ArenaSourceChecks.ps1): a copy of one
#    production file with one seam broken, compiled in place of the original (or, for the runner, read through
#    ARENA_LOG_ARCHIVE_RUNNER_SOURCE); each must fail on the check named in Failure. A mutant that does not compile is
#    never a kill.
# Every build passes the no-deploy properties, so nothing here can reach D:\SPT41.
param()
$ErrorActionPreference = 'Stop'
if (Test-Path variable:PSNativeCommandUseErrorActionPreference) { $PSNativeCommandUseErrorActionPreference = $false }
. (Join-Path $PSScriptRoot '..\Invoke-ArenaSourceChecks.ps1')
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$project = Join-Path $PSScriptRoot 'ArenaSessionLogArchiveChecks.csproj'
$noDeploy = Join-Path $repo 'tools\AirPitChecks\NoDeploy.targets'
$mustNotExist = Join-Path $repo 'artifacts\nodeploy\must-not-exist'
$archive = Join-Path $repo 'ArenaMode.Session\SessionLogArchive.cs'
$fileSystem = Join-Path $repo 'ArenaMode.Session\SessionFileSystem.cs'
$runner = Join-Path $repo 'ArenaMode.Session\HelperRunner.cs'

function New-ArchiveFault([string]$Name, $Find, $Replace, [string]$Failure) {
    @{ Name = $Name; Path = $archive; Property = 'LogArchiveSource'; Find = $Find; Replace = $Replace; Failure = $Failure }
}
function New-BuildFault([string]$Name, $Find, $Replace, [string]$Failure) {
    @{ Name = $Name; Path = $fileSystem; Property = 'FileSystemSource'; Find = $Find; Replace = $Replace; Failure = $Failure }
}

$archiveCall = '            result.LogArchive = HelperSessionLogArchive.Archive(root, nowUtc, HelperLogArchiveLimits.Default, detail);'
$prepareCall = "            PrepareTree(box, tree, binaries);`n"
$guards = "            if (!HelperOfflineSession.RequireClosedBeforeRebuild(root, source))`n                HelperRewardTransfer.RequireDrainedBeforeRebuild(root);`n"

$faults = @(
    # ---- the call in HelperServerTree.Build: there, after the rebuild guards, before PrepareTree
    (New-BuildFault 'archive-call-removed' $archiveCall '            result.LogArchive = new HelperLogArchiveResult();' 'build-archives-before-rebuild'),
    (New-BuildFault 'archive-after-prepare' @($prepareCall, $archiveCall) @('', ($prepareCall + $archiveCall)) 'build-archives-before-rebuild'),
    (New-BuildFault 'archive-before-guards' @($guards, $prepareCall) @('', ($guards + $prepareCall)) 'build-refused-rebuild-archives-nothing'),
    (New-BuildFault 'report-throws' '                // A log line is not worth a failed session.' '                throw;' 'build-goes-on-when-archive-fails'),
    (New-BuildFault 'move-takes-links' `
        ' || (attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)' ')' 'move-refuses-links-and-overwrite'),
    (New-BuildFault 'move-without-destination-check' `
        "if (HelperFileSystem.PathExists(to)) throw new HelperException(`"refusing to move '`" + from + `"' onto '`" + to + `"': the destination exists`");" `
        '' 'move-refuses-links-and-overwrite'),
    @{ Name = 'runner-drops-warning'; Path = $runner; Environment = 'ARENA_LOG_ARCHIVE_RUNNER_SOURCE'
       Find = 'created, Info, offline, _log.Debug, _log.Warn);'; Replace = 'created, Info, offline, _log.Debug);'
       Failure = 'runner-passes-warning-channel' },

    # ---- best effort
    (New-ArchiveFault 'archive-throws' '                result.Problems.Add(ex.Message);' '                throw;' 'never-throws'),
    (New-ArchiveFault 'retries-on-locked' ' { RetryAttempts = 1, RetryDelayMilliseconds = 0 }' '' 'no-retry-on-locked-file'),
    (New-ArchiveFault 'collect-ignores-budget' `
        "                    if (elapsed() > limits.TimeBudget)`n                    {`n                        result.Skipped.Add(relative + `" (time budget of `"" `
        "                    if (false)`n                    {`n                        result.Skipped.Add(relative + `" (time budget of `"" 'time-budget-before-collect'),
    (New-ArchiveFault 'move-ignores-budget' `
        "                if (elapsed() > limits.TimeBudget)`n                {`n                    for (int rest" `
        "                if (false)`n                {`n                    for (int rest" 'time-budget-mid-archive'),
    (New-ArchiveFault 'prune-ignores-budget' `
        "            if (elapsed() > limits.TimeBudget)`n            {`n                detail(" `
        "            if (false)`n            {`n                detail(" 'time-budget-mid-archive'),
    (New-ArchiveFault 'prune-loop-ignores-budget' `
        "                if (elapsed() > limits.TimeBudget)`n                {`n                    result.Skipped.Add(ArchiveFolderName" `
        "                if (false)`n                {`n                    result.Skipped.Add(ArchiveFolderName" 'time-budget-while-pruning'),
    (New-ArchiveFault 'file-catch-narrowed' `
        "                catch (Exception ex)`n                {`n                    // One file:" `
        "                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)`n                {`n                    // One file:" `
        'one-failing-file-skips-only-itself'),
    (New-ArchiveFault 'collect-catch-removed' `
        '                result.Skipped.Add(relative + " (could not be read: " + ex.Message.Trim() + ")");' '                throw;' `
        'unreadable-folder-skips-only-itself'),
    (New-ArchiveFault 'mods-listing-catch-removed' `
        "                        result.Skipped.Add(modsRelative + `" (could not be read: `" + ex.Message.Trim() + `")`");`n                        modFolders = new List<string>();" `
        '                        throw;' 'unreadable-folder-skips-only-itself'),
    (New-ArchiveFault 'prune-catch-removed' `
        '                    result.Skipped.Add(ArchiveFolderName + "\\" + Path.GetFileName(other.Key) + " (an old archive that could not be pruned: " + ex.Message.Trim() + ")");' `
        '                    throw;' 'locked-old-archive-skips-only-itself'),

    # ---- what is taken, and from where to where
    (New-ArchiveFault 'profiles-in-scope' `
        'Collect(Path.Combine(user, HelperLayout.LogsFolder), HelperLayout.UserFolder + "\\" + HelperLayout.LogsFolder, 0,' `
        'Collect(user, HelperLayout.UserFolder, 0,' 'takes-nothing-but-logs'),
    (New-ArchiveFault 'folder-link-entered' `
        "                if (HelperPathSafety.IsReparsePoint(attributes))`n                {`n                    result.Skipped.Add(relative + `" (a link, not entered)`");" `
        "                if (false)`n                {`n                    result.Skipped.Add(relative + `" (a link, not entered)`");" 'links-never-entered'),
    (New-ArchiveFault 'file-link-listed' `
        "                    if (HelperPathSafety.IsReparsePoint(entry.Attributes))`n                    {`n                        result.Skipped.Add(entryRelative" `
        "                    if (false)`n                    {`n                        result.Skipped.Add(entryRelative" 'links-never-entered'),
    (New-ArchiveFault 'offline-marker-time-unread' `
        "{ `"yyyy-MM-dd'T'HH:mm:ss'Z'`", `"yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'`" }" "{ `"yyyy-MM-dd'T'HH:mm:ss'Z'`" }" `
        'copies-of-installation-logs-left-out'),
    (New-ArchiveFault 'clock-back-drops-logs' ' && sessionStartUtc <= nowUtc)' ')' 'copies-of-installation-logs-left-out'),
    (New-ArchiveFault 'installation-copies-archived' `
        '                int copies = files.RemoveAll(delegate (LogFile file) { return file.LastWriteUtc < sessionStartUtc; });' `
        '                int copies = 0;' 'copies-of-installation-logs-left-out'),
    (New-ArchiveFault 'mod-link-entered' '                        if (!IsPlainFolder(mod))' '                        if (false)' 'links-never-entered'),
    (New-ArchiveFault 'archive-inside-tree' 'return Path.Combine(runtimeRoot, ArchiveFolderName);' `
        'return Path.Combine(HelperServerTree.GetTreePath(runtimeRoot), ArchiveFolderName);' 'archive-outside-tree'),
    (New-ArchiveFault 'no-file-cap' 'if (file.Length > limits.MaxFileBytes)' 'if (false)' 'per-file-cap'),
    (New-ArchiveFault 'default-file-cap' 'new HelperLogArchiveLimits(32L * 1024 * 1024,' 'new HelperLogArchiveLimits(64L * 1024 * 1024,' 'default-limits'),
    (New-ArchiveFault 'no-archive-budget' 'if (result.BytesArchived + file.Length > limits.MaxTotalBytes)' 'if (false)' 'archive-budget-newest-first'),
    (New-ArchiveFault 'oldest-first' 'int byTime = b.LastWriteUtc.CompareTo(a.LastWriteUtc);' 'int byTime = a.LastWriteUtc.CompareTo(b.LastWriteUtc);' 'archive-budget-newest-first'),
    (New-ArchiveFault 'empty-archive-kept' "                box.DeleteTree(archive);`n                result.ArchivePath = null;" `
        '                result.ArchivePath = null;' 'all-skipped-leaves-no-empty-archive'),

    # ---- retention
    (New-ArchiveFault 'no-count-retention' '                    if (count >= limits.MaxArchives)' '                    if (false)' 'retention-count'),
    (New-ArchiveFault 'no-size-retention' 'if (kept + size <= limits.MaxTotalBytes)' 'if (true)' 'retention-size'),
    (New-ArchiveFault 'gap-in-retention' "                            continue;`n                        }`n`n                        full = true;" `
        "                            continue;`n                        }`n" 'retention-size'),
    (New-ArchiveFault 'unmeasured-not-counted' `
        "                            count++;`n                            result.Skipped.Add(ArchiveFolderName" `
        "                            result.Skipped.Add(ArchiveFolderName" 'unmeasurable-old-archive-counted'),
    (New-ArchiveFault 'leading-zero-suffix' " || name.Length < 18 || name[17] == '0') return false;" " || name.Length < 18) return false;" 'stamp-names'),
    (New-ArchiveFault 'prune-foreign-folders' 'if (!TryParseArchiveName(name, out suffix) || !IsPlainFolder(folder)) continue;' `
        'if (!TryParseArchiveName(name, out suffix) && false || !IsPlainFolder(folder)) continue;' 'foreign-folders-kept'),
    (New-ArchiveFault 'current-not-protected' "                if (string.Equals(folder, current, StringComparison.OrdinalIgnoreCase)) continue;`n" '' `
        'current-archive-kept-under-clock-skew'),
    (New-ArchiveFault 'future-stamps-kept-first' '                if (leftAhead != rightAhead) return leftAhead ? 1 : -1;' '' 'current-archive-kept-under-clock-skew')
)

$hashes = @{}
foreach ($path in @($archive, $fileSystem, $runner)) { $hashes[$path] = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash }
Test-ArenaSourceFaults $project 'ARENA_SESSION_LOG_ARCHIVE_CHECKS PASS' @("-p:CustomAfterMicrosoftCommonTargets=$noDeploy", "-p:SPTUserMods=$mustNotExist") `
    $faults -RequireSingleSite -FailureMarker 'ARENA_SESSION_LOG_ARCHIVE_CHECKS FAIL'
foreach ($path in $hashes.Keys) {
    if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $hashes[$path]) { throw "Production source changed during verification: $path" }
}
Write-Output "ARENA_SESSION_LOG_ARCHIVE_VERIFIED faults=$($faults.Count)"
