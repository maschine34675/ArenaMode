// Stand-ins for the game types ArenaBotRendererReleasePatch touches. BotCreatorClient follows the decompile
// (../_decompiled/BotCreatorClient.cs:74, :136-146, :176-207): CreateBot stores the renderers and switches them
// off, method_3 switches them on, SwitchBotVisual does nothing for a player without an entry.
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace UnityEngine
{
    public class Renderer { public bool enabled = true; }
}

namespace EFT
{
    public class Player { public List<UnityEngine.Renderer> Renderers = new(); }

    public class BotOwner
    {
        public Player GetPlayer;
        /// <summary>What PreActivate does in the game; throws when the scenario says the activation fails.</summary>
        public bool FailActivation;
    }
}

public class BotCreatorClient
{
    public Dictionary<EFT.Player, List<UnityEngine.Renderer>> _botRenders = new();

    public EFT.BotOwner CreateBot(EFT.Player player)
    {
        var owner = new EFT.BotOwner { GetPlayer = player };
        StoreBotRenderers(owner.GetPlayer);
        SwitchBotVisual(owner, false);
        return owner;
    }

    public void method_3(EFT.BotOwner bot)
    {
        if (bot.FailActivation) throw new InvalidOperationException("activation");
        SwitchBotVisual(bot, true);
    }

    public void StoreBotRenderers(EFT.Player player)
        => _botRenders.Add(player, player.Renderers.Where(x => x.enabled).ToList());

    [MethodImpl(MethodImplOptions.NoInlining)]
    public void SwitchBotVisual(EFT.BotOwner owner, bool @switch)
    {
        if (!_botRenders.TryGetValue(owner.GetPlayer, out var value) || value == null) return;
        foreach (var item in value) item.enabled = @switch;
    }
}

namespace ArenaMode
{
    public static class Plugin { public static Log ModLogger = new(); }

    public sealed class Log
    {
        public readonly List<string> Warned = new();
        public readonly List<string> Infos = new();
        public void LogWarning(object text) => Warned.Add(text.ToString());
        public void LogInfo(object text) => Infos.Add(text.ToString());
    }
}

namespace ArenaMode.Session
{
    public static class ArenaSession
    {
        public static bool IsActive;
        public static bool ArmedForNextRaid;
    }
}

namespace SPT.Reflection.Patching
{
    [AttributeUsage(AttributeTargets.Method)] public class PatchPrefixAttribute : Attribute { }
    [AttributeUsage(AttributeTargets.Method)] public class PatchPostfixAttribute : Attribute { }
    [AttributeUsage(AttributeTargets.Method)] public class PatchFinalizerAttribute : Attribute { }

    /// <summary>Applies the patch class's attributed static methods to its target with real Harmony.</summary>
    public abstract class ModulePatch
    {
        public static bool FailEnable;
        public static int Enabled;
        public static MethodBase LastTarget;
        public static Harmony Last;

        protected abstract MethodBase GetTargetMethod();

        public void Enable()
        {
            if (FailEnable) throw new InvalidOperationException("target");
            var target = GetTargetMethod() ?? throw new InvalidOperationException("The target method of " + GetType().Name + " was not found");
            HarmonyMethod Find<TAttribute>() where TAttribute : Attribute
            {
                var method = GetType().GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                    .SingleOrDefault(m => m.GetCustomAttribute<TAttribute>() != null);
                return method == null ? null : new HarmonyMethod(method);
            }
            Last = new Harmony("ArenaMode.BotRendererReleaseChecks." + GetType().Name + "." + Enabled);
            Last.Patch(target, prefix: Find<PatchPrefixAttribute>(), postfix: Find<PatchPostfixAttribute>(), finalizer: Find<PatchFinalizerAttribute>());
            LastTarget = target;
            Enabled++;
        }
    }
}
