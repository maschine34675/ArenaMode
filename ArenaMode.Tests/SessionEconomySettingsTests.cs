using System.Text.Json;
using ArenaMode.Server;
using ArenaMode.Server.SessionEconomy;

namespace ArenaMode.Tests;

/// <summary>
/// The config section and the early reader: off unless the file plainly says on, one Warning for a file that
/// cannot be read, and the file on disk never written.
/// </summary>
public sealed class SessionEconomySettingsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ArenaMode.SessionEconomySettings", Guid.NewGuid().ToString("N"));
    private string ConfigFile => Path.Combine(_folder, "config.json");

    public SessionEconomySettingsTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, true);

    [Fact]
    public void ArenaShopsIsOffByDefaultUnderTheAgreedKeys()
    {
        Assert.False(new ArenaModeConfig().SessionEconomy.ArenaShops);

        using var written = JsonDocument.Parse(JsonSerializer.Serialize(new ArenaModeConfig()));
        var section = written.RootElement.GetProperty("sessionEconomy");
        Assert.Equal(JsonValueKind.False, section.GetProperty("arenaShops").ValueKind);
    }

    [Fact]
    public void ANullSectionIsTheDefaultSection()
    {
        var config = JsonSerializer.Deserialize<ArenaModeConfig>("{\"sessionEconomy\":null}")!;

        Assert.NotNull(config.SessionEconomy);
        Assert.False(config.SessionEconomy.ArenaShops);
    }

    [Theory]
    [InlineData("{}", false)]
    [InlineData("{\"debug\":true}", false)]
    [InlineData("{\"sessionEconomy\":{}}", false)]
    [InlineData("{\"sessionEconomy\":null}", false)]
    [InlineData("{\"sessionEconomy\":{\"arenaShops\":false}}", false)]
    [InlineData("{\"sessionEconomy\":{\"arenaShops\":true}}", true)]
    [InlineData("{\"SessionEconomy\":{\"ArenaShops\":true}}", true)] // names are matched as ConfigStore matches them
    public void AReadableFileSaysWhatItSaysAndAnythingMissingIsOff(string json, bool arenaShops)
    {
        File.WriteAllText(ConfigFile, json);
        var (reader, logger) = Reader();

        Assert.Equal(arenaShops, reader.Read().SessionEconomy.ArenaShops);
        Assert.Empty(SessionEconomyTestLogger.Lines(logger, "Warning"));
    }

    [Fact]
    public void AMissingFileIsTheDefaultsWithoutAWarningAndStaysMissing()
    {
        var (reader, logger) = Reader();

        var settings = reader.Read();

        Assert.False(settings.SessionEconomy.ArenaShops);
        Assert.Equal(new ArenaModeConfig().ExcludedTemplates, settings.ExcludedTemplates);
        Assert.Empty(SessionEconomyTestLogger.Lines(logger, "Warning"));
        Assert.Empty(Directory.GetFileSystemEntries(_folder));
    }

    [Fact]
    public void TheConfiguredExclusionsAreReturned()
    {
        File.WriteAllText(ConfigFile, "{\"excludedTemplates\":[\"0123456789abcdef01234567\"]}");

        Assert.Equal(["0123456789abcdef01234567"], Reader().Reader.Read().ExcludedTemplates);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{\"sessionEconomy\":5}")]
    [InlineData("{\"sessionEconomy\":{\"arenaShops\":\"true\"}}")]
    [InlineData("{\"sessionEconomy\":{\"arenaShops\":1}}")]
    [InlineData("{\"sessionEconomy\":{\"arenaShops\":true},\"excludedTemplates\":\"all\"}")]
    [InlineData("{\"sessionEconomy\":{\"arenaShops\":true},}")]
    public void AnUnreadableFileIsOffWithOneWarning(string json)
    {
        File.WriteAllText(ConfigFile, json);
        var (reader, logger) = Reader();

        Assert.False(reader.Read().SessionEconomy.ArenaShops);
        Assert.False(reader.Read().SessionEconomy.ArenaShops);

        var warning = Assert.Single(SessionEconomyTestLogger.Lines(logger, "Warning"));
        Assert.StartsWith("[ArenaMode] ", warning, StringComparison.Ordinal);
    }

    [Fact]
    public void ALockedFileIsOffWithOneWarning()
    {
        File.WriteAllText(ConfigFile, "{\"sessionEconomy\":{\"arenaShops\":true}}");
        var (reader, logger) = Reader();

        using (new FileStream(ConfigFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.False(reader.Read().SessionEconomy.ArenaShops);

        Assert.Single(SessionEconomyTestLogger.Lines(logger, "Warning"));
    }

    [Theory]
    [InlineData("{\"debug\":true}")] // a file ConfigStore would top up with the new section
    [InlineData("{\"sessionEconomy\":{\"arenaShops\":true}}")]
    [InlineData("{ broken")]
    public void TheFileOnDiskIsNeverWritten(string json)
    {
        File.WriteAllText(ConfigFile, json);
        var stamp = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(ConfigFile, stamp);
        var bytes = File.ReadAllBytes(ConfigFile);

        Reader().Reader.Read();

        Assert.Equal(bytes, File.ReadAllBytes(ConfigFile));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(ConfigFile));
        Assert.Equal([ConfigFile], Directory.GetFileSystemEntries(_folder));
    }

    [Fact]
    public void EveryCallerOfOneProcessGetsTheFirstAnswer()
    {
        File.WriteAllText(ConfigFile, "{\"sessionEconomy\":{\"arenaShops\":true}}");
        var (reader, _) = Reader();
        var first = reader.Read();

        File.WriteAllText(ConfigFile, "{}");

        Assert.Same(first, reader.Read());
        Assert.True(reader.Read().SessionEconomy.ArenaShops);
    }

    private (ArenaEarlySettingsReader Reader, object Logger) Reader()
    {
        var logger = SessionEconomyTestLogger.Create<ArenaEarlySettingsReader>();
        // The mod helper only supplies the mod folder, which the test replaces with its own file.
        return (new ArenaEarlySettingsReader(null!, logger) { ConfigFile = () => ConfigFile }, logger);
    }
}
