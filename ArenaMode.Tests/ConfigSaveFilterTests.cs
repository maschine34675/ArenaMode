using System.Text.Json;
using System.Text.Json.Nodes;
using ArenaMode.Server;
using ArenaMode.Server.Services;
using ArenaMode.Shared;

namespace ArenaMode.Tests;

/// <summary>
/// ConfigStore.Save writes the config the config page sends. A map entry that a mod only added in
/// memory (BEAQO does, after Reload) must not end up in config.json; an entry the user edited, one that is
/// already in the file, and every own map must. The live config and the instance Save installs are never
/// filtered. docs/reports/2026-11/BEAQO-11-REVIEW-20261130.md, finding 6.
/// </summary>
[Collection(ArenaContextSerialCollection.Name)]
public sealed class ConfigSaveFilterTests : IDisposable
{
    private const string Added = "beaqo_shipment";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ArenaMode.ConfigSave.Tests", Guid.NewGuid().ToString("N"));
    private readonly string _previousDir = ConfigStore.ConfigDir;
    private readonly ArenaModeConfig _previousConfig = ArenaContext.Config;

    public ConfigSaveFilterTests()
    {
        Directory.CreateDirectory(_dir);
        ConfigStore.Initialize(_dir);
    }

    public void Dispose()
    {
        ConfigStore.Initialize(_previousDir);
        ArenaContext.Config = _previousConfig;
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    private static ArenaMapConfig ModEntry() => new() { SpawnZones = "BotZone_Main", BotMax = 10, MaxBotPerZone = 10, BurstMinAliveBots = 4 };

    /// <summary>A live config like the pack leaves it: the defaults plus an in-memory entry.</summary>
    private static ArenaModeConfig Live()
    {
        var live = new ArenaModeConfig();
        live.Maps[Added] = ModEntry();
        ArenaContext.Config = live;
        return live;
    }

    private JsonObject WrittenMaps() => JsonNode.Parse(File.ReadAllText(ConfigStore.ConfigFile))!["maps"]!.AsObject();

    private static void WriteFile(ArenaModeConfig config, Action<JsonObject>? edit = null)
    {
        var node = JsonSerializer.SerializeToNode(config)!.AsObject();
        edit?.Invoke(node["maps"]!.AsObject());
        File.WriteAllText(ConfigStore.ConfigFile, node.ToJsonString());
    }

    [Fact]
    public void AnInMemoryEntryIsNotWrittenAndStaysLive()
    {
        var live = Live();
        WriteFile(new ArenaModeConfig());
        var page = ConfigStore.Copy();
        Assert.True(page.Maps.ContainsKey(Added));

        Assert.Equal(ConfigResult.Success, ConfigStore.Save(page, out _));

        Assert.False(WrittenMaps().ContainsKey(Added));
        Assert.True(WrittenMaps().ContainsKey(ArenaMapCatalog.YardId));
        Assert.Same(page, ArenaContext.Config);
        Assert.True(ArenaContext.Config.Maps.ContainsKey(Added)); // the installed config is never filtered
        Assert.True(live.Maps.ContainsKey(Added));                // neither is the previous live one
        Assert.Equal(10, ArenaContext.Config.Maps[Added].BotMax);
    }

    [Fact]
    public void AnEditedInMemoryEntryIsWritten()
    {
        Live();
        WriteFile(new ArenaModeConfig());
        var page = ConfigStore.Copy();
        page.Maps[Added].BotMax = 3;

        Assert.Equal(ConfigResult.Success, ConfigStore.Save(page, out _));

        Assert.Equal(3, WrittenMaps()[Added]!["botMax"]!.GetValue<int>());
    }

    [Fact]
    public void AnEntryThatIsAlreadyInTheFileIsKept()
    {
        var live = Live();
        WriteFile(live); // the user typed it into config.json by hand
        var page = ConfigStore.Copy();

        Assert.Equal(ConfigResult.Success, ConfigStore.Save(page, out _));

        Assert.True(WrittenMaps().ContainsKey(Added));
    }

    [Fact]
    public void OwnMapsAreNeverDropped()
    {
        Live();
        // The file has none of the nine optional maps (an older file); the live config has all of them,
        // unedited. They are ours: written.
        WriteFile(new ArenaModeConfig(), maps =>
        {
            foreach (string id in ArenaMapCatalog.DefaultClientAllowlist.Split(',').Skip(5)) maps.Remove(id);
        });
        var page = ConfigStore.Copy();

        Assert.Equal(ConfigResult.Success, ConfigStore.Save(page, out _));

        var written = WrittenMaps();
        foreach (string id in ArenaMapCatalog.DefaultClientAllowlist.Split(','))
            Assert.True(written.ContainsKey(id), id);
        Assert.False(written.ContainsKey(Added));
    }

    [Theory]
    [InlineData("{ this is not json")]
    [InlineData("[]")]
    [InlineData("{\"debug\":true}")]
    public void AnUnreadableOrUnrecognisableFileKeepsEverything(string content)
    {
        Live();
        File.WriteAllText(ConfigStore.ConfigFile, content);
        var page = ConfigStore.Copy();

        Assert.Equal(ConfigResult.Success, ConfigStore.Save(page, out _));

        Assert.True(WrittenMaps().ContainsKey(Added));
    }

    [Fact]
    public void AFileThatCannotBeReadKeepsEverything()
    {
        Live();
        WriteFile(new ArenaModeConfig());
        var page = ConfigStore.Copy();
        string text;
        using (new FileStream(ConfigStore.ConfigFile, FileMode.Open, FileAccess.Read, FileShare.None)) // locked: reading throws
            text = ConfigStore.SerializeForWrite(page);

        Assert.True(JsonNode.Parse(text)!["maps"]!.AsObject().ContainsKey(Added));
    }

    [Fact]
    public void TheFirstSaveWithoutAFileWritesNoInMemoryEntry()
    {
        Live();
        Assert.False(File.Exists(ConfigStore.ConfigFile));
        var page = ConfigStore.Copy();

        Assert.Equal(ConfigResult.Success, ConfigStore.Save(page, out var message));

        Assert.StartsWith("Saved.", message);
        var written = WrittenMaps();
        Assert.False(written.ContainsKey(Added));
        foreach (string id in ArenaMapCatalog.DefaultClientAllowlist.Split(','))
            Assert.True(written.ContainsKey(id), id);
    }

    [Fact]
    public void SavingTheLiveInstanceItselfFiltersNothing()
    {
        var live = Live();
        WriteFile(new ArenaModeConfig());

        Assert.Equal(ConfigResult.Success, ConfigStore.Save(live, out _));

        Assert.True(WrittenMaps().ContainsKey(Added));
    }

    [Fact]
    public void ADifferentCaseOfAnEntryInTheFileCountsAsPresent()
    {
        var live = Live();
        WriteFile(new ArenaModeConfig(), maps => maps["BEAQO_Shipment"] = JsonSerializer.SerializeToNode(ModEntry()));
        var page = ConfigStore.Copy();

        Assert.Equal(ConfigResult.Success, ConfigStore.Save(page, out _));

        Assert.True(WrittenMaps().ContainsKey(Added));
        Assert.Same(page, ArenaContext.Config);
        Assert.NotNull(live);
    }

    [Fact]
    public void AFailedWriteStillLeavesTheLiveConfigInstalled()
    {
        var live = Live();
        WriteFile(new ArenaModeConfig());
        ConfigStore.Initialize(Path.Combine(_dir, "config.json", "not-a-directory")); // cannot be created: a file is in the way
        var page = ConfigStore.Copy();

        Assert.Equal(ConfigResult.Failure, ConfigStore.Save(page, out var message));

        Assert.StartsWith("Save failed:", message);
        Assert.Same(live, ArenaContext.Config);
    }
}
