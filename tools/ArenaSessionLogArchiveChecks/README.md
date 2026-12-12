# Arena session log archive checks

Offline checks of the session helper's log archive (`docs/ARENA-SESSION-20261021.md`, section 6, step 3, "Log
archive"): before an `enter` rebuilds the private server tree, `HelperServerTree.Build` moves the old tree's
`user\logs\**` and `user\mods\<mod>\logs\**` to `<session root>\logs\<UTC stamp>\` and keeps only the newest archives.

```powershell
pwsh -File tools/ArenaSessionLogArchiveChecks/Verify.ps1
```

`Verify.ps1` builds with the no-deploy properties, runs the checks against the production sources, then the fault
controls through `Test-ArenaSourceFaults` (`tools/Invoke-ArenaSourceChecks.ps1`): each copies one production file with
one seam broken and must fail on its named check. Every check works in a fresh folder below `%TEMP%`; nothing of a game
installation or of the real session root (`%LOCALAPPDATA%\maschine-ArenaMode\session`) is read or written.

What is compiled unchanged from production:

- `ArenaMode.Session/SessionLogArchive.cs` (`HelperSessionLogArchive`, `HelperLogArchiveLimits`, `HelperLogArchiveResult`):
  what is taken (`user\logs` and each mod copy's `logs` folder, nothing else, so never `user\profiles`; unchanged copies
  of the installation's mod logs, older than the marker's `createdUtc`, left out), links never entered, the bounds (32 MB
  per file, 100 MB per archive, newest files first; the marker read in both its forms, and ignored when it is ahead of
  now), retention (10 archives and 100 MB, the new archive always kept, no gap, folders with other names left alone,
  stamps from a clock that was ahead counted as oldest, an old archive that cannot be measured kept and counted), the
  time budget while
  listing, moving and pruning, no retries on a locked file, one failing file, folder or old archive costing only itself
  (a vanished file, an unreadable folder or mods folder, a locked old archive), never throwing. Small limits, a clock
  seam and two test hooks (`HelperSessionLogArchive.Hooks`: before a folder is listed, before a file is moved) make the
  bounds and failures testable without large files or real access rules (.NET lists a folder whose ACL denies listing
  to an administrator, so a deny rule proves nothing here).
- `ArenaMode.Session/SessionFileSystem.cs`: `HelperSandbox.MoveFile` (no links, no overwrite, nothing outside the root) and
  the call in `HelperServerTree.Build`, through a small fake runtime: after the rebuild guards (a refused rebuild moves
  nothing), before `PrepareTree`, and a failing archive or a throwing log callback never stops the build.
- `ArenaMode.Session/HelperRunner.cs` is pinned by text: the runner hands `_log.Warn` to `Build`, so an incomplete
  archive is a Warning in `helper.log`.

The same seam is covered in `ArenaMode.Tests` (`ArenaSessionHelperTests`, "log archive"). `ArenaSessionHelperNet472Checks`
is not extended: the archive uses only `File.Move`, directory enumeration and the sandbox, which behave the same on .NET
Framework 4.7.2 and on .NET 10, while that harness exists for the socket and mutex APIs that do not.

Two parts run only where file symbolic links can be created (an elevated administrator or developer mode): a file link
inside `user\logs` is reported and not moved, and `HelperSandbox.MoveFile` refuses one. Without the privilege the program
prints a NOTE and skips those parts, and the fault `file-link-listed` (the per-file link test in the listing removed)
then survives, so `Verify.ps1` fails loudly instead of passing without that control; `move-takes-links` is also killed
by the junction case and does not depend on it.
