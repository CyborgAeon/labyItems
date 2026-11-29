using labyItems.Models.Rules;
using labyItems.Services;
using Xunit;

namespace labyItems.Tests;

public sealed class MultiRaceCatalogueAuditTests : ServiceTestBase
{
    [Fact]
    public async Task ElderFey_DiscountedElfAndFaerieUseThePublishedHalfElfCosts()
    {
        var catalog = await MultiRaceService.GetCatalogAsync();
        var availability = catalog.MultiRaces["Elder Fey"].AvailabilityOptions;
        var halfElf = Assert.Single(availability, option => option.Source == "Half Elf");
        var discounted = availability.Where(option => option.Source is "Elf" or "Faerie"
            && option.CostsByLevel["2"] == halfElf.CostsByLevel["2"]).ToArray();

        Assert.Equal(2, discounted.Length);
        Assert.All(discounted, option =>
        {
            Assert.Equal(halfElf.CostsByLevel.ToArray(), option.CostsByLevel.ToArray());
            Assert.Equal(380, option.CostsByLevel.Values.Sum());
        });
    }

    [Fact]
    public async Task DemonBound_RequiresEvilAlignment()
    {
        var catalog = await MultiRaceService.GetCatalogAsync();
        var availability = Assert.Single(catalog.MultiRaces["Demon Bound"].AvailabilityOptions);
        var alignment = Assert.Single(availability.Rules, rule => rule.Field == "Alignment.Moral");

        Assert.Equal(RuleComparisonOp.In, alignment.Operator);
        Assert.Equal(["Evil"], alignment.Value);
        Assert.False(RuleTreeEvaluator.Evaluate(availability.Rules, _ => ["Good"]));
        Assert.True(RuleTreeEvaluator.Evaluate(availability.Rules, _ => ["Evil"]));
    }
}
