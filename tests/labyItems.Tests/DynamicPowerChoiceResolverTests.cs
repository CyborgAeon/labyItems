using System.Text.Json;
using labyItems.Models.Characters;
using labyItems.Models.Enums;
using labyItems.Models.Rules;
using labyItems.Services;
using labyItems.Services.Specialisations;
using Xunit;

namespace labyItems.Tests;

public sealed class DynamicPowerChoiceResolverTests : ServiceTestBase
{
    [Theory]
    [InlineData("SpellOfLevel:2", RuleCatalogueKind.Spell, 2)]
    [InlineData("MiracleOfLevel:2", RuleCatalogueKind.Miracle, 2)]
    [InlineData("EvocationOfLevel:2", RuleCatalogueKind.Evocation, 2)]
    [InlineData("SpellOfLevel:0", RuleCatalogueKind.Spell, 0)]
    public async Task ExactLevelUsesStablePackageIdentities(string strategy, RuleCatalogueKind kind, int level)
    {
        Assert.True(DynamicPowerSelection.TryParse(strategy,
            [new() { Field = "IsAdvanced", Value = ["False"] }], out var selection));
        var choices = await DynamicPowerChoiceResolver.GetOptionsAsync(selection!);

        Assert.NotEmpty(choices);
        Assert.All(choices, choice =>
        {
            Assert.Equal(kind, choice.Kind);
            Assert.Equal(level, choice.Level);
            Assert.False(choice.IsAdvanced);
            Assert.True(Guid.TryParse(choice.Id, out _));
        });
        Assert.Equal(choices.Count, choices.Select(choice => choice.Id).Distinct().Count());
        Assert.Equal(choices[0], await DynamicPowerChoiceResolver.ResolveSelectedAsync(selection!, choices[0].Id));
    }

    [Fact]
    public async Task UpToRetainsLowerLevelsAndExactRejectsThem()
    {
        Assert.True(DynamicPowerSelection.TryParse("SpellUpTo:2", [], out var upTo));
        Assert.True(DynamicPowerSelection.TryParse("SpellOfLevel:2", [], out var exact));
        var options = await DynamicPowerChoiceResolver.GetOptionsAsync(upTo!);
        var firstLevel = options.First(power => power.Level == 1);
        Assert.NotNull(await DynamicPowerChoiceResolver.ResolveSelectedAsync(upTo!, firstLevel.Id));
        Assert.Null(await DynamicPowerChoiceResolver.ResolveSelectedAsync(exact!, firstLevel.Id));
    }

    [Fact]
    public async Task PathRequiresMatchingColourAndMoralAlignmentOnlyWhenDeclared()
    {
        var draft = new CharacterDraft
        {
            Path = new("Priest", "Wizard", 6, MagicColours.Red, MoralAxis.Good),
            Alignment = new(OrderAxis.Neutral, MoralAxis.Good)
        };
        Assert.True(DynamicPowerSelection.TryParse("SpellOfLevel:2", [], out var spell));
        Assert.True(DynamicPowerSelection.TryParse("MiracleOfLevel:2", [], out var miracle));
        var pathSpells = await DynamicPowerChoiceResolver.GetOptionsAsync(spell! with { RestrictToPath = true }, draft);
        var pathMiracles = await DynamicPowerChoiceResolver.GetOptionsAsync(miracle! with { RestrictToPath = true }, draft);
        var unfiltered = await DynamicPowerChoiceResolver.GetOptionsAsync(spell!, draft);
        Assert.NotEmpty(pathSpells);
        Assert.NotEmpty(pathMiracles);
        Assert.All(pathSpells, power => Assert.Equal("Red", power.Colour, ignoreCase: true));
        Assert.All(pathMiracles, power => Assert.Contains(power.Alignment, new[] { "Good", "Goodly" }));
        Assert.Contains(unfiltered, power => power.Colour != "Red");
        Assert.Equal(draft.Path, JsonSerializer.Deserialize<CharacterDraft>(JsonSerializer.Serialize(draft))?.Path);
    }

    [Fact]
    public async Task PackagedElderFeyUsesProgressionForInitialGrantsAndKeepsFixedVariantOutOfCatalogue()
    {
        var index = await SpecialisationDefinitionRepository.GetIndexAsync();
        var minor = index.ChoiceSetTemplates["choice.multi-race.elder-fey.minor"];
        var spellGrant = minor.Options.SelectMany(option => option.Grants)
            .Single(grant => grant.DynamicSelection?.StrategyId == "SpellOfLevel:2");
        Assert.Equal(2, spellGrant.Ability.Progression?.PerLevels);
        Assert.Equal(20, spellGrant.AdditionalPurchase?.Cost);
        Assert.Equal("*", spellGrant.AdditionalPurchase?.MaxAvailable);
        Assert.True(spellGrant.DynamicSelection!.RestrictToPath);

        var options = await DynamicPowerChoiceResolver.GetOptionsAsync(spellGrant.DynamicSelection);
        var ability = DynamicPowerChoiceResolver.Materialize(spellGrant, options[0]);
        Assert.Equal(options[0].Id, ability.AbilityRef);
        Assert.Equal(options[0].Effect, ability.Effect);
        var parsed = Assert.Single(AbilityDraftBuilder.ParseAbility(ability, levelGained: 3, achievedLevel: 6));
        Assert.Equal(3, parsed.Count);

        var affirm = minor.Options.SelectMany(option => option.Grants)
            .Single(grant => grant.Ability.Name.Contains("Affirm", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(1, affirm.Ability.Progression?.PerLevels);
        Assert.Null(affirm.Ability.Count);
    }

    [Fact]
    public void HistoricalSecondaryBracketsAndExplicitRestrictionsControlCategory()
    {
        var classes = new Dictionary<string, CharacterClassRecord>
        {
            ["Warrior"] = new() { Brackets = ["Warrior"] },
            ["Wizard"] = new() { Brackets = ["Wizard"] },
            ["Priest"] = new() { Brackets = ["Priest"] }
        };
        var races = new Dictionary<string, PeopleRecord> { ["Draconian"] = new() { CanAcquireNeuronics = false } };
        var draft = new CharacterDraft { Class = "Wizard", Race = "Draconian", MultiClassLevels = { ["Priest"] = 6 } };
        var eligibility = ElderFeyTalentEligibility.Resolve(draft, classes, races);
        Assert.False(eligibility.Allows(Option("Magical")));
        Assert.False(eligibility.Allows(Option("Spiritual")));
        Assert.False(eligibility.Allows(Option("Neuronic")));
        Assert.True(eligibility.Allows(Option("Physical")));

        draft.Class = "Warrior";
        eligibility = ElderFeyTalentEligibility.Resolve(draft, classes, races);
        Assert.False(eligibility.Allows(Option("Magical")));
        Assert.True(eligibility.Allows(Option("Spiritual")));
    }

    [Fact]
    public void PathChangesEffectiveBracketUntilSixthLevel()
    {
        var classes = new Dictionary<string, CharacterClassRecord>
        {
            ["Wizard"] = new() { Brackets = ["Wizard"] },
            ["Priest"] = new() { Brackets = ["Priest"] }
        };
        var draft = new CharacterDraft
        {
            Class = "Priest",
            MultiClassLevels = { ["Wizard"] = 3 },
            Path = new("Priest", "Wizard", 3, MagicColours.Red, MoralAxis.Good)
        };
        var available = new AbilityAvailabilityService();
        var priest = new RuleClause { Field = "AnyEffectiveBracket", Value = ["Priest"] };
        var wizard = new RuleClause { Field = "AnyEffectiveBracket", Value = ["Wizard"] };
        Assert.False(available.IsAvailable([priest], draft, classes, new Dictionary<string, PeopleRecord>()));
        Assert.True(available.IsAvailable([wizard], draft, classes, new Dictionary<string, PeopleRecord>()));
        draft.Path = draft.Path with { Level = 6 };
        Assert.True(available.IsAvailable([priest], draft, classes, new Dictionary<string, PeopleRecord>()));
    }

    private static ChoiceOption Option(string category)
        => new() { Metadata = new Dictionary<string, string> { ["Category"] = category } };
}
