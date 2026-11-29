using labyItems.Models.Characters;
using labyItems.Models.Rules;
using labyItems.Pages.Characters.ViewModels;
using labyItems.Services.Specialisations;
using System.Text.Json;
using Xunit;

namespace labyItems.Tests;

public sealed class MultiRaceSpecialisationVmTests : ServiceTestBase
{
    [Theory]
    [InlineData(2, false, false)]
    [InlineData(3, true, false)]
    [InlineData(5, true, false)]
    [InlineData(6, true, true)]
    public async Task ElderFey_UnlocksMinorAndMajorAtTheirRespectiveLevels(int level, bool minor, bool major)
    {
        var draft = new CharacterDraft { MultiRaceKey = "Elder Fey", MultiRaceLevel = level };
        var vm = new MultiRaceSpecialisationVm(draft);
        await vm.LoadAsync();

        Assert.Equal(minor, vm.Groups.Any(group => group.ChoiceSetRef.EndsWith(".minor")));
        Assert.Equal(major, vm.Groups.Any(group => group.ChoiceSetRef.EndsWith(".major")));
    }

    [Fact]
    public async Task ElderFey_ProjectsDistinctOptionsAcrossEveryGridRowAndRestoresSelection()
    {
        var draft = new CharacterDraft { MultiRaceKey = "Elder Fey", MultiRaceLevel = 6 };
        var vm = new MultiRaceSpecialisationVm(draft);
        await vm.LoadAsync();

        foreach (var reference in vm.Groups.Select(group => group.ChoiceSetRef).ToArray())
        {
            var group = Assert.Single(vm.Groups, item => item.ChoiceSetRef == reference);
            Assert.True(group.OptionCells.Count > 2);
            Assert.Equal(group.OptionCells.Count, group.OptionCells.Select(option => option.Key)
                .Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.Equal(group.OptionRowCount, group.OptionCells.Max(option => option.Row) + 1);
            Assert.All(group.OptionCells, option => Assert.InRange(option.Row, 0, group.OptionRowCount - 1));

            foreach (var key in group.OptionCells.Select(option => option.Key).ToArray())
            {
                var currentGroup = Assert.Single(vm.Groups, item => item.ChoiceSetRef == reference);
                var option = Assert.Single(currentGroup.OptionCells, item => item.Key == key);
                option.SelectCommand.Execute(null);
                Assert.Equal(key, draft.MultiRaceChoiceSelections[reference]);
                Assert.True(option.IsSelected);
            }
        }

        var reopened = new MultiRaceSpecialisationVm(draft);
        await reopened.LoadAsync();
        Assert.All(reopened.Groups, group =>
        {
            var selection = Assert.Single(group.OptionCells, option => option.IsSelected);
            Assert.Equal(draft.MultiRaceChoiceSelections[group.ChoiceSetRef], selection.Key);
        });
    }

    [Fact]
    public async Task EditingPrimalSoulTreeInvalidatesTheOtherBranchSelections()
    {
        const string tree = "choice.multi-race.primal-soul.tree";
        const string predator = "choice.multi-race.primal-soul.predator.minor";
        var draft = new CharacterDraft { MultiRaceKey = "Primal Soul", MultiRaceLevel = 6 };
        draft.MultiRaceChoiceSelections[tree] = "Predator";
        draft.MultiRaceChoiceSelections[predator] = "Jump";
        var vm = new MultiRaceSpecialisationVm(draft);
        await vm.LoadAsync();
        var treeGroup = Assert.Single(vm.Groups, group => group.ChoiceSetRef == tree);
        Assert.Empty(treeGroup.AbilityRows);
        Assert.Single(vm.Groups, group => group.ChoiceSetRef == predator);

        Assert.Single(treeGroup.OptionCells, option => option.Key == "Prey").SelectCommand.Execute(null);
        Assert.False(draft.MultiRaceChoiceSelections.ContainsKey(predator));
        Assert.Contains(vm.Groups, group => group.ChoiceSetRef == "choice.multi-race.primal-soul.prey.minor");
        Assert.DoesNotContain(vm.Groups, group => group.ChoiceSetRef == predator);
    }

    [Fact]
    public void OptionsWithTheSameLabelRetainSeparateIdentities()
    {
        var set = new SpecialisationChoiceSet
        {
            Options =
            [
                new ChoiceOption { Key = "one", Label = "Shared label" },
                new ChoiceOption { Key = "two", Label = "Shared label" }
            ]
        };
        var group = new ChoiceSetGroupVm("choices", "choices", 1, "Choose", set,
            new Dictionary<string, AbilityDefinition>(), "two", _ => { });

        Assert.Equal(2, group.OptionCells.Count);
        Assert.False(group.OptionCells[0].IsSelected);
        Assert.True(group.OptionCells[1].IsSelected);
        group.OptionCells[0].SelectCommand.Execute(null);
        Assert.Equal("one", group.SelectedOptionKey);
        Assert.True(group.OptionCells[0].IsSelected);
        Assert.False(group.OptionCells[1].IsSelected);
    }

    [Fact]
    public async Task DynamicSpellChoiceLoadsExactEligibleOptionsAndRestoresItsPowerId()
    {
        var draft = new CharacterDraft { MultiRaceKey = "Elder Fey", MultiRaceLevel = 3 };
        IReadOnlyList<DynamicPowerOption>? offered = null;
        var vm = new MultiRaceSpecialisationVm(draft, (_, options) =>
        {
            offered = options;
            return Task.FromResult<DynamicPowerOption?>(options[0]);
        });
        await vm.LoadAsync();
        var group = Assert.Single(vm.Groups);
        var talent = Assert.Single(group.OptionCells, option => option.Key == "Any 2nd Standard Spell Innate");
        talent.SelectCommand.Execute(null);
        var power = Assert.Single(group.PowerChoices);
        Assert.Null(offered);
        Assert.Empty(draft.MultiRaceSelectedPowers);

        var saved = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        power.PropertyChanged += (_, _) => saved.TrySetResult(power.SavedPowerId ?? "");
        power.SelectCommand.Execute(null);
        var powerId = await saved.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(string.IsNullOrWhiteSpace(powerId));
        Assert.NotNull(offered);
        Assert.All(offered, option =>
        {
            Assert.Equal(RuleCatalogueKind.Spell, option.Kind);
            Assert.Equal(2, option.Level);
            Assert.False(option.IsAdvanced);
        });
        Assert.Equal(powerId, draft.MultiRaceSelectedPowers[power.SelectionKey]);

        var restored = JsonSerializer.Deserialize<CharacterDraft>(JsonSerializer.Serialize(draft))!;
        var reopened = new MultiRaceSpecialisationVm(restored);
        await reopened.LoadAsync();
        var reopenedPower = Assert.Single(Assert.Single(reopened.Groups).PowerChoices);
        Assert.Equal(power.SelectionKey, reopenedPower.SelectionKey);
        Assert.Equal(powerId, reopenedPower.SavedPowerId);
        Assert.Equal(offered[0].DisplayName, reopenedPower.ButtonText);
    }
}
