using System.Reflection;
using ArenaMode.Server;
using ArenaMode.Server.Patches;
using ArenaMode.Server.Services;
using ArenaMode.Shared;
using SPTarkov.Common.Models.Logging;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Bots;
using SPTarkov.Server.Core.Models.Utils;

namespace ArenaMode.Tests;

/// <summary>
/// The Arena server names a bot whose weapon arrives without a magazine (owner, 2026-12-11). The rule and the
/// line live in <see cref="ArenaBotWeaponMagazineCheck"/>, the gate and the counting in
/// <see cref="ArenaBotWeaponMagazinePatch"/>. No generated bot with such a weapon was kept anywhere, so the
/// inventories here are made by hand in the shape SPT serves them and the rule is checked against the
/// installed item database.
/// </summary>
[Collection(ArenaContextSerialCollection.Name)]
public sealed class ArenaBotWeaponMagazineCheckTests : IDisposable
{
    private static readonly MongoId Session = new("0123456789abcdef01234567");
    private static readonly MongoId OtherSession = new("89abcdef0123456701234567");
    private static readonly MongoId Root = new("aaaaaaaaaaaaaaaaaaaaaaaa");

    private static readonly MongoId Rifle = new("a00000000000000000000001");
    private static readonly MongoId BoltRifle = new("a00000000000000000000002");
    private static readonly MongoId DoubleBarrel = new("a00000000000000000000003");
    private static readonly MongoId Pistol = new("a00000000000000000000004");
    private static readonly MongoId Knife = new("a00000000000000000000005");
    private static readonly MongoId Slotless = new("a00000000000000000000006");
    private static readonly MongoId LauncherWithSlot = new("a00000000000000000000007");
    private static readonly MongoId Magazine = new("a00000000000000000000008");
    private static readonly MongoId Unknown = new("a00000000000000000000009");

    private const string W1 = "111111111111111111111111";
    private const string W2 = "222222222222222222222222";
    private const string W3 = "333333333333333333333333";
    private const string M1 = "444444444444444444444444";

    private readonly ArenaSessionService? _oldSessions = ArenaContext.Sessions;
    private readonly ArenaModeConfig _oldConfig = ArenaContext.Config;
    private readonly ISptLogger<PatchManager>? _oldLogger = ArenaContext.Logger;
    private readonly Func<MongoId, TemplateItem?>? _oldFindTemplate = ArenaContext.FindTemplate;
    private readonly ArenaServerInstanceTests.RecordingLogger _log;
    private int _lookups;

    public ArenaBotWeaponMagazineCheckTests()
    {
        ArenaContext.Config = new ArenaModeConfig { RaidTimeMinutes = 1 };
        ArenaContext.Sessions = new ArenaSessionService(BotTierScalePatchTests.TestLogger.Create<ArenaSessionService>());
        var logger = DispatchProxy.Create<ISptLogger<PatchManager>, ArenaServerInstanceTests.RecordingLogger>();
        _log = (ArenaServerInstanceTests.RecordingLogger)(object)logger;
        ArenaContext.Logger = logger;
        var database = Database();
        ArenaContext.FindTemplate = id =>
        {
            _lookups++;
            return database.GetValueOrDefault(id);
        };
        ArenaBotWeaponMagazinePatch.ResetForTests();
    }

    public void Dispose()
    {
        ArenaContext.Sessions = _oldSessions;
        ArenaContext.Config = _oldConfig;
        ArenaContext.Logger = _oldLogger;
        ArenaContext.FindTemplate = _oldFindTemplate;
        ArenaBotWeaponMagazinePatch.ResetForTests();
    }

    // ------------------------------------------------------------------ the rule

    [Fact]
    public void AWeaponWithItsMagazineIsNotFound()
        => Assert.Empty(Find(Weapon(W1, Rifle), Part(M1, W1, "mod_magazine")));

    [Fact]
    public void AWeaponWithAnEmptyMagazineSlotIsFoundWithItsSlotAndTemplate()
    {
        var weapon = Weapon(W1, Rifle, "SecondPrimaryWeapon");
        var finding = Assert.Single(Find(weapon, Part(M1, W1, "mod_stock")));
        Assert.Equal("SecondPrimaryWeapon", finding.Slot);
        Assert.Same(weapon, finding.Weapon);
        Assert.Equal(Rifle, finding.Template.Id);
    }

    /// <summary>The rifle of the incident: an internal magazine in an optional slot is still a magazine SAIN reads.</summary>
    [Fact]
    public void AnInternalMagazineIsNotExempt()
    {
        Assert.Single(Find(Weapon(W1, BoltRifle)));
        Assert.Empty(Find(Weapon(W1, BoltRifle), Part(M1, W1, "mod_magazine")));
    }

    [Fact]
    public void AWeaponThatReloadsThroughItsBarrelNeedsNoMagazine()
    {
        Assert.Empty(Find(Weapon(W1, DoubleBarrel)));
        // No vanilla weapon is built like this; the reload mode decides, not the absence of the slot.
        Assert.Empty(Find(Weapon(W1, LauncherWithSlot)));
    }

    [Fact]
    public void AWeaponWithoutAMagazineSlotIsNotReported()
        => Assert.Empty(Find(Weapon(W1, Slotless)));

    [Fact]
    public void ThePistolInTheHolsterIsChecked()
    {
        var finding = Assert.Single(Find(Weapon(W1, Pistol, "Holster")));
        Assert.Equal("Holster", finding.Slot);
        Assert.Empty(Find(Weapon(W1, Pistol, "Holster"), Part(M1, W1, "mod_magazine")));
    }

    /// <summary>Only what the bot holds as a weapon: the knife's slot and a rifle carried as loot are not weapons in hand.</summary>
    [Fact]
    public void TheScabbardAndWeaponsCarriedAsLootAreNotChecked()
    {
        Assert.Empty(Find(Weapon(W1, Rifle, "Scabbard")));
        Assert.Empty(Find(Weapon(W1, Knife, "Scabbard")));
        Assert.Empty(Find(Part(W2, Root.ToString(), "Backpack"), Part(W1, W2, "main") with { Template = Rifle }));
        // A weapon slot name under something that is not the equipment root is not the bot's weapon either.
        Assert.Empty(Find(Part(W1, W2, "FirstPrimaryWeapon") with { Template = Rifle }));
    }

    [Fact]
    public void AMagazineOfAnotherWeaponDoesNotCount()
    {
        var finding = Assert.Single(Find(
            Weapon(W1, Rifle), Weapon(W2, Rifle, "SecondPrimaryWeapon"), Part(M1, W2, "mod_magazine")));
        Assert.Equal(W1, finding.Weapon.Id.ToString());
    }

    /// <summary>Slot ids are exact, as the game and SPT compare them; ids are hexadecimal and compare without case.</summary>
    [Fact]
    public void SlotIdsAreExactAndIdsIgnoreCase()
    {
        Assert.Single(Find(Weapon(W1, Rifle), Part(M1, W1, "MOD_MAGAZINE")));
        Assert.Empty(Find(Weapon(W1, Rifle, "firstprimaryweapon")));
        // A MongoId prints in lower case; the parent id of a child is text and can come in either case.
        const string upper = "ABCDEFABCDEFABCDEFABCDEF";
        Assert.Empty(Find(Weapon(upper, Rifle), Part(M1, upper, "mod_magazine")));
        Assert.Empty(Find(Weapon(upper, Rifle), Part(M1, upper.ToLowerInvariant(), "mod_magazine")));
        Assert.Single(Find(Weapon(W1, Rifle) with { ParentId = Root.ToString().ToUpperInvariant() }));
    }

    [Fact]
    public void EveryWeaponWithoutAMagazineIsFoundInListOrder()
    {
        var found = Find(Weapon(W2, Pistol, "Holster"), Weapon(W1, Rifle), Weapon(W3, BoltRifle, "SecondPrimaryWeapon"),
            Part(M1, W3, "mod_magazine"));
        Assert.Equal(["Holster", "FirstPrimaryWeapon"], found.Select(f => f.Slot));
    }

    [Fact]
    public void InputThatCannotBeReadFindsNothing()
    {
        var database = Database();
        Func<MongoId, TemplateItem?> lookup = database.GetValueOrDefault;
        Assert.Empty(ArenaBotWeaponMagazineCheck.FindWeaponsWithoutMagazine(null, Root, lookup));
        Assert.Empty(ArenaBotWeaponMagazineCheck.FindWeaponsWithoutMagazine([Weapon(W1, Rifle)], null, lookup));
        Assert.Empty(ArenaBotWeaponMagazineCheck.FindWeaponsWithoutMagazine([Weapon(W1, Rifle)], default(MongoId), lookup));
        Assert.Empty(ArenaBotWeaponMagazineCheck.FindWeaponsWithoutMagazine([], Root, lookup));
        Assert.Empty(Find(Weapon(W1, Unknown)));
        Assert.Empty(Find(Weapon(W1, Knife)));
        // A null element neither throws nor hides the weapon next to it.
        Assert.Single(ArenaBotWeaponMagazineCheck.FindWeaponsWithoutMagazine([null, Weapon(W1, Rifle), null], Root, lookup));
    }

    /// <summary>
    /// The rule against every weapon of the installed database: with something in its magazine slot no weapon
    /// is found, and without it exactly the weapons that have the slot are, none of which reloads through its
    /// barrel. Measured on SPT 4.1: 164 weapons (items; the category nodes above them are left out), 148 with the
    /// slot, 15 barrel loaders, one test item with neither.
    /// </summary>
    [SkippableFact]
    public void OnTheInstalledDatabaseTheRuleSplitsTheWeaponsBySlotAndNeverNamesABarrelLoader()
    {
        Skip.If(RepoFiles.ItemDatabase == null, "real item database required");

        var items = WeaponPoolFixture.LoadTemplates();
        var weapons = items.Values
            .Where(t => t.Type == "Item" && t.Properties?.ReloadMode != null && WeaponPoolFixture.IsWeapon(items, t.Id))
            .ToList();
        Assert.True(weapons.Count >= 150, $"only {weapons.Count} weapons were loaded");

        var withSlot = weapons.Where(t => t.Properties!.Slots?.Any(s => s.Name == "mod_magazine") == true).ToList();
        var barrelLoaders = weapons.Where(t => t.Properties!.ReloadMode == ReloadMode.OnlyBarrel).ToList();
        Assert.True(withSlot.Count >= 140, $"only {withSlot.Count} weapons with a magazine slot");
        Assert.True(barrelLoaders.Count >= 10, $"only {barrelLoaders.Count} barrel loaders");
        Assert.Empty(withSlot.Intersect(barrelLoaders));

        Func<MongoId, TemplateItem?> lookup = items.GetValueOrDefault;
        var wrong = new List<string>();
        foreach (var template in weapons)
        {
            var weapon = Weapon(W1, template.Id);
            int bare = ArenaBotWeaponMagazineCheck.FindWeaponsWithoutMagazine([weapon], Root, lookup).Count;
            int filled = ArenaBotWeaponMagazineCheck.FindWeaponsWithoutMagazine(
                [weapon, Part(M1, W1, "mod_magazine")], Root, lookup).Count;
            int expected = withSlot.Contains(template) ? 1 : 0;
            if (bare != expected || filled != 0)
                wrong.Add($"{template.Name}: bare {bare} (expected {expected}), filled {filled}");
        }

        Assert.True(wrong.Count == 0, string.Join("; ", wrong));

        // The rifle of the incident: an internal magazine in a slot the template does not require.
        var axmc = items[new MongoId("627e14b21713922ded6f2c15")];
        Assert.Equal(ReloadMode.InternalMagazine, axmc.Properties!.ReloadMode);
        Assert.Contains(axmc.Properties.Slots!, s => s.Name == "mod_magazine" && s.Required != true);
        Assert.True(ArenaBotWeaponMagazineCheck.NeedsMagazine(axmc));
    }

    // ------------------------------------------------------------------ the line

    [Fact]
    public void TheLineNamesTheBotTheWeaponTheSlotAndTheRaid()
    {
        var finding = Assert.Single(Find(Weapon(W1, BoltRifle, "SecondPrimaryWeapon")));
        Assert.Equal(
            "[ArenaMode] Bot weapon without a magazine: 'Ninjaweb' (pmcUSEC, level 62) carries weapon_bolt_rifle "
            + "(a00000000000000000000002) in SecondPrimaryWeapon with nothing in its mod_magazine slot. The bot "
            + "generator sent it that way and Arena changes nothing about it; a mod that reads the magazine every "
            + "frame (SAIN) can throw for this bot while it holds the weapon. Arena teamdeathmatch on factory4_day.",
            ArenaBotWeaponMagazineCheck.Describe(finding, "Ninjaweb", "pmcUSEC", 62, "teamdeathmatch", "factory4_day"));
    }

    // ------------------------------------------------------------------ the patch

    [Theory]
    [InlineData("deathmatch", false)]
    [InlineData("gungame", false)]
    [InlineData("tactical", false)]
    [InlineData("zombie", false)]
    [InlineData("teamdeathmatch", false)]
    [InlineData("domination", false)]
    [InlineData("tactical", true)]
    public void EveryLiveArenaRaidNamesTheBotOnceAsAWarning(string mode, bool protectedTeam)
    {
        Start(mode, protectedTeam);
        var bot = Bot(Weapon(W1, BoltRifle));
        string before = Shape(bot);

        ArenaBotWeaponMagazinePatch.Postfix(Session, Details(), bot);

        var line = Assert.Single(_log.Lines);
        Assert.Equal("Warning", line.Level);
        Assert.StartsWith("[ArenaMode] Bot weapon without a magazine: 'Ninjaweb' (pmcUSEC, level 62) carries "
            + "weapon_bolt_rifle (a00000000000000000000002) in FirstPrimaryWeapon ", line.Text);
        Assert.EndsWith($" Arena {mode} on factory4_day.", line.Text);
        // Read only: the bot that leaves is the bot that came.
        Assert.Equal(before, Shape(bot));
    }

    [Fact]
    public void ABotWithItsMagazinesWritesNothing()
    {
        Start();
        ArenaBotWeaponMagazinePatch.Postfix(Session, Details(),
            Bot(Weapon(W1, Rifle), Part(M1, W1, "mod_magazine"), Weapon(W2, DoubleBarrel, "SecondPrimaryWeapon")));
        Assert.Empty(_log.Lines);
        Assert.True(_lookups > 0);
    }

    /// <summary>
    /// Non-negotiable 2: outside the live Arena raid of exactly this session and map the bot is not looked at.
    /// The template lookup is the first thing that reads a weapon, so "never called" is "never looked at".
    /// </summary>
    [Fact]
    public void OutsideTheLiveArenaRaidOfThisSessionAndMapTheBotIsNotLookedAt()
    {
        var bot = Bot(Weapon(W1, BoltRifle));

        // No Arena session at all: an ordinary raid.
        ArenaBotWeaponMagazinePatch.Postfix(Session, Details(), bot);
        // Armed, the raid not started yet.
        string token = ArenaContext.Sessions!.Arm(Session, "factory4_day", "teamdeathmatch", false);
        ArenaBotWeaponMagazinePatch.Postfix(Session, Details(), bot);
        Assert.Equal(ArenaLocalRaidStartDisposition.ArenaStarted,
            ArenaContext.Sessions.ProcessLocalRaidStart(Session, "factory4_day", Protocol.BuildNativeStartIdentity(token)));
        // Another player's request, another map, no map.
        ArenaBotWeaponMagazinePatch.Postfix(OtherSession, Details(), bot);
        ArenaBotWeaponMagazinePatch.Postfix(Session, Details() with { Location = "bigmap" }, bot);
        ArenaBotWeaponMagazinePatch.Postfix(Session, Details() with { Location = null }, bot);
        // A raid whose time is long over (a crashed client leaves its entry behind).
        MakeRaidStale();
        ArenaBotWeaponMagazinePatch.Postfix(Session, Details(), bot);

        Assert.Empty(_log.Lines);
        Assert.Equal(0, _lookups);
    }

    [Fact]
    public void ThePlayersOwnProfileAndAPlayerScavAreNotBots()
    {
        Start();
        var own = Bot(Weapon(W1, BoltRifle));
        own.Id = Session;
        ArenaBotWeaponMagazinePatch.Postfix(Session, Details(), own);
        ArenaBotWeaponMagazinePatch.Postfix(Session, Details() with { IsPlayerScav = true }, Bot(Weapon(W1, BoltRifle)));
        ArenaBotWeaponMagazinePatch.Postfix(Session, Details(), null!);
        ArenaBotWeaponMagazinePatch.Postfix(Session, null!, Bot(Weapon(W1, BoltRifle)));
        Assert.Empty(_log.Lines);
        Assert.Equal(0, _lookups);
    }

    [Fact]
    public void TwoWeaponsOfOneBotAreTwoLines()
    {
        Start();
        ArenaBotWeaponMagazinePatch.Postfix(Session, Details(),
            Bot(Weapon(W1, BoltRifle), Weapon(W2, Pistol, "Holster")));
        Assert.Equal(2, _log.Lines.Count);
        Assert.All(_log.Lines, line => Assert.Equal("Warning", line.Level));
        Assert.Contains(" in FirstPrimaryWeapon ", _log.Lines[0].Text);
        Assert.Contains(" in Holster ", _log.Lines[1].Text);
    }

    /// <summary>A generator that sends every bot that way must not flood the log: 25 Warnings a raid, one line that says so, then Debug.</summary>
    [Fact]
    public void ARaidListsTwentyFiveThenSaysSoOnceAndTheNextRaidStartsAgain()
    {
        Start();
        for (int i = 0; i < 30; i++)
            ArenaBotWeaponMagazinePatch.Postfix(Session, Details(), Bot(Weapon(W1, BoltRifle)));

        var warnings = _log.Lines.Where(l => l.Level == "Warning").ToList();
        Assert.Equal(ArenaBotWeaponMagazineCheck.ReportLimiter.FullLines + 1, warnings.Count);
        Assert.Equal(25, ArenaBotWeaponMagazineCheck.ReportLimiter.FullLines);
        Assert.All(warnings.Take(25), w => Assert.Contains("carries weapon_bolt_rifle", w.Text));
        Assert.Equal("[ArenaMode] Bot weapon without a magazine: 25 listed in this raid; further ones are written at "
            + "Debug only.", warnings[25].Text);
        var debug = _log.Lines.Where(l => l.Level == "Debug").ToList();
        Assert.Equal(5, debug.Count);
        Assert.All(debug, d => Assert.Contains("carries weapon_bolt_rifle", d.Text));

        // The same player's next raid is a new raid.
        _log.Lines.Clear();
        Start();
        ArenaBotWeaponMagazinePatch.Postfix(Session, Details(), Bot(Weapon(W1, BoltRifle)));
        Assert.Equal("Warning", Assert.Single(_log.Lines).Level);
    }

    /// <summary>
    /// Several profiles can have a live Arena raid on one server, and their bots are generated in turns: each
    /// raid keeps its own count, and only the last raids are remembered.
    /// </summary>
    [Fact]
    public void RaidsAreCountedApartAndOnlyTheLastOnesAreRemembered()
    {
        var limiter = new ArenaBotWeaponMagazineCheck.ReportLimiter();
        for (int i = 1; i <= 30; i++)
        {
            Assert.Equal(i, limiter.Next("a"));
            Assert.Equal(i, limiter.Next("b"));
        }

        // "a" is the oldest: it is forgotten when one raid more than are kept has been seen, "b" is not yet.
        Assert.Equal(8, ArenaBotWeaponMagazineCheck.ReportLimiter.RaidsKept);
        for (int i = 0; i < ArenaBotWeaponMagazineCheck.ReportLimiter.RaidsKept - 1; i++)
            Assert.Equal(1, limiter.Next("later-" + i));
        Assert.Equal(31, limiter.Next("b"));
        Assert.Equal(1, limiter.Next("a"));

        // A raid without a key is one raid too.
        var unnamed = new ArenaBotWeaponMagazineCheck.ReportLimiter();
        Assert.Equal(1, unnamed.Next(null));
        Assert.Equal(2, unnamed.Next(null));
        Assert.Equal(1, unnamed.Next("a"));
    }

    /// <summary>A log sink that throws must not cost the bot: neither the report nor the failure line may escape.</summary>
    [Fact]
    public void ALoggerThatThrowsCostsNoBot()
    {
        Start();
        ArenaContext.Logger = DispatchProxy.Create<ISptLogger<PatchManager>, ThrowingLogger>();
        var bot = Bot(Weapon(W1, BoltRifle));
        string before = Shape(bot);

        ArenaBotWeaponMagazinePatch.Postfix(Session, Details(), bot);
        ArenaBotWeaponMagazinePatch.Postfix(Session, Details(), bot);

        Assert.Equal(before, Shape(bot));
    }

    public class ThrowingLogger : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => throw new InvalidOperationException("log sink");
    }

    [Fact]
    public void AFailureCostsOneWarningPerServerStartAndNoBot()
    {
        Start();
        ArenaContext.FindTemplate = _ => throw new InvalidOperationException("table gone");
        var bot = Bot(Weapon(W1, BoltRifle));
        string before = Shape(bot);

        ArenaBotWeaponMagazinePatch.Postfix(Session, Details(), bot);
        ArenaBotWeaponMagazinePatch.Postfix(Session, Details(), bot);

        var line = Assert.Single(_log.Lines);
        Assert.Equal("Warning", line.Level);
        Assert.Equal("[ArenaMode] Bot weapon magazine check failed; the bot is unchanged and further failures are "
            + "not listed: InvalidOperationException: table gone", line.Text);
        Assert.Equal(before, Shape(bot));
    }

    [Fact]
    public void WithoutATemplateTableNothingIsWritten()
    {
        Start();
        ArenaContext.FindTemplate = null;
        ArenaBotWeaponMagazinePatch.Postfix(Session, Details(), Bot(Weapon(W1, BoltRifle)));
        Assert.Empty(_log.Lines);
    }

    /// <summary>The gate itself: the raid key is one per raid, and the mode is the armed one.</summary>
    [Fact]
    public void TheLiveRaidGateAnswersOnlyForTheExactSessionAndMapAndKeysEachRaid()
    {
        var sessions = ArenaContext.Sessions!;
        Assert.False(sessions.TryGetLiveRaid(Session, "factory4_day", out _, out _));
        Start("domination");
        Assert.True(sessions.TryGetLiveRaid(Session, "factory4_day", out var mode, out var raid));
        Assert.Equal("domination", mode);
        Assert.False(string.IsNullOrEmpty(raid));
        Assert.True(sessions.TryGetLiveRaid(Session, "FACTORY4_DAY", out _, out var again));
        Assert.Equal(raid, again);
        Assert.False(sessions.TryGetLiveRaid(OtherSession, "factory4_day", out _, out _));
        Assert.False(sessions.TryGetLiveRaid(Session, "bigmap", out _, out _));
        Assert.False(sessions.TryGetLiveRaid(Session, "", out _, out _));
        Assert.False(sessions.TryGetLiveRaid(Session, null, out mode, out var none));
        Assert.Null(mode);
        Assert.Null(none);

        Start("tactical", protect: true);
        Assert.True(sessions.TryGetLiveRaid(Session, "factory4_day", out mode, out var next));
        Assert.Equal("tactical", mode);
        Assert.NotEqual(raid, next);

        MakeRaidStale();
        Assert.False(sessions.TryGetLiveRaid(Session, "factory4_day", out _, out _));
    }

    // ------------------------------------------------------------------ helpers

    private static List<ArenaBotWeaponMagazineCheck.Finding> Find(params Item[] items)
    {
        var database = Database();
        return ArenaBotWeaponMagazineCheck.FindWeaponsWithoutMagazine(
            [Part(Root.ToString(), null, null), .. items], Root, database.GetValueOrDefault);
    }

    private static Slot S(string name, bool required = false) => new() { Name = name, Required = required };

    private static TemplateItem T(MongoId id, string name, ReloadMode? reload, params Slot[] slots)
        => new()
        {
            Id = id,
            Name = name,
            Parent = WeaponPoolFixture.WeaponBase,
            Properties = new TemplateItemProperties { ReloadMode = reload, Slots = slots },
        };

    private static Dictionary<MongoId, TemplateItem> Database() => new()
    {
        [Rifle] = T(Rifle, "weapon_rifle", ReloadMode.ExternalMagazine, S("mod_magazine"), S("mod_stock")),
        [BoltRifle] = T(BoltRifle, "weapon_bolt_rifle", ReloadMode.InternalMagazine, S("mod_magazine"), S("mod_charge", true)),
        [DoubleBarrel] = T(DoubleBarrel, "weapon_double_barrel", ReloadMode.OnlyBarrel, S("mod_barrel", true)),
        [Pistol] = T(Pistol, "weapon_pistol", ReloadMode.ExternalMagazine, S("mod_magazine")),
        [Knife] = T(Knife, "knife", null),
        [Slotless] = T(Slotless, "weapon_without_slot", ReloadMode.ExternalMagazine, S("mod_stock")),
        [LauncherWithSlot] = T(LauncherWithSlot, "weapon_barrel_loader_with_slot", ReloadMode.OnlyBarrel, S("mod_magazine")),
        [Magazine] = T(Magazine, "mag", null),
    };

    private static Item Part(string id, string? parent, string? slot)
        => new() { Id = new MongoId(id), Template = Magazine, ParentId = parent, SlotId = slot };

    private static Item Weapon(string id, MongoId template, string slot = "FirstPrimaryWeapon")
        => new() { Id = new MongoId(id), Template = template, ParentId = Root.ToString(), SlotId = slot };

    /// <summary>
    /// Everything of the bot the postfix can reach, as text. System.Text.Json without SPT's converters writes
    /// every MongoId as {"IsEmpty":false}, so a serialized bot would not show a swapped id or template.
    /// </summary>
    private static string Shape(BotBase bot)
        => string.Join("\n", new[]
            {
                $"{bot.Id}|{bot.Info?.Nickname}|{bot.Info?.Level}|{bot.Info?.Side}|{bot.Info?.Settings?.Role}",
                $"{bot.Inventory?.Equipment}|{bot.Inventory?.Items?.Count}",
            }
            .Concat((bot.Inventory?.Items ?? []).Select(i => $"{i.Id}|{i.Template}|{i.ParentId}|{i.SlotId}")));

    private static BotBase Bot(params Item[] items) => new()
    {
        Id = new MongoId("bbbbbbbbbbbbbbbbbbbbbbbb"),
        Info = new Info { Nickname = "Ninjaweb", Level = 62, Side = "Usec", Settings = new BotInfoSettings { Role = "pmcUSEC" } },
        Inventory = new BotBaseInventory { Equipment = Root, Items = [Part(Root.ToString(), null, null), .. items] },
    };

    private static BotGenerationDetails Details() => new()
    {
        IsPmc = true, Role = "pmcUSEC", Side = "Usec", Location = "factory4_day",
    };

    private static void Start(string mode = "teamdeathmatch", bool protect = false)
    {
        // Deathmatch has to say who fights whom; no other mode takes the choice.
        string token = ArenaContext.Sessions!.Arm(Session, "factory4_day", mode, protect,
            deathmatchHostility: mode == "deathmatch" ? "ffa" : null);
        Assert.Equal(ArenaLocalRaidStartDisposition.ArenaStarted,
            ArenaContext.Sessions.ProcessLocalRaidStart(Session, "factory4_day", Protocol.BuildNativeStartIdentity(token)));
    }

    /// <summary>Moves the raid's start back past its deadline (RaidTimeMinutes 1 plus the slack of 15).</summary>
    private static void MakeRaidStale()
    {
        var sessions = ArenaContext.Sessions!;
        var entries = (System.Collections.IDictionary)typeof(ArenaSessionService)
            .GetField("_sessions", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(sessions)!;
        object entry = entries[Session.ToString()]!;
        entry.GetType().GetField("InRaidAtUtc", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
            .SetValue(entry, DateTime.UtcNow.AddMinutes(-17));
    }
}
