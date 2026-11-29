using System.Text.Json;
using labyItems.Models.Characters;
using labyItems.Models.Enums;
using labyItems.Services;
using Xunit;

namespace labyItems.Tests;

public sealed class PathAcquisitionServiceTests : ServiceTestBase
{
    [Fact]
    public async Task WizardPathUsesItsExistingColourAndPaysClassCostPlusSurcharge()
    {
        var draft = Character("Wizard");
        draft.ColourChoiceOverride.Add("Red");
        var route = Assert.Single(await PathAcquisitionService.GetOffersAsync(draft));

        Assert.Equal("Pure-Priest", route.ToClass);
        Assert.Equal(MagicColours.Red, Assert.Single(route.Colours));
        Assert.Equal(145, route.GetCost(1));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => PathAcquisitionService.ApplyAsync(draft, route, 1, MagicColours.Blue));

        await PathAcquisitionService.ApplyAsync(draft, route, 2, MagicColours.Red);
        Assert.Equal(25, PathAcquisitionService.GetSurcharge(draft));
        Assert.Equal(2, draft.MultiClassLevels[route.ToClass]);
        Assert.False(PathAcquisitionService.AllowsOrdinaryLevelChange(draft, "Scholar", 1));

        var loaded = JsonSerializer.Deserialize<CharacterDraft>(JsonSerializer.Serialize(draft))!;
        var path = Assert.IsType<CharacterPathSelection>(loaded.Path);
        Assert.Equal("Wizard", path.FromClass);
        Assert.Equal("Pure-Priest", path.ToClass);
        Assert.Equal(MoralAxis.Good, path.Alignment);
        Assert.Equal(MagicColours.Red, path.Colour);

        loaded.MultiClassChoiceSelections["Pure-Priest::example"] = "choice";
        loaded.MultiClassLevels["Scholar"] = 1;
        Assert.True(PathAcquisitionService.Remove(loaded));
        Assert.Null(loaded.Path);
        Assert.DoesNotContain(route.ToClass, loaded.MultiClassLevels.Keys);
        Assert.Empty(loaded.MultiClassChoiceSelections);
        Assert.Equal(1, loaded.MultiClassLevels["Scholar"]);
        Assert.Equal(0, PathAcquisitionService.GetSurcharge(loaded));
    }

    [Fact]
    public async Task SecondaryPriestPathsAtFirstClassCost()
    {
        var draft = Character("Warrior");
        draft.MultiClassLevels["Warrior-Priest"] = 1;
        Assert.Empty(await PathAcquisitionService.GetOffersAsync(draft));
        draft.MultiClassLevels["Warrior-Priest"] = 7;
        Assert.Empty(await PathAcquisitionService.GetOffersAsync(draft));
        draft.MultiClassLevels["Warrior-Priest"] = 6;
        var route = Assert.Single(await PathAcquisitionService.GetOffersAsync(draft));
        Assert.Equal("Warrior-Priest", route.FromClass);
        Assert.Equal("Wizard", route.ToClass);
        Assert.Equal(175, route.GetCost(1));

        await PathAcquisitionService.ApplyAsync(draft, route, 6, MagicColours.Blue);
        Assert.False(PathAcquisitionService.AllowsOrdinaryLevelChange(draft, "Warrior Priest", 0));
        Assert.False(PathAcquisitionService.AllowsOrdinaryLevelChange(draft, "Warrior Priest", 5));
        Assert.False(PathAcquisitionService.AllowsOrdinaryLevelChange(draft, "Wizard", 5));
        Assert.False(PathAcquisitionService.AllowsOrdinaryLevelChange(draft, "Wizard", 6));
        Assert.True(PathAcquisitionService.AllowsOrdinaryLevelChange(draft, "Scholar", 1));
        Assert.Equal(6, draft.MultiClassLevels["Warrior-Priest"]);
        Assert.Equal(6, draft.Path!.Level);
        Assert.Equal("Blue", draft.MultiClassChoiceSelections["Wizard::choice.wizard-colour.primary"]);
        var brackets = AbilityAvailabilityService.ResolveEffectiveBrackets(
            ["warrior", "priest", "wizard"], draft.Path);
        Assert.Contains("priest", brackets);
        Assert.Contains("wizard", brackets);

        draft.MultiClassLevels.Remove("Warrior-Priest");
        PathAcquisitionService.Synchronize(draft);
        Assert.Null(draft.Path);
        Assert.Empty(draft.MultiClassLevels);
        Assert.Empty(draft.MultiClassChoiceSelections);
    }

    [Fact]
    public async Task TableGateAndBaseClassRestrictionsDoNotConvertAnExistingOrdinaryMulticlass()
    {
        var draft = Character("Paladin");
        Assert.Empty(await PathAcquisitionService.GetOffersAsync(draft));

        draft.Class = "Pure-Priest";
        draft.Points = 0;
        Assert.Empty(await PathAcquisitionService.GetOffersAsync(draft));

        draft.Points = 1000;
        draft.MultiClassLevels["Wizard"] = 1;
        Assert.Empty(await PathAcquisitionService.GetOffersAsync(draft));
    }

    private static CharacterDraft Character(string name) => new()
    {
        Class = name,
        Points = 1000,
        Alignment = new Alignment(OrderAxis.Neutral, MoralAxis.Good)
    };
}
