// Offline checks of the Arena session helper's log archive (docs/ARENA-SESSION-20261021.md, section 6, step 3, "Log
// archive"; ArenaMode.Session/SessionLogArchive.cs and its call in HelperServerTree.Build). Every check works in a fresh
// folder below %TEMP%; nothing of a game installation or of the real session root is read or written. Each check prints
// "PASS <name>" or "FAIL: <name>: <reason>"; Verify.ps1 requires each mutant to fail on the check named for it.
using System.Text;
using ArenaMode.SessionHelper;
using ArenaMode.Shared.Session;

static class Program
{
    private const string Token = "ARENA_SESSION_LOG_ARCHIVE_CHECKS";
    private const string ProfileId = "0123456789abcdef01234567";
    private static readonly DateTime Now = new DateTime(2026, 12, 11, 18, 30, 5, DateTimeKind.Utc);
    private static readonly string NowStamp = "20261211T183005Z";
    private static readonly HelperLogArchiveLimits Roomy = new HelperLogArchiveLimits(1024 * 1024, 10 * 1024 * 1024, 10, TimeSpan.FromMinutes(5));
    private static int assertions;
    private static readonly List<string> failures = new();

    static int Main()
    {
        Check("default-limits", _ =>
        {
            var limits = HelperLogArchiveLimits.Default;
            Equal(32L * 1024 * 1024, limits.MaxFileBytes);
            Equal(100L * 1024 * 1024, limits.MaxTotalBytes);
            Equal(10, limits.MaxArchives);
            Equal(TimeSpan.FromSeconds(2), limits.TimeBudget);
            Equal("logs", HelperSessionLogArchive.ArchiveFolderName);
        });

        Check("stamp-names", _ =>
        {
            Equal(true, HelperSessionLogArchive.IsArchiveName(NowStamp));
            Equal(true, HelperSessionLogArchive.IsArchiveName(NowStamp + "-2"));
            Equal(true, HelperSessionLogArchive.IsArchiveName(NowStamp + "-17"));
            Equal(false, HelperSessionLogArchive.IsArchiveName(NowStamp + "-1"));
            Equal(false, HelperSessionLogArchive.IsArchiveName(NowStamp + "-02"));
            Equal(false, HelperSessionLogArchive.IsArchiveName(NowStamp + "-"));
            Equal(false, HelperSessionLogArchive.IsArchiveName(NowStamp + "-x"));
            Equal(false, HelperSessionLogArchive.IsArchiveName("20261311T183005Z"));
            Equal(false, HelperSessionLogArchive.IsArchiveName("notes"));
            Equal(false, HelperSessionLogArchive.IsArchiveName(null));
        });

        Check("archive-outside-tree", f =>
        {
            Equal(Path.Combine(f.Root, "logs"), HelperSessionLogArchive.GetArchiveRoot(f.Root));
            f.Write(f.Tree, @"user\logs\spt\arena-spt.log", "server");
            var result = f.Archive(Roomy);
            Equal(Path.Combine(f.Root, "logs", NowStamp), result.ArchivePath);
            Equal(false, HelperPathSafety.IsSameOrUnder(result.ArchivePath, f.Tree));
        });

        Check("moves-server-and-mod-logs", f =>
        {
            f.Write(f.Tree, @"user\logs\spt\arena-spt-HOST-20261211.log", "server log");
            f.Write(f.Tree, @"user\logs\requests\arena-requests-HOST-20261211.log", "requests");
            f.Write(f.Tree, @"user\mods\acidphantasm-progressivebotsystem\logs\pmc_generation.json", "{\"apbs\":1}");
            f.Write(f.Tree, @"user\mods\acidphantasm-progressivebotsystem\logs\deeper\bots.json", "{\"deeper\":1}");
            f.Write(f.Tree, @"user\mods\SAIN\Logs\sain.log", "sain");
            var result = f.Archive(Roomy);
            Equal(5, result.FilesArchived);
            Equal((long)("server log".Length + "requests".Length + "{\"apbs\":1}".Length + "{\"deeper\":1}".Length + "sain".Length), result.BytesArchived);
            Equal(0, result.Skipped.Count);
            Equal(0, result.Problems.Count);
            string archive = result.ArchivePath;
            Equal("server log", Read(archive, @"user\logs\spt\arena-spt-HOST-20261211.log"));
            Equal("requests", Read(archive, @"user\logs\requests\arena-requests-HOST-20261211.log"));
            Equal("{\"apbs\":1}", Read(archive, @"user\mods\acidphantasm-progressivebotsystem\logs\pmc_generation.json"));
            Equal("{\"deeper\":1}", Read(archive, @"user\mods\acidphantasm-progressivebotsystem\logs\deeper\bots.json"));
            Equal("sain", Read(archive, @"user\mods\SAIN\logs\sain.log"));
            Equal(false, File.Exists(Path.Combine(f.Tree, @"user\logs\spt\arena-spt-HOST-20261211.log")));
            Equal(false, File.Exists(Path.Combine(f.Tree, @"user\mods\acidphantasm-progressivebotsystem\logs\pmc_generation.json")));
        });

        Check("takes-nothing-but-logs", f =>
        {
            string[] kept =
            {
                @"user\profiles\" + ProfileId + ".json", @"user\profiles\backups\2026-12-11\" + ProfileId + ".json",
                @"user\profileData\" + ProfileId + @"\pft.json", @"user\cache\bundleHashCache.json", @"user\certs\server.crt",
                @"user\mods\ArenaMode\config\kits.json", @"user\mods\ArenaMode\server.log", @"user\mods\ArenaMode\log\x.txt",
                @"user\arena-rewards-outbox-notes.txt", @"user\logs.txt", "arena-session.json", "SPT.Server.exe", @"logs\spt\root-level.log",
            };
            var stamps = new Dictionary<string, DateTime>();
            foreach (string path in kept)
            {
                f.Write(f.Tree, path, "keep " + path);
                File.SetLastWriteTimeUtc(Path.Combine(f.Tree, path), Now.AddDays(-3));
                stamps[path] = File.GetLastWriteTimeUtc(Path.Combine(f.Tree, path));
            }

            f.Write(f.Tree, @"user\logs\spt\arena.log", "log");
            var result = f.Archive(Roomy);
            Equal(1, result.FilesArchived);
            foreach (string path in kept)
            {
                Equal("keep " + path, Read(f.Tree, path));
                Equal(stamps[path], File.GetLastWriteTimeUtc(Path.Combine(f.Tree, path)));
            }

            var archived = Directory.GetFiles(result.ArchivePath, "*", SearchOption.AllDirectories)
                .Select(p => Path.GetRelativePath(result.ArchivePath, p)).ToList();
            Equal(@"user\logs\spt\arena.log", string.Join("|", archived));
        });

        Check("links-never-entered", f =>
        {
            f.Write(f.Outside, @"linked-logs\outside.log", "outside");
            f.Write(f.Outside, @"linked-mod\logs\outside-mod.log", "outside mod");
            f.Write(f.Outside, @"linked-mod-logs\outside-mod-logs.log", "outside mod logs");
            f.Write(f.Tree, @"user\logs\spt\own.log", "own");
            f.Write(f.Tree, @"user\mods\Plain\logs\own-mod.log", "own mod");
            Directory.CreateDirectory(Path.Combine(f.Tree, @"user\mods\LinkedLogs"));
            var box = new HelperSandbox(f.Root, _ => { });
            box.CreateJunction(Path.Combine(f.Tree, @"user\logs\linked"), Path.Combine(f.Outside, "linked-logs"));
            box.CreateJunction(Path.Combine(f.Tree, @"user\mods\LinkedMod"), Path.Combine(f.Outside, "linked-mod"));
            box.CreateJunction(Path.Combine(f.Tree, @"user\mods\LinkedLogs\logs"), Path.Combine(f.Outside, "linked-mod-logs"));
            bool fileLink = TryFileSymbolicLink(Path.Combine(f.Tree, @"user\logs\spt\link.log"), f.Write(f.Outside, "target.log", "target"));

            var result = f.Archive(Roomy);
            Equal(0, result.Problems.Count);
            Equal(2, result.FilesArchived);
            Contains(result.Skipped, @"user\logs\linked (a link, not entered)");
            Contains(result.Skipped, @"user\mods\LinkedMod (a link, not entered)");
            Contains(result.Skipped, @"user\mods\LinkedLogs\logs (a link, not entered)");
            if (fileLink) Contains(result.Skipped, @"user\logs\spt\link.log (a link, not entered)");
            Equal("outside", Read(f.Outside, @"linked-logs\outside.log"));
            Equal("outside mod", Read(f.Outside, @"linked-mod\logs\outside-mod.log"));
            Equal("outside mod logs", Read(f.Outside, @"linked-mod-logs\outside-mod-logs.log"));
            Equal("target", Read(f.Outside, "target.log"));
            Equal(false, Directory.Exists(Path.Combine(result.ArchivePath, @"user\logs\linked")));
            Equal(false, Directory.Exists(Path.Combine(result.ArchivePath, @"user\mods\LinkedMod")));
        });

        Check("per-file-cap", f =>
        {
            f.Write(f.Tree, @"user\logs\spt\small.log", new string('s', 10));
            f.Write(f.Tree, @"user\logs\spt\large.log", new string('l', 11));
            var result = f.Archive(new HelperLogArchiveLimits(10, 1000, 10, TimeSpan.FromMinutes(5)));
            Equal(1, result.FilesArchived);
            Equal(true, File.Exists(Path.Combine(result.ArchivePath, @"user\logs\spt\small.log")));
            Equal(false, File.Exists(Path.Combine(result.ArchivePath, @"user\logs\spt\large.log")));
            Equal(true, File.Exists(Path.Combine(f.Tree, @"user\logs\spt\large.log")));
            ContainsStart(result.Skipped, @"user\logs\spt\large.log (");
        });

        Check("archive-budget-newest-first", f =>
        {
            f.Write(f.Tree, @"user\logs\spt\old.log", new string('o', 10), Now.AddHours(-3));
            f.Write(f.Tree, @"user\logs\spt\middle.log", new string('m', 10), Now.AddHours(-2));
            f.Write(f.Tree, @"user\mods\APBS\logs\newest.json", new string('n', 10), Now.AddHours(-1));
            var result = f.Archive(new HelperLogArchiveLimits(100, 25, 10, TimeSpan.FromMinutes(5)));
            Equal(2, result.FilesArchived);
            Equal(20L, result.BytesArchived);
            Equal(true, File.Exists(Path.Combine(result.ArchivePath, @"user\mods\APBS\logs\newest.json")));
            Equal(true, File.Exists(Path.Combine(result.ArchivePath, @"user\logs\spt\middle.log")));
            Equal(false, File.Exists(Path.Combine(result.ArchivePath, @"user\logs\spt\old.log")));
            ContainsStart(result.Skipped, @"user\logs\spt\old.log (");
        });

        Check("retention-count", f =>
        {
            for (int i = 1; i <= 12; i++) f.Write(f.ArchiveRoot, Stamp(Now.AddDays(-i)) + @"\user\logs\spt\old.log", "x");
            f.Write(f.Tree, @"user\logs\spt\new.log", "new");
            var result = f.Archive(new HelperLogArchiveLimits(100, 1000, 3, TimeSpan.FromMinutes(5)));
            Equal(10, result.ArchivesRemoved);
            Equal(string.Join("|", new[] { NowStamp, Stamp(Now.AddDays(-1)), Stamp(Now.AddDays(-2)) }.OrderBy(s => s, StringComparer.Ordinal)),
                string.Join("|", f.Archives()));
        });

        Check("retention-size", f =>
        {
            f.Write(f.ArchiveRoot, Stamp(Now.AddDays(-1)) + @"\a.log", new string('a', 10));
            f.Write(f.ArchiveRoot, Stamp(Now.AddDays(-2)) + @"\b.log", new string('b', 10));
            f.Write(f.ArchiveRoot, Stamp(Now.AddDays(-3)) + @"\c.log", new string('c', 1));
            f.Write(f.Tree, @"user\logs\spt\new.log", new string('n', 10));
            var result = f.Archive(new HelperLogArchiveLimits(100, 25, 10, TimeSpan.FromMinutes(5)));
            // new (10) + day -1 (10) fit; day -2 (10) does not, and day -3 (1) goes with it: no gap in what is kept.
            Equal(2, result.ArchivesRemoved);
            Equal(Stamp(Now.AddDays(-1)) + "|" + NowStamp, string.Join("|", f.Archives()));
        });

        Check("foreign-folders-kept", f =>
        {
            f.Write(f.ArchiveRoot, @"notes\keep.txt", "notes");
            f.Write(f.ArchiveRoot, @"keep-these-notes-please\keep.txt", "notes");
            f.Write(f.ArchiveRoot, "readme.txt", "readme");
            f.Write(f.ArchiveRoot, Stamp(Now.AddDays(-1)) + @"\old.log", "old");
            f.Write(f.Tree, @"user\logs\spt\new.log", "new");
            var result = f.Archive(new HelperLogArchiveLimits(100, 1000, 1, TimeSpan.FromMinutes(5)));
            Equal(0, result.Problems.Count);
            Equal(1, result.ArchivesRemoved);
            Equal("notes", Read(f.ArchiveRoot, @"notes\keep.txt"));
            Equal("notes", Read(f.ArchiveRoot, @"keep-these-notes-please\keep.txt"));
            Equal("readme", Read(f.ArchiveRoot, "readme.txt"));
            Equal(false, Directory.Exists(Path.Combine(f.ArchiveRoot, Stamp(Now.AddDays(-1)))));
        });

        Check("current-archive-kept-under-clock-skew", f =>
        {
            // Archives stamped later than now (made while the clock was ahead): the new archive is still kept first, and
            // they count as the oldest, so the session before this one is the one kept next.
            f.Write(f.ArchiveRoot, Stamp(Now.AddYears(1)) + @"\future-1.log", "f1");
            f.Write(f.ArchiveRoot, Stamp(Now.AddYears(2)) + @"\future-2.log", "f2");
            f.Write(f.Tree, @"user\logs\spt\new.log", "new");
            var alone = f.Archive(new HelperLogArchiveLimits(100, 1000, 2, TimeSpan.FromMinutes(5)));
            Equal(true, Directory.Exists(alone.ArchivePath));
            Equal("new", Read(alone.ArchivePath, @"user\logs\spt\new.log"));
            Equal(1, alone.ArchivesRemoved);
            Equal(true, Directory.Exists(Path.Combine(f.ArchiveRoot, Stamp(Now.AddYears(2)))));

            f.Write(f.ArchiveRoot, Stamp(Now.AddDays(-1)) + @"\yesterday.log", "y");
            f.Write(f.Tree, @"user\logs\spt\newer.log", "newer");
            var second = f.Archive(new HelperLogArchiveLimits(100, 1000, 3, TimeSpan.FromMinutes(5)));
            Equal(Path.Combine(f.ArchiveRoot, NowStamp + "-2"), second.ArchivePath);
            Equal(1, second.ArchivesRemoved);
            Equal(Stamp(Now.AddDays(-1)) + "|" + NowStamp + "|" + NowStamp + "-2", string.Join("|", f.Archives()));
        });

        Check("same-second-gets-a-suffix", f =>
        {
            f.Write(f.Tree, @"user\logs\spt\first.log", "first");
            var first = f.Archive(Roomy);
            f.Write(f.Tree, @"user\logs\spt\second.log", "second");
            var second = f.Archive(Roomy);
            Equal(Path.Combine(f.ArchiveRoot, NowStamp), first.ArchivePath);
            Equal(Path.Combine(f.ArchiveRoot, NowStamp + "-2"), second.ArchivePath);
            Equal("first", Read(first.ArchivePath, @"user\logs\spt\first.log"));
            Equal("second", Read(second.ArchivePath, @"user\logs\spt\second.log"));
        });

        Check("time-budget-before-collect", f =>
        {
            // Used up before anything is collected: nothing moves, no archive is made, and the folder is named.
            f.Write(f.Tree, @"user\logs\spt\a.log", "a");
            var none = f.Archive(new HelperLogArchiveLimits(100, 1000, 10, TimeSpan.FromSeconds(1)), () => TimeSpan.FromSeconds(5));
            Equal(0, none.FilesArchived);
            Equal(null, none.ArchivePath);
            Equal(false, Directory.Exists(f.ArchiveRoot));
            Equal(true, File.Exists(Path.Combine(f.Tree, @"user\logs\spt\a.log")));
            ContainsStart(none.Skipped, @"user\logs (time budget");
        });

        Check("time-budget-mid-archive", f =>
        {
            // Used up once the first file is in: the rest stays behind and no older archive is pruned this time.
            f.Write(f.ArchiveRoot, Stamp(Now.AddDays(-1)) + @"\old.log", "old");
            f.Write(f.Tree, @"user\logs\spt\a.log", "a", Now.AddMinutes(-1));
            f.Write(f.Tree, @"user\logs\spt\b.log", "b", Now.AddMinutes(-2));
            f.Write(f.Tree, @"user\logs\spt\c.log", "c", Now.AddMinutes(-3));
            string current = Path.Combine(f.ArchiveRoot, NowStamp);
            Func<TimeSpan> elapsed = () => Directory.Exists(current) && Directory.EnumerateFiles(current, "*", SearchOption.AllDirectories).Any()
                ? TimeSpan.FromSeconds(5) : TimeSpan.Zero;
            var result = f.Archive(new HelperLogArchiveLimits(100, 1000, 1, TimeSpan.FromSeconds(1)), elapsed);
            Equal(1, result.FilesArchived);
            Equal("a", Read(current, @"user\logs\spt\a.log"));
            Equal(true, File.Exists(Path.Combine(f.Tree, @"user\logs\spt\b.log")));
            ContainsStart(result.Skipped, @"user\logs\spt\b.log (time budget");
            // Exactly the two files left behind: pruning is not even started (it would report the old archive it left).
            Equal(2, result.Skipped.Count);
            Equal(0, result.ArchivesRemoved);
            Equal(true, Directory.Exists(Path.Combine(f.ArchiveRoot, Stamp(Now.AddDays(-1)))));
        });

        Check("no-retry-on-locked-file", f =>
        {
            f.Write(f.Tree, @"user\logs\spt\free.log", "free");
            string lockedPath = f.Write(f.Tree, @"user\logs\spt\locked.log", "locked");
            var detail = new List<string>();
            HelperLogArchiveResult result;
            using (new FileStream(lockedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                result = HelperSessionLogArchive.Archive(f.Root, Now, Roomy, detail.Add);
            }

            Equal(1, result.FilesArchived);
            ContainsStart(result.Skipped, @"user\logs\spt\locked.log (");
            Equal(true, File.Exists(lockedPath));
            Equal(false, detail.Any(line => line.StartsWith("retry", StringComparison.Ordinal)));
        });

        Check("never-throws", f =>
        {
            f.Write(f.Tree, @"user\logs\spt\a.log", "a");
            f.Write(f.Root, "logs", "a plain file where the archive folder goes");
            var result = Record(() => f.Archive(Roomy));
            Equal(true, result.Problems.Count > 0);
            Equal(0, result.FilesArchived);
            Equal("a", Read(f.Tree, @"user\logs\spt\a.log"));
            Equal("a plain file where the archive folder goes", Read(f.Root, "logs"));

            var relative = Record(() => HelperSessionLogArchive.Archive("relative", Now, Roomy, null));
            Equal(true, relative.Problems.Count > 0);
        });

        Check("archive-root-link-refused", f =>
        {
            f.Write(f.Tree, @"user\logs\spt\a.log", "a");
            Directory.CreateDirectory(Path.Combine(f.Outside, "elsewhere"));
            new HelperSandbox(f.Root, _ => { }).CreateJunction(f.ArchiveRoot, Path.Combine(f.Outside, "elsewhere"));
            var result = Record(() => f.Archive(Roomy));
            Equal(true, result.Problems.Count > 0);
            Equal(0, result.FilesArchived);
            Equal(0, Directory.GetFileSystemEntries(Path.Combine(f.Outside, "elsewhere")).Length);
            Equal("a", Read(f.Tree, @"user\logs\spt\a.log"));
        });

        Check("nothing-to-archive-no-folder", f =>
        {
            f.Write(f.Tree, @"user\profiles\" + ProfileId + ".json", "{}");
            Directory.CreateDirectory(Path.Combine(f.Tree, @"user\logs\spt"));
            var result = f.Archive(Roomy);
            Equal(null, result.ArchivePath);
            Equal(0, result.FilesArchived);
            Equal(false, result.Incomplete);
            Equal(false, Directory.Exists(f.ArchiveRoot));

            Directory.Delete(f.Tree, true);
            var noTree = f.Archive(Roomy);
            Equal(null, noTree.ArchivePath);
            Equal(false, noTree.Incomplete);
        });

        Check("all-skipped-leaves-no-empty-archive", f =>
        {
            f.Write(f.ArchiveRoot, Stamp(Now.AddDays(-1)) + @"\old.log", "old");
            f.Write(f.Tree, @"user\logs\spt\huge.log", new string('h', 50));
            var result = f.Archive(new HelperLogArchiveLimits(10, 1000, 1, TimeSpan.FromMinutes(5)));
            Equal(0, result.FilesArchived);
            Equal(null, result.ArchivePath);
            Equal(false, Directory.Exists(Path.Combine(f.ArchiveRoot, NowStamp)));
            Equal(0, result.ArchivesRemoved);
            Equal(true, Directory.Exists(Path.Combine(f.ArchiveRoot, Stamp(Now.AddDays(-1)))));
        });

        Check("move-refuses-links-and-overwrite", f =>
        {
            var box = new HelperSandbox(f.Root, _ => { }) { RetryAttempts = 1 };
            string source = f.Write(f.Root, @"a\source.log", "source");
            string taken = f.Write(f.Root, @"b\taken.log", "taken");
            Throws<HelperException>(() => box.MoveFile(source, taken));
            Equal("taken", File.ReadAllText(taken));
            Equal("source", File.ReadAllText(source));

            Directory.CreateDirectory(Path.Combine(f.Outside, "dir"));
            box.CreateJunction(Path.Combine(f.Root, @"a\junction"), Path.Combine(f.Outside, "dir"));
            Throws<HelperException>(() => box.MoveFile(Path.Combine(f.Root, @"a\junction"), Path.Combine(f.Root, @"b\junction")));
            Equal(true, HelperFileSystem.IsReparsePoint(Path.Combine(f.Root, @"a\junction")));
            string fileLink = Path.Combine(f.Root, @"a\file-link.log");
            if (TryFileSymbolicLink(fileLink, f.Write(f.Outside, "link-target.log", "link target")))
            {
                Throws<HelperException>(() => box.MoveFile(fileLink, Path.Combine(f.Root, @"b\file-link.log")));
                Equal(true, HelperFileSystem.IsReparsePoint(fileLink));
                Equal(false, HelperFileSystem.PathExists(Path.Combine(f.Root, @"b\file-link.log")));
            }

            Throws<HelperException>(() => box.MoveFile(source, Path.Combine(f.Outside, "escaped.log")));
            Throws<HelperException>(() => box.MoveFile(f.Write(f.Outside, "foreign.log", "foreign"), Path.Combine(f.Root, @"b\foreign.log")));
            Equal("foreign", Read(f.Outside, "foreign.log"));
            Throws<HelperException>(() => box.MoveFile(Path.Combine(f.Root, @"a\missing.log"), Path.Combine(f.Root, @"b\missing.log")));

            box.MoveFile(source, Path.Combine(f.Root, @"b\new\moved.log"));
            Equal("source", Read(f.Root, @"b\new\moved.log"));
            Equal(false, File.Exists(source));
            Equal(1, box.FilesMoved);
        });

        Check("one-failing-file-skips-only-itself", f =>
        {
            // A file gone since it was listed: the sandbox refuses the move (HelperException, not an IOException). Only that
            // file is left out; the others are archived and the old archives are still pruned.
            f.Write(f.ArchiveRoot, Stamp(Now.AddDays(-1)) + @"\old.log", "old");
            f.Write(f.Tree, @"user\logs\spt\a.log", "a", Now.AddMinutes(-1));
            string vanishing = f.Write(f.Tree, @"user\logs\spt\b.log", "b", Now.AddMinutes(-2));
            f.Write(f.Tree, @"user\logs\spt\c.log", "c", Now.AddMinutes(-3));
            var result = f.Archive(new HelperLogArchiveLimits(100, 1000, 1, TimeSpan.FromMinutes(5)),
                beforeMove: source => { if (string.Equals(source, vanishing, StringComparison.OrdinalIgnoreCase)) File.Delete(source); });
            Equal(0, result.Problems.Count);
            Equal(2, result.FilesArchived);
            ContainsStart(result.Skipped, @"user\logs\spt\b.log (");
            Equal("c", Read(result.ArchivePath, @"user\logs\spt\c.log"));
            Equal(1, result.ArchivesRemoved);
        });

        Check("unreadable-folder-skips-only-itself", f =>
        {
            // A folder that cannot be listed (access denied; simulated, because .NET lists a folder whose ACL denies
            // listing to an administrator): only that folder is left out, the others are archived.
            f.Write(f.Tree, @"user\logs\spt\a.log", "a");
            f.Write(f.Tree, @"user\mods\Good\logs\good.json", "good");
            string bad = Path.GetDirectoryName(f.Write(f.Tree, @"user\mods\Bad\logs\bad.json", "bad"));
            var result = f.Archive(Roomy, beforeList: folder =>
            {
                if (string.Equals(folder, bad, StringComparison.OrdinalIgnoreCase)) throw new UnauthorizedAccessException("Access to the path is denied.");
            });
            Equal(0, result.Problems.Count);
            Equal(2, result.FilesArchived);
            ContainsStart(result.Skipped, @"user\mods\Bad\logs (could not be read: Access to the path is denied.)");
            Equal("good", Read(result.ArchivePath, @"user\mods\Good\logs\good.json"));
            Equal("bad", Read(bad, "bad.json"));

            // The mods folder itself unreadable: the server's own logs are still archived.
            string mods = Path.Combine(f.Tree, @"user\mods");
            f.Write(f.Tree, @"user\logs\spt\b.log", "b");
            var noMods = f.Archive(Roomy, beforeList: folder =>
            {
                if (string.Equals(folder, mods, StringComparison.OrdinalIgnoreCase)) throw new UnauthorizedAccessException("Access to the path is denied.");
            });
            Equal(0, noMods.Problems.Count);
            Equal(1, noMods.FilesArchived);
            Contains(noMods.Skipped, @"user\mods (could not be read: Access to the path is denied.)");
            Equal("b", Read(noMods.ArchivePath, @"user\logs\spt\b.log"));
        });

        Check("locked-old-archive-skips-only-itself", f =>
        {
            string held = f.Write(f.ArchiveRoot, Stamp(Now.AddDays(-1)) + @"\held.log", "held");
            f.Write(f.ArchiveRoot, Stamp(Now.AddDays(-2)) + @"\b.log", "b");
            f.Write(f.ArchiveRoot, Stamp(Now.AddDays(-3)) + @"\c.log", "c");
            f.Write(f.Tree, @"user\logs\spt\new.log", "new");
            HelperLogArchiveResult result;
            using (new FileStream(held, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                result = f.Archive(new HelperLogArchiveLimits(100, 1000, 1, TimeSpan.FromMinutes(5)));
            }

            Equal(0, result.Problems.Count);
            Equal(2, result.ArchivesRemoved);
            ContainsStart(result.Skipped, @"logs\" + Stamp(Now.AddDays(-1)) + " (an old archive that could not be pruned: ");
            Equal(false, Directory.Exists(Path.Combine(f.ArchiveRoot, Stamp(Now.AddDays(-2)))));
            Equal(false, Directory.Exists(Path.Combine(f.ArchiveRoot, Stamp(Now.AddDays(-3)))));
        });

        Check("time-budget-while-pruning", f =>
        {
            // Used up once the first old archive is gone: the rest is pruned at the next enter.
            string first = Path.GetDirectoryName(f.Write(f.ArchiveRoot, Stamp(Now.AddDays(-1)) + @"\a.log", "a"));
            f.Write(f.ArchiveRoot, Stamp(Now.AddDays(-2)) + @"\b.log", "b");
            f.Write(f.ArchiveRoot, Stamp(Now.AddDays(-3)) + @"\c.log", "c");
            f.Write(f.Tree, @"user\logs\spt\new.log", "new");
            var result = f.Archive(new HelperLogArchiveLimits(100, 1000, 1, TimeSpan.FromSeconds(1)),
                () => Directory.Exists(first) ? TimeSpan.Zero : TimeSpan.FromSeconds(5));
            Equal(1, result.FilesArchived);
            Equal(1, result.ArchivesRemoved);
            ContainsStart(result.Skipped, @"logs\" + Stamp(Now.AddDays(-2)) + " and older archives (time budget");
            Equal(true, Directory.Exists(Path.Combine(f.ArchiveRoot, Stamp(Now.AddDays(-2)))));
            Equal(true, Directory.Exists(Path.Combine(f.ArchiveRoot, Stamp(Now.AddDays(-3)))));
        });

        Check("copies-of-installation-logs-left-out", f =>
        {
            // The marker's createdUtc is when the old tree's enter began; the build copied the installation's mod logs with
            // their own (older) timestamps, the arena server wrote later.
            DateTime start = Now.AddHours(-2);
            f.Write(f.Tree, ArenaSessionContract.MarkerFileName,
                HelperMarker.Create(start, ProfileId, 6970, Path.Combine(f.Base, "SPT_Runtime"), "3755e0db97983440", "test",
                    Path.Combine(f.Tree, "SPT.Server.exe")).ToJson());
            f.Write(f.Tree, @"user\mods\APBS\logs\pmc_generation.sync-conflict.json", "copy", start.AddDays(-30));
            f.Write(f.Tree, @"user\mods\APBS\logs\pmc_generation.json", "written by the arena server", start.AddMinutes(30));
            f.Write(f.Tree, @"user\logs\spt\arena-spt.log", "server", start.AddMinutes(31));
            var result = f.Archive(Roomy);
            Equal(2, result.FilesArchived);
            Equal(1, result.CopiesLeftOut);
            Equal(false, result.Incomplete);
            Equal("written by the arena server", Read(result.ArchivePath, @"user\mods\APBS\logs\pmc_generation.json"));
            Equal(false, File.Exists(Path.Combine(result.ArchivePath, @"user\mods\APBS\logs\pmc_generation.sync-conflict.json")));
            Equal("copy", Read(f.Tree, @"user\mods\APBS\logs\pmc_generation.sync-conflict.json"));

            // An offline session's marker carries the round-trip form with fractions (HelperOfflineSession.MarkerTime).
            var offline = HelperMarker.Create(start, ProfileId, 6970, Path.Combine(f.Base, "SPT_Runtime"), "3755e0db97983440", "test",
                Path.Combine(f.Tree, "SPT.Server.exe"));
            offline.CreatedUtc = HelperOfflineSession.MarkerTime(start.AddMinutes(1).AddTicks(1234567));
            Equal(true, offline.CreatedUtc.Contains("."));
            f.Write(f.Tree, ArenaSessionContract.MarkerFileName, offline.ToJson());
            f.Write(f.Tree, @"user\logs\spt\offline.log", "offline", start.AddMinutes(40));
            var offlineResult = f.Archive(Roomy);
            Equal(1, offlineResult.CopiesLeftOut);
            Equal(1, offlineResult.FilesArchived);
            Equal("offline", Read(offlineResult.ArchivePath, @"user\logs\spt\offline.log"));

            // Without a readable marker nothing is left out.
            f.Write(f.Tree, ArenaSessionContract.MarkerFileName, "not a marker");
            f.Write(f.Tree, @"user\mods\APBS\logs\older.json", "older", start.AddDays(-30));
            var unmarked = f.Archive(Roomy);
            Equal(0, unmarked.CopiesLeftOut);
            Equal(2, unmarked.FilesArchived);

            // A marker later than now (the clock was set back since): nothing is left out, a real log is never dropped.
            f.Write(f.Tree, ArenaSessionContract.MarkerFileName,
                HelperMarker.Create(Now.AddHours(1), ProfileId, 6970, Path.Combine(f.Base, "SPT_Runtime"), "3755e0db97983440", "test",
                    Path.Combine(f.Tree, "SPT.Server.exe")).ToJson());
            f.Write(f.Tree, @"user\logs\spt\after-clock-change.log", "kept", Now.AddMinutes(-5));
            var skewed = f.Archive(Roomy);
            Equal(0, skewed.CopiesLeftOut);
            Equal(1, skewed.FilesArchived);
        });

        Check("unmeasurable-old-archive-counted", f =>
        {
            // An old archive whose size cannot be read is kept and counted, so the count bound still holds.
            f.Write(f.ArchiveRoot, Stamp(Now.AddDays(-1)) + @"\a.log", "a");
            string unmeasurable = Path.GetDirectoryName(f.Write(f.ArchiveRoot, Stamp(Now.AddDays(-2)) + @"\b.log", "b"));
            f.Write(f.ArchiveRoot, Stamp(Now.AddDays(-3)) + @"\c.log", "c");
            f.Write(f.Tree, @"user\logs\spt\new.log", "new");
            var result = f.Archive(new HelperLogArchiveLimits(100, 1000, 3, TimeSpan.FromMinutes(5)), beforeList: folder =>
            {
                if (string.Equals(folder, unmeasurable, StringComparison.OrdinalIgnoreCase)) throw new IOException("The process cannot access the file.");
            });
            Equal(0, result.Problems.Count);
            Equal(1, result.ArchivesRemoved);
            ContainsStart(result.Skipped, @"logs\" + Stamp(Now.AddDays(-2)) + " (an old archive that could not be measured: ");
            Equal(Stamp(Now.AddDays(-2)) + "|" + Stamp(Now.AddDays(-1)) + "|" + NowStamp, string.Join("|", f.Archives()));
        });

        // ------------------------------------------------------------------ through HelperServerTree.Build

        Check("build-archives-before-rebuild", f =>
        {
            var runtime = new FakeRuntime(f);
            var log = new List<string>();
            HelperServerTree.Build(runtime.Request(), 6970, f.Root, "test", DateTime.UtcNow.AddMinutes(-10), log.Add, null);
            f.Write(f.Tree, @"user\logs\spt\arena-spt-HOST-20261211.log", "the match");
            f.Write(f.Tree, @"user\mods\APBS\logs\pmc_generation.json", "{\"generated\":\"weapon without magazine\"}");
            log.Clear();

            // Real time again: the filter of installation copies needs the old marker not to be ahead of now.
            DateTime second = DateTime.UtcNow;
            var result = HelperServerTree.Build(runtime.Request(), 6970, f.Root, "test", second, log.Add, null);
            Equal(true, result.LogArchive != null);
            Equal(2, result.LogArchive.FilesArchived);
            // The installation's old sync-conflict copy came into the tree with the build and is left out.
            Equal(1, result.LogArchive.CopiesLeftOut);
            Equal(false, result.LogArchive.Incomplete);
            string archive = Path.Combine(f.ArchiveRoot, Stamp(second));
            Equal(archive, result.LogArchive.ArchivePath);
            Equal("the match", Read(archive, @"user\logs\spt\arena-spt-HOST-20261211.log"));
            Equal("{\"generated\":\"weapon without magazine\"}", Read(archive, @"user\mods\APBS\logs\pmc_generation.json"));
            // The rebuilt tree is the runtime's again: its own copy of the mod's logs, no leftover of the session.
            Equal(false, File.Exists(Path.Combine(f.Tree, @"user\logs\spt\arena-spt-HOST-20261211.log")));
            Equal("{\"normal\":1}", Read(f.Tree, @"user\mods\APBS\logs\pmc_generation.json"));
            Equal(true, File.Exists(Path.Combine(f.Tree, ArenaSessionContract.MarkerFileName)));
            ContainsStart(log, "log archive: 2 log file(s) of the previous Arena session");
            Equal(true, log.Any(line => line.Contains("; 1 unchanged copy(ies) of the installation's mod logs left out")));
        });

        Check("build-goes-on-when-archive-fails", f =>
        {
            var runtime = new FakeRuntime(f);
            HelperServerTree.Build(runtime.Request(), 6970, f.Root, "test", DateTime.UtcNow.AddMinutes(-10), _ => { }, null);
            f.Write(f.Tree, @"user\logs\spt\arena.log", "the match");
            Directory.CreateDirectory(Path.Combine(f.Outside, "elsewhere"));
            new HelperSandbox(f.Root, _ => { }).CreateJunction(f.ArchiveRoot, Path.Combine(f.Outside, "elsewhere"));
            var warnings = new List<string>();

            var result = HelperServerTree.Build(runtime.Request(), 6970, f.Root, "test", Now, _ => { }, null, null, warnings.Add);
            Equal(true, result.LogArchive.Problems.Count > 0);
            Equal(true, File.Exists(Path.Combine(f.Tree, ArenaSessionContract.MarkerFileName)));
            Equal(0, Directory.GetFileSystemEntries(Path.Combine(f.Outside, "elsewhere")).Length);
            ContainsStart(warnings, "log archive incomplete");

            // A log callback that throws does not stop the build either.
            f.Write(f.Tree, @"user\logs\spt\arena.log", "again");
            var again = HelperServerTree.Build(runtime.Request(), 6970, f.Root, "test", Now.AddMinutes(1), _ => { }, null, null,
                _ => throw new IOException("the log is gone"));
            Equal(true, again.LogArchive.Incomplete);
            Equal(true, File.Exists(Path.Combine(f.Tree, ArenaSessionContract.MarkerFileName)));
        });

        Check("build-refused-rebuild-archives-nothing", f =>
        {
            var runtime = new FakeRuntime(f);
            HelperServerTree.Build(runtime.Request(), 6970, f.Root, "test", DateTime.UtcNow.AddMinutes(-10), _ => { }, null);
            f.Write(f.Tree, @"user\logs\spt\arena.log", "the match");
            // An unreturned reward result: the rebuild guard refuses, and nothing of the kept tree may move.
            f.Write(f.Tree, @"user\" + HelperRewardTransfer.OutboxFolderName + @"\" + new string('a', 32) + ".json", "{\"receipt\":1}");

            Throws<HelperException>(() => HelperServerTree.Build(runtime.Request(), 6970, f.Root, "test", Now, _ => { }, null));
            Equal("the match", Read(f.Tree, @"user\logs\spt\arena.log"));
            Equal(false, Directory.Exists(f.ArchiveRoot));
        });

        Check("runner-passes-warning-channel", f =>
        {
            string path = Environment.GetEnvironmentVariable("ARENA_LOG_ARCHIVE_RUNNER_SOURCE");
            if (string.IsNullOrEmpty(path)) path = Path.Combine(RepositoryRoot(), "ArenaMode.Session", "HelperRunner.cs");
            string text = File.ReadAllText(path).Replace("\r\n", "\n");
            Equal(1, Count(text, "HelperServerTree.Build(request, port, _runtimeRoot, _version, created, Info, offline, _log.Debug, _log.Warn);"));
            Equal(1, Count(text, "HelperServerTree.Build("));
        });

        if (failures.Count > 0)
        {
            foreach (string failure in failures) Console.WriteLine(failure);
            Console.WriteLine(Token + " FAIL assertions=" + assertions + " failures=" + failures.Count);
            return 1;
        }

        Console.WriteLine(Token + " PASS assertions=" + assertions + " failures=0");
        return 0;
    }

    // ------------------------------------------------------------------ harness

    private static void Check(string name, Action<Fixture> test)
    {
        try
        {
            using var fixture = new Fixture();
            test(fixture);
            Console.WriteLine("PASS " + name);
        }
        catch (Exception ex)
        {
            failures.Add("FAIL: " + name + ": " + ex.Message.Replace("\r", " ").Replace("\n", " "));
        }
    }

    private static void Equal<T>(T expected, T actual)
    {
        assertions++;
        if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception("expected <" + expected + ">, got <" + actual + ">");
    }

    private static void Contains(IEnumerable<string> lines, string expected)
    {
        assertions++;
        if (!lines.Contains(expected)) throw new Exception("missing <" + expected + "> in <" + string.Join(" | ", lines) + ">");
    }

    private static void ContainsStart(IEnumerable<string> lines, string start)
    {
        assertions++;
        if (!lines.Any(line => line.StartsWith(start, StringComparison.Ordinal)))
            throw new Exception("no line starts with <" + start + "> in <" + string.Join(" | ", lines) + ">");
    }

    private static void Throws<TException>(Action action) where TException : Exception
    {
        assertions++;
        try { action(); }
        catch (TException) { return; }
        catch (Exception ex) { throw new Exception("expected " + typeof(TException).Name + ", got " + ex.GetType().Name + ": " + ex.Message); }
        throw new Exception("expected " + typeof(TException).Name + ", nothing was thrown");
    }

    private static T Record<T>(Func<T> action)
    {
        assertions++;
        try { return action(); }
        catch (Exception ex) { throw new Exception("threw " + ex.GetType().Name + ": " + ex.Message); }
    }

    private static string Read(string folder, string relative) => File.ReadAllText(Path.Combine(folder, relative));

    private static string Stamp(DateTime utc) => utc.ToString(HelperSessionLogArchive.StampFormat, System.Globalization.CultureInfo.InvariantCulture);

    private static int Count(string text, string part)
    {
        int count = 0;
        for (int at = text.IndexOf(part, StringComparison.Ordinal); at >= 0; at = text.IndexOf(part, at + part.Length, StringComparison.Ordinal)) count++;
        return count;
    }

    private static bool TryFileSymbolicLink(string link, string target)
    {
        try
        {
            File.CreateSymbolicLink(link, target);
            return true;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            Console.WriteLine("NOTE file symbolic links cannot be created here (" + ex.Message.Trim() + "); the file-link parts of links-never-entered and move-refuses-links-and-overwrite are skipped");
            return false;
        }
    }

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AGENTS.md")) && Directory.Exists(Path.Combine(directory.FullName, "ArenaMode.Session")))
                return directory.FullName;
        }

        throw new Exception("the repository root (AGENTS.md) was not found above " + AppContext.BaseDirectory);
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string _base = Path.Combine(Path.GetTempPath(), "arena-log-archive-checks", Guid.NewGuid().ToString("N"));

        public Fixture()
        {
            Directory.CreateDirectory(Root);
            Directory.CreateDirectory(Outside);
        }

        public string Base => _base;
        public string Root => Path.Combine(_base, "session");
        public string Tree => HelperServerTree.GetTreePath(Root);
        public string ArchiveRoot => HelperSessionLogArchive.GetArchiveRoot(Root);
        public string Outside => Path.Combine(_base, "outside");

        public string Write(string folder, string relative, string content, DateTime? lastWriteUtc = null)
        {
            string path = Path.Combine(folder, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, content, new UTF8Encoding(false));
            if (lastWriteUtc.HasValue) File.SetLastWriteTimeUtc(path, lastWriteUtc.Value);
            return path;
        }

        public HelperLogArchiveResult Archive(HelperLogArchiveLimits limits, Func<TimeSpan> elapsed = null, Action<string> beforeMove = null,
            Action<string> beforeList = null)
        {
            var hooks = new HelperSessionLogArchive.Hooks { BeforeMove = beforeMove, BeforeList = beforeList };
            return HelperSessionLogArchive.Archive(Root, Now, limits, null, elapsed ?? (() => TimeSpan.Zero), hooks);
        }

        /// <summary>The archive folder names, oldest first.</summary>
        public List<string> Archives()
        {
            return Directory.GetDirectories(ArchiveRoot).Select(Path.GetFileName).Where(HelperSessionLogArchive.IsArchiveName)
                .OrderBy(name => name, StringComparer.Ordinal).ToList();
        }

        public void Dispose()
        {
            try
            {
                // Through a sandbox: the junctions the checks made are removed as links, their targets (inside _base) stay.
                new HelperSandbox(Path.GetDirectoryName(_base), _ => { }).DeleteTree(_base);
            }
            catch (Exception)
            {
                // A leftover temp folder is not a failed check.
            }
        }
    }

    /// <summary>The smallest SPT runtime HelperServerTree.Build accepts, with one server mod (APBS) that has a logs folder.</summary>
    private sealed class FakeRuntime
    {
        private readonly Fixture _fixture;

        public FakeRuntime(Fixture fixture)
        {
            _fixture = fixture;
            Dir = Path.Combine(fixture.Base, "SPT_Runtime");
            fixture.Write(Dir, "SPT.Server.exe", "MZ");
            fixture.Write(Dir, "SPT.Server.dll", "server");
            fixture.Write(Dir, "sptLogger.json", "{ \"loggers\": [ { \"type\": \"File\", \"filePath\": \"./user/logs/spt/\", \"filePattern\": \"spt-%DATE%.log\" } ] }");
            fixture.Write(Dir, @"SPT_Data\configs\http.json", "{ \"ip\": \"127.0.0.1\", \"port\": 6969, \"backendIp\": \"127.0.0.1\", \"backendPort\": 6969 }");
            fixture.Write(Dir, @"SPT_Data\database\items.json", "{}");
            fixture.Write(Dir, @"user\mods\APBS\apbs.dll", "apbs");
            fixture.Write(Dir, @"user\mods\APBS\logs\pmc_generation.json", "{\"normal\":1}", DateTime.UtcNow.AddDays(-1));
            fixture.Write(Dir, @"user\mods\APBS\logs\pmc_generation.sync-conflict-20261029.json", "{\"conflict\":1}", DateTime.UtcNow.AddDays(-44));
            fixture.Write(Dir, @"user\profiles\" + ProfileId + ".json", "{\"profile\":1}");
            fixture.Write(Dir, @"user\logs\spt\spt-normal.log", "the normal server's log");
        }

        public string Dir { get; }

        public HelperRequest Request()
        {
            var fields = new Dictionary<string, object>
            {
                ["schema"] = 1,
                ["direction"] = "enter",
                ["gamePid"] = 1234,
                ["gameExe"] = Path.Combine(_fixture.Base, "EscapeFromTarkov.exe"),
                ["gameDir"] = _fixture.Base,
                ["gameArgs"] = new List<object> { "-token=" + ProfileId },
                ["profileId"] = ProfileId,
                ["sptRuntimeDir"] = Dir,
                ["serverMods"] = new List<object>
                {
                    new Dictionary<string, object> { ["guid"] = "com.acidphantasm.progressivebotsystem", ["folder"] = Path.Combine(Dir, "user", "mods", "APBS") },
                },
                ["policyHash"] = "3755e0db97983440",
            };
            if (!HelperRequest.TryParse(ArenaMiniJson.Write(fields), "enter", out HelperRequest request, out string error))
                throw new Exception("the fake request does not parse: " + error);
            return request;
        }
    }
}
