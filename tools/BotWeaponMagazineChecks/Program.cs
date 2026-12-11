using System.Text.Json;
using System.Text.Json.Serialization;
using ArenaMode.Server;
using ArenaMode.Server.Patches;
using ArenaMode.Server.Services;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Bots;
using SPTarkov.Server.Core.Utils.Json;

// The two production files this harness compiles (ArenaBotWeaponMagazineCheck.cs, ArenaBotWeaponMagazinePatch.cs)
// are replaced by mutants one at a time (Verify.ps1); every mutant must fail the check it names. A failing check
// prints "FAIL: <name>" and the exit code is 1. The rule also runs over every weapon of the installed database
// (SPT_DATABASE): a missing database is a failure here, never a skip.

namespace ArenaMode.Server
{
    // The patch is compiled without the rest of the server: the statics it reads are stood in for here, with the
    // members it uses. The real gate (ArenaSessionService.TryGetLiveRaid) is covered by the xunit tests only;
    // no mutant runs against it.
    public sealed class HarnessLog
    {
        public readonly List<(string Level, string Text)> Lines = [];
        public bool Throws;
        public void Warning(string text) => Add("Warning", text);
        public void Debug(string text) => Add("Debug", text);

        private void Add(string level, string text)
        {
            if (Throws)
                throw new InvalidOperationException("log sink");
            Lines.Add((level, text));
        }
    }

    public static class ArenaContext
    {
        public static ArenaMode.Server.Services.ArenaSessionService? Sessions { get; set; }
        public static Func<MongoId, TemplateItem?>? FindTemplate { get; set; }
        public static HarnessLog? Logger { get; set; }
    }
}

namespace ArenaMode.Server.Services
{
    /// <summary>Answers like the real gate: only for the one live raid it was told about.</summary>
    public sealed class ArenaSessionService
    {
        public MongoId LiveSession;
        public string? LiveMap;
        public string? Mode;
        public string? Raid;
        public int Asked;

        internal bool TryGetLiveRaid(MongoId sessionId, string? location, out string? mode, out string? raid)
        {
            Asked++;
            mode = null;
            raid = null;
            if (LiveMap == null || sessionId != LiveSession || !string.Equals(LiveMap, location, StringComparison.OrdinalIgnoreCase))
                return false;
            mode = Mode;
            raid = Raid;
            return true;
        }
    }
}

internal static class Program
{
    private static int _failures;

    private static void Check(string name, bool ok, string detail = "")
    {
        if (ok)
            return;
        _failures++;
        Console.WriteLine($"FAIL: {name}{(detail.Length > 0 ? " (" + detail + ")" : "")}");
    }

    /// <summary>A check that cannot be evaluated because the code under test threw is a failed check, named.</summary>
    private static void Check(string name, Func<bool> test)
    {
        try
        {
            Check(name, test());
        }
        catch (Exception ex)
        {
            Check(name, false, "threw " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    // ------------------------------------------------------------------- hand-made database and bots

    private static readonly MongoId WeaponBase = new("5422acb9af1c889c16000029");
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

    private const string W1 = "111111111111111111111111", W2 = "222222222222222222222222", M1 = "444444444444444444444444";

    private static Slot S(string name, bool required = false) => new() { Name = name, Required = required };

    private static TemplateItem T(MongoId id, string name, ReloadMode? reload, params Slot[] slots) => new()
    {
        Id = id,
        Name = name,
        Parent = WeaponBase,
        Properties = new TemplateItemProperties { ReloadMode = reload, Slots = slots },
    };

    private static readonly Dictionary<MongoId, TemplateItem> Small = new()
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

    private static List<ArenaBotWeaponMagazineCheck.Finding> Find(params Item?[] items)
        => ArenaBotWeaponMagazineCheck.FindWeaponsWithoutMagazine(
            [Part(Root.ToString(), null, null), .. items], Root, Small.GetValueOrDefault);

    private static void RuleChecks()
    {
        Check("weapon with its magazine not found", () => Find(Weapon(W1, Rifle), Part(M1, W1, "mod_magazine")).Count == 0);
        Check("empty magazine slot found", () => Find(Weapon(W1, Rifle), Part(M1, W1, "mod_stock")) is [{ Slot: "FirstPrimaryWeapon" } f]
            && f.Template.Id == Rifle && f.Weapon.Id.ToString() == W1);
        Check("internal magazine not exempt", () => Find(Weapon(W1, BoltRifle)).Count == 1
            && Find(Weapon(W1, BoltRifle), Part(M1, W1, "mod_magazine")).Count == 0);
        Check("barrel loader needs no magazine", () => Find(Weapon(W1, DoubleBarrel)).Count == 0 && Find(Weapon(W1, LauncherWithSlot)).Count == 0);
        Check("weapon without a magazine slot not reported", () => Find(Weapon(W1, Slotless)).Count == 0 && Find(Weapon(W1, Knife)).Count == 0);
        Check("holster checked", () => Find(Weapon(W1, Pistol, "Holster")) is [{ Slot: "Holster" }]);
        Check("second primary checked", () => Find(Weapon(W1, Rifle, "SecondPrimaryWeapon")) is [{ Slot: "SecondPrimaryWeapon" }]);
        Check("scabbard not checked", () => Find(Weapon(W1, Rifle, "Scabbard")).Count == 0);
        Check("weapon carried as loot not checked", () =>
            Find(Part(W2, Root.ToString(), "Backpack"), Part(W1, W2, "FirstPrimaryWeapon") with { Template = Rifle }).Count == 0);
        Check("magazine of another weapon does not count", () =>
            Find(Weapon(W1, Rifle), Weapon(W2, Rifle, "SecondPrimaryWeapon"), Part(M1, W2, "mod_magazine")) is [var f] && f.Weapon.Id.ToString() == W1);
        Check("magazine slot id is exact", () => Find(Weapon(W1, Rifle), Part(M1, W1, "MOD_MAGAZINE")).Count == 1);
        Check("weapon slot id is exact", () => Find(Weapon(W1, Rifle, "firstprimaryweapon")).Count == 0);
        // A MongoId prints in lower case; the parent id of a child is text and can come in either case.
        Check("magazine parent id compares without case", () =>
            Find(Weapon("ABCDEFABCDEFABCDEFABCDEF", Rifle), Part(M1, "ABCDEFABCDEFABCDEFABCDEF", "mod_magazine")).Count == 0
            && Find(Weapon("ABCDEFABCDEFABCDEFABCDEF", Rifle), Part(M1, "abcdefabcdefabcdefabcdef", "mod_magazine")).Count == 0);
        Check("equipment root id compares without case", () =>
            Find(Weapon(W1, Rifle) with { ParentId = Root.ToString().ToUpperInvariant() }).Count == 1);
        Check("null element tolerated", () => Find(null, Weapon(W1, Rifle), null).Count == 1);
        Check("unknown template finds nothing", () => Find(Weapon(W1, Unknown)).Count == 0);
        Check("unreadable input finds nothing", () =>
            ArenaBotWeaponMagazineCheck.FindWeaponsWithoutMagazine(null, Root, Small.GetValueOrDefault).Count == 0
            && ArenaBotWeaponMagazineCheck.FindWeaponsWithoutMagazine([Weapon(W1, Rifle)], null, Small.GetValueOrDefault).Count == 0
            && ArenaBotWeaponMagazineCheck.FindWeaponsWithoutMagazine([Weapon(W1, Rifle)], default(MongoId), Small.GetValueOrDefault).Count == 0);
        Check("every weapon without a magazine found in list order", () =>
            Find(Weapon(W2, Pistol, "Holster"), Weapon(W1, Rifle)).Select(f => f.Slot).SequenceEqual(["Holster", "FirstPrimaryWeapon"]));
        Check("line names bot weapon slot and raid", () =>
            ArenaBotWeaponMagazineCheck.Describe(Find(Weapon(W1, BoltRifle, "SecondPrimaryWeapon"))[0], "Ninjaweb", "pmcUSEC", 62, "teamdeathmatch", "factory4_day")
            == "[ArenaMode] Bot weapon without a magazine: 'Ninjaweb' (pmcUSEC, level 62) carries weapon_bolt_rifle "
            + "(a00000000000000000000002) in SecondPrimaryWeapon with nothing in its mod_magazine slot. The bot "
            + "generator sent it that way and Arena changes nothing about it; a mod that reads the magazine every "
            + "frame (SAIN) can throw for this bot while it holds the weapon. Arena teamdeathmatch on factory4_day.");
    }

    // ------------------------------------------------------------------- the patch

    private static int _lookups;
    private static HarnessLog _log = new();
    private static ArenaSessionService _sessions = new();

    private static void Reset(bool live = true)
    {
        _lookups = 0;
        _log = new HarnessLog();
        _sessions = new ArenaSessionService { Mode = "teamdeathmatch", Raid = "raid-1" };
        if (live)
        {
            _sessions.LiveSession = Session;
            _sessions.LiveMap = "factory4_day";
        }

        ArenaContext.Sessions = _sessions;
        ArenaContext.Logger = _log;
        ArenaContext.FindTemplate = id =>
        {
            _lookups++;
            return Small.GetValueOrDefault(id);
        };
        ArenaBotWeaponMagazinePatch.ResetForTests();
    }

    private static BotBase Bot(params Item[] items) => new()
    {
        Id = new MongoId("bbbbbbbbbbbbbbbbbbbbbbbb"),
        Info = new Info { Nickname = "Ninjaweb", Level = 62, Side = "Usec", Settings = new BotInfoSettings { Role = "pmcUSEC" } },
        Inventory = new BotBaseInventory { Equipment = Root, Items = [Part(Root.ToString(), null, null), .. items] },
    };

    // Everything of the bot the postfix can reach, as text. System.Text.Json without SPT's converters writes every
    // MongoId as {"IsEmpty":false}, so a serialized bot would not show a swapped id or template.
    private static string Shape(BotBase bot)
        => string.Join("\n", new[]
            {
                $"{bot.Id}|{bot.Info?.Nickname}|{bot.Info?.Level}|{bot.Info?.Side}|{bot.Info?.Settings?.Role}",
                $"{bot.Inventory?.Equipment}|{bot.Inventory?.Items?.Count}",
            }
            .Concat((bot.Inventory?.Items ?? []).Select(i => $"{i.Id}|{i.Template}|{i.ParentId}|{i.SlotId}")));

    private static BotGenerationDetails Details() => new() { IsPmc = true, Role = "detailsRole", Side = "Usec", Location = "factory4_day" };

    private static int Count(string level) => _log.Lines.Count(l => l.Level == level);

    private static void PatchChecks()
    {
        Check("live raid names the bot once as a Warning", () =>
        {
            Reset();
            ArenaBotWeaponMagazinePatch.Postfix(Session, Details(), Bot(Weapon(W1, BoltRifle)));
            return _log.Lines is [{ Level: "Warning" } line]
                   && line.Text.StartsWith("[ArenaMode] Bot weapon without a magazine: 'Ninjaweb' (pmcUSEC, level 62) carries weapon_bolt_rifle (a00000000000000000000002) in FirstPrimaryWeapon ", StringComparison.Ordinal)
                   && line.Text.EndsWith(" Arena teamdeathmatch on factory4_day.", StringComparison.Ordinal);
        });
        Check("the bot that leaves is the bot that came", () =>
        {
            Reset();
            var bot = Bot(Weapon(W1, BoltRifle), Weapon(W2, Pistol, "Holster"));
            string before = Shape(bot);
            ArenaBotWeaponMagazinePatch.Postfix(Session, Details(), bot);
            return before == Shape(bot) && _log.Lines.Count == 2;
        });
        Check("bot with its magazines writes nothing", () =>
        {
            Reset();
            ArenaBotWeaponMagazinePatch.Postfix(Session, Details(), Bot(Weapon(W1, Rifle), Part(M1, W1, "mod_magazine")));
            return _log.Lines.Count == 0 && _lookups == 1;
        });
        Check("role falls back to the request", () =>
        {
            Reset();
            var bot = Bot(Weapon(W1, BoltRifle));
            bot.Info!.Settings = null;
            ArenaBotWeaponMagazinePatch.Postfix(Session, Details(), bot);
            return _log.Lines is [var line] && line.Text.Contains("'Ninjaweb' (detailsRole, level 62)", StringComparison.Ordinal);
        });
        Check("outside the live raid the bot is not looked at", () =>
        {
            Reset(live: false);
            var bot = Bot(Weapon(W1, BoltRifle));
            ArenaBotWeaponMagazinePatch.Postfix(Session, Details(), bot);
            _sessions.LiveSession = Session;
            _sessions.LiveMap = "factory4_day";
            ArenaBotWeaponMagazinePatch.Postfix(OtherSession, Details(), bot);
            ArenaBotWeaponMagazinePatch.Postfix(Session, Details() with { Location = "bigmap" }, bot);
            ArenaBotWeaponMagazinePatch.Postfix(Session, Details() with { Location = null }, bot);
            return _log.Lines.Count == 0 && _lookups == 0 && _sessions.Asked == 4;
        });
        Check("without a session service nothing is looked at", () =>
        {
            Reset();
            ArenaContext.Sessions = null;
            ArenaBotWeaponMagazinePatch.Postfix(Session, Details(), Bot(Weapon(W1, BoltRifle)));
            return _log.Lines.Count == 0 && _lookups == 0;
        });
        Check("the player's own profile is not a bot", () =>
        {
            Reset();
            var own = Bot(Weapon(W1, BoltRifle));
            own.Id = Session;
            ArenaBotWeaponMagazinePatch.Postfix(Session, Details(), own);
            return _log.Lines.Count == 0 && _lookups == 0;
        });
        Check("a player scav is not a bot", () =>
        {
            Reset();
            ArenaBotWeaponMagazinePatch.Postfix(Session, Details() with { IsPlayerScav = true }, Bot(Weapon(W1, BoltRifle)));
            return _log.Lines.Count == 0 && _lookups == 0;
        });
        Check("null bot and null request are tolerated", () =>
        {
            Reset();
            ArenaBotWeaponMagazinePatch.Postfix(Session, Details(), null!);
            ArenaBotWeaponMagazinePatch.Postfix(Session, null!, Bot(Weapon(W1, BoltRifle)));
            return _log.Lines.Count == 0;
        });
        Check("two weapons of one bot are two lines", () =>
        {
            Reset();
            ArenaBotWeaponMagazinePatch.Postfix(Session, Details(), Bot(Weapon(W1, BoltRifle), Weapon(W2, Pistol, "Holster")));
            return _log.Lines.Count == 2 && Count("Warning") == 2
                   && _log.Lines[0].Text.Contains(" in FirstPrimaryWeapon ", StringComparison.Ordinal)
                   && _log.Lines[1].Text.Contains(" in Holster ", StringComparison.Ordinal);
        });

        Reset();
        for (int i = 0; i < 30; i++)
            ArenaBotWeaponMagazinePatch.Postfix(Session, Details(), Bot(Weapon(W1, BoltRifle)));
        var warnings = _log.Lines.Where(l => l.Level == "Warning").Select(l => l.Text).ToList();
        Check("a raid lists twenty-five as Warnings", warnings.Count(w => w.Contains("carries weapon_bolt_rifle", StringComparison.Ordinal)) == 25,
            $"{warnings.Count} warnings");
        Check("the overflow is said once", warnings.Count(w => w == "[ArenaMode] Bot weapon without a magazine: 25 listed in this raid; further ones are written at Debug only.") == 1
            && warnings.Count == 26 && warnings[25].Contains("25 listed in this raid", StringComparison.Ordinal), $"{warnings.Count} warnings");
        Check("later ones are written at Debug", _log.Lines.Count(l => l.Level == "Debug" && l.Text.Contains("carries weapon_bolt_rifle", StringComparison.Ordinal)) == 5,
            $"{Count("Debug")} debug lines");
        _log.Lines.Clear();
        _sessions.Raid = "raid-2";
        ArenaBotWeaponMagazinePatch.Postfix(Session, Details(), Bot(Weapon(W1, BoltRifle)));
        Check("the next raid starts again", _log.Lines is [{ Level: "Warning" }], $"{_log.Lines.Count} lines");

        // Several profiles can have a live raid on one server; their bots are generated in turns.
        Reset();
        for (int i = 0; i < 30; i++)
        {
            _sessions.Raid = "raid-a";
            ArenaBotWeaponMagazinePatch.Postfix(Session, Details(), Bot(Weapon(W1, BoltRifle)));
            _sessions.Raid = "raid-b";
            ArenaBotWeaponMagazinePatch.Postfix(Session, Details(), Bot(Weapon(W1, BoltRifle)));
        }

        Check("two raids at once are counted apart", Count("Warning") == 52 && Count("Debug") == 10,
            $"{Count("Warning")} warnings, {Count("Debug")} debug lines");
        Check("old raids are forgotten", () =>
        {
            var limiter = new ArenaBotWeaponMagazineCheck.ReportLimiter();
            limiter.Next("first");
            limiter.Next("first");
            for (int i = 0; i < ArenaBotWeaponMagazineCheck.ReportLimiter.RaidsKept; i++)
                limiter.Next("later-" + i);
            return limiter.Next("first") == 1 && limiter.Next("later-" + (ArenaBotWeaponMagazineCheck.ReportLimiter.RaidsKept - 1)) == 2;
        });

        Check("a failure costs one Warning and no bot", () =>
        {
            Reset();
            ArenaContext.FindTemplate = _ => throw new InvalidOperationException("table gone");
            var bot = Bot(Weapon(W1, BoltRifle));
            string before = Shape(bot);
            ArenaBotWeaponMagazinePatch.Postfix(Session, Details(), bot);
            ArenaBotWeaponMagazinePatch.Postfix(Session, Details(), bot);
            return _log.Lines is [{ Level: "Warning" } line]
                   && line.Text == "[ArenaMode] Bot weapon magazine check failed; the bot is unchanged and further failures are not listed: InvalidOperationException: table gone"
                   && before == Shape(bot);
        });
        Check("a logger that throws costs no bot", () =>
        {
            Reset();
            _log.Throws = true;
            var bot = Bot(Weapon(W1, BoltRifle));
            string before = Shape(bot);
            ArenaBotWeaponMagazinePatch.Postfix(Session, Details(), bot);
            ArenaBotWeaponMagazinePatch.Postfix(Session, Details(), bot);
            return before == Shape(bot);
        });
        Check("without a template table nothing is written", () =>
        {
            Reset();
            ArenaContext.FindTemplate = null;
            ArenaBotWeaponMagazinePatch.Postfix(Session, Details(), Bot(Weapon(W1, BoltRifle)));
            return _log.Lines.Count == 0;
        });
    }

    // ------------------------------------------------------------------- the installed database

    private static bool IsWeapon(Dictionary<MongoId, TemplateItem> items, MongoId template)
    {
        var node = template;
        for (int depth = 0; depth < 12; depth++)
        {
            if (!items.TryGetValue(node, out var item))
                return false;
            if (item.Parent == WeaponBase)
                return true;
            node = item.Parent;
        }

        return false;
    }

    private static void DatabaseChecks(string database)
    {
        var options = new JsonSerializerOptions { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
        foreach (var converter in new SptJsonConverterRegistrator().GetJsonConverters())
            options.Converters.Add(converter);
        var typed = JsonSerializer.Deserialize<Dictionary<string, TemplateItem>>(
            File.ReadAllText(System.IO.Path.Combine(database, "templates", "items.json")), options)!;
        var items = typed.ToDictionary(x => new MongoId(x.Key), x => x.Value);

        // Items only: the category nodes above the weapons carry a ReloadMode too and are never carried.
        var weapons = items.Values.Where(t => t.Type == "Item" && t.Properties?.ReloadMode != null && IsWeapon(items, t.Id)).ToList();
        var withSlot = weapons.Where(t => t.Properties!.Slots?.Any(s => s.Name == "mod_magazine") == true).ToList();
        var barrelLoaders = weapons.Where(t => t.Properties!.ReloadMode == ReloadMode.OnlyBarrel).ToList();
        // Floors: a half-read database must not pass. Measured on SPT 4.1: 164 weapons, 148 with the slot, 15 barrel loaders.
        Check("installed database holds the weapons", weapons.Count >= 150 && withSlot.Count >= 140 && barrelLoaders.Count >= 10,
            $"{weapons.Count} weapons, {withSlot.Count} with a magazine slot, {barrelLoaders.Count} barrel loaders");
        Check("no installed barrel loader has a magazine slot", !withSlot.Intersect(barrelLoaders).Any());

        var bareWrong = new List<string>();
        var filledWrong = new List<string>();
        foreach (var template in weapons)
        {
            var weapon = Weapon(W1, template.Id);
            int bare = ArenaBotWeaponMagazineCheck.FindWeaponsWithoutMagazine([weapon], Root, items.GetValueOrDefault).Count;
            int filled = ArenaBotWeaponMagazineCheck.FindWeaponsWithoutMagazine([weapon, Part(M1, W1, "mod_magazine")], Root, items.GetValueOrDefault).Count;
            if (bare != (withSlot.Contains(template) ? 1 : 0))
                bareWrong.Add(template.Name ?? template.Id.ToString());
            if (filled != 0)
                filledWrong.Add(template.Name ?? template.Id.ToString());
        }

        Check("installed weapons without a magazine are named exactly when they have the slot", bareWrong.Count == 0, string.Join(", ", bareWrong.Take(8)));
        Check("no installed weapon with a magazine is named", filledWrong.Count == 0, string.Join(", ", filledWrong.Take(8)));
        Check("the rifle of the incident needs a magazine", () =>
            items.TryGetValue(new MongoId("627e14b21713922ded6f2c15"), out var axmc)
            && axmc.Properties!.ReloadMode == ReloadMode.InternalMagazine
            && axmc.Properties.Slots!.Any(s => s.Name == "mod_magazine" && s.Required != true)
            && ArenaBotWeaponMagazineCheck.NeedsMagazine(axmc));
    }

    private static int Main()
    {
        RuleChecks();
        PatchChecks();

        var database = Environment.GetEnvironmentVariable("SPT_DATABASE");
        if (string.IsNullOrEmpty(database) || !File.Exists(System.IO.Path.Combine(database, "templates", "items.json")))
            Check("SPT_DATABASE names the installed database (a skip is not a pass)", false, database ?? "unset");
        else
            DatabaseChecks(database);

        if (_failures == 0)
            Console.WriteLine("ARENA_BOT_WEAPON_MAGAZINE_PRODUCTION_PASSED");
        return _failures == 0 ? 0 : 1;
    }
}
