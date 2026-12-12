#nullable disable
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;

namespace ArenaMode.Tests;

/// <summary>How a test class uses the machine's process list; see <see cref="MachineProcessGate"/>.</summary>
public enum MachineProcessUse
{
    /// <summary>
    /// A scan of the machine's processes by name decides the outcome: no stand-in of anybody else may be alive or
    /// ending meanwhile. Taken alone on the whole machine.
    /// </summary>
    Scanned = 0,

    /// <summary>
    /// The test keeps stand-ins of a shared image name alive and no scan by name decides its outcome. Any number of
    /// these run together, none beside a <see cref="Scanned"/> one.
    /// </summary>
    StandIns = 1,
}

/// <summary>
/// Keeps the tests that share the machine's process list out of each other's way: every test host of one user account
/// on the machine (the gate is a file in that user's temp folder).
///
/// The session helper decides by process NAME on purpose. It starts no game while any process of the game's file name
/// runs (<c>HelperRunner.RequireNoRunningGame</c>), and a live process named like the SPT server whose image cannot be
/// read counts as "could be the private server" (<c>HelperOfflineSession.ProbePrivateServer</c>,
/// <c>HelperRunner.ReturnStoppedSessionRewards</c>). The tests that prove this use real stand-in processes, and the
/// process list they are found in is the machine's, not the test's. The verification runner starts this suite in
/// several worker checkouts at the same instant (its own step and every wrapper that runs <c>dotnet test</c> on the
/// project without a filter, the *TeamBoxChecks and EquatorMapChecks among them), so the same test runs at the same
/// moment in several hosts and each sees the stand-ins of the others; the classes of one host run in parallel as
/// well. A stand-in that is just being ended is the worst case: for some milliseconds it is alive and unreadable to
/// everybody. That was the "known parallel-load flake" of OfflineSessionHelperTests from 2026-10 to 2026-12: two
/// worker logs of 2026-12-11 show one test running from 23:44:47.7 to 23:44:49.6 in both hosts, one of them refused
/// over the other's stand-in game. Six hosts started together on the build before this gate failed in 10 of 12 runs,
/// on the builds with it in none of 60 (2026-12-12).
///
/// Two things keep them apart. A stand-in game gets a file name of its own (<see cref="UniqueGameExeName"/>), so no
/// other test's game can be taken for it. The server's file name is the product's constant and cannot differ, so its
/// users take this gate: a class that keeps such stand-ins alive takes it as <see cref="MachineProcessUse.StandIns"/>
/// (together with others of its kind), a class with a test whose outcome hangs on a scan takes it as
/// <see cref="MachineProcessUse.Scanned"/> (alone). The gate is one file, opened for reading and shared with readers,
/// or opened without sharing. That holds across processes and inside one, it is not bound to a thread (a test may end
/// on another one than it began on), and the system lets go when a host dies. A taker tries again every few
/// milliseconds. A test that waits to take the gate alone says so with a second file beside the first, and holders of
/// stand-ins that come later wait for it: otherwise the stand-in tests of hosts that start one after another could
/// keep it out for as long as any of them runs. The second file is a courtesy only; who holds the gate is decided by
/// the first.
///
/// Rules for a gated class. A test ends its stand-ins and waits for their exit before it returns: one that lingers is
/// alive, and later unreadable, outside every gate. The constructor of a test class runs before the gate is taken, so
/// a gated class starts nothing there. Nothing takes the gate a second time inside a gated test: the second open in
/// one process waits for the first (<c>MachineProcessGateTests</c> refuses it in the test sources).
/// </summary>
internal static class MachineProcessGate
{
    /// <summary>One file for every checkout and worker of this user: sharing it is the point.</summary>
    internal static readonly string LockPath = Path.Combine(Path.GetTempPath(), "arena-mode-tests", "machine-processes.lock");

    /// <summary>
    /// Far above what the gated tests of all hosts of one runner pass take one after another (six hosts started
    /// together were through in 160 to 200 s). A wait this long means a holder hangs, and the waiting test fails saying
    /// so instead of hanging with it.
    /// </summary>
    internal static readonly TimeSpan Patience = TimeSpan.FromMinutes(20);

    /// <summary>How often in a row the folder may be missing right after it was made before the taker gives up.</summary>
    private const int MissingFolderTries = 20;

    internal static FileStream Acquire(MachineProcessUse use, string who)
    {
        return Acquire(LockPath, use, Patience, who);
    }

    internal static FileStream Acquire(string path, MachineProcessUse use, TimeSpan patience, string who)
    {
        string directory = Path.GetDirectoryName(path);
        bool alone = use == MachineProcessUse.Scanned;
        var clock = Stopwatch.StartNew();
        FileStream announced = null;
        IOException last = null;
        int missing = 0;
        try
        {
            while (true)
            {
                try
                {
                    // Before every try. The folder can only be missing while nobody has a file of it open (a cleaner
                    // took the empty folder): at a taker's first try, or between this line and the next.
                    if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                    if (alone) return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.None);
                    if (!SomebodyWaitsToTakeItAlone(path))
                        return new FileStream(path, FileMode.OpenOrCreate, FileAccess.Read, FileShare.Read, 1, FileOptions.None);
                }
                catch (DirectoryNotFoundException ex)
                {
                    if (++missing >= MissingFolderTries) throw; // not a cleaner: the folder cannot be made here
                    last = ex;
                }
                catch (IOException ex) when (IsTaken(ex)) { last = ex; missing = 0; }

                if (clock.Elapsed >= patience)
                    throw new TimeoutException("The machine-wide process gate " + path + " stayed taken for "
                        + clock.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s while " + who
                        + " waited to take it " + (alone ? "alone" : "as a holder of stand-ins")
                        + ": a gated test of another test host (or of this one) hangs, or the test takes the gate twice.", last);
                // Not before the first try: a class whose tests take the gate one after another need not say so.
                if (alone && announced == null) announced = Announce(path);
                Thread.Sleep(15);
            }
        }
        finally
        {
            // Never over the gate just taken: a throw here would leave its stream open with nobody to close it.
            if (announced != null) { try { announced.Dispose(); } catch (IOException) { } }
        }
    }

    /// <summary>
    /// Only "somebody else has it open" is waited for: on Windows the sharing and the lock violation. A path that
    /// cannot be, a full disk, a file this user may not open fail the test at once with their own text; a missing
    /// folder is made again, <see cref="MissingFolderTries"/> times in a row at most. Elsewhere the tests that start
    /// stand-ins do not run and a locked file has another code on every system, so every other file error counts as
    /// taken there.
    /// </summary>
    internal static bool IsTaken(IOException ex)
    {
        if (ex is DirectoryNotFoundException || ex is FileNotFoundException || ex is PathTooLongException || ex is DriveNotFoundException) return false;
        if (Environment.OSVersion.Platform != PlatformID.Win32NT) return true;
        int code = ex.HResult & 0xFFFF;
        return code == 32 || code == 33; // ERROR_SHARING_VIOLATION, ERROR_LOCK_VIOLATION
    }

    private static string WaitingPath(string path) { return path + ".waiting"; }

    /// <summary>
    /// The second file, held open by every test that waits to take the gate alone: readers that let other readers in
    /// and no writer. Whatever goes wrong with it, the test goes on waiting for the gate without it.
    /// </summary>
    private static FileStream Announce(string path)
    {
        try { return new FileStream(WaitingPath(path), FileMode.OpenOrCreate, FileAccess.Read, FileShare.Read, 1, FileOptions.None); }
        catch (IOException) { return null; } // a holder of stand-ins is just looking, mostly; the next round says it
        catch (UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// Asked by opening the second file for writing, which its holders do not let in. Those who ask let each other
    /// in, so two holders of stand-ins never take each other for a waiting test. A second file that cannot be opened
    /// for another reason reads as "nobody waits": the gate itself still decides.
    /// </summary>
    internal static bool SomebodyWaitsToTakeItAlone(string path)
    {
        try
        {
            using (new FileStream(WaitingPath(path), FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite, 1, FileOptions.None)) { }
            return false;
        }
        catch (IOException ex) { return IsTaken(ex); }
        catch (UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// A file name for a stand-in game that no other test, host or leftover process has: the helper refuses to start a
    /// game while ANY process of the game's file name runs, whatever its folder, and it takes a process of that file
    /// name under a recycled process id for the old game.
    /// </summary>
    internal static string UniqueGameExeName()
    {
        return "ArenaGame-" + Guid.NewGuid().ToString("N").Substring(0, 12) + ".exe";
    }
}
