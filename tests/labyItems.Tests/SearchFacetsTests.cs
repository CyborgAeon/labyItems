using System.Text.Json;
using labyItems.Models.Rules;
using labyItems.Models.Search;
using labyItems.Services;
using Xunit;

namespace labyItems.Tests;

public sealed class SearchFacetsTests : ServiceTestBase
{
    [Fact]
    public void ExistingTableAndWitchcraftDefaultsMigrateToCanonicalFilters()
    {
        var snapshot = FilterSnapshot.FromKeys(
            ["kind:Ability", "ability-table:2", "ability-table:5", "miracle-sphere:goodlywitchcraft"]);

        Assert.Contains("facet-ability-table:2..5", snapshot.ToKeys());
        Assert.Contains("miracle-sphere:witchcraft", snapshot.ToKeys());
        Assert.True(SearchFacets.MatchesRange(snapshot, "ability-table", 2));
        Assert.True(SearchFacets.MatchesRange(snapshot, "ability-table", 5));
        Assert.False(SearchFacets.MatchesRange(snapshot, "ability-table", 6));
        Assert.True(SearchFacets.MatchesMiracleSphere(snapshot.MiracleSpheres, "Evil Witchcraft"));
        Assert.True(SearchFacets.MatchesMiracleSphere(snapshot.MiracleSpheres, "Witchcraft"));
    }

    [Fact]
    public void EndpointsClampAndFullIntervalClearsTheFilter()
    {
        SearchRange? applied = null;
        var range = new SearchRangeFilterVm("Tables", 12, new SearchRange(0, 12), value => applied = value);
        range.Maximum = 4;
        range.Minimum = 7;
        Assert.Equal(new SearchRange(4, 4), applied);
        range.Minimum = -1;
        range.Maximum = 20;
        Assert.Null(applied);
    }

    [Fact]
    public void BookAliasesAndPrintedCitationsUseTheSameSourceKey()
    {
        Assert.Equal(SearchFacets.SourceKey("Wizard's Grimoire"), SearchFacets.SourceKey("Wizard Grimoire"));
        Assert.Equal(SearchFacets.SourceKey("Almanac"), SearchFacets.SourceKey("Labyrinthe Almanac, October 2023, printed p. 84"));
        Assert.NotEqual(SearchFacets.SourceKey("Words From Above"), SearchFacets.SourceKey("Divine Guidance"));
    }

    [Fact]
    public void AvailabilityReadsScalarRulesAndHonoursExclusions()
    {
        using var document = JsonDocument.Parse("""
            [{"Field":"Bracket","Operator":"In","Value":"🧙 Wizard"},
             {"Field":"OriginalClass","Operator":"NotIn","Value":["Archer"]}]
            """);
        var rules = SearchFacets.ReadRules(document.RootElement);
        Assert.True(SearchFacets.Allows(rules, "bracket", "wizard"));
        Assert.False(SearchFacets.Allows(rules, "bracket", "warrior"));
        Assert.False(SearchFacets.Allows(rules, "class", "archer"));
    }

    [Fact]
    public void MultiClassAvailabilityDerivesBracketFromAnExplicitClass()
    {
        var rules = new[] { new RuleClause { Field = "OriginalClass", Value = ["Archer"] } };
        var classes = new Dictionary<string, string[]> { ["archer"] = ["warrior"], ["wizard"] = ["wizard"] };
        Assert.True(SearchFacets.MatchesClassAvailability(rules, new HashSet<string>(), new HashSet<string> { "warrior" }, classes));
        Assert.False(SearchFacets.MatchesClassAvailability(rules, new HashSet<string>(), new HashSet<string> { "wizard" }, classes));
    }

    [Fact]
    public void MultiRaceAvailabilityMatchesRaceOrTraitAndIncludesUnrestrictedOptions()
    {
        var races = new HashSet<string> { "athfanal" };
        var traits = new Dictionary<string, string[]> { ["athfanal"] = ["Spiritless"] };
        var rule = new RuleClause { Field = "Race|RaceTag", Value = ["Dwarf", "Spiritless"] };
        Assert.True(SearchFacets.MatchesRaceAvailability([rule], races, traits));
        Assert.True(SearchFacets.MatchesRaceAvailability([], races, traits));
        rule.Operator = RuleComparisonOp.NotIn;
        Assert.False(SearchFacets.MatchesRaceAvailability([rule], races, traits));
    }

    [Fact]
    public async Task ArcherLifeScalesIncludeAthfanal()
    {
        var races = await LifeScalesService.GetRacesForClassAsync("Archer");
        Assert.Contains("Athfanal", races, StringComparer.OrdinalIgnoreCase);
    }
}
