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
        var entries = Ledger.GetType().GetField("_entries", Any)!.GetValue(Ledger)!;
        entries.GetType().GetMethod("Clear")!.Invoke(entries, null);
    }

    private static void Begin()
    {
        StubAssets.Reset();
        Log.Clear();
        ResetHolds();
        Settings.ReleaseRaidBundles = new ConfigEntry<bool>(true);
        ArenaSession.IsActive = false; ArenaSession.ArmedForNextRaid = false; ArenaSession.ArmedMap = null;
        ArenaSession.StartedGame = null; ArenaSession.StartedWorld = null;
        ArenaServerClient.HasPendingArm = false; ArenaServerClient.PendingArmToken = null;
        Singleton<GameWorld>.Instance = null; Singleton<AbstractGame>.Instance = null;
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
        for (int i = 0; i < ticks; i++)
        {
            clock += step;
            UnityEngine.Time.realtimeSinceStartup = clock;
            ArenaRaidBundleHolds.Tick();
            StubAssets.Frame(); // the graph's own update of the same frame applies whatever was queued
        }
    }

    private static void End(GameWorld world, int ticks = 10)
    {
        world.Destroyed = true;
        Pump(ticks);
    }

    private sealed record Sum(int Released, int Captured, int Worn, int Pool, int Already, int Abandoned, int Failed, int Bundles, int Loads, int Tokens);

    private static readonly Regex SummaryLine = new(
        @"^Arena raid bundle release: (\d+) of (\d+) holds released in [\d.,]+ s \((\d+) worn items, (\d+) replaced pool tokens; " +
        @"(\d+) already released, (\d+) still loading and left, (\d+) failed; (\d+) bundles; loads seen (\d+), tokens seen (\d+)\)$");

    private static List<Sum> Summaries() => Log.Debugs.Select(line => SummaryLine.Match(line)).Where(m => m.Success)
        .Select(m => new Sum(Int(m, 1), Int(m, 2), Int(m, 3), Int(m, 4), Int(m, 5), Int(m, 6), Int(m, 7), Int(m, 8), Int(m, 9), Int(m, 10))).ToList();

    /// <summary>The one summary of a run; a run without exactly one reads as a summary of minus ones, so that the check names itself.</summary>
    private static Sum OnlySummary()
    {
        var all = Summaries();
        return all.Count == 1 ? all[0] : new Sum(-1, -1, -1, -1, -1, -1, -1, -1, -1, -1);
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
        Check(settings.Contains("ReleaseRaidBundles = config.Bind( \"Performance\", \"ReleaseRaidBundles\", false, \"Experimental."),
            "the setting ReleaseRaidBundles is off by default and experimental");
        var menu = Normalized("MenuText");
        Check(menu.Contains("I(\"ReleaseRaidBundles\", \"Release Raid Models After The Match (Experimental)\")"),
            "the setting has its menu entry");
    }

    private static void EnableChecks()
    {
        Begin();
        int enabled = ModulePatch.Enabled;
        ArenaRaidBundleHolds.Enable();
        Check(ModulePatch.Enabled == enabled + 3 && Log.Warned.Count == 0, "Enable applies the three hooks without a warning");
        Check(ModulePatch.Applied.Count == 3, "each hook is a patch of its own");
    }

    private static void ArmedLoading()
    {
        Begin();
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
        Pump(40);
        Check(StubAssets.ReleaseCalls == 0 && !t1._released && !t2._released, "nothing is released while the raid's world lives");

        world.Destroyed = true;
        Pump(1);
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
        Check(summaries.Count == 1 && summaries[0] == new Sum(2, 2, 2, 0, 0, 0, 0, 3, 2, 2),
            "one summary names what the raid's holds came to");
        Check(Log.Warned.Count == 0, "a raid whose hooks fired logs no warning");
        Check((bool)(HoldsField("_world") == null), "the raid world is forgotten with the summary");
        Check(FollowUps().Count == 0, "the follow-up line waits for ten seconds");

        clock += 9f; Pump(1);
        Check(FollowUps().Count == 0, "the follow-up line is not early");
        clock += 2f; Pump(1);
        Check(FollowUps().Count == 1 && FollowUps()[0].EndsWith("10 s later: 1 of 3 released bundles are still held, 1 are loaded"),
            "ten seconds later one line says how many released bundles are still held");
        Check(FollowLines().Count == 2 && FollowLines()[1] == "1 bundles loaded in all; 1 pool tokens (1 without a pool, 1 bundle holds in those), " +
            "0 list tokens; 0 bundles with holds of unlisted holders (0 holds), 0 of them among the released ones; 0 bundles with fewer holds than listed",
            "the follow-up's second line takes the pool apart from what the released bundles are still held by");
        Pump(20, 1f);
        Check(FollowUps().Count == 1, "the follow-up line comes once");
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
        Settings.ReleaseRaidBundles.Value = false;
        Wear(NewBody(world).View, "a");
        var pools = new ObjectsFactory.Pools();
        pools.AddToken(new ResourceKey("k"), StubAssets.Retain(new[] { "k" }));
        pools.AddToken(new ResourceKey("k"), StubAssets.Retain(new[] { "k" }));
        Check(Held(world) == 0 && LedgerEmpty, "with the setting off nothing is captured");

        Begin();
        world = NewWorld(); Arm();
        Settings.ReleaseRaidBundles = null;
        Wear(NewBody(world).View, "a");
        Check(Held(world) == 0 && !Log.Warned.Any(), "an unset setting captures nothing and is no failure");

        Begin();
        world = NewWorld(); Arm();
        var b = NewBody(world);
        var kept = Wear(b.View, "a");
        Settings.ReleaseRaidBundles.Value = false;
        Wear(b.View, "b");
        Check(Held(world) == 1, "after the setting is switched off nothing more is captured");
        Pump(5);
        FinishAll(); End(world);
        Check(kept._released && StubAssets.ReleaseCalls == 1, "the setting switched off mid-raid still releases what was kept");
        Check(Summaries().Count == 1 && Summaries()[0].Released == 1, "and reports it");
        Hygiene("setting");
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
        Check(waiting._released && Held(second) == 2 && StubAssets.Count("second-a") == 1,
            "holds of a world that lives are untouched when another world's are released");
        Check(Summaries().Count == 1 && Summaries()[0].Released == 2 && Summaries()[0].Captured == 2, "the first raid's summary is its own");
        FinishAll();
        End(second);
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
        Check(wa._released && !wb._released && Held(b) == 1, "only the gone world's holds are released");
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

    private static void SilentTokenHook()
    {
        Begin();
        var world = NewWorld(); Arm();
        var type = typeof(ArenaRaidBundleHoldPatches).GetNestedType("ArenaRaidBundleHoldWornItemPatch", Any)!;
        ModulePatch.Applied[type].UnpatchAll(ModulePatch.Applied[type].Id);
        try
        {
            var b = NewBody(world);
            for (int i = 0; i < 3; i++) Wear(b.View, "w" + i);
            Check(Held(world) == 0, "with a silent token hook nothing is captured");
            FinishAll(); End(world);
            var summary = OnlySummary();
            Check(summary.Loads == 3 && summary.Tokens == 0 && summary.Captured == 0, "the summary says that loads were seen and no token");
            Check(Log.Warned.Count == 1 && Log.Warned[0] == "Arena raid bundle release: the game's bundle holds were not seen; bundles stay loaded as in the game itself.",
                "loads without tokens give exactly one warning");
            Check(FollowUps().Count == 0, "nothing was released, so there is no follow-up");
            Pump(30, 1f);
            Check(Log.Warned.Count == 1, "the warning comes once");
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
        var a = NewWorld(); Arm();
        var ta = Wear(NewBody(a).View, "a-item");
        var b = NewWorld(); Arm();
        var tb = Wear(NewBody(b).View, "b-item");
        FinishAll();
        a.Destroyed = true; b.Destroyed = true;
        Log.ThrowOnDebug = 1; // the first raid's summary cannot be written
        int escaped = 0;
        for (int i = 0; i < 12; i++)
        {
            clock += 0.05f;
            UnityEngine.Time.realtimeSinceStartup = clock;
            try { ArenaRaidBundleHolds.Tick(); }
            catch (Exception) { escaped++; }
            StubAssets.Frame();
        }
        Check(escaped == 0, "a failing step of the tick never escapes into the game's code");
        Check(Log.Warned.Count == 1 && Log.Warned[0] == "Arena raid bundle release stopped capturing: log failed",
            "a failing step of the tick is reported once");
        Check(ta._released && tb._released && Summaries().Count == 1 && Summaries()[0].Released == 1,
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
        for (int i = 0; i < 40; i++) Wear(bodyA.View, "a-" + i);
        var b = NewWorld(); Arm();
        var bodyB = NewBody(b);
        for (int i = 0; i < 40; i++) Wear(bodyB.View, "b-" + i);
        FinishAll();
        a.Destroyed = true; b.Destroyed = true;
        Pump(2);
        var steps = ReleaseSteps(8);
        Check(steps.Max() == 32, "at most 32 holds are released per tick over all raids");
        Check(steps.Sum() == 80 && StubAssets.Tokens.All(t => t._released) && Summaries().Count == 2, "all holds of both raids are released and reported");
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
        Begin();
        var first = NewWorld(); Arm();
        Wear(NewBody(first).View, "first-only", "shared");
        FinishAll();
        End(first);
        Check(Summaries().Count == 1 && FollowUps().Count == 0, "the first raid's summary is logged and its follow-up waits");
        var second = NewWorld(); Arm();
        Wear(NewBody(second).View, "second-only", "shared");
        FinishAll();
        clock += 4f;
        End(second);
        Check(Summaries().Count == 2, "a second raid released four seconds after the first has its own summary");
        clock += 9f; Pump(1);
        Check(FollowUps().Count == 0, "the follow-up of two raids is not due ten seconds after the first one's summary");
        clock += 1f; Pump(1);
        Check(FollowUps().Count == 1 && FollowUps()[0].EndsWith("10 s later: 0 of 3 released bundles are still held, 0 are loaded"),
            "one follow-up, ten seconds after the second raid's summary, reports the bundles of both raids");
        Pump(20, 1f);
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
        End(second);
        Check(next._released && StubAssets.Count("shared") == 0 && !StubAssets.Loaded("shared"), "the next raid's own release unloads it");
        Hygiene("retain and release in one update");
    }

    // ---- The report --------------------------------------------------------------------------------------------

    private static List<string> Describe(bool names, params string[] released)
    {
        var set = new HashSet<BundleNode>(released.Select(key => StubAssets.Graph.Nodes[key]));
        try { return ArenaRaidBundleHoldReport.Describe(set, names).ToList(); }
        catch (Exception) { return null; }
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
        Check(lines.Count > 1 && lines[1].Contains(", 1 list tokens; "), "the report counts the list tokens that are not released");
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

    private const string NoUnlisted = "0 pool tokens (0 without a pool, 0 bundle holds in those), 0 list tokens; " +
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
        Check(lines != null && lines.Count == 2 && lines[1] == "3 bundles loaded in all; 2 pool tokens (1 without a pool, 2 bundle holds in those), 0 list tokens; " +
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
        Check(lines != null && lines.Count == 2 && lines[1] == "1 bundles loaded in all; 1 pool tokens (0 without a pool, 0 bundle holds in those), 0 list tokens; " +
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

    private static void Main()
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        Scenario("wiring", Wiring);
        Scenario("enable", EnableChecks);
        Scenario("armed loading", ArmedLoading);
        Scenario("developer line", DeveloperLine);
        Scenario("active phase", ActivePhase);
        Scenario("outside the scope", OutsideTheScope);
        Scenario("whose body", WhoseBody);
        Scenario("world kinds", WorldKinds);
        Scenario("ordinary raid", OrdinaryRaid);
        Scenario("another thread", AnotherThread);
        Scenario("setting", Setting);
        Scenario("pool tokens", PoolTokens);
        Scenario("reference counts", ReferenceCounts);
        Scenario("unfinished", Unfinished);
        Scenario("throwing release (defensive)", ThrowingRelease);
        Scenario("released elsewhere", ReleasedElsewhere);
        Scenario("budget", Budget);
        Scenario("late and duplicate", LateAndDuplicate);
        Scenario("two raids", TwoRaids);
        Scenario("failures", Failures);
        Scenario("nesting", Nesting);
        Scenario("silent token hook", SilentTokenHook);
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
        Scenario("report arithmetic", ReportArithmetic);
        Scenario("report unloading parent", ReportUnloadingParent);
        Scenario("report duplicate tokens", ReportDuplicateTokens);
        Scenario("report fewer holds than listed", ReportFewerHoldsThanListed);
        Scenario("report names", ReportNames);

        if (failures.Count > 0)
        {
            foreach (var failure in failures) Console.WriteLine("FAIL: " + failure);
            Console.WriteLine($"ARENA_RAID_BUNDLE_RELEASE_FAILED checks={checks} failed={failures.Count}");
            Environment.Exit(1);
        }
        Console.WriteLine($"ARENA_RAID_BUNDLE_RELEASE_BASELINE_PASSED checks={checks}");
    }
}
