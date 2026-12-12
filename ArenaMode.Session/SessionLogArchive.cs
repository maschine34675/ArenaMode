// The log archive of the Arena session helper (docs/ARENA-SESSION-20261021.md, section 6, step 3, "Log archive").
//
// Every `enter` rebuilds the private server tree and PrepareTree deletes everything in it except the server binaries,
// the arena server's logs included. `leave` keeps the tree, so the logs of a session lived exactly until the next enter:
// on 2026-12-11 a bot carrying a weapon without a magazine could not be traced back because the server log and the APBS
// record of that match were gone. So right before PrepareTree the helper moves the log files of the old tree to
// <session root>\logs\<UTC stamp>\, outside the tree it rebuilds, and keeps only the newest few archives there.
//
// Best effort by design: nothing here may stop or noticeably delay the session build. Archive never throws, moves
// (renames on one volume) instead of copying, does not retry a locked file and stops taking files at a time budget; a
// file, folder or old archive it cannot handle is skipped and the rest goes on. What it does not take is left to
// PrepareTree (which deletes it, as before) and reported for one Warning line of helper.log.
//
// Linked source like SessionFileSystem.cs: compiled into maschine-ArenaMode.Session.exe (net472) and, through a Compile
// Include with Link, into ArenaMode.Tests and the offline checks (net10.0). C# 7.3 syntax, BCL only.
#pragma warning disable CS8600, CS8601, CS8602, CS8603, CS8604, CS8618, CS8625

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using ArenaMode.Shared.Session;

namespace ArenaMode.SessionHelper
{
    /// <summary>The bounds of <see cref="HelperSessionLogArchive"/>; <see cref="Default"/> is what the helper uses.</summary>
    public sealed class HelperLogArchiveLimits
    {
        /// <summary>
        /// 32 MB per file, 100 MB per archive and for all archives together, 10 archives, 2 s. SPT's shipped logger
        /// rolls its files at 10 MB (server) and 25 MB (requests), so a file above 32 MB is not an ordinary log.
        /// </summary>
        public static readonly HelperLogArchiveLimits Default =
            new HelperLogArchiveLimits(32L * 1024 * 1024, 100L * 1024 * 1024, 10, TimeSpan.FromSeconds(2));

        public HelperLogArchiveLimits(long maxFileBytes, long maxTotalBytes, int maxArchives, TimeSpan timeBudget)
        {
            if (maxFileBytes < 0 || maxTotalBytes < 0 || maxArchives < 1 || timeBudget < TimeSpan.Zero)
                throw new ArgumentException("log archive limits must not be negative and must keep at least one archive");
            MaxFileBytes = maxFileBytes;
            MaxTotalBytes = maxTotalBytes;
            MaxArchives = maxArchives;
            TimeBudget = timeBudget;
        }

        /// <summary>A larger file stays in the tree (and is deleted with it).</summary>
        public long MaxFileBytes { get; private set; }

        /// <summary>The most one archive takes in, and the most all archives keep together (the newest one always stays).</summary>
        public long MaxTotalBytes { get; private set; }

        /// <summary>The most archives kept, the new one included.</summary>
        public int MaxArchives { get; private set; }

        /// <summary>
        /// Once this much time has passed the archive looks at no further entry, takes no further file and removes no
        /// further old archive. A single move or delete that the file system holds up is not cut short.
        /// </summary>
        public TimeSpan TimeBudget { get; private set; }
    }

    /// <summary>What <see cref="HelperSessionLogArchive.Archive"/> did.</summary>
    public sealed class HelperLogArchiveResult
    {
        public HelperLogArchiveResult()
        {
            Skipped = new List<string>();
            Problems = new List<string>();
        }

        /// <summary>The archive folder made by this run; null when there was nothing to archive or it could not be made.</summary>
        public string ArchivePath { get; set; }

        public int FilesArchived { get; set; }

        public long BytesArchived { get; set; }

        /// <summary>
        /// Files left out because they are older than the old tree's session (the marker's <c>createdUtc</c>): the build's
        /// unchanged copies of the installation's mod logs, not written by the arena server. Not a reason for a Warning.
        /// </summary>
        public int CopiesLeftOut { get; set; }

        /// <summary>Older archives removed by the retention rule.</summary>
        public int ArchivesRemoved { get; set; }

        /// <summary>One entry per file, folder, link or old archive left behind: <c>&lt;path&gt; (reason)</c>.</summary>
        public List<string> Skipped { get; private set; }

        /// <summary>Failures that ended the archive early (a refused archive folder, an unusable root); the build goes on.</summary>
        public List<string> Problems { get; private set; }

        /// <summary>True when something was left behind or went wrong: the runner logs one Warning then.</summary>
        public bool Incomplete
        {
            get { return Skipped.Count > 0 || Problems.Count > 0; }
        }
    }

    /// <summary>
    /// Moves the log files of the old server tree into <c>&lt;session root&gt;\logs\&lt;UTC stamp&gt;\</c> before the tree is
    /// rebuilt, and keeps only the newest archives there. Exactly two kinds of folder are taken, with their path below
    /// the tree kept: <c>user\logs\**</c> (the arena server's own loggers write there, section 6, step 3) and
    /// <c>user\mods\&lt;mod&gt;\logs\**</c> of every server mod copy (APBS writes <c>pmc_generation.json</c> there). Nothing
    /// else of the tree is read except the marker's <c>createdUtc</c>, so neither the profile copy (<c>user\profiles</c>) nor
    /// the reward records are ever touched. Links are never entered or moved; every move and delete goes through a
    /// <see cref="HelperSandbox"/> bound to the session root.
    /// </summary>
    public static class HelperSessionLogArchive
    {
        /// <summary>The archive folder below the session root, beside the tree (<c>server</c>), never inside it.</summary>
        public const string ArchiveFolderName = "logs";

        /// <summary>The name of an archive folder: the UTC time it was made, <c>20261211T183005Z</c> (a <c>-2</c>, <c>-3</c> ... suffix within one second).</summary>
        public const string StampFormat = "yyyyMMdd'T'HHmmss'Z'";

        // Deep enough for any logger's own sub-folders; a deeper folder is left behind and reported.
        private const int MaxDepth = 8;

        // An archive holds user\mods\<mod>\logs (four levels) plus what Collect takes below it (MaxDepth + 1 levels).
        private const int MaxArchiveDepth = 32;

        // The marker is a few hundred bytes; a larger file is not read.
        private const long MaxMarkerBytes = 64 * 1024;

        private static readonly string[] MarkerTimeFormats = { "yyyy-MM-dd'T'HH:mm:ss'Z'", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'" };

        public static string GetArchiveRoot(string runtimeRoot)
        {
            return Path.Combine(runtimeRoot, ArchiveFolderName);
        }

        /// <summary>Archives the logs of the tree below <paramref name="runtimeRoot"/>. Never throws.</summary>
        public static HelperLogArchiveResult Archive(string runtimeRoot, DateTime nowUtc, HelperLogArchiveLimits limits, Action<string> detail)
        {
            Stopwatch clock = Stopwatch.StartNew();
            return Archive(runtimeRoot, nowUtc, limits, detail, delegate { return clock.Elapsed; }, null);
        }

        /// <summary>
        /// As above with the clock and <paramref name="hooks"/> as seams (tests: a hook that throws makes that one listing
        /// or move fail, as an unreadable folder or a vanished file would). Null hooks in the helper.
        /// </summary>
        internal static HelperLogArchiveResult Archive(string runtimeRoot, DateTime nowUtc, HelperLogArchiveLimits limits, Action<string> detail,
            Func<TimeSpan> elapsed, Hooks hooks)
        {
            var result = new HelperLogArchiveResult();
            try
            {
                ArchiveCore(runtimeRoot, nowUtc, limits ?? HelperLogArchiveLimits.Default, detail ?? (message => { }), elapsed, hooks ?? new Hooks(), result);
            }
            catch (Exception ex)
            {
                // Best effort: whatever went wrong, the session is built as before and PrepareTree deletes what is left.
                result.Problems.Add(ex.Message);
            }

            return result;
        }

        /// <summary>True for a folder name this archive makes (<see cref="StampFormat"/>, optionally <c>-&lt;n&gt;</c>); only those are ever removed.</summary>
        public static bool IsArchiveName(string name)
        {
            int suffix;
            return TryParseArchiveName(name, out suffix);
        }

        private static void ArchiveCore(string runtimeRoot, DateTime nowUtc, HelperLogArchiveLimits limits, Action<string> detail,
            Func<TimeSpan> elapsed, Hooks hooks, HelperLogArchiveResult result)
        {
            string root;
            if (!HelperPathSafety.TryNormalize(runtimeRoot, out root)) throw new HelperException("the session root is not usable: " + runtimeRoot);

            // No retries: a locked log is left to the rebuild instead of holding the session up for seconds.
            var box = new HelperSandbox(root, detail, detail) { RetryAttempts = 1, RetryDelayMilliseconds = 0 };
            string tree = HelperServerTree.GetTreePath(root);
            if (!IsPlainFolder(tree)) return;
            box.RequireClean(Path.Combine(tree, HelperLayout.UserFolder));

            var files = new List<LogFile>();
            string user = Path.Combine(tree, HelperLayout.UserFolder);
            if (IsPlainFolder(user))
            {
                Collect(Path.Combine(user, HelperLayout.LogsFolder), HelperLayout.UserFolder + "\\" + HelperLayout.LogsFolder, 0, files, result, elapsed, limits, hooks);

                string mods = Path.Combine(user, HelperLayout.ModsFolder);
                string modsRelative = HelperLayout.UserFolder + "\\" + HelperLayout.ModsFolder;
                if (IsPlainFolder(mods))
                {
                    List<string> modFolders;
                    try
                    {
                        if (hooks.BeforeList != null) hooks.BeforeList(mods);
                        modFolders = new List<string>(Directory.GetDirectories(mods));
                    }
                    catch (Exception ex)
                    {
                        result.Skipped.Add(modsRelative + " (could not be read: " + ex.Message.Trim() + ")");
                        modFolders = new List<string>();
                    }

                    modFolders.Sort(StringComparer.OrdinalIgnoreCase);
                    foreach (string mod in modFolders)
                    {
                        string relative = modsRelative + "\\" + Path.GetFileName(mod);
                        if (!IsPlainFolder(mod))
                        {
                            // The build copies every mod into a real folder (CopyModDirectory); a link here is foreign. It is
                            // not even looked into to see whether it has a logs folder.
                            result.Skipped.Add(relative + " (a link, not entered)");
                            continue;
                        }

                        Collect(Path.Combine(mod, HelperLayout.LogsFolder), relative + "\\" + HelperLayout.LogsFolder, 0, files, result, elapsed, limits, hooks);
                    }
                }
            }

            // The build copies each mod's logs folder from the installation, keeping the timestamps; a file last written
            // before the old tree's session began is such a copy, not something the arena server wrote. Without a
            // readable marker (a build that failed early, an older helper's tree), or with one from a clock that is now
            // behind it, nothing is left out: a real log is never dropped for a copy.
            DateTime sessionStartUtc;
            if (TryReadSessionStart(tree, out sessionStartUtc) && sessionStartUtc <= nowUtc)
            {
                int copies = files.RemoveAll(delegate (LogFile file) { return file.LastWriteUtc < sessionStartUtc; });
                result.CopiesLeftOut = copies;
            }

            if (files.Count == 0) return;

            // Newest first: when a bound cuts the archive short, older files are the ones left behind (a smaller, older
            // file that still fits is taken).
            files.Sort(delegate (LogFile a, LogFile b)
            {
                int byTime = b.LastWriteUtc.CompareTo(a.LastWriteUtc);
                return byTime != 0 ? byTime : string.CompareOrdinal(a.Relative, b.Relative);
            });

            string archiveRoot = GetArchiveRoot(root);
            string archive = NewArchivePath(archiveRoot, nowUtc);
            box.CreateDirectory(archive);
            result.ArchivePath = archive;

            for (int i = 0; i < files.Count; i++)
            {
                LogFile file = files[i];
                if (elapsed() > limits.TimeBudget)
                {
                    for (int rest = i; rest < files.Count; rest++) result.Skipped.Add(files[rest].Relative + " (time budget of " + Seconds(limits.TimeBudget) + " used up)");
                    break;
                }

                if (file.Length > limits.MaxFileBytes)
                {
                    result.Skipped.Add(file.Relative + " (" + Megabytes(file.Length) + ", larger than " + Megabytes(limits.MaxFileBytes) + " per file)");
                    continue;
                }

                if (result.BytesArchived + file.Length > limits.MaxTotalBytes)
                {
                    result.Skipped.Add(file.Relative + " (" + Megabytes(file.Length) + ", the archive is full at " + Megabytes(limits.MaxTotalBytes) + ")");
                    continue;
                }

                try
                {
                    if (hooks.BeforeMove != null) hooks.BeforeMove(file.Source);
                    box.MoveFile(file.Source, Path.Combine(archive, file.Relative));
                }
                catch (Exception ex)
                {
                    // One file: held by another process, gone or replaced since it was listed (the sandbox refuses), a path
                    // the file system will not take in the archive. The rebuild meets it too and decides; the archive goes on.
                    result.Skipped.Add(file.Relative + " (" + ex.Message.Trim() + ")");
                    continue;
                }

                result.FilesArchived++;
                result.BytesArchived += file.Length;
            }

            if (result.FilesArchived == 0)
            {
                // Nothing came in (every file too large or locked): an empty archive would only push an older one out.
                box.DeleteTree(archive);
                result.ArchivePath = null;
                return;
            }

            if (elapsed() > limits.TimeBudget)
            {
                detail("log archive: the time budget is used up; older archives are pruned at the next enter");
                return;
            }

            Prune(box, archiveRoot, archive, nowUtc, limits, elapsed, hooks, result);
        }

        // Every plain file below folder, links reported and never entered (the folder itself included). A folder that
        // cannot be read, or the time budget running out, leaves the rest of that folder behind and is reported.
        private static void Collect(string folder, string relative, int depth, List<LogFile> files, HelperLogArchiveResult result,
            Func<TimeSpan> elapsed, HelperLogArchiveLimits limits, Hooks hooks)
        {
            try
            {
                FileAttributes attributes;
                if (!HelperFileSystem.TryGetAttributes(folder, out attributes)) return;
                if (HelperPathSafety.IsReparsePoint(attributes))
                {
                    result.Skipped.Add(relative + " (a link, not entered)");
                    return;
                }

                if ((attributes & FileAttributes.Directory) == 0) return;
                if (depth > MaxDepth)
                {
                    result.Skipped.Add(relative + " (deeper than " + MaxDepth + " folders)");
                    return;
                }

                if (hooks.BeforeList != null) hooks.BeforeList(folder);
                foreach (FileSystemInfo entry in new DirectoryInfo(folder).EnumerateFileSystemInfos())
                {
                    if (elapsed() > limits.TimeBudget)
                    {
                        result.Skipped.Add(relative + " (time budget of " + Seconds(limits.TimeBudget) + " used up before all of it was listed)");
                        return;
                    }

                    string entryRelative = relative + "\\" + entry.Name;
                    if ((entry.Attributes & FileAttributes.Directory) != 0)
                    {
                        // A junction or folder link is refused at the top of Collect, like the logs folder itself.
                        Collect(entry.FullName, entryRelative, depth + 1, files, result, elapsed, limits, hooks);
                        continue;
                    }

                    if (HelperPathSafety.IsReparsePoint(entry.Attributes))
                    {
                        result.Skipped.Add(entryRelative + " (a link, not entered)");
                        continue;
                    }

                    var info = (FileInfo)entry;
                    files.Add(new LogFile { Source = info.FullName, Relative = entryRelative, Length = info.Length, LastWriteUtc = info.LastWriteTimeUtc });
                }
            }
            catch (Exception ex)
            {
                // An unreadable folder (access denied, a path the file system will not take) costs only itself.
                result.Skipped.Add(relative + " (could not be read: " + ex.Message.Trim() + ")");
            }
        }

        // Keeps the new archive and then the newest others while both bounds hold; removes the rest. Only folders whose
        // name this archive makes are counted or removed: anything else in the archive folder is left as it is. An old
        // archive that cannot be measured or removed is reported and kept; the rest goes on.
        private static void Prune(HelperSandbox box, string archiveRoot, string current, DateTime nowUtc, HelperLogArchiveLimits limits,
            Func<TimeSpan> elapsed, Hooks hooks, HelperLogArchiveResult result)
        {
            string nowStamp = nowUtc.ToString(StampFormat, CultureInfo.InvariantCulture);
            var others = new List<KeyValuePair<string, int>>();
            foreach (string folder in Directory.GetDirectories(archiveRoot))
            {
                string name = Path.GetFileName(folder);
                int suffix;
                if (!TryParseArchiveName(name, out suffix) || !IsPlainFolder(folder)) continue;
                if (string.Equals(folder, current, StringComparison.OrdinalIgnoreCase)) continue;
                others.Add(new KeyValuePair<string, int>(folder, suffix));
            }

            // Newest first: the stamp, then the suffix (a later archive of the same second has the larger one). A stamp
            // later than now (made while the clock was ahead) counts as oldest, so such archives cannot crowd out the
            // sessions before this one.
            others.Sort(delegate (KeyValuePair<string, int> a, KeyValuePair<string, int> b)
            {
                string left = Path.GetFileName(a.Key).Substring(0, 16);
                string right = Path.GetFileName(b.Key).Substring(0, 16);
                bool leftAhead = string.CompareOrdinal(left, nowStamp) > 0;
                bool rightAhead = string.CompareOrdinal(right, nowStamp) > 0;
                if (leftAhead != rightAhead) return leftAhead ? 1 : -1;
                int byStamp = string.CompareOrdinal(right, left);
                return byStamp != 0 ? byStamp : b.Value.CompareTo(a.Value);
            });

            // Once one archive does not fit, it and every older one go: what is kept is always the newest run of sessions,
            // never a gap with a small, older archive behind it.
            // The new archive holds exactly what was moved into it.
            long kept = result.BytesArchived;
            int count = 1;
            bool full = false;
            foreach (KeyValuePair<string, int> other in others)
            {
                if (elapsed() > limits.TimeBudget)
                {
                    result.Skipped.Add(ArchiveFolderName + "\\" + Path.GetFileName(other.Key) + " and older archives (time budget of "
                        + Seconds(limits.TimeBudget) + " used up before pruning ended)");
                    return;
                }

                if (!full)
                {
                    if (count >= limits.MaxArchives)
                    {
                        full = true;
                    }
                    else
                    {
                        long size;
                        try
                        {
                            size = FolderBytes(other.Key, 0, hooks);
                        }
                        catch (Exception ex)
                        {
                            // Kept and counted with an unknown size: the count bound still holds, and the archives after it
                            // are judged as they would be with it measured.
                            count++;
                            result.Skipped.Add(ArchiveFolderName + "\\" + Path.GetFileName(other.Key) + " (an old archive that could not be measured: " + ex.Message.Trim() + ")");
                            continue;
                        }

                        if (kept + size <= limits.MaxTotalBytes)
                        {
                            kept += size;
                            count++;
                            continue;
                        }

                        full = true;
                    }
                }

                try
                {
                    box.DeleteTree(other.Key);
                    result.ArchivesRemoved++;
                }
                catch (Exception ex)
                {
                    result.Skipped.Add(ArchiveFolderName + "\\" + Path.GetFileName(other.Key) + " (an old archive that could not be pruned: " + ex.Message.Trim() + ")");
                }
            }
        }

        private static long FolderBytes(string folder, int depth, Hooks hooks)
        {
            if (depth > MaxArchiveDepth) return 0;
            if (hooks.BeforeList != null) hooks.BeforeList(folder);
            long total = 0;
            foreach (FileSystemInfo entry in new DirectoryInfo(folder).EnumerateFileSystemInfos())
            {
                if (HelperPathSafety.IsReparsePoint(entry.Attributes)) continue;
                if ((entry.Attributes & FileAttributes.Directory) != 0) total += FolderBytes(entry.FullName, depth + 1, hooks);
                else total += ((FileInfo)entry).Length;
            }

            return total;
        }

        // The marker's createdUtc: the time the enter that built the old tree began, before it copied anything. False when
        // there is no plain, readable marker with that member. HelperMarker.Create writes whole seconds; an offline session's
        // marker carries HelperOfflineSession.MarkerTime, the round-trip form with seven fraction digits.
        private static bool TryReadSessionStart(string tree, out DateTime startUtc)
        {
            startUtc = DateTime.MinValue;
            try
            {
                string path = Path.Combine(tree, ArenaSessionContract.MarkerFileName);
                FileAttributes attributes;
                if (!HelperFileSystem.TryGetAttributes(path, out attributes)) return false;
                if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0 || new FileInfo(path).Length > MaxMarkerBytes) return false;
                HelperMarker marker;
                string error;
                if (!HelperMarker.TryParse(HelperFileSystem.ReadAllTextShared(path), out marker, out error) || marker.CreatedUtc == null) return false;
                return DateTime.TryParseExact(marker.CreatedUtc, MarkerTimeFormats, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out startUtc);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static string NewArchivePath(string archiveRoot, DateTime nowUtc)
        {
            string stamp = nowUtc.ToString(StampFormat, CultureInfo.InvariantCulture);
            string path = Path.Combine(archiveRoot, stamp);
            for (int suffix = 2; HelperFileSystem.PathExists(path); suffix++)
            {
                path = Path.Combine(archiveRoot, stamp + "-" + suffix.ToString(CultureInfo.InvariantCulture));
            }

            return path;
        }

        private static bool TryParseArchiveName(string name, out int suffix)
        {
            suffix = 1;
            if (name == null || name.Length < 16) return false;
            DateTime parsed;
            if (!DateTime.TryParseExact(name.Substring(0, 16), StampFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed)) return false;
            if (name.Length == 16) return true;
            if (name[16] != '-' || name.Length > 26 || name.Length < 18 || name[17] == '0') return false;
            for (int i = 17; i < name.Length; i++)
            {
                if (name[i] < '0' || name[i] > '9') return false;
            }

            return name.Length > 17 && int.TryParse(name.Substring(17), NumberStyles.None, CultureInfo.InvariantCulture, out suffix) && suffix >= 2;
        }

        private static bool IsPlainFolder(string path)
        {
            FileAttributes attributes;
            return HelperFileSystem.TryGetAttributes(path, out attributes)
                && (attributes & FileAttributes.Directory) != 0 && !HelperPathSafety.IsReparsePoint(attributes);
        }

        internal static string Megabytes(long bytes)
        {
            return (bytes / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
        }

        private static string Seconds(TimeSpan span)
        {
            return span.TotalSeconds.ToString("0.#", CultureInfo.InvariantCulture) + " s";
        }

        /// <summary>Test seams; both null in the helper.</summary>
        internal sealed class Hooks
        {
            /// <summary>Called with a folder right before it is listed (to collect logs, or to measure an old archive).</summary>
            public Action<string> BeforeList;

            /// <summary>Called with the source of a file right before it is moved.</summary>
            public Action<string> BeforeMove;
        }

        private sealed class LogFile
        {
            public string Source;
            public string Relative;
            public long Length;
            public DateTime LastWriteUtc;
        }
    }
}
