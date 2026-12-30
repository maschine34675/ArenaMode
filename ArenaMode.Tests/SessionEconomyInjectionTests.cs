using ArenaMode.Server.SessionEconomy;
using Microsoft.Extensions.DependencyInjection;
using SPTarkov.DI;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Helpers.Server;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services.Commerce;
using SPTarkov.Server.Core.Services.Items;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Utils.Cloners;

namespace ArenaMode.Tests;

/// <summary>
/// The load steps take the gate, the early settings and the builder by interface, and SPT validates every
/// constructor when it builds its container, before any of our error handling runs: one that does not resolve
/// stops the whole server, normal ones included. So everything the load steps need is registered at once here,
/// the way SPT sees it.
/// </summary>
public sealed class SessionEconomyInjectionTests
{
    [Fact]
    public void SptsInjectionResolvesBothLoadStepsAndWhatTheyNeed()
    {
        var services = new ServiceCollection();
        services.AddSingleton(_ => SessionEconomyTestLogger.Create<ArenaPrivateSessionGate>());
        services.AddSingleton(_ => SessionEconomyTestLogger.Create<ArenaEarlySettingsReader>());
        services.AddSingleton(_ => SessionEconomyTestLogger.Create<ArenaShopsFenceStep>());
        services.AddSingleton(_ => SessionEconomyTestLogger.Create<ArenaShopsPublishStep>());
        // SPT's own services; only their registration matters here.
        services.AddSingleton<ModHelper>(_ => null!);
        services.AddSingleton<TraderConfig>(_ => null!);
        services.AddSingleton<FenceService>(_ => null!);
        services.AddSingleton<TradersTable>(_ => null!);
        services.AddSingleton<GlobalTable>(_ => null!);
        services.AddSingleton<SaveServer>(_ => null!);
        services.AddSingleton<TemplateTable>(_ => null!);
        services.AddSingleton<PresetHelper>(_ => null!);
        services.AddSingleton<ItemHelper>(_ => null!);
        services.AddSingleton<HandbookHelper>(_ => null!);
        services.AddSingleton<ItemFilterService>(_ => null!);
        services.AddSingleton<LocaleService>(_ => null!);
        services.AddSingleton<ICloner>(_ => null!);
        var injection = new DependencyInjectionHandler(services);
        injection.AddInjectableTypesFromTypeList(
        [
            typeof(ArenaPrivateSessionGate), typeof(ArenaEarlySettingsReader), typeof(ArenaShopBuilder),
            typeof(ArenaShopsFence), typeof(ArenaShopsFenceStep), typeof(ArenaShopsPublishStep),
        ]);
        injection.InjectAll();

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        var loads = provider.GetServices<IOnLoad>().ToList();
        Assert.Single(loads.OfType<ArenaShopsFenceStep>());
        Assert.Single(loads.OfType<ArenaShopsPublishStep>());
        Assert.Same(provider.GetRequiredService<ArenaPrivateSessionGate>(), provider.GetRequiredService<IArenaPrivateSessionGate>());
        Assert.Same(provider.GetRequiredService<ArenaEarlySettingsReader>(), provider.GetRequiredService<IArenaEarlySettings>());
        Assert.IsType<ArenaShopBuilder>(provider.GetRequiredService<IArenaShopBuilder>());
        // The two steps share it: the second restores what the first zeroed.
        Assert.Same(provider.GetRequiredService<ArenaShopsFence>(), provider.GetRequiredService<ArenaShopsFence>());
    }
}
