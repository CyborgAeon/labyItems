using labyItems.Models.Characters;
using labyItems.Services;
using Xunit;

namespace labyItems.Tests;

public sealed class MultiRaceFixedInnateTests : ServiceTestBase
{
    [Fact]
    public async Task AngelOfWarHandOfPurityUnlocksAtFourAndRemainsOneUse()
    {
        var draft = new CharacterDraft { MultiRaceKey = "Angel of War", MultiRaceLevel = 3 };
        Assert.DoesNotContain(await MultiRaceInnateResolver.ResolveAsync(draft), IsHandOfPurity);
        draft.MultiRaceLevel = 4;
        Assert.Equal(1, Assert.Single(await MultiRaceInnateResolver.ResolveAsync(draft), IsHandOfPurity).Rank);
        draft.MultiRaceLevel = 6;
        Assert.Equal(1, Assert.Single(await MultiRaceInnateResolver.ResolveAsync(draft), IsHandOfPurity).Rank);

        static bool IsHandOfPurity(InnateAbilityDraft ability) => ability.Name == "Hand of Purity";
    }

    [Fact]
    public async Task SelectingStoneAloneDoesNotGrantItsConditionalMinorPower()
    {
        var draft = new CharacterDraft
        {
            MultiRaceKey = "Golem",
            MultiRaceLevel = 2,
            MultiRaceChoiceSelections = new() { ["choice.multi-race.golem.construct-type"] = "Stone" }
        };

        var innates = await MultiRaceInnateResolver.ResolveAsync(draft);

        Assert.DoesNotContain(innates, ability => ability.Name == "Stone Minor Power");

        draft.AdvancementAbilities.Add("3|stability");
        innates = await MultiRaceInnateResolver.ResolveAsync(draft);
        Assert.Equal(1, Assert.Single(innates, ability => ability.Name == "Stone Minor Power").Rank);

        draft.ColourChoiceOverride.Add("Blue");
        innates = await MultiRaceInnateResolver.ResolveAsync(draft);
        Assert.DoesNotContain(innates, ability => ability.Name == "Stone Minor Power");
    }
}
