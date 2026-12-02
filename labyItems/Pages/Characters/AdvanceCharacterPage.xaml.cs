using labyItems.Models;
using labyItems.Models.Characters;
using labyItems.Controls;
using labyItems.Helpers;
using labyItems.Pages.Calculator;
using labyItems.Pages.Characters.ViewModels;
using labyItems.Services;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls.PlatformConfiguration;
using Microsoft.Maui.Controls.PlatformConfiguration.AndroidSpecific;
using AndroidConfig = Microsoft.Maui.Controls.PlatformConfiguration.Android;
using AndroidToolbarPlacement = Microsoft.Maui.Controls.PlatformConfiguration.AndroidSpecific.ToolbarPlacement;
using SpellCardPage = labyItems.Pages.SpellCard.SpellCard;
using MiracleCardPage = labyItems.Pages.MiracleCard.MiracleCard;
using EvocationCardPage = labyItems.Pages.EvocationCard.EvocationCard;
using AbilityCardPage = labyItems.Pages.AbilityCard.AbilityCard;
using ItemDetailCardPage = labyItems.Pages.ItemCard.ItemDetailCardPage;
namespace labyItems.Pages.Characters;

public partial class AdvanceCharacterPage : Microsoft.Maui.Controls.TabbedPage
{
    private readonly AdvanceCharacterVm _vm;
    private readonly AdvanceCharacterDetailsTabVm _detailsTabVm;
    private readonly AdvanceCharacterSpellsTabVm _spellsTabVm;
    private readonly AdvanceCharacterMiraclesTabVm _miraclesTabVm;
    private CancellationTokenSource? _appearingRefreshCts;
    private Page? _lastNonBackTab;
    private Page? _pendingInitialTab;
    private bool _isHandlingBackTabSelection;
    public AdvanceCharacterPage(Character character)
        : this(LiteDbService.ToDraft(character) ?? new CharacterDraft())
    {
        Title = string.Empty;
    }

    public AdvanceCharacterPage(CharacterDraft draft, AdvanceCharacterTab initialTab = AdvanceCharacterTab.Details)
    {
        InitializeComponent();
        _pendingInitialTab = initialTab switch
        {
            AdvanceCharacterTab.Spells => SpellsTab,
            AdvanceCharacterTab.Miracles => MiraclesTab,
            AdvanceCharacterTab.Items => ItemsTab,
            _ => null
        };
        Shell.SetNavBarIsVisible(this, false);
        NavigationPage.SetHasNavigationBar(this, false);
        NavigationPage.SetHasBackButton(this, false);
        Shell.SetBackButtonBehavior(this, CreateHiddenBackButtonBehavior());
        this.On<AndroidConfig>().SetIsSwipePagingEnabled(false);
        this.On<AndroidConfig>().SetToolbarPlacement(AndroidToolbarPlacement.Top);
        Title = string.Empty;
        var serviceProvider = Microsoft.Maui.Controls.Application.Current?.Handler?.MauiContext?.Services
            ?? throw new InvalidOperationException("Service provider is not available.");
        _vm = new AdvanceCharacterVm(
            draft,
            draftStore: new CharacterDraftStore(draft),
            domainService: serviceProvider.GetRequiredService<ICharacterAdvancementDomainService>(),
            tabVisibilityService: serviceProvider.GetRequiredService<IAdvancementTabVisibilityService>(),
            validationService: serviceProvider.GetRequiredService<IAdvancementValidationService>(),
            exportService: serviceProvider.GetRequiredService<IExportService>(),
            fileService: serviceProvider.GetRequiredService<IFileService>(),
            dataProvider: serviceProvider.GetRequiredService<IAdvanceCharacterDataProvider>(),
            abilityLookupService: serviceProvider.GetRequiredService<IAdvanceAbilityLookupService>(),
            abilityAvailabilityService: serviceProvider.GetRequiredService<IAbilityAvailabilityService>());

        _detailsTabVm = new AdvanceCharacterDetailsTabVm(_vm);
        _spellsTabVm = new AdvanceCharacterSpellsTabVm(_vm);
        _miraclesTabVm = new AdvanceCharacterMiraclesTabVm(_vm);

        BindingContext = _vm;
        BindTabContexts();
        CurrentPageChanged += OnCurrentPageChanged;
        ConfigureTabPageChrome(BackTab);
        ConfigureTabPageChrome(DetailsTab);
        ConfigureTabPageChrome(SpellsTab);
        ConfigureTabPageChrome(MiraclesTab);
        ConfigureTabPageChrome(ItemsTab);
        ApplyTabVisibility();
        QueuePlatformTabLayoutRefresh();

        UiDispatchHelper.RunFireAndForget(async () =>
        {
            await Task.Yield();
            await _vm.InitializeAsync().ConfigureAwait(false);
            await MainThread.InvokeOnMainThreadAsync(ApplyTabVisibility);
        }, "ADVANCE_CHARACTER_INIT");
    }

    private void ApplyTabVisibility()
    {
        var currentBeforeUpdate = CurrentPage;
        var desiredTabs = new List<Page> { BackTab, DetailsTab };
        if (_vm.ShowSpellsTab)
            desiredTabs.Add(SpellsTab);
        if (_vm.ShowEvilStairway)
            desiredTabs.Add(MiraclesTab);

        foreach (var page in Children.ToList())
        {
            if (!desiredTabs.Contains(page))
                Children.Remove(page);
        }

        for (var i = 0; i < desiredTabs.Count; i++)
        {
            var page = desiredTabs[i];
            ConfigureTabPageChrome(page);
            if (!Children.Contains(page))
            {
                Children.Insert(i, page);
                BindTabContext(page);
                continue;
            }

            var currentIndex = Children.IndexOf(page);
            if (currentIndex != i)
            {
                Children.Remove(page);
                Children.Insert(i, page);
            }
        }

        var fallbackPage = ResolveFallbackPage(currentBeforeUpdate, desiredTabs);
        if (fallbackPage != null && !ReferenceEquals(CurrentPage, fallbackPage))
            CurrentPage = fallbackPage;

        if (CurrentPage != null && !ReferenceEquals(CurrentPage, BackTab))
            _lastNonBackTab = CurrentPage;

        if (_pendingInitialTab != null && Children.Contains(_pendingInitialTab))
        {
            CurrentPage = _pendingInitialTab;
            _lastNonBackTab = _pendingInitialTab;
            _pendingInitialTab = null;
        }

        QueuePlatformTabLayoutRefresh();
    }

    private void BindTabContexts()
    {
        BindTabContext(DetailsTab);
        BindTabContext(SpellsTab);
        BindTabContext(MiraclesTab);
        BindTabContext(ItemsTab);
    }

    private void BindTabContext(Page page)
    {
        if (ReferenceEquals(page, BackTab))
            return;

        if (ReferenceEquals(page, DetailsTab))
            page.BindingContext = _detailsTabVm;
        else if (ReferenceEquals(page, SpellsTab))
            page.BindingContext = _spellsTabVm;
        else if (ReferenceEquals(page, MiraclesTab))
            page.BindingContext = _miraclesTabVm;
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _appearingRefreshCts?.Cancel();
        try
        {
            _vm.PersistDraft();
        }
        catch (Exception ex)
        {
            RuntimeLog.Write("ADVANCE_PERSIST_DRAFT", "Failed persisting advancement draft during OnDisappearing.", ex);
        }
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        Shell.SetNavBarIsVisible(this, false);
        NavigationPage.SetHasNavigationBar(this, false);
        NavigationPage.SetHasBackButton(this, false);
        Shell.SetBackButtonBehavior(this, CreateHiddenBackButtonBehavior());

        foreach (var page in Children)
            ConfigureTabPageChrome(page);

        QueuePlatformTabLayoutRefresh();
        _appearingRefreshCts?.Cancel();
        _appearingRefreshCts = new CancellationTokenSource();
        _ = RefreshAfterAppearingAsync(_appearingRefreshCts.Token);
    }

    private async Task RefreshAfterAppearingAsync(CancellationToken token)
    {
        try
        {
            await Task.Yield();
            if (token.IsCancellationRequested)
                return;

            await _vm.RefreshMultiClassesAsync();
            if (token.IsCancellationRequested)
                return;

            await Task.Yield();
            await _vm.RefreshMultiRaceAsync();
            if (token.IsCancellationRequested)
                return;

            await Task.Yield();
            _vm.RefreshItems();
            ApplyTabVisibility();
        }
        catch (Exception ex)
        {
            RuntimeLog.Write("ADVANCE_APPEAR_REFRESH", "Failed to refresh advancement tabs on appearing.", ex);
        }
    }

    private Page? ResolveFallbackPage(Page? currentBeforeUpdate, IReadOnlyCollection<Page> desiredTabs)
    {
        if (currentBeforeUpdate != null
            && desiredTabs.Contains(currentBeforeUpdate)
            && !ReferenceEquals(currentBeforeUpdate, BackTab))
        {
            return currentBeforeUpdate;
        }

        if (_lastNonBackTab != null && desiredTabs.Contains(_lastNonBackTab))
            return _lastNonBackTab;

        if (desiredTabs.Contains(DetailsTab))
            return DetailsTab;

        return desiredTabs.FirstOrDefault(page => !ReferenceEquals(page, BackTab))
               ?? desiredTabs.FirstOrDefault();
    }

    private void OnCurrentPageChanged(object? sender, EventArgs e)
    {
        if (CurrentPage == null)
            return;

        if (ReferenceEquals(CurrentPage, BackTab))
        {
            _ = HandleBackTabSelectionAsync();
            return;
        }

        _lastNonBackTab = CurrentPage;
    }

    private async Task HandleBackTabSelectionAsync()
    {
        if (_isHandlingBackTabSelection)
            return;

        _isHandlingBackTabSelection = true;
        try
        {
            var returnTab = _lastNonBackTab != null && Children.Contains(_lastNonBackTab)
                ? _lastNonBackTab
                : (Children.Contains(DetailsTab) ? DetailsTab : Children.FirstOrDefault());

            if (returnTab != null && !ReferenceEquals(CurrentPage, returnTab))
                CurrentPage = returnTab;

            if (Navigation.NavigationStack.Count > 1)
            {
                await Navigation.PopAsync();
                return;
            }

            if (Shell.Current != null)
                await Shell.Current.GoToAsync("..");
        }
        finally
        {
            _isHandlingBackTabSelection = false;
        }
    }

    private async void OnViewSpellDetailsClicked(object sender, EventArgs e)
    {
        var parameter = sender switch
        {
            Microsoft.Maui.Controls.Button button => button.CommandParameter,
            ListItemRowView row => row.ActionCommandParameter,
            _ => null
        };
        if (parameter is not SpellEntryVm entry)
            return;

        var spell = _vm.FindSpellByName(entry.Draft.Name);
        if (spell == null)
            return;

        await Navigation.PushAsync(new SpellCardPage(spell));
    }

    private async void OnViewMiracleDetailsClicked(object sender, EventArgs e)
    {
        var parameter = sender switch
        {
            Microsoft.Maui.Controls.Button button => button.CommandParameter,
            ListItemRowView row => row.ActionCommandParameter,
            _ => null
        };
        if (parameter is not MiracleEntryVm entry)
            return;

        var miracle = _vm.FindMiracleByName(entry.Draft.Name);
        if (miracle == null)
            return;

        await Navigation.PushAsync(new MiracleCardPage(miracle));
    }

    private async void OnViewEvocationDetailsClicked(object sender, EventArgs e)
    {
        var parameter = sender switch
        {
            Microsoft.Maui.Controls.Button button => button.CommandParameter,
            ListItemRowView row => row.ActionCommandParameter,
            _ => null
        };
        if (parameter is not EvocationEntryVm entry)
            return;

        var evocation = _vm.FindEvocationByName(entry.Draft.Name);
        if (evocation == null)
            return;

        await Navigation.PushAsync(new EvocationCardPage(evocation));
    }

    private async void OnViewAbilityDetailsClicked(object sender, EventArgs e)
    {
        var parameter = sender switch
        {
            Microsoft.Maui.Controls.Button button => button.CommandParameter,
            ListItemRowView row => row.ActionCommandParameter,
            _ => null
        };
        if (parameter is not AbilityEntryVm entry)
            return;

        var ability = await _vm.FindAbilityByNameAsync(entry.Name);
        if (ability == null)
            return;

        await Navigation.PushAsync(new AbilityCardPage(ability));
    }

    private async void OnManagePathClicked(object sender, EventArgs e)
    {
        if (sender is Microsoft.Maui.Controls.Button { IsEnabled: true } button)
        {
            button.IsEnabled = false;
            try
            {
                await EditPathAsync();
            }
            finally
            {
                button.IsEnabled = true;
            }
        }
    }

    private async Task EditPathAsync()
    {
        var session = LabyrintheSession.Shared;
        var version = session.Version;
        try
        {
            var draft = _vm.Draft;
            var offers = await PathAcquisitionService.GetOffersAsync(draft);
            if (draft.Path != null)
            {
                var actions = new List<string> { "Remove Path" };
                if (offers.Count > 0)
                    actions.Insert(0, "Edit Path");
                var advancedOffers = PathPowerRules.GetAdvancedManticOffers(draft);
                if (advancedOffers.Count > 0)
                    actions.Add("Advanced mantic purchases");
                var action = await DisplayActionSheet("Path", "Cancel", null, actions.ToArray());
                if (action == "Advanced mantic purchases")
                {
                    var purchaseLabels = advancedOffers.Select(offer => $"{offer.Label} · {offer.Cost} pts").ToArray();
                    var selected = Array.IndexOf(purchaseLabels,
                        await DisplayActionSheet("Advanced mantic purchases", "Cancel", null, purchaseLabels));
                    if (selected >= 0)
                    {
                        var entitlement = advancedOffers[selected];
                        if (await DisplayAlert(entitlement.Label, $"Spend {entitlement.Cost} points?", "Purchase", "Cancel"))
                        {
                            session.Publish(version, () => PathPowerRules.PurchaseAdvancedManticEntitlement(draft, entitlement.Key));
                            _vm.RefreshTalentPurchasePoints();
                        }
                    }
                    return;
                }
                if (action == "Remove Path")
                {
                    if (!await DisplayAlert("Remove Path", "Remove the Path, its acquired class levels and its advanced purchases?", "Remove", "Cancel"))
                        return;
                    session.Publish(version, () => PathAcquisitionService.Remove(draft));
                    await _vm.RefreshMultiClassesAsync();
                    return;
                }
                if (action != "Edit Path")
                    return;
            }

            if (offers.Count == 0)
            {
                await DisplayAlert("Path unavailable",
                    "A standard Path requires table 7, a qualifying Wizard or Priest class, an alignment, and a published class cost. Finish any class currently below sixth level or at seventh level first. Wizards also need a selected colour.",
                    "OK");
                return;
            }

            var labels = offers.Select(offer => $"{offer.FromClass} → {offer.ToClass}").ToArray();
            var routeIndex = offers.Count == 1 ? 0 : Array.IndexOf(labels,
                await DisplayActionSheet("Choose Path", "Cancel", null, labels));
            if (routeIndex < 0)
                return;
            var offer = offers[routeIndex];

            var colours = offer.Colours.Select(colour => colour.ToString()).ToArray();
            var colourIndex = colours.Length == 1 ? 0 : Array.IndexOf(colours,
                await DisplayActionSheet("Path colour", "Cancel", null, colours));
            if (colourIndex < 0)
                return;

            var levels = Enumerable.Range(1, offer.ClassCostsByLevel.Count)
                .Select(level => $"Level {level} · {offer.GetCost(level)} pts").ToArray();
            var levelIndex = Array.IndexOf(levels, await DisplayActionSheet("Path level", "Cancel", null, levels));
            if (levelIndex < 0)
                return;
            var selectedLevel = levelIndex + 1;

            if (!await DisplayAlert("Confirm Path",
                    $"{offer.ToClass} level {selectedLevel}, {colours[colourIndex]} magic, {draft.Alignment?.Moral} spirits. Total {offer.GetCost(selectedLevel)} points, including the 25-point Path cost.",
                    "Confirm", "Cancel"))
                return;

            session.RequireVersion(version);
            await PathAcquisitionService.ApplyAsync(draft, offer, selectedLevel, offer.Colours[colourIndex]);
            session.RequireVersion(version);
            await _vm.RefreshMultiClassesAsync();
        }
        catch (InvalidOperationException) when (session.Version != version)
        {
        }
        catch (Exception ex)
        {
            RuntimeLog.Write("PATH_EDITOR", "Failed to update the character's Path.", ex);
            if (session.Version == version)
                await DisplayAlert("Path", "The Path could not be updated.", "OK");
        }
    }

    private async void OnEditPowerAllocationClicked(object sender, EventArgs e)
    {
        if (sender is not Microsoft.Maui.Controls.Button { IsEnabled: true } button)
            return;

        var session = LabyrintheSession.Shared;
        var version = session.Version;
        button.IsEnabled = false;
        try
        {
            var draft = _vm.Draft;
            var offers = await CharacterPowerAllocationService.GetOffersAsync(draft);
            session.RequireVersion(version);
            if (offers.Count == 0)
            {
                await DisplayAlert("Daily power allocation", "You have no eligible multiclass allocations.", "OK");
                return;
            }

            var choice = offers.Count == 1 ? offers[0].Source : await DisplayActionSheet(
                "Daily power allocation", "Cancel", null, offers.Select(offer => offer.Source).ToArray());
            var offer = offers.FirstOrDefault(item => item.Source == choice);
            if (offer == null)
                return;

            var selected = await EditPowerAllocationAsync(draft, offer);
            if (selected == null)
                return;

            session.Publish(version, () =>
            {
                draft.DailyPowerAllocations ??= new(StringComparer.OrdinalIgnoreCase);
                draft.DailyPowerAllocations[offer.Source] = selected;
            });
        }
        catch (InvalidOperationException) when (session.Version != version)
        {
        }
        catch (Exception exception)
        {
            RuntimeLog.Write("POWER_ALLOCATION", "Could not update the character's daily allocation.", exception);
            if (session.Version == version)
                await DisplayAlert("Daily power allocation", "The allocation could not be updated.", "OK");
        }
        finally
        {
            button.IsEnabled = true;
        }
    }

    private async Task<DailyPowerAllocation?> EditPowerAllocationAsync(CharacterDraft draft, PowerAllocationOffer offer)
    {
        const string innatesOption = "Choose innate uses";
        var poolLabel = offer.Definition.PoolByLevel.Count >= offer.Level
            ? $"Use {offer.Definition.PoolByLevel[offer.Level - 1]} additional power points"
            : null;
        var mode = poolLabel == null ? innatesOption : await DisplayActionSheet(offer.Source, "Cancel", null,
            poolLabel, innatesOption);
        if (poolLabel != null && mode == poolLabel)
        {
            var restriction = offer.Definition.PoolUseRestriction;
            return restriction == null || await DisplayAlert(offer.Source, restriction, "Confirm", "Cancel")
                ? new DailyPowerAllocation() : null;
        }
        if (mode != innatesOption)
            return null;

        var previous = draft.DailyPowerAllocations?.GetValueOrDefault(offer.Source);
        var uses = previous is { ChooseInnates: true }
            ? new Dictionary<string, int>(previous.Uses, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        ResolvedPowerAllocation? Resolve() => PowerAllocationResolver.Resolve(offer.Definition, offer.Level, true,
            uses, offer.CastablePowers, draft);
        if (Resolve() == null)
            uses.Clear();

        var indexedPowers = offer.CastablePowers.Select((power, index) => (power, index)).ToArray();
        while (Resolve() is { } result)
        {
            const string finish = "Save innate allocation";
            var labels = indexedPowers.Select(pair =>
                $"{pair.index + 1}. {pair.power.DisplayName} · cost {pair.power.Level} · {uses.GetValueOrDefault(pair.power.Id)} uses").ToArray();
            var action = await DisplayActionSheet($"{offer.Source} · {result.RemainingBudget} of {result.InnateBudget} remaining",
                "Cancel", null, labels.Prepend(finish).ToArray());
            if (action == finish)
                return new DailyPowerAllocation { ChooseInnates = true, Uses = uses };

            var index = Array.IndexOf(labels, action);
            if (index < 0)
                return null;

            var power = indexedPowers[index].power;
            var count = uses.GetValueOrDefault(power.Id);
            var maximum = count + result.RemainingBudget / power.Level;
            var response = await DisplayPromptAsync(power.DisplayName,
                $"Daily uses from 0 to {maximum}", "Apply", "Cancel", initialValue: count.ToString(), keyboard: Keyboard.Numeric);
            if (response == null)
                continue;
            if (!int.TryParse(response, out var value) || value < 0 || value > maximum)
            {
                await DisplayAlert(offer.Source, $"Enter a number from 0 to {maximum}.", "OK");
                continue;
            }

            if (value == 0)
                uses.Remove(power.Id);
            else
                uses[power.Id] = value;
        }

        return null;
    }

    private async void OnOpenMultiClassWizardClicked(object sender, EventArgs e)
        => await NavigateWithSectionLoaderAsync(
            MultiClassActionRow,
            () => Navigation.PushAsync(new MultiClassWizardPage(_vm.Draft)));

    private async void OnOpenMultiRaceWizardClicked(object sender, EventArgs e)
        => await NavigateWithSectionLoaderAsync(
            MultiRaceActionRow,
            () => Navigation.PushAsync(new MultiRaceWizardPage(_vm.Draft)));

    private async void OnOpenAbilitySearchClicked(object sender, EventArgs e)
        => await NavigateWithSectionLoaderAsync(
            AbilitiesActionRow,
            () => Navigation.PushAsync(new AdvanceAbilitySearchPage(_vm)));

    private async void OnOpenListSearchClicked(object sender, EventArgs e)
    {
        if (sender is not Microsoft.Maui.Controls.Button button)
            return;

        var searchVm = button.CommandParameter switch
        {
            SpellListVm spells => AdvanceListSearchVm.ForSpells(spells),
            _ => null
        };
        if (searchVm == null)
            return;

        await Navigation.PushAsync(new AdvanceListSearchPage(searchVm));
    }

    private async void OnAddEvilStairwayMiracleClicked(object sender, EventArgs e)
    {
        if (_vm.EvilStairway is not { } stairway)
            return;

        var session = LabyrintheSession.Shared;
        var version = session.Version;
        var options = stairway.FilteredOptions.Values.ToLookup(option => option.Name, StringComparer.OrdinalIgnoreCase);
        var page = new Pages.Search.GlobalSearchPage(new Models.Search.GlobalSearchPickerOptions
        {
            Kind = Models.Search.GlobalSearchKind.Miracle,
            Title = "Add Evil Stairway miracle",
            AllowedNames = options.Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase),
            SelectionOptions = new Models.Search.SelectionOptions { SelectionType = Models.Search.SelectionType.Single }
        });
        var selected = (await page.PickAsync(Navigation)).FirstOrDefault();
        if (session.Version != version || selected == null || !options.Contains(selected.Name))
            return;

        stairway.SelectedMiracleOption = options[selected.Name].First();
        if (stairway.AddSelectedCommand.CanExecute(null))
            stairway.AddSelectedCommand.Execute(null);
    }

    private async void OnOpenIspItemCalculatorClicked(object sender, EventArgs e)
        => await NavigateWithSectionLoaderAsync(
            IspItemActionRow,
            () => OpenIspItemCalculatorAsync());

    private async void OnOpenMonsterPointCalculatorClicked(object sender, EventArgs e)
        => await NavigateWithSectionLoaderAsync(
            MpItemActionRow,
            () => OpenMonsterPointCalculatorAsync());

    private async void OnEditItemClicked(object sender, EventArgs e)
    {
        if (sender is not Microsoft.Maui.Controls.Button button
            || button.CommandParameter is not CharacterItemEntryVm entry
            || entry.Item == null)
        {
            return;
        }

        await NavigateWithSectionLoaderAsync(
            IspItemActionRow,
            () => ItemDisplayHelper.IsMonsterPointItem(entry.Item)
                ? OpenMonsterPointCalculatorAsync(entry.Item)
                : OpenIspItemCalculatorAsync(entry.Item));
    }

    private async void OnViewItemInfoClicked(object sender, EventArgs e)
    {
        if (sender is not Microsoft.Maui.Controls.Button button
            || button.CommandParameter is not CharacterItemEntryVm entry
            || entry.Item == null)
        {
            return;
        }

        await Navigation.PushAsync(new ItemDetailCardPage(entry.Item));
    }

    private async void OnEditMultiRaceClicked(object sender, EventArgs e)
    {
        if (sender is not Microsoft.Maui.Controls.Button button
            || button.CommandParameter is not MultiRaceEntryVm entry)
        {
            return;
        }

        await Navigation.PushAsync(new MultiRaceWizardPage(
            _vm.Draft,
            preselectedMultiRaceKey: entry.Key,
            openDetailStep: true));
    }

    private async void OnRemoveMultiRaceClicked(object sender, EventArgs e)
    {
        if (sender is not Microsoft.Maui.Controls.Button button
            || button.CommandParameter is not MultiRaceEntryVm entry)
        {
            return;
        }

        await _vm.RemoveMultiRaceAsync(entry);
    }

    private async void OnViewMultiRaceInfoClicked(object sender, EventArgs e)
    {
        if (sender is not Microsoft.Maui.Controls.Button button
            || button.CommandParameter is not MultiRaceEntryVm entry)
        {
            return;
        }

        var options = _vm.GetMultiRaceAbilityDetails(entry)
            .Where(option => option.IsValid)
            .ToList();
        if (options.Count == 0)
            return;

        MultiClassAbilityLinkVm? selected = null;
        if (options.Count == 1)
        {
            selected = options[0];
        }
        else
        {
            var labels = options.Select(option => option.DisplayName).ToArray();
            var picked = await DisplayActionSheet(entry.Name, "Cancel", null, labels);
            if (string.IsNullOrWhiteSpace(picked) || picked.Equals("Cancel", StringComparison.OrdinalIgnoreCase))
                return;

            selected = options.FirstOrDefault(option =>
                option.DisplayName.Equals(picked, StringComparison.OrdinalIgnoreCase));
        }

        if (selected == null)
            return;

        var ability = await ResolveAbilityAsync(selected.LookupKey);
        if (ability == null
            && !string.Equals(selected.LookupKey, selected.DisplayName, StringComparison.OrdinalIgnoreCase))
        {
            ability = await ResolveAbilityAsync(selected.DisplayName);
        }

        if (ability == null)
        {
            await DisplayAlert("No Ability Card", $"Could not find a detail card for \"{selected.DisplayName}\".", "OK");
            return;
        }

        await Navigation.PushAsync(new AbilityCardPage(ability));
    }

    private async void OnEditMultiClassClicked(object sender, EventArgs e)
    {
        if (sender is not Microsoft.Maui.Controls.Button button
            || button.CommandParameter is not MultiClassEntryVm entry)
        {
            return;
        }

        if (string.Equals(_vm.Draft.Path?.ToClass, entry.Key, StringComparison.OrdinalIgnoreCase))
        {
            await EditPathAsync();
            return;
        }

        await Navigation.PushAsync(new MultiClassWizardPage(
            _vm.Draft,
            preselectedMultiClassKey: entry.Key,
            openDetailStep: true));
    }

    private async void OnRemoveMultiClassClicked(object sender, EventArgs e)
    {
        if (sender is not Microsoft.Maui.Controls.Button button
            || button.CommandParameter is not MultiClassEntryVm entry)
        {
            return;
        }

        if (string.Equals(_vm.Draft.Path?.ToClass, entry.Key, StringComparison.OrdinalIgnoreCase)
            || string.Equals(_vm.Draft.Path?.FromClass, entry.Key, StringComparison.OrdinalIgnoreCase))
        {
            await DisplayAlert("Path", "Remove the Path before removing either of its classes.", "OK");
            return;
        }

        await _vm.RemoveMultiClassAsync(entry);
    }

    private async void OnViewMultiClassInfoClicked(object sender, EventArgs e)
    {
        if (sender is not Microsoft.Maui.Controls.Button button
            || button.CommandParameter is not MultiClassEntryVm entry)
        {
            return;
        }

        var options = _vm.GetMultiClassAbilityDetails(entry)
            .Where(option => option.IsValid)
            .ToList();
        if (options.Count == 0)
            return;

        MultiClassAbilityLinkVm? selected = null;
        if (options.Count == 1)
        {
            selected = options[0];
        }
        else
        {
            var labels = options.Select(option => option.DisplayName).ToArray();
            var picked = await DisplayActionSheet(entry.Name, "Cancel", null, labels);
            if (string.IsNullOrWhiteSpace(picked) || picked.Equals("Cancel", StringComparison.OrdinalIgnoreCase))
                return;

            selected = options.FirstOrDefault(option =>
                option.DisplayName.Equals(picked, StringComparison.OrdinalIgnoreCase));
        }

        if (selected == null)
            return;

        var ability = await ResolveAbilityAsync(selected.LookupKey);
        if (ability == null
            && !string.Equals(selected.LookupKey, selected.DisplayName, StringComparison.OrdinalIgnoreCase))
        {
            ability = await ResolveAbilityAsync(selected.DisplayName);
        }

        if (ability == null)
        {
            await DisplayAlert("No Ability Card", $"Could not find a detail card for \"{selected.DisplayName}\".", "OK");
            return;
        }

        await Navigation.PushAsync(new AbilityCardPage(ability));
    }

    private Task OpenIspItemCalculatorAsync(Item? existingItem = null)
        => new CharacterItemEditor(this, _vm).OpenIspItemCalculatorAsync(existingItem);

    private Task OpenMonsterPointCalculatorAsync(Item? existingItem = null)
        => new CharacterItemEditor(this, _vm).OpenMonsterPointCalculatorAsync(existingItem);

    private static async Task NavigateWithSectionLoaderAsync(
        AdvanceSectionActionRow? row,
        Func<Task> navigationAction)
    {
        if (row != null)
        {
            row.IsLoading = true;
            await Task.Yield();
            await Task.Delay(1);
        }

        try
        {
            await navigationAction();
        }
        finally
        {
            if (row != null)
                row.IsLoading = false;
        }
    }

    private static async Task<EvolutionService.AbilityResult?> ResolveAbilityAsync(string key)
    {
        var byIndex = await AbilityDetailsLookupService.FindByIndexAsync(key);
        if (byIndex != null)
            return byIndex;

        var fromSpecialisation = await DetailCardLookupService.FindSpecialisationAbilityAsync(key);
        if (fromSpecialisation.Ability == null)
            return null;

        return ToAbilityResult(fromSpecialisation.Ability, fromSpecialisation.Key, key);
    }

    private static EvolutionService.AbilityResult ToAbilityResult(
        AbilityDefinition source,
        string resolvedKey,
        string requestedKey)
    {
        var name = (source.Name ?? string.Empty).Trim();
        if (name.Length == 0)
            name = (resolvedKey ?? string.Empty).Trim();
        if (name.Length == 0)
            name = (requestedKey ?? string.Empty).Trim();
        if (name.Length == 0)
            name = "Ability";

        return new EvolutionService.AbilityResult
        {
            Index = name,
            DisplayName = name,
            Description = source.Effect ?? string.Empty,
            Cost = 0,
            Table = 0,
            Available = source.Source ?? "ALL",
            CanBuyMultiple = false,
            PreReqs = source.PreReqs is { Count: > 0 } preReqs
                ? preReqs
                : Array.Empty<string>(),
            MaxAvailable = source.Count
        };
    }

    private static void ConfigureTabPageChrome(Page page)
    {
        Shell.SetNavBarIsVisible(page, false);
        NavigationPage.SetHasNavigationBar(page, false);
        NavigationPage.SetHasBackButton(page, false);
        Shell.SetBackButtonBehavior(page, CreateHiddenBackButtonBehavior());
    }

    private static BackButtonBehavior CreateHiddenBackButtonBehavior()
        => new() { IsVisible = false };

    private void QueuePlatformTabLayoutRefresh()
    {
        UiDispatchHelper.BeginOnMainThread(() =>
            UiDispatchHelper.RunFireAndForget(
                async () =>
                {
                    await Task.Delay(10);
                    ApplyPlatformTabLayoutTweaks();
                    await Task.Delay(60);
                    ApplyPlatformTabLayoutTweaks();
                },
                "ADVANCE_CHARACTER_TAB_LAYOUT_REFRESH"));
    }

    partial void ApplyPlatformTabLayoutTweaks();
}
