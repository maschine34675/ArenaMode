using System.Globalization;
using System.Text;
using System.Reflection;
using System.Text.RegularExpressions;
using ArenaMode;
using ArenaMode.Config;
using ArenaMode.Diagnostics;
using ArenaMode.Performance;
using ArenaMode.Session;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using SPT.Reflection.Patching;
using BundleToken = Diz.DependencyManager.DependencyGraph<Diz.Resources.IEasyBundle>.Token;
using EasyAssets = Diz.Resources.IEasyAssets;
using BundleNode = Diz.DependencyManager.Node<Diz.Resources.IEasyBundle>;

// Compiles the real ArenaRaidBundleHolds and RaidBundleHoldLedger against the stand-ins in Stubs.cs, applies the hooks
// with real Harmony to the stand-in game methods and plays raids through them: worn items of bots and players, overlapping
// pool loads, the end of the raid, the ticks of the menu's loading screen. Nothing here has run in the game; the native
// run belongs to docs/reviews/RAID-BUNDLE-RELEASE-20261130.md.
//
// Every check records its label and the run goes on; the program prints all labels that failed (the mutants of Verify.ps1
// name the label they must trip) and exits 1.
internal static class Program
{
    private static int checks;
    private static readonly List<string> failures = new();
    private static float clock;

    private static void Check(bool value, string label)
    {
        checks++;
        if (!value && !failures.Contains(label)) failures.Add(label);
    }

    private static void Scenario(string name, Action body)
    {
        try { body(); }
        catch (Exception ex) { failures.Add($"scenario {name} threw {ex.GetType().Name}: {ex.Message}"); }
    }

    // ---- State -------------------------------------------------------------------------------------------------

    private const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance;
    private static readonly Type Holds = typeof(ArenaRaidBundleHolds);

    private static object HoldsField(string name) => Holds.GetField(name, Any)!.GetValue(null);
    private static void SetHoldsField(string name, object value) => Holds.GetField(name, Any)!.SetValue(null, value);

    private static object Ledger => HoldsField("Ledger");

    private static int Held(GameWorld world)
        => (int)Ledger.GetType().GetMethod("HeldFor", Any)!.Invoke(Ledger, new object[] { world })!;

    private static bool LedgerEmpty => (bool)Ledger.GetType().GetProperty("IsEmpty", Any)!.GetValue(Ledger)!;

    private static object Scope => HoldsField("_scope");

    /// <summary>The static state of the production class back to its start: what a new game process would have.</summary>
    private static void ResetHolds()
    {
        SetHoldsField("_failed", false);
        SetHoldsField("_world", null);
        SetHoldsField("_scope", null);
        SetHoldsField("_scopeSawToken", false);
        SetHoldsField("_releasedNodes", null);
        SetHoldsField("_followUpAt", -1f);
        SetHoldsField("_nextEvaluationAt", 0f);
        SetHoldsField("_menuSince", -1f);
        SetHoldsField("_keptSeen", 0);
        SetHoldsField("_raidJustEnded", false);
        SetHoldsField("_reason", RaidBundleReleaseReason.Keep);
        SetHoldsField("_reasonText", null);
        SetHoldsField("_warnedUnknown", false);
        SetHoldsField("_arenaRaidSeen", false);
        SetHoldsField("_between", RaidBundleMemory.Unknown);
        SetHoldsField("_betweenKnown", false);
        SetHoldsField("_lowest", RaidBundleMemory.Unknown);
        SetHoldsField("_sampling", false);
        SetHoldsField("_nextSampleAt", 0f);
        SetHoldsField("_need", RaidBundleNeed.Unmeasured);
        SetHoldsField("_needBefore", RaidBundleNeed.Unmeasured);
        var entries = Ledger.GetType().GetField("_entries", Any)!.GetValue(Ledger)!;
        entries.GetType().GetMethod("Clear")!.Invoke(entries, null);
    }

    private static void Begin()
    {
        StubAssets.Reset();
        Log.Clear();
        ResetHolds();
        // The scenarios of the hooks and the release itself run in the mode that releases as soon as a raid is over (the
        // prototype's behaviour); the scenarios of the automatic release choose their own mode.
        Settings.RaidBundleRelease = new ConfigEntry<RaidBundleReleaseMode>(RaidBundleReleaseMode.AfterEveryMatch);
        Settings.RaidBundleReleaseFreeRamGB = new ConfigEntry<float>(RaidBundleReleasePolicy.DefaultFreeRamGB);
        Settings.RaidBundleReleaseFreeVideoGB = new ConfigEntry<float>(RaidBundleReleasePolicy.DefaultFreeVideoGB);
        Plenty();
        SystemMemory.Reads = 0; SystemMemory.Times.Clear(); AllRaids.Clear(); SummaryTimes.Clear();
        Looks = Samples = 0; LookTimes.Clear(); SampleTimes.Clear();
        ArenaSession.IsActive = false; ArenaSession.ArmedForNextRaid = false; ArenaSession.ArmedMap = null;
        ArenaSession.StartedGame = null; ArenaSession.StartedWorld = null;
        ArenaServerClient.HasPendingArm = false; ArenaServerClient.PendingArmToken = null;
        Singleton<GameWorld>.Instance = null; Singleton<AbstractGame>.Instance = null;
        Singleton<EFT.UI.MenuUI>.Instance = null; InGameStatus.InRaid = false; UnityEngine.Component.LookupCalls = 0;
        ArenaLog.DeveloperEnabled = false; ArenaLog.DeveloperLines.Clear();
        Player.ThrowOnGameWorld = false; Player.ThrowAtRead = 0; Player.Reads = 0;
        GameWorld.ThrowOnLocation = false;
        ModulePatch.FailEnable = false;
        clock = 100f;
        UnityEngine.Time.realtimeSinceStartup = clock;
    }

    // ---- The raid ----------------------------------------------------------------------------------------------

    private sealed class Body
    {
        public Player Player = null!;
        public PlayerBody PlayerBody = null!;
        public PlayerBody.SlotView View = null!;
    }

    private static GameWorld NewWorld(string map = "factory4_day", bool controls = true)
    {
        var world = new GameWorld { LocationId = map, _controlBundlesAndPools = controls };
        Singleton<GameWorld>.Instance = world;
        Singleton<AbstractGame>.Instance ??= new AbstractGame();
        return world;
    }

    /// <summary>The loading phase of an Arena raid: armed for this map and confirmed by the server.</summary>
    private static void Arm(string map = "factory4_day")
    {
        ArenaSession.IsActive = false;
        ArenaSession.ArmedForNextRaid = true;
        ArenaSession.ArmedMap = map;
        ArenaServerClient.HasPendingArm = true;
        ArenaServerClient.PendingArmToken = "arm-token";
    }

    private static void Activate(GameWorld world)
    {
        ArenaSession.IsActive = true;
        ArenaSession.ArmedForNextRaid = false;
        ArenaServerClient.HasPendingArm = false;
        ArenaServerClient.PendingArmToken = null;
        ArenaSession.StartedGame = Singleton<AbstractGame>.Instance;
        ArenaSession.StartedWorld = world;
    }

    private static Body NewBody(GameWorld world)
    {
        var body = new PlayerBody();
        var player = new Player { GameWorld = world };
        player.PlayerBody = body;
        body.Parent = player;
        return new Body { Player = player, PlayerBody = body, View = new PlayerBody.SlotView { _playerBody = body } };
    }

    private static Task lastTask = Task.CompletedTask;

    /// <summary>One worn item: the game loads it and drops the token. Returns that token.</summary>
    private static BundleToken Wear(PlayerBody.SlotView view, params string[] paths) => Wear(view, new Item(paths));

    private static BundleToken Wear(PlayerBody.SlotView view, Item item)
    {
        int before = StubAssets.Tokens.Count;
        try { lastTask = view.CreateItemAsync(item); }
        catch (Exception ex) { failures.Add("a failing hook never escapes into the game's code (" + ex.Message + ")"); return null!; }
        var token = StubAssets.Tokens.Count > before ? StubAssets.Tokens[before] : null!;
        StubAssets.Frame(); // the graph's next update applies the retain; a bundle that is not held is loaded by it
        return token;
    }

    /// <summary>Every held bundle finishes loading and the graph updates until every living token has seen it.</summary>
    private static void FinishAll() => StubAssets.FinishAll();

    private static void Pump(int ticks, float step = 0.05f)
    {
        for (int i = 0; i < ticks; i++) At(clock + step);
    }

    private static void End(GameWorld world, int ticks = 10)
    {
        world.Destroyed = true;
        Pump(ticks);
    }

    private sealed record Sum(int Released, int Captured, int Worn, int Pool, int Already, int Abandoned, int Failed, int Loads, int Tokens);

    // Groups: 1 released, 2 captured, 3 seconds, 4 kept seconds, 5 raids still kept, 6 reason, 7 worn items, 8 pool tokens, 9 already
    // released, 10 abandoned, 11 failed, 12 loads seen, 13 tokens seen.
    private static readonly Regex SummaryLine = new(
        @"^Arena raid bundle release: (\d+) of (\d+) holds released in ([\d.,]+) s, kept (\d+) s, (\d+) raids still kept; reason: (.+?) " +
        @"\((\d+) worn items, (\d+) replaced pool tokens; " +
        @"(\d+) already released, (\d+) still loading and left, (\d+) failed; loads seen (\d+), tokens seen (\d+)\)$");

    private static List<Match> SummaryMatches() => Log.Debugs.Select(line => SummaryLine.Match(line)).Where(m => m.Success).ToList();

    private static Sum ToSum(Match m)
        => new(Int(m, 1), Int(m, 2), Int(m, 7), Int(m, 8), Int(m, 9), Int(m, 10), Int(m, 11), Int(m, 12), Int(m, 13));

    private static List<Sum> Summaries() => SummaryMatches().Select(ToSum).ToList();

    /// <summary>The one summary of a run; a run without exactly one reads as a summary of minus ones, so that the check names itself.</summary>
    private static Sum OnlySummary()
    {
        var all = Summaries();
        return all.Count == 1 ? all[0] : new Sum(-1, -1, -1, -1, -1, -1, -1, -1, -1);
    }

    private static int Int(Match m, int group) => int.Parse(m.Groups[group].Value, CultureInfo.InvariantCulture);

    private static readonly Regex FollowLine = new(
        @"^Arena raid bundle release, 10 s later: (\d+) of (\d+) released bundles are still held, (\d+) are loaded$");

    private const string FollowPrefix = "Arena raid bundle release, 10 s later: ";

    /// <summary>The lines of the follow-up report, without their prefix, in the order they were logged.</summary>
    private static List<string> FollowLines() => Log.Debugs.Where(line => line.StartsWith(FollowPrefix)).Select(line => line.Substring(FollowPrefix.Length)).ToList();

    private static List<string> FollowUps() => Log.Debugs.Where(line => FollowLine.IsMatch(line)).ToList();

    private static void Hygiene(string where)
    {
        StubAssets.Settle(); // what the game's updates would make of every queued retain and release
        if (StubAssets.UpdateThrows > 0) failures.Add($"the graph's update threw in {where}: {StubAssets.LastUpdateError}");
        Check(StubAssets.UpdateThrows == 0, "the graph's update never throws");
        Check(StubAssets.DoubleReleases == 0 && StubAssets.MinCount() >= 0,
            "reference counts never go below zero and no token is released twice");
        Check(Log.Infos.Count == 0, "the Info log level is never used");
    }

    // ---- Checks ------------------------------------------------------------------------------------------------

    private static string Normalized(string key)
    {
        var path = Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == key).Value!;
        return Regex.Replace(StripComments(File.ReadAllText(path)), @"\s+", " ");
    }

    /// <summary>The source without its // and /* */ comments (string and character literals are left alone), so that a call that was
    /// commented out is not found.</summary>
    private static string StripComments(string text)
    {
        var result = new StringBuilder();
        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            char next = i + 1 < text.Length ? text[i + 1] : '\0';
            if (c == '/' && next == '/')
            {
                while (i < text.Length && text[i] != '\n') i++;
            }
            else if (c == '/' && next == '*')
            {
                int end = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? text.Length : end + 2;
                result.Append(' ');
            }
            else if (c == '"')
            {
                bool verbatim = false;
                for (int k = i - 1; k >= 0 && (text[k] == '@' || text[k] == '$'); k--) if (text[k] == '@') verbatim = true;
                int j = i + 1;
                while (j < text.Length)
                {
                    if (verbatim && text[j] == '"' && j + 1 < text.Length && text[j + 1] == '"') { j += 2; continue; }
                    if (!verbatim && text[j] == '\\') { j += 2; continue; }
                    if (text[j] == '"') break;
                    j++;
                }
                j = Math.Min(j + 1, text.Length);
                result.Append(text, i, j - i);
                i = j;
            }
            else if (c == '\'')
            {
                int j = i + 1;
                j += j < text.Length && text[j] == '\\' ? 2 : 1;
                j = Math.Min(j + 1, text.Length);
                result.Append(text, i, j - i);
                i = j;
            }
            else
            {
                result.Append(c);
                i++;
            }
        }
        return result.ToString();
    }

    /// <summary>The braces of the method that starts with <paramref name="signature"/> (in normalized text), or "" when it is not there.</summary>
    private static string MethodBody(string text, string signature)
    {
        int at = text.IndexOf(signature, StringComparison.Ordinal);
        if (at < 0) return "";
        int open = text.IndexOf('{', at);
        if (open < 0) return "";
        int depth = 0;
        for (int i = open; i < text.Length; i++)
        {
            if (text[i] == '{') depth++;
            else if (text[i] == '}' && --depth == 0) return text.Substring(open, i - open + 1);
        }
        return "";
    }

    private static MethodBase Target(string patch)
        => (MethodBase)typeof(ArenaRaidBundleHoldPatches).GetNestedType(patch, Any)!.GetMethod("GetTargetMethod", Any)!
            .Invoke(Activator.CreateInstance(typeof(ArenaRaidBundleHoldPatches).GetNestedType(patch, Any)!), null)!;

    private static void Wiring()
    {
        var scope = Target("ArenaRaidBundleHoldLoadScopePatch");
        Check(scope != null && scope.Name == "CreateItemAsync" && scope.DeclaringType == typeof(PlayerBody.SlotView)
            && scope.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { typeof(Item) }),
            "the scope patch targets PlayerBody.SlotView.CreateItemAsync(Item)");
        var token = Target("ArenaRaidBundleHoldWornItemPatch");
        Check(token != null && token.Name == "GetAllBundleTokens" && token.DeclaringType == typeof(ItemExtensions)
            && token.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { typeof(Item) }),
            "the token patch targets ItemExtensions.GetAllBundleTokens(Item)");
        var pool = Target("ArenaRaidBundleHoldPoolTokenPatch");
        Check(pool != null && pool.Name == "AddToken" && pool.DeclaringType == typeof(ObjectsFactory.Pools)
            && pool.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { typeof(ResourceKey), typeof(BundleToken) }),
            "the pool patch targets ObjectsFactory.Pools.AddToken(ResourceKey, token)");

        var scopePatch = typeof(ArenaRaidBundleHoldPatches).GetNestedType("ArenaRaidBundleHoldLoadScopePatch", Any)!;
        Check(scopePatch.GetMethod("Prefix", Any)!.GetCustomAttribute<PatchPrefixAttribute>() != null
            && scopePatch.GetMethod("Finalizer", Any)!.GetCustomAttribute<PatchFinalizerAttribute>() != null,
            "the scope is entered by a prefix and left by a finalizer");

        var plugin = Normalized("PluginText");
        var load = MethodBody(plugin, "private void InitializeRuntime()");
        var frame = MethodBody(plugin, "private void UpdateRuntime()");
        Check(load != "" && load.Contains("Performance.ProfileBuildBudget.Initialize(); Performance.ArenaRaidBundleHolds.Enable();"),
            "Plugin.Load enables the raid bundle release directly after the profile build budget");
        Check(Regex.Matches(plugin, Regex.Escape("Performance.ArenaRaidBundleHolds.Tick();")).Count == 1,
            "the plugin ticks the raid bundle release once per frame");
        Check(frame != "" && Regex.Matches(frame, Regex.Escape("Performance.ArenaRaidBundleHolds.Tick();")).Count == 1,
            "the plugin ticks the raid bundle release inside UpdateRuntime");
        Check(Regex.Matches(plugin, Regex.Escape("ArenaRaidBundleHolds.Enable()")).Count == 1, "the plugin enables the raid bundle release once");
        Check(load != "" && Regex.Matches(load, Regex.Escape("Performance.ArenaRaidBundleHolds.Enable();")).Count == 1,
            "the plugin enables the raid bundle release inside InitializeRuntime");
        var settings = Normalized("SettingsText");
        Check(settings.Contains("own behaviour: nothing is given back, not even what is kept at that moment. Nothing is released"),
            "the setting text says that Off gives nothing back, not even what is kept");
        Check(settings.Contains("while a raid loads or runs, and ordinary raids are not touched."),
            "the setting text says that nothing is released while a raid loads or runs");
        Check(settings.Contains("RaidBundleRelease = config.Bind( \"Performance\", \"RaidBundleRelease\", Performance.RaidBundleReleaseMode.WhenMemoryIsTight, \"The game never unloads"),
            "the release mode is WhenMemoryIsTight by default");
        Check(Regex.IsMatch(settings, @"RaidBundleReleaseFreeRamGB = config\.Bind\( ""Performance"", ""RaidBundleReleaseFreeRamGB"", Performance\.RaidBundleReleasePolicy\.DefaultFreeRamGB, new ConfigDescription\("),
            "the free RAM floor defaults to the policy's default");
        Check(Regex.IsMatch(settings, @"""RaidBundleReleaseFreeRamGB"",[^;]*?new AcceptableValueRange<float>\(Performance\.RaidBundleReleasePolicy\.MinFreeGB, Performance\.RaidBundleReleasePolicy\.MaxFreeGB\)\)\);"),
            "the free RAM floor has the policy's range");
        Check(Regex.IsMatch(settings, @"RaidBundleReleaseFreeVideoGB = config\.Bind\( ""Performance"", ""RaidBundleReleaseFreeVideoGB"", Performance\.RaidBundleReleasePolicy\.DefaultFreeVideoGB, new ConfigDescription\("),
            "the free video memory floor defaults to the policy's default");
        Check(Regex.IsMatch(settings, @"""RaidBundleReleaseFreeVideoGB"",[^;]*?new AcceptableValueRange<float>\(Performance\.RaidBundleReleasePolicy\.MinFreeGB, Performance\.RaidBundleReleasePolicy\.MaxFreeGB\)\)\);"),
            "the free video memory floor has the policy's range");
        Check(settings.Contains("measures how much memory a raid takes at its \" + \"peak, and gives the oldest match's back, between raids, when the next raid would not leave \" + \"enough free (the two values below; the page file must not run out either)."),
            "the setting text says that the release is measured against what a raid takes at its peak");
        Check(settings.Contains("how much RAM should still be free at the peak of the next raid."),
            "the free RAM setting text names the peak of the next raid");
        Check(settings.Contains("how much of the graphics card's memory should still be free of textures \" + \"at the peak of the next raid."),
            "the free video memory setting text names the peak of the next raid");
        Check(!settings.Contains("RaidBundleReleaseVideoPercent"), "the video memory share setting is gone");
        Check(!settings.Contains("ReleaseRaidBundles"), "the old on/off setting is gone");
        var menu = Normalized("MenuText");
        Check(menu.Contains("I(\"RaidBundleRelease\", \"Release Raid Models\")"), "the release mode has its menu entry");
        Check(menu.Contains("I(\"RaidBundleReleaseFreeRamGB\", \"Release Raid Models: Free RAM At A Raid's Peak (GB)\")"), "the free RAM floor has its menu entry");
        Check(menu.Contains("I(\"RaidBundleReleaseFreeVideoGB\", \"Release Raid Models: Free Video Memory At A Raid's Peak (GB)\")"), "the free video memory floor has its menu entry");

        // The real kernel32 read is not compiled here (the stand-in answers what the test sets); its file is read as text.
        var memory = Normalized("MemoryText");
        Check(memory.Contains("[DllImport(\"kernel32.dll\", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);"),
            "SystemMemory imports GlobalMemoryStatusEx from kernel32");
        Check(memory.Contains("Length = (uint)Marshal.SizeOf(typeof(MemoryStatusEx))"), "SystemMemory sizes the status structure");
        Check(memory.Contains("[DllImport(\"advapi32.dll\", CharSet = CharSet.Unicode)] private static extern int RegGetValueW(IntPtr key, string subKey, string value, uint flags, IntPtr type, byte[] data, ref uint size);"),
            "SystemMemory imports RegGetValueW from advapi32");
        Check(memory.Contains("freeRamBytes = (long)status.AvailPhys; freeCommitBytes = RaidBundlePageFile.FreeCommit((long)status.AvailPageFile, (long)status.TotalPageFile - (long)status.TotalPhys, PagingFiles()); return;"),
            "SystemMemory answers free physical memory and, through RaidBundlePageFile.FreeCommit, the commit that can still be had");
        Check(memory.Contains("freeRamBytes = -1; freeCommitBytes = -1; if (_unavailable) return;"),
            "SystemMemory answers -1 for both after a failed memory call and does not try it again");
        Check(Regex.IsMatch(memory, @"catch \(Exception\) \{[^{}]*\} _unavailable = true; \}"),
            "SystemMemory remembers a failed memory call");
        Check(memory.Contains("if (_pagingFilesRead) return _pagingFiles; _pagingFilesRead = true;"),
            "SystemMemory reads the page-file lines once");
        Check(memory.Contains("RegistryMultiString = 0x00000020;") && memory.Contains(@"Session Manager" + @"\Memory Management") && memory.Contains("\"PagingFiles\", RegistryMultiString"),
            "SystemMemory reads the registry value PagingFiles as a multi-string");
    }

    private static void EnableChecks()
    {
        Begin();
        int enabled = ModulePatch.Enabled;
        ArenaRaidBundleHolds.Enable();
        Check(ModulePatch.Enabled == enabled + 3 && Log.Warned.Count == 0, "Enable applies the three hooks without a warning");
        Check(ModulePatch.Applied.Count == 3, "each hook is a patch of its own");
    }

    private static void ArmedLoading(bool developer)
    {
        Begin();
        ArenaLog.DeveloperEnabled = developer;
        var world = NewWorld(); Arm();
        var b1 = NewBody(world); var b2 = NewBody(world);
        var t1 = Wear(b1.View, "vest", "helmet");
        Check(Held(world) == 1, "a worn item of a raid player in the armed loading phase is captured");
        Check(ReferenceEquals(StubAssets.Tokens[0], t1) && StubAssets.Tokens.Count == 1,
            "the hook adds no retain of its own: the game's one token");
        var t2 = Wear(b2.View, "vest", "rig");
        Check(Held(world) == 2, "every worn item of every body is captured");
        Check(StubAssets.Count("vest") == 2 && StubAssets.Count("helmet") == 1 && StubAssets.Count("rig") == 1,
            "capturing leaves the reference counts as the game made them");
        Check(!lastTask.IsFaulted, "a captured load is the game's load");
        Check(Scope == null, "the scope is cleared after a load");

        var pools = new ObjectsFactory.Pools();
        Singleton<ObjectsFactory>.Instance._pools[PoolsCategory.Raid] = pools;
        var poolToken = StubAssets.Retain(new[] { "vest" });
        pools.AddToken(new ResourceKey("vest"), poolToken);
        Check(Held(world) == 2, "the first token of a pool key is no replacement");
        FinishAll();
        // The game's singleton does not point at the raid's world here, so that the ledger alone has to know that it lives.
        Singleton<GameWorld>.Instance = null;
        Pump(40);
        Check(StubAssets.ReleaseCalls == 0 && !t1._released && !t2._released, "nothing is released while the raid's world lives");

        world.Destroyed = true;
        Pump(1);
        Check(HoldsField("_world") == null && !LedgerEmpty, "the destroyed raid world is dropped by the latch at once, while its holds are still kept");
        Check(StubAssets.ReleaseCalls == 0, "nothing is released in the frame the world is noticed gone");
        Pump(1);
        Check(StubAssets.ReleaseCalls == 0 && !t1._released && !t2._released, "nothing is released before the third tick after the world is noticed gone");
        Pump(1);
        Check(t1._released && t2._released, "the holds are released in the third tick after the world is noticed gone");
        Pump(7);
        Check(t1._released && t2._released, "a captured hold is released after the raid's world is destroyed");
        Check(StubAssets.ReleaseCalls == 2 && !poolToken._released, "the pool's own token is never released by us");
        Check(StubAssets.Count("vest") == 1 && StubAssets.Count("helmet") == 0 && StubAssets.Count("rig") == 0,
            "the released holds take back exactly the leaked retains");
        Check(!StubAssets.Loaded("helmet") && !StubAssets.Loaded("rig") && StubAssets.Loaded("vest"),
            "a bundle nobody holds is unloaded and a bundle the pool holds stays loaded");
        var summaries = Summaries();
        Check(summaries.Count == 1 && summaries[0] == new Sum(2, 2, 2, 0, 0, 0, 0, 2, 2),
            "one summary names what the raid's holds came to");
        Check(Log.Warned.Count == 0, "a raid whose hooks fired logs no warning");
        Check((bool)(HoldsField("_world") == null), "the raid world is forgotten with the summary");
        Check(FollowUps().Count == 0, "the follow-up line waits for ten seconds");

        if (developer)
        {
            Check(HoldsField("_releasedNodes") != null, "in developer mode the released bundles are noted for the follow-up");
            clock += 9f; Pump(1);
            Check(FollowUps().Count == 0, "the follow-up line is not early");
            clock += 2f; Pump(1);
            Check(FollowUps().Count == 1 && FollowUps()[0].EndsWith("10 s later: 1 of 3 released bundles are still held, 1 are loaded"),
                "ten seconds later one line says how many released bundles are still held");
            Check(FollowLines().Count == 3 && FollowLines()[1] == "1 bundles loaded in all; 1 pool tokens (1 without a pool, 1 bundle holds in those), " +
                "0 list tokens, 0 holds kept for other raids; 0 bundles with holds of unlisted holders (0 holds), 0 of them among the released ones; 0 bundles with fewer holds than listed"
                && FollowLines()[2] == "unlisted holders: ",
                "the follow-up's second line takes the pool apart from what the released bundles are still held by");
            Check(HoldsField("_releasedNodes") == null, "the released bundles are forgotten after the follow-up");
        }
        else
        {
            Check(HoldsField("_releasedNodes") == null && (float)HoldsField("_followUpAt") < 0f,
                "outside developer mode the released bundles are not noted and no follow-up is scheduled");
            clock += 30f; Pump(1);
            Check(FollowUps().Count == 0 && FollowLines().Count == 0, "outside developer mode there is no follow-up line");
        }

        Pump(20, 1f);
        Check(FollowUps().Count == (developer ? 1 : 0), "the follow-up line comes once");
        Check(ArenaLog.DeveloperLines.Count == 0, "the developer line is not even built outside developer mode");
        Hygiene("armed loading");
    }

    private static void DeveloperLine()
    {
        Begin();
        ArenaLog.DeveloperEnabled = true;
        var world = NewWorld(); Arm();
        var body = NewBody(world);
        Wear(body.View, "a"); Wear(body.View, "b");
        StubAssets.Retain(new[] { "a" }); // something else holds a
        FinishAll();
        End(world);
        Pump(1, 11f);
        Check(Log.Infos.Count == 0 && FollowLines().Count == 3 && FollowLines()[2] == "unlisted holders: a x1",
            "in developer mode the follow-up names what still holds a bundle, at the Debug level");
        Check(FollowUps().Count == 1 && FollowUps()[0].EndsWith("10 s later: 1 of 2 released bundles are still held, 1 are loaded"),
            "the follow-up counts the released bundles something else holds");
    }

    private static void ActivePhase()
    {
        Begin();
        var world = NewWorld(); Activate(world);
        var b = NewBody(world);
        Wear(b.View, "a");
        Check(Held(world) == 1, "a worn item of a raid player in the active phase is captured");

        // Loading, then the raid becomes active: the same world goes on being captured.
        Begin();
        world = NewWorld(); Arm();
        b = NewBody(world);
        Wear(b.View, "a");
        Activate(world);
        Wear(b.View, "b");
        Check(Held(world) == 2, "a raid that turns from loading to active goes on being captured");
        FinishAll(); End(world);
        Check(StubAssets.ReleaseCalls == 2 && OnlySummary().Released == 2, "both phases' holds are released");

        Begin();
        world = NewWorld(); Activate(world);
        ArenaSession.StartedWorld = new GameWorld { LocationId = "factory4_day", _controlBundlesAndPools = true }; // another raid started
        Wear(NewBody(world).View, "a");
        Check(Held(world) == 0, "an active session with another world than the started one captures nothing");

        Begin();
        world = NewWorld(); Activate(world);
        Singleton<AbstractGame>.Instance = new AbstractGame();
        Wear(NewBody(world).View, "a");
        Check(Held(world) == 0, "an active session with another game than the started one captures nothing");

        Begin();
        world = NewWorld(); Activate(world);
        ArenaSession.IsActive = false; // neither armed nor active
        Wear(NewBody(world).View, "a");
        Check(Held(world) == 0, "a session that is neither armed nor active captures nothing");
        Hygiene("active");
    }

    private static void OutsideTheScope()
    {
        Begin();
        var world = NewWorld(); Arm();
        var b = NewBody(world);
        Wear(b.View, "worn");
        Check(Held(world) == 1, "the loads of a tracked world are captured");
        int before = StubAssets.Tokens.Count;
        var weapon = new Item("weapon").GetAllBundleTokens();
        Check(Held(world) == 1, "a token fetched outside CreateItemAsync (WeaponPreview) is not captured");
        Check(!Log.Warned.Any(), "a token fetched outside CreateItemAsync is no failure");
        StubAssets.Settle();
        Check(ReferenceEquals(weapon, StubAssets.Tokens.Last()) && StubAssets.Tokens.Count == before + 1 && StubAssets.Count("weapon") == 1,
            "the hook returns the game's token and adds no retain");
        FinishAll(); End(world);
        Check(!weapon._released && StubAssets.Count("weapon") == 1, "a token outside CreateItemAsync is never released by us");
        Check(OnlySummary().Released == 1, "only the worn item is released");
        Hygiene("outside the scope");
    }

    private static void WhoseBody()
    {
        Begin();
        var world = NewWorld(); Arm();
        var raidBody = NewBody(world);
        Wear(raidBody.View, "worn");

        var menu = new PlayerBody.SlotView { _playerBody = new PlayerBody() };
        Wear(menu, "menu");
        Check(Held(world) == 1, "a menu or preview body without a player is not captured");

        var child = new PlayerBody { Parent = raidBody.Player };
        Wear(new PlayerBody.SlotView { _playerBody = child }, "child");
        Check(Held(world) == 1, "a body whose player's PlayerBody is another body is not captured");

        var dead = NewBody(world);
        dead.PlayerBody.Destroyed = true;
        Wear(dead.View, "dead");
        Check(Held(world) == 1, "a destroyed body counts as no player's body");

        var other = new GameWorld { LocationId = "factory4_day", _controlBundlesAndPools = true };
        Wear(NewBody(other).View, "stray");
        Check(Held(world) == 1 && Held(other) == 0, "a body of a player that belongs to another world is not captured");

        Wear(new PlayerBody.SlotView { _playerBody = null }, "no body");
        Check(Held(world) == 1 && !Log.Warned.Any(), "a view without a body is no failure");
        FinishAll(); End(world);
        var summaries = Summaries();
        Check(summaries.Count == 1 && summaries[0].Loads == 1 && summaries[0].Tokens == 1 && summaries[0].Released == 1,
            "loads of bodies that are not the raid's are not counted either");
        Hygiene("whose body");
    }

    private static void WorldKinds()
    {
        Begin();
        var world = NewWorld(controls: false); Arm();
        Wear(NewBody(world).View, "a");
        Check(Held(world) == 0, "a world that does not own bundles and pools (hideout, narrate) is not captured");
        End(world);
        Check(StubAssets.ReleaseCalls == 0 && Summaries().Count == 0, "such a world is not tracked and releases nothing");

        Begin();
        world = NewWorld(controls: false); Activate(world);
        Wear(NewBody(world).View, "a");
        Check(Held(world) == 0, "an active session in a world without its own bundles captures nothing");

        Begin();
        world = NewWorld(); Arm();
        Singleton<GameWorld>.Instance = null;
        Wear(NewBody(world).View, "a");
        Check(Held(world) == 0 && !Log.Warned.Any(), "a world that is not the game's world singleton is not captured (no singleton)");
        Singleton<GameWorld>.Instance = NewWorld();
        Wear(NewBody(world).View, "b");
        Check(Held(world) == 0, "a world that is not the game's world singleton is not captured (another world)");
        Hygiene("world kinds");
    }

    private static void OrdinaryRaid()
    {
        Begin();
        var world = NewWorld(); // not armed, not active
        var bodies = Enumerable.Range(0, 3).Select(_ => NewBody(world)).ToList();
        var tokens = bodies.Select(b => Wear(b.View, "vest", "helmet")).ToList();
        var direct = new Item("gun").GetAllBundleTokens();
        var pools = new ObjectsFactory.Pools();
        var key = new ResourceKey("pooled");
        var p1 = StubAssets.Retain(new[] { "pooled" }); var p2 = StubAssets.Retain(new[] { "pooled" });
        pools.AddToken(key, p1); pools.AddToken(key, p2);
        Check(Held(world) == 0, "an ordinary raid captures nothing");
        Check(tokens.All(t => t != null && !t._released) && StubAssets.Tokens.Count == 3 + 1 + 2,
            "an ordinary raid's tokens are the game's: not released, no extra retain");
        Check(ReferenceEquals(direct, StubAssets.Tokens[3]) && ReferenceEquals(pools.PoolsDictionary[key].BundleToken, p2),
            "an ordinary raid's results are the game's: the same token, the pool keeps the new one");
        StubAssets.Settle();
        Check(StubAssets.Count("vest") == 3 && StubAssets.Count("helmet") == 3 && StubAssets.Count("gun") == 1 && StubAssets.Count("pooled") == 2,
            "an ordinary raid's reference counts are the game's");
        FinishAll(); End(world, 40);
        Check(StubAssets.ReleaseCalls == 0 && StubAssets.Count("vest") == 3, "an ordinary raid releases nothing");
        Check(Log.Debugs.Count == 0 && Log.Warned.Count == 0 && Log.Infos.Count == 0, "an ordinary raid logs nothing");
        Check(LedgerEmpty, "an ordinary raid tracks nothing");

        Begin();
        world = NewWorld("factory4_day"); Arm("bigmap");
        Wear(NewBody(world).View, "a");
        Check(Held(world) == 0 && LedgerEmpty, "an armed session for another map captures nothing");

        Begin();
        world = NewWorld("factory4_day"); Arm("FACTORY4_DAY");
        Wear(NewBody(world).View, "a");
        Check(Held(world) == 1, "the armed map is compared ignoring case");

        Begin();
        world = NewWorld(); Arm(); ArenaSession.ArmedForNextRaid = false;
        Wear(NewBody(world).View, "a");
        Check(Held(world) == 0, "a session that is not armed captures nothing");

        Begin();
        world = NewWorld(); Arm(); ArenaServerClient.HasPendingArm = false;
        Wear(NewBody(world).View, "a");
        Check(Held(world) == 0, "an arm the server has not confirmed captures nothing");

        Begin();
        world = NewWorld(); Arm(); ArenaServerClient.PendingArmToken = "";
        Wear(NewBody(world).View, "a");
        Check(Held(world) == 0, "an arm without a token captures nothing");

        Begin();
        world = NewWorld(); Arm(); ArenaSession.ArmedMap = "";
        Wear(NewBody(world).View, "a");
        Check(Held(world) == 0, "an arm without a map captures nothing");

        Begin();
        world = NewWorld(); Arm(); ArenaSession.IsActive = true; // active, but not the started raid
        Wear(NewBody(world).View, "a");
        Check(Held(world) == 0, "an active session that is not this raid's is not the armed phase");
        Hygiene("ordinary");
    }

    private static void AnotherThread()
    {
        Begin();
        var world = NewWorld(); Arm();
        var body = NewBody(world);
        var item = new Item("a");
        Task.Run(() => { _ = body.View.CreateItemAsync(item); }).Wait();
        Check(Held(world) == 0 && LedgerEmpty, "a load on another thread is not captured");
        Check(Scope == null, "a load on another thread leaves no scope behind");

        var pools = new ObjectsFactory.Pools();
        var key = new ResourceKey("k");
        pools.AddToken(key, StubAssets.Retain(new[] { "k" }));
        Wear(body.View, "b");
        Check(Held(world) == 1, "the main thread is captured as before");
        var replacement = StubAssets.Retain(new[] { "k" });
        Task.Run(() => pools.AddToken(key, replacement)).Wait();
        Check(Held(world) == 1, "a pool token replaced on another thread is not captured");
        Check(ReferenceEquals(pools.PoolsDictionary[key].BundleToken, replacement), "the other thread's AddToken is the game's");

        // An overlapping load on another thread, started inside the synchronous part of a main-thread load.
        Begin();
        world = NewWorld(); Arm();
        var main = NewBody(world);
        var menuView = new PlayerBody.SlotView { _playerBody = new PlayerBody() };
        var outerItem = new Item("outer");
        outerItem.BeforeToken = () => Task.Run(() => { _ = menuView.CreateItemAsync(new Item("menu")); }).Wait();
        Wear(main.View, outerItem);
        Check(StubAssets.Tokens.Count == 2, "the overlapping load on another thread ran");
        Check(Held(world) == 1, "an overlapping load on another thread leaves the main thread's scope alone");
        Check(Scope == null, "the scopes are cleared after an overlapping load on another thread");
        Hygiene("thread");
    }

    private static void Setting()
    {
        Begin();
        var world = NewWorld(); Arm();
        Settings.RaidBundleRelease.Value = RaidBundleReleaseMode.Off;
        Wear(NewBody(world).View, "a");
        var pools = new ObjectsFactory.Pools();
        pools.AddToken(new ResourceKey("k"), StubAssets.Retain(new[] { "k" }));
        pools.AddToken(new ResourceKey("k"), StubAssets.Retain(new[] { "k" }));
        Check(Held(world) == 0 && LedgerEmpty, "with the mode Off nothing is captured");

        Begin();
        world = NewWorld(); Arm();
        Settings.RaidBundleRelease = null;
        Wear(NewBody(world).View, "a");
        Check(Held(world) == 0 && !Log.Warned.Any(), "an unset setting captures nothing and is no failure");

        Begin();
        world = NewWorld(); Arm();
        var b = NewBody(world);
        var kept = Wear(b.View, "a");
        Settings.RaidBundleRelease.Value = RaidBundleReleaseMode.Off;
        Wear(b.View, "b");
        Check(Held(world) == 1, "after the mode is switched to Off nothing more is captured");
        Pump(5);
        FinishAll(); End(world, 40);
        Check(!kept._released && StubAssets.ReleaseCalls == 0 && Summaries().Count == 0,
            "what was kept before a switch to Off stays kept");
        Pump(400, 0.25f); // 100 s
        Check(!kept._released && StubAssets.ReleaseCalls == 0 && Summaries().Count == 0 && !LedgerEmpty,
            "what was kept before a switch to Off stays kept for as long as the mode is Off");
        Settings.RaidBundleRelease.Value = RaidBundleReleaseMode.AfterEveryMatch;
        Pump(60, 0.25f);
        Check(kept._released && StubAssets.ReleaseCalls == 1, "with the mode changed back what was kept is released");
        Check(Summaries().Count == 1 && Summaries()[0].Released == 1, "and reports it");
        Hygiene("setting");
    }

    // What another mod's prefix on Pools.AddToken does in the scenario below.
    private static string foreignPoolFix = "";

    private static bool ForeignPoolPrefix(ObjectsFactory.Pools __instance, ResourceKey __0, BundleToken __1)
    {
        if (!__instance.PoolsDictionary.TryGetValue(__0, out var data) || data?.BundleToken == null
            || data.BundleToken._released || ReferenceEquals(data.BundleToken, __1)) return true;
        if (foreignPoolFix == "keeps")
        {
            // EngineFixes 0.30: the live existing token stays in the pool, the incoming one is released, the game's code is skipped.
            __1.Release();
            return false;
        }
        if (foreignPoolFix == "releases") data.BundleToken.Release(); // the other possible fix: drop the old one, let the game store the new one
        return true;
    }

    private static void PoolTokensNextToAnotherFix()
    {
        var target = typeof(ObjectsFactory.Pools).GetMethod(nameof(ObjectsFactory.Pools.AddToken))!;
        var prefix = typeof(Program).GetMethod(nameof(ForeignPoolPrefix), BindingFlags.Static | BindingFlags.NonPublic)!;
        foreach (string fix in new[] { "keeps", "releases" })
        foreach (bool first in new[] { true, false })
        {
            string where = fix + (first ? ", its prefix before Arena's" : ", its prefix after Arena's");
            Begin();
            var world = NewWorld(); Arm();
            foreignPoolFix = fix;
            var foreign = new HarmonyLib.Harmony("RaidBundleReleaseChecks.foreign." + fix + "." + first);
            foreign.Patch(target, prefix: new HarmonyLib.HarmonyMethod(prefix) { priority = first ? HarmonyLib.Priority.First : HarmonyLib.Priority.Last });
            try
            {
                var pools = new ObjectsFactory.Pools();
                var key = new ResourceKey("kept");
                var old = StubAssets.Retain(new[] { "kept" }); var incoming = StubAssets.Retain(new[] { "kept" });
                pools.AddToken(key, old);
                pools.AddToken(key, incoming);
                StubAssets.Settle();
                var owned = pools.PoolsDictionary[key].BundleToken;
                Check(fix == "keeps" ? ReferenceEquals(owned, old) && incoming._released && !old._released
                                     : ReferenceEquals(owned, incoming) && old._released && !incoming._released,
                    "the other mod fixed the overwrite itself (" + where + ")");
                Check(Held(world) == 0, "a pool token another mod's fix accounts for is not captured (" + where + ")");
                Check(StubAssets.Count("kept") == 1, "one reference is left, the pool's (" + where + ")");
                FinishAll();
                End(world);
                Check(!owned._released && StubAssets.Count("kept") == 1 && StubAssets.Loaded("kept"),
                    "the token the pool owns is not released after the raid (" + where + ")");
                owned.Release();
                StubAssets.Settle();
                Check(StubAssets.Count("kept") == 0 && !StubAssets.Loaded("kept"), "the pool's own release unloads the bundle (" + where + ")");
            }
            finally { foreign.UnpatchAll(foreign.Id); foreignPoolFix = ""; }
            Hygiene("pool next to another fix: " + where);
        }

        // Without the other mod the same two calls are the game's overwrite again.
        Begin();
        var plainWorld = NewWorld(); Arm();
        var plainPools = new ObjectsFactory.Pools();
        var plainKey = new ResourceKey("kept");
        var dropped = StubAssets.Retain(new[] { "kept" });
        plainPools.AddToken(plainKey, dropped); plainPools.AddToken(plainKey, StubAssets.Retain(new[] { "kept" }));
        Check(Held(plainWorld) == 1, "after the other mod's patch is gone the overwritten token is captured again");
        FinishAll(); End(plainWorld);
        Check(dropped._released, "and released after the raid");
        plainPools.PoolsDictionary[plainKey].BundleToken.Release();
        Hygiene("pool after another fix");
    }

    private static void PoolTokens()
    {
        Begin();
        var world = NewWorld(); Arm();
        var pools = new ObjectsFactory.Pools();
        var key = new ResourceKey("gun");
        var t1 = StubAssets.Retain(new[] { "gun" });
        pools.AddToken(key, t1);
        Check(Held(world) == 0, "the first token of a key is not a replacement");
        var t2 = StubAssets.Retain(new[] { "gun" });
        pools.AddToken(key, t2);
        Check(Held(world) == 1, "a replaced pool token is captured");
        StubAssets.Settle();
        Check(ReferenceEquals(pools.PoolsDictionary[key].BundleToken, t2) && StubAssets.Count("gun") == 2,
            "the pool keeps the new token and the counts are the game's");
        pools.AddToken(key, t2);
        Check(Held(world) == 1, "the same token added again is not captured");

        var gone = new ResourceKey("helm");
        var a = StubAssets.Retain(new[] { "helm" });
        pools.AddToken(gone, a);
        a.Release(); // the game released it in the meantime
        pools.AddToken(gone, StubAssets.Retain(new[] { "helm" }));
        Check(Held(world) == 1, "a replaced pool token that is already released is not captured");

        var empty = new ResourceKey("empty");
        pools.PoolsDictionary[empty] = new ObjectsFactory.Pools.AssetPoolData();
        pools.AddToken(empty, StubAssets.Retain(new[] { "empty" }));
        Check(Held(world) == 1, "a pool entry without a token replaces nothing");

        Singleton<GameWorld>.Instance = null;
        var x1 = new ResourceKey("x");
        pools.AddToken(x1, StubAssets.Retain(new[] { "x" }));
        pools.AddToken(x1, StubAssets.Retain(new[] { "x" }));
        Check(Held(world) == 1 && !Log.Warned.Any(), "a pool token without a world singleton is not captured and is no failure");
        Singleton<GameWorld>.Instance = world;

        FinishAll();
        End(world);
        Check(t1._released && !t2._released, "the replaced token is released and the pool's own token is not");
        Check(StubAssets.Count("gun") == 1, "the reference count after the raid is the pool's own");
        t2.Release(); // the pool's own release when the raid's pools are unloaded
        StubAssets.Settle();
        Check(StubAssets.Count("gun") == 0 && !StubAssets.Loaded("gun"), "with the pool's release the bundle is unloaded");
        var summary = OnlySummary();
        Check(summary.Pool == 1 && summary.Worn == 0 && summary.Released == 1, "the summary counts the replaced pool token");
        Check(Log.Warned.Count == 0, "a raid without slot-view loads gives no silence warning");

        // A replacement captured in the world that is not yet tracked, and a second replacement of the same token.
        Begin();
        world = NewWorld(); Arm();
        pools = new ObjectsFactory.Pools();
        key = new ResourceKey("k");
        var p1 = StubAssets.Retain(new[] { "k" }); var p2 = StubAssets.Retain(new[] { "k" });
        pools.AddToken(key, p1); pools.AddToken(key, p2); // captures p1
        pools.AddToken(key, p1); // captures p2
        pools.AddToken(key, p2); // would capture p1 again
        Check(Held(world) == 2, "a token seen twice is kept once");
        FinishAll(); End(world);
        Check(StubAssets.DoubleReleases == 0 && StubAssets.ReleaseCalls == 2, "a token seen twice is released once");
        Hygiene("pool");
    }

    private static Dictionary<string, int> LeakRun(bool armed)
    {
        Begin();
        var world = NewWorld();
        if (armed) Arm();
        var worn = new List<BundleToken>();
        for (int i = 0; i < 4; i++)
        {
            var body = NewBody(world);
            worn.Add(Wear(body.View, "shared-vest", "rig-" + i, "helmet"));
            worn.Add(Wear(body.View, "weapon-" + (i % 2), "shared-vest"));
        }
        var pools = new ObjectsFactory.Pools();
        var poolVest = StubAssets.Retain(new[] { "shared-vest" });
        pools.AddToken(new ResourceKey("shared-vest"), poolVest);
        var key = new ResourceKey("map-gun");
        var g1 = StubAssets.Retain(new[] { "map-gun" }); var g2 = StubAssets.Retain(new[] { "map-gun" });
        pools.AddToken(key, g1); pools.AddToken(key, g2);
        FinishAll();
        // The control run is the leak-free game: it takes back what the game forgets, at the same moment.
        if (!armed) { foreach (var t in worn) t.Release(); g1.Release(); }
        End(world, 15);
        var counts = StubAssets.Graph.Nodes.ToDictionary(p => p.Key, p => p.Value.RefCount);
        Check(StubAssets.MinCount() >= 0, "reference counts never go below zero and no token is released twice");
        // The pool's own releases at the end of the raid.
        poolVest.Release(); g2.Release();
        StubAssets.Settle();
        Check(StubAssets.Graph.Nodes.Values.All(n => n.RefCount == 0 && n.Data.LoadState.Value == Diz.DependencyManager.ELoadState.Unloaded),
            "after the pool's own releases every bundle of the raid is unloaded");
        Hygiene("leak run");
        return counts;
    }

    private static void ReferenceCounts()
    {
        var control = LeakRun(armed: false);
        var armed = LeakRun(armed: true);
        Check(control.Count == armed.Count && control.All(p => armed.TryGetValue(p.Key, out var v) && v == p.Value),
            "the reference counts after the raid equal the counts without the leak");
        Check(armed["shared-vest"] == 1 && armed["map-gun"] == 1 && armed["helmet"] == 0 && armed["rig-3"] == 0,
            "only the pool's own holds are left after the raid");
    }

    private static void Unfinished()
    {
        Begin();
        StubAssets.HoldLoad("b");
        var world = NewWorld(); Arm();
        var body = NewBody(world);
        var finished = Wear(body.View, "a"); var loading = Wear(body.View, "b");
        End(world, 12);
        Check(finished._released, "a finished token is released");
        Check(!loading._released && StubAssets.Count("b") == 1, "an unfinished token is never released while it loads");
        Check(Summaries().Count == 0, "the summary waits for the unfinished token");
        StubAssets.Finish(loading);
        Pump(5);
        Check(loading._released && StubAssets.Count("b") == 0, "an unfinished token is released once it has finished");
        Check(Summaries().FirstOrDefault()?.Released == 2, "and counted");

        // The limit is 60 s from the tick that sees the world gone; exact clock steps, so that no rounding decides it.
        Begin();
        StubAssets.HoldLoad("a");
        world = NewWorld(); Arm();
        body = NewBody(world);
        loading = Wear(body.View, "a");
        world.Destroyed = true;
        Pump(1, 1f);   // sees the world gone: 60 s run from here
        Pump(1, 59f);  // the second tick
        Pump(1, 0.5f); // the third tick, the first that settles: 59.5 s
        Check(!loading._released && Summaries().Count == 0 && !LedgerEmpty, "an unfinished token is still waited for before the limit");
        StubAssets.Finish(loading);
        Pump(1, 0.25f);
        Check(loading._released, "an unfinished token that finishes before the limit is released");

        Begin();
        StubAssets.HoldLoad("a");
        world = NewWorld(); Arm();
        body = NewBody(world);
        loading = Wear(body.View, "a");
        world.Destroyed = true;
        Pump(1, 1f);
        Pump(1, 59f);
        Pump(1, 0.5f);
        Pump(1, 0.5f); // 60 s exactly
        Check(!loading._released && StubAssets.ReleaseCalls == 0, "an unfinished token is left alone at the limit without a release");
        var summary = Summaries().FirstOrDefault();
        Check(summary != null && summary.Abandoned == 1 && summary.Released == 0 && summary.Captured == 1, "the limit is reported as abandoned");
        StubAssets.Finish(loading);
        Pump(10);
        Check(!loading._released, "an abandoned token is never released later");
        Check(FollowUps().Count == 0 && Log.Debugs.Count(l => l.Contains("s later")) == 0, "nothing released, no follow-up");
        Hygiene("unfinished");
    }

    /// <summary>Defensive: the game's <c>Token.Release</c> only queues and cannot throw; the ledger still must not retry or lose count.</summary>
    private static void ThrowingRelease()
    {
        Begin();
        var world = NewWorld(); Arm();
        var body = NewBody(world);
        var tokens = new[] { Wear(body.View, "a"), Wear(body.View, "b"), Wear(body.View, "c") };
        tokens[1].FailRelease = true;
        FinishAll();
        End(world, 15);
        var summary = Summaries().FirstOrDefault();
        Check(summary != null && summary.Failed == 1 && summary.Already == 0 && summary.Released == 2 && summary.Captured == 3,
            "defensive: a release that throws is counted once as failed and never retried");
        Check(StubAssets.ReleaseCalls == 3 && StubAssets.DoubleReleases == 0, "defensive: a release that throws is called once");
        Check(tokens[0]._released && tokens[2]._released && StubAssets.Count("a") == 0 && StubAssets.Count("c") == 0,
            "defensive: a release that throws does not stop the holds after it");
        Check(StubAssets.Count("b") == 1, "defensive: the failed hold is left as the game leaves it");
        Hygiene("throwing release");
    }

    private static void ReleasedElsewhere()
    {
        Begin();
        var world = NewWorld(); Arm();
        var token = Wear(NewBody(world).View, "a");
        var other = Wear(NewBody(world).View, "b");
        FinishAll();
        token.Release(); // somebody else, as the game's cleanup might
        StubAssets.Settle();
        Check(StubAssets.Count("a") == 0, "the stand-in release took the retain back");
        End(world);
        Check(StubAssets.DoubleReleases == 0 && StubAssets.UpdateThrows == 0 && StubAssets.ReleaseCalls == 2,
            "a token somebody else released is not released again");
        var summary = OnlySummary();
        Check(summary.Already == 1 && summary.Released == 1 && other._released, "and is counted as already released");
        Hygiene("released elsewhere");
    }

    private static void Budget()
    {
        Begin();
        var world = NewWorld(); Arm();
        var body = NewBody(world);
        for (int i = 0; i < 100; i++) Wear(body.View, "item-" + i);
        FinishAll();
        world.Destroyed = true;
        Pump(2);
        int before = 0, maxStep = 0;
        for (int i = 0; i < 10; i++)
        {
            Pump(1);
            maxStep = Math.Max(maxStep, StubAssets.ReleaseCalls - before);
            before = StubAssets.ReleaseCalls;
        }
        Check(maxStep == 32, "at most 32 holds are released per tick");
        Check(StubAssets.ReleaseCalls == 100 && StubAssets.Tokens.All(t => t._released), "all of a large raid's holds are released");
        Check(OnlySummary().Released == 100, "and reported once");
        Hygiene("budget");
    }

    private static void LateAndDuplicate()
    {
        Begin();
        var world = NewWorld(); Arm();
        var body = NewBody(world);
        Wear(body.View, "a");
        world.Destroyed = true; // destroyed, the ledger has not looked yet
        Wear(body.View, "late");
        Check(Held(world) == 1, "a load after the world is destroyed is refused even before the next tick");
        FinishAll();
        Pump(10);
        Check(StubAssets.Count("late") == 1 && StubAssets.Count("a") == 0, "its token is the game's");
        Hygiene("late");
    }

    private static void TwoRaids()
    {
        Begin();
        var first = NewWorld(); Arm();
        var b1 = NewBody(first);
        StubAssets.HoldLoad("first-a");
        var waiting = Wear(b1.View, "first-a");
        var done = Wear(b1.View, "first-b");
        StubAssets.Finish(done);
        End(first, 10); // the unfinished token keeps the first raid's entry alive

        var second = NewWorld(); Arm();
        var b2 = NewBody(second);
        Wear(b2.View, "second-a"); Wear(b2.View, "second-b");
        Check(Held(second) == 2, "a raid that starts while the last one's holds still wait is tracked on its own");
        StubAssets.Finish(waiting);
        Pump(10);
        Check(!waiting._released && Held(second) == 2 && StubAssets.Count("second-a") == 1 && Summaries().Count == 0,
            "a release that has begun pauses while another raid's world lives, and that raid's holds are untouched");
        FinishAll();
        End(second);
        Check(waiting._released && Summaries().Count == 1 && Summaries()[0].Released == 2 && Summaries()[0].Captured == 2, "the first raid's summary is its own");
        Pump(260); // the recheck delay of 10 s
        var summaries = Summaries();
        Check(summaries.Count == 2 && summaries[1].Released == 2 && summaries[1].Loads == 2, "the second raid's summary is its own");
        Check(StubAssets.Graph.Nodes.Values.All(n => n.RefCount == 0), "both raids' holds are gone");

        // Two worlds of one map alive at once: each has its own list.
        Begin();
        var a = NewWorld(); Arm();
        var wa = Wear(NewBody(a).View, "a-item");
        var b = NewWorld(); Arm();
        var wb = Wear(NewBody(b).View, "b-item");
        Check(Held(a) == 1 && Held(b) == 1, "two worlds of one map alive at once each keep their own holds");
        FinishAll();
        End(a);
        Check(!wa._released && !wb._released && Held(b) == 1, "nothing is released while another raid's world lives");
        End(b);
        Check(wa._released && !wb._released, "the oldest raid's holds are released first, one raid at a time");
        Pump(260);
        Check(wb._released, "and the next raid's after the recheck delay");
        Hygiene("two raids");
    }

    private static void Failures()
    {
        // The token hook fails inside the game's load.
        Begin();
        var world = NewWorld(); Arm();
        var b1 = NewBody(world); var b2 = NewBody(world);
        var kept = Wear(b1.View, "a");
        Check(Held(world) == 1, "the first load is captured");
        Player.ThrowOnGameWorld = true;
        var broken = Wear(b2.View, "b");
        Check(broken != null && !lastTask.IsFaulted, "a failing hook never escapes into the game's code");
        Player.ThrowOnGameWorld = false;
        Check(Log.Warned.Count == 1 && Log.Warned[0].StartsWith("Arena raid bundle release stopped capturing: "),
            "a hook failure is reported once");
        Wear(b2.View, "c");
        Check(Held(world) == 1 && Log.Warned.Count == 1, "after a hook failure nothing more is captured and nothing more is reported");
        Check(Scope == null, "the scope is cleared after a hook failure");
        FinishAll(); End(world);
        Check(kept._released && StubAssets.Count("a") == 0, "holds kept before a hook failure are still released");
        Check(Summaries().Count == 1 && Summaries()[0].Released == 1, "and reported");
        Hygiene("hook failure");

        // The failure comes after the token hook: in the scope's exit.
        Begin();
        world = NewWorld(); Arm();
        b1 = NewBody(world);
        Player.ThrowAtRead = 2;
        kept = Wear(b1.View, "a");
        Player.ThrowAtRead = 0;
        Check(!lastTask.IsFaulted && Log.Warned.Count == 1, "a failure when leaving the scope never escapes into the game's code");
        Check(Scope == null, "the scope is cleared even when leaving it fails");
        Check(Held(world) == 1, "the hold captured before that failure is kept");
        FinishAll(); End(world);
        Check(kept._released, "and released");
        Hygiene("scope failure");

        // The pool hook fails.
        Begin();
        world = NewWorld(); Arm();
        var pools = new ObjectsFactory.Pools();
        var key = new ResourceKey("k");
        var p1 = StubAssets.Retain(new[] { "k" }); var p2 = StubAssets.Retain(new[] { "k" });
        pools.AddToken(key, p1);
        GameWorld.ThrowOnLocation = true;
        try { pools.AddToken(key, p2); }
        catch (Exception) { failures.Add("a failing pool hook never escapes into the game's code"); }
        GameWorld.ThrowOnLocation = false;
        Check(ReferenceEquals(pools.PoolsDictionary[key].BundleToken, p2), "the pool still stores the new token when the hook failed");
        Check(Log.Warned.Count == 1 && Log.Warned[0].StartsWith("Arena raid bundle release stopped capturing: "), "a pool hook failure is reported once");

        // Enable fails: one warning, never an exception, and the hooks that are applied capture nothing.
        Begin();
        world = NewWorld(); Arm();
        ModulePatch.FailEnable = true;
        try { ArenaRaidBundleHolds.Enable(); }
        catch (Exception) { failures.Add("Enable never throws"); }
        ModulePatch.FailEnable = false;
        Check(Log.Warned.Count == 1 && Log.Warned[0].StartsWith("Arena raid bundle release unavailable; bundles stay loaded as in the game itself: "),
            "a failing Enable warns once and the plugin loads on");
        Wear(NewBody(world).View, "a");
        Check(Held(world) == 0, "after a failed Enable nothing is captured");
    }

    private static void Nesting()
    {
        // A load inside the synchronous part of another one, before the outer's own token: the outer keeps its scope.
        Begin();
        var world = NewWorld(); Arm();
        var outer = NewBody(world); var inner = NewBody(world);
        var item = new Item("outer-a");
        item.BeforeToken = () => Wear(inner.View, "inner-a");
        Wear(outer.View, item);
        var outerToken = StubAssets.Tokens.Last();
        Check(Held(world) == 2, "a load nested in another one keeps the outer one's scope");
        Check(Scope == null, "the scope is cleared after nested loads");
        new Item("after").GetAllBundleTokens();
        Check(Held(world) == 2, "a token fetched after nested loads is outside any scope");

        // An exception in the synchronous part.
        var bad = new Item("bad") { ThrowSync = true };
        Wear(outer.View, bad);
        Check(lastTask.IsFaulted && Scope == null, "the scope is cleared after an exception inside CreateItemAsync");
        Check(Held(world) == 3, "the token fetched before that exception is kept");
        new Item("after2").GetAllBundleTokens();
        Check(Held(world) == 3, "nothing is captured outside the scope afterwards");
        FinishAll(); End(world);
        var summary = OnlySummary();
        Check(summary.Released == 3 && summary.Loads == 3 && summary.Tokens == 3, "the nested loads are all counted");
        Check(outerToken._released, "the outer token is released");
        Hygiene("nesting");
    }

    private static readonly Regex NothingHeldLine = new(
        @"^Arena raid bundle holds: nothing was held for this raid \(loads seen (\d+), tokens seen (\d+)\)$");

    private static List<(int Loads, int Tokens)> NothingHeld()
        => Log.Debugs.Select(line => NothingHeldLine.Match(line)).Where(m => m.Success)
            .Select(m => (Int(m, 1), Int(m, 2))).ToList();

    private static void SilentTokenHook(bool tight)
    {
        Begin();
        if (tight) { SetMode(Tight); Plenty(); } // no request is made at all: plenty of memory
        var type = typeof(ArenaRaidBundleHoldPatches).GetNestedType("ArenaRaidBundleHoldWornItemPatch", Any)!;
        ModulePatch.Applied[type].UnpatchAll(ModulePatch.Applied[type].Id);
        try
        {
            var raid = Raid("w", 3);
            Check(raid.World != null && !LedgerEmpty && Held(raid.World) == 0, "with a silent token hook nothing is captured");
            EndRaid(raid, 1, menu: false);
            Check(NothingHeld().Count == 0 && Log.Warned.Count == 0, "a raid that holds nothing is not dropped before it settled");
            At(clock + 0.25f);
            RunTo(clock + 2);
            var seen = NothingHeld();
            Check(seen.Count == 1 && seen[0] == (3, 0) && Summaries().Count == 0,
                "a raid for which nothing was held is reported as that, with the loads and tokens seen");
            Check(Log.Warned.Count == 1 && Log.Warned[0] == "Arena raid bundle release: the game's bundle holds were not seen; bundles stay loaded as in the game itself.",
                "loads without tokens give exactly one warning");
            Check(StubAssets.ReleaseCalls == 0 && FollowUps().Count == 0 && LedgerEmpty, "nothing was released, so there is no follow-up");
            Check(Looks == 0, "the silent hook was reported at the raid's end without any look at the memory");
            RunTo(clock + 40);
            Check(Log.Warned.Count == 1 && NothingHeld().Count == 1, "the warning comes once");
        }
        finally { ((ModulePatch)Activator.CreateInstance(type)!).Enable(); }
        Hygiene("silent");
    }

    private static void LatchedWorld()
    {
        Begin();
        var world = NewWorld(); Arm();
        var body = NewBody(world);
        var kept = Wear(body.View, "a");
        Wear(body.View, "a2");
        Check(Held(world) == 2, "a latched world goes on being captured while the session is armed");
        // The server turned the start down: the raid goes on as an ordinary one.
        ArenaSession.ArmedForNextRaid = false; ArenaSession.IsActive = false;
        ArenaServerClient.HasPendingArm = false; ArenaServerClient.PendingArmToken = null;
        var late = Wear(body.View, "late");
        Check(Held(world) == 2, "a latched world captures nothing more once the session is neither active nor armed");
        Check(StubAssets.Count("late") == 1 && !late._released, "the token of a turned down start is the game's");
        FinishAll(); End(world);
        Check(kept._released && !late._released && StubAssets.Count("late") == 1,
            "what was kept before the start was turned down is still released at the raid's end");
        var summary = OnlySummary();
        Check(summary.Released == 2 && summary.Loads == 2 && summary.Tokens == 2, "the loads of a turned down start are not counted either");
        Hygiene("latched world");

        // Armed and then active: the latch keeps capturing through the change.
        Begin();
        world = NewWorld(); Arm();
        body = NewBody(world);
        Wear(body.View, "a");
        Activate(world);
        Wear(body.View, "b");
        Check(Held(world) == 2, "a latched world goes on being captured when the raid turns active");
    }

    private static void TickGuard()
    {
        Begin();
        var a = Raid("a", 1); var b = Raid("b", 1);
        a.World.Destroyed = true; b.World.Destroyed = true; InGameStatus.InRaid = false; Disarm();
        Log.ThrowOnDebug = 1; // the first raid's summary cannot be written
        int escaped = 0;
        for (int i = 0; i < 3; i++)
        {
            try { At(clock + 0.25f); }
            catch (Exception) { escaped++; }
        }

        float c = clock; // the tick that released the first raid and failed to write its summary
        Check(a.Released && b.Untouched, "the first raid is released although its summary could not be written");
        // The recheck delay is set before the report line is written: the failing line does not take it away.
        RunTo(c + 9.75f);
        Check(b.Untouched, "the recheck delay of 10 s holds when writing the report line throws");
        RunTo(c + 10);
        Check(b.Released && b.ReleasedAt == c + 10, "the next raid is released 10 s after the failed report, not earlier");
        Check(escaped == 0, "a failing step of the tick never escapes into the game's code");
        Check(Log.Warned.Count == 1 && Log.Warned[0] == "Arena raid bundle release stopped capturing: log failed",
            "a failing step of the tick is reported once");
        Check(Summaries().Count == 1 && Summaries()[0].Released == 1,
            "the ticks after a failing step go on releasing and reporting");
        Hygiene("tick guard");
    }

    private static List<int> ReleaseSteps(int ticks)
    {
        var steps = new List<int>();
        for (int i = 0; i < ticks; i++)
        {
            int before = StubAssets.ReleaseCalls;
            Pump(1);
            steps.Add(StubAssets.ReleaseCalls - before);
        }
        return steps;
    }

    private static string[] Bundles(string prefix, int count) => Enumerable.Range(0, count).Select(i => prefix + "-" + i).ToArray();

    private static void BudgetAcrossRaids()
    {
        Begin();
        var a = NewWorld(); Arm();
        var bodyA = NewBody(a);
        var aTokens = Enumerable.Range(0, 40).Select(i => Wear(bodyA.View, "a-" + i)).ToList();
        var b = NewWorld(); Arm();
        var bodyB = NewBody(b);
        var bTokens = Enumerable.Range(0, 40).Select(i => Wear(bodyB.View, "b-" + i)).ToList();
        FinishAll();
        a.Destroyed = true; b.Destroyed = true;
        Pump(2);
        var first = ReleaseSteps(8);
        Check(first.Max() == 32, "at most 32 holds are released per tick over all raids");
        Check(first.Sum() == 40 && aTokens.All(t => t._released) && bTokens.All(t => !t._released) && Summaries().Count == 1,
            "only the oldest raid is released for one request, the younger one keeps every hold");
        var second = ReleaseSteps(230); // the recheck delay of 10 s, then the next raid
        Check(second.Max() == 32 && second.Sum() == 40 && bTokens.All(t => t._released) && Summaries().Count == 2,
            "the next raid is released after the recheck delay and reported");
        Hygiene("budget across raids");
    }

    private static void CostBudget()
    {
        Begin();
        var world = NewWorld(); Arm();
        var body = NewBody(world);
        for (int i = 0; i < 10; i++) Wear(body.View, Bundles("w" + i, 150));
        FinishAll();
        world.Destroyed = true;
        Pump(2);
        var steps = ReleaseSteps(8);
        Check(steps.Max() == 3, "the holds released per tick are bounded by their bundle count (one token may pass the bound)");
        Check(steps.Sum() == 10 && Summaries().Count == 1 && Summaries()[0].Released == 10, "all holds of a raid with big tokens are released");

        Begin();
        world = NewWorld(); Arm();
        body = NewBody(world);
        var big = Wear(body.View, Bundles("big", 450));
        var small = Wear(body.View, "small");
        FinishAll();
        world.Destroyed = true;
        Pump(3);
        Check(big._released, "a token whose bundle count alone exceeds the cost budget is still released");
        Check(!small._released, "a token past the cost budget ends the tick for the tokens after it");
        Pump(1);
        Check(small._released && OnlySummary().Released == 2, "the next tick releases them");

        // 399 and 1 bundles pass the budget of 400 (the cost left is 1, then 0); a budget of 399 or 401 changes how many.
        Begin();
        world = NewWorld(); Arm();
        body = NewBody(world);
        var heavy = Wear(body.View, Bundles("heavy", 399));
        var light1 = Wear(body.View, "light-1");
        var light2 = Wear(body.View, "light-2");
        FinishAll();
        world.Destroyed = true;
        Pump(3);
        Check(heavy._released && light1._released && !light2._released,
            "the cost budget is exactly 400 bundles per tick: 399 and 1 pass it and the next token waits");
        Pump(1);
        Check(light2._released && OnlySummary().Released == 3, "the token behind the cost budget is released in the next tick");
        Hygiene("cost budget");
    }

    private static void ThrowingReleasedCallback()
    {
        Begin();
        ArenaLog.DeveloperEnabled = true; // the released callback does something only in developer mode
        var world = NewWorld(); Arm();
        var body = NewBody(world);
        var broken = Wear(body.View, "a");
        var fine = Wear(body.View, "b");
        broken.BreakNodesAfterRelease = true; // what reads the released token next throws
        FinishAll(); End(world, 15);
        var summary = OnlySummary();
        Check(summary.Released == 2 && summary.Failed == 0 && summary.Captured == 2, "a released callback that throws is no failed release");
        Check(StubAssets.ReleaseCalls == 2 && StubAssets.DoubleReleases == 0 && broken._released && fine._released,
            "a token whose released callback threw is not released again");
        Check(Log.Warned.Count == 0, "a released callback that throws is no failure of the tick");
        Hygiene("released callback");
    }

    private static void GraphSelfRelease()
    {
        Begin();
        StubAssets.HoldLoad("c-a"); // still loading when it is cancelled: a finished token is not polled any more
        var world = NewWorld(); Arm();
        var body = NewBody(world);
        var cts = new CancellationTokenSource();
        var cancelled = Wear(body.View, new Item("c-a", "c-b") { Cancellation = cts });
        var kept = Wear(body.View, "k");
        Check(Held(world) == 2 && StubAssets.Count("c-a") == 1, "a load that is cancelled later is kept like any other");
        cts.Cancel();
        Pump(1);
        Check(cancelled._released && StubAssets.ReleaseCalls == 1 && !kept._released, "the graph's own poll releases a cancelled token");
        Pump(1);
        Check(StubAssets.Count("c-a") == 0 && !StubAssets.Loaded("c-b"), "the graph's own release takes the retains back in its update");
        End(world);
        var summary = OnlySummary();
        Check(summary.Already == 1 && summary.Released == 1 && summary.Captured == 2,
            "a token cancelled and released by the graph itself is counted as already released");
        Check(StubAssets.ReleaseCalls == 2 && StubAssets.DoubleReleases == 0 && kept._released,
            "a token cancelled and released by the graph itself is not released again");
        Hygiene("graph self-release");
    }

    private static void FailedBundle()
    {
        Begin();
        StubAssets.FailKeys.Add("broken");
        var world = NewWorld(); Arm();
        var body = NewBody(world);
        var failed = Wear(body.View, "broken", "fine");
        StubAssets.Frames(2);
        Check(failed.Finished && StubAssets.Graph.Nodes["broken"].Data.LoadState.Value == Diz.DependencyManager.ELoadState.Failed,
            "the graph finishes a token whose bundle failed to load");
        End(world);
        var summary = OnlySummary();
        Check(failed._released && summary.Released == 1 && summary.Abandoned == 0 && summary.Failed == 0,
            "the token of a bundle that failed to load is finished and released");
        Check(StubAssets.Count("broken") == 0 && StubAssets.Count("fine") == 0 && !StubAssets.Loaded("broken"),
            "its release takes the retains back and unloads the failed bundle");
        Hygiene("failed bundle");
    }

    private static void TwoRaidsBeforeTheFollowUp()
    {
        // The follow-up is a developer measurement; a second release before it is due moves it on.
        Begin(); ArenaLog.DeveloperEnabled = true;
        var first = Raid("first", 1, "shared");
        EndRaid(first, 0);
        At(clock + 0.25f);
        float t1 = clock;
        Check(Summaries().Count == 1 && FollowUps().Count == 0, "the first raid's summary is logged and its follow-up waits");
        var second = Raid("second", 1, "shared");
        EndRaid(second, 0);
        At(clock + 0.25f);
        float t2 = clock;
        Check(t2 - t1 < 10f, "the second raid of this scenario ends before the first one's follow-up is due");
        Check(Summaries().Count == 2 && FollowUps().Count == 0, "a second raid that ends soon after a release has its own summary on its own settle tick and no follow-up yet");
        RunTo(t2 + 9.75f);
        Check(FollowUps().Count == 0, "the follow-up of two raids is not due ten seconds after the first one's summary");
        RunTo(t2 + 10);
        Check(FollowUps().Count == 1 && FollowUps()[0].EndsWith("10 s later: 0 of 3 released bundles are still held, 0 are loaded"),
            "one follow-up, ten seconds after the second raid's summary, reports the bundles of both raids");
        RunTo(t2 + 60);
        Check(FollowUps().Count == 1, "the follow-up of two raids comes once");
        Hygiene("two raids before the follow-up");
    }

    private static void ExpiredTokenWhileTheBudgetIsSpent()
    {
        Begin();
        StubAssets.HoldLoad("slow");
        var world = NewWorld(); Arm();
        var body = NewBody(world);
        for (int i = 0; i < 40; i++) Wear(body.View, "fast-" + i);
        var slow = Wear(body.View, "slow");
        StubAssets.Frames(4);
        world.Destroyed = true;
        Pump(1, 1f);   // sees the world gone
        Pump(1, 100f); // the second tick, 100 s later: the unfinished token is long expired
        int before = StubAssets.ReleaseCalls;
        Pump(1, 1f);   // the first tick that settles: the 32 releases are used up by finished tokens that come before it
        Check(StubAssets.ReleaseCalls - before == 32 && Summaries().Count == 0 && !slow._released,
            "an expired unfinished token is not abandoned in a tick whose budget is already spent");
        Pump(1, 1f);
        var summary = OnlySummary();
        Check(summary.Released == 40 && summary.Abandoned == 1 && !slow._released && StubAssets.ReleaseCalls == 40,
            "an expired unfinished token is abandoned in a later tick");
        Hygiene("expired token");
    }

    private static void LoadsAfterTheWorldIsGone()
    {
        Begin();
        StubAssets.HoldLoad("held");
        var world = NewWorld(); Arm();
        var body = NewBody(world);
        var held = Wear(body.View, "held");
        Wear(body.View, "early");
        world.Destroyed = true;
        Pump(3); // the world is noticed, the finished token is released and the held one keeps the list
        Check(Summaries().Count == 0 && !LedgerEmpty, "the list of a gone world stays while an unfinished token waits");
        var late = Wear(body.View, "late");
        StubAssets.Finish(held);
        Pump(5);
        var summary = OnlySummary();
        Check(summary.Loads == 2 && summary.Tokens == 2, "a load after the world was noticed gone is not counted");
        Check(summary.Released == 2 && summary.Captured == 2 && !late._released, "a load after the world was noticed gone is not kept either");
        Hygiene("loads after the world is gone");
    }

    private static void ThrowingFinishedCheck()
    {
        Begin();
        var world = NewWorld(); Arm();
        var body = NewBody(world);
        var ok = Wear(body.View, "ok");
        var bad = Wear(body.View, "bad");
        var after = Wear(body.View, "after");
        bad.ThrowOnFinished = true;
        FinishAll();
        End(world, 15);
        var summary = OnlySummary();
        Check(summary.Failed == 1 && summary.Released == 2 && summary.Captured == 3,
            "a token whose finished state cannot be read counts as failed once and settles");
        Check(ok._released && after._released && !bad._released && StubAssets.ReleaseCalls == 2 && StubAssets.Count("bad") == 1,
            "a token whose finished state cannot be read is left as the game leaves it and never retried");
        Hygiene("throwing finished check");
    }

    private static void RetainAndReleaseInOneUpdate()
    {
        Begin();
        var first = NewWorld(); Arm();
        var old = Wear(NewBody(first).View, "shared", "only-old");
        FinishAll();
        Check(StubAssets.Count("shared") == 1 && StubAssets.Loaded("shared"), "the first raid's worn item holds its bundles");
        first.Destroyed = true;
        Pump(2);
        // The third tick queues the release; the next raid's model load retains the same bundle before the graph's update runs.
        clock += 0.05f; UnityEngine.Time.realtimeSinceStartup = clock;
        ArenaRaidBundleHolds.Tick();
        Check(old._released && StubAssets.Count("shared") == 1 && StubAssets.Count("only-old") == 1,
            "the ledger's release only queues: the counts change in the graph's update");
        var second = NewWorld(); Arm();
        var next = Wear(NewBody(second).View, "shared");
        Check(StubAssets.Count("shared") == 1 && StubAssets.Loaded("shared") && StubAssets.Unloads("shared") == 0,
            "a retain and a release of one bundle queued in one update never unload it");
        Check(StubAssets.Count("only-old") == 0 && !StubAssets.Loaded("only-old") && StubAssets.Unloads("only-old") == 1,
            "a bundle only the release touched is unloaded by that update");
        FinishAll();
        End(second, 260); // the recheck delay of 10 s
        Check(next._released && StubAssets.Count("shared") == 0 && !StubAssets.Loaded("shared"), "the next raid's own release unloads it");
        Hygiene("retain and release in one update");
    }

    // ---- The automatic release -----------------------------------------------------------------------------------
    //
    // Real hooks, real ledger, real policy; the memory is what the stand-ins say (SetMemory), the clock is exact (frames of a
    // quarter second, so that no rounding decides a delay). The raids are real Arena raids: armed, worn items captured by the
    // hooks, the world destroyed. Timeline of a raid's end: tick A notices the world gone (the ledger knows it from then
    // on, the tick is paused), tick B is the first quiet one (the policy sees one more kept raid; the menu timer starts if the
    // main menu is there), tick C is the ledger's settle tick. WhenMemoryIsTight looks 5 s after B at the earliest;
    // AfterEveryMatch asks at B and releases at C. After a release the next look is 10 s away.

    private const long GB = 1L << 30;
    private const RaidBundleReleaseMode Tight = RaidBundleReleaseMode.WhenMemoryIsTight;
    private const RaidBundleReleaseMode EveryMatch = RaidBundleReleaseMode.AfterEveryMatch;

    private sealed class RaidInfo
    {
        public string Tag = "";
        public GameWorld World = null!;
        public List<BundleToken> Tokens = new();
        public float ReleasedAt = -1f;
        public bool Released => Tokens.Count > 0 && Tokens.All(t => t._released);
        public bool Untouched => Tokens.All(t => !t._released);
        public int ReleasedCount => Tokens.Count(t => t._released);
    }

    private static readonly List<RaidInfo> AllRaids = new();
    private static readonly List<float> SummaryTimes = new();

    /// <summary>The video memory of the stand-in card: 40 GB, so that the free video memory is anything up to 40 GB.</summary>
    private const int VideoMB = 40 * 1024;

    /// <summary>Free RAM, free commit and free video memory in GB; a negative value cannot be read (free video memory: the card reports no
    /// memory at all).</summary>
    private static void SetMemory(double ramGB, double commitGB, double videoFreeGB)
    {
        SystemMemory.FreeRam = ramGB < 0 ? -1 : (long)(ramGB * GB);
        SystemMemory.FreeCommit = commitGB < 0 ? -1 : (long)(commitGB * GB);
        UnityEngine.SystemInfo.graphicsMemorySize = videoFreeGB < 0 ? 0 : VideoMB;
        UnityEngine.Texture.currentTextureMemory = videoFreeGB < 0 ? 0UL : (ulong)(VideoMB * 1024L * 1024L - (long)(videoFreeGB * GB));
    }

    // Plenty keeps with every default need (RAM 4 GB, commit 6.5 GB, video memory 6 GB are the least); the tight ones release
    // with the default need and with a measured need of nothing alike (below the floor itself).
    private static void Plenty() => SetMemory(20, 20, 12);
    private static void LowRam() => SetMemory(1.5, 20, 12);
    private static void LowCommit() => SetMemory(20, 0.25, 12);
    private static void LowVideo() => SetMemory(20, 20, 1);
    private static void SetMode(RaidBundleReleaseMode mode) => Settings.RaidBundleRelease.Value = mode;

    /// <summary>The main menu exists (between raids, once the game has rebuilt it) or does not (raids, result screens).</summary>
    private static void MenuBack() => Singleton<EFT.UI.MenuUI>.Instance = new EFT.UI.MenuUI();
    private static void MenuGone() => Singleton<EFT.UI.MenuUI>.Instance = null;

    /// <summary>TarkovApplication.GamePrepare: the game's own flag is set and the menu is torn down, long before any world exists.</summary>
    private static void Prepare() { InGameStatus.InRaid = true; MenuGone(); }

    /// <summary>The server's arm and the session are over with the raid.</summary>
    private static void Disarm()
    {
        ArenaSession.IsActive = false; ArenaSession.ArmedForNextRaid = false; ArenaSession.ArmedMap = null;
        ArenaServerClient.HasPendingArm = false; ArenaServerClient.PendingArmToken = null;
        ArenaSession.StartedGame = null; ArenaSession.StartedWorld = null;
    }

    /// <summary>
    /// One frame at an exact time: the plugin's tick and the graph's update (the game's own update of the same frame applies whatever
    /// was queued). The tick reads the memory for two reasons, a sample while an Arena raid is prepared, runs and is torn down, and a
    /// look between raids; they are told apart here: a sample moves the next-sample time, a look does not.
    /// </summary>
    private static void At(float time)
    {
        clock = time;
        UnityEngine.Time.realtimeSinceStartup = time;
        int reads = SystemMemory.Reads;
        float nextSample = (float)HoldsField("_nextSampleAt");
        ArenaRaidBundleHolds.Tick();
        StubAssets.Frame();
        int read = SystemMemory.Reads - reads;
        if (read > 0 && (float)HoldsField("_nextSampleAt") != nextSample) { Samples++; SampleTimes.Add(time); read--; }
        for (; read > 0; read--) { Looks++; LookTimes.Add(time); }
    }

    /// <summary>Reads of the memory that were looks between raids, and those that were samples of a raid.</summary>
    private static int Looks, Samples;
    private static readonly List<float> LookTimes = new(), SampleTimes = new();

    /// <summary>Frames of a quarter second up to and including <paramref name="until"/>; notes when a summary appeared and when a raid was released.</summary>
    private static void RunTo(float until)
    {
        while (clock + 0.25f <= until + 0.001f)
        {
            int before = SummaryMatches().Count;
            At(clock + 0.25f);
            if (SummaryMatches().Count > before) SummaryTimes.Add(clock);
            foreach (var raid in AllRaids)
                if (raid.ReleasedAt < 0f && raid.Released) raid.ReleasedAt = clock;
        }
    }

    /// <summary>An Arena raid in progress: the game's flag is set, the menu is gone, its world is the game's world and its body wears
    /// <paramref name="items"/> items of its own (and the shared bundles).</summary>
    private static RaidInfo Raid(string tag, int items = 2, params string[] shared)
    {
        Prepare();
        var world = NewWorld(); Arm();
        return Fill(world, tag, items, shared);
    }

    private static RaidInfo Fill(GameWorld world, string tag, int items, params string[] shared)
    {
        var info = new RaidInfo { Tag = tag, World = world };
        var body = NewBody(world);
        for (int i = 0; i < items; i++) info.Tokens.Add(Wear(body.View, new[] { tag + "-" + i }.Concat(shared).ToArray()));
        FinishAll();
        AllRaids.Add(info);
        return info;
    }

    /// <summary>The raid runs for <paramref name="alive"/> more seconds and ends (flag cleared, session over, the main menu back when
    /// <paramref name="menu"/>); returns the time of the first quiet tick (tick B), from which the menu timer runs.</summary>
    private static float EndRaid(RaidInfo raid, float alive, bool menu = true)
    {
        RunTo(clock + alive);
        raid.World.Destroyed = true;
        InGameStatus.InRaid = false;
        Disarm();
        if (menu) MenuBack();
        At(clock + 0.25f);
        At(clock + 0.25f);
        return clock;
    }

    private static List<string> KeptLines() => Log.Debugs.Where(l => l.StartsWith("Arena raid bundle holds: ") && !l.Contains("nothing was held")).ToList();

    private static void MemoryIsPlentiful()
    {
        Begin(); SetMode(Tight); Plenty();
        var r1 = Raid("r1");
        float e1 = EndRaid(r1, 0); // no tick while it ran: it was not sampled, and the first Arena raid is never measured anyway
        RunTo(e1 + 4.75f);
        Check(Looks == 0, "the first look at the memory is not before 5 s after the main menu is back");
        RunTo(e1 + 5);
        Check(Looks == 1, "the first look at the memory comes 5 s after the main menu is back");
        RunTo(e1 + 14.75f);
        Check(Looks == 1, "later looks at the memory are not before 10 s after the last one");
        RunTo(e1 + 15);
        Check(Looks == 2, "later looks at the memory come every 10 s");
        RunTo(e1 + 25);
        Check(Looks == 3, "later looks at the memory come every 10 s");
        Check(Samples == 0, "a raid that no tick saw is not sampled");
        Check(StubAssets.ReleaseCalls == 0 && Summaries().Count == 0 && r1.Untouched,
            "plenty of memory keeps the holds of a finished raid");
        var lines = KeptLines();
        Check(lines.Count == 1 && lines[0] == KeptLine(2, 1, Phrase(20, 20, 12)), "the kept line comes once per raid end and names the memory");

        // Two more raids, each alive for a while and then ended: nothing is looked at while a raid is prepared or runs, and every end
        // is one more kept line, every kept raid keeps every hold. The raids are measured now: the memory never fell, they took nothing.
        var r2 = Raid("r2");
        int looks = Looks;
        RunTo(clock + 60);
        Check(Looks == looks, "no look at the memory while an Arena raid world exists");
        float e2 = EndRaid(r2, 0);
        RunTo(e2 + 4.75f);
        Check(Looks == looks, "the first look after a raid's end is 5 s after the main menu is back, not before");
        RunTo(e2 + 5);
        Check(Looks == looks + 1, "the first look after a raid's end comes 5 s after the main menu is back");
        var r3 = Raid("r3");
        RunTo(clock + 30);
        float e3 = EndRaid(r3, 0);
        RunTo(e3 + 40);
        lines = KeptLines();
        Check(lines.Count == 3 && lines[1] == KeptLine(4, 2, Phrase(20, 20, 12, 0, 0, 0)) && lines[2] == KeptLine(6, 3, Phrase(20, 20, 12, 0, 0, 0)),
            "the kept line comes once per raid end and names the memory");
        Check(StubAssets.ReleaseCalls == 0 && Summaries().Count == 0 && r1.Untouched && r2.Untouched && r3.Untouched,
            "plenty of memory keeps the holds of several finished raids");
        Check(Log.Infos.Count == 0, "the Info log level is never used");
        Hygiene("memory is plentiful");
    }

    /// <summary>Three kept raids, the memory tight: the oldest raid goes at the look, one more 10 s later while it is still tight.</summary>
    /// <summary>Three kept raids, the memory tight: the oldest raid goes at the look, one more 10 s later while it is still tight.</summary>
    private static void TightMemory(bool video, bool staysTight)
    {
        string p = video ? "video memory is full" : "free memory is low";
        Begin(); SetMode(Tight); Plenty();
        var r1 = Raid("r1"); float e1 = EndRaid(r1, 10);
        var r2 = Raid("r2"); EndRaid(r2, 5);
        var r3 = Raid("r3"); float e3 = EndRaid(r3, 5);
        if (video) LowVideo(); else LowRam();
        float look = e3 + 5;
        RunTo(look - 0.25f);
        Check(Looks == 0 && StubAssets.ReleaseCalls == 0, p + ": nothing is released before the look");
        RunTo(look);
        Check(r1.Released && r2.Untouched && r3.Untouched && r1.ReleasedAt == look, p + ": only the oldest raid is released at the look");
        var first = SummaryMatches();
        // The three raids ran without a look in between: none was measured, the assumed need decides.
        string reason = video ? TextVideo + "; " + Phrase(20, 20, 1) : TextRam + "; " + Phrase(1.5, 20, 12);
        Check(first.Count == 1 && first[0].Groups[6].Value == reason, p + ": the report names the reason and the memory");
        Check(first.Count == 1 && first[0].Groups[5].Value == "2", p + ": the report says how many raids are still kept");
        Check(first.Count == 1 && first[0].Groups[3].Value == "0.0" && first[0].Groups[4].Value == "16",
            p + ": the report says how long the holds were kept and how long the release took");
        Check(first.Count == 1 && !first[0].Value.Contains("bundles;"), p + ": the release line does not contain a bundle count");
        Check(KeptLines().Count == 0, p + ": no kept line is written for a release");
        if (!video && !staysTight)
            Check(Log.Debugs.Contains("Arena raid bundle release: 2 of 2 holds released in 0.0 s, kept 16 s, 2 raids still kept; reason: " + reason
                + " (2 worn items, 0 replaced pool tokens; 0 already released, 0 still loading and left, 0 failed; loads seen 2, tokens seen 2)"),
                "the release line names the reason, the reading, what a raid takes and what is wanted (one full line)");

        RunTo(look + 9.75f);
        Check(r2.Untouched && r3.Untouched, p + ": the next raid is not released before the recheck delay of 10 s");
        RunTo(look + 10);
        Check(r2.Released && r2.ReleasedAt == look + 10 && r3.Untouched,
            p + ": one more raid is released after the recheck delay when the memory is still tight");
        Check(SummaryMatches().Count == 2 && SummaryMatches()[1].Groups[5].Value == "1", p + ": the report of the second release says one raid is still kept");
        if (staysTight)
        {
            RunTo(look + 19.75f);
            Check(r3.Untouched, p + ": the next raid is not released before the recheck delay of 10 s");
            RunTo(look + 20);
            Check(r3.Released && r3.ReleasedAt == look + 20 && LedgerEmpty, p + ": the last raid is released too while the memory stays tight");
        }
        else
        {
            Plenty();
            RunTo(look + 120);
            Check(r3.Untouched && Summaries().Count == 2 && !LedgerEmpty, p + ": nothing more is released once the memory is back above the limit");
        }
        Check(Log.Warned.Count == 0, p + ": no warning");
        Hygiene("tight memory");
    }

    private static void RaidWorldsBlockTheLook()
    {
        // An Arena raid world in the ledger that is not the game's singleton, the flag and the menu as in the main menu.
        Begin(); SetMode(Tight); LowRam();
        var r1 = Raid("r1"); float e1 = EndRaid(r1, 5);
        var r2 = Raid("r2");
        InGameStatus.InRaid = false; MenuBack(); // only the ledger knows that this raid's world lives
        Singleton<GameWorld>.Instance = null;
        RunTo(clock + 100);
        Check(Looks == 0 && r1.Untouched && StubAssets.ReleaseCalls == 0,
            "nothing is looked at or released while the ledger knows a living raid world");
        r2.World.Destroyed = true;
        At(clock + 0.25f); At(clock + 0.25f); float e2 = clock;
        RunTo(e2 + 4.75f);
        Check(r1.Untouched, "the first look after the last raid world is gone is 5 s after the main menu timer started");
        RunTo(e2 + 5);
        Check(r1.Released && r2.Untouched, "the oldest raid is released once the raid world is gone");

        // An ordinary raid: the game's bundle-owning world singleton, no Arena raid, the flag and the menu as in the main menu.
        Begin(); SetMode(Tight); LowRam();
        r1 = Raid("r1"); e1 = EndRaid(r1, 5);
        var ordinary = NewWorld();
        RunTo(clock + 100);
        Check(Looks == 0 && r1.Untouched && StubAssets.ReleaseCalls == 0,
            "nothing is looked at or released while an ordinary raid world exists");
        ordinary.Destroyed = true;
        At(clock + 0.25f); float quiet = clock;
        RunTo(quiet + 4.75f);
        Check(r1.Untouched, "the menu timer starts when the ordinary raid world is gone");
        RunTo(quiet + 5);
        Check(r1.Released, "the look comes 5 s after the ordinary raid world is gone");

        // The hideout's or the menu's own world owns no bundles and pools.
        Begin(); SetMode(Tight); LowRam();
        r1 = Raid("r1"); e1 = EndRaid(r1, 5);
        NewWorld(controls: false);
        RunTo(e1 + 4.75f);
        Check(r1.Untouched, "the first look comes 5 s after the main menu is back with a hideout world around");
        RunTo(e1 + 5);
        Check(r1.Released && Looks == 1, "a hideout or menu world does not block the look");
        Hygiene("raid worlds block the look");
    }

    private static void EveryMatchMode()
    {
        Begin(); SetMode(EveryMatch); SetMemory(-1, -1, -1);
        var r1 = Raid("r1");
        r1.World.Destroyed = true; InGameStatus.InRaid = false; Disarm(); // no main menu: AfterEveryMatch needs none
        At(1000f);
        Check(r1.Untouched, "AfterEveryMatch does not release in the tick that notices the end");
        At(1000.25f);
        Check(r1.Untouched, "AfterEveryMatch does not release before the settle tick");
        At(1000.5f);
        Check(r1.Released, "AfterEveryMatch releases on the settle tick, without the main menu, as the prototype did");
        var first = SummaryMatches();
        Check(first.Count == 1 && first[0].Groups[6].Value == "after every match" && first[0].Groups[5].Value == "0",
            "AfterEveryMatch reports its reason and no raid still kept");
        Check(SystemMemory.Reads == 0 && Log.Warned.Count == 0 && KeptLines().Count == 0,
            "AfterEveryMatch does not read the memory, warns of nothing and keeps nothing");
        // The next raid ends inside the recheck window: a raid's end is noticed all the same, and it is released on its own settle tick.
        var r2 = Raid("r2");
        RunTo(1001);
        r2.World.Destroyed = true; InGameStatus.InRaid = false; Disarm();
        At(1001.25f);
        Check(r2.Untouched, "AfterEveryMatch does not release a second raid in the tick that notices its end");
        At(1001.5f);
        Check(r2.Untouched, "AfterEveryMatch does not release a second raid before its settle tick");
        At(1001.75f);
        Check(r2.Released, "AfterEveryMatch releases a raid that ended soon after another one on its own settle tick, not after the recheck delay");
        Hygiene("every match");
    }

    /// <summary>
    /// A raid that starts in the tick after a release finished and ends soon after it is still noticed as just ended: the kept
    /// count it is compared with was lowered by the release. In WhenMemoryIsTight it is measured like any other raid (or, when
    /// it is short, its look is not delayed by the recheck window and its kept line comes); in AfterEveryMatch it is released
    /// on its own settle tick (EveryMatchMode).
    /// </summary>
    private static void RaidRightAfterARelease(bool measured)
    {
        string p = measured ? "a raid right after a release" : "a short raid right after a release";
        Begin(); SetMode(Tight); LowVideo();
        var r1 = Raid("r1"); float e1 = EndRaid(r1, 5);
        RunTo(e1 + 5);
        Check(r1.Released && r1.ReleasedAt == e1 + 5 && SummaryMatches().Count == 1 && LedgerEmpty,
            p + ": the first raid is released at its look and its summary comes in that tick");
        float summaryAt = clock;
        if (measured)
        {
            // The next raid starts in the very next tick, with no quiet tick between; it dips the RAM while it runs.
            var dip = Steady.With(0, 1);
            var r2 = PlayRaid("r2", Steady, dip, Steady, Steady, out float look2);
            RunTo(look2 - 0.25f);
            Check(r2.Untouched && SummaryMatches().Count == 1, p + ": nothing is released before its look");
            RunTo(look2);
            var sums = SummaryMatches();
            Check(r2.Released && sums.Count == 2 && sums[1].Groups[6].Value == TextRam + "; " + Phrase(20, 20, 20, 19, 0, 0),
                p + " is noticed as just ended and measured like any other raid: its need releases it");
        }
        else
        {
            Steady.Set();
            var r2 = Raid("r2"); float e2 = EndRaid(r2, 0.5f); // one tick sampled the raid
            Check(e2 - summaryAt < 5f, p + ": the raid ends well inside the recheck window of the release");
            RunTo(e2 + 4.75f);
            Check(r2.Untouched && KeptLines().Count == 0 && Looks == 1, p + ": no look before the main menu has been back for 5 s");
            RunTo(e2 + 5);
            Check(Looks == 2 && LookTimes[^1] == e2 + 5, p + " is looked at 5 s after the main menu is back, not after the recheck window");
            Check(KeptLines().Count == 1 && KeptLines()[0] == KeptLine(2, 1, Phrase(20, 20, 20, 0, 0, 0)),
                p + " is noticed as just ended: its kept line comes, with what the raid took");
        }

        Check(Log.Warned.Count == 0, p + ": no warning");
        Hygiene("raid right after a release");
    }

    /// <summary>Before the first Arena raid of the process has ended there is no look, even with the menu up and an Arena arm pending while it is quiet; that raid is then not measured.</summary>
    private static void NoLookBeforeTheFirstArenaRaid()
    {
        Begin(); SetMode(Tight); Steady.Set(); MenuBack();
        Arm(); // armed and confirmed by the server, the game's flag not yet set: quiet
        RunTo(clock + 120);
        Check(SystemMemory.Reads == 0 && Looks == 0, "with the menu up for 120 s and an arm pending before any Arena raid ended no memory is read");
        Check(Samples == 0 && LookTimes.Count == 0 && SampleTimes.Count == 0, "with the menu up and an arm pending before any Arena raid ended no look and no sample is recorded");
        Check(LedgerEmpty && Log.Debugs.Count == 0 && Log.Warned.Count == 0, "with the menu up and an arm pending before any Arena raid ended nothing is kept or logged");
        var dip = Steady.With(0, 1);
        var r1 = PlayRaid("r1", Steady, dip, Steady, Steady, out float look);
        RunTo(look);
        Check(r1.Untouched && Summaries().Count == 0 && KeptLines().Count == 1 && KeptLines()[0] == KeptLine(2, 1, Phrase(20, 20, 20)),
            "the first Arena raid is not measured, however long the menu and the arm waited before it: the assumed need keeps it");
        Hygiene("no look before the first Arena raid");
    }

    private static void OffMode(RaidBundleReleaseMode switchTo)
    {
        string to = switchTo == Tight ? " (back to WhenMemoryIsTight)" : " (back to AfterEveryMatch)";
        Begin(); SetMode(Tight); Plenty();
        var r1 = Raid("r1"); float e1 = EndRaid(r1, 5);
        SetMode(RaidBundleReleaseMode.Off); LowRam();
        int reads = SystemMemory.Reads; // what the raid's samples read before the switch
        RunTo(e1 + 200);
        Check(r1.Untouched && StubAssets.ReleaseCalls == 0 && Summaries().Count == 0 && SystemMemory.Reads == reads && Log.Warned.Count == 0,
            "Off releases nothing, not even what was kept before, and does not read the memory");
        var r2 = Raid("r2");
        Check(r2.Untouched && Held(r2.World) == 0 && StubAssets.Tokens.Count == 4, "Off captures nothing");
        EndRaid(r2, 0);
        RunTo(clock + 100);
        Check(r1.Untouched && r2.Untouched && StubAssets.ReleaseCalls == 0 && SystemMemory.Reads == reads,
            "what was kept before a switch to Off stays kept as long as the mode is Off");
        SetMode(switchTo);
        float changed = clock;
        RunTo(clock + 11);
        Check(r1.Released && r1.ReleasedAt <= changed + 10.25f && r2.Untouched,
            "with the mode changed back, the holds kept before the switch are released (the oldest raid first)" + to);
        Check(switchTo != Tight || Looks == 1, "switching back to WhenMemoryIsTight looks at the memory once" + to);
        Hygiene("off");
    }

    private static void SwitchToEveryMatch()
    {
        Begin(); SetMode(Tight); Plenty();
        var r1 = Raid("r1"); EndRaid(r1, 5);
        var r2 = Raid("r2"); EndRaid(r2, 5);
        var r3 = Raid("r3"); float e3 = EndRaid(r3, 5);
        RunTo(e3 + 100);
        Check(StubAssets.ReleaseCalls == 0 && r1.Untouched && r2.Untouched && r3.Untouched, "three kept raids are all kept while memory is plentiful");
        SetMode(EveryMatch);
        float changed = clock;
        RunTo(clock + 40);
        Check(r1.Released && r2.Released && r3.Released, "a switch to AfterEveryMatch releases every kept raid");
        Check(r1.ReleasedAt > changed && r1.ReleasedAt <= changed + 10.25f && r2.ReleasedAt == r1.ReleasedAt + 10 && r3.ReleasedAt == r2.ReleasedAt + 10,
            "the kept raids are released one after another, oldest first, each after the recheck delay");
        var sums = SummaryMatches();
        Check(sums.Count == 3 && sums[0].Groups[5].Value == "2" && sums[1].Groups[5].Value == "1" && sums[2].Groups[5].Value == "0"
            && sums.All(m => m.Groups[6].Value == "after every match"),
            "every release of the switch reports the reason and the raids still kept");
        Hygiene("switch to every match");
    }

    private static void UnknownMemory()
    {
        Begin(); SetMode(Tight); SetMemory(-1, -1, -1);
        var r1 = Raid("r1"); EndRaid(r1, 5);
        var r2 = Raid("r2"); float e2 = EndRaid(r2, 5);
        RunTo(e2 + 4.75f);
        Check(r1.Untouched && Log.Warned.Count == 0, "unknown memory is looked at 5 s after the main menu is back, not before");
        RunTo(e2 + 5);
        Check(r1.Released && r2.Untouched, "unknown memory releases the oldest raid");
        Check(Log.Warned.Count == 1 && Log.Warned[0] == "Arena raid bundle release: the memory could not be read; holds are given back after every raid.",
            "unknown memory warns once");
        RunTo(e2 + 15);
        Check(r2.Released && Log.Warned.Count == 1, "unknown memory warns exactly once, however many raids it releases");
        var sums = SummaryMatches();
        Check(sums.Count == 2 && sums[0].Groups[6].Value == "the memory could not be read; " + Phrase(-1, -1, -1),
            "unknown memory is reported as the reason");

        // One of the three readable is enough to decide, and an unreadable one decides nothing.
        Begin(); SetMode(Tight); SetMemory(-1, 20, 12); // RAM unreadable
        var a = Raid("a"); float ea = EndRaid(a, 5);
        RunTo(ea + 60);
        Check(a.Untouched && Log.Warned.Count == 0, "unreadable RAM with plenty of commit and video memory keeps and does not warn");
        SetMemory(20, -1, 12); // commit unreadable
        RunTo(clock + 30);
        Check(a.Untouched && Log.Warned.Count == 0, "unreadable commit with plenty of RAM and video memory keeps and does not warn");
        SetMemory(20, 20, -1); // the card reports no video memory
        RunTo(clock + 30);
        Check(a.Untouched && Log.Warned.Count == 0, "unreadable video memory with plenty of RAM and commit keeps and does not warn");
        SetMemory(1.5, -1, -1);
        RunTo(clock + 10.25f);
        Check(a.Released && Log.Warned.Count == 0, "unreadable commit and video memory with low RAM release without the unknown warning");
        var named = SummaryMatches();
        Check(named.Count == 1 && named[0].Groups[6].Value == TextRam + "; " + Phrase(1.5, -1, -1),
            "an unreadable value is reported as unknown and decides nothing");
        Hygiene("unknown memory");
    }


    /// <summary>The reason the first look of a lone raid releases it with, with the given settings and memory, or "" when it is kept.</summary>
    private static string FirstLook(Action configure)
    {
        Begin(); SetMode(Tight); Plenty();
        configure();
        var raid = Raid("x");
        float e = EndRaid(raid, 5);
        RunTo(e + 6);
        var sums = SummaryMatches();
        return raid.Released && sums.Count == 1 ? sums[0].Groups[6].Value : "";
    }

    private static bool Releases(Action configure) => FirstLook(configure) != "";

    private static bool ReleasesFor(string reason, Action configure) => FirstLook(configure).StartsWith(reason + "; ");

    private static void Limits()
    {
        var ramFloor = (Action<float>)(gb => Settings.RaidBundleReleaseFreeRamGB.Value = gb);
        var videoFloor = (Action<float>)(gb => Settings.RaidBundleReleaseFreeVideoGB.Value = gb);

        // RAM: free minus the assumed 2 GB against the floor (the setting: default 2 GB, range 0.5 to 32 GB).
        Check(!Releases(() => SetMemory(4, 20, 12)), "free RAM minus the assumed need equal to the floor keeps");
        Check(ReleasesFor(TextRam, () => { SetMemory(4, 20, 12); SystemMemory.FreeRam = 4 * GB - 1; }), "free RAM minus the assumed need one byte under the floor releases");
        Check(ReleasesFor(TextRam, () => { ramFloor(8f); SetMemory(9.5, 20, 12); }), "the free RAM floor comes from the setting (8 GB, 9.5 GB free: release)");
        Check(!Releases(() => { ramFloor(8f); SetMemory(10, 20, 12); }), "the free RAM floor comes from the setting (8 GB, 10 GB free: keep)");
        Check(ReleasesFor(TextRam, () => { ramFloor(0.1f); SetMemory(2.49, 20, 12); }), "a free RAM floor below the range counts as the lowest value (0.5 GB: 2.49 GB free releases)");
        Check(!Releases(() => { ramFloor(0.1f); SetMemory(2.5, 20, 12); }), "a free RAM floor below the range counts as the lowest value (0.5 GB: 2.5 GB free keeps)");
        Check(!Releases(() => { ramFloor(100f); SetMemory(34, 20, 12); }), "a free RAM floor above the range counts as the highest value (32 GB: 34 GB free keeps)");
        Check(ReleasesFor(TextRam, () => { ramFloor(100f); SetMemory(33.9, 20, 12); }), "a free RAM floor above the range counts as the highest value (32 GB: 33.9 GB free releases)");
        Check(ReleasesFor(TextRam, () => { ramFloor(float.NaN); SetMemory(3, 20, 12); }), "a free RAM floor that is no number counts as the default (2 GB: 3 GB free releases)");
        Check(!Releases(() => { ramFloor(float.NaN); SetMemory(5, 20, 12); }), "a free RAM floor that is no number counts as the default (2 GB: 5 GB free keeps)");
        Check(ReleasesFor(TextRam, () => { Settings.RaidBundleReleaseFreeRamGB = null; SetMemory(3, 20, 12); }), "an unset free RAM floor counts as the default (2 GB: 3 GB free releases)");
        Check(!Releases(() => { Settings.RaidBundleReleaseFreeRamGB = null; SetMemory(5, 20, 12); }), "an unset free RAM floor counts as the default (2 GB: 5 GB free keeps)");

        // Commit: free minus the assumed 6 GB against the fixed 0.5 GB.
        Check(!Releases(() => SetMemory(20, 6.5, 12)), "free commit minus the assumed need equal to the fixed floor keeps");
        Check(ReleasesFor(TextCommit, () => { SetMemory(20, 6.5, 12); SystemMemory.FreeCommit = 6 * GB + GB / 2 - 1; }), "free commit minus the assumed need one byte under the fixed floor releases");
        Check(!Releases(() => { ramFloor(32f); videoFloor(32f); SetMemory(40, 6.5, 40); }), "the commit floor does not follow the settings (both at the highest value: 6.5 GB free keeps)");
        Check(ReleasesFor(TextCommit, () => { ramFloor(0.5f); videoFloor(0.5f); SetMemory(40, 6.4, 40); }), "the commit floor does not follow the settings (both at the lowest value: 6.4 GB free releases)");

        // Video memory: free minus the assumed 4 GB against the floor (default 2 GB, range 0.5 to 32 GB).
        Check(!Releases(() => SetMemory(20, 20, 6)), "free video memory minus the assumed need equal to the floor keeps");
        Check(ReleasesFor(TextVideo, () => { SetMemory(20, 20, 6); UnityEngine.Texture.currentTextureMemory += 1; }), "free video memory minus the assumed need one byte under the floor releases");
        Check(ReleasesFor(TextVideo, () => { videoFloor(3f); SetMemory(20, 20, 6.5); }), "the free video memory floor comes from the setting (3 GB, 6.5 GB free: release)");
        Check(!Releases(() => { videoFloor(3f); SetMemory(20, 20, 7); }), "the free video memory floor comes from the setting (3 GB, 7 GB free: keep)");
        Check(ReleasesFor(TextVideo, () => { videoFloor(0.1f); SetMemory(20, 20, 4.49); }), "a free video memory floor below the range counts as the lowest value (0.5 GB: 4.49 GB free releases)");
        Check(!Releases(() => { videoFloor(0.1f); SetMemory(20, 20, 4.5); }), "a free video memory floor below the range counts as the lowest value (0.5 GB: 4.5 GB free keeps)");
        Check(!Releases(() => { videoFloor(100f); SetMemory(20, 20, 36); }), "a free video memory floor above the range counts as the highest value (32 GB: 36 GB free keeps)");
        Check(ReleasesFor(TextVideo, () => { videoFloor(100f); SetMemory(20, 20, 35.9); }), "a free video memory floor above the range counts as the highest value (32 GB: 35.9 GB free releases)");
        Check(ReleasesFor(TextVideo, () => { videoFloor(float.NaN); SetMemory(20, 20, 5.9); }), "a free video memory floor that is no number counts as the default (2 GB: 5.9 GB free releases)");
        Check(!Releases(() => { videoFloor(float.NaN); SetMemory(20, 20, 6); }), "a free video memory floor that is no number counts as the default (2 GB: 6 GB free keeps)");
        Check(ReleasesFor(TextVideo, () => { Settings.RaidBundleReleaseFreeVideoGB = null; SetMemory(20, 20, 5.9); }), "an unset free video memory floor counts as the default (2 GB: 5.9 GB free releases)");
        Check(!Releases(() => { Settings.RaidBundleReleaseFreeVideoGB = null; SetMemory(20, 20, 6); }), "an unset free video memory floor counts as the default (2 GB: 6 GB free keeps)");

        // The settings do not cross over: a high RAM floor leaves the video memory alone and the other way round.
        Check(!Releases(() => { ramFloor(0.5f); videoFloor(32f); SetMemory(3, 20, 40); }), "the free RAM floor is the RAM's and the free video memory floor the video memory's (RAM)");
        Check(ReleasesFor(TextVideo, () => { ramFloor(0.5f); videoFloor(32f); SetMemory(3, 20, 35.9); }), "the free RAM floor is the RAM's and the free video memory floor the video memory's (video memory)");
        Check(ReleasesFor(TextRam, () => { ramFloor(32f); videoFloor(0.5f); SetMemory(33.9, 20, 5); }), "the free video memory floor is the video memory's and the free RAM floor the RAM's (RAM)");

        // The values are read apart: RAM is not commit.
        Check(ReleasesFor(TextRam, () => SetMemory(1.5, 20, 12)), "low RAM alone releases with the RAM reason");
        Check(ReleasesFor(TextCommit, () => SetMemory(20, 0.25, 12)), "low commit alone releases with the commit reason");
        Check(ReleasesFor(TextVideo, () => SetMemory(20, 20, 1)), "low video memory alone releases with the video memory reason");

        // The reason named is the first in the order RAM, commit, video memory.
        Check(ReleasesFor(TextRam, () => SetMemory(1.5, 0.25, 1)), "with all three low the RAM is named as the reason");
        Check(ReleasesFor(TextRam, () => SetMemory(1.5, 0.25, 12)), "with RAM and commit low the RAM is named as the reason");
        Check(ReleasesFor(TextRam, () => SetMemory(1.5, 20, 1)), "with RAM and video memory low the RAM is named as the reason");
        Check(ReleasesFor(TextCommit, () => SetMemory(20, 0.25, 1)), "with commit and video memory low the commit is named as the reason");
        Hygiene("limits");
    }

    /// <summary>A release that has begun pauses while the next raid is prepared or runs and goes on after it: the next raid's world exists.</summary>
    private static void ReleaseInProgressWhenTheNextWorldAppears()
    {
        Begin(); SetMode(Tight); Plenty();
        var r1 = Raid("r1", 70, "common");
        float e1 = EndRaid(r1, 5);
        LowRam();
        RunTo(e1 + 5);
        Check(r1.ReleasedCount == 32 && Summaries().Count == 0, "the release of a big raid begins at the look with the tick's budget");
        var r2 = Raid("r2", 3, "common"); // the next raid's world is the game's world now, and it retains the shared bundle again
        Check(StubAssets.Count("common") == 38 + 3, "the next raid's models retain the shared bundle on top of the first raid's holds");
        RunTo(clock + 30);
        Check(r1.ReleasedCount == 32 && StubAssets.ReleaseCalls == 32, "a release in progress pauses while the next raid's world exists");
        Check(Looks == 1 && r2.Untouched, "the memory is not looked at again while a release runs or a raid world exists");
        float e2 = EndRaid(r2, 0); // tick A is paused, tick B takes up the release again
        Check(r1.ReleasedCount == 64, "a release in progress goes on after the next raid, without a new request");
        At(clock + 0.25f);
        Check(r1.Released && Summaries().Count == 1 && StubAssets.ReleaseCalls == 70, "a release in progress is finished after the next raid");
        StubAssets.Settle();
        Check(r2.Untouched && StubAssets.Count("common") == 3 && StubAssets.Loaded("common") && StubAssets.Unloads("common") == 0,
            "no bundle the next raid retained is unloaded by the release of the first");
        Check(!StubAssets.Loaded("r1-0") && !StubAssets.Loaded("r1-69") && StubAssets.Loaded("r2-0") && StubAssets.Loaded("r2-2"),
            "the bundles only the first raid held are unloaded and the next raid's models stay");
        Check(Looks == 1, "the release that went on needed no second look at the memory");
        float done = clock;
        RunTo(done + 9.75f);
        Check(r2.Untouched, "the next raid is not touched before the recheck delay");
        RunTo(done + 10);
        Check(r2.Released && Looks == 2 && StubAssets.DoubleReleases == 0 && StubAssets.ReleaseCalls == 73,
            "the next raid is released after the recheck delay, each hold exactly once");
        Hygiene("release in progress");
    }

    private static void OrdinaryRaidInEveryMode()
    {
        foreach (var mode in new[] { Tight, EveryMatch, RaidBundleReleaseMode.Off })
        {
            Begin(); SetMode(mode); LowRam();
            var world = NewWorld(); // not armed, not active
            var bodies = Enumerable.Range(0, 3).Select(_ => NewBody(world)).ToList();
            var tokens = bodies.Select(b => Wear(b.View, "vest", "helmet")).ToList();
            var direct = new Item("gun").GetAllBundleTokens();
            var pools = new ObjectsFactory.Pools();
            var key = new ResourceKey("pooled");
            var p1 = StubAssets.Retain(new[] { "pooled" }); var p2 = StubAssets.Retain(new[] { "pooled" });
            pools.AddToken(key, p1); pools.AddToken(key, p2);
            Check(Held(world) == 0 && LedgerEmpty, "an ordinary raid captures nothing in any mode");
            Check(tokens.All(t => t != null && !t._released) && ReferenceEquals(direct, StubAssets.Tokens[3]) && ReferenceEquals(pools.PoolsDictionary[key].BundleToken, p2)
                && StubAssets.Tokens.Count == 3 + 1 + 2, "an ordinary raid's tokens and results are the game's in any mode");
            FinishAll();
            RunTo(clock + 5);
            world.Destroyed = true;
            RunTo(clock + 120);
            Check(StubAssets.ReleaseCalls == 0 && StubAssets.Count("vest") == 3 && StubAssets.Count("helmet") == 3 && StubAssets.Count("pooled") == 2,
                "an ordinary raid releases nothing and its counts are the game's in any mode");
            Check(SystemMemory.Reads == 0 && Log.Debugs.Count == 0 && Log.Warned.Count == 0 && Log.Infos.Count == 0 && LedgerEmpty,
                "an ordinary raid reads no memory and logs nothing in any mode");
        }

        Hygiene("ordinary raid in every mode");
    }

    // ---- The game's flag, the menu and the quiet between raids -------------------------------------------------

    /// <summary>From GamePrepare on (the game's flag), long before the next raid's world is the singleton or a body is built, nothing is looked at.</summary>
    private static void NoLookWhileTheNextRaidLoads()
    {
        Begin(); SetMode(Tight); LowRam();
        var r1 = Raid("r1"); EndRaid(r1, 5);
        // GamePrepare of the next Arena raid: the flag is set, the main menu is still around, no world, no body.
        InGameStatus.InRaid = true; Arm();
        RunTo(clock + 400);
        Check(Looks == 0 && r1.Untouched && StubAssets.ReleaseCalls == 0,
            "from GamePrepare on (the game's flag set) nothing is looked at or released, before the next raid's world exists");
        var world = NewWorld();
        RunTo(clock + 400);
        Check(Looks == 0 && r1.Untouched, "nothing is looked at or released while the next raid's world is the singleton and no body is built");
        var r2 = Fill(world, "r2", 2);
        RunTo(clock + 400);
        Check(Looks == 0 && r1.Untouched && r2.Untouched, "nothing is looked at or released while the next raid runs");
        float e2 = EndRaid(r2, 5);
        RunTo(e2 + 4.75f);
        Check(Looks == 0 && r1.Untouched, "after the raid the main menu has to be back for 5 s before the memory is looked at");
        RunTo(e2 + 5);
        Check(r1.Released && r2.Untouched && Looks == 1, "after that raid the oldest raid is released in the menu");
        Hygiene("no look while the next raid loads");
    }

    /// <summary>The game's flag alone pauses a release that has begun, and it finishes after the raid, each hold exactly once.</summary>
    private static void ReleasePausesWithTheFlag()
    {
        Begin(); SetMode(Tight); Plenty();
        var r1 = Raid("r1", 70, "common");
        float e1 = EndRaid(r1, 5);
        LowRam();
        RunTo(e1 + 5);
        Check(r1.ReleasedCount == 32 && Summaries().Count == 0 && StubAssets.ReleaseCalls == 32, "the release of a big raid begins at the look with the tick's budget");
        InGameStatus.InRaid = true; // the next raid is prepared: no world yet
        RunTo(clock + 120);
        Check(r1.ReleasedCount == 32 && StubAssets.ReleaseCalls == 32 && Summaries().Count == 0,
            "a release in progress pauses while the game's flag is set");
        InGameStatus.InRaid = false; // the raid is over (or never came)
        At(clock + 0.25f);
        Check(r1.ReleasedCount == 64, "a release that was paused by the flag goes on when the flag is cleared");
        At(clock + 0.25f);
        Check(r1.Released && StubAssets.ReleaseCalls == 70 && StubAssets.DoubleReleases == 0 && Summaries().Count == 1 && Summaries()[0].Released == 70,
            "a release in progress finishes after the raid, each hold exactly once");
        Check(Looks == 1, "the release that went on needed no second look at the memory");
        Hygiene("release pauses with the flag");
    }

    /// <summary>A request the ledger has not taken is dropped when the quiet ends; the quiet's return releases nothing unless the policy asks again.</summary>
    private static void UntakenRequestIsDropped()
    {
        Begin(); SetMode(EveryMatch);
        var r1 = Raid("r1");
        r1.World.Destroyed = true; InGameStatus.InRaid = false; Disarm();
        At(clock + 0.25f); // A: noticed gone
        At(clock + 0.25f); // B: the policy asks, the ledger has not settled the raid and does not take the request
        float b = clock;
        Check(r1.Untouched, "the request of tick B is not taken before the settle tick");
        InGameStatus.InRaid = true; // the next raid is prepared before the ledger took the request
        RunTo(b + 2);
        Check(r1.Untouched && StubAssets.ReleaseCalls == 0, "nothing is released while the flag is set and a request waits");
        InGameStatus.InRaid = false;
        RunTo(b + 4);
        Check(r1.Untouched, "an untaken request is dropped when the quiet ends: nothing is released when the quiet returns");
        RunTo(b + 9.75f);
        Check(r1.Untouched, "after a dropped request nothing is released before the policy asks again");
        RunTo(b + 10);
        Check(r1.Released && r1.ReleasedAt == b + 10, "the policy asks again at its next look and the raid is released then");
        Hygiene("untaken request");
    }

    /// <summary>WhenMemoryIsTight looks at the memory only while the main menu exists and 5 s after it appeared; the timer restarts after a raid.</summary>
    private static void MenuGate()
    {
        Begin(); SetMode(Tight); LowRam();
        var r1 = Raid("r1");
        EndRaid(r1, 5, menu: false); // the result screens: no main menu yet
        RunTo(clock + 600);
        Check(Looks == 0 && r1.Untouched && StubAssets.ReleaseCalls == 0,
            "WhenMemoryIsTight does not look at the memory while the main menu does not exist, however long");
        MenuBack();
        At(clock + 0.25f); float seen = clock;
        RunTo(seen + 4.75f);
        Check(Looks == 0 && r1.Untouched, "WhenMemoryIsTight does not look before the main menu has been there for 5 s");
        RunTo(seen + 5);
        Check(r1.Released && Looks == 1, "WhenMemoryIsTight looks 5 s after the main menu appeared");

        // The menu timer restarts with every raid: a menu that was back for a long time before the raid does not count.
        Begin(); SetMode(Tight); Plenty();
        r1 = Raid("r1"); float e1 = EndRaid(r1, 5);
        RunTo(e1 + 30);
        int reads = Looks;
        Check(reads >= 2 && r1.Untouched, "the menu was back for a long time and the memory was fine");
        LowRam();
        var r2 = Raid("r2"); float e2 = EndRaid(r2, 5);
        RunTo(e2 + 4.75f);
        Check(Looks == reads && r1.Untouched, "the menu timer restarts after a raid: no look before the menu has been back for 5 s");
        RunTo(e2 + 5);
        Check(r1.Released && r2.Untouched, "the menu timer restarts after a raid: the look comes 5 s after the menu is back");

        // The menu goes away again (a loading screen between two screens): the timer starts anew.
        Begin(); SetMode(Tight); LowRam();
        r1 = Raid("r1"); EndRaid(r1, 5, menu: false);
        MenuBack(); At(clock + 0.25f);
        RunTo(clock + 3);
        MenuGone();
        RunTo(clock + 30);
        Check(Looks == 0 && r1.Untouched, "a menu that is gone again is not counted for the time before");
        MenuBack(); At(clock + 0.25f); float again = clock;
        RunTo(again + 4.75f);
        Check(Looks == 0 && r1.Untouched, "the menu timer starts anew when the menu comes back");
        RunTo(again + 5);
        Check(r1.Released, "the look comes 5 s after the menu came back");
        Hygiene("menu gate");
    }

    /// <summary>An ordinary raid in the same process as kept Arena raids: nothing is captured or released while it loads and runs, and
    /// the oldest Arena raid goes in the menu afterwards.</summary>
    private static void OrdinaryRaidBetweenArenaRaids()
    {
        Begin(); SetMode(Tight); Plenty();
        var r1 = Raid("r1"); EndRaid(r1, 5);
        var r2 = Raid("r2"); float e2 = EndRaid(r2, 5);
        RunTo(e2 + 6); // looked at once while plenty: kept
        Check(Looks == 1 && r1.Untouched && r2.Untouched, "two Arena raids are kept while memory is plentiful");
        LowRam();
        Prepare(); // an ordinary raid: not armed, not active
        RunTo(clock + 100);
        var ordinary = NewWorld();
        var bodies = Enumerable.Range(0, 3).Select(_ => NewBody(ordinary)).ToList();
        var tokens = bodies.Select(b => Wear(b.View, "vest", "helmet")).ToList();
        var direct = new Item("gun").GetAllBundleTokens();
        var pools = new ObjectsFactory.Pools();
        var key = new ResourceKey("pooled");
        var p1 = StubAssets.Retain(new[] { "pooled" }); var p2 = StubAssets.Retain(new[] { "pooled" });
        pools.AddToken(key, p1); pools.AddToken(key, p2);
        Check(Held(ordinary) == 0 && !LedgerEmpty, "an ordinary raid between Arena raids captures nothing and tracks nothing");
        Check(tokens.All(t => t != null && !t._released) && !direct._released && ReferenceEquals(pools.PoolsDictionary[key].BundleToken, p2),
            "an ordinary raid's results between Arena raids are the game's");
        FinishAll();
        RunTo(clock + 300);
        Check(Looks == 1 && r1.Untouched && r2.Untouched && StubAssets.ReleaseCalls == 0,
            "nothing is looked at or released while an ordinary raid loads and runs");
        ordinary.Destroyed = true; InGameStatus.InRaid = false; MenuBack();
        At(clock + 0.25f); float end = clock; // no Arena world is tracked: the first tick is quiet and starts the menu timer
        RunTo(end + 4.75f);
        Check(r1.Untouched, "after an ordinary raid the main menu has to be back for 5 s before the memory is looked at");
        RunTo(end + 5);
        Check(r1.Released && r2.Untouched && Looks == 2, "the oldest Arena raid is released in the menu after an ordinary raid when memory is tight");
        Check(tokens.All(t => !t._released) && !direct._released && !p1._released && !p2._released
            && StubAssets.Count("vest") == 3 && StubAssets.Count("helmet") == 3 && StubAssets.Count("pooled") == 2,
            "the ordinary raid's own tokens and counts are untouched by the release");
        Hygiene("ordinary raid between Arena raids");
    }

    /// <summary>Outside an Arena raid (not active, not armed) the capture hooks do not even look up the owner of a body or at the world.</summary>
    private static void OutsideAnArenaRaid()
    {
        Begin();
        var world = NewWorld();
        var bodies = Enumerable.Range(0, 3).Select(_ => NewBody(world)).ToList();
        UnityEngine.Component.LookupCalls = 0; Singleton<GameWorld>.Reads = 0;
        foreach (var b in bodies) Wear(b.View, "vest", "helmet");
        Check(UnityEngine.Component.LookupCalls == 0, "outside an Arena raid the worn item hooks look up no body owner");
        var pools = new ObjectsFactory.Pools();
        var key = new ResourceKey("pooled");
        pools.AddToken(key, StubAssets.Retain(new[] { "pooled" })); pools.AddToken(key, StubAssets.Retain(new[] { "pooled" }));
        Check(Singleton<GameWorld>.Reads == 0, "outside an Arena raid a replaced pool token looks at no world");
        Check(Held(world) == 0 && LedgerEmpty && Log.Warned.Count == 0, "outside an Arena raid nothing is captured");

        // The counters are alive: armed for this map, the same calls look things up.
        Arm();
        UnityEngine.Component.LookupCalls = 0; Singleton<GameWorld>.Reads = 0;
        Wear(bodies[0].View, "armed-a");
        Check(UnityEngine.Component.LookupCalls > 0 && Held(world) == 1, "in an armed session the worn item hooks look up the body owner");
        pools.AddToken(key, StubAssets.Retain(new[] { "pooled" }));
        Check(Singleton<GameWorld>.Reads > 0 && Held(world) == 2, "in an armed session a replaced pool token looks at the world");
        Hygiene("outside an Arena raid");
    }

    /// <summary>The follow-up measurement exists in developer mode only; the numbers are hand-computed for one kept raid that shares bundles with the released one.</summary>
    private static void DeveloperFollowUp(bool developer)
    {
        Begin(); SetMode(Tight); Plenty(); ArenaLog.DeveloperEnabled = developer;
        var r1 = Raid("r1", 1, "shared"); EndRaid(r1, 5);
        var r2 = Raid("r2", 1, "shared"); float e2 = EndRaid(r2, 5);
        LowRam();
        RunTo(e2 + 5);
        Check(r1.Released && r2.Untouched, "the oldest raid is released, the second shares a bundle with it and stays kept");
        Plenty();
        float t = clock;
        Check((HoldsField("_releasedNodes") != null) == developer, "the released bundles are noted in developer mode only");
        RunTo(t + 9.75f);
        Check(FollowUps().Count == 0, "the follow-up line is not early");
        RunTo(t + 10);
        if (!developer)
        {
            Check(FollowUps().Count == 0 && FollowLines().Count == 0 && (float)HoldsField("_followUpAt") < 0f,
                "outside developer mode there is no follow-up line");
        }
        else
        {
            var lines = FollowLines();
            Check(lines.Count == 3 && lines[0] == "1 of 2 released bundles are still held, 1 are loaded",
                "ten seconds later one line says how many released bundles are still held");
            Check(lines.Count == 3 && lines[1] == "2 bundles loaded in all; 0 pool tokens (0 without a pool, 0 bundle holds in those), 0 list tokens, 1 holds kept for other raids; " +
                "0 bundles with holds of unlisted holders (0 holds), 0 of them among the released ones; 0 bundles with fewer holds than listed",
                "the holds kept for other raids explain the released bundles they share, nobody else is listed");
            Check(lines.Count == 3 && lines[2] == "unlisted holders: ", "in developer mode the follow-up names the unlisted holders (none)");
        }

        Check(Log.Infos.Count == 0, "the Info log level is never used");
        Hygiene("developer follow-up");
    }

    // ---- What a raid takes ---------------------------------------------------------------------------------------------
    //
    // A raid takes more at its peak than it leaves behind. The tick samples the free memory every 2 s from the first not-quiet tick of
    // an armed or active Arena raid to the first look after the menu is back, and the look measures the raid: the level at the look
    // before it minus the lowest reading. The scenarios play raids whose memory follows a script (PlayRaid).

    private const string TextRam = "the next raid would leave too little RAM free";
    private const string TextCommit = "the next raid would run the page file out";
    private const string TextVideo = "the next raid would leave too little video memory free";
    private static readonly string[] ValueNames = { "RAM", "commit", "video memory" };
    private static readonly string[] ValueReasons = { TextRam, TextCommit, TextVideo };

    private static string GBText(double gb) => gb.ToString("0.0", CultureInfo.InvariantCulture);

    /// <summary>The policy's phrase for a reading: free values in GB (negative: unknown) and what a raid takes in GB (negative: assumed).</summary>
    private static string Phrase(double ram, double commit, double video, double ramNeed = -1, double commitNeed = -1, double videoNeed = -1,
        string ramFloor = "2.0", string videoFloor = "2.0")
    {
        static string Part(string name, double free, double need, double assumed, string floor)
            => free < 0
                ? name + " not a limit or unknown"
                : name + " " + GBText(free) + " GB free, a raid takes " + GBText(need >= 0 ? need : assumed) + (need >= 0 ? "" : " (assumed)")
                  + ", " + floor + " wanted at its peak";
        return Part("RAM", ram, ramNeed, 2, ramFloor) + "; " + Part("commit", commit, commitNeed, 6, "0.5") + "; "
            + Part("video memory", video, videoNeed, 4, videoFloor);
    }

    private static string KeptLine(int holds, int raids, string phrase)
        => $"Arena raid bundle holds: {holds} holds of {raids} raids kept (kept; {phrase})";

    private readonly record struct Mem(double Ram, double Commit, double Video)
    {
        internal void Set() => SetMemory(Ram, Commit, Video);
        internal Mem With(int value, double gb) => value switch { 0 => this with { Ram = gb }, 1 => this with { Commit = gb }, _ => this with { Video = gb } };
    }

    private static readonly Mem Steady = new(20, 20, 20);

    private enum Phase { Loading, Running, Teardown, Menu }

    /// <summary>
    /// One Arena raid whose memory follows a script from the first tick of its loading to the first look in the menu: it loads for 4 s,
    /// runs for 6 s, its world is gone and the game's flag cleared while the main menu is not back yet for 4 s (the teardown), and the
    /// menu is back until the look, 5 s after it appeared. <paramref name="look"/> is the time of that look.
    /// </summary>
    private static RaidInfo PlayRaid(string tag, Mem loading, Mem running, Mem teardown, Mem menu, out float look, int items = 2)
    {
        loading.Set();
        var raid = Raid(tag, items);
        RunTo(clock + 4);
        running.Set();
        RunTo(clock + 6);
        raid.World.Destroyed = true; InGameStatus.InRaid = false; Disarm();
        teardown.Set();
        At(clock + 0.25f); At(clock + 0.25f);
        RunTo(clock + 4);
        menu.Set();
        MenuBack();
        At(clock + 0.25f);
        look = clock + 5;
        return raid;
    }

    private static RaidInfo PlayWithDip(string tag, Phase phase, Mem dip, Mem rest, out float look)
        => PlayRaid(tag, phase == Phase.Loading ? dip : rest, phase == Phase.Running ? dip : rest, phase == Phase.Teardown ? dip : rest,
            phase == Phase.Menu ? dip : rest, out look);

    private static string PhaseText(Phase phase) => phase switch
    {
        Phase.Loading => "while the raid loads",
        Phase.Running => "while the raid runs",
        Phase.Teardown => "during the teardown, before the main menu is back",
        _ => "in the menu before the look",
    };

    /// <summary>The second raid takes more than the assumed need says: where the assumed need keeps, the measured one releases. Each value, each phase.</summary>
    private static void MeasuredNeedReleases()
    {
        double[] dips = { 1, 0, 1 }, menuDips = { 8, 8, 8 };
        foreach (var phase in new[] { Phase.Loading, Phase.Running, Phase.Teardown, Phase.Menu })
        for (int v = 0; v < 3; v++)
        {
            Begin(); SetMode(Tight); Steady.Set();
            var r1 = PlayRaid("r1", Steady, Steady, Steady, Steady, out float look1);
            RunTo(look1);
            Check(r1.Untouched && Summaries().Count == 0 && KeptLines().Count == 1 && KeptLines()[0] == KeptLine(2, 1, Phrase(20, 20, 20)),
                "a steady memory keeps the first raid: the assumed need decides");
            double depth = phase == Phase.Menu ? menuDips[v] : dips[v];
            var dip = Steady.With(v, depth);
            var r2 = PlayWithDip("r2", phase, dip, Steady, out float look2);
            RunTo(look2 - 0.25f);
            Check(r1.Untouched && r2.Untouched, "nothing is released before the look");
            RunTo(look2);
            var need = new double[3]; need[v] = 20 - depth;
            var free = phase == Phase.Menu ? dip : Steady;
            var sums = SummaryMatches();
            Check(r1.Released && r2.Untouched && sums.Count == 1
                && sums[0].Groups[6].Value == ValueReasons[v] + "; " + Phrase(free.Ram, free.Commit, free.Video, need[0], need[1], need[2]),
                "a " + ValueNames[v] + " dip " + PhaseText(phase) + " is part of what a raid takes: a need above the assumed one releases");
            Hygiene("measured need releases");
        }
    }

    /// <summary>The second raid takes less than the assumed need says (nothing, or it even rose): where the assumed need releases, the measured one keeps.</summary>
    private static void MeasuredNeedKeeps(bool rose)
    {
        Mem[] levels = { new(3.5, 20, 20), new(20, 6, 20), new(20, 20, 3) };
        Mem[] risen = { new(3.9, 20, 20), new(20, 6.4, 20), new(20, 20, 5.4) };
        for (int v = 0; v < 3; v++)
        {
            var m = levels[v];
            var m2 = rose ? risen[v] : m;
            Begin(); SetMode(Tight); m.Set();
            var r1 = PlayRaid("r1", m, m, m, m, out float look1);
            RunTo(look1);
            var first = SummaryMatches();
            Check(r1.Released && first.Count == 1 && first[0].Groups[6].Value == ValueReasons[v] + "; " + Phrase(m.Ram, m.Commit, m.Video),
                "the first raid is not measured: the assumed need releases it at a level where a measured need of nothing keeps");
            RunTo(clock + 0.5f); // a quiet tick after the release: the kept raids are counted again before the next raid starts
            var r2 = PlayRaid("r2", m2, m2, m2, m2, out float look2);
            RunTo(look2);
            var lines = KeptLines();
            Check(r2.Untouched && Summaries().Count == 1 && lines.Count == 1 && lines[0] == KeptLine(2, 1, Phrase(m2.Ram, m2.Commit, m2.Video, 0, 0, 0)),
                rose ? "a raid that left more free than the level before it took nothing: a measured need of nothing keeps (" + ValueNames[v] + ")"
                    : "a raid that left the memory as it was took nothing: a measured need of nothing keeps (" + ValueNames[v] + ")");
            Hygiene("measured need keeps");
        }
    }

    /// <summary>The larger of the last two needs, value by value; the third raid pushes the first one's need out.</summary>
    private static void LargerOfTheLastTwoNeeds()
    {
        Begin(); SetMode(Tight);
        var s = new Mem(30, 30, 30);
        s.Set();
        PlayRaid("r1", s, s, s, s, out float look);
        RunTo(look);
        var lines = KeptLines();
        Check(lines.Count == 1 && lines[0] == KeptLine(2, 1, Phrase(30, 30, 30)), "the first Arena raid of the process is not measured: the assumed need decides");
        double[][] needs = { new[] { 10.0, 1, 5 }, new[] { 2.0, 7, 1 }, new[] { 1.0, 1, 2 } };
        double[][] shown = { new[] { 10.0, 1, 5 }, new[] { 10.0, 7, 5 }, new[] { 2.0, 7, 2 } };
        string[] labels =
        {
            "the second raid is measured against the look before it, each value on its own",
            "the larger of the last two needs is used, value by value",
            "a third raid pushes the first one's need out: the larger of the last two needs is used",
        };
        for (int i = 0; i < 3; i++)
        {
            var dip = new Mem(30 - needs[i][0], 30 - needs[i][1], 30 - needs[i][2]);
            PlayRaid("r" + (i + 2), s, dip, s, s, out look);
            RunTo(look);
            lines = KeptLines();
            Check(lines.Count == i + 2 && lines[^1] == KeptLine(2 * (i + 2), i + 2, Phrase(30, 30, 30, shown[i][0], shown[i][1], shown[i][2])), labels[i]);
        }

        Check(StubAssets.ReleaseCalls == 0, "plenty of memory keeps four raids");
        Hygiene("larger of the last two needs");
    }

    private static string RaidNeedText(string field)
    {
        var need = (RaidBundleNeed)HoldsField(field);
        return need.RamBytes + "/" + need.CommitBytes + "/" + need.VideoBytes;
    }

    /// <summary>A start that never became a raid (armed, loading, aborted, no world tracked) measures nothing and leaves the earlier need in place.</summary>
    private static void AbortedStartMeasuresNothing()
    {
        Begin(); SetMode(Tight); Steady.Set();
        PlayRaid("r1", Steady, Steady, Steady, Steady, out float look);
        RunTo(look);
        PlayRaid("r2", Steady, Steady.With(0, 12), Steady, Steady, out look);
        RunTo(look);
        var lines = KeptLines();
        Check(lines.Count == 2 && lines[1] == KeptLine(4, 2, Phrase(20, 20, 20, 8, 0, 0)), "the second raid is measured against the look before it, each value on its own");
        string measured = RaidNeedText("_need");

        // The next start is armed and loading, then given up: no world, no worn item, the memory at rock bottom while it lasted.
        SetMemory(0, 0, 0);
        Prepare(); Arm();
        RunTo(clock + 10);
        Check((bool)HoldsField("_sampling"), "an armed start that is loading is sampled");
        InGameStatus.InRaid = false; Disarm();
        Steady.Set(); MenuBack();
        At(clock + 0.25f); float seen = clock;
        int looks = Looks;
        RunTo(seen + 5);
        Check(Looks == looks + 1, "the look after a start that never became a raid comes 5 s after the menu is back");
        Check(!(bool)HoldsField("_sampling"), "the first look after the menu is back ends the sampling of a start that never became a raid");
        Check(RaidNeedText("_need") == measured, "a start that never became a raid measures nothing: the earlier need stays in place");

        // And the next real raid is measured on its own, the earlier need still one of the last two.
        PlayRaid("r3", Steady, Steady.With(0, 18), Steady, Steady, out look);
        RunTo(look);
        lines = KeptLines();
        Check(lines.Count == 3 && lines[2] == KeptLine(6, 3, Phrase(20, 20, 20, 8, 0, 0)),
            "a start that never became a raid leaves the earlier need one of the last two");
        Hygiene("aborted start");
    }

    /// <summary>Before any Arena raid ended nothing is read and not even the game's singletons are looked at; afterwards the menu is looked at every 10 s,
    /// kept raids or not, and the next raid is measured against the latest look.</summary>
    private static void LooksBetweenRaids()
    {
        foreach (var mode in new[] { Tight, EveryMatch, RaidBundleReleaseMode.Off })
        {
            Begin(); SetMode(mode); MenuBack();
            Singleton<GameWorld>.Reads = 0; Singleton<EFT.UI.MenuUI>.Reads = 0;
            RunTo(clock + 120);
            Check(SystemMemory.Reads == 0, "before an Arena raid ended the tick reads no memory, in every mode");
            Check(Singleton<GameWorld>.Reads == 0 && Singleton<EFT.UI.MenuUI>.Reads == 0,
                "before an Arena raid ended the tick does not even look at the game's singletons, in every mode");
        }

        Begin(); SetMode(Tight);
        var low = new Mem(1.5, 20, 20);
        low.Set();
        var r1 = PlayRaid("r1", low, low, low, low, out float look1);
        RunTo(look1);
        Check(r1.Released && LedgerEmpty, "the first raid is released at its look and nothing is kept now");
        int looks = Looks;
        Plenty();
        Steady.Set();
        RunTo(clock + 62);
        var times = LookTimes.Skip(looks).ToList();
        Check(times.Count >= 5 && Enumerable.Range(1, times.Count - 1).All(i => times[i] - times[i - 1] == 10f),
            "after the first Arena raid the menu is looked at every 10 s, with nothing kept");
        var rest = new Mem(10, 20, 20);
        var r2 = PlayRaid("r2", rest, rest, rest, rest, out float look2);
        RunTo(look2);
        var sums = SummaryMatches();
        Check(r2.Released && sums.Count == 2 && sums[1].Groups[6].Value == TextRam + "; " + Phrase(10, 20, 20, 10, 0, 0),
            "the next raid is measured against the latest look, taken while nothing was kept");
        Hygiene("looks between raids");
    }

    /// <summary>The memory is sampled every 2 s from the first not-quiet tick of an armed or active Arena raid to the first look after the menu is back, and only then.</summary>
    private static void SamplingCadence()
    {
        Begin(); SetMode(Tight); Plenty(); MenuBack();
        // The server's arm comes while the menu is still up: nothing is sampled before the game prepares the raid.
        Arm(); RunTo(clock + 3);
        Check(Samples == 0 && SystemMemory.Reads == 0, "an Arena raid that is armed while the game is quiet is not sampled before the raid is prepared");
        var r1 = Raid("r1"); // GamePrepare: the flag is set, the menu is gone
        float t0 = clock;
        RunTo(clock + 21);
        Check(Samples >= 10 && SampleTimes[0] == t0 + 0.25f, "sampling starts at the first tick of a raid that is prepared");
        Check(Enumerable.Range(1, SampleTimes.Count - 1).All(i => SampleTimes[i] - SampleTimes[i - 1] == 2f),
            "the memory is sampled every 2 s while an Arena raid is prepared, runs and is torn down");
        Check(Looks == 0, "no look at the memory while an Arena raid is prepared or runs");

        // The teardown: the world is gone and the flag cleared, the menu is not back yet.
        r1.World.Destroyed = true; InGameStatus.InRaid = false; Disarm();
        int before = Samples;
        RunTo(clock + 10);
        Check(Samples >= before + 4 && Looks == 0, "the sampling goes on through the teardown, while the game is quiet again, until the first look after the menu is back");
        MenuBack(); At(clock + 0.25f); float seen = clock;
        RunTo(seen + 5);
        Check(Looks == 1, "the first look comes 5 s after the main menu is back");
        Check(Enumerable.Range(1, SampleTimes.Count - 1).All(i => SampleTimes[i] - SampleTimes[i - 1] == 2f),
            "the memory is sampled every 2 s while an Arena raid is prepared, runs and is torn down");
        int after = Samples;
        RunTo(clock + 60);
        Check(Samples == after && Looks >= 5, "the sampling ends at the first look after the menu is back");

        // An ordinary raid (not armed, not active) between Arena raids is not sampled.
        Prepare(); var ordinary = NewWorld();
        int reads = SystemMemory.Reads;
        RunTo(clock + 30);
        Check(Samples == after && SystemMemory.Reads == reads, "an ordinary raid is not sampled");
        ordinary.Destroyed = true; InGameStatus.InRaid = false; MenuBack();
        RunTo(clock + 30);
        Check(Samples == after, "an ordinary raid is not sampled");

        foreach (var mode in new[] { EveryMatch, RaidBundleReleaseMode.Off })
        {
            Begin(); SetMode(mode); Plenty();
            Raid("r"); RunTo(clock + 30);
            Check(SystemMemory.Reads == 0, "no memory is read, not even a sample, while an Arena raid runs in AfterEveryMatch and in Off");
        }

        Hygiene("sampling cadence");
    }

    /// <summary>The mode switched away from WhenMemoryIsTight during a raid drops the sampling; the raid is measured by nobody, or only from the switch back on.</summary>
    private static void ModeSwitchedDuringARaid()
    {
        // Switched to Off for the rest of the raid: nothing is read, nothing is measured.
        Begin(); SetMode(Tight); Steady.Set();
        PlayRaid("r1", Steady, Steady, Steady, Steady, out float look1);
        RunTo(look1);
        string before = RaidNeedText("_need");
        var r2 = Raid("r2");
        RunTo(clock + 4);
        Check((bool)HoldsField("_sampling"), "an Arena raid in WhenMemoryIsTight is sampled");
        Steady.With(0, 5).Set();
        RunTo(clock + 4);
        SetMode(RaidBundleReleaseMode.Off);
        RunTo(clock + 0.5f);
        Check(!(bool)HoldsField("_sampling"), "the mode switched away from WhenMemoryIsTight drops the sampling");
        int reads = SystemMemory.Reads;
        RunTo(clock + 10);
        Check(SystemMemory.Reads == reads, "a raid in Off is not sampled");
        r2.World.Destroyed = true; InGameStatus.InRaid = false; Disarm(); Steady.Set(); MenuBack();
        RunTo(clock + 30);
        SetMode(Tight);
        RunTo(clock + 30);
        Check(RaidNeedText("_need") == before && !(bool)HoldsField("_sampling"), "a raid whose sampling was dropped measures nothing");

        // Switched away and back inside the raid: the sampling starts afresh, what was sampled before the switch is forgotten.
        Begin(); SetMode(Tight); Steady.Set();
        PlayRaid("r1", Steady, Steady, Steady, Steady, out look1);
        RunTo(look1);
        r2 = Raid("r2");
        RunTo(clock + 4);
        Steady.With(0, 5).Set();
        RunTo(clock + 4);
        SetMode(RaidBundleReleaseMode.AfterEveryMatch);
        RunTo(clock + 0.5f);
        SetMode(Tight);
        Steady.Set();
        RunTo(clock + 6);
        r2.World.Destroyed = true; InGameStatus.InRaid = false; Disarm();
        At(clock + 0.25f); At(clock + 0.25f);
        MenuBack(); At(clock + 0.25f);
        RunTo(clock + 5);
        var lines = KeptLines();
        Check(lines.Count == 2 && lines[1] == KeptLine(4, 2, Phrase(20, 20, 20, 0, 0, 0)),
            "the sampling dropped by a switch away from WhenMemoryIsTight starts afresh after the switch back");
        Hygiene("mode switched during a raid");
    }

    /// <summary>Free video memory is the card's memory minus the textures, never below zero, and unknown when the card reports none.</summary>
    private static void VideoMemory()
    {
        // Textures beyond the card: free video memory is zero, a reading that is low.
        string reason = FirstLook(() =>
        {
            UnityEngine.SystemInfo.graphicsMemorySize = 8192;
            UnityEngine.Texture.currentTextureMemory = 10UL * GB;
        });
        Check(reason == TextVideo + "; " + Phrase(20, 20, 0), "free video memory is the video memory minus the textures, never below zero");

        // The card reports no video memory: unknown, and the other two values decide alone.
        Begin(); SetMode(Tight); Plenty();
        UnityEngine.SystemInfo.graphicsMemorySize = 0;
        UnityEngine.Texture.currentTextureMemory = 2UL * GB;
        var raid = Raid("x"); float e = EndRaid(raid, 5);
        RunTo(e + 6);
        var lines = KeptLines();
        Check(raid.Untouched && lines.Count == 1 && lines[0] == KeptLine(2, 1, Phrase(20, 20, -1)),
            "free video memory is unknown when the card reports no video memory");

        // The ordinary case.
        Begin(); SetMode(Tight); Plenty();
        UnityEngine.SystemInfo.graphicsMemorySize = 8192;
        UnityEngine.Texture.currentTextureMemory = 2UL * GB;
        raid = Raid("x"); e = EndRaid(raid, 5);
        RunTo(e + 6);
        lines = KeptLines();
        Check(raid.Untouched && lines.Count == 1 && lines[0] == KeptLine(2, 1, Phrase(20, 20, 6)), "free video memory is the video memory minus the textures");
        Hygiene("video memory");
    }

    /// <summary>Three kept raids and a measured need: each release raises the free values by a set amount, and the releases stop exactly when free minus need reaches the floor.</summary>
    private static void Cascade(bool oneByteShort)
    {
        Begin(); SetMode(Tight);
        var level = new Mem(10, 20, 20);
        level.Set();
        var r1 = PlayRaid("r1", level, level, level, level, out float look);
        RunTo(look);
        var r2 = PlayRaid("r2", level, level, level, level, out look);
        RunTo(look);
        var r3 = PlayRaid("r3", level, level, level, new Mem(5, 20, 20), out look);
        RunTo(look - 0.25f);
        Check(r1.Untouched && r2.Untouched && r3.Untouched && StubAssets.ReleaseCalls == 0, "nothing is released before the look");
        RunTo(look);
        string at = oneByteShort ? " (one byte short)" : "";
        var sums = SummaryMatches();
        Check(r1.Released && r1.ReleasedAt == look && r2.Untouched && r3.Untouched && sums.Count == 1
            && sums[0].Groups[6].Value == TextRam + "; " + Phrase(5, 20, 20, 5, 0, 0),
            "the oldest raid is released first, with the measured need" + at);
        SetMemory(6, 20, 20);
        RunTo(look + 10);
        Check(r2.Released && r2.ReleasedAt == look + 10 && r3.Untouched, "each release is followed by a look 10 s later and the next oldest raid goes while free minus need is under the floor" + at);
        SetMemory(7, 20, 20);
        if (oneByteShort) SystemMemory.FreeRam = 7 * GB - 1;
        RunTo(look + 20);
        if (oneByteShort)
        {
            Check(r3.Released && r3.ReleasedAt == look + 20, "free minus need one byte under the floor still releases the last raid");
        }
        else
        {
            RunTo(look + 80);
            Check(r3.Untouched && !LedgerEmpty && Summaries().Count == 2, "the releases stop exactly when free minus need equals the floor");
        }

        Hygiene("cascade");
    }

    /// <summary>An empty raid's summary does not delay the next look; a real release does, by 10 s.</summary>
    private static void EmptyRaidDoesNotDelayTheLook()
    {
        Begin(); SetMode(Tight); Steady.Set();
        var r1 = PlayRaid("r1", Steady, Steady, Steady, Steady, out float look1);
        RunTo(look1);
        Check(r1.Untouched, "a steady memory keeps the first raid: the assumed need decides");
        var type = typeof(ArenaRaidBundleHoldPatches).GetNestedType("ArenaRaidBundleHoldWornItemPatch", Any)!;
        ModulePatch.Applied[type].UnpatchAll(ModulePatch.Applied[type].Id);
        try
        {
            var empty = Raid("e", 3); // loads, no token: nothing is held
            float e = EndRaid(empty, 8);
            LowRam();
            int looks = Looks;
            RunTo(e + 4.75f);
            Check(Looks == looks, "the look after an empty raid is not before 5 s after the main menu is back");
            RunTo(e + 5);
            Check(Looks == looks + 1 && LookTimes[^1] == e + 5, "an empty raid's summary does not delay the next look");
            Check(NothingHeld().Count == 1, "an Arena raid for which nothing was held is reported as that");
        }
        finally { ((ModulePatch)Activator.CreateInstance(type)!).Enable(); }

        Check(r1.Released && Summaries().Count == 1, "the look after the empty raid releases the raid that is kept");
        float released = SummaryTimes[^1];
        int count = Looks;
        RunTo(released + 9.75f);
        Check(Looks == count, "a real release delays the next look by 10 s");
        RunTo(released + 10);
        Check(Looks == count + 1 && LookTimes[^1] == released + 10, "the look after a real release comes 10 s after it");
        Hygiene("empty raid");
    }

    /// <summary>A reading that could not be read is not measured: the assumed need decides for that value.</summary>
    private static void UnreadableReadingsAreNotMeasured()
    {
        Begin(); SetMode(Tight);
        var unknownRam = new Mem(-1, 20, 20);
        unknownRam.Set();
        PlayRaid("r1", unknownRam, unknownRam, unknownRam, unknownRam, out float look);
        RunTo(look);
        var low = new Mem(3, 20, 20);
        var r2 = PlayRaid("r2", low, low, low, low, out look);
        RunTo(look);
        var sums = SummaryMatches();
        Check(sums.Count == 1 && sums[0].Groups[6].Value == TextRam + "; " + Phrase(3, 20, 20, -1, 0, 0),
            "a value that could not be read at the look before the raid is not measured: the assumed need decides");
        Hygiene("unreadable readings");
    }

    /// <summary>Free commit is a limit only against a page file with a fixed upper size (RaidBundlePageFile, the real file).</summary>
    private static void PageFileRule()
    {
        long mb = 1024L * 1024L, gb = 1024 * mb;
        long Commit(long free, long current, params string[] lines) => RaidBundlePageFile.FreeCommit(free, current, lines);
        string pf = "C:\\pagefile.sys";
        Check(Commit(5 * gb, 2 * gb, "?:\\pagefile.sys") == -1 && Commit(5 * gb, 2 * gb, "?:\\pagefile.sys 4096 8192") == -1 && Commit(5 * gb, 2 * gb, "C:\\pagefile.sys") == -1,
            "a page file whose size Windows manages is no limit");
        Check(Commit(5 * gb, 2 * gb, pf + " 0 0") == -1 && Commit(5 * gb, 2 * gb, pf + " abc def") == -1 && Commit(5 * gb, 2 * gb, pf + " 1024 0") == -1,
            "sizes of zero or no numbers count as a page file Windows manages");
        Check(Commit(5 * gb, 16384 * mb, pf + " 16384 16384") == 5 * gb, "a fixed page file at its maximum adds nothing to the free commit");
        Check(Commit(5 * gb, 8 * gb, pf + " 8192 32768") == 29 * gb, "a fixed page file adds what it may still grow by");
        Check(Commit(5 * gb, 10 * gb, pf + " 1024 2048") == 5 * gb, "a current page file size above the maximum adds nothing");
        Check(Commit(gb, gb, pf + " 1024 2048", "D:\\pagefile.sys 1024 4096") == gb + 5120 * mb, "two fixed page files add up their maxima");
        Check(Commit(gb, gb, pf + " 1024 2048", "D:\\pagefile.sys", "E:\\pagefile.sys 1024 4096") == -1, "one managed page file among fixed ones means no limit");
        Check(Commit(gb, gb, "", pf + " 1024 2048", "  ") == gb + 1024 * mb, "blank page-file lines are skipped");
        Check(Commit(gb, 0, "", "   ") == gb && RaidBundlePageFile.FreeCommit(gb, 0, new string[0]) == gb, "without a page file the free commit stands as it is");
        Check(RaidBundlePageFile.FreeCommit(7 * gb, 2 * gb, null) == 7 * gb, "page-file lines that could not be read leave the free commit as it stands");
        Check(Commit(-1, gb, pf + " 1024 2048") == -1 && RaidBundlePageFile.FreeCommit(-1, gb, null) == -1, "a free commit that could not be read stays unknown");
        Check(Commit(5 * gb, 0, "C:\\pagefile.sys\t1024\t2048") == 5 * gb + 2048 * mb, "tabs between the fields of a page-file line are read");
        Check(Commit(5 * gb, -4 * gb, "  C:\\My Files\\pagefile.sys " + "	" + " 1024   2048 ") == 5 * gb + 2048 * mb,
            "tabs, extra spaces and a path with a space are read, and a negative current size counts as none");
    }

    // ---- The report --------------------------------------------------------------------------------------------

    private static List<string> Describe(bool names, params string[] released) => DescribeKept(names, null, released);

    private static List<string> DescribeKept(bool names, Action<Action<BundleToken>>? visitKept, params string[] released)
    {
        var set = new HashSet<BundleNode>(released.Select(key => StubAssets.Graph.Nodes[key]));
        try { return ArenaRaidBundleHoldReport.Describe(set, names, visitKept!).ToList(); }
        catch (Exception) { return null!; }
    }

    private static string Fingerprint()
    {
        var factory = Singleton<ObjectsFactory>.Instance;
        return string.Join("|", StubAssets.Graph.Nodes.Select(p => $"{p.Key}:{p.Value.RefCount}:{p.Value.Data.LoadState.Value}"))
            + $"|{StubAssets.ReleaseCalls}|{StubAssets.Tokens.Count}|{StubAssets.Tokens.Count(t => t._released)}|{StubAssets.UpdateThrows}|{StubAssets.DoubleReleases}"
            + $"|{factory._pools.Sum(p => p.Value.PoolsDictionary.Count)}|{factory._loadedBundles.Sum(p => p.Value.Count)}"
            + $"|{factory._pools.Sum(p => p.Value.PoolsDictionary.Values.Count(d => d?.BundleToken != null))}";
    }

    private static void ReportArithmetic()
    {
        Begin();
        var graph = StubAssets.Graph;
        graph.DependencyKeys["parent-a"] = new[] { "dep-x", "dep-y" };
        graph.DependencyKeys["parent-b"] = new[] { "dep-x" };
        graph.DependencyKeys["parent-c"] = new[] { "dep-x", "dep-y" }; // never loaded: holds nothing
        graph.GetNode("parent-c");
        var tokenA = StubAssets.Retain(new[] { "parent-a" });
        var tokenB = StubAssets.Retain(new[] { "parent-b" });
        var tokenL = StubAssets.Retain(new[] { "lone" });
        var tokenM = StubAssets.Retain(new[] { "menu-model" });
        StubAssets.Retain(new[] { "dep-y" });  // unlisted holders: nobody keeps these tokens
        StubAssets.Retain(new[] { "lone" });
        var gone = StubAssets.Retain(new[] { "cold-r" });
        gone.Release(); // retain and release queued in one update: the bundle is never loaded
        StubAssets.Settle();
        Check(StubAssets.Count("parent-a") == 1 && StubAssets.Count("dep-x") == 4 && StubAssets.Count("dep-y") == 3 && StubAssets.Count("lone") == 2
            && StubAssets.Count("parent-c") == 0 && !StubAssets.Loaded("parent-c") && !StubAssets.Loaded("cold-r"),
            "the stand-in graph takes one hold on each dependency per loaded parent, as ProcessPendingLoads does");

        var factory = Singleton<ObjectsFactory>.Instance;
        var raidPools = new ObjectsFactory.Pools();
        var menuPools = new ObjectsFactory.Pools();
        factory._pools[PoolsCategory.Raid] = raidPools;
        factory._pools[PoolsCategory.Menu] = menuPools;
        raidPools.PoolsDictionary[new ResourceKey("pool-a")] = new ObjectsFactory.Pools.AssetPoolData { BundleToken = tokenA, Source = new object() };
        raidPools.PoolsDictionary[new ResourceKey("pool-b")] = new ObjectsFactory.Pools.AssetPoolData { BundleToken = tokenB };
        raidPools.PoolsDictionary[new ResourceKey("pool-gone")] = new ObjectsFactory.Pools.AssetPoolData { BundleToken = gone };
        raidPools.PoolsDictionary[new ResourceKey("pool-empty")] = new ObjectsFactory.Pools.AssetPoolData();
        raidPools.PoolsDictionary[new ResourceKey("pool-null")] = null;
        menuPools.PoolsDictionary[new ResourceKey("pool-m")] = new ObjectsFactory.Pools.AssetPoolData { BundleToken = tokenM, Source = new object() };
        factory._loadedBundles[new ResourceKey("list-a")] = new List<BundleToken> { tokenL, null, gone };
        factory._loadedBundles[new ResourceKey("list-empty")] = new List<BundleToken>();

        string before = Fingerprint();
        var lines = Describe(false, "lone", "dep-x", "parent-b", "cold-r");
        Check(lines != null && lines.Count == 2, "the report is two lines without names");
        lines ??= new List<string> { "", "" };
        Check(lines[0] == "3 of 4 released bundles are still held, 3 are loaded",
            "the report counts the released bundles that are still held and those that are loaded");
        Check(lines.Count > 1 && lines[1].StartsWith("6 bundles loaded in all; "), "the report counts only bundles that are not unloaded as loaded");
        Check(lines.Count > 1 && lines[1].Contains("; 3 pool tokens ("), "the report counts the pool tokens that are not released, in every category");
        Check(lines.Count > 1 && lines[1].Contains("(1 without a pool, 2 bundle holds in those), "),
            "the report counts pool entries without a pool and the bundle holds of their tokens");
        Check(lines.Count > 1 && lines[1].Contains(", 1 list tokens, 0 holds kept for other raids; "), "the report counts the list tokens that are not released");
        Check(lines.Count > 1 && lines[1].EndsWith("2 bundles with holds of unlisted holders (2 holds), 1 of them among the released ones; 0 bundles with fewer holds than listed"),
            "the report leaves the holds of loaded parents, pool tokens and list tokens out of the unlisted holders");

        var named = Describe(true, "lone", "dep-x", "parent-b", "cold-r");
        Check(named != null && named.Count == 3 && named[2].StartsWith("unlisted holders: ") && named[2].Contains("dep-y x1") && named[2].Contains("lone x1"),
            "the holders are named when asked");
        Check(Describe(false, "lone").Count == 2, "the holders are named only when asked");
        Check(Fingerprint() == before, "the report retains, releases and changes nothing");

        var factoryBefore = Singleton<ObjectsFactory>.Instance;
        Singleton<ObjectsFactory>.Instance = null;
        var withoutFactory = Describe(true, "lone", "dep-x", "parent-b", "cold-r");
        Singleton<ObjectsFactory>.Instance = factoryBefore;
        Check(withoutFactory != null && withoutFactory.Count == 1 && withoutFactory[0] == lines[0], "without an object factory the report is its first line");
        var assetsBefore = Singleton<EasyAssets>.Instance;
        Singleton<EasyAssets>.Instance = null;
        var withoutAssets = Describe(true, "lone", "dep-x", "parent-b", "cold-r");
        Singleton<EasyAssets>.Instance = assetsBefore;
        Check(withoutAssets != null && withoutAssets.Count == 1 && withoutAssets[0] == lines[0], "without the asset graph the report is its first line");
        Hygiene("report arithmetic");
    }

    private const string NoUnlisted = "0 pool tokens (0 without a pool, 0 bundle holds in those), 0 list tokens, 0 holds kept for other raids; " +
        "0 bundles with holds of unlisted holders (0 holds), 0 of them among the released ones; 0 bundles with fewer holds than listed";

    private static void ReportUnloadingParent()
    {
        Begin();
        StubAssets.Graph.DependencyKeys["parent-p"] = new[] { "dep-q" };
        StubAssets.DeferUnloads = true;
        var token = StubAssets.Retain(new[] { "parent-p" });
        StubAssets.Settle();
        token.Release();
        StubAssets.Settle();
        var parent = StubAssets.Graph.Nodes["parent-p"];
        Check(StubAssets.Count("parent-p") == 0 && StubAssets.Count("dep-q") == 1 && parent.Data.LoadState.Value == Diz.DependencyManager.ELoadState.Unloading,
            "an unloading parent keeps its hold on its dependencies until it has unloaded, as ProcessPendingUnloads has it");
        var during = Describe(false, "parent-p", "dep-q");
        Check(during != null && during.Count == 2 && during[0] == "1 of 2 released bundles are still held, 2 are loaded"
            && during[1] == "2 bundles loaded in all; " + NoUnlisted,
            "an unloading parent still counts as a holder of its dependencies");

        StubAssets.CompleteUnloadsOnly();
        Check(parent.Data.LoadState.Value == Diz.DependencyManager.ELoadState.Unloaded && StubAssets.Graph._pendingUnloads.Contains(parent)
            && StubAssets.Count("dep-q") == 1,
            "an unloaded parent stays on the graph's unload list and holds its dependency until the graph's next update");
        var listed = Describe(false, "parent-p", "dep-q");
        Check(listed != null && listed.Count == 2 && listed[0] == "1 of 2 released bundles are still held, 1 are loaded"
            && listed[1] == "1 bundles loaded in all; " + NoUnlisted,
            "an unloaded parent on the unload list still explains the hold on its dependencies");

        StubAssets.Settle();
        Check(StubAssets.Count("dep-q") == 0 && !StubAssets.Loaded("dep-q") && StubAssets.Graph._pendingUnloads.Count == 0,
            "with the parent off the unload list its dependency is given back and unloaded");
        var after = Describe(false, "parent-p", "dep-q");
        Check(after != null && after.Count == 2 && after[0] == "0 of 2 released bundles are still held, 0 are loaded"
            && after[1] == "0 bundles loaded in all; " + NoUnlisted,
            "an unloaded parent holds nothing");
        Hygiene("report unloading parent");
    }

    private static void ReportDuplicateTokens()
    {
        Begin();
        var dupToken = StubAssets.Retain(new[] { "dup" });
        var twoToken = StubAssets.Retain(new[] { "e1", "e2" });
        StubAssets.Settle();
        var factory = Singleton<ObjectsFactory>.Instance;
        var raidPools = new ObjectsFactory.Pools();
        var menuPools = new ObjectsFactory.Pools();
        factory._pools[PoolsCategory.Raid] = raidPools;
        factory._pools[PoolsCategory.Menu] = menuPools;
        // One token, several keys, two pool categories and the plain list: still one hold.
        raidPools.PoolsDictionary[new ResourceKey("dup-k1")] = new ObjectsFactory.Pools.AssetPoolData { BundleToken = dupToken, Source = new object() };
        raidPools.PoolsDictionary[new ResourceKey("dup-k2")] = new ObjectsFactory.Pools.AssetPoolData { BundleToken = dupToken, Source = new object() };
        menuPools.PoolsDictionary[new ResourceKey("dup-k3")] = new ObjectsFactory.Pools.AssetPoolData { BundleToken = dupToken, Source = new object() };
        raidPools.PoolsDictionary[new ResourceKey("two-k1")] = new ObjectsFactory.Pools.AssetPoolData { BundleToken = twoToken };
        raidPools.PoolsDictionary[new ResourceKey("two-k2")] = new ObjectsFactory.Pools.AssetPoolData { BundleToken = twoToken };
        factory._loadedBundles[new ResourceKey("list-dup")] = new List<BundleToken> { dupToken, twoToken, dupToken };
        var lines = Describe(false, "dup", "e1", "e2");
        Check(lines != null && lines.Count == 2 && lines[0] == "3 of 3 released bundles are still held, 3 are loaded",
            "the report counts the bundles of tokens that are listed several times");
        Check(lines != null && lines.Count == 2 && lines[1] == "3 bundles loaded in all; 2 pool tokens (1 without a pool, 2 bundle holds in those), 0 list tokens, 0 holds kept for other raids; " +
            "0 bundles with holds of unlisted holders (0 holds), 0 of them among the released ones; 0 bundles with fewer holds than listed",
            "a token listed under several keys, in several pools and in the list is one hold");
        Hygiene("report duplicate tokens");
    }

    private static void ReportFewerHoldsThanListed()
    {
        Begin();
        StubAssets.Retain(new[] { "u" });
        StubAssets.Retain(new[] { "u" }); // two holds nobody lists
        StubAssets.Settle();
        var graph = StubAssets.Graph;
        // A pool lists a token that the graph never counted: one hold fewer than listed.
        var uncounted = new BundleToken(graph, new List<BundleNode> { graph.GetNode("f") });
        var factory = Singleton<ObjectsFactory>.Instance;
        var pools = new ObjectsFactory.Pools();
        factory._pools[PoolsCategory.Raid] = pools;
        pools.PoolsDictionary[new ResourceKey("f")] = new ObjectsFactory.Pools.AssetPoolData { BundleToken = uncounted, Source = new object() };
        var lines = Describe(false, "u", "f");
        Check(lines != null && lines.Count == 2 && lines[0] == "1 of 2 released bundles are still held, 1 are loaded", "the report counts held and loaded bundles with an uncounted token around");
        Check(lines != null && lines.Count == 2 && lines[1] == "1 bundles loaded in all; 1 pool tokens (0 without a pool, 0 bundle holds in those), 0 list tokens, 0 holds kept for other raids; " +
            "1 bundles with holds of unlisted holders (2 holds), 1 of them among the released ones; 1 bundles with fewer holds than listed",
            "bundles with fewer holds than listed are counted on their own and are not taken off the unlisted holds");
        Hygiene("report fewer holds");
    }

    private static void ReportNames()
    {
        Begin();
        var keys = Enumerable.Range(0, 45).Select(i => "u" + i).ToArray();
        for (int i = 0; i < keys.Length; i++)
            for (int n = 0; n < 1 + i % 7; n++) StubAssets.Retain(new[] { keys[i] });
        StubAssets.Settle();
        int holds = Enumerable.Range(0, 45).Sum(i => 1 + i % 7);
        var plain = Describe(false, keys);
        Check(plain != null && plain.Count == 2, "the holders are named only when asked");
        var named = Describe(true, keys);
        Check(named != null && named.Count == 3 && named[1].EndsWith($"45 bundles with holds of unlisted holders ({holds} holds), 45 of them among the released ones; 0 bundles with fewer holds than listed"),
            "the report counts all unlisted holders however many are named");
        var entries = named != null && named.Count == 3 ? named[2].Substring("unlisted holders: ".Length).Split(", ") : new string[0];
        Check(entries.Length == 40, "at most 40 holders are named");
        var extras = entries.Select(e => int.Parse(e.Substring(e.LastIndexOf(" x") + 2))).ToList();
        Check(extras.Count > 0 && extras[0] == 7 && extras.SequenceEqual(extras.OrderByDescending(x => x)), "the holders held most come first");
        Hygiene("report names");
    }

    private static void ReportKeptHolds()
    {
        Begin();
        var kept = StubAssets.Retain(new[] { "shared", "k-only" });          // another raid's hold, kept by the ledger
        var released = StubAssets.Retain(new[] { "shared", "r-only" });      // the released raid's hold
        var poolTokenAlsoKept = StubAssets.Retain(new[] { "p-only" });       // listed by a pool and by the visitor: one hold
        StubAssets.Retain(new[] { "extra" });                                // nobody lists this one
        StubAssets.Settle();
        released.Release();
        StubAssets.Settle();
        var factory = Singleton<ObjectsFactory>.Instance;
        var pools = new ObjectsFactory.Pools();
        factory._pools[PoolsCategory.Raid] = pools;
        pools.PoolsDictionary[new ResourceKey("p-only")] = new ObjectsFactory.Pools.AssetPoolData { BundleToken = poolTokenAlsoKept, Source = new object() };
        Action<Action<BundleToken>> visit = v => { v(kept); v(null!); v(released); v(kept); v(poolTokenAlsoKept); };
        string before = Fingerprint();

        var lines = DescribeKept(false, visit, "shared", "r-only");
        Check(lines != null && lines.Count == 2 && lines[0] == "1 of 2 released bundles are still held, 1 are loaded",
            "the report counts the released bundles that are still held and those that are loaded");
        Check(lines != null && lines.Count == 2 && lines[1] == "4 bundles loaded in all; 1 pool tokens (0 without a pool, 0 bundle holds in those), 0 list tokens, 1 holds kept for other raids; " +
            "1 bundles with holds of unlisted holders (1 holds), 0 of them among the released ones; 0 bundles with fewer holds than listed",
            "the holds kept for other raids explain their bundles: released ones, null ones and doubles are not counted");
        var without = Describe(false, "shared", "r-only");
        Check(without != null && without.Count == 2 && without[1] == "4 bundles loaded in all; 1 pool tokens (0 without a pool, 0 bundle holds in those), 0 list tokens, 0 holds kept for other raids; " +
            "3 bundles with holds of unlisted holders (3 holds), 1 of them among the released ones; 0 bundles with fewer holds than listed",
            "without the holds kept for other raids, their bundles read as unlisted");
        Check(Fingerprint() == before, "the report retains, releases and changes nothing");
        Hygiene("report kept holds");
    }

    /// <summary>The compiled production ledger asked directly, as the caller never does: a paused call starts nothing and moves nothing.</summary>
    private static void LedgerPausedDirectly()
    {
        Begin();
        var world = NewWorld(); Arm();
        var body = NewBody(world);
        for (int i = 0; i < 40; i++) Wear(body.View, "item-" + i);
        FinishAll();
        world.Destroyed = true;
        var tick = Ledger.GetType().GetMethod("Tick", Any)!;
        void Call(float now, bool request, bool paused) => tick.Invoke(Ledger, new object?[] { now, request, paused, null });
        Call(1f, false, false); Call(2f, false, false); Call(3f, false, false); // noticed gone, settled
        Call(4f, true, true);
        Check(StubAssets.ReleaseCalls == 0, "a ledger call that is paused begins no release, whatever the request says");
        Call(5f, true, false);
        Check(StubAssets.ReleaseCalls == 32, "a ledger call that is not paused begins the release at once with the call's budget");
        for (int i = 0; i < 5; i++) Call(6f + i, false, true);
        Check(StubAssets.ReleaseCalls == 32, "a ledger call that is paused does not go on with a release that has begun");
        Call(12f, false, false);
        Check(StubAssets.ReleaseCalls == 40 && LedgerEmpty, "a release that was paused goes on without a new request");
        Hygiene("ledger paused directly");
    }

    private static void Main()
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        Scenario("wiring", Wiring);
        Scenario("enable", EnableChecks);
        Scenario("armed loading", () => ArmedLoading(developer: false));
        Scenario("armed loading, developer mode", () => ArmedLoading(developer: true));
        Scenario("developer line", DeveloperLine);
        Scenario("active phase", ActivePhase);
        Scenario("outside the scope", OutsideTheScope);
        Scenario("whose body", WhoseBody);
        Scenario("world kinds", WorldKinds);
        Scenario("ordinary raid", OrdinaryRaid);
        Scenario("another thread", AnotherThread);
        Scenario("setting", Setting);
        Scenario("pool tokens", PoolTokens);
        Scenario("pool tokens next to another mod's fix", PoolTokensNextToAnotherFix);
        Scenario("reference counts", ReferenceCounts);
        Scenario("unfinished", Unfinished);
        Scenario("throwing release (defensive)", ThrowingRelease);
        Scenario("released elsewhere", ReleasedElsewhere);
        Scenario("budget", Budget);
        Scenario("late and duplicate", LateAndDuplicate);
        Scenario("two raids", TwoRaids);
        Scenario("failures", Failures);
        Scenario("nesting", Nesting);
        Scenario("silent token hook", () => SilentTokenHook(tight: false));
        Scenario("silent token hook without a request", () => SilentTokenHook(tight: true));
        Scenario("latched world", LatchedWorld);
        Scenario("tick guard", TickGuard);
        Scenario("budget across raids", BudgetAcrossRaids);
        Scenario("cost budget", CostBudget);
        Scenario("released callback", ThrowingReleasedCallback);
        Scenario("graph self-release", GraphSelfRelease);
        Scenario("failed bundle", FailedBundle);
        Scenario("two raids before the follow-up", TwoRaidsBeforeTheFollowUp);
        Scenario("expired token while the budget is spent", ExpiredTokenWhileTheBudgetIsSpent);
        Scenario("loads after the world is gone", LoadsAfterTheWorldIsGone);
        Scenario("throwing finished check", ThrowingFinishedCheck);
        Scenario("retain and release in one update", RetainAndReleaseInOneUpdate);
        Scenario("memory is plentiful", MemoryIsPlentiful);
        Scenario("free memory is low, then back above", () => TightMemory(video: false, staysTight: false));
        Scenario("free memory stays low", () => TightMemory(video: false, staysTight: true));
        Scenario("video memory is full, then back below", () => TightMemory(video: true, staysTight: false));
        Scenario("video memory stays full", () => TightMemory(video: true, staysTight: true));
        Scenario("raid worlds block the look", RaidWorldsBlockTheLook);
        Scenario("after every match", EveryMatchMode);
        Scenario("raid right after a release, measured", () => RaidRightAfterARelease(measured: true));
        Scenario("short raid right after a release", () => RaidRightAfterARelease(measured: false));
        Scenario("no look before the first Arena raid", NoLookBeforeTheFirstArenaRaid);
        Scenario("off, back to WhenMemoryIsTight", () => OffMode(Tight));
        Scenario("off, back to AfterEveryMatch", () => OffMode(EveryMatch));
        Scenario("switch to every match", SwitchToEveryMatch);
        Scenario("unknown memory", UnknownMemory);
        Scenario("limits", Limits);
        Scenario("page file rule", PageFileRule);
        Scenario("measured need releases", MeasuredNeedReleases);
        Scenario("measured need of nothing keeps", () => MeasuredNeedKeeps(rose: false));
        Scenario("measured need of a risen memory keeps", () => MeasuredNeedKeeps(rose: true));
        Scenario("larger of the last two needs", LargerOfTheLastTwoNeeds);
        Scenario("aborted start measures nothing", AbortedStartMeasuresNothing);
        Scenario("looks between raids", LooksBetweenRaids);
        Scenario("sampling cadence", SamplingCadence);
        Scenario("mode switched during a raid", ModeSwitchedDuringARaid);
        Scenario("video memory", VideoMemory);
        Scenario("cascade stops at the floor", () => Cascade(oneByteShort: false));
        Scenario("cascade one byte short", () => Cascade(oneByteShort: true));
        Scenario("empty raid does not delay the look", EmptyRaidDoesNotDelayTheLook);
        Scenario("unreadable readings are not measured", UnreadableReadingsAreNotMeasured);
        Scenario("release in progress when the next world appears", ReleaseInProgressWhenTheNextWorldAppears);
        Scenario("ordinary raid in every mode", OrdinaryRaidInEveryMode);
        Scenario("no look while the next raid loads", NoLookWhileTheNextRaidLoads);
        Scenario("release pauses with the flag", ReleasePausesWithTheFlag);
        Scenario("untaken request is dropped", UntakenRequestIsDropped);
        Scenario("ledger paused directly", LedgerPausedDirectly);
        Scenario("menu gate", MenuGate);
        Scenario("ordinary raid between Arena raids", OrdinaryRaidBetweenArenaRaids);
        Scenario("outside an Arena raid", OutsideAnArenaRaid);
        Scenario("follow-up outside developer mode", () => DeveloperFollowUp(developer: false));
        Scenario("follow-up in developer mode", () => DeveloperFollowUp(developer: true));
        Scenario("report arithmetic", ReportArithmetic);
        Scenario("report unloading parent", ReportUnloadingParent);
        Scenario("report duplicate tokens", ReportDuplicateTokens);
        Scenario("report fewer holds than listed", ReportFewerHoldsThanListed);
        Scenario("report names", ReportNames);
        Scenario("report kept holds", ReportKeptHolds);

        if (failures.Count > 0)
        {
            foreach (var failure in failures) Console.WriteLine("FAIL: " + failure);
            Console.WriteLine($"ARENA_RAID_BUNDLE_RELEASE_FAILED checks={checks} failed={failures.Count}");
            Environment.Exit(1);
        }
        Console.WriteLine($"ARENA_RAID_BUNDLE_RELEASE_BASELINE_PASSED checks={checks}");
    }
}
