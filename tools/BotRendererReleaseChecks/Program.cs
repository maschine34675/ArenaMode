// Offline checks of ArenaBotRendererReleasePatch: the production source is compiled against stand-ins of the game's
// bot creator (Stubs.cs) and applied with real Harmony. Nothing here has run in the game.
//
// Every check records its label and the run goes on; the program prints all labels that failed (the mutants of
// Verify.ps1 name the label they must trip) and exits 1.
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using ArenaMode;
using ArenaMode.Bots;
using ArenaMode.Session;
using EFT;
using HarmonyLib;
using SPT.Reflection.Patching;
using UnityEngine;

internal static class Program
{
    private static int checks;
    private static readonly List<string> failures = new();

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

    private static void Begin(bool active = false, bool armed = false)
    {
        ArenaSession.IsActive = active;
        ArenaSession.ArmedForNextRaid = armed;
        Plugin.ModLogger = new Log();
        ArenaBotRendererReleasePatch.Reset();
    }

    /// <summary>A body with three renderers that are on and one that is off (the game stores only the enabled ones).</summary>
    private static Player NewPlayer()
    {
        var player = new Player();
        for (int i = 0; i < 3; i++) player.Renderers.Add(new Renderer());
        player.Renderers.Add(new Renderer { enabled = false });
        return player;
    }

    private static int On(Player player) => player.Renderers.Count(r => r.enabled);

    private static string Normalized(string key)
    {
        var path = Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == key).Value!;
        return Regex.Replace(StripComments(File.ReadAllText(path)), @"\s+", " ");
    }

    /// <summary>The source without its // and /* */ comments, so that a call that was commented out is not found.</summary>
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
                i += 2;
                while (i + 1 < text.Length && !(text[i] == '*' && text[i + 1] == '/')) i++;
                i += 2;
            }
            else if (c == '"')
            {
                result.Append(c); i++;
                while (i < text.Length && text[i] != '"')
                {
                    if (text[i] == '\\' && i + 1 < text.Length) { result.Append(text[i]); i++; }
                    result.Append(text[i]); i++;
                }
                if (i < text.Length) { result.Append(text[i]); i++; }
            }
            else { result.Append(c); i++; }
        }
        return result.ToString();
    }

    // ---- Checks ------------------------------------------------------------------------------------------------

    private static void WithoutThePatch()
    {
        Begin(active: true);
        var creator = new BotCreatorClient();
        for (int i = 0; i < 5; i++) creator.method_3(creator.CreateBot(NewPlayer()));
        Check(creator._botRenders.Count == 5, "without the patch the game keeps the renderer list of every bot it ever created");
    }

    private static void Enable()
    {
        Begin();
        ModulePatch.FailEnable = true;
        try { ArenaBotRendererReleasePatch.EnablePatch(); }
        catch (Exception) { failures.Add("a patch that cannot be applied never stops the plugin's start"); }
        ModulePatch.FailEnable = false;
        Check(ModulePatch.Enabled == 0 && Plugin.ModLogger.Warned.Count == 1
            && Plugin.ModLogger.Warned[0].StartsWith("Arena bot renderer release unavailable; "), "a patch that cannot be applied is reported once");

        Begin();
        ArenaBotRendererReleasePatch.EnablePatch();
        var target = ModulePatch.LastTarget;
        Check(ModulePatch.Enabled == 1 && target != null && target.Name == "SwitchBotVisual" && target.DeclaringType == typeof(BotCreatorClient)
            && target.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { typeof(BotOwner), typeof(bool) }),
            "the patch targets BotCreatorClient.SwitchBotVisual(BotOwner, bool)");
        Check(Plugin.ModLogger.Warned.Count == 0, "a patch that was applied reports nothing");

        var plugin = Normalized("PluginText");
        Check(Regex.Matches(plugin, Regex.Escape("Bots.ArenaBotRendererReleasePatch.EnablePatch();")).Count == 1,
            "the plugin enables the bot renderer release once");
        var reset = Normalized("ResetText");
        Check(Regex.Matches(reset, Regex.Escape("Bots.ArenaBotRendererReleasePatch.Reset();")).Count == 1,
            "the raid reset clears the release's failure latch");
    }

    private static void ActiveRaid()
    {
        Begin(active: true);
        var creator = new BotCreatorClient();
        var player = NewPlayer();
        var owner = creator.CreateBot(player);
        Check(creator._botRenders.TryGetValue(player, out var stored) && stored.Count == 3, "a bot that is not yet visible keeps its entry");
        Check(On(player) == 0, "a new bot's renderers are off until it is activated");
        creator.SwitchBotVisual(owner, false);
        Check(creator._botRenders.ContainsKey(player), "switching a bot's renderers off releases nothing");
        creator.method_3(owner);
        Check(On(player) == 3 && !player.Renderers[3].enabled,
            "the game's own switch still ran: renderers that were on are on again, one that was off stays off");
        Check(creator._botRenders.Count == 0, "an activated bot's renderer list is released");

        creator.SwitchBotVisual(owner, false);
        creator.SwitchBotVisual(owner, true);
        Check(On(player) == 3 && creator._botRenders.Count == 0, "after the release a later switch does nothing and does not throw");

        // Twenty bots, as a team raid creates them; and one that is still waiting for its activation.
        var waiting = creator.CreateBot(NewPlayer());
        for (int i = 0; i < 20; i++) creator.method_3(creator.CreateBot(NewPlayer()));
        Check(creator._botRenders.Count == 1 && creator._botRenders.ContainsKey(waiting.GetPlayer),
            "only the bot that is not yet activated is still held");
        creator.method_3(waiting);
        Check(creator._botRenders.Count == 0 && On(waiting.GetPlayer) == 3, "and it is released with its own activation");
        Check(Plugin.ModLogger.Warned.Count == 0 && Plugin.ModLogger.Infos.Count == 0, "the release logs nothing");
    }

    private static void ArmedLoading()
    {
        Begin(armed: true);
        var creator = new BotCreatorClient();
        var owner = creator.CreateBot(NewPlayer());
        creator.method_3(owner);
        Check(creator._botRenders.Count == 0 && On(owner.GetPlayer) == 3, "a bot activated while the Arena raid loads is released too");
    }

    private static void OrdinaryRaid()
    {
        Begin();
        var creator = new BotCreatorClient();
        var owner = creator.CreateBot(NewPlayer());
        creator.method_3(owner);
        Check(creator._botRenders.Count == 1 && On(owner.GetPlayer) == 3, "outside an Arena raid the renderer list stays as in the game");
        creator.SwitchBotVisual(owner, false);
        Check(On(owner.GetPlayer) == 0, "outside an Arena raid a later switch still works as in the game");
    }

    private static void FailedActivation()
    {
        Begin(active: true);
        var creator = new BotCreatorClient();
        var owner = creator.CreateBot(NewPlayer());
        owner.FailActivation = true;
        bool thrown = false;
        try { creator.method_3(owner); }
        catch (InvalidOperationException) { thrown = true; }
        Check(thrown && creator._botRenders.Count == 1 && On(owner.GetPlayer) == 0,
            "a bot whose activation failed keeps its entry and its hidden renderers as in the game");
    }

    private static string foreignWhen = "";

    private static void ForeignPostfix(BotCreatorClient __instance, BotOwner owner, bool @switch)
    {
        if (@switch && owner != null && owner.GetPlayer != null) __instance._botRenders?.Remove(owner.GetPlayer);
    }

    private static void NextToAnotherModsFix()
    {
        var target = typeof(BotCreatorClient).GetMethod(nameof(BotCreatorClient.SwitchBotVisual))!;
        var postfix = typeof(Program).GetMethod(nameof(ForeignPostfix), BindingFlags.Static | BindingFlags.NonPublic)!;
        foreach (bool first in new[] { true, false })
        {
            foreignWhen = first ? "before Arena's" : "after Arena's";
            Begin(active: true);
            var foreign = new Harmony("BotRendererReleaseChecks.foreign." + first);
            foreign.Patch(target, postfix: new HarmonyMethod(postfix) { priority = first ? Priority.First : Priority.Last });
            try
            {
                var creator = new BotCreatorClient();
                var owner = creator.CreateBot(NewPlayer());
                try { creator.method_3(owner); }
                catch (Exception) { failures.Add("two mods releasing the same entry never throw (" + foreignWhen + ")"); }
                Check(creator._botRenders.Count == 0 && On(owner.GetPlayer) == 3 && Plugin.ModLogger.Warned.Count == 0,
                    "an entry another mod's fix releases as well is released once and without a warning (" + foreignWhen + ")");
            }
            finally { foreign.UnpatchAll(foreign.Id); }
        }
    }

    /// <summary>A dictionary that fails on its next lookup (an empty one would answer without asking its comparer).</summary>
    private sealed class ThrowingComparer : IEqualityComparer<Player>
    {
        public bool Throw;
        public bool Equals(Player a, Player b) => Throw ? throw new InvalidOperationException("comparer") : ReferenceEquals(a, b);
        public int GetHashCode(Player player) => Throw ? throw new InvalidOperationException("comparer") : 1;
    }

    private static void Failures()
    {
        Begin(active: true);
        var creator = new BotCreatorClient();
        var owner = creator.CreateBot(NewPlayer());
        try
        {
            ArenaBotRendererReleasePatch.Postfix(null, owner, true);
            ArenaBotRendererReleasePatch.Postfix(creator, null, true);
            ArenaBotRendererReleasePatch.Postfix(creator, new BotOwner(), true);
            ArenaBotRendererReleasePatch.Postfix(new BotCreatorClient { _botRenders = null }, owner, true);
        }
        catch (Exception) { failures.Add("a missing creator, owner, player or dictionary never throws"); }
        Check(Plugin.ModLogger.Warned.Count == 0 && creator._botRenders.Count == 1, "a missing creator, owner, player or dictionary is not a failure");

        var comparer = new ThrowingComparer();
        var broken = new BotCreatorClient { _botRenders = new Dictionary<Player, List<Renderer>>(comparer) };
        broken._botRenders.Add(owner.GetPlayer, new List<Renderer>());
        comparer.Throw = true;
        try
        {
            ArenaBotRendererReleasePatch.Postfix(broken, owner, true);
            ArenaBotRendererReleasePatch.Postfix(broken, owner, true);
        }
        catch (Exception) { failures.Add("a failing release never escapes into the game's code"); }
        Check(Plugin.ModLogger.Warned.Count == 1 && Plugin.ModLogger.Warned[0].StartsWith("Arena bot renderer release skipped; "),
            "a failure is reported once per raid");
        ArenaBotRendererReleasePatch.Reset();
        try { ArenaBotRendererReleasePatch.Postfix(broken, owner, true); }
        catch (Exception) { failures.Add("a failing release never escapes into the game's code"); }
        Check(Plugin.ModLogger.Warned.Count == 2, "a failure in the next raid is reported again");
        Check(Plugin.ModLogger.Infos.Count == 0, "the Info log level is never used");
    }

    private static void Main()
    {
        Scenario("without the patch", WithoutThePatch);
        Scenario("enable", Enable);
        Scenario("active raid", ActiveRaid);
        Scenario("armed loading", ArmedLoading);
        Scenario("ordinary raid", OrdinaryRaid);
        Scenario("failed activation", FailedActivation);
        Scenario("next to another mod's fix", NextToAnotherModsFix);
        Scenario("failures", Failures);

        if (failures.Count > 0)
        {
            foreach (var failure in failures) Console.WriteLine("FAIL: " + failure);
            Console.WriteLine($"ARENA_BOT_RENDERER_RELEASE_FAILED checks={checks} failed={failures.Count}");
            Environment.Exit(1);
        }
        Console.WriteLine($"ARENA_BOT_RENDERER_RELEASE_BASELINE_PASSED checks={checks}");
    }
}
