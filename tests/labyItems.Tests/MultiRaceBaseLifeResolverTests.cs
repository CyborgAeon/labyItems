using labyItems.Services;
using labyItems.Models.Characters;
using Xunit;

namespace labyItems.Tests;

public sealed class MultiRaceBaseLifeResolverTests : ServiceTestBase
{
    [Theory]
    [InlineData(32, 6, 41, 14)]
    [InlineData(33, 6, 48, 17)]
    [InlineData(39, 6, 48, 17)]
    [InlineData(40, 6, 53, 18)]
    [InlineData(47, 6, 53, 18)]
    [InlineData(48, 6, 60, 20)]
    [InlineData(56, 6, 60, 20)]
    [InlineData(57, 6, 68, 23)]
    [InlineData(57, 1, 33, 11)]
    [InlineData(57, 0, 57, 19)]
    public async Task GolemUsesOriginalEighthLevelLifeBandAndCurrentMultiraceLevel(
        int originalBody, int multiraceLevel, int expectedBody, int expectedLocation)
    {
        var definition = (await MultiRaceService.GetCatalogAsync()).MultiRaces["Golem"];
        var life = await MultiRaceBaseLifeResolver.ApplyAsync(definition, multiraceLevel, new LifeScalePoint(originalBody, 19),
            (_, _) => Task.FromResult<LifeScalePoint?>(null), MultiRaceBaseLifeResolver.FindRaceLifeAsync);

        Assert.Equal(new LifeScalePoint(expectedBody, expectedLocation), life);
    }

    [Fact]
    public async Task GolemAcceptsMagicalPowerFromRaceOrMulticlass()
    {
        var classes = await ClassService.GetAllAsync();
        var races = await PeopleService.GetAllAsync();
        var option = Assert.Single((await MultiRaceService.GetCatalogAsync()).MultiRaces["Golem"].AvailabilityOptions);
        var service = new AbilityAvailabilityService();
        var character = new CharacterDraft { Class = "Warrior", Race = "Human" };
        Assert.False(service.IsAvailable(option.Rules, character, classes, races));

        character.Race = "Faerie";
        Assert.True(service.IsAvailable(option.Rules, character, classes, races));
        character.Race = "Human";
        character.MultiClassLevels["Warlock"] = 1;
        Assert.True(service.IsAvailable(option.Rules, character, classes, races));
    }

    [Theory]
    [InlineData(1, 30, 8)]
    [InlineData(2, 33, 9)]
    [InlineData(4, 36, 10)]
    [InlineData(6, 39, 11)]
    public async Task TitanUsesTheCurrentTotalInsteadOfSummingItsEarlierBonuses(int level, int body, int location)
    {
        var definition = (await MultiRaceService.GetCatalogAsync()).MultiRaces["Titan"];
        var life = await MultiRaceBaseLifeResolver.ApplyAsync(definition, level, new LifeScalePoint(30, 8),
            (_, _) => Task.FromResult<LifeScalePoint?>(null));
        Assert.Equal(new LifeScalePoint(body, location), life);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(6)]
    public async Task WinterBarbarianUsesItsMultiraceLevelOnTheHumanScale(int level)
    {
        var definition = (await MultiRaceService.GetCatalogAsync()).MultiRaces["Winter Barbarian"];
        var life = await MultiRaceBaseLifeResolver.ApplyAsync(definition, level, new LifeScalePoint(40, 9),
            (race, requestedLevel) =>
            {
                Assert.Equal("Human", race);
                Assert.Equal(level, requestedLevel);
                return Task.FromResult<LifeScalePoint?>(new LifeScalePoint(10 + level, 4));
            });
        Assert.Equal(new LifeScalePoint(10 + level, 4), life);
    }
}
