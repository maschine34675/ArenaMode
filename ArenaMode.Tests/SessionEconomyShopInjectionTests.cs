using ArenaMode.Server.SessionEconomy;
using Microsoft.Extensions.DependencyInjection;
using SPTarkov.DI;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Items;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Utils.Cloners;

namespace ArenaMode.Tests;

/// <summary>
/// The publishing step takes the builder by interface, and SPT validates every constructor when it builds its
/// container: an unresolvable parameter stops the whole server.
/// </summary>
public sealed class SessionEconomyShopInjectionTests
{
    [Fact]
    public void SptsInjectionResolvesTheShopBuilderByInterface()
    {
        var services = new ServiceCollection();
        // SPT's own services; only their registration matters here.
        services.AddSingleton<TemplateTable>(_ => null!);
        services.AddSingleton<PresetHelper>(_ => null!);
        services.AddSingleton<ItemHelper>(_ => null!);
        services.AddSingleton<HandbookHelper>(_ => null!);
        services.AddSingleton<ItemFilterService>(_ => null!);
        services.AddSingleton<LocaleService>(_ => null!);
        services.AddSingleton<ICloner>(_ => null!);
        var injection = new DependencyInjectionHandler(services);
        injection.AddInjectableTypesFromTypeList([typeof(ArenaShopBuilder)]);
        injection.InjectAll();

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        Assert.IsType<ArenaShopBuilder>(provider.GetRequiredService<IArenaShopBuilder>());
    }
}
