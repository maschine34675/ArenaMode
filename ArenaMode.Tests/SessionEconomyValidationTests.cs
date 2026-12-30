using ArenaMode.Server.SessionEconomy;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;

namespace ArenaMode.Tests;

/// <summary>One defect per case, each asserted by its own reason: a rule that is not asserted here is not a rule.</summary>
public sealed class SessionEconomyValidationTests
{
    private static readonly MongoId Preset = SessionEconomyShopSets.Row(6, 1);
    private static readonly MongoId QuestRow = SessionEconomyShopSets.Row(5, 1);

    public static IEnumerable<object[]> Defects()
    {
        object[] Case(string reason, Action<Dictionary<MongoId, TraderAssort>> damage) => [reason, damage];
        TraderAssort Prapor(Dictionary<MongoId, TraderAssort> s) => s[ArenaShopTraders.All[0]];

        yield return Case("missing-shop", s => s.Remove(ArenaShopTraders.Therapist));
        yield return Case("empty-shop", s => Prapor(s).Items.Clear());
        yield return Case("empty-shop", s => Prapor(s).Items.RemoveAt(0)); // parts without an offer
        yield return Case("bad-id", s => Prapor(s).Items[1].Id = new MongoId(""));
        yield return Case("duplicate-id", s => Prapor(s).Items[1].Id = Prapor(s).Items[0].Id);
        yield return Case("duplicate-id", s => Prapor(s).Items[1].Id = SessionEconomyShopSets.Row(1, 1)); // across shops
        yield return Case("preset-id", s => Prapor(s).Items[1].Id = Preset);
        yield return Case("quest-assort-id", s => Prapor(s).Items[1].Id = QuestRow);
        yield return Case("missing-parent", s => Prapor(s).Items[1].ParentId = SessionEconomyShopSets.Row(1, 0).ToString()); // another shop's row
        yield return Case("missing-parent", s => Prapor(s).Items[1].ParentId = null);
        yield return Case("no-price", s => Prapor(s).BarterScheme.Clear());
        yield return Case("no-price", s => Prapor(s).BarterScheme[SessionEconomyShopSets.Row(0, 0)] = []);
        yield return Case("no-price", s => Prapor(s).BarterScheme[SessionEconomyShopSets.Row(0, 0)] = [[]]);
        yield return Case("no-price", s => Prapor(s).BarterScheme[SessionEconomyShopSets.Row(0, 0)][0][0].Count = 0);
        yield return Case("no-loyalty-level", s => Prapor(s).LoyalLevelItems.Clear());
    }

    // The preset is one Therapist row and the quest row one of Jaeger's; the quest map that names it belongs
    // to a trader whose shop is not replaced.
    private static string? Problem(Action<Dictionary<MongoId, TraderAssort>> damage)
    {
        var valid = SessionEconomyShopSets.Valid();
        var assorts = new Dictionary<MongoId, TraderAssort>(valid.Assorts);
        // Without these two the ids below are no defect in any shop.
        assorts[ArenaShopTraders.All[5]].Items.RemoveAt(1);
        assorts[ArenaShopTraders.All[6]].Items.RemoveAt(1);
        damage(assorts);
        Trader[] traders =
        [
            new Trader { Base = null!, Assort = null!, Dialogue = null!, QuestAssort = null! },
            new Trader { Base = null!, Assort = null!, Dialogue = null!, QuestAssort = new() { ["started"] = [], ["success"] = new() { [QuestRow] = new MongoId() } } },
        ];
        return ArenaShopValidation.Problem(valid with { Assorts = assorts }, [Preset], traders);
    }

    [Fact]
    public void ValidShopsPass() => Assert.Null(Problem(_ => { }));

    [Theory]
    [MemberData(nameof(Defects))]
    public void EachDefectIsRefusedByItsOwnRule(string reason, Action<Dictionary<MongoId, TraderAssort>> damage)
    {
        var problem = Problem(damage);

        Assert.NotNull(problem);
        Assert.StartsWith(reason + " ", problem);
    }
}
