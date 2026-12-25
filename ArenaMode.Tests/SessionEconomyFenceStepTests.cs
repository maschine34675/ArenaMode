using ArenaMode.Server.SessionEconomy;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;

namespace ArenaMode.Tests;

/// <summary>Fence's sizes before SPT generates him.</summary>
[Collection(ArenaContextSerialCollection.Name)]
public sealed class SessionEconomyFenceStepTests : IDisposable
{
    private readonly SessionEconomyLoadStart _start = new();

    public void Dispose() => _start.Dispose();

    private IReadOnlyList<string> Warnings => SessionEconomyTestLogger.Lines(_start.FenceLogger, "Warning");

    [Fact]
    public void AnOwnedSessionWithTheSwitchOnEmptiesAllSixSizes()
    {
        var weapons = _start.Fence.WeaponPresetMinMax;
        Assert.Equal(SessionEconomyLoadStart.SptSizes, SessionEconomyLoadStart.Describe(_start.Fence));

        _start.EmptyFence();

        Assert.Equal(SessionEconomyLoadStart.Emptied, SessionEconomyLoadStart.Describe(_start.Fence));
        // SPT's own range object is remembered, not overwritten.
        Assert.Equal((12, 13), (weapons.Min, weapons.Max));
        Assert.True(_start.State.Requested);
        Assert.Null(_start.State.Failure);
        Assert.Empty(Warnings);
    }

    [Fact]
    public void WithoutAnOwnedSessionNothingHappens()
    {
        _start.Gate = new SessionEconomyLoadStart.FakeGate(() => null);

        _start.EmptyFence();

        AssertUntouched();
        Assert.Empty(Warnings);
    }

    [Fact]
    public void WithTheSwitchOffNothingHappens()
    {
        _start.Settings.ArenaShops = false;

        _start.EmptyFence();

        AssertUntouched();
        Assert.Empty(Warnings);
    }

    [Fact]
    public void AThrowingGateDoesNotStopTheStart()
    {
        _start.Gate = new SessionEconomyLoadStart.FakeGate(() => throw new InvalidOperationException("gate broke"));

        var step = _start.EmptyFence();

        Assert.True(step.IsCompletedSuccessfully);
        AssertUntouched();
        Assert.Contains("gate broke", Assert.Single(Warnings));
    }

    [Fact]
    public void AFenceConfigurationThatCannotBeReadIsKeptForThePublishingStep()
    {
        _start.Fence.DiscountOptions = null!;
        var weapons = _start.Fence.WeaponPresetMinMax;

        var step = _start.EmptyFence();

        Assert.True(step.IsCompletedSuccessfully);
        Assert.NotNull(_start.State.Failure);
        // Nothing was written: the normal sizes are read before the discount ones are found missing.
        Assert.Equal(11, _start.Fence.AssortSize);
        Assert.Same(weapons, _start.Fence.WeaponPresetMinMax);
        Assert.Empty(Warnings); // the publishing step reports it, once
    }

    [Fact]
    public void ItRunsDirectlyBeforeSptGeneratesFence()
    {
        var injectable = Assert.IsType<Injectable>(
            Attribute.GetCustomAttribute(typeof(ArenaShopsFenceStep), typeof(Injectable)));

        Assert.Equal(699999, injectable.TypePriority);
        Assert.Equal(OnLoadOrder.TraderCallbacks - 1, injectable.TypePriority);
    }

    private void AssertUntouched()
    {
        Assert.Equal(SessionEconomyLoadStart.SptSizes, SessionEconomyLoadStart.Describe(_start.Fence));
        Assert.False(_start.State.Requested);
        Assert.Equal(0, _start.Regenerated);
        Assert.Equal(ArenaShopsOutcome.Nothing, ArenaSessionEconomyOutcome.Shops);
    }
}
