using labyItems.Models.Characters;
using labyItems.Models.Rules;
using labyItems.Pages.Characters.ViewModels;
using labyItems.Services;
using SpecialisationCardPage = labyItems.Pages.SpecialisationCard.SpecialisationCard;
using AbilityCardPage = labyItems.Pages.AbilityCard.AbilityCard;

namespace labyItems.Pages.Characters;

public partial class MultiClassSpecialisationPage : ContentPage
{
    private readonly MultiClassSpecialisationVm _vm;
    private readonly CharacterDraft _draft;
    private readonly string? _focusMultiClassKey;
    private readonly long _accountVersion;
    private IReadOnlyList<DynamicPowerOption> _spellCatalogue = [];
    private bool _initialized;

    public MultiClassSpecialisationPage(CharacterDraft draft, string? focusMultiClassKey = null)
    {
        _draft = draft;
        _focusMultiClassKey = focusMultiClassKey;
        _accountVersion = LabyrintheSession.Shared.Version;
        _vm = new MultiClassSpecialisationVm(draft, focusMultiClassKey);
        InitializeComponent();
        _vm.CloseRequested += OnCloseRequestedAsync;
        BindingContext = _vm;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_initialized)
            return;

        _initialized = true;
        try
        {
            await _vm.LoadAsync();
            if ((string.IsNullOrWhiteSpace(_focusMultiClassKey)
                    || _focusMultiClassKey.Equals(ElementalStudentSpellResolver.Source, StringComparison.OrdinalIgnoreCase))
                && ElementalStudentSpellResolver.GetUnlockedSlots(_draft).Count > 0)
            {
                _spellCatalogue = await ElementalStudentSpellResolver.GetCatalogueAsync();
                LabyrintheSession.Shared.RequireVersion(_accountVersion);
                NoChoicesLabel.RemoveBinding(IsVisibleProperty);
                NoChoicesLabel.IsVisible = false;
                RefreshElementalSpellSlots();
            }
        }
        catch (Exception ex)
        {
            await DisplayAlert("Multi-Class Specialisation", $"Failed to load multiclass choices: {ex.Message}", "OK");
            await OnCloseRequestedAsync();
        }
    }

    private void RefreshElementalSpellSlots()
    {
        ElementalSpellSlots.Clear();
        var saved = ElementalStudentSpellResolver.Resolve(_draft, _spellCatalogue);
        foreach (var slot in ElementalStudentSpellResolver.GetUnlockedSlots(_draft))
        {
            var title = ElementalStudentSpellResolver.GetSlotLabel(slot);
            var current = saved.GetValueOrDefault(slot);
            var select = new Button
            {
                Text = current == null ? title : $"{title} · {current.DisplayName}",
                IsEnabled = slot != ElementalStudentSpellResolver.DependentGlyph
                    || saved.ContainsKey(ElementalStudentSpellResolver.StandardGlyph)
            };
            select.Clicked += async (_, _) => await SelectElementalSpellAsync(slot, title, select);
            ElementalSpellSlots.Add(select);
        }
        ElementalSpellSlots.IsVisible = ElementalSpellSlots.Children.Count > 0;
    }

    private async Task SelectElementalSpellAsync(string slot, string title, Button button)
    {
        var session = LabyrintheSession.Shared;
        if (session.Version != _accountVersion)
            return;

        button.IsEnabled = false;
        try
        {
            var options = ElementalStudentSpellResolver.GetOptions(_draft, slot, _spellCatalogue);
            if (slot == ElementalStudentSpellResolver.StandardGlyph && options.Count > 0)
            {
                var colours = options.Select(option => option.Colour).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                if (colours.Length > 1)
                {
                    var colour = await DisplayActionSheet(title, "Cancel", "Clear selection", colours);
                    if (session.Version != _accountVersion)
                        return;
                    if (colour == "Clear selection")
                    {
                        Apply(null);
                        return;
                    }
                    options = options.Where(option => option.Colour.Equals(colour, StringComparison.OrdinalIgnoreCase)).ToArray();
                    if (options.Count == 0)
                        return;
                }
            }

            const string clear = "Clear selection";
            var labels = options.Select((option, index) => $"{index + 1}. {option.DisplayName} · {option.Level}").ToArray();
            var choice = await DisplayActionSheet(title, "Cancel", clear, labels);
            if (choice == clear)
                Apply(null);
            else if (Array.IndexOf(labels, choice) is var selected && selected >= 0)
                Apply(options[selected].Id);
        }
        catch (InvalidOperationException) when (session.Version != _accountVersion)
        {
        }
        finally
        {
            button.IsEnabled = true;
        }

        void Apply(string? optionId)
        {
            if (session.Version != _accountVersion)
                return;
            session.Publish(_accountVersion, () =>
            {
                if (ElementalStudentSpellResolver.TrySelect(_draft, slot, optionId, _spellCatalogue))
                    RefreshElementalSpellSlots();
            });
        }
    }

    private async Task OnCloseRequestedAsync()
    {
        if (Navigation.NavigationStack.LastOrDefault() == this)
        {
            await Navigation.PopAsync();
            return;
        }

        if (Navigation.ModalStack.LastOrDefault() == this)
        {
            await Navigation.PopModalAsync();
            return;
        }

        if (Shell.Current != null)
            await Shell.Current.GoToAsync("..");
    }

    private async void OnAbilityInfoClicked(object sender, EventArgs e)
    {
        if (sender is not Button button
            || button.CommandParameter is not ChoiceSetAbilityRowVm row)
        {
            return;
        }

        var options = _vm.GetAbilityDetailsForRow(row)
            .Where(option => option.IsValid)
            .ToList();
        if (options.Count == 0)
            return;

        var selected = options[0];
        var detail = await DetailCardLookupService.ResolveDetailAsync(selected.LookupKey, selected.DisplayName);
        if (detail?.Ability != null)
        {
            await Navigation.PushAsync(new AbilityCardPage(detail.Ability));
            return;
        }

        if (detail?.Specialisation != null)
        {
            await Navigation.PushAsync(new SpecialisationCardPage(detail.Key, detail.Specialisation));
            return;
        }

        await DisplayAlert("No Ability Card", $"Could not find a detail card for \"{selected.DisplayName}\".", "OK");
    }
}
