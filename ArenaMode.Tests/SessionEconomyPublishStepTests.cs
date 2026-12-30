using ArenaMode.Server.Services;
using ArenaMode.Server.SessionEconomy;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace ArenaMode.Tests;

/// <summary>Both load steps together: the shops go live completely or not at all.</summary>
[Collection(ArenaContextSerialCollection.Name)]
public sealed class SessionEconomyPublishStepTests : IDisposable
{
    private readonly SessionEconomyLoadStart _start = new();

    public void Dispose() => _start.Dispose();

    private IReadOnlyList<string> Lines(string level) => SessionEconomyTestLogger.Lines(_start.PublishLogger, level);

    [Fact]
    public async Task ValidShopsReplaceTheSevenAndNothingElse()
    {
        var before = _start.Shops();
        _start.Settings.Excluded = ["a00000000000000000000009"];

        await _start.Load();

        foreach (var id in ArenaShopTraders.All)
        {
            Assert.Same(_start.Built.Assorts[id], _start.Table[id].Assort);
            Assert.Equal(4711, _start.Table[id].Assort.NextResupply);
        }
        foreach (var id in new[] { Traders.REF, Traders.FENCE, Traders.LIGHTHOUSEKEEPER })
            Assert.Same(before[id], _start.Table[id].Assort);
        Assert.Equal(_start.Settings.Excluded, Assert.Single(_start.Builder.Requests).ExcludedTemplates);
        Assert.Equal(ArenaShopsOutcome.Active, ArenaSessionEconomyOutcome.Shops);
        Assert.Equal(SessionEconomyLoadStart.Emptied, SessionEconomyLoadStart.Describe(_start.Fence));
        Assert.Equal(0, _start.Regenerated);
        Assert.Equal("[ArenaMode] Arena shops active: 7 offers at 1 rouble, 3 items skipped; Fence is empty.",
            Assert.Single(Lines("Info")));
        Assert.Empty(Lines("Warning"));
        Assert.Equal(
            ["[ArenaMode] Arena shops skipped (first): f00000000000000000000001, f00000000000000000000003",
             "[ArenaMode] Arena shops skipped (second): f00000000000000000000002"],
            Lines("Debug"));
    }

    public static IEnumerable<object[]> Stages()
    {
        object[] Case(string stage, string told, Action<SessionEconomyLoadStart> breakIt) => [stage, told, breakIt];

        yield return Case("build", "builder broke", s => s.Builder.Fails = new InvalidOperationException("builder broke"));
        yield return Case("missing shop", "missing-shop", s => s.Built = s.Built with
        {
            Assorts = s.Built.Assorts.Where(pair => pair.Key != ArenaShopTraders.Therapist).ToDictionary(),
        });
        yield return Case("empty shop", "empty-shop", s => s.Built.Assorts[ArenaShopTraders.Therapist].Items.Clear());
        yield return Case("bad id", "bad-id", s => s.Built.Assorts[ArenaShopTraders.Therapist].Items[1].Id = new MongoId(""));
        yield return Case("duplicate id", "duplicate-id", s =>
            s.Built.Assorts[ArenaShopTraders.Therapist].Items[1].Id = SessionEconomyShopSets.Row(0, 1));
        yield return Case("preset id", "preset-id", s => s.Globals.ItemPresets[SessionEconomyShopSets.Row(6, 1)] = null!);
        yield return Case("quest assort id of a trader that keeps its shop", "quest-assort-id", s =>
            s.Table[Traders.REF].QuestAssort["success"] = new() { [SessionEconomyShopSets.Row(6, 1)] = new MongoId() });
        yield return Case("missing parent", "missing-parent", s =>
            s.Built.Assorts[ArenaShopTraders.Therapist].Items[1].ParentId = "nowhere");
        yield return Case("no price", "no-price", s => s.Built.Assorts[ArenaShopTraders.Therapist].BarterScheme.Clear());
        yield return Case("no loyalty level", "no-loyalty-level", s =>
            s.Built.Assorts[ArenaShopTraders.Therapist].LoyalLevelItems.Clear());
        // The last one looked up: shops put in place one by one would already have changed six.
        yield return Case("trader look-up", "is not in the server", s => s.Table.Remove(ArenaShopTraders.Therapist));
        yield return Case("ownership lost", "ownership is gone", s =>
            s.Gate = new SessionEconomyLoadStart.FakeGate(() => null));
        yield return Case("gate throws", "gate broke", s =>
            s.Gate = new SessionEconomyLoadStart.FakeGate(() => throw new InvalidOperationException("gate broke")));
    }

    [Theory]
    [MemberData(nameof(Stages))]
    public async Task AFailureLeavesSptsShopsAndSptsFence(string stage, string told, Action<SessionEconomyLoadStart> breakIt)
    {
        await _start.EmptyFence();
        breakIt(_start);
        var before = _start.Shops();
        var refBefore = _start.DescribeRef();

        var step = _start.Publish();

        Assert.True(step.IsCompletedSuccessfully, stage);
        AssertFailed(before, told);
        Assert.Equal(refBefore, _start.DescribeRef());
    }

    [Fact]
    public async Task AFenceThatCouldNotBeEmptiedCostsTheShops()
    {
        var discount = _start.Fence.DiscountOptions;
        _start.Fence.DiscountOptions = null!;
        await _start.EmptyFence();
        _start.Fence.DiscountOptions = discount;
        var before = _start.Shops();

        await _start.Publish();

        AssertFailed(before, "Fence could not be emptied");
        Assert.Empty(SessionEconomyTestLogger.Lines(_start.FenceLogger, "Warning"));
        Assert.Empty(_start.Builder.Requests);
    }

    [Fact]
    public async Task AFailingRegenerationOfFenceDoesNotStopTheStart()
    {
        _start.Builder.Fails = new InvalidOperationException("builder broke");
        _start.RegenerationFails = new KeyNotFoundException("fence broke");
        await _start.EmptyFence();
        var before = _start.Shops();

        var step = _start.Publish();

        Assert.True(step.IsCompletedSuccessfully);
        AssertFailed(before, "builder broke");
        Assert.Contains("fence broke", Assert.Single(Lines("Warning")));
    }

    [Fact]
    public async Task AMarkerWithoutOwnershipChangesNothing()
    {
        var root = Directory.CreateTempSubdirectory("arena-shops-marker-");
        var empty = root.CreateSubdirectory("no-marker");
        try
        {
            File.WriteAllText(Path.Combine(root.FullName, "arena-session.json"), "{}");
            ArenaServerInstance.Initialize([], root.FullName);
            Assert.True(ArenaServerInstance.IsArenaInstance);
            var gateLogger = SessionEconomyTestLogger.Create<ArenaPrivateSessionGate>();
            _start.Gate = new ArenaPrivateSessionGate(gateLogger) { Root = () => root.FullName };

            await AssertNothingHappens();

            Assert.Empty(SessionEconomyTestLogger.Lines(gateLogger, "Warning"));
        }
        finally
        {
            ArenaServerInstance.Initialize([], empty.FullName);
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task WithoutOwnershipNothingHappens()
    {
        _start.Gate = new SessionEconomyLoadStart.FakeGate(() => null);

        await AssertNothingHappens();
    }

    [Fact]
    public async Task WithTheSwitchOffNothingHappens()
    {
        _start.Settings.ArenaShops = false;

        await AssertNothingHappens();
    }

    [Fact]
    public async Task AThrowingGateChangesNothingAndIsReportedOnce()
    {
        _start.Gate = new SessionEconomyLoadStart.FakeGate(() => throw new InvalidOperationException("gate broke"));

        await AssertNothingHappens();

        Assert.Contains("gate broke", Assert.Single(SessionEconomyTestLogger.Lines(_start.FenceLogger, "Warning")));
    }

    [Fact]
    public void ItRunsAfterThePresetsAndBeforeTheFlea()
    {
        var injectable = Assert.IsType<Injectable>(
            Attribute.GetCustomAttribute(typeof(ArenaShopsPublishStep), typeof(Injectable)));

        Assert.Equal(850000, injectable.TypePriority);
        Assert.Equal(OnLoadOrder.PresetCallbacks + 50000, injectable.TypePriority);
        Assert.InRange(injectable.TypePriority, OnLoadOrder.PresetCallbacks + 1, OnLoadOrder.RagfairCallbacks - 1);
    }

    private async Task AssertNothingHappens()
    {
        var before = _start.Shops();
        var refBefore = _start.DescribeRef();

        await _start.Load();

        Assert.Equal(refBefore, _start.DescribeRef());

        foreach (var (id, shop) in before)
            Assert.Same(shop, _start.Table[id].Assort);
        Assert.Equal(SessionEconomyLoadStart.SptSizes, SessionEconomyLoadStart.Describe(_start.Fence));
        Assert.Equal(0, _start.Regenerated);
        Assert.Empty(_start.Builder.Requests);
        Assert.False(_start.JaegerUnlocked(SessionEconomyLoadStart.Owner));
        Assert.Equal(ArenaShopsOutcome.Nothing, ArenaSessionEconomyOutcome.Shops);
        Assert.Empty(Lines("Info"));
        Assert.Empty(Lines("Warning"));
    }

    private void AssertFailed(Dictionary<MongoId, SPTarkov.Server.Core.Models.Eft.Common.Tables.TraderAssort> before, string told)
    {
        foreach (var (id, shop) in before.Where(pair => _start.Table.ContainsKey(pair.Key)))
            Assert.Same(shop, _start.Table[id].Assort);
        Assert.Equal(SessionEconomyLoadStart.SptSizes, SessionEconomyLoadStart.Describe(_start.Fence));
        Assert.Equal(1, _start.Regenerated);
        // SPT reads the sizes when it generates: zeros at that moment would leave Fence empty.
        Assert.Equal(SessionEconomyLoadStart.SptSizes, _start.SizesAtRegeneration);
        Assert.Contains(told, Assert.Single(Lines("Warning")));
        Assert.Equal(ArenaShopsOutcome.Failed, ArenaSessionEconomyOutcome.Shops);
        Assert.Empty(Lines("Info"));
        Assert.Empty(Lines("Debug"));
        Assert.False(_start.JaegerUnlocked(SessionEconomyLoadStart.Owner));
    }
}
