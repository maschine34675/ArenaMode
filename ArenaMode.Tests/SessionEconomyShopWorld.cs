using System.Text.Json;
using ArenaMode.Server.SessionEconomy;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Items;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Utils.Cloners;
using SPTarkov.Server.Core.Utils.Json;

namespace ArenaMode.Tests;

/// <summary>
/// The shop builder over a database of the test's choice, with SPT's own services around it: the categories,
/// presets, prices and blacklist are answered by the code the server runs.
/// </summary>
internal sealed class SessionEconomyShopWorld
{
    public required Dictionary<MongoId, TemplateItem> Items { get; init; }
    public required HandbookBase Handbook { get; init; }
    public required Dictionary<MongoId, Preset> Presets { get; init; }
    public required Dictionary<string, string> English { get; init; }
    public HashSet<MongoId> Blacklist { get; init; } = [];
    public Dictionary<MongoId, HandbookPriceOverride> PriceOverrides { get; init; } = [];

    /// <summary>The builder's configured "excludedTemplates".</summary>
    public List<string> Excluded { get; init; } = [];

    /// <summary>The blacklist service of the latest builder.</summary>
    public ItemFilterService? Filter { get; private set; }

    private HandbookHelper? _handbookHelper;

    /// <summary>The one handbook helper of this world, as SPT has one: its price cache outlives a build.</summary>
    public HandbookHelper HandbookHelper => _handbookHelper ??= new HandbookHelper(
        SessionEconomyTestLogger.Create<HandbookHelper>(), Templates(), ItemConfig(), new SPTarkov.Server.Core.Utils.Cloners.FastCloner());

    private TemplateTable? _templates;

    private TemplateTable Templates() => _templates ??= new TemplateTable
    {
        Items = Items, Handbook = Handbook,
        Character = null!, CustomisationStorage = null!, Prestige = null!, Quests = null!,
        RepeatableQuests = null!, Customization = null!, Dialogue = null!,
        Profiles = null!, Prices = null!, DefaultEquipmentPresets = null!, Achievements = null!,
        CustomAchievements = null!, LocationServices = null!,
    };

    private ItemConfig ItemConfig() => new()
    {
        Kind = "spt-item",
        Blacklist = Blacklist,
        LootableItemBlacklist = [],
        RewardItemBlacklist = [],
        RewardItemTypeBlacklist = [],
        BossItems = [],
        HandbookPriceOverride = PriceOverrides,
        CustomItemGlobalPresets = [],
    };

    public ArenaShopBuilder Builder()
    {
        var cloner = new SPTarkov.Server.Core.Utils.Cloners.FastCloner();
        var config = ItemConfig();
        var filter = Filter = new ItemFilterService(config);
        var locales = WeaponPoolFixture.EmptyLocales();
        var english = new GlobalLocaleDictionary();
        foreach (var (key, value) in English)
            english[key] = value;
        locales.Global["en"] = new LazyLoad<GlobalLocaleDictionary>(() => english);
        var localeService = new LocaleService(SessionEconomyTestLogger.Create<LocaleService>(), locales, null!);
        var baseClasses = new ItemBaseClassService(
            SessionEconomyTestLogger.Create<ItemBaseClassService>(), Templates(), null!);
        baseClasses.HydrateItemBaseClassCache(); // as SPT does at start; the cache is keyed by Id, not by key
        var itemHelper = new ItemHelper(SessionEconomyTestLogger.Create<ItemHelper>(), Templates(), null!,
            HandbookHelper, baseClasses, filter, null!, localeService, cloner);
        var presetHelper = new PresetHelper(WeaponPoolFixture.Globals(Presets), itemHelper, cloner);
        return new ArenaShopBuilder(Templates(), presetHelper, itemHelper, HandbookHelper, filter, localeService, cloner);
    }

    public ArenaShopSet Build() => Builder().Build(new ArenaShopRequest(Excluded));

    /// <summary>Everything the builder reads from, as text, to show it wrote none of it.</summary>
    public string Database()
    {
        var options = WeaponPoolFixture.Options();
        return JsonSerializer.Serialize(Items.ToDictionary(x => x.Key.ToString(), x => x.Value), options)
            + JsonSerializer.Serialize(Handbook, options)
            + JsonSerializer.Serialize(Presets.ToDictionary(x => x.Key.ToString(), x => x.Value), options)
            + JsonSerializer.Serialize(English);
    }

    /// <summary>The shops as text: rows, prices, loyalty levels and skips, in the order they were built.</summary>
    public static string Text(ArenaShopSet shops)
    {
        var options = WeaponPoolFixture.Options();
        return JsonSerializer.Serialize(shops.Assorts.ToDictionary(x => x.Key.ToString(), x => x.Value), options)
            + JsonSerializer.Serialize(shops.Skipped.Select(s => $"{s.Template} {s.Reason}"));
    }
}
