using labyItems.Models.Characters;
using labyItems.Pages.Characters.ViewModels;
using labyItems.Services;
using AbilityCardPage = labyItems.Pages.AbilityCard.AbilityCard;
using SpecialisationCardPage = labyItems.Pages.SpecialisationCard.SpecialisationCard;

namespace labyItems.Pages.Characters;

public partial class ChoiceSetGroupView : ContentView
{
    public ChoiceSetGroupView()
    {
        InitializeComponent();
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (OptionGrid == null)
            return;

        var rows = new RowDefinitionCollection();
        if (BindingContext is ChoiceSetGroupVm group)
        {
            for (var row = 0; row < group.OptionRowCount; row++)
                rows.Add(new RowDefinition { Height = GridLength.Auto });
        }
        OptionGrid.RowDefinitions = rows;
    }

    private async void OnAbilityInfoTapped(object? sender, TappedEventArgs e)
    {
        if (e.Parameter is not ChoiceSetAbilityRowVm row || !row.IsValid)
            return;

        var navigation = Navigation?.NavigationStack.Count > 0
            ? Navigation
            : Shell.Current?.Navigation;
        if (navigation == null)
            return;

        if (row.EffectiveAbility is { } ability)
        {
            int? innateCount = null;
            if (row.AchievedLevel is { } level)
            {
                var draft = AbilityDraftBuilder.ParseAbility(ability, row.AcquiredLevel, achievedLevel: level)
                    .FirstOrDefault();
                if (draft?.AbilityType == AbilityType.Innate)
                    innateCount = AbilityDraftBuilder.ResolveInnateRank(draft);
            }
            var result = DetailCardLookupService.ToAbilityResult(
                ability, row.LookupKey, row.DisplayName, row.GrantInstanceId, innateCount);
            await navigation.PushAsync(new AbilityCardPage(result));
            return;
        }

        var version = LabyrintheSession.Shared.Version;
        var detail = await DetailCardLookupService.ResolveDetailAsync(row.LookupKey, row.DisplayName);
        if (LabyrintheSession.Shared.Version != version)
            return;

        if (detail?.Ability != null)
            await navigation.PushAsync(new AbilityCardPage(detail.Ability));
        else if (detail?.Specialisation != null)
            await navigation.PushAsync(new SpecialisationCardPage(detail.Key, detail.Specialisation));
    }
}
