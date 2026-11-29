using System.Text.Json;
using labyItems.Models.Characters;
using labyItems.Models.Rules;
using labyItems.Services;
using labyItems.Services.Specialisations;
using Xunit;

namespace labyItems.Tests;

public sealed class ElderFeyCustomisationTests : ServiceTestBase
{
    [Fact]
    public async Task UndeadDiscernRetainsTheCanonicalRuleAndTheSelectedHandbookType()
    {
        const string set = "choice.multi-race.elder-fey.minor";
        const string key = "Discern as Undead Type";
        var (draft, grant) = await CreateAsync(set, key, MoralAxis.Neutral);
        var options = await DynamicPowerChoiceResolver.GetOptionsAsync(grant.DynamicSelection!, draft);
        Assert.Equal(7, options.Count);
        Assert.DoesNotContain(options, option => option.Name == "Lich");
        var ghoul = Assert.Single(options, option => option.Name == "Ghoul");
        var id = MultiRaceAcquisitionKey.ForGrant(draft.MultiRaceKey, set, key, grant);
        Assert.Empty(await MultiRaceTalentResolver.ResolveAbilitiesAsync(draft));
        draft.MultiRaceSelectedPowers[id] = ghoul.Id;

        var loaded = JsonSerializer.Deserialize<CharacterDraft>(JsonSerializer.Serialize(draft))!;
        var result = Assert.Single(await MultiRaceTalentResolver.ResolveAbilitiesAsync(loaded));
        Assert.Contains("(Ghoul)", result.Name);
        Assert.Equal(grant.Ability.Key, result.AbilityKey);
    }

    [Theory]
    [InlineData(MoralAxis.Good, "Evil")]
    [InlineData(MoralAxis.Evil, "Good")]
    public async Task NonNeutralFearDerivesTheOppositeAlignment(MoralAxis moral, string target)
    {
        var (draft, grant) = await CreateAsync("choice.multi-race.elder-fey.major", "Fear Opposite Alignment At Will", moral);
        Assert.Equal(target, Assert.Single(await DynamicPowerChoiceResolver.GetOptionsAsync(grant.DynamicSelection!, draft)).Name);
        var result = Assert.Single(await MultiRaceTalentResolver.ResolveAbilitiesAsync(draft));
        Assert.Contains($"({target})", result.Name);
    }

    [Fact]
    public async Task NeutralFearRequiresASeparateChoice()
    {
        const string set = "choice.multi-race.elder-fey.major";
        const string key = "Fear Opposite Alignment At Will";
        var (draft, grant) = await CreateAsync(set, key, MoralAxis.Neutral);
        Assert.Equal(2, (await DynamicPowerChoiceResolver.GetOptionsAsync(grant.DynamicSelection!, draft)).Count);
        Assert.Empty(await MultiRaceTalentResolver.ResolveAbilitiesAsync(draft));
        draft.MultiRaceSelectedPowers[MultiRaceAcquisitionKey.ForGrant(draft.MultiRaceKey, set, key, grant)] = "fear:good";
        Assert.Contains("(Good)", Assert.Single(await MultiRaceTalentResolver.ResolveAbilitiesAsync(draft)).Name);
    }

    private static async Task<(CharacterDraft Draft, AbilityGrant Grant)> CreateAsync(string set, string key, MoralAxis moral)
    {
        var index = await SpecialisationDefinitionRepository.GetIndexAsync();
        var option = Assert.Single(index.ChoiceSetTemplates[set].Options, option => option.Key == key);
        var draft = new CharacterDraft
        {
            Race = "Human", Class = "Fighter", MultiRaceKey = "Elder Fey", MultiRaceLevel = 6,
            Alignment = new Alignment(OrderAxis.Neutral, moral)
        };
        draft.MultiRaceChoiceSelections[set] = key;
        return (draft, Assert.Single(option.Grants));
    }
}
