using Comfort.Common;
using Diz.DependencyManager;
using Diz.Resources;
using EFT;
using System;
using System.Collections.Generic;
using System.Linq;

namespace ArenaMode.Performance;

/// <summary>
/// Measurement only (Debug log, one call per released raid): who still holds asset bundles after
/// <see cref="ArenaRaidBundleHolds"/> gave a raid's forgotten holds back. A bundle's reference count is taken apart into
/// the holders that can be read:
/// - bundles that depend on it and are loaded or not yet taken off the unload list (DependencyGraph.ProcessPendingLoads
///   adds one per loaded parent, ProcessPendingUnloads takes it back);
/// - pool tokens (<c>ObjectsFactory.Pools.PoolsDictionary</c>): gear and ammunition pools legitimately survive two raids
///   (ObjectsFactory.cs:377-392, 593-630);
/// - tokens of the raid's plain bundle list (<c>ObjectsFactory._loadedBundles</c>);
/// - the holds <see cref="ArenaRaidBundleHolds"/> still keeps for other raids.
/// What is left over ("unexplained") belongs to holders that cannot be listed: menu models, the hideout, effects - and to
/// holds nobody will ever give back. The first group stays the same from raid to raid, the second grows, so the
/// comparison between raids is what counts, never one number. Holds the graph has queued but not yet applied are not
/// looked at, so the numbers are exact only while nothing loads. Pool entries with a token but no pool are listed on their
/// own: a load cancelled between AddToken and the pool's creation leaves them behind (ObjectsFactory.cs:203-212, 752).
/// Reads only; nothing is retained, released or changed.
/// </summary>
internal static class ArenaRaidBundleHoldReport
{
    private const int NamesShown = 40;

    internal static IEnumerable<string> Describe(HashSet<Node<IEasyBundle>> released, bool names,
        Action<Action<DependencyGraph<IEasyBundle>.Token>> visitKept = null)
    {
        var lines = new List<string>();
        int held = released.Count(node => node.RefCount > 0);
        int loaded = released.Count(node => node.Data.LoadState.Value != ELoadState.Unloaded);
        lines.Add($"{held} of {released.Count} released bundles are still held, {loaded} are loaded");
        if (!Singleton<IEasyAssets>.Instantiated || !Singleton<ObjectsFactory>.Instantiated) return lines;

        var graph = Singleton<IEasyAssets>.Instance.System;
        var factory = Singleton<ObjectsFactory>.Instance;
        var explained = new Dictionary<Node<IEasyBundle>, int>();
        int loadedTotal = 0;
        foreach (var node in graph.Nodes.Values)
        {
            if (node.Data.LoadState.Value == ELoadState.Unloaded) continue;
            loadedTotal++;
            foreach (var dependency in node.Dependencies) Count(explained, dependency);
        }

        // Unloaded, but its dependencies are only let go in the graph's next update.
        foreach (var node in graph._pendingUnloads)
        {
            if (node.Data.LoadState.Value != ELoadState.Unloaded) continue;
            foreach (var dependency in node.Dependencies) Count(explained, dependency);
        }

        // One token can be listed under several keys of the same bundle; it is one hold.
        var seen = new HashSet<DependencyGraph<IEasyBundle>.Token>();

        int poolTokens = 0, poolTokensWithoutPool = 0, poolNodesWithoutPool = 0;
        foreach (var pools in factory._pools.Values)
        foreach (var data in pools.PoolsDictionary.Values)
        {
            var token = data?.BundleToken;
            if (token == null || token._released || !seen.Add(token)) continue;
            poolTokens++;
            if (data.Source == null)
            {
                poolTokensWithoutPool++;
                poolNodesWithoutPool += token.Nodes.Count;
            }

            foreach (var node in token.Nodes) Count(explained, node);
        }

        int listTokens = 0;
        foreach (var list in factory._loadedBundles.Values)
        foreach (var token in list)
        {
            if (token == null || token._released || !seen.Add(token)) continue;
            listTokens++;
            foreach (var node in token.Nodes) Count(explained, node);
        }

        int keptTokens = 0;
        visitKept?.Invoke(token =>
        {
            if (token == null || token._released || !seen.Add(token)) return;
            keptTokens++;
            foreach (var node in token.Nodes) Count(explained, node);
        });

        var unexplained = graph.Nodes.Values
            .Select(node => (Node: node, Extra: node.RefCount - (explained.TryGetValue(node, out int known) ? known : 0)))
            .Where(entry => entry.Extra != 0).ToList();
        int missing = unexplained.RemoveAll(entry => entry.Extra < 0);
        int unexplainedReleased = unexplained.Count(entry => released.Contains(entry.Node));
        lines.Add(
            $"{loadedTotal} bundles loaded in all; {poolTokens} pool tokens ({poolTokensWithoutPool} without a pool, " +
            $"{poolNodesWithoutPool} bundle holds in those), {listTokens} list tokens, {keptTokens} holds kept for other raids; " +
            $"{unexplained.Count} bundles with holds of " +
            $"unlisted holders ({unexplained.Sum(entry => entry.Extra)} holds), {unexplainedReleased} of them among the released ones; {missing} bundles with fewer holds than listed");
        if (names)
            lines.Add("unlisted holders: " + string.Join(", ", unexplained
                .OrderByDescending(entry => entry.Extra).Take(NamesShown).Select(entry => $"{entry.Node.Data.Key} x{entry.Extra}")));
        return lines;
    }

    private static void Count(Dictionary<Node<IEasyBundle>, int> counts, Node<IEasyBundle> node)
        => counts[node] = counts.TryGetValue(node, out int value) ? value + 1 : 1;
}
