using System.Reflection;
using System.Runtime.CompilerServices;
using BundleToken = Diz.DependencyManager.DependencyGraph<Diz.Resources.IEasyBundle>.Token;

// Stand-ins for the game and plugin types ArenaRaidBundleHolds touches. Only the members it reads exist, with the shapes of
// the decompile (../_decompiled): DependencyGraph with its queues (Retain and Token.Release only queue; Update applies the counts,
// loads, unloads and throws below zero; Diz.DependencyManager/DependencyGraph.cs), PlayerBody.SlotView.CreateItemAsync as an async method that
// fetches item.GetAllBundleTokens() and drops it (EFT/PlayerBody.cs:262-268), ItemExtensions.GetAllBundleTokens
// (EFT.InventoryLogic/ItemExtensions.cs:610) and ObjectsFactory.Pools.AddToken overwriting the token (EFT/ObjectsFactory.cs:194-201).
// UnityEngine.Object compares like Unity's: a destroyed object equals null although its managed shell lives on.
// The stand-in ModulePatch applies the patch classes' methods with real Harmony, so the hooks' binding is exercised for real.

namespace UnityEngine
{
    public class Object
    {
        /// <summary>Unity's "destroyed, the managed shell lives on".</summary>
        public bool Destroyed;

        public static bool operator ==(Object a, Object b)
        {
            bool aNull = ReferenceEquals(a, null), bNull = ReferenceEquals(b, null);
            if (aNull && bNull) return true;
            if (bNull) return a.Destroyed;
            if (aNull) return b.Destroyed;
            return ReferenceEquals(a, b);
        }

        public static bool operator !=(Object a, Object b) => !(a == b);
        public override bool Equals(object other) => ReferenceEquals(this, other);
        public override int GetHashCode() => RuntimeHelpers.GetHashCode(this);
    }

    public class Component : Object
    {
        public Component Parent;

        /// <summary>How often a hook looked up the owner of a body: outside an Arena raid it must not.</summary>
        public static int LookupCalls;

        public T GetComponentInParent<T>(bool includeInactive) where T : class
        {
            LookupCalls++;
            for (Component c = this; !ReferenceEquals(c, null); c = c.Parent)
                if (c is T t) return t;
            return null;
        }
    }

    public class MonoBehaviour : Component { }

    public static class Time { public static float realtimeSinceStartup; }

    /// <summary>The memory numbers the release decision reads; the test sets them.</summary>
    public static class Texture { public static ulong currentTextureMemory; }

    public static class SystemInfo { public static int graphicsMemorySize; }
}

namespace Comfort.Common
{
    public static class Singleton<T> where T : class
    {
        private static T _instance;
        /// <summary>How often the singleton was read: outside an Arena raid the hooks must not look at the world.</summary>
        public static int Reads;
        public static T Instance { get { Reads++; return _instance; } set { _instance = value; } }
        public static bool Instantiated { get { Reads++; return _instance != null; } }
    }
}

/// <summary>The game's MonoBehaviourSingleton (global namespace): the test decides whether the instance exists.</summary>
public abstract class MonoBehaviourSingleton<T> : UnityEngine.MonoBehaviour where T : MonoBehaviourSingleton<T>
{
    public static bool Instantiated => Comfort.Common.Singleton<T>.Instantiated;
}

namespace Diz.DependencyManager
{
    public enum ELoadState { Loaded, Loading, Unloading, Unloaded, Failed }

    public class BindableState<T>
    {
        public T Value;
        public BindableState(T value) { Value = value; }
    }

    public interface ILoadable
    {
        BindableState<ELoadState> LoadState { get; }
        float Progress { get; }
        string Key { get; }
        void Load();
        void Unload();
    }

    public class Node<T> where T : ILoadable
    {
        public Node<T>[] Dependencies = new Node<T>[0];
        public int RefCount;
        public readonly T Data;
        public Node(T data) { Data = data; }
    }

    /// <summary>
    /// DependencyGraph as the decompile has it (Diz.DependencyManager/DependencyGraph.cs): Retain only queues, Token.Release only
    /// queues, and counts, loads and unloads happen in Update(): the tokens are activated and polled (vmethod_0), then
    /// UpdateRefCounts and ProcessRefCountChanges (which throws below zero and leaves the queues as they are), then
    /// ProcessPendingLoads (dependencies first, one hold on each dependency per loaded parent) and ProcessPendingUnloads (the hold
    /// is given back only once the parent has reached Unloaded, and applied by the next Update). When a bundle finishes loading or
    /// unloading is the test's decision (StubAssets.HoldLoad, DeferUnloads).
    /// </summary>
    public class DependencyGraph<T> where T : ILoadable
    {
        public abstract class TokenBase
        {
            public TaskCompletionSource<object> _loadingJob = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
            public bool _released;
            private bool _finished;
            /// <summary>Makes the read of Finished throw, as a defensive test of whoever reads it.</summary>
            public bool ThrowOnFinished;
            public Task LoadingJob => _loadingJob.Task;

            public bool Finished
            {
                get { if (ThrowOnFinished) throw new InvalidOperationException("finished unreadable"); return _finished; }
                set => _finished = value;
            }

            public bool Active => !_finished && !_released;

            public void Release()
            {
                if (_released) { StubAssets.DoubleReleases++; return; }
                _released = true;
                StubAssets.ReleaseCalls++;
                ReleaseInternal();
            }

            public abstract void ReleaseInternal();
            public abstract void vmethod_0();
        }

        public class Token : TokenBase
        {
            public List<Node<T>> Nodes;
            public CancellationToken CancellationToken;
            public DependencyGraph<T> _graph;
            /// <summary>Defensive only (the game's Release just queues): makes the release fail after the token was marked released.</summary>
            public bool FailRelease;
            /// <summary>The node list is gone after the release, so that whatever reads it next (the released callback) throws.</summary>
            public bool BreakNodesAfterRelease;

            public Token(DependencyGraph<T> graph, List<Node<T>> nodes, CancellationToken cancellationToken = default)
            {
                _graph = graph;
                Nodes = new List<Node<T>>(nodes);
                CancellationToken = cancellationToken;
            }

            public override void ReleaseInternal()
            {
                if (FailRelease) throw new InvalidOperationException("release failed");
                _graph.Release(Nodes);
                if (BreakNodesAfterRelease) Nodes = null;
            }

            public override void vmethod_0()
            {
                if (_released || Active == false) return;
                if (CancellationToken.IsCancellationRequested)
                {
                    Release();
                    _loadingJob.SetException(new OperationCanceledException());
                    return;
                }
                bool all = true;
                foreach (var node in Nodes)
                {
                    var state = node.Data.LoadState.Value;
                    if (state != ELoadState.Loaded && state != ELoadState.Failed) all = false;
                }
                if (all)
                {
                    Finished = true;
                    _loadingJob.SetResult(true);
                }
            }
        }

        public readonly Dictionary<string, Node<T>> Nodes = new();
        /// <summary>Which bundles a bundle depends on, by key; read when the node is first created.</summary>
        public readonly Dictionary<string, string[]> DependencyKeys = new();
        public Func<string, T> Factory;

        public List<TokenBase> _activeTokens = new();
        public List<TokenBase> _tokensToAdd = new();
        public List<Node<T>> _inputRetains = new();
        public List<Node<T>> _inputReleases = new();
        public List<Node<T>> _refCountChanges = new();
        public List<Node<T>> _pendingLoads = new();
        public List<Node<T>> _pendingUnloads = new();

        public Node<T> GetNode(string key)
        {
            if (Nodes.TryGetValue(key, out var node)) return node;
            node = new Node<T>(Factory(key));
            Nodes[key] = node;
            node.Dependencies = (DependencyKeys.TryGetValue(key, out var keys) ? keys : new string[0]).Select(GetNode).ToArray();
            return node;
        }

        public static void RetainRecursive(Node<T> node, List<Node<T>> nodes)
        {
            if (nodes.Contains(node)) return;
            nodes.Add(node);
            foreach (var dependency in node.Dependencies) RetainRecursive(dependency, nodes);
        }

        public Token Retain(IEnumerable<string> keys, CancellationToken ct = default)
        {
            var nodes = new List<Node<T>>();
            foreach (var key in keys) RetainRecursive(GetNode(key), nodes);
            _inputRetains.AddRange(nodes);
            var token = new Token(this, nodes, ct);
            _tokensToAdd.Add(token);
            return token;
        }

        public void Release(ICollection<Node<T>> nodes) => _inputReleases.AddRange(nodes);

        public static void UpdateRefCounts(List<Node<T>> retains, List<Node<T>> releases, List<Node<T>> refCountChanges)
        {
            foreach (var retain in retains) retain.RefCount++;
            foreach (var release in releases) release.RefCount--;
            refCountChanges.AddRange(retains);
            refCountChanges.AddRange(releases);
        }

        public static void ProcessRefCountChanges(List<Node<T>> refCountChanges, List<Node<T>> pendingLoads, List<Node<T>> pendingUnloads)
        {
            foreach (var change in refCountChanges)
            {
                int refCount = change.RefCount;
                var state = change.Data.LoadState.Value;
                if (refCount > 0)
                {
                    if ((state == ELoadState.Unloaded || state == ELoadState.Unloading || state == ELoadState.Failed) && !pendingLoads.Contains(change))
                        pendingLoads.Add(change);
                }
                else if (refCount == 0)
                {
                    pendingLoads.Remove(change);
                    if (state != ELoadState.Unloaded && state != ELoadState.Unloading)
                    {
                        change.Data.Unload();
                        if (change.Dependencies.Length != 0) pendingUnloads.Add(change);
                    }
                }
                else if (change.RefCount < 0)
                {
                    throw new Exception($"Ref less than zero. {change.Data.Key}: {change.RefCount}");
                }
            }
        }

        public static void ProcessPendingLoads(List<Node<T>> pendingLoads)
        {
            for (int i = pendingLoads.Count - 1; i >= 0; i--)
            {
                var node = pendingLoads[i];
                if (node.Data.LoadState.Value != ELoadState.Unloaded) continue;
                bool ready = true;
                foreach (var dependency in node.Dependencies)
                {
                    var state = dependency.Data.LoadState.Value;
                    if (state == ELoadState.Unloaded || state == ELoadState.Loading) { ready = false; break; }
                }
                if (!ready) continue;
                node.Data.Load();
                pendingLoads.RemoveAt(i);
                foreach (var dependency in node.Dependencies) dependency.RefCount++;
            }
        }

        public static void ProcessPendingUnloads(List<Node<T>> pendingUnloads, List<Node<T>> refCountChanges)
        {
            for (int i = pendingUnloads.Count - 1; i >= 0; i--)
            {
                var node = pendingUnloads[i];
                if (node.Data.LoadState.Value != ELoadState.Unloaded) continue;
                foreach (var dependency in node.Dependencies)
                {
                    dependency.RefCount--;
                    refCountChanges.Add(dependency);
                }
                pendingUnloads.RemoveAt(i);
            }
        }

        public void Update()
        {
            foreach (var token in _tokensToAdd) _activeTokens.Add(token);
            _tokensToAdd.Clear();
            if (_activeTokens.Count > 0)
            {
                foreach (var token in _activeTokens.ToArray()) token.vmethod_0();
                for (int i = _activeTokens.Count - 1; i >= 0; i--)
                    if (!_activeTokens[i].Active) _activeTokens.RemoveAt(i);
            }
            if (_refCountChanges.Count > 0 || _inputRetains.Count > 0 || _inputReleases.Count > 0)
            {
                UpdateRefCounts(_inputRetains, _inputReleases, _refCountChanges);
                ProcessRefCountChanges(_refCountChanges, _pendingLoads, _pendingUnloads);
                _inputRetains.Clear();
                _inputReleases.Clear();
                _refCountChanges.Clear();
            }
            ProcessPendingLoads(_pendingLoads);
            ProcessPendingUnloads(_pendingUnloads, _refCountChanges);
        }
    }
}

namespace Diz.Resources
{
    using Diz.DependencyManager;

    public interface IEasyBundle : ILoadable { }

    public class StubBundle : IEasyBundle
    {
        public BindableState<ELoadState> LoadState { get; } = new(ELoadState.Unloaded);
        public float Progress => 0f;
        public string Key { get; }
        public int Loads, Unloads;
        public StubBundle(string key) { Key = key; }

        /// <summary>Loaded at once, Failed for a key in StubAssets.FailKeys, and Loading until the test lets it go for a held key.</summary>
        public void Load()
        {
            Loads++;
            LoadState.Value = StubAssets.FailKeys.Contains(Key) ? ELoadState.Failed
                : StubAssets.HeldLoads.Contains(Key) ? ELoadState.Loading : ELoadState.Loaded;
        }

        public void Unload() { Unloads++; LoadState.Value = StubAssets.DeferUnloads ? ELoadState.Unloading : ELoadState.Unloaded; }
    }

    public interface IEasyAssets { DependencyGraph<IEasyBundle> System { get; } }

    public class StubEasyAssets : IEasyAssets
    {
        public DependencyGraph<IEasyBundle> System { get; set; }
    }
}

/// <summary>The game's asset graph with every retain recorded.</summary>
public static class StubAssets
{
    public static Diz.DependencyManager.DependencyGraph<Diz.Resources.IEasyBundle> Graph;
    public static List<BundleToken> Tokens;
    public static int DoubleReleases, ReleaseCalls, UpdateThrows;
    public static string LastUpdateError;
    /// <summary>An unload stays in Unloading until <see cref="CompleteUnloads"/>, as the game's asynchronous unload does.</summary>
    public static bool DeferUnloads;
    /// <summary>The keys whose load stays in Loading until <see cref="ReleaseHold"/> or <see cref="FinishAll"/>.</summary>
    public static readonly HashSet<string> HeldLoads = new();
    /// <summary>The keys whose load ends in Failed.</summary>
    public static readonly HashSet<string> FailKeys = new();

    public static void Reset()
    {
        Graph = new Diz.DependencyManager.DependencyGraph<Diz.Resources.IEasyBundle>
        { Factory = key => new Diz.Resources.StubBundle(key) };
        Tokens = new List<BundleToken>();
        DoubleReleases = ReleaseCalls = UpdateThrows = 0;
        LastUpdateError = null;
        DeferUnloads = false;
        HeldLoads.Clear();
        FailKeys.Clear();
        Comfort.Common.Singleton<Diz.Resources.IEasyAssets>.Instance = new Diz.Resources.StubEasyAssets { System = Graph };
        Comfort.Common.Singleton<EFT.ObjectsFactory>.Instance = new EFT.ObjectsFactory();
    }

    /// <summary>One update of the game's graph. An exception is recorded (Hygiene fails on it), as the game's own update loop would log it and go on.</summary>
    public static void Frame()
    {
        try { Graph.Update(); }
        catch (Exception ex) { UpdateThrows++; LastUpdateError = ex.Message; }
    }

    public static void Frames(int count) { for (int i = 0; i < count; i++) Frame(); }

    private static string Signature()
        => string.Join("|", Graph.Nodes.Select(p => $"{p.Key}:{p.Value.RefCount}:{p.Value.Data.LoadState.Value}"))
            + $"|{Graph._activeTokens.Count}|{Graph._tokensToAdd.Count}|{Graph._inputRetains.Count}|{Graph._inputReleases.Count}"
            + $"|{Graph._refCountChanges.Count}|{Graph._pendingLoads.Count}|{Graph._pendingUnloads.Count}";

    /// <summary>Updates until one update changes nothing: the counts and states every queued retain and release comes to.</summary>
    public static void Settle(int limit = 40)
    {
        string last = null;
        for (int i = 0; i < limit; i++)
        {
            Frame();
            var now = Signature();
            if (now == last) return;
            last = now;
        }
    }

    /// <summary>The unloads that were deferred finish, and only that: the graph notices at its next update.</summary>
    public static void CompleteUnloadsOnly()
    {
        foreach (var node in Graph.Nodes.Values)
            if (node.Data.LoadState.Value == Diz.DependencyManager.ELoadState.Unloading)
                node.Data.LoadState.Value = Diz.DependencyManager.ELoadState.Unloaded;
        DeferUnloads = false;
    }

    /// <summary>The unloads that were deferred finish; the graph's next update gives back the holds of the parents.</summary>
    public static void CompleteUnloads()
    {
        CompleteUnloadsOnly();
        Settle();
    }

    /// <summary>The next loads of these keys stay in Loading, so that a token over them stays unfinished.</summary>
    public static void HoldLoad(params string[] keys) { foreach (var key in keys) HeldLoads.Add(key); }

    /// <summary>The key's load may end: a bundle that is Loading is Loaded, later loads of it are not held.</summary>
    public static void ReleaseHold(string key)
    {
        HeldLoads.Remove(key);
        if (Graph.Nodes.TryGetValue(key, out var node) && node.Data.LoadState.Value == Diz.DependencyManager.ELoadState.Loading)
            node.Data.LoadState.Value = Diz.DependencyManager.ELoadState.Loaded;
    }

    public static BundleToken Retain(IEnumerable<string> keys, CancellationToken ct = default)
    {
        var token = Graph.Retain(keys, ct);
        Tokens.Add(token);
        return token;
    }

    public static int Count(string key) => Graph.Nodes.TryGetValue(key, out var node) ? node.RefCount : 0;
    public static bool Loaded(string key) => Graph.Nodes.TryGetValue(key, out var node) && node.Data.LoadState.Value != Diz.DependencyManager.ELoadState.Unloaded;
    public static int Unloads(string key) => Graph.Nodes.TryGetValue(key, out var node) ? ((Diz.Resources.StubBundle)node.Data).Unloads : 0;
    public static int MinCount() => Graph.Nodes.Values.Select(n => n.RefCount).DefaultIfEmpty(0).Min();

    /// <summary>The token's bundles may finish loading, and the graph updates until its next poll has seen it.</summary>
    public static void Finish(BundleToken token)
    {
        foreach (var node in token.Nodes.ToArray()) ReleaseHold(node.Data.Key);
        Frames(4);
    }

    /// <summary>Every held bundle finishes loading and the graph updates until every living token has seen it.</summary>
    public static void FinishAll()
    {
        foreach (var key in HeldLoads.ToArray()) ReleaseHold(key);
        Frames(4);
    }
}

namespace EFT
{
    using UnityEngine;

    public class AbstractGame { }

    /// <summary>The game's own flag: set by TarkovApplication.GamePrepare before a raid loads, cleared by OnGameEnd.</summary>
    public static class InGameStatus
    {
        [Obsolete("Use any means necessary to avoid InGameStatus.InRaid")]
        public static bool InRaid;
    }

    public class ResourceKey
    {
        public readonly string Path;
        public ResourceKey(string path) { Path = path; }
        public override bool Equals(object other) => other is ResourceKey k && k.Path == Path;
        public override int GetHashCode() => Path.GetHashCode();
    }

    public class GameWorld : MonoBehaviour
    {
        public static bool ThrowOnLocation;
        private string _locationId;
        public string LocationId
        {
            get { if (ThrowOnLocation) throw new InvalidOperationException("map unreadable"); return _locationId; }
            set => _locationId = value;
        }
        /// <summary>The raid world owns bundles and pools; the hideout and the narrate world do not.</summary>
        public bool _controlBundlesAndPools;
        // Equal by map: a record keyed by the map instead of the instance would confuse two worlds of one map.
        public override bool Equals(object other) => other is GameWorld w && w._locationId == _locationId;
        public override int GetHashCode() => _locationId?.GetHashCode() ?? 0;
    }

    public class Player : MonoBehaviour
    {
        public static bool ThrowOnGameWorld;
        /// <summary>When positive: the read of GameWorld that is this many reads from now throws.</summary>
        public static int ThrowAtRead;
        public static int Reads;
        private GameWorld _gameWorld;
        public PlayerBody PlayerBody { get; set; }
        public GameWorld GameWorld
        {
            get
            {
                Reads++;
                if (ThrowOnGameWorld || (ThrowAtRead > 0 && Reads == ThrowAtRead)) throw new InvalidOperationException("world unreadable");
                return _gameWorld;
            }
            set => _gameWorld = value;
        }
    }

    public class PlayerBody : MonoBehaviour
    {
        public class SlotView
        {
            public PlayerBody _playerBody;
            public EFT.InventoryLogic.Item _item;
            public Task LoadingJob;
            public static int Calls;

            public void LoadItem() => LoadingJob = CreateItemAsync(_item);

            /// <summary>The game's shape: the retained token is an argument of the wait and nobody keeps it.</summary>
            public async Task CreateItemAsync(EFT.InventoryLogic.Item item)
            {
                Calls++;
                item.BeforeToken?.Invoke();
                var token = EFT.InventoryLogic.ItemExtensions.GetAllBundleTokens(item);
                item.AfterToken?.Invoke();
                if (item.ThrowSync) throw new InvalidOperationException("synchronous part failed");
                await token.LoadingJob;
            }
        }
    }

    public enum PoolsCategory { Raid, Menu }

    public class ObjectsFactory
    {
        public Dictionary<PoolsCategory, Pools> _pools = new();
        public Dictionary<ResourceKey, List<BundleToken>> _loadedBundles = new();

        public class Pools
        {
            /// <summary><c>Source</c> is the pool being created; an entry with a token and no source is the load that was cancelled in between.</summary>
            public class AssetPoolData { public BundleToken BundleToken; public object Source; }

            public readonly Dictionary<ResourceKey, AssetPoolData> PoolsDictionary = new();

            [MethodImpl(MethodImplOptions.NoInlining)]
            public void AddToken(ResourceKey key, BundleToken token)
            {
                if (!PoolsDictionary.ContainsKey(key)) PoolsDictionary.Add(key, new AssetPoolData());
                PoolsDictionary[key].BundleToken = token;
            }
        }
    }
}

namespace EFT.UI
{
    /// <summary>The main menu: it exists between raids once the game has rebuilt it, not on the result screens.</summary>
    public class MenuUI : MonoBehaviourSingleton<MenuUI> { }
}

namespace EFT.InventoryLogic
{
    public class Item
    {
        public string[] Paths;
        public Action BeforeToken, AfterToken;
        public bool ThrowSync;
        /// <summary>Cancels the game's load of this item's bundles, as a cancelled model load does.</summary>
        public CancellationTokenSource Cancellation;
        public Item(params string[] paths) { Paths = paths; }
    }

    public static class ItemExtensions
    {
        // No inlining: a patched method that the JIT inlined into its caller would run unpatched.
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static BundleToken GetAllBundleTokens(this Item item) => StubAssets.Retain(item.Paths, item.Cancellation?.Token ?? default);
    }
}

namespace ArenaMode
{
    public static class Plugin { public static Log ModLogger = new(); }

    public class Log
    {
        public static List<string> Warned = new(), Debugs = new(), Infos = new();
        /// <summary>The next this many Debug calls throw.</summary>
        public static int ThrowOnDebug;
        public static void Clear() { Warned.Clear(); Debugs.Clear(); Infos.Clear(); ThrowOnDebug = 0; }
        public void LogWarning(object text) => Warned.Add(text.ToString());
        public void LogDebug(object text)
        {
            if (ThrowOnDebug > 0) { ThrowOnDebug--; throw new InvalidOperationException("log failed"); }
            Debugs.Add(text.ToString());
        }
        public void LogInfo(object text) => Infos.Add(text.ToString());
    }
}

namespace ArenaMode.Config
{
    public class ConfigEntry<T>
    {
        public T Value;
        public ConfigEntry(T value) { Value = value; }
    }

    public static class Settings
    {
        public static ConfigEntry<ArenaMode.Performance.RaidBundleReleaseMode> RaidBundleRelease { get; set; }
        public static ConfigEntry<float> RaidBundleReleaseFreeRamGB { get; set; }
        public static ConfigEntry<float> RaidBundleReleaseFreeVideoGB { get; set; }
    }
}

namespace ArenaMode.Performance
{
    /// <summary>
    /// Stands in for the kernel32 read: the real file is not compiled here (it is read as text, see the wiring checks).
    /// <see cref="FreeRam"/> and <see cref="FreeCommit"/> are what the system would answer; a negative value reads as "could not
    /// be read". Every call is counted and noted with the clock (<see cref="Times"/>): the tick reads the memory both for its
    /// samples during a raid and for its looks between raids, and the checks tell the two apart by when they happen.
    /// </summary>
    internal static class SystemMemory
    {
        public static long FreeRam = -1, FreeCommit = -1;
        public static int Reads;
        public static readonly List<float> Times = new();
        internal static void Read(out long freeRamBytes, out long freeCommitBytes)
        {
            Reads++;
            Times.Add(UnityEngine.Time.realtimeSinceStartup);
            freeRamBytes = FreeRam;
            freeCommitBytes = FreeCommit;
        }
    }
}

namespace ArenaMode.Diagnostics
{
    internal static class ArenaLog
    {
        internal static bool DeveloperEnabled;
        internal static List<string> DeveloperLines = new();
        // The real one writes "[dev] ..." at Info, and only when the developer mode is on.
        internal static void Developer(string message)
        {
            DeveloperLines.Add(message);
            if (DeveloperEnabled) ArenaMode.Plugin.ModLogger?.LogInfo("[dev] " + message);
        }
    }
}

namespace ArenaMode.Session
{
    public static class ArenaSession
    {
        public static bool IsActive, ArmedForNextRaid;
        public static string ArmedMap;
        public static EFT.AbstractGame StartedGame;
        public static EFT.GameWorld StartedWorld;
        // The shape of the real one: active, and the very game and world the raid started.
        internal static bool IsExactActiveRaid(EFT.AbstractGame game, EFT.GameWorld world)
            => IsActive && game != null && world != null && ReferenceEquals(StartedGame, game) && ReferenceEquals(StartedWorld, world);
    }

    public static class ArenaServerClient
    {
        public static bool HasPendingArm { get; set; }
        internal static string PendingArmToken { get; set; }
    }
}

namespace SPT.Reflection.Patching
{
    using HarmonyLib;

    [AttributeUsage(AttributeTargets.Method)] public class PatchPrefixAttribute : Attribute { }
    [AttributeUsage(AttributeTargets.Method)] public class PatchPostfixAttribute : Attribute { }
    [AttributeUsage(AttributeTargets.Method)] public class PatchFinalizerAttribute : Attribute { }

    /// <summary>Applies the patch class's attributed static methods to its target with real Harmony.</summary>
    public abstract class ModulePatch
    {
        public static bool FailEnable;
        public static int Enabled;
        public static readonly Dictionary<Type, Harmony> Applied = new();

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
            var harmony = new Harmony("ArenaMode.RaidBundleReleaseChecks." + GetType().Name + "." + Enabled);
            harmony.Patch(target, prefix: Find<PatchPrefixAttribute>(), postfix: Find<PatchPostfixAttribute>(), finalizer: Find<PatchFinalizerAttribute>());
            Applied[GetType()] = harmony;
            Enabled++;
        }
    }
}
