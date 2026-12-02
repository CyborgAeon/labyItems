using labyItems.Services;
using labyItems.Pages.Characters.ViewModels;
using labyItems.Helpers;
using AbilityCardPage = labyItems.Pages.AbilityCard.AbilityCard;

namespace labyItems.Pages.Characters;

public partial class AdvanceAbilitySearchPage : ContentPage
{
    private readonly AdvanceAbilitySearchVm _vm;
    private readonly CollectionViewScrollPreserver _scrollPreserver;
    private readonly AdvanceCharacterVm? _advance;
    private bool _initialized;
    private bool _disposed;

    public AdvanceAbilitySearchPage(AdvanceCharacterVm rootVm)
    {
        _advance = rootVm;
        _vm = new AdvanceAbilitySearchVm(rootVm);
        InitializeComponent();
        BackButton.Command = new Command(() => OnCancelClicked(this, EventArgs.Empty));
        BindingContext = _vm;
        _scrollPreserver = new CollectionViewScrollPreserver(AbilitiesCollection, this);
    }

    public AdvanceAbilitySearchPage(IAbilitySearchHost host)
    {
        _vm = new AdvanceAbilitySearchVm(host);
        InitializeComponent();
        BackButton.Command = new Command(() => OnCancelClicked(this, EventArgs.Empty));
        BindingContext = _vm;
        _scrollPreserver = new CollectionViewScrollPreserver(AbilitiesCollection, this);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_initialized)
        {
            _scrollPreserver.RestoreScrollPosition();
            return;
        }

        _initialized = true;
        try
        {
            await _vm.LoadAsync();
            if (_advance != null)
                TalentPurchasesButton.IsVisible = (await GetTalentOffersAsync()).Count > 0;
            _scrollPreserver.RestoreScrollPosition();
        }
        catch (Exception ex)
        {
            await DisplayAlert("Ability Search", $"Failed to load abilities: {ex.Message}", "OK");
            await CloseAsync();
        }
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();

        if (_disposed)
            return;

        var stillOnNavigationStack = Navigation.NavigationStack.Contains(this);
        var stillOnModalStack = Navigation.ModalStack.Contains(this);
        if (stillOnNavigationStack || stillOnModalStack)
            return;

        DisposeVm();
    }

    private async void OnTalentPurchasesClicked(object? sender, EventArgs e)
    {
        if (_advance == null || !TalentPurchasesButton.IsEnabled)
            return;

        var session = LabyrintheSession.Shared;
        var version = session.Version;
        TalentPurchasesButton.IsEnabled = false;
        try
        {
            var offers = await GetTalentOffersAsync();
            var labels = offers.Select((offer, index) => $"{index + 1}. {offer.Label} ({offer.Terms.Cost} pts)").ToArray();
            if (labels.Length == 0)
                return;

            var choice = await DisplayActionSheet("Talent purchases", "Cancel", null, labels);
            var offerIndex = Array.IndexOf(labels, choice);
            if (offerIndex < 0)
                return;

            var offer = offers[offerIndex];
            labyItems.Services.Specialisations.ChoiceOption? talent = null;
            if (offer.Grant == null)
            {
                var talentLabels = offer.TalentOptions.Select((item, index) => $"{index + 1}. {item.Label}").ToArray();
                var title = offer.Id == MultiClassAcquisitionResolver.MasterScoutPurchaseId
                    ? "Select an owned Scout skill" : "Select a talent";
                var talentSelection = await DisplayActionSheet(title, "Cancel", null, talentLabels);
                var talentIndex = Array.IndexOf(talentLabels, talentSelection);
                if (talentIndex < 0)
                    return;
                talent = offer.TalentOptions[talentIndex];
            }

            string? powerId = null;
            var dynamicSelection = offer.Grant?.DynamicSelection
                ?? talent?.Grants.Select(grant => grant.DynamicSelection)
                    .OfType<labyItems.Models.Rules.DynamicPowerSelection>().SingleOrDefault();
            if (dynamicSelection is { } selection)
            {
                var powers = await DynamicPowerChoiceResolver.GetOptionsAsync(selection, _vm.Draft);
                var powerLabels = powers.Select((power, index) => $"{index + 1}. {power.DisplayName}").ToArray();
                if (powerLabels.Length == 0)
                {
                    await DisplayAlert("Talent purchase", "There are no eligible powers.", "OK");
                    return;
                }
                var powerChoice = await DisplayActionSheet("Select the power for this purchase", "Cancel", null, powerLabels);
                var powerIndex = Array.IndexOf(powerLabels, powerChoice);
                if (powerIndex < 0)
                    return;
                powerId = powers[powerIndex].Id;
            }

            var confirmation = offer.Id == MultiClassAcquisitionResolver.MasterScoutPurchaseId
                ? $"Spend {offer.Terms.Cost} points to add up to 3 ranks to {talent?.Label}, to a maximum of 12?"
                : $"Spend {offer.Terms.Cost} points?";
            if (!await DisplayAlert("Talent purchase", confirmation, "Purchase", "Cancel"))
                return;
            session.RequireVersion(version);
            if (offer.Id == MultiClassAcquisitionResolver.MasterScoutPurchaseId)
                await MultiClassAcquisitionResolver.PurchaseMasterScoutRanksAsync(_vm.Draft, talent?.Key);
            else
                await MultiRaceTalentResolver.PurchaseAsync(_vm.Draft, offer.Id, powerId, talent?.Key);
            session.RequireVersion(version);
            _advance.RefreshTalentPurchasePoints();
            TalentPurchasesButton.IsVisible = (await GetTalentOffersAsync()).Count > 0;
        }
        catch (Exception ex) when (session.Version == version)
        {
            RuntimeLog.Write("TALENT_PURCHASE", "Could not complete talent purchase.", ex);
            await DisplayAlert("Talent purchase", "The purchase could not be completed.", "OK");
        }
        catch (InvalidOperationException) when (session.Version != version)
        {
        }
        finally
        {
            TalentPurchasesButton.IsEnabled = true;
        }
    }

    private async Task<IReadOnlyList<labyItems.Models.Characters.TalentPurchaseOffer>> GetTalentOffersAsync()
    {
        var session = LabyrintheSession.Shared;
        var version = session.Version;
        var raceOffers = MultiRaceTalentResolver.GetAvailablePurchasesAsync(_vm.Draft);
        var scoutOffer = MultiClassAcquisitionResolver.GetAvailableMasterScoutPurchaseAsync(_vm.Draft);
        await Task.WhenAll(raceOffers, scoutOffer);
        session.RequireVersion(version);
        return scoutOffer.Result is { } offer ? [.. raceOffers.Result, offer] : raceOffers.Result;
    }

    private async void OnAbilityCardTapped(object? sender, TappedEventArgs e)
    {
        if (e.Parameter is not AdvanceAbilitySearchItemVm ability)
            return;

        _scrollPreserver.RecordItem(ability);
        await Navigation.PushAsync(new AbilityCardPage(ability.Ability));
    }

    private async void OnCancelClicked(object sender, EventArgs e)
    {
        _vm.ClearSelections();
        await CloseAsync();
    }

    private async void OnNextClicked(object sender, EventArgs e)
    {
        if (_vm.AllowSpecialisationSelection)
        {
            var preReqCheck = _vm.GetSelectionPrerequisiteIssues();
            if (preReqCheck.HasIssues)
            {
                var message = _vm.BuildMissingPrerequisiteMessage(preReqCheck);
                var shouldView = await DisplayAlert(
                    "Missing prerequisites",
                    message,
                    "View",
                    "Cancel");

                if (shouldView)
                    _vm.FocusMissingPrerequisites(preReqCheck);
                return;
            }

            var selectedAbilities = _vm.GetSelectedAbilities();
            var specialisationRequests = await _vm.BuildSpecialisationRequestsAsync(selectedAbilities);
            if (specialisationRequests.Count > 0)
            {
                var specialisationPage = new AdvanceAbilitySpecialisationPage(_vm.Draft, specialisationRequests);
                await Navigation.PushAsync(specialisationPage);
                var shouldCommit = await specialisationPage.Completion;
                if (!shouldCommit)
                    return;
            }
        }

        var abilities = _vm.GetSelectedAbilities();
        if (_advance != null && abilities.Any(ability =>
            string.Equals(ability.DisplayName?.Trim(), "Second Colour", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ability.DisplayName?.Trim(), "Second Color", StringComparison.OrdinalIgnoreCase)))
        {
            var options = _advance.GetSecondColourOptions();
            if (options.Count == 0)
            {
                await DisplayAlert("Second Colour", "No eligible colours are available.", "OK");
                return;
            }

            var colour = await DisplayActionSheet("Second Colour", "Cancel", null, options.ToArray());
            if (!options.Contains(colour, StringComparer.OrdinalIgnoreCase))
                return;
            _advance.SetSecondColour(colour);
        }

        _vm.CommitSelection(abilities);
        await CloseAsync();
    }

    private async Task CloseAsync()
    {
        DisposeVm();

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

    private void DisposeVm()
    {
        if (_disposed)
            return;

        _disposed = true;
        _vm.Dispose();
    }
}
