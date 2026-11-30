using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using ArenaMode.Server;
using ArenaMode.Server.Services;
using ArenaMode.Shared;
using HarmonyLib;

namespace ArenaMode.Tests;

/// <summary>
/// Stands in for a map pack (BEAQO 1.1.0, GUID com.sankese.CWMapPort): a Harmony postfix on
/// ArenaMapCatalog.CanonicalOptionalMapId that answers the given ids as optional maps, exactly the
/// way BEAQO's client and server postfixes do. Dispose removes it again.
/// </summary>
internal sealed class ExternalMapPackStandIn : IDisposable
{
    private static HashSet<string> _ids = new(StringComparer.OrdinalIgnoreCase);
    private readonly Harmony _harmony = new("tests.external-map-pack." + Guid.NewGuid().ToString("N"));

    public ExternalMapPackStandIn(params string[] ids)
    {
        _ids = new HashSet<string>(ids, StringComparer.OrdinalIgnoreCase);
        _harmony.Patch(ExternalMapPackContractTests.CanonicalMethod(),
            postfix: new HarmonyMethod(typeof(ExternalMapPackStandIn).GetMethod(nameof(Postfix),
                BindingFlags.Static | BindingFlags.NonPublic)!));
    }

    // Same shape as BEAQO's: the parameter is bound by its name, the result by __result.
    private static void Postfix(string locationId, ref string __result)
    {
        if (string.IsNullOrEmpty(__result) && locationId != null && _ids.TryGetValue(locationId.Trim(), out var key))
            __result = key.ToLowerInvariant();
    }

    public void Dispose()
    {
        _harmony.UnpatchSelf();
        _ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }
}

/// <summary>
/// ArenaMode whitelists BEAQO, a third-party and unmaintained map pack that reaches into ArenaMode by
/// Harmony and reflection. This class pins every ArenaMode member BEAQO 1.1.0 looks up, so a rename or
/// a signature change fails HERE, with the reason, instead of silently dropping the pack's maps.
/// The member list is docs/reports/2026-11/BEAQO-11-REVIEW-20261130.md and docs/AREA-RULES.md
/// ("External map packs"). Server and shared types are pinned by reflection on the compiled types;
/// client types are not compiled into this project, so their source files are read with narrow,
/// whitespace-tolerant patterns. Do not weaken a pin to make a rename pass: tell the owner, who decides
/// whether the pack is still supported.
/// </summary>
[Collection(ArenaContextSerialCollection.Name)]
public sealed class ExternalMapPackContractTests
{
    private const string Why = " (BEAQO, the whitelisted map pack com.sankese.CWMapPort, binds this member: "
        + "docs/AREA-RULES.md, External map packs; renaming it drops the pack's maps without any error)";

    internal static MethodInfo CanonicalMethod() => typeof(ArenaMapCatalog).GetMethod(
        nameof(ArenaMapCatalog.CanonicalOptionalMapId), BindingFlags.Public | BindingFlags.Static, new[] { typeof(string) })!;

    private static readonly Assembly ServerAssembly = typeof(ConfigStore).Assembly;

    // ---- client sources (BEAQO: ArenaModeMapSupport, ArenaModeMapPositionIntegration, ArenaMapList,
    // MapSelectFilter, SelectionMapArtwork, ExfilSignals)

    private static string Client(string relative)
        => File.ReadAllText(Path.Combine(RepoFiles.Root, "ArenaMode.Client", relative)).Replace("\r\n", "\n");

    private static void Declares(string file, string pattern, string what)
        => Assert.True(Regex.IsMatch(Client(file), pattern, RegexOptions.CultureInvariant),
            $"{file} no longer declares {what}.{Why}");

    private static void Namespace(string file, string name)
        => Declares(file, @"(?m)^namespace\s+" + Regex.Escape(name) + @"\s*;", "the namespace " + name);

    [Fact]
    public void ArenaMenuSelectionKeepsTheMembersThePackBinds()
    {
        const string file = "Session/ArenaMenuSelection.cs";
        Namespace(file, "ArenaMode.Session");
        Declares(file, @"\bstatic\s+class\s+ArenaMenuSelection\b", "static class ArenaMode.Session.ArenaMenuSelection");
        // Postfix with `ref bool __result` on the one string overload (AccessTools.Method by argument types).
        Declares(file, @"\bpublic\s+static\s+bool\s+IsMapConfigured\s*\(\s*string\s+\w+\s*\)",
            "public static bool IsMapConfigured(string)");
        // Delegate.CreateDelegate to Func<RaidSettings, bool>: static, bool, one RaidSettings parameter.
        Declares(file, @"\bpublic\s+static\s+bool\s+IsSelectedFor\s*\(\s*RaidSettings\s+\w+\s*\)",
            "public static bool IsSelectedFor(RaidSettings)");
        // AccessTools.PropertyGetter(type, "IsSelected") invoked without an instance.
        Declares(file, @"\bpublic\s+static\s+bool\s+IsSelected\s*\{\s*get\s*;",
            "a static bool property IsSelected with a public getter");
        Assert.Single(Regex.Matches(Client(file), @"\bbool\s+IsMapConfigured\s*\("));
        Assert.Single(Regex.Matches(Client(file), @"\bbool\s+IsSelectedFor\s*\("));
    }

    [Fact]
    public void SettingsKeepsMapsAndIsArenaMap()
    {
        const string file = "Config/Settings.cs";
        Namespace(file, "ArenaMode.Config");
        Declares(file, @"\bpublic\s+static\s+class\s+Settings\b", "public static class ArenaMode.Config.Settings");
        // GetProperty("Maps", Public | Static) .GetValue(null) as ConfigEntry<string>: a property, public, static.
        Declares(file, @"\bpublic\s+static\s+ConfigEntry<string>\s+Maps\s*\{\s*get\s*;",
            "public static ConfigEntry<string> Maps { get; }");
        // AccessTools.Method(type, "IsArenaMap", [string]) invoked with a null instance.
        Declares(file, @"\bpublic\s+static\s+bool\s+IsArenaMap\s*\(\s*string\s+\w+\s*\)",
            "public static bool IsArenaMap(string)");
    }

    [Fact]
    public void ArenaClientConfigKeepsIsMapEnabledOnServer()
    {
        const string file = "Session/ArenaClientConfig.cs";
        Namespace(file, "ArenaMode.Session");
        Declares(file, @"\bpublic\s+static\s+class\s+ArenaClientConfig\b", "public static class ArenaClientConfig");
        Declares(file, @"\bpublic\s+static\s+bool\s+IsMapEnabledOnServer\s*\(\s*string\s+\w+\s*\)",
            "public static bool IsMapEnabledOnServer(string)");
    }

    [Fact]
    public void ParticipantSettingsKeepEntriesAndFile()
    {
        const string file = "Config/ArenaParticipantSettings.cs";
        Namespace(file, "ArenaMode.Config");
        Declares(file, @"\bstatic\s+class\s+ArenaParticipantSettings\b", "static class ArenaMode.Config.ArenaParticipantSettings");
        // AccessTools.Field(type, "Entries").GetValue(null) as IDictionary: a static Dictionary field.
        Declares(file, @"\bstatic\s+(?:readonly\s+)?Dictionary<\s*string\s*,\s*ConfigEntry<int>\s*>\s+Entries\b",
            "a static Dictionary<string, ConfigEntry<int>> field Entries");
        // AccessTools.Field(type, "_file").GetValue(null) as ConfigFile.
        Declares(file, @"\bstatic\s+ConfigFile\s+_file\b", "a static ConfigFile field _file");
    }

    [Fact]
    public void PortedMapPresentationKeepsCreateTargetAndRefresh()
    {
        const string file = "Session/ArenaPortedMapPresentation.cs";
        Namespace(file, "ArenaMode.Session");
        Declares(file, @"\bclass\s+ArenaPortedMapPresentation\b", "class ArenaMode.Session.ArenaPortedMapPresentation");
        // DeclaredMethod("Create"): one declaration, static, returning the type, five parameters of which
        // the first is string and the second RectTransform.
        Declares(file, @"\bstatic\s+ArenaPortedMapPresentation\s+Create\s*\(\s*string\s+\w+\s*,\s*RectTransform\s+\w+\s*,"
            + @"[^,()]+,[^,()]+,[^,()]+\)", "static ArenaPortedMapPresentation Create(string, RectTransform, x, x, x)");
        Assert.Single(Regex.Matches(Client(file), @"\bArenaPortedMapPresentation\s+Create\s*\("));
        // DeclaredField("_target") of type Vector2, an instance field (SetValue(instance, ...)).
        Declares(file, @"\b(?:private|internal|public)\s+Vector2\s+(?:\w+\s*,\s*)*_target\s*(?:,|;)",
            "an instance field Vector2 _target");
        // DeclaredMethod("Refresh", no parameters), invoked on the instance.
        Declares(file, @"\b(?:private|internal|public)\s+void\s+Refresh\s*\(\s*\)", "an instance method void Refresh()");
        Assert.Single(Regex.Matches(Client(file), @"\bvoid\s+Refresh\s*\("));
    }

    [Fact]
    public void LocationSelectionPatchKeepsIsArena()
    {
        const string file = "Session/ArenaLocationSelectionPatch.cs";
        Namespace(file, "ArenaMode.Session");
        Declares(file, @"\bstatic\s+class\s+ArenaLocationSelectionPatch\b", "static class ArenaLocationSelectionPatch");
        // AccessTools.Method(type, "IsArena", [MatchMakerSelectionLocationScreen]) invoked with a null instance.
        Declares(file, @"\b(?:private|internal|public)\s+static\s+bool\s+IsArena\s*\(\s*MatchMakerSelectionLocationScreen\s+\w+\s*\)",
            "static bool IsArena(MatchMakerSelectionLocationScreen)");
    }

    [Fact]
    public void ArenaSessionKeepsIsActiveAndArmedForNextRaid()
    {
        const string file = "Session/ArenaSession.cs";
        Namespace(file, "ArenaMode.Session");
        Declares(file, @"\bpublic\s+static\s+class\s+ArenaSession\b", "public static class ArenaSession");
        // GetProperty(name, Public | Static): public static bool properties with a getter.
        Declares(file, @"\bpublic\s+static\s+bool\s+IsActive\s*\{\s*get\s*;", "public static bool IsActive { get; }");
        Declares(file, @"\bpublic\s+static\s+bool\s+ArmedForNextRaid\s*\{\s*get\s*;", "public static bool ArmedForNextRaid { get; }");
    }

    // ---- shared and server types, by reflection on the compiled assembly (BEAQO: ArenaModeMapSupport,
    // server ArenaModeCompat)

    [Fact]
    public void TheServerAssemblyKeepsTheNameThePackSearchesFor()
        => Assert.True(string.Equals("maschine-ArenaMode.Server", ServerAssembly.GetName().Name, StringComparison.OrdinalIgnoreCase),
            "The server assembly is found by this name." + Why);

    [Fact]
    public void CanonicalOptionalMapIdKeepsItsShapeAndCannotBeInlined()
    {
        var type = ServerAssembly.GetType("ArenaMode.Shared.ArenaMapCatalog", throwOnError: false);
        Assert.NotNull(type);
        var method = Assert.Single(type!.GetMethods(
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance),
            m => m.Name == "CanonicalOptionalMapId");
        Assert.True(method.IsStatic && method.IsPublic, "CanonicalOptionalMapId must stay public static." + Why);
        Assert.Equal(typeof(string), method.ReturnType);
        var parameter = Assert.Single(method.GetParameters());
        Assert.Equal(typeof(string), parameter.ParameterType);
        // BEAQO's postfix declares `string locationId` and Harmony binds it by this name.
        Assert.Equal("locationId", parameter.Name);
        Assert.True((method.GetMethodImplementationFlags() & MethodImplAttributes.NoInlining) != 0,
            "CanonicalOptionalMapId must carry [MethodImpl(MethodImplOptions.NoInlining)]: an inlined copy would never "
            + "see the pack's Harmony postfix." + Why);
    }

    [Fact]
    public void ParticipantPolicyKeepsDefaultTotal()
    {
        var method = ServerAssembly.GetType("ArenaMode.Shared.ArenaParticipantPolicy", throwOnError: false)?
            .GetMethod("DefaultTotal", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance,
                null, new[] { typeof(string), typeof(string) }, null);
        Assert.NotNull(method);
        Assert.True(method!.IsStatic);
        Assert.Equal(typeof(int), method.ReturnType);
        // Invoked as DefaultTotal(key, "deathmatch" | "teamdeathmatch").
        Assert.Equal(10, (int)method.Invoke(null, new object[] { "beaqo_shipment", "deathmatch" })!);
    }

    [Fact]
    public void ConfigStoreKeepsOneStaticReload()
    {
        var store = ServerAssembly.GetType("ArenaMode.Server.Services.ConfigStore", throwOnError: false);
        Assert.NotNull(store);
        // AccessTools.Method(type, "Reload") without argument types: a second overload makes it ambiguous.
        var reload = Assert.Single(store!.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
            | BindingFlags.Static | BindingFlags.Instance), m => m.Name == "Reload");
        Assert.True(reload.IsStatic, "ConfigStore.Reload must stay static." + Why);
    }

    [Fact]
    public void ArenaContextConfigAndMapsStayReachableByReflection()
    {
        var context = ServerAssembly.GetType("ArenaMode.Server.ArenaContext", throwOnError: false);
        Assert.NotNull(context);
        // GetProperty("Config", Public | Static).GetValue(null)
        var config = context!.GetProperty("Config", BindingFlags.Public | BindingFlags.Static);
        Assert.NotNull(config);
        Assert.True(config!.CanRead && config.GetMethod!.IsPublic, "ArenaContext.Config needs a public getter." + Why);
        Assert.Equal(typeof(ArenaModeConfig), config.PropertyType);
        // config.GetType().GetProperty("Maps").GetValue(config) is IDictionary
        var maps = config.PropertyType.GetProperty("Maps");
        Assert.NotNull(maps);
        Assert.True(typeof(IDictionary).IsAssignableFrom(maps!.PropertyType),
            "ArenaModeConfig.Maps must stay an IDictionary." + Why);
        Assert.Equal(new[] { typeof(string), typeof(ArenaMapConfig) }, maps.PropertyType.GetGenericArguments());
        Assert.IsAssignableFrom<IDictionary>(maps.GetValue(new ArenaModeConfig()));
    }

    [Fact]
    public void ArenaMapConfigKeepsTheFourSettablePropertiesAndItsPublicConstructor()
    {
        var type = ServerAssembly.GetType("ArenaMode.Server.ArenaMapConfig", throwOnError: false);
        Assert.NotNull(type);
        // Activator.CreateInstance(type) and GetProperty(name).SetValue(entry, value).
        var entry = Activator.CreateInstance(type!)!;
        foreach (var (name, propertyType, value) in new (string, Type, object)[]
                 {
                     ("SpawnZones", typeof(string), "BotZone_Main"), ("BotMax", typeof(int), 10),
                     ("MaxBotPerZone", typeof(int), 10), ("BurstMinAliveBots", typeof(int), 4),
                 })
        {
            var property = type!.GetProperty(name);
            Assert.NotNull(property);
            Assert.Equal(propertyType, property!.PropertyType);
            Assert.True(property.SetMethod is { IsPublic: true }, $"ArenaMapConfig.{name} needs a public setter." + Why);
            property.SetValue(entry, value);
            Assert.Equal(value, property.GetValue(entry));
        }
    }

    [Fact]
    public void ThePacksInMemoryRouteWorksAgainstTheLiveConfig()
    {
        // What the pack's server half does after ConfigStore.Reload, step by step, by reflection only.
        var previous = ArenaContext.Config;
        try
        {
            ArenaContext.Config = new ArenaModeConfig();
            var context = ServerAssembly.GetType("ArenaMode.Server.ArenaContext")!;
            var config = context.GetProperty("Config", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
            var maps = (IDictionary)config.GetType().GetProperty("Maps")!.GetValue(config)!;
            var mapConfig = ServerAssembly.GetType("ArenaMode.Server.ArenaMapConfig")!;
            Assert.False(maps.Contains("beaqo_shipment"));
            var entry = Activator.CreateInstance(mapConfig)!;
            mapConfig.GetProperty("SpawnZones")!.SetValue(entry, "BotZone_Main");
            mapConfig.GetProperty("BotMax")!.SetValue(entry, 10);
            maps["beaqo_shipment"] = entry;
            Assert.Equal(10, ArenaContext.Config.Maps["beaqo_shipment"].BotMax);
        }
        finally { ArenaContext.Config = previous; }
    }

    // ---- the postfix route itself

    [Fact]
    public void AHarmonyPostfixOnCanonicalOptionalMapIdIsSeenByTheCatalogAndRemovedAgain()
    {
        const string id = "beaqo_contract_probe";
        Assert.Equal(string.Empty, ArenaMapCatalog.CanonicalOptionalMapId(id));
        Assert.False(ArenaMapCatalog.IsOptionalMap(id));
        Assert.False(ArenaMapCatalog.IsSupportedMap(id));
        using (new ExternalMapPackStandIn(id))
        {
            Assert.Equal(id, ArenaMapCatalog.CanonicalOptionalMapId(id));
            Assert.True(ArenaMapCatalog.IsOptionalMap(id));
            Assert.True(ArenaMapCatalog.IsSupportedMap(id));
            Assert.True(ArenaMapCatalog.RequiresModeFilteredView(id));
            // The own-map decision does not go through the patched lookup.
            Assert.False(ArenaMapCatalog.IsOwnMap(id));
            Assert.True(ArenaMapCatalog.IsExternalMap(id));
            Assert.True(ArenaMapCatalog.IsOwnMap(ArenaMapCatalog.YardId));
            Assert.False(ArenaMapCatalog.IsExternalMap(ArenaMapCatalog.YardId));
            // Our own ids and unknown ids answer as before.
            Assert.Equal(ArenaMapCatalog.YardId, ArenaMapCatalog.CanonicalOptionalMapId("ARENA_YARD"));
            Assert.Equal(string.Empty, ArenaMapCatalog.CanonicalOptionalMapId("some_other_map"));
        }
        Assert.Equal(string.Empty, ArenaMapCatalog.CanonicalOptionalMapId(id));
        Assert.False(ArenaMapCatalog.IsOptionalMap(id));
        Assert.False(ArenaMapCatalog.IsSupportedMap(id));
        Assert.False(ArenaMapCatalog.IsExternalMap(id));
    }

    [Fact]
    public void TheOptionalMapPolicyAnswersForTheAddedMapThroughThePatchedLookup()
    {
        const string id = "beaqo_contract_probe";
        var previous = ArenaOptionalMapPolicy.FindLocation;
        try
        {
            ArenaOptionalMapPolicy.FindLocation = _ => null;
            Assert.True(ArenaOptionalMapPolicy.IsAvailable(id)); // not optional without the pack: not this policy's business
            using (new ExternalMapPackStandIn(id))
                Assert.False(ArenaOptionalMapPolicy.IsAvailable(id)); // optional now, and the server has no such location
        }
        finally { ArenaOptionalMapPolicy.FindLocation = previous; }
    }
}
