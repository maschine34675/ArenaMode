using System.Diagnostics;
using System.Reflection;
using System.Text.RegularExpressions;

namespace ArenaMode.Tests;

public sealed class MachineProcessGateTests
{
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(150);

    private static string NewGatePath() => Path.Combine(Path.GetTempPath(), "arena-gate-test-" + Guid.NewGuid().ToString("N"), "gate.lock");

    private static void Taken(string path, MachineProcessUse use)
    {
        var refused = Assert.Throws<TimeoutException>(() => MachineProcessGate.Acquire(path, use, Short, "the probe"));
        Assert.Contains("the probe", refused.Message);
        Assert.Contains(path, refused.Message);
    }

    [Fact]
    public async Task ATestThatTakesTheGateAloneKeepsEverybodyOutUntilItLetsGo()
    {
        string path = NewGatePath();
        try
        {
            FileStream first = MachineProcessGate.Acquire(path, MachineProcessUse.Scanned, TimeSpan.FromSeconds(5), "first");
            try
            {
                // In the same process as well: that is what keeps two classes of one host apart.
                Taken(path, MachineProcessUse.Scanned);
                Taken(path, MachineProcessUse.StandIns);

                // A waiter gets it as soon as the holder lets go, on another thread than the holder's.
                Task<FileStream> waiting = Task.Run(() => MachineProcessGate.Acquire(path, MachineProcessUse.Scanned, TimeSpan.FromSeconds(60), "waiter"));
                Assert.NotSame(waiting, await Task.WhenAny(waiting, Task.Delay(250)));
                first.Dispose();
                (await waiting).Dispose();
            }
            finally { first.Dispose(); }
            MachineProcessGate.Acquire(path, MachineProcessUse.StandIns, TimeSpan.FromSeconds(5), "afterwards").Dispose();
        }
        finally { Directory.Delete(Path.GetDirectoryName(path)!, true); }
    }

    [Fact]
    public void HoldersOfStandInsShareTheGateAndKeepATestThatNeedsItAloneOut()
    {
        string path = NewGatePath();
        try
        {
            FileStream a = MachineProcessGate.Acquire(path, MachineProcessUse.StandIns, TimeSpan.FromSeconds(5), "a");
            FileStream b = MachineProcessGate.Acquire(path, MachineProcessUse.StandIns, TimeSpan.FromSeconds(5), "b");
            try
            {
                Taken(path, MachineProcessUse.Scanned);
                a.Dispose();
                Taken(path, MachineProcessUse.Scanned); // the last holder counts
                b.Dispose();
                MachineProcessGate.Acquire(path, MachineProcessUse.Scanned, TimeSpan.FromSeconds(5), "alone").Dispose();
            }
            finally { a.Dispose(); b.Dispose(); }
        }
        finally { Directory.Delete(Path.GetDirectoryName(path)!, true); }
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
            MachineProcessGate.Acquire(path, MachineProcessUse.StandIns, TimeSpan.FromSeconds(5), "a second holder").Dispose();
            Taken(path, MachineProcessUse.Scanned);

            holder.Kill();
            Assert.True(holder.WaitForExit(30000));
            MachineProcessGate.Acquire(path, MachineProcessUse.Scanned, TimeSpan.FromSeconds(30), "after the holder died").Dispose();
        }
        finally
        {
            try { if (!holder.HasExited) { holder.Kill(); holder.WaitForExit(30000); } } catch (Exception) { }
            try { Directory.Delete(Path.GetDirectoryName(path)!, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void TheAttributeTakesTheGateBeforeATestAndLetsGoAfterIt()
    {
        Assert.Equal(MachineProcessUse.Scanned, new MachineProcessGateAttribute().Use); // the careful one is the default

        // As a holder of stand-ins, so that this test does not wait for the process tests of every host to end.
        MethodInfo method = typeof(MachineProcessGateTests).GetMethod(nameof(TheAttributeTakesTheGateBeforeATestAndLetsGoAfterIt))!;
        var gate = new MachineProcessGateAttribute(MachineProcessUse.StandIns);
        gate.Before(method);
        try { Taken(MachineProcessGate.LockPath, MachineProcessUse.Scanned); }
        finally { gate.After(method); }
        gate.After(method); // letting go twice is harmless

        // Taken again by the same object for the next row of a theory.
        gate.Before(method);
        try { Taken(MachineProcessGate.LockPath, MachineProcessUse.Scanned); }
        finally { gate.After(method); }
    }

    /// <summary>A gate on the class and one on the test would wait for each other until the patience ends.</summary>
    [Fact]
    public void NoTestIsGatedTwice()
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
        Assert.True(gated > 0, "the gate is used by nothing");
    }

    [Fact]
    public void TheProcessTestsTakeTheGateAsHoldersOfStandIns()
    {
        var gate = typeof(ArenaSessionHelperProcessTests).GetCustomAttribute<MachineProcessGateAttribute>();
        Assert.NotNull(gate);
        Assert.Equal(MachineProcessUse.StandIns, gate!.Use);
    }

    /// <summary>
    /// The calls through which a test of OfflineSessionHelperTests can reach a scan of the machine's processes by name,
    /// or start a process: stopping the Arena server, the return to the normal session, a whole enter or leave, and a
    /// rebuild over a discarded tree (which must prove the private server absent). A test that makes one of them is
    /// gated alone, whether or not its assertions can tell today. Read from the source, so that a test added later
    /// cannot be forgotten.
    /// </summary>
    private static readonly string[] ScanReachingCalls =
    {
        "StopArenaServer(", "StartNormal(", ".Enter(", ".Leave(", "EnterDirect(", "StopServerCommand(", "StopAfterGameExit(",
        ".Discard(", "RequirePrivateAbsent(", "ProbePrivateServer(", "RequireNoRunningGame(", "FindNormalServer(", "Process.Start(",
    };

    [Fact]
    public void EveryOfflineHelperTestThatCanReachAProcessScanTakesTheGateAlone()
    {
        string source = File.ReadAllText(Path.Combine(RepoFiles.Root, "tools", "OfflineSessionChecks", "HelperTests.cs")).Replace("\r\n", "\n");
        string[] lines = source.Split('\n');
        var tests = new List<string>();
        var reaching = new List<string>();
        var ungated = new List<string>();
        for (int i = 0; i < lines.Length; i++)
        {
            Match method = Regex.Match(lines[i], @"^    public void (\w+)\(");
            if (!method.Success) continue;
            string attributes = "";
            for (int a = i - 1; a >= 0 && lines[a].TrimStart().StartsWith('['); a--) attributes += lines[a] + "\n";
            if (!Regex.IsMatch(attributes, @"\[(Skippable)?(Fact|Theory)\b")) continue;
            int end = Array.IndexOf(lines, "    }", i);
            Assert.True(end > i, "no end found for " + method.Groups[1].Value);
            string body = string.Join("\n", lines, i, end - i);
            tests.Add(method.Groups[1].Value);
            if (!ScanReachingCalls.Any(call => body.Contains(call, StringComparison.Ordinal))) continue;
            reaching.Add(method.Groups[1].Value);
            if (!Regex.IsMatch(attributes, @"^\s*\[MachineProcessGate\]\s*$", RegexOptions.Multiline)) ungated.Add(method.Groups[1].Value);
        }

        Assert.True(tests.Count >= 47, "the test methods of the file were not found (" + tests.Count + ")");
        Assert.True(reaching.Count >= 17, "the calls that reach a scan were not found (" + reaching.Count + ")");
        Assert.True(ungated.Count == 0, "reaches a process scan without [MachineProcessGate]: " + string.Join(", ", ungated));

        // And what the source says is what runs: the same tests carry the attribute, as the one that takes the gate alone.
        foreach (string name in reaching)
        {
            var gate = typeof(OfflineSessionHelperTests).GetMethod(name)?.GetCustomAttribute<MachineProcessGateAttribute>();
            Assert.True(gate != null && gate.Use == MachineProcessUse.Scanned, name);
        }
    }

    [Fact]
    public void StandInGamesGetNamesOfTheirOwnThatAreNotTheGames()
    {
        string a = MachineProcessGate.UniqueGameExeName(), b = MachineProcessGate.UniqueGameExeName();
        Assert.NotEqual(a, b);
        Assert.EndsWith(".exe", a);
        Assert.DoesNotContain("EscapeFromTarkov", a, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(a, Path.GetFileName(a));

        // No test source that starts stand-ins names a game stand-in by a fixed name any more.
        foreach (string file in new[] { Path.Combine("tools", "OfflineSessionChecks", "HelperTests.cs"), Path.Combine("ArenaMode.Tests", "ArenaSessionHelperProcessTests.cs") })
        {
            string source = File.ReadAllText(Path.Combine(RepoFiles.Root, file));
            Assert.DoesNotContain("ArenaC4Game", source);
            Assert.DoesNotMatch(@"File\.Copy\([^;]*ping\.exe[^;]*EscapeFromTarkov", source);
            Assert.Contains("MachineProcessGate.UniqueGameExeName()", source);
        }
    }
}
