using ArenaMode.Server.SessionEconomy;
using Microsoft.Extensions.DependencyInjection;
using SPTarkov.DI;
using SPTarkov.Server.Core.Helpers.Server;

namespace ArenaMode.Tests;

/// <summary>
/// The load steps take the gate and the early settings by interface. SPT validates every constructor when it
/// builds its container, so a registration that does not resolve stops the whole server, not just Arena.
/// </summary>
public sealed class SessionEconomyInjectionTests
{
    [Fact]
    public void SptsInjectionResolvesTheGateAndTheSettingsByInterface()
    {
        var services = new ServiceCollection();
        services.AddSingleton(_ => SessionEconomyTestLogger.Create<ArenaPrivateSessionGate>());
        services.AddSingleton(_ => SessionEconomyTestLogger.Create<ArenaEarlySettingsReader>());
        services.AddSingleton<ModHelper>(_ => null!); // SPT's own; only its registration matters here
        var injection = new DependencyInjectionHandler(services);
        injection.AddInjectableTypesFromTypeList([typeof(ArenaPrivateSessionGate), typeof(ArenaEarlySettingsReader)]);
        injection.InjectAll();

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        var gate = provider.GetRequiredService<IArenaPrivateSessionGate>();
        Assert.Same(provider.GetRequiredService<ArenaPrivateSessionGate>(), gate);
        var settings = provider.GetRequiredService<IArenaEarlySettings>();
        Assert.Same(provider.GetRequiredService<ArenaEarlySettingsReader>(), settings);
    }
}
