using ArenaMode.Shared;

namespace ArenaMode.Session;

/// <summary>
/// What the Arena session strip says, at which size, and when the strip asks the server for the answer its second
/// line needs. Free of Unity and EFT types, so the offline harness runs exactly this.
/// </summary>
internal static class ArenaSessionStripText
{
    internal const string Session = "ARENA SESSION · FILTERED MODS";
    internal const string ShopsActive = "ARENA SHOPS · EVERYTHING 1 ROUBLE";
    internal const string ShopsFailed = "ARENA SHOPS FAILED · SEE SERVER LOG";

    /// <summary>The size of the strip with nothing to add: as it was before there was a second line.</summary>
    internal const float SingleLineSize = 13f;

    /// <summary>
    /// The size of both lines, in the same 320 x 32 box (280 wide in the inventory). By the metrics of the game's
    /// Bender font asset (point size 48: ascender 44.16, descender -8.64, line height 54.24) two lines at 11 pt are
    /// about 24.5 units high. Seen on screen in the in-game test of 2026-12-26: both lines fit on the character,
    /// trader, flea market and location screens.
    /// </summary>
    internal const float TwoLineSize = 11f;

    /// <summary>Asks per game process, and the least time between two: each holds the main thread for its budget.</summary>
    internal const int MaxAsks = 3;
    internal const float AskIntervalSeconds = 10f;

    /// <summary>The strip's text and size for what the ping said about the Arena shops; null means nothing.</summary>
    internal static (string Text, float Size) Status(string arenaShops)
    {
        string second = arenaShops switch
        {
            Protocol.ArenaShopsActive => ShopsActive,
            Protocol.ArenaShopsFailed => ShopsFailed,
            _ => null,
        };
        return second == null ? (Session, SingleLineSize) : (Session + "\n" + second, TwoLineSize);
    }

    /// <summary>
    /// Whether the visible strip should ask the server now. Only a ping carries the shops' outcome, and a player who
    /// goes straight to a trader sends none. A known answer is never asked for again.
    /// </summary>
    internal static bool AskNow(bool answerKnown, int asked, float now, float lastAsk)
        => !answerKnown && asked < MaxAsks && (asked == 0 || now - lastAsk >= AskIntervalSeconds);
}
