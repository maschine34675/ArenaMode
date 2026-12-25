using ArenaMode.Shared;

namespace ArenaMode.Server.SessionEconomy;

/// <summary>What became of the Arena shops in this server process.</summary>
internal enum ArenaShopsOutcome
{
    /// <summary>Nothing was attempted: no owned private session, or the switch was off.</summary>
    Nothing,

    /// <summary>The Arena shops are what the traders sell.</summary>
    Active,

    /// <summary>The switch was on in an owned private session, and SPT's own shops are in place.</summary>
    Failed,
}

/// <summary>
/// The outcome of the session economy's load steps, kept for the ping. Module state of the server process:
/// written by the shop steps while the server loads (only behind the private session gate and with the switch
/// on), read by the ping on every request. Static like <see cref="Services.ArenaServerInstance"/>, because
/// the ping body is built by a static method. Tests that set it restore it and run in the serial collection:
/// a leaked outcome changes every ping.
/// </summary>
internal static class ArenaSessionEconomyOutcome
{
    private static volatile ArenaShopsOutcome _shops;

    internal static ArenaShopsOutcome Shops
    {
        get => _shops;
        set => _shops = value;
    }

    /// <summary>
    /// The value of the ping's <see cref="Protocol.SessionEconomyField"/> member, or null when the ping must
    /// not carry the member at all. A new object on every call.
    /// </summary>
    internal static Dictionary<string, string>? PingValue()
    {
        var shops = Shops switch
        {
            ArenaShopsOutcome.Active => Protocol.ArenaShopsActive,
            ArenaShopsOutcome.Failed => Protocol.ArenaShopsFailed,
            _ => null,
        };
        return shops is null ? null : new Dictionary<string, string> { [Protocol.ArenaShopsField] = shops };
    }
}
