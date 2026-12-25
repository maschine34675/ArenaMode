using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace ArenaMode.Tests;

/// <summary>The same database in another order: every dictionary and list the builder walks.</summary>
internal static class SessionEconomyShopShuffle
{
    internal static SessionEconomyShopWorld Of(SessionEconomyShopWorld world, int seed)
    {
        var random = new Random(seed);
        List<T> Mixed<T>(IEnumerable<T> source) => source.OrderBy(_ => random.Next()).ToList();

        var presets = Mixed(world.Presets).ToDictionary(x => x.Key, x => new Preset
        {
            Id = x.Value.Id, Name = x.Value.Name, Parent = x.Value.Parent,
            Encyclopedia = x.Value.Encyclopedia, Items = Mixed(x.Value.Items),
        });
        return new SessionEconomyShopWorld
        {
            Items = Mixed(world.Items).ToDictionary(x => x.Key, x => x.Value),
            Handbook = new HandbookBase
            {
                Items = Mixed(world.Handbook.Items), Categories = Mixed(world.Handbook.Categories),
            },
            Presets = presets,
            English = world.English,
            Blacklist = world.Blacklist,
            PriceOverrides = world.PriceOverrides,
            Excluded = world.Excluded,
        };
    }
}
