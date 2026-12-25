using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Services.Commerce;

namespace ArenaMode.Server.SessionEconomy;

/// <summary>
/// Fence while the Arena shops are on. He builds his stock from the item database at random and at flea-like
/// prices, so replacing a shop does not empty him: every size he generates from is set to zero instead, in
/// memory, and stays so for the life of the private server.
///
/// Module state of the server process, shared by the two load steps: <see cref="ArenaShopsFenceStep"/> empties
/// him before SPT generates his stock, <see cref="ArenaShopsPublishStep"/> gives the stock back when the shops
/// are not published. Nothing else reads or writes it. Singleton: SPT creates a new step object per step.
/// </summary>
[Injectable(InjectionType.Singleton)]
public sealed class ArenaShopsFence(TraderConfig traderConfig, FenceService fenceService)
{
    // Tests: replaces SPT's regeneration of Fence's stock.
    internal Action? Regenerate { get; init; }

    // SPT's own six values, the range objects themselves: null until they are all read.
    private Sizes? _original;

    private sealed record Sizes(int Assort, MinMax<int> Weapons, MinMax<int> Equipment,
        int DiscountAssort, MinMax<int> DiscountWeapons, MinMax<int> DiscountEquipment);

    /// <summary>True once <see cref="Empty"/> was called: this start is meant to have the Arena shops.</summary>
    internal bool Requested { get; private set; }

    /// <summary>Why <see cref="Empty"/> could not empty him, or null.</summary>
    internal Exception? Failure { get; private set; }

    /// <summary>
    /// Remembers Fence's six sizes and sets them to zero, the discount stock's too. Never throws: a failure is
    /// kept in <see cref="Failure"/> for the publishing step, which then publishes nothing. All six are read
    /// before the first is written, so a failure leaves none of them changed.
    /// </summary>
    internal void Empty()
    {
        Requested = true;
        try
        {
            var fence = traderConfig.Fence;
            var discount = fence.DiscountOptions;
            _original = new Sizes(fence.AssortSize, fence.WeaponPresetMinMax, fence.EquipmentPresetMinMax,
                discount.AssortSize, discount.WeaponPresetMinMax, discount.EquipmentPresetMinMax);

            // New range objects: the remembered ones must keep their values.
            fence.AssortSize = 0;
            fence.WeaponPresetMinMax = new MinMax<int>(0, 0);
            fence.EquipmentPresetMinMax = new MinMax<int>(0, 0);
            discount.AssortSize = 0;
            discount.WeaponPresetMinMax = new MinMax<int>(0, 0);
            discount.EquipmentPresetMinMax = new MinMax<int>(0, 0);
        }
        catch (Exception exception)
        {
            Failure = exception;
        }
    }

    /// <summary>
    /// Puts the six sizes back and has SPT generate Fence's stock again, since it generated him empty at
    /// TraderCallbacks. Only GenerateFenceAssorts: the base stock it draws from is complete, and generating
    /// that again would append to it.
    /// </summary>
    /// <returns>Why the regeneration failed, or null. The sizes are back either way, so SPT's own refresh
    /// timer fills him later.</returns>
    internal Exception? Restore()
    {
        PutSizesBack();
        try
        {
            (Regenerate ?? fenceService.GenerateFenceAssorts)();
            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    private void PutSizesBack()
    {
        if (_original is not { } original)
            return;

        var fence = traderConfig.Fence;
        fence.AssortSize = original.Assort;
        fence.WeaponPresetMinMax = original.Weapons;
        fence.EquipmentPresetMinMax = original.Equipment;
        fence.DiscountOptions.AssortSize = original.DiscountAssort;
        fence.DiscountOptions.WeaponPresetMinMax = original.DiscountWeapons;
        fence.DiscountOptions.EquipmentPresetMinMax = original.DiscountEquipment;
    }
}
