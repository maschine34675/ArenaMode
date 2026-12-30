[CmdletBinding()]
param([string]$SptRoot = 'D:\SPT41', [string]$Database)
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
# -SptRoot names the installation; without it the runner's SPT_DATABASE counts, and last the default root.
if (-not $Database) {
    $Database = if (-not $PSBoundParameters.ContainsKey('SptRoot') -and $env:SPT_DATABASE) { $env:SPT_DATABASE }
        else { Join-Path $SptRoot 'SPT_Runtime\SPT_Data\database' }
}
$Database = [IO.Path]::GetFullPath($Database)
if (-not (Test-Path -LiteralPath (Join-Path $Database 'templates\items.json'))) { throw "No item database under $Database" }
$env:SPT_DATABASE = $Database
. (Join-Path $repo 'tools/Invoke-ArenaSourceChecks.ps1')
. (Join-Path $repo 'tools/Assert-ArenaTestRun.ps1')

# The harness links the session economy's files and runs them over a hand-made server start and database. Every
# mutant below is a copy of one production file with one rule broken and must fail the check it names. There is
# no mod ProjectReference and no deployment target here.
$economy = Join-Path $repo 'ArenaMode.Server/SessionEconomy'
$gate = Join-Path $economy 'ArenaPrivateSessionGate.cs'
$config = Join-Path $repo 'ArenaMode.Server/ArenaModeConfig.cs'
$settings = Join-Path $economy 'ArenaEarlySettings.cs'
$fence = Join-Path $economy 'ArenaShopsFence.cs'
$fenceStep = Join-Path $economy 'ArenaShopsFenceStep.cs'
$publish = Join-Path $economy 'ArenaShopsPublishStep.cs'
$builder = Join-Path $economy 'ArenaShopBuilder.cs'
$catalog = Join-Path $economy 'ArenaShopCatalog.cs'
$composition = Join-Path $economy 'ArenaShopComposition.cs'
$ranking = Join-Path $economy 'ArenaShopRanking.cs'
$rows = Join-Path $economy 'ArenaShopRows.cs'
$validation = Join-Path $economy 'ArenaShopValidation.cs'
$router = Join-Path $repo 'ArenaMode.Server/Routers/ArenaModeRouter.cs'

# The router cannot be linked whole (it needs every service of the server), so its ping body is cut out of it.
function Write-SessionEconomyPing([string]$RouterPath, [string]$Target) {
    $routerText = [IO.File]::ReadAllText($RouterPath).Replace("`r`n", "`n")
    $signature = 'internal static Dictionary<string, object?> BuildPing('
    $start = $routerText.IndexOf($signature, [StringComparison]::Ordinal)
    if ($start -lt 0 -or $start -ne $routerText.LastIndexOf($signature, [StringComparison]::Ordinal)) {
        throw "Expected exactly one BuildPing in $RouterPath"
    }
    $depth = 0
    $end = -1
    for ($at = $routerText.IndexOf('{', $start); $at -lt $routerText.Length; $at++) {
        if ($routerText[$at] -eq '{') { $depth++ }
        elseif ($routerText[$at] -eq '}') { $depth--; if ($depth -eq 0) { $end = $at; break } }
    }
    if ($end -lt 0) { throw "BuildPing has no end in $RouterPath" }
    $lines = 'using ArenaMode.Server.Compat;', 'using ArenaMode.Server.SessionEconomy;', 'using ArenaMode.Server.Services;',
        'using ArenaMode.Shared;', 'using SPTarkov.Server.Core.Models.Common;', 'namespace ArenaMode.Server.Routers;',
        'internal static partial class ArenaModeRouter', '{', $routerText.Substring($start, $end - $start + 1), '}'
    [IO.File]::WriteAllText($Target, ($lines -join "`n"))
}

$pingFault = {
    param($FaultCopy, $FaultDirectory, $FaultMetadata)
    $generated = Join-Path $FaultDirectory 'BuildPing.cs'
    Write-SessionEconomyPing $FaultCopy $generated
    '-p:PingSource=' + $generated
}

$faults = @(
    # ---- the gate and the switch
    @{ Name='gate-on-the-marker-only'; Path=$gate; Property='GateSource';
       Find="if (owner is null)`n                return null;`n            return new MongoId(owner.Lease.ProfileId);";
       Replace="if (!Services.ArenaServerInstance.IsArenaInstance)`n                return null;`n            return new MongoId(owner?.Lease.ProfileId ?? `"e00000000000000000000001`");";
       Failure='a lone marker does not open the gate' },
    @{ Name='fence-step-without-gate'; Path=$fenceStep; Property='FenceStepSource';
       Find='if (gate.OwnedProfile() is null) return Task.CompletedTask;'; Replace='_ = gate;';
       Failure='a lone marker changes no shop, no Fence size and no profile, and reports nothing' },
    @{ Name='gate-failure-escapes'; Path=$gate; Property='GateSource';
       Find='catch (Exception exception)'; Replace='catch (IOException exception)';
       Failure='a failure while asking for the ownership is a no' },
    @{ Name='default-on'; Path=$config; Property='ConfigSource';
       Find='public bool ArenaShops { get; set; } = false;'; Replace='public bool ArenaShops { get; set; } = true;';
       Failure='the switch is off by default' },
    @{ Name='unreadable-file-turns-on'; Path=$settings; Property='SettingsSource';
       Find='new ArenaSessionEconomyConfig { ArenaShops = false }'; Replace='new ArenaSessionEconomyConfig { ArenaShops = true }';
       Failure='an unreadable file leaves the switch off' },
    @{ Name='switch-line-dropped'; Path=$fenceStep; Property='FenceStepSource';
       Find='if (!settings.Read().SessionEconomy.ArenaShops) return Task.CompletedTask;'; Replace='_ = settings;';
       Failure='with the switch off nothing happens' },
    # ---- Fence
    @{ Name='no-fence-zeroing'; Path=$fence; Property='FenceSource';
       Find='fence.AssortSize = 0;', 'fence.WeaponPresetMinMax = new MinMax<int>(0, 0);', 'fence.EquipmentPresetMinMax = new MinMax<int>(0, 0);',
            'discount.AssortSize = 0;', 'discount.WeaponPresetMinMax = new MinMax<int>(0, 0);', 'discount.EquipmentPresetMinMax = new MinMax<int>(0, 0);';
       Replace='', '', '', '', '', '';
       Failure="an owned session with the switch on sets Fence's sizes to zero" },
    @{ Name='discount-sizes-left-alone'; Path=$fence; Property='FenceSource';
       Find='discount.AssortSize = 0;', 'discount.WeaponPresetMinMax = new MinMax<int>(0, 0);', 'discount.EquipmentPresetMinMax = new MinMax<int>(0, 0);';
       Replace='', '', '';
       Failure="an owned session with the switch on sets Fence's discount sizes to zero" },
    @{ Name='no-fence-restore-on-failure'; Path=$publish; Property='PublishSource';
       Find='var regeneration = fence.Restore();'; Replace='Exception? regeneration = null;';
       Failure="a failed publish puts Fence's sizes back" },
    @{ Name='regenerate-with-base-generator'; Path=$fence; Property='FenceSource';
       Find='(Regenerate ?? fenceService.GenerateFenceAssorts)();';
       Replace='(Regenerate ?? new FenceBaseAssortGenerator().GenerateFenceBaseAssorts)();';
       Failure="Fence's stock is generated again by FenceService, not by the base generator" },
    @{ Name='regenerate-before-sizes-are-back'; Path=$fence; Property='FenceSource';
       Find="PutSizesBack();`n        try`n        {`n            (Regenerate ?? fenceService.GenerateFenceAssorts)();";
       Replace="try`n        {`n            (Regenerate ?? fenceService.GenerateFenceAssorts)();`n            PutSizesBack();";
       Failure="Fence's sizes are back before his stock is generated" },
    # ---- publishing
    @{ Name='publish-without-request'; Path=$publish; Property='PublishSource';
       Find='if (!fence.Requested)'; Replace='if (false)';
       Failure='with the switch off nothing happens' },
    @{ Name='fence-failure-ignored'; Path=$publish; Property='PublishSource';
       Find='if (fence.Failure is { } failure)'; Replace='if (false && fence.Failure is { } failure)';
       Failure='a Fence that could not be emptied stops the publish' },
    @{ Name='assign-before-validation'; Path=$publish; Property='PublishSource';
       Find='if (ArenaShopValidation.Problem(built';
       Replace="foreach (var (id, early) in built.Assorts)`n            if (traders.TryGetValue(id, out var shopTrader)) shopTrader.Assort = early;`n        if (ArenaShopValidation.Problem(built";
       Failure="invalid shops leave every trader's shop as it was" },
    @{ Name='assign-while-looking-up'; Path=$publish; Property='PublishSource';
       Find='.Select(id => (Trader: Find(id), Assort: built.Assorts[id])).ToList();';
       Replace='.Select(id => { var found = Find(id); found.Assort = built.Assorts[id]; return (Trader: found, Assort: built.Assorts[id]); }).ToList();';
       Failure='a missing trader leaves every other shop as it was' },
    @{ Name='quest-assorts-of-the-seven-only'; Path=$publish; Property='PublishSource';
       Find='globals.ItemPresets.Keys, traders.Values)';
       Replace='globals.ItemPresets.Keys, ArenaShopTraders.All.Where(traders.ContainsKey).Select(id => traders[id]))';
       Failure='a QuestAssort row id of a trader that keeps its shop stops the publish' },
    @{ Name='failure-not-reported'; Path=$publish; Property='PublishSource';
       Find='ArenaSessionEconomyOutcome.Shops = ArenaShopsOutcome.Failed;'; Replace='';
       Failure='a failed publish is reported as failed' },
    @{ Name='jaeger-left-locked'; Path=$publish; Property='PublishSource';
       Find='jaeger.Unlocked = true;'; Replace='_ = jaeger.Unlocked;';
       Failure='publishing unlocks Jaeger' },
    # ---- Ref
    @{ Name='ref-top-level-left'; Path=$publish; Property='PublishSource';
       Find='foreach (var level in levels)'; Replace='foreach (var level in levels.Take(3))';
       Failure='every loyalty level of Ref asks for nothing' },
    @{ Name='ref-standing-from-zero'; Path=$publish; Property='PublishSource';
       Find='level.MinStanding = AnyStanding;'; Replace='level.MinStanding = 0;';
       Failure='a negative standing with Ref still gives level 4' },
    @{ Name='ref-left-locked'; Path=$publish; Property='PublishSource';
       Find='entry.Unlocked = true;'; Replace='_ = entry.Unlocked;';
       Failure='Ref is unlocked' },
    @{ Name='ref-quest-locks-kept'; Path=$publish; Property='PublishSource';
       Find='rows.Clear();'; Replace='_ = rows;';
       Failure="Ref's quest locks are gone" },
    @{ Name='ref-coefficients-changed'; Path=$publish; Property='PublishSource';
       Find='level.MinSalesSum = 0;'; Replace="level.MinSalesSum = 0;`n                level.BuyPriceCoefficient = 0;";
       Failure="Ref's stock, prices and coefficients stay" },
    @{ Name='ref-lowers-every-trader'; Path=$publish; Property='PublishSource';
       Find='foreach (var level in levels)';
       Replace='foreach (var level in traders.Values.SelectMany(other => other.Base?.LoyaltyLevels ?? []))';
       Failure="no other trader's requirements or quest locks change" },
    @{ Name='ref-empties-every-quest-assort'; Path=$publish; Property='PublishSource';
       Find='var questLocks = trader!.QuestAssort?.Values.Where(rows => rows is not null).ToList() ?? [];';
       Replace='var questLocks = traders.Values.SelectMany(other => other.QuestAssort?.Values.ToArray() ?? []).ToList();';
       Failure="no other trader's requirements or quest locks change" },
    @{ Name='ref-opened-after-a-failed-publish'; Path=$publish; Property='PublishSource';
       Find='ArenaSessionEconomyOutcome.Shops = ArenaShopsOutcome.Failed;';
       Replace="ArenaSessionEconomyOutcome.Shops = ArenaShopsOutcome.Failed;`n        if (gate.OwnedProfile() is { } owner) OpenRef(owner);";
       Failure='a failed publish leaves Ref as he was' },
    @{ Name='ref-half-open'; Path=$publish; Property='PublishSource';
       Find='if (SessionEntry(profileId, Traders.REF) is not { } entry)';
       Replace="foreach (var early in levels) early.MinLevel = 1;`n            if (SessionEntry(profileId, Traders.REF) is not { } entry)";
       Failure='a Ref without an entry in the profile is left as he was' },
    @{ Name='missing-ref-unreported'; Path=$publish; Property='PublishSource';
       Find='if (levels is null || levels.Any(level => level is null))';
       Replace="if (levels is null) return;`n            if (levels.Any(level => level is null))";
       Failure='a missing Ref leaves the shops active with one Warning' },
    @{ Name='ref-exception-escapes'; Path=$publish; Property='PublishSource';
       Find="catch (Exception exception)`n        {`n            logger.Warning(`"[ArenaMode] Ref stays";
       Replace="catch (IOException exception)`n        {`n            logger.Warning(`"[ArenaMode] Ref stays";
       Failure='an exception while opening Ref costs only Ref' },
    # ---- the validation, one rule each
    @{ Name='missing-shop-accepted'; Path=$validation; Property='ValidationSource';
       Find='return $"missing-shop {traderId}";'; Replace='continue;';
       Failure='the validation refuses a missing shop' },
    @{ Name='empty-shop-accepted'; Path=$validation; Property='ValidationSource';
       Find='if (!shop.Items.Any(IsOffer)) return $"empty-shop {traderId}";'; Replace='';
       Failure='the validation refuses an empty shop' },
    @{ Name='empty-id-accepted'; Path=$validation; Property='ValidationSource';
       Find='if (row.Id.IsEmpty) return $"bad-id in {traderId}";'; Replace='';
       Failure='the validation refuses an empty row id' },
    @{ Name='duplicate-id-accepted'; Path=$validation; Property='ValidationSource';
       Find='if (!seen.Add(row.Id)) return $"duplicate-id {row.Id}";'; Replace='seen.Add(row.Id);';
       Failure='the validation refuses a row id used twice' },
    @{ Name='preset-id-accepted'; Path=$validation; Property='ValidationSource';
       Find='if (presets.Contains(row.Id)) return $"preset-id {row.Id}";'; Replace='';
       Failure='the validation refuses a row id that is a preset id' },
    @{ Name='quest-assort-id-accepted'; Path=$validation; Property='ValidationSource';
       Find='if (questRows.Contains(row.Id)) return $"quest-assort-id {row.Id}";'; Replace='';
       Failure='the validation refuses a row id that is a QuestAssort key' },
    @{ Name='missing-parent-accepted'; Path=$validation; Property='ValidationSource';
       Find='if (!IsOffer(row) && !rows.Contains(row.ParentId ?? "")) return $"missing-parent {row.Id}";'; Replace='';
       Failure='the validation refuses a part without its parent' },
    @{ Name='missing-price-accepted'; Path=$validation; Property='ValidationSource';
       Find='if (IsOffer(row) && !HasPrice(shop, row.Id)) return $"no-price {row.Id}";'; Replace='';
       Failure='the validation refuses an offer without a price' },
    @{ Name='missing-loyalty-level-accepted'; Path=$validation; Property='ValidationSource';
       Find='if (IsOffer(row) && !shop.LoyalLevelItems.ContainsKey(row.Id)) return $"no-loyalty-level {row.Id}";'; Replace='';
       Failure='the validation refuses an offer without a loyalty level' },
    # ---- what is sold
    @{ Name='blacklist-ignored'; Path=$catalog; Property='CatalogSource';
       Find='if (itemFilter.IsItemBlacklisted(template.Id) || itemFilter.GetBlacklistedItems().Contains(template.Id))';
       Replace='if (false)';
       Failure="an item on SPT's blacklist is not sold" },
    @{ Name='later-blacklist-entries-ignored'; Path=$catalog; Property='CatalogSource';
       Find=' || itemFilter.GetBlacklistedItems().Contains(template.Id)'; Replace='';
       Failure='an item a mod added to the configured blacklist is not sold' },
    @{ Name='blacklist-additions-through-spt-ignored'; Path=$catalog; Property='CatalogSource';
       Find='itemFilter.IsItemBlacklisted(template.Id) || '; Replace='';
       Failure="an item blacklisted through SPT's service is not sold" },
    @{ Name='id-mismatch-sold'; Path=$builder; Property='BuilderSource';
       Find='if (template.Id != tpl)'; Replace='if (false)';
       Failure="a copy that kept the other item's id is not offered under it" },
    @{ Name='unsold-copy-logged'; Path=$builder; Property='BuilderSource';
       Find='var section = catalog.Section(template.Id, entry.ParentId);';
       Replace="if (template.Id != tpl)`n            {`n                skipped.Add(new ArenaShopSkip(tpl, `"id-mismatch`"));`n                continue;`n            }`n`n            var section = catalog.Section(template.Id, entry.ParentId);";
       Failure='a copy in a category no shop sells is not logged as skipped' },
    @{ Name='unknown-category-sold'; Path=$catalog; Property='CatalogSource';
       Find=': ArenaShopSection.None;'; Replace=': ArenaShopSection.Tiered;';
       Failure='an item of a category the rules do not name is not sold' },
    @{ Name='armbands-sold'; Path=$catalog; Property='CatalogSource';
       Find='if (itemHelper.IsOfBaseclass(template, BaseClasses.ARM_BAND))'; Replace='if (false)';
       Failure='an armband is not sold' },
    @{ Name='loose-inserts-sold'; Path=$catalog; Property='CatalogSource';
       Find='if (itemHelper.IsOfBaseclass(template, BaseClasses.BUILT_IN_INSERTS))'; Replace='if (false)';
       Failure='a loose built-in insert is not sold' },
    @{ Name='ammo-packs-sold'; Path=$catalog; Property='CatalogSource';
       Find='if (itemHelper.IsOfBaseclass(template, BaseClasses.AMMO_BOX))'; Replace='if (false)';
       Failure='an ammunition pack filed as rounds is not sold' },
    @{ Name='openable-packages-sold'; Path=$catalog; Property='CatalogSource';
       Find='if (itemHelper.IsOfBaseclass(template, BaseClasses.RANDOM_LOOT_CONTAINER))'; Replace='if (false)';
       Failure='an openable package is not sold' },
    @{ Name='keys-sold'; Path=$catalog; Property='CatalogSource';
       Find='if (itemHelper.IsOfBaseclass(template, BaseClasses.KEY))'; Replace='if (false)';
       Failure='a key is not sold' },
    @{ Name='all-special-equipment-sold'; Path=$catalog; Property='CatalogSource';
       Find='if (top == SpecialEquipment && !IsSoldSpecialEquipment(template))'; Replace='if (false)';
       Failure='special equipment of no allowed kind is not sold' },
    @{ Name='allowed-special-kind-dropped'; Path=$catalog; Property='CatalogSource';
       Find='|| itemHelper.IsOfBaseclass(template, BaseClasses.REPAIR_KITS);'; Replace=';';
       Failure='rangefinders, compasses, tripwire kits and repair kits are sold' },
    @{ Name='therapist-in-the-tiers'; Path=$catalog; Property='CatalogSource';
       Find='return ArenaShopSection.Therapist;'; Replace='return ArenaShopSection.Tiered;';
       Failure='medication is sold by Therapist alone' },
    @{ Name='exclusion-set-ignored'; Path=$catalog; Property='CatalogSource';
       Find='if (excluded.Contains(template.Id.ToString()))'; Replace='if (false && excluded.Contains(template.Id.ToString()))';
       Failure='a configured excluded template is not sold' },
    @{ Name='placeholder-name-sold'; Path=$catalog; Property='CatalogSource';
       Find='if (ArenaTemplateExclusions.IsPlaceholderName(name))'; Replace='if (false && ArenaTemplateExclusions.IsPlaceholderName(name))';
       Failure='an item with a placeholder name is not sold' },
    @{ Name='handbook-not-required'; Path=$builder; Property='BuilderSource';
       Find='var entry = handbook.GetValueOrDefault(tpl);';
       Replace='var entry = handbook.GetValueOrDefault(tpl) ?? new HandbookItem { Id = tpl, ParentId = ArenaShopCatalog.Weapons };';
       Failure='the Molotov has no handbook entry and is not sold' },
    @{ Name='empty-prefab-sold'; Path=$catalog; Property='CatalogSource';
       Find='if (string.IsNullOrEmpty(template.Properties?.Prefab?.Path))';
       Replace='if (false && string.IsNullOrEmpty(template.Properties?.Prefab?.Path))';
       Failure='an item without a model is not sold' },
    @{ Name='no-stack-size-sold'; Path=$builder; Property='BuilderSource';
       Find='if (reason is null && template.Properties?.StackMaxSize is not >= 1)';
       Replace='if (false && reason is null && template.Properties?.StackMaxSize is not >= 1)';
       Failure='an item without a stack size is not sold' },
    @{ Name='excluded-part-sold'; Path=$builder; Property='BuilderSource';
       Find='return "part-" + reason;'; Replace='_ = reason;';
       Failure='a preset with an excluded part is not sold' },
    @{ Name='part-outside-handbook-sold'; Path=$builder; Property='BuilderSource';
       Find='if (loose && !handbook.ContainsKey(item.Template))'; Replace='if (false && loose && !handbook.ContainsKey(item.Template))';
       Failure='a preset with a loose part outside the handbook is not sold' },
    @{ Name='part-id-mismatch-sold'; Path=$builder; Property='BuilderSource';
       Find='if (template.Id != item.Template)'; Replace='if (false)';
       Failure="a preset with a part that kept another item's id is not sold" },
    # ---- composition
    @{ Name='plates-kept'; Path=$composition; Property='CompositionSource';
       Find='var removed = gear && isPlateSlot(child.SlotId!);'; Replace='var removed = false && gear && isPlateSlot(child.SlotId!);';
       Failure='armor is sold without its plates' },
    @{ Name='soft-inserts-dropped'; Path=$composition; Property='CompositionSource';
       Find='var removed = gear && isPlateSlot(child.SlotId!);';
       Replace='var removed = gear && (isPlateSlot(child.SlotId!) || child.SlotId!.StartsWith("Soft_armor", StringComparison.Ordinal));';
       Failure='armor keeps its soft inserts' },
    @{ Name='weapon-without-preset-sold'; Path=$composition; Property='CompositionSource';
       Find='if (weapon && preset is null)'; Replace='if (false && weapon && preset is null)';
       Failure='a weapon without a default preset is not sold' },
    @{ Name='gear-needing-parts-sold-bare'; Path=$composition; Property='CompositionSource';
       Find='if (gear && preset is null && NeedsParts(template))'; Replace='if (false && gear && preset is null && NeedsParts(template))';
       Failure='gear that cannot be used bare is not sold without a preset' },
    @{ Name='broken-preset-sold'; Path=$composition; Property='CompositionSource';
       Find='if (ArenaPresetGuard.Problem(preset, items) is { } problem)';
       Replace='if (false && ArenaPresetGuard.Problem(preset, items) is { } problem)';
       Failure='a broken default preset is not sold' },
    @{ Name='broken-default-hides-a-usable-one'; Path=$builder; Property='BuilderSource';
       Find='preset => ArenaPresetGuard.Problem(preset, templateTable.Items) is null) ?? group.First());';
       Replace='preset => true) ?? group.First());';
       Failure='a broken default preset does not hide a usable one' },
    # ---- tiers, prices and rows
    @{ Name='lone-item-at-the-first-trader'; Path=$ranking; Property='RankingSource';
       Find='if (ranked.Count == 1)'; Replace='if (false)';
       Failure='a lone item takes its place in its top category' },
    @{ Name='plates-from-the-first-trader'; Path=$ranking; Property='RankingSource';
       Find='1 + rank * 4 / lesser.Count'; Replace='rank * 5 / lesser.Count';
       Failure='the first trader sells no plate' },
    @{ Name='plates-by-value-alone'; Path=$ranking; Property='RankingSource';
       Find='byClass: true'; Replace='byClass: false';
       Failure='plates rank by class before value' },
    @{ Name='large-group-by-position'; Path=$ranking; Property='RankingSource';
       Find='return rank * TraderCount / count;'; Replace='return Math.Min(TraderCount - 1, rank);';
       Failure='a large group splits into six even shares' },
    @{ Name='loyalty-level-four'; Path=$rows; Property='RowsSource';
       Find='assort.LoyalLevelItems[id] = 1;'; Replace='assort.LoyalLevelItems[id] = 4;';
       Failure='an offer needs loyalty level 1' },
    @{ Name='buy-limit-kept'; Path=$rows; Property='RowsSource';
       Find='BuyRestrictionMax = null,'; Replace='';
       Failure='an offer has no buy limit' },
    @{ Name='rounds-by-penetration-alone'; Path=$builder; Property='BuilderSource';
       Find='var score = ArenaAmmoScore.Of(template.Properties!).Value;';
       Replace='var score = (double)ArenaAmmoScore.Of(template.Properties!).Penetration;';
       Failure='rounds rank by what they do, not by penetration alone' },
    @{ Name='old-small-group-formula'; Path=$ranking; Property='RankingSource';
       Find='if (count >= TraderCount)'; Replace='if (count >= 1)';
       Failure='a small group spreads from the first trader to the last' },
    @{ Name='no-tie-break'; Path=$ranking; Property='RankingSource';
       Find='.ThenBy(offer => offer.Template, StringComparer.Ordinal)'; Replace='';
       Failure='equal values rank by template id, whatever the order of arrival' },
    @{ Name='unusable-price-counted'; Path=$ranking; Property='RankingSource';
       Find='=> price is > 0 && double.IsFinite(price.Value);'; Replace='=> price is not null;';
       Failure='a missing, negative or non-finite price adds nothing' },
    @{ Name='class-six-plates-spread'; Path=$ranking; Property='RankingSource';
       Find='plate.ArmorClass >= 6', 'plate.ArmorClass < 6'; Replace='plate.ArmorClass >= 7', 'plate.ArmorClass < 7';
       Failure='class 6 plates are sold by the last trader' },
    @{ Name='finite-stock'; Path=$rows; Property='RowsSource';
       Find='StackObjectsCount = Stock,'; Replace='StackObjectsCount = 1,';
       Failure='a row is endless stock at 1 rouble' },
    @{ Name='row-id-without-position'; Path=$rows; Property='RowsSource';
       Find='var seed = $"{trader}|{template}|{index}";'; Replace='var seed = $"{trader}|{template}";';
       Failure='row ids are the SHA-1 of trader, template and position' },
    @{ Name='row-id-is-preset-id'; Path=$builder; Property='BuilderSource';
       Find='ArenaShopRows.Add(assorts[trader], trader, offer.Parts);';
       Replace="ArenaShopRows.Add(assorts[trader], trader, offer.Parts);`n            if (presets.GetValueOrDefault(offer.Parts[0].Item.Template) is { } own)`n                assorts[trader].Items[^offer.Parts.Count].Id = own.Id;";
       Failure='no row id of a built shop is a preset id' },
    @{ Name='preset-parts-not-cloned'; Path=$composition; Property='CompositionSource';
       Find='var copies = cloner.Clone(preset.Items)!;'; Replace='var copies = preset.Items;';
       Failure='building shares nothing with the database' },
    @{ Name='price-not-asked-while-building'; Path=$builder; Property='BuilderSource';
       Find='AskPrice(tpl);'; Replace='';
       Failure="an item given no price after SPT's cache was filled throws nowhere after the build" },
    @{ Name='database-order-kept'; Path=$builder; Property='BuilderSource';
       Find='in items.OrderBy(pair => pair.Key.ToString(), StringComparer.Ordinal))'; Replace='in items)';
       Failure='a shuffled database builds the same shops' },
    # ---- the ping
    @{ Name='ping-reports-the-setting'; Path=$router; Prepare=$pingFault;
       Find='if (ArenaSessionEconomyOutcome.PingValue() is { } economy)';
       Replace='if ((ArenaContext.Config.SessionEconomy.ArenaShops ? new Dictionary<string, string> { [Protocol.ArenaShopsField] = Protocol.ArenaShopsActive } : null) is { } economy)';
       Failure='the ping reports what happened, not the switch' }
)

Push-Location $repo
try {
    $results = Join-Path $repo ('artifacts/session-economy-checks/' + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $results -Force | Out-Null
    $ping = Join-Path $results 'BuildPing.cs'
    Write-SessionEconomyPing $router $ping

    Test-ArenaSourceFaults -Project (Join-Path $PSScriptRoot 'SessionEconomyChecks.csproj') `
        -Token 'SESSION_ECONOMY_PRODUCTION_PASSED' -Properties @("-p:PingSource=$ping") -Faults $faults -RequireSingleSite

    # The xunit side: what the linked program cannot hold. The real ownership behind the gate, SPT's injection,
    # the shops of the installed database and the ladder's unchanged ranking. A skip for a missing database is
    # not tolerated. The test project builds the server, whose deploy target writes the live user/mods unless
    # the no-deploy targets and a sentinel that must not exist are passed.
    $sentinel = Join-Path $repo 'artifacts/session-economy-must-not-deploy'
    if (Test-Path -LiteralPath $sentinel) { throw 'The no-deploy sentinel must not exist.' }
    dotnet test (Join-Path $repo 'ArenaMode.Tests/ArenaMode.Tests.csproj') -c Release --nologo -v:minimal `
        --filter 'FullyQualifiedName~SessionEconomy' `
        "-p:CustomAfterMicrosoftCommonTargets=$repo/tools/AirPitChecks/NoDeploy.targets" "-p:SPTUserMods=$sentinel" `
        --logger 'trx;LogFileName=session-economy.trx' --results-directory $results
    if ($LASTEXITCODE -ne 0) { throw "Session economy xunit tests failed (exit $LASTEXITCODE)." }
    $run = Assert-ArenaTestRun (Join-Path $results 'session-economy.trx') -RequireFamilies `
        'SessionEconomyGateNamesTheOwnedProfileOfThePrivateTreeOnly', 'ALoneMarkerWithAnOfflineSessionIdDoesNotOpenTheGate',
        'SptsInjectionResolvesBothLoadStepsAndWhatTheyNeed', 'AMarkerWithoutOwnershipChangesNothing',
        'BothLoadStepsPublishTheShopsOfTheInstalledDatabase', 'NeitherArenasItemsNorABlacklistedOnesAreSold',
        'NoArmorComesWithPlatesAndEveryOneKeepsItsSoftInserts', 'EveryInstalledCartridgeScoresAsTheLadderScoredIt',
        'TheLadderRanksCartridgesAsBefore', 'AnOutcomeIsAppendedAfterTheMembersEveryPingHas'
    "ARENA_SESSION_ECONOMY_XUNIT total=$($run.Total) passed=$($run.Passed) skipped=$($run.Skipped)"
    'ARENA_SESSION_ECONOMY_CHECKS_PASSED'
}
finally { Pop-Location }
