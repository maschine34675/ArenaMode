using System.Diagnostics;
using System.Reflection;
using System.Text.RegularExpressions;

namespace ArenaMode.Tests;

public sealed class MachineProcessGateTests
{
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(60);

    private static string NewGatePath() => Path.Combine(Path.GetTempPath(), "arena-gate-test-" + Guid.NewGuid().ToString("N"), "gate.lock");

    private static void Remove(string path)
    {
        try { Directory.Delete(Path.GetDirectoryName(path)!, true); } catch (IOException) { } // never over the test's own failure
    }

    private static void Taken(string path, MachineProcessUse use)
    {
        var refused = Assert.Throws<TimeoutException>(() => MachineProcessGate.Acquire(path, use, Short, "the probe"));
        Assert.Contains("the probe", refused.Message);
        Assert.Contains(path, refused.Message);
    }

    private static async Task<bool> Soon(Func<bool> condition)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.Elapsed > Long) return false;
            await Task.Delay(10);
        }
        return true;
    }

    [Fact]
    public async Task ATestThatTakesTheGateAloneKeepsEverybodyOutUntilItLetsGo()
    {
        string path = NewGatePath();
        Task<FileStream>? waiting = null;
        FileStream first = MachineProcessGate.Acquire(path, MachineProcessUse.Scanned, Long, "first");
        try
        {
            // In the same process as well: that is what keeps two classes of one host apart.
            Taken(path, MachineProcessUse.Scanned);
            Taken(path, MachineProcessUse.StandIns);

            // A waiter gets it as soon as the holder lets go, on another thread than the holder's.
            waiting = Task.Run(() => MachineProcessGate.Acquire(path, MachineProcessUse.Scanned, Long, "waiter"));
            Assert.NotSame(waiting, await Task.WhenAny(waiting, Task.Delay(250)));
            first.Dispose();
            (await waiting).Dispose();
            MachineProcessGate.Acquire(path, MachineProcessUse.StandIns, Long, "afterwards").Dispose();
        }
        finally
        {
            first.Dispose();
            if (waiting != null) { try { (await waiting).Dispose(); } catch (TimeoutException) { } }
            Remove(path);
        }
    }

    [Fact]
    public void HoldersOfStandInsShareTheGateAndKeepATestThatNeedsItAloneOut()
    {
        string path = NewGatePath();
        FileStream a = MachineProcessGate.Acquire(path, MachineProcessUse.StandIns, Long, "a");
        FileStream b = MachineProcessGate.Acquire(path, MachineProcessUse.StandIns, Long, "b");
        try
        {
            Taken(path, MachineProcessUse.Scanned);
            a.Dispose();
            Taken(path, MachineProcessUse.Scanned); // the last holder counts
            b.Dispose();
            MachineProcessGate.Acquire(path, MachineProcessUse.Scanned, Long, "alone").Dispose();
        }
        finally { a.Dispose(); b.Dispose(); Remove(path); }
    }

    /// <summary>
    /// Without this the stand-in tests of hosts that start one after another keep a waiting test out for as long as any
    /// of them runs: each lets go only for an instant between two of its tests.
    /// </summary>
    [SkippableFact]
    public async Task ATestThatWaitsToTakeTheGateAloneGoesBeforeHoldersOfStandInsThatComeLater()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "the waiting is told through Windows file sharing");
        string path = NewGatePath();
        Task<FileStream>? waiting = null;
        FileStream holder = MachineProcessGate.Acquire(path, MachineProcessUse.StandIns, Long, "holder");
        try
        {
            Assert.False(MachineProcessGate.SomebodyWaitsToTakeItAlone(path));
            MachineProcessGate.Acquire(path, MachineProcessUse.StandIns, Long, "a second holder, nobody waits").Dispose();

            waiting = Task.Run(() => MachineProcessGate.Acquire(path, MachineProcessUse.Scanned, Long, "waiter"));
            Assert.True(await Soon(() => MachineProcessGate.SomebodyWaitsToTakeItAlone(path)), "the waiting test did not say that it waits");

            // The gate itself would still let a holder of stand-ins in beside the first one. It stays out.
            Taken(path, MachineProcessUse.StandIns);
            Assert.False(waiting.IsCompleted);

            holder.Dispose();
            FileStream alone = await waiting;
            try
            {
                // Once it has the gate it waits no more, and what keeps the others out is the gate.
                Assert.True(await Soon(() => !MachineProcessGate.SomebodyWaitsToTakeItAlone(path)), "the test that got the gate still says that it waits");
                Taken(path, MachineProcessUse.StandIns);
            }
            finally { alone.Dispose(); }
            MachineProcessGate.Acquire(path, MachineProcessUse.StandIns, Long, "afterwards").Dispose();

            // A test that gave up waiting does not keep the others out either.
            using (MachineProcessGate.Acquire(path, MachineProcessUse.StandIns, Long, "holder again"))
            {
                Taken(path, MachineProcessUse.Scanned);
                Assert.False(MachineProcessGate.SomebodyWaitsToTakeItAlone(path));
                MachineProcessGate.Acquire(path, MachineProcessUse.StandIns, Long, "beside it").Dispose();
            }
        }
        finally
        {
            holder.Dispose();
            if (waiting != null) { try { (await waiting).Dispose(); } catch (TimeoutException) { } }
            Remove(path);
        }
    }

    /// <summary>Another process holds the file; when that process is killed, the system lets go for it.</summary>
    [SkippableFact]
    public void TheGateHoldsAcrossProcessesAndIsFreeAgainWhenItsHolderDies()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "a real second process");
        string path = NewGatePath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
            "-NoProfile -NonInteractive -Command \"$f=[IO.File]::Open($env:ARENA_GATE_TEST_PATH,'OpenOrCreate','Read','Read'); [Console]::Out.WriteLine('held'); Start-Sleep 300\"")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
        };
        info.Environment["ARENA_GATE_TEST_PATH"] = path;
        using Process holder = Process.Start(info)!;
        try
        {
            Task<string?> said = holder.StandardOutput.ReadLineAsync();
            Assert.True(said.Wait(TimeSpan.FromSeconds(120)), "the second process did not start");
            Assert.Equal("held", said.Result);

            // It holds the file the way a holder of stand-ins does: another holder joins it, a test alone must wait.
            MachineProcessGate.Acquire(path, MachineProcessUse.StandIns, Long, "a second holder").Dispose();
            Taken(path, MachineProcessUse.Scanned);

            holder.Kill();
            Assert.True(holder.WaitForExit(30000));
            MachineProcessGate.Acquire(path, MachineProcessUse.Scanned, Long, "after the holder died").Dispose();
        }
        finally
        {
            try { if (!holder.HasExited) { holder.Kill(); holder.WaitForExit(30000); } } catch (Exception) { }
            Remove(path);
        }
    }

    [Fact]
    public void OnlyAFileSomebodyElseHasOpenIsWaitedFor()
    {
        Assert.False(MachineProcessGate.IsTaken(new DirectoryNotFoundException()));
        Assert.False(MachineProcessGate.IsTaken(new FileNotFoundException()));
        Assert.False(MachineProcessGate.IsTaken(new PathTooLongException()));
        if (!OperatingSystem.IsWindows()) return;
        Assert.True(MachineProcessGate.IsTaken(new IOException("sharing", unchecked((int)0x80070020))));
        Assert.True(MachineProcessGate.IsTaken(new IOException("lock", unchecked((int)0x80070021))));
        Assert.False(MachineProcessGate.IsTaken(new IOException("disk full", unchecked((int)0x80070070))));

        // And a folder that went away is made again instead of being waited for.
        string path = NewGatePath();
        try
        {
            MachineProcessGate.Acquire(path, MachineProcessUse.Scanned, Short, "first").Dispose();
            Directory.Delete(Path.GetDirectoryName(path)!, true);
            MachineProcessGate.Acquire(path, MachineProcessUse.StandIns, Short, "after the folder went").Dispose();
        }
        finally { Remove(path); }
    }

    [Fact]
    public void TheAttributeTakesTheGateBeforeATestAndLetsGoAfterIt()
    {
        var real = new MachineProcessGateAttribute();
        Assert.Equal(MachineProcessUse.Scanned, real.Use); // the careful one is the default
        Assert.Equal(MachineProcessGate.LockPath, real.GatePath);

        string path = NewGatePath();
        try
        {
            MethodInfo method = typeof(MachineProcessGateTests).GetMethod(nameof(TheAttributeTakesTheGateBeforeATestAndLetsGoAfterIt))!;
            var gate = new MachineProcessGateAttribute { GatePath = path };
            gate.Before(method);
            try { Taken(path, MachineProcessUse.StandIns); }
            finally { gate.After(method); }
            gate.After(method); // letting go twice is harmless
            MachineProcessGate.Acquire(path, MachineProcessUse.Scanned, Short, "between two rows").Dispose();

            // Taken again by the same object for the next row of a theory.
            gate.Before(method);
            try { Taken(path, MachineProcessUse.Scanned); }
            finally { gate.After(method); }

            var together = new MachineProcessGateAttribute(MachineProcessUse.StandIns) { GatePath = path };
            together.Before(method);
            try
            {
                MachineProcessGate.Acquire(path, MachineProcessUse.StandIns, Short, "beside it").Dispose();
                Taken(path, MachineProcessUse.Scanned);
            }
            finally { together.After(method); }
        }
        finally { Remove(path); }
    }

    /// <summary>
    /// The two classes that share the server's file name. The whole class each, so that a test added to one of them
    /// later cannot be forgotten.
    /// </summary>
    [Fact]
    public void TheClassesThatShareTheServersFileNameAreGated()
    {
        var scanned = typeof(OfflineSessionHelperTests).GetCustomAttribute<MachineProcessGateAttribute>();
        Assert.NotNull(scanned);
        Assert.Equal(MachineProcessUse.Scanned, scanned!.Use);
        Assert.Equal(MachineProcessGate.LockPath, scanned.GatePath);

        var standIns = typeof(ArenaSessionHelperProcessTests).GetCustomAttribute<MachineProcessGateAttribute>();
        Assert.NotNull(standIns);
        Assert.Equal(MachineProcessUse.StandIns, standIns!.Use);
        Assert.Equal(MachineProcessGate.LockPath, standIns.GatePath);
    }

    private static IEnumerable<string> TestSources()
    {
        foreach (string file in Directory.EnumerateFiles(Path.Combine(RepoFiles.Root, "ArenaMode.Tests"), "*.cs", SearchOption.TopDirectoryOnly)) yield return file;
        yield return Path.Combine(RepoFiles.Root, "tools", "OfflineSessionChecks", "HelperTests.cs");
    }

    /// <summary>
    /// A second open of the gate inside a gated test waits for the first until the patience ends: the attribute on a
    /// class and on one of its tests, or a test that takes the gate by hand.
    /// </summary>
    [Fact]
    public void NoTestTakesTheGateTwice()
    {
        var twice = new List<string>();
        int gated = 0;
        foreach (Type type in typeof(MachineProcessGateTests).Assembly.GetTypes())
        {
            bool onClass = type.IsDefined(typeof(MachineProcessGateAttribute), true);
            if (onClass) gated++;
            foreach (MethodInfo method in type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (!method.IsDefined(typeof(MachineProcessGateAttribute), true)) continue;
                gated++;
                if (onClass) twice.Add(type.Name + "." + method.Name);
            }
        }
        Assert.True(twice.Count == 0, "gated on the class and on the test: " + string.Join(", ", twice));
        Assert.True(gated >= 2, "the gate is used by " + gated + " classes or tests");

        int read = 0;
        foreach (string file in TestSources())
        {
            read++;
            string name = Path.GetFileName(file);
            if (name.StartsWith("MachineProcessGate", StringComparison.Ordinal)) continue;
            Assert.False(File.ReadAllText(file).Contains("MachineProcessGate.Acquire(", StringComparison.Ordinal),
                name + " takes the gate by hand; inside a gated test that waits for the test's own gate");
        }
        Assert.True(read > 20, "the test sources were not found");
    }

    /// <summary>
    /// The file names that end in .exe in the two sources that start stand-ins, and how often each stands there. One
    /// that is not here fails the test: a stand-in that gets started needs a name of its own
    /// (<see cref="MachineProcessGate.UniqueGameExeName"/>) unless it has to carry the server's name; a name that only
    /// stands in a request or in text is added here with its number.
    /// </summary>
    private static readonly Dictionary<string, Dictionary<string, int>> KnownExeNames = new()
    {
        [Path.Combine("ArenaMode.Tests", "ArenaSessionHelperProcessTests.cs")] = new()
        {
            ["ping.exe"] = 5, ["cmd.exe"] = 3,                      // the system's, copied or run under their own name
            ["EscapeFromTarkov.exe"] = 2,                           // text of a watch file that is only parsed
            ["here.exe"] = 1, ["missing.exe"] = 1, ["missing2.exe"] = 1, ["x.exe"] = 1, ["path.exe"] = 1, // paths that are never started
        },
        [Path.Combine("tools", "OfflineSessionChecks", "HelperTests.cs")] = new()
        {
            ["ping.exe"] = 4, ["cmd.exe"] = 1, ["powershell.exe"] = 3, // the system's
            ["SPT.Server.exe"] = 3,                                  // the server's name: what the class is gated for
            ["EscapeFromTarkov.exe"] = 2,                            // the game path of two request builders, never started
        },
    };

    [Fact]
    public void StandInGamesGetNamesOfTheirOwnThatAreNotTheGames()
    {
        string a = MachineProcessGate.UniqueGameExeName(), b = MachineProcessGate.UniqueGameExeName();
        Assert.NotEqual(a, b);
        Assert.EndsWith(".exe", a);
        Assert.DoesNotContain("EscapeFromTarkov", a, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(a, Path.GetFileName(a));

        foreach (var (file, known) in KnownExeNames)
        {
            string source = File.ReadAllText(Path.Combine(RepoFiles.Root, file));
            var found = new Dictionary<string, int>();
            foreach (Match literal in Regex.Matches(source, "\"(?:[^\"\\\\\\r\\n]|\\\\.)*\\.exe\""))
            {
                string text = literal.Value.Trim('"');
                string name = text.Substring(text.LastIndexOf('\\') + 1);
                found[name] = found.GetValueOrDefault(name) + 1;
            }
            string Listed(Dictionary<string, int> names) => string.Join(", ", names.OrderBy(n => n.Key, StringComparer.Ordinal).Select(n => n.Key + " x" + n.Value));
            Assert.True(Listed(known) == Listed(found), file + " names other .exe files than the test knows (see KnownExeNames): " + Listed(found));
            Assert.Contains("MachineProcessGate.UniqueGameExeName()", source);
        }
    }
}
