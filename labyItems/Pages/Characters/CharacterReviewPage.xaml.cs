using labyItems.Pages.NonStandard;
using System.Collections.ObjectModel;
using System.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Graphics;
using labyItems.Helpers;
using labyItems.Controls;
using labyItems.Models;
using labyItems.Models.Characters;
using labyItems.Models.ViewModels;
using labyItems.Pages;
using labyItems.Pages.Battleboard;
using labyItems.Pages.Calculator;
using labyItems.Pages.Characters.ViewModels;
using labyItems.Pages.ItemCard;
using labyItems.Services;
using SpellCardPage = labyItems.Pages.SpellCard.SpellCard;
using MiracleCardPage = labyItems.Pages.MiracleCard.MiracleCard;
using EvocationCardPage = labyItems.Pages.EvocationCard.EvocationCard;

namespace labyItems.Pages.Characters;

public partial class CharacterReviewPage : ContentPage
{
    private readonly WizardVm _vm;
    private readonly AdvanceCharacterVm _advanceVm;
    private readonly CharacterDraft _draft;
    private readonly Character _character;
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private CancellationTokenSource? _refreshCts;
    private bool _isNavigatingBack;
    private bool _isActionMenuExpanded;
    private bool _isActionMenuAnimating;
    private bool _isSectionAnimating;
    private bool _advanceReviewInitialized;
    private bool _initializingReviewVitae;
    private readonly HashSet<string> _loadedReviewSections = new();
    private readonly long _accountVersion = LabyrintheSession.Shared.Version;
    private readonly CharacterSpendService _spendService = new();
    private CharacterSpend? _selectedSpend;
    private bool _guildProjectionsDirty;
    private bool _guildMembershipSavePending;
    private bool _savingGuilds;
    private HashSet<string>? _guildsBeforeManage;
    private HashSet<string>? _activeGuildsBeforeManage;
    private bool _openingGuildEditor;
    private string _selectedSpendName = string.Empty;
    private string _reviewedSpendName;
    private string _selectedReviewSection = ReviewSectionKeys.Details;

    public ObservableCollection<ReviewSectionVm> AvailableReviewSections { get; } = new();
    public ObservableCollection<ReviewGroupVm> SpellReviewGroups { get; } = new();
    public ObservableCollection<ReviewEntryVm> SpecialistReviewEntries { get; } = new();
    public ObservableCollection<ReviewEntryVm> TeachingScrollReviewEntries { get; } = new();
    private bool _openingSpellSearch;
    private bool _returningFromSpellSearch;
    private bool _spellSelectionsChanged;
    private int TeachingScrollSlots => CharacterProgressionTables.GetTeachingScrollSlots(_draft.Points);
    public string TeachingScrollSummary => $"Slots used: {_draft.TeachingScrolls?.Count ?? 0}/{TeachingScrollSlots}";
    public AdvanceCharacterVm SpellSlotSummary => _advanceVm;
    public bool HasSpecialistReview => SpecialistReviewEntries.Count > 0 || _advanceVm.ShowSpecialistSlotsBar;
    public ObservableCollection<ReviewGroupVm> MiracleReviewGroups { get; } = new();
    public ObservableCollection<ReviewGroupVm> EvocationReviewGroups { get; } = new();
    public ObservableCollection<ReviewGroupVm> NeuronicReviewGroups { get; } = new();
    public ObservableCollection<ReviewEntryVm> ItemReviewEntries { get; } = new();
    public ObservableCollection<string> AvailableSpendNames { get; } = new();
    public ObservableCollection<GuildReviewSummaryRowVm> SelectedGuildRows { get; } = new();
    public System.Windows.Input.ICommand EditGuildChoicesCommand { get; }
    public System.Windows.Input.ICommand ToggleGuildActivityCommand { get; }
    public ObservableCollection<CharacterSpendRowVm> SpendRows { get; } = new();

    public string SelectedSpendName
    {
        get => _selectedSpendName;
        set
        {
            var next = (value ?? string.Empty).Trim();
            if (string.Equals(_selectedSpendName, next, StringComparison.OrdinalIgnoreCase))
                return;
            _selectedSpendName = next;
            OnPropertyChanged();
        }
    }

    public bool HasSelectedSpendRows => SpendRows.Any(row => row.IsSelected);

    public bool IsDetailsSelected => _selectedReviewSection == ReviewSectionKeys.Details;
    public bool IsSpendsSelected => _selectedReviewSection == ReviewSectionKeys.Spends;
    public bool IsSpellsSelected => _selectedReviewSection == ReviewSectionKeys.Spells;
    public bool IsMiraclesSelected => _selectedReviewSection == ReviewSectionKeys.Miracles;
    public bool IsEvocationsSelected => _selectedReviewSection == ReviewSectionKeys.Evocations;
    public bool IsNeuronicsSelected => _selectedReviewSection == ReviewSectionKeys.Neuronics;
    public bool IsItemsSelected => _selectedReviewSection == ReviewSectionKeys.Items;

    public bool HasSpellReviewGroups => SpellReviewGroups.Count > 0;
    public bool HasMiracleReviewGroups => MiracleReviewGroups.Count > 0;
    public bool HasEvocationReviewGroups => EvocationReviewGroups.Count > 0;
    public bool HasNeuronicReviewGroups => NeuronicReviewGroups.Count > 0;
    public bool HasItemReviewEntries => ItemReviewEntries.Count > 0;

    public CharacterReviewPage(Character character)
    {
        EditGuildChoicesCommand = new Command<GuildReviewSummaryRowVm>(async row => await EditGuildChoicesAsync(row));
        ToggleGuildActivityCommand = new Command<GuildReviewSummaryRowVm>(async row =>
            await ChangeGuildMembershipAsync(row, _vm.GuildsVm.ToggleReviewGuildActivity));
        _character = character;
        _draft = LiteDbService.ToDraft(character) ?? new CharacterDraft();
        if (_draft.Spends?.Count > 0)
            _spendService.LoadSelectedAdvancement(_draft);
        _reviewedSpendName = _draft.SelectedSpendName;
        _vm = new WizardVm(
            _draft,
            runBuilderStartupPipeline: false,
            runInitialSync: false,
            reviewGuildMembership: true);

        var serviceProvider = Application.Current?.Handler?.MauiContext?.Services
            ?? throw new InvalidOperationException("Service provider is not available.");
        _advanceVm = new AdvanceCharacterVm(
            _draft,
            draftStore: new CharacterDraftStore(_draft),
            domainService: serviceProvider.GetRequiredService<ICharacterAdvancementDomainService>(),
            tabVisibilityService: serviceProvider.GetRequiredService<IAdvancementTabVisibilityService>(),
            validationService: serviceProvider.GetRequiredService<IAdvancementValidationService>(),
            exportService: serviceProvider.GetRequiredService<IExportService>(),
            fileService: serviceProvider.GetRequiredService<IFileService>(),
            dataProvider: serviceProvider.GetRequiredService<IAdvanceCharacterDataProvider>(),
            abilityLookupService: serviceProvider.GetRequiredService<IAdvanceAbilityLookupService>(),
            abilityAvailabilityService: serviceProvider.GetRequiredService<IAbilityAvailabilityService>());

        // Root-page bindings can run during XAML construction on Mac Catalyst.
        InitializeComponent();
        ApplyActionButtonOrdering(ExpandedActionsPanel);

        Title = string.IsNullOrWhiteSpace(_draft.Name) ? "Character" : _draft.Name;
        BindingContext = this;
        DetailsSectionView.BindingContext = _vm;
        DetailsSectionView.ConfigureVitae(_advanceVm);
        _advanceVm.PropertyChanged += (_, args) =>
        {
            if (!_initializingReviewVitae && args.PropertyName == nameof(AdvanceCharacterVm.CurrentVitae))
                LiteDbService.UpsertDraft(_draft);
        };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_returningFromSpellSearch)
        {
            _returningFromSpellSearch = false;
            if (_spellSelectionsChanged && LabyrintheSession.Shared.Version == _accountVersion)
                RefreshSpellSelectionRows();
            _spellSelectionsChanged = false;
            return;
        }

        await RefreshReviewSafelyAsync();
    }

    protected override void OnDisappearing()
    {
        CancelRefresh();
        base.OnDisappearing();
    }

    protected override bool OnBackButtonPressed()
    {
        if (_isActionMenuExpanded)
        {
            _ = CollapseActionMenuAsync();
            return true;
        }

        return base.OnBackButtonPressed();
    }

    private async void OnBackClicked(object sender, EventArgs e)
    {
        if (_isNavigatingBack)
            return;

        _isNavigatingBack = true;
        try
        {
            await CloseActionMenuIfOpenAsync();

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
            _isNavigatingBack = false;
        }
    }

    private async void OnOverflowTapped(object sender, EventArgs e)
    {
        if (_isActionMenuExpanded)
            await CollapseActionMenuAsync();
        else
            await ExpandActionMenuAsync();
    }

    private async void OnActionBackdropTapped(object sender, TappedEventArgs e)
    {
        await CollapseActionMenuAsync();
    }

    private async Task ExpandActionMenuAsync()
    {
        if (_isActionMenuAnimating || _isActionMenuExpanded)
            return;

        _isActionMenuAnimating = true;
        try
        {
            _isActionMenuExpanded = true;
            ActionBackdrop.IsVisible = true;
            ActionBackdrop.InputTransparent = false;
            ExpandedActionsPanel.IsVisible = true;
            ExpandedActionsPanel.Opacity = 0;
            ExpandedActionsPanel.TranslationY = -8;

            await Task.WhenAll(
                CardExpandAnimationHelper.FadeAsync(ActionBackdrop, 1),
                CardExpandAnimationHelper.FadeAsync(ExpandedActionsPanel, 1),
                CardExpandAnimationHelper.TranslateYAsync(ExpandedActionsPanel, 0));
        }
        finally
        {
            _isActionMenuAnimating = false;
        }
    }

    private async Task CollapseActionMenuAsync()
    {
        if (_isActionMenuAnimating || !_isActionMenuExpanded)
            return;

        _isActionMenuAnimating = true;
        try
        {
            _isActionMenuExpanded = false;

            await Task.WhenAll(
                CardExpandAnimationHelper.FadeAsync(ActionBackdrop, 0),
                CardExpandAnimationHelper.FadeAsync(ExpandedActionsPanel, 0),
                CardExpandAnimationHelper.TranslateYAsync(ExpandedActionsPanel, -8));

            ActionBackdrop.IsVisible = false;
            ActionBackdrop.InputTransparent = true;
            ExpandedActionsPanel.IsVisible = false;
            ExpandedActionsPanel.TranslationY = 0;
        }
        finally
        {
            _isActionMenuAnimating = false;
        }
    }

    private async Task CloseActionMenuIfOpenAsync()
    {
        if (_isActionMenuExpanded)
            await CollapseActionMenuAsync();
    }

    private VisualElement? ResolveSectionView(string key)
    {
        return key switch
        {
            ReviewSectionKeys.Details => DetailsSectionView,
            ReviewSectionKeys.Spends => SpendsSectionView,
            ReviewSectionKeys.Guilds => GuildsSectionView,
            ReviewSectionKeys.Spells => SpellsSectionView,
            ReviewSectionKeys.Miracles => MiraclesSectionView,
            ReviewSectionKeys.Evocations => EvocationsSectionView,
            ReviewSectionKeys.Neuronics => NeuronicsSectionView,
            ReviewSectionKeys.Items => ItemsSectionView,
            _ => null
        };
    }

    private void ApplySelectedSectionVisibility(bool forceImmediate)
    {
        var details = ResolveSectionView(ReviewSectionKeys.Details);
        var spends = ResolveSectionView(ReviewSectionKeys.Spends);
        var spells = ResolveSectionView(ReviewSectionKeys.Spells);
        var miracles = ResolveSectionView(ReviewSectionKeys.Miracles);
        var evocations = ResolveSectionView(ReviewSectionKeys.Evocations);
        var items = ResolveSectionView(ReviewSectionKeys.Items);

        var allSections = new[] { details, spends, GuildsSectionView, spells, miracles, evocations, NeuronicsSectionView, items };
        foreach (var section in allSections)
        {
            if (section == null)
                continue;

            var isSelected = ReferenceEquals(section, ResolveSectionView(_selectedReviewSection));
            section.IsVisible = isSelected;
            if (forceImmediate)
            {
                section.Opacity = isSelected ? 1 : 0;
                section.TranslationX = 0;
                section.InputTransparent = !isSelected;
            }
        }
    }

    private async Task SwitchSectionAsync(string newSection)
    {
        if (_isSectionAnimating || _refreshCts != null)
            return;

        var currentView = ResolveSectionView(_selectedReviewSection);
        var nextView = ResolveSectionView(newSection);
        if (nextView == null)
            return;

        _isSectionAnimating = true;
        try
        {
            var fromKey = _selectedReviewSection;
            LabyrintheSession.Shared.RequireVersion(_accountVersion);
            await EnsureReviewRowsAsync(newSection);
            CollapsePowerListCards(newSection);
            LabyrintheSession.Shared.RequireVersion(_accountVersion);
            _selectedReviewSection = newSection;
            ApplySelectedSectionStyling();
            RaiseReviewSectionProperties();

            if (ReferenceEquals(currentView, nextView) || currentView == null)
            {
                ApplySelectedSectionVisibility(forceImmediate: true);
                return;
            }

            var moveRight = CompareSectionOrder(newSection, fromKey) > 0;
            var travel = Math.Max(44, ReviewSectionHost?.Width > 0 ? ReviewSectionHost.Width * 0.14 : 64);

            nextView.IsVisible = true;
            nextView.InputTransparent = true;
            nextView.Opacity = 0;
            nextView.TranslationX = moveRight ? travel : -travel;
            currentView.InputTransparent = true;

            await Task.WhenAll(
                CardExpandAnimationHelper.FadeAsync(currentView, 0),
                TranslateXAsync(currentView, moveRight ? -travel : travel),
                CardExpandAnimationHelper.FadeAsync(nextView, 1),
                TranslateXAsync(nextView, 0));

            currentView.IsVisible = false;
            currentView.Opacity = 1;
            currentView.TranslationX = 0;
            nextView.InputTransparent = false;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            RuntimeLog.Write("CHARACTER_REVIEW_SECTION", "Failed loading review section.", ex);
            await DisplayAlert("Review failed", ex.Message, "OK");
        }
        finally
        {
            _isSectionAnimating = false;
        }
    }

    private static int CompareSectionOrder(string a, string b)
        => ResolveSectionOrder(a).CompareTo(ResolveSectionOrder(b));

    private static int ResolveSectionOrder(string key)
    {
        return key switch
        {
            ReviewSectionKeys.Details => 0,
            ReviewSectionKeys.Spends => 1,
            ReviewSectionKeys.Guilds => 2,
            ReviewSectionKeys.Spells => 3,
            ReviewSectionKeys.Miracles => 4,
            ReviewSectionKeys.Evocations => 5,
            ReviewSectionKeys.Neuronics => 6,
            ReviewSectionKeys.Items => 7,
            _ => 99
        };
    }

    private static Task TranslateXAsync(VisualElement target, double to)
        => target.TranslateTo(to, target.TranslationY, CardExpandAnimationHelper.UnifiedDurationMs, CardExpandAnimationHelper.UnifiedEasing);

    private async Task RefreshReviewSafelyAsync(bool guildOnly = false)
    {
        var cts = new CancellationTokenSource();
        var previous = Interlocked.Exchange(ref _refreshCts, cts);
        previous?.Cancel();

        var lockTaken = false;
        try
        {
            var guildRowsPublished = _selectedReviewSection == ReviewSectionKeys.Guilds;
            if (guildRowsPublished)
                await RefreshSelectedGuildRowsAsync(cts.Token);

            await _refreshGate.WaitAsync(cts.Token);
            lockTaken = true;
            cts.Token.ThrowIfCancellationRequested();
            LabyrintheSession.Shared.RequireVersion(_accountVersion);

            _guildMembershipSavePending |= guildOnly;
            if (_guildsBeforeManage != null)
            {
                guildOnly = true;
                var membershipChanged = !_guildsBeforeManage.SetEquals(_draft.Guilds);
                _guildProjectionsDirty |= _activeGuildsBeforeManage?.SetEquals(_draft.GetActiveGuilds()) == false;
                _guildMembershipSavePending |= membershipChanged;
                _guildsBeforeManage = null;
                _activeGuildsBeforeManage = null;
            }

            _guildProjectionsDirty |= !string.Equals(_reviewedSpendName, _draft.SelectedSpendName, StringComparison.OrdinalIgnoreCase);
            var rebuiltGuildBenefits = _guildProjectionsDirty;
            if (_guildMembershipSavePending && !rebuiltGuildBenefits)
                await PersistReviewGuildsAsync(cts.Token);

            if (guildOnly && !rebuiltGuildBenefits)
            {
                _loadedReviewSections.Remove(ReviewSectionKeys.Miracles);
                _loadedReviewSections.Remove(ReviewSectionKeys.Evocations);
                await CheckGuildPowerListAccessAsync(cts.Token);
                BuildReviewSections();
                return;
            }

            if (rebuiltGuildBenefits)
            {
                LabyrintheSession.Shared.RequireVersion(_accountVersion);
                await _vm.RefreshReviewAsync(cts.Token, refreshEditor: false);
                cts.Token.ThrowIfCancellationRequested();
                LabyrintheSession.Shared.RequireVersion(_accountVersion);
                await PersistReviewGuildsAsync(cts.Token);
                _guildProjectionsDirty = false;
            }

            await Task.WhenAll(
                rebuiltGuildBenefits ? Task.CompletedTask : _vm.RefreshReviewAsync(cts.Token, projectOnly: true),
                ApplyProfileHeaderStateAsync(cts.Token));
            cts.Token.ThrowIfCancellationRequested();
            LabyrintheSession.Shared.RequireVersion(_accountVersion);
            _initializingReviewVitae = true;
            try
            {
                await _advanceVm.InitializeReviewSummaryAsync(cts.Token);
            }
            finally
            {
                _initializingReviewVitae = false;
            }
            _advanceReviewInitialized = false;
            cts.Token.ThrowIfCancellationRequested();
            LabyrintheSession.Shared.RequireVersion(_accountVersion);

            _loadedReviewSections.Clear();
            if (guildRowsPublished && !rebuiltGuildBenefits)
                _loadedReviewSections.Add(ReviewSectionKeys.Guilds);
            await CheckGuildPowerListAccessAsync(cts.Token);
            BuildReviewSections();
            if (_selectedSpend != null)
                await InitializeSpendEditorAsync(cts.Token);
            await EnsureReviewRowsAsync(_selectedReviewSection, cts.Token);
            cts.Token.ThrowIfCancellationRequested();
            _reviewedSpendName = _draft.SelectedSpendName;
            RaiseReviewSectionProperties();
            ApplySelectedSectionVisibility(forceImmediate: true);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            RuntimeLog.Write("CHARACTER_REVIEW_REFRESH", "Character review refresh failed.", ex);
            await DisplayAlert("Review failed", ex.Message, "OK");
        }
        finally
        {
            if (lockTaken)
                _refreshGate.Release();

            if (ReferenceEquals(_refreshCts, cts))
                _refreshCts = null;

            cts.Dispose();
        }
    }

    private async Task PersistReviewGuildsAsync(CancellationToken token)
    {
        _savingGuilds = true;
        try
        {
            await Task.Run(() => LiteDbService.UpsertDraft(_draft, _accountVersion), token);
            LabyrintheSession.Shared.RequireVersion(_accountVersion);
            _guildMembershipSavePending = false;
            token.ThrowIfCancellationRequested();
        }
        finally
        {
            _savingGuilds = false;
        }
    }

    private void CancelRefresh()
    {
        var cts = Interlocked.Exchange(ref _refreshCts, null);
        cts?.Cancel();
    }

    private async Task InitializeSpendEditorAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if ((_draft.CreationSpecialisationAbilities ?? _draft.Abilities).Any(ability => ability?.Source?.StartsWith("Specialisation:", StringComparison.OrdinalIgnoreCase) == true))
            _spendService.EnsureDefaultSpend(_draft);
        var spend = _spendService.GetOrCreateSelected(_draft);
        if (!spend.AdvancementInitialized)
        {
            await EnsureAdvanceReviewInitializedAsync(cancellationToken);
            _advanceVm.SynchronizeSelectedSpend();
        }

        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            LabyrintheSession.Shared.RequireVersion(_accountVersion);
            _selectedSpend = spend;
            AvailableSpendNames.Clear();
            foreach (var name in (_draft.Spends ?? new Dictionary<string, CharacterSpend>())
                         .Keys.OrderBy(name => name, StringComparer.OrdinalIgnoreCase))
            {
                AvailableSpendNames.Add(name);
            }

            _selectedSpendName = spend.Name;
            OnPropertyChanged(nameof(SelectedSpendName));
            RefreshSpendRows();
        });
    }

    private void RefreshSpendRows()
    {
        var selectedIds = SpendRows.Where(row => row.IsSelected).Select(row => row.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        SpendRows.Clear();
        if (_selectedSpend != null)
        {
            foreach (var row in _spendService.BuildRows(_selectedSpend))
            {
                row.IsSelected = selectedIds.Contains(row.Id);
                SpendRows.Add(row);
            }
        }
        OnPropertyChanged(nameof(HasSelectedSpendRows));
    }

    private void BuildReviewSections()
    {
        var sections = new List<ReviewSectionVm>
        {
            new(ReviewSectionKeys.Details, "Details"),
            new(ReviewSectionKeys.Spends, "Spends"),
            new(ReviewSectionKeys.Guilds, "Guilds")
        };

        if (_advanceVm.ShowSpellsTab || _draft.TeachingScrolls?.Count > 0)
            sections.Add(new ReviewSectionVm(ReviewSectionKeys.Spells, "Spells"));
        if (_advanceVm.ShowMiraclesTab || _hasGuildMiracleList
            || (_draft.EvilStairwayList?.Entries?.Count ?? 0) > 0
            || (_draft.MiracleLists ?? []).Any(list => !list.IsImported && list.Entries?.Count > 0))
            sections.Add(new ReviewSectionVm(ReviewSectionKeys.Miracles, "Miracles"));
        if (_advanceVm.ShowEvocationsTab || _hasGuildEvocationList
            || (_draft.EvocationLists ?? []).Any(list => list.Entries?.Count > 0) || _draft.GetLearnedEvocations().Any())
            sections.Add(new ReviewSectionVm(ReviewSectionKeys.Evocations, "Evocations"));

        sections.Add(new ReviewSectionVm(ReviewSectionKeys.Neuronics, "Neuronics"));
        sections.Add(new ReviewSectionVm(ReviewSectionKeys.Items, "Items"));

        AvailableReviewSections.Clear();
        foreach (var section in sections)
            AvailableReviewSections.Add(section);

        if (!AvailableReviewSections.Any(section => section.Key == _selectedReviewSection))
            _selectedReviewSection = ReviewSectionKeys.Details;

        ApplySelectedSectionStyling();
    }

    private async Task EnsureAdvanceReviewInitializedAsync(CancellationToken cancellationToken)
    {
        if (_advanceReviewInitialized)
            return;

        cancellationToken.ThrowIfCancellationRequested();
        LabyrintheSession.Shared.RequireVersion(_accountVersion);
        await _advanceVm.InitializeAsync(includeSpells: false, includeMiraclesAndEvocations: false);
        cancellationToken.ThrowIfCancellationRequested();
        LabyrintheSession.Shared.RequireVersion(_accountVersion);
        _advanceReviewInitialized = true;
    }

    private async Task RefreshSelectedGuildRowsAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<GuildReviewSummaryRowVm> rows;
        try
        {
            rows = await _vm.GuildsVm.BuildSelectedGuildReviewRowsAsync();
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested
                                   && LabyrintheSession.Shared.Version == _accountVersion)
        {
            RuntimeLog.Write("CHARACTER_REVIEW_GUILD_ROWS", "Failed to load guild catalogue details for review.", ex);
            rows = _draft.Guilds.Where(name => !string.IsNullOrWhiteSpace(name))
                .Select(name => name.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .Select(name => new GuildReviewSummaryRowVm(name, "—", false, false, string.Empty, _draft.IsGuildActive(name)))
                .ToList();
        }

        cancellationToken.ThrowIfCancellationRequested();
        PublishSelectedGuildRows(rows);
    }

    private void PublishSelectedGuildRows(IReadOnlyList<GuildReviewSummaryRowVm> rows)
    {
        LabyrintheSession.Shared.Publish(_accountVersion, () =>
        {
            SelectedGuildRows.Clear();
            foreach (var row in rows)
                SelectedGuildRows.Add(row);
        });
    }

    private async Task EnsureReviewRowsAsync(string section, CancellationToken cancellationToken = default)
    {
        if (_loadedReviewSections.Contains(section))
            return;

        cancellationToken.ThrowIfCancellationRequested();
        LabyrintheSession.Shared.RequireVersion(_accountVersion);
        if (section == ReviewSectionKeys.Details)
            return;

        switch (section)
        {
            case ReviewSectionKeys.Spends:
                if (_draft.AdvancementAbilities?.Count > 0 || _draft.MultiClassLevels?.Count > 0
                    || _draft.MultiRaceLevel > 0)
                {
                    await EnsureAdvanceReviewInitializedAsync(cancellationToken);
                }
                await InitializeSpendEditorAsync(cancellationToken);
                break;
            case ReviewSectionKeys.Guilds:
                if (_selectedSpend == null)
                    await InitializeSpendEditorAsync(cancellationToken);

                await RefreshSelectedGuildRowsAsync(cancellationToken);
                break;
            case ReviewSectionKeys.Spells:
                await LoadSpellReviewGroupsAsync(cancellationToken);
                break;
            case ReviewSectionKeys.Miracles:
                await LoadMiracleReviewAsync(cancellationToken);
                break;
            case ReviewSectionKeys.Evocations:
                if (_selectedSpend == null)
                    await InitializeSpendEditorAsync(cancellationToken);
                await LoadEvocationReviewAsync(cancellationToken);
                break;
            case ReviewSectionKeys.Neuronics:
                await LoadNeuronicReviewAsync(cancellationToken);
                break;
            case ReviewSectionKeys.Items:
                var id = _draft.CharacterRecordId;
                var name = _draft.Name;
                var player = _draft.PlayerName;
                var items = await Task.Run(() =>
                {
                    using var read = AccountDataAccess.Workspace?.BeginRead();
                    LabyrintheSession.Shared.RequireVersion(_accountVersion);
                    return LiteDbService.GetItemsAssignedToCharacter(id, name, player);
                }, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                LabyrintheSession.Shared.RequireVersion(_accountVersion);
                BuildItemReviewEntries(items);
                break;
            default:
                return;
        }

        _loadedReviewSections.Add(section);
    }

    private async Task LoadSpellReviewGroupsAsync(CancellationToken cancellationToken)
    {
        // SpellService keeps the catalogue in the current account's reference cache.
        var catalogue = await SpellService.GetAllAsync();
        cancellationToken.ThrowIfCancellationRequested();
        LabyrintheSession.Shared.RequireVersion(_accountVersion);

        var expandedTitles = SpellCards.Children.OfType<ExpandableSectionCard>()
            .Where(card => card.IsExpanded)
            .Select(card => card.HeaderText).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var baseLists = _advanceVm.BuildReviewSpellLists(catalogue);
        SpellReviewGroups.Clear();
        foreach (var list in baseLists)
            SpellReviewGroups.Add(new ReviewGroupVm(list.Name, string.Empty, BuildSpellReviewEntries(list.Entries)));

        foreach (var card in SpellCards.Children.OfType<ExpandableSectionCard>())
            card.IsExpanded = expandedTitles.Contains(card.HeaderText);

        RefreshSpellSelectionRows();
        OnPropertyChanged(nameof(HasSpellReviewGroups));
    }

    private IEnumerable<SpellListEntryDraft> GetSpecialistEntries()
        => (_draft.SpellLists ?? []).Where(list => !list.IsBaseList)
            .SelectMany(list => list.Entries ?? [])
            .Where(entry => !string.IsNullOrWhiteSpace(entry.Name))
            .DistinctBy(entry => entry.Name.Trim(), StringComparer.OrdinalIgnoreCase);

    private void RefreshSpellSelectionRows()
    {
        SpecialistReviewEntries.Clear();
        foreach (var entry in BuildSpellReviewEntries(GetSpecialistEntries()))
            SpecialistReviewEntries.Add(entry);

        TeachingScrollReviewEntries.Clear();
        foreach (var entry in BuildSpellReviewEntries(_draft.TeachingScrolls ?? []).Take(TeachingScrollSlots))
            TeachingScrollReviewEntries.Add(entry);

        _advanceVm.RefreshSpecialistSlots();
        OnPropertyChanged(nameof(HasSpecialistReview));
        OnPropertyChanged(nameof(TeachingScrollSummary));
    }

    private static IReadOnlyList<ReviewEntryVm> BuildSpellReviewEntries(IEnumerable<SpellListEntryDraft> entries)
        => entries.OrderBy(entry => entry.Level)
            .ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
            .Select(entry => new ReviewEntryVm(
                ReviewEntryKind.Spell,
                entry.Name,
                $"Level {entry.Level} · {entry.Colour}{(entry.IsAdvanced ? " · Advanced" : string.Empty)}",
                detailKey: entry.Name))
            .ToList();

    private void CollapsePowerListCards(string section)
    {
        var stack = section switch
        {
            ReviewSectionKeys.Miracles => MiracleCards,
            ReviewSectionKeys.Evocations => EvocationCards,
            ReviewSectionKeys.Neuronics => NeuronicCards,
            _ => null
        };
        if (stack == null)
            return;

        foreach (var card in stack.Children.OfType<ExpandableSectionCard>())
            card.IsExpanded = false;
    }

    private void BuildItemReviewEntries()
        => BuildItemReviewEntries(LiteDbService.GetItemsAssignedToCharacter(_draft.CharacterRecordId, _draft.Name, _draft.PlayerName));

    private void BuildItemReviewEntries(IEnumerable<Item> items)
    {
        ItemReviewEntries.Clear();
        foreach (var item in items)
        {
            ItemReviewEntries.Add(new ReviewEntryVm(
                ReviewEntryKind.Item,
                ItemDisplayHelper.BuildDisplayName(item),
                string.Empty,
                item: item));
        }

        if (ItemReviewEntries.Count == 0)
        {
            foreach (var name in _draft.AdvancementItems.Where(name => !string.IsNullOrWhiteSpace(name)))
                ItemReviewEntries.Add(new ReviewEntryVm(ReviewEntryKind.Item, name.Trim(), string.Empty));
        }

        OnPropertyChanged(nameof(HasItemReviewEntries));
    }

    private void ApplySelectedSectionStyling()
    {
        foreach (var section in AvailableReviewSections)
        {
            section.IsSelected = section.Key == _selectedReviewSection;
            section.BackgroundColor = section.IsSelected ? global::labyItems.Theming.ThemePalette.Hex("#530000") : global::labyItems.Theming.ThemePalette.Adapt(Colors.White);
            section.BorderColor = section.IsSelected ? global::labyItems.Theming.ThemePalette.Hex("#530000") : global::labyItems.Theming.ThemePalette.Hex("#E5E7EB");
            section.TextColor = section.IsSelected ? global::labyItems.Theming.ThemePalette.Adapt(Colors.White) : global::labyItems.Theming.ThemePalette.Adapt(Colors.Black);
        }
    }

    private void RaiseReviewSectionProperties()
    {
        OnPropertyChanged(nameof(IsDetailsSelected));
        OnPropertyChanged(nameof(IsSpellsSelected));
        OnPropertyChanged(nameof(IsMiraclesSelected));
        OnPropertyChanged(nameof(IsEvocationsSelected));
        OnPropertyChanged(nameof(IsNeuronicsSelected));
        OnPropertyChanged(nameof(IsItemsSelected));
    }

    private void OnReviewSectionTapped(object sender, TappedEventArgs e)
    {
        ReviewSectionVm? section = null;
        if (sender is BindableObject bindable && bindable.BindingContext is ReviewSectionVm boundSection)
            section = boundSection;
        else if (sender is TapGestureRecognizer recognizer && recognizer.CommandParameter is ReviewSectionVm commandSection)
            section = commandSection;

        if (section == null || _selectedReviewSection == section.Key)
            return;

        _ = SwitchSectionAsync(section.Key);
    }

    private async void OnSpendSelected(object sender, EventArgs e)
    {
        if (sender is not Picker { SelectedItem: string name } picker
            || string.IsNullOrWhiteSpace(name)
            || _selectedSpend == null
            || string.Equals(_selectedSpend.Name, name, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (_savingGuilds)
        {
            picker.SelectedItem = _selectedSpendName;
            return;
        }

        try
        {
            LabyrintheSession.Shared.RequireVersion(_accountVersion);
            _selectedSpend = _spendService.Select(_draft, name);
            _spendService.ApplyAdvancement(_draft, _selectedSpend);
            LiteDbService.UpsertDraft(_draft);
            _selectedSpendName = _selectedSpend.Name;
            OnPropertyChanged(nameof(SelectedSpendName));
            RefreshSpendRows();
            _guildProjectionsDirty = true;
            await RefreshReviewSafelyAsync();
        }
        catch (Exception ex)
        {
            RuntimeLog.Write("CHARACTER_SPEND_SELECT", "Failed selecting character spend.", ex);
            await DisplayAlert("Cannot select spend", ex.Message, "OK");
        }
    }

    private async void OnManageGuildsClicked(object sender, EventArgs e)
    {
        if (_openingGuildEditor || _refreshCts != null)
            return;

        _openingGuildEditor = true;
        try
        {
            LabyrintheSession.Shared.RequireVersion(_accountVersion);
            var picker = new Guilds(_vm.GuildsVm) { ShowBenefitChoices = false, ShowSelectedChips = true };
            var page = new ContentPage { Title = "Manage guilds", Content = picker };
            await _vm.GuildsVm.ReloadAsync();
            LabyrintheSession.Shared.RequireVersion(_accountVersion);
            if (ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
            {
                _guildsBeforeManage = _draft.Guilds.ToHashSet(StringComparer.OrdinalIgnoreCase);
                _activeGuildsBeforeManage = _draft.GetActiveGuilds().ToHashSet(StringComparer.OrdinalIgnoreCase);
                await Navigation.PushAsync(page);
            }
        }
        catch (Exception ex)
        {
            RuntimeLog.Write("CHARACTER_REVIEW_GUILDS", "Failed to open guild membership.", ex);
            await DisplayAlert("Cannot manage guilds", ex.Message, "OK");
        }
        finally
        {
            _openingGuildEditor = false;
        }
    }

    private async Task EditGuildChoicesAsync(GuildReviewSummaryRowVm? row)
    {
        if (_openingGuildEditor || _refreshCts != null || row == null)
            return;

        _openingGuildEditor = true;
        try
        {
            LabyrintheSession.Shared.RequireVersion(_accountVersion);
            _guildProjectionsDirty = true;
            await GuildBenefitChoicePromptHelper.EditChoicesForGuildAsync(this, _vm.GuildsVm, row.GuildName);
            if (_guildProjectionsDirty && _refreshCts == null)
                await RefreshReviewSafelyAsync();
        }
        catch (Exception ex)
        {
            RuntimeLog.Write("CHARACTER_REVIEW_GUILD_CHOICES", "Failed to open guild choices.", ex);
            await DisplayAlert("Cannot edit guild choices", ex.Message, "OK");
        }
        finally
        {
            _openingGuildEditor = false;
        }
    }

    private async void OnRemoveGuildClicked(object sender, EventArgs e)
    {
        if (sender is ListItemRowView { ActionCommandParameter: GuildReviewSummaryRowVm row })
            await ChangeGuildMembershipAsync(row, _spendService.RemoveGuildMembership);
    }

    private async Task ChangeGuildMembershipAsync(
        GuildReviewSummaryRowVm? row, Action<CharacterDraft, string> change)
    {
        if (_openingGuildEditor || _refreshCts != null || row == null)
            return;

        if (LabyrintheSession.Shared.Version != _accountVersion)
            return;

        try
        {
            var activeBefore = _draft.GetActiveGuilds().ToHashSet(StringComparer.OrdinalIgnoreCase);
            change(_draft, row.GuildName);
            _guildProjectionsDirty |= !activeBefore.SetEquals(_draft.GetActiveGuilds());
            await RefreshReviewSafelyAsync(guildOnly: true);
        }
        catch (Exception ex)
        {
            RuntimeLog.Write("CHARACTER_REVIEW_GUILDS", "Failed to change a guild membership or its activation.", ex);
            if (LabyrintheSession.Shared.Version == _accountVersion)
                await DisplayAlert("Cannot update guild", ex.Message, "OK");
        }
    }

    private async void OnGuildInfoClicked(object sender, EventArgs e)
    {
        if (_openingGuildEditor || _refreshCts != null
            || sender is not ListItemRowView { ActionCommandParameter: GuildReviewSummaryRowVm row })
            return;

        _openingGuildEditor = true;
        try
        {
            var guilds = await GuildsService.GetAllAsync();
            LabyrintheSession.Shared.RequireVersion(_accountVersion);
            if (!guilds.TryGetValue(row.GuildName, out var record))
                await DisplayAlert("Guild details", "This guild is unavailable in the catalogue.", "OK");
            else
                await Navigation.PushAsync(new labyItems.Pages.GuildCard.GuildCard(record, row.GuildName));
        }
        catch (Exception ex)
        {
            RuntimeLog.Write("CHARACTER_REVIEW_GUILD_DETAILS", "Failed to open guild details.", ex);
            if (LabyrintheSession.Shared.Version == _accountVersion)
                await DisplayAlert("Cannot open guild details", ex.Message, "OK");
        }
        finally
        {
            _openingGuildEditor = false;
        }
    }

    private async void OnCreateSpendClicked(object sender, EventArgs e)
    {
        var name = await DisplayPromptAsync(
            "New spend",
            "Name this spend",
            "Create",
            "Cancel",
            maxLength: 60,
            keyboard: Keyboard.Text);
        if (string.IsNullOrWhiteSpace(name))
            return;

        try
        {
            LabyrintheSession.Shared.RequireVersion(_accountVersion);
            await InitializeSpendEditorAsync(CancellationToken.None);
            _selectedSpend = _spendService.Create(_draft, name);
            _spendService.ApplyAdvancement(_draft, _selectedSpend);
            _guildProjectionsDirty = true;
            AvailableSpendNames.Clear();
            foreach (var spendName in _draft.Spends.Keys.OrderBy(value => value, StringComparer.OrdinalIgnoreCase))
                AvailableSpendNames.Add(spendName);
            _selectedSpendName = _selectedSpend.Name;
            OnPropertyChanged(nameof(SelectedSpendName));
            RefreshSpendRows();
            LiteDbService.UpsertDraft(_draft);
            await RefreshReviewSafelyAsync();
        }
        catch (Exception ex)
        {
            await DisplayAlert("Cannot create spend", ex.Message, "OK");
        }
    }

    private async void OnAdvanceSelectedSpendClicked(object sender, EventArgs e)
    {
        if (_selectedSpend == null)
            return;

        try
        {
            LiteDbService.UpsertDraft(_draft);
            ClearSpendSelection();
            await Navigation.PushAsync(new AdvanceCharacterPage(_draft, AdvanceCharacterTab.Spends));
        }
        catch (Exception ex)
        {
            RuntimeLog.Write("CHARACTER_SPEND_ADVANCE", "Failed opening advancement for the selected spend.", ex);
            await DisplayAlert("Cannot open advancement", ex.Message, "OK");
        }
    }

    private void OnClearSpendSelectionClicked(object sender, EventArgs e) => ClearSpendSelection();

    private void OnSpendRowLongPressed(object? sender, CharacterSpendRowVm row)
    {
        if (!row.IsSelected)
            ClearSpendSelection();
        row.IsSelected = true;
        OnPropertyChanged(nameof(HasSelectedSpendRows));
    }

    private void OnSpendRowTapped(object? sender, CharacterSpendRowVm row)
    {
        if (!HasSelectedSpendRows)
            return;
        row.IsSelected = !row.IsSelected;
        OnPropertyChanged(nameof(HasSelectedSpendRows));
    }

    private void OnSpendRowDropped(object? sender, CharacterSpendRowVm source)
    {
        if (sender is not SpendOrderRowView { Row: { } target } || target.Id == source.Id)
            return;
        if (!source.IsSelected)
        {
            ClearSpendSelection();
            source.IsSelected = true;
        }
        MoveSpendRowsSafely(SelectedSpendRowIds(), target.Position);
    }

    private async void OnSpendRowOptionsClicked(object? sender, CharacterSpendRowVm row)
    {
        if (_selectedSpend == null)
            return;
        if (!row.IsSelected)
        {
            ClearSpendSelection();
            row.IsSelected = true;
        }

        var spend = _selectedSpend;
        var account = LabyrintheSession.Shared;
        var version = account.Version;
        var actions = new List<string> { "Set position…", "Move to top", "Move to bottom" };
        if (row.Type == CharacterSpendEntryType.TalentEnhancement)
            actions.Add("Remove talent purchase");
        if (row.Type == CharacterSpendEntryType.LearnedEvocation)
            actions.Add("Remove learned evocation");
        var action = await DisplayActionSheet(row.Name, "Cancel", null, actions.ToArray());
        if (account.Version != version || !ReferenceEquals(spend, _selectedSpend))
            return;

        if (action is "Remove talent purchase" or "Remove learned evocation")
        {
            _spendService.RemoveEntries(spend, [row.Id]);
            PersistSpendOrderAndRefresh();
            return;
        }
        var ids = SelectedSpendRowIds();
        if (ids.Count == 0)
            return;

        try
        {
            if (string.Equals(action, "Move to top", StringComparison.Ordinal))
                _spendService.MoveToTop(_selectedSpend, ids);
            else if (string.Equals(action, "Move to bottom", StringComparison.Ordinal))
                _spendService.MoveToBottom(_selectedSpend, ids);
            else if (string.Equals(action, "Set position…", StringComparison.Ordinal))
            {
                var entered = await DisplayPromptAsync(
                    "Set position",
                    "Enter the first position for the selected row or rows.",
                    "Move",
                    "Cancel",
                    initialValue: row.PositionText,
                    maxLength: 4,
                    keyboard: Keyboard.Numeric);
                if (!int.TryParse(entered, out var position))
                    return;
                _spendService.MoveToPosition(_selectedSpend, ids, position);
            }
            else
            {
                return;
            }

            PersistSpendOrderAndRefresh();
        }
        catch (Exception ex)
        {
            RuntimeLog.Write("CHARACTER_SPEND_REORDER", "Failed reordering spend rows.", ex);
            await DisplayAlert("Cannot move spend rows", ex.Message, "OK");
        }
    }

    private void MoveSpendRowsSafely(IReadOnlyList<string> ids, int position)
    {
        if (_selectedSpend == null)
            return;
        try
        {
            _spendService.MoveToPosition(_selectedSpend, ids, position);
            PersistSpendOrderAndRefresh();
        }
        catch (Exception ex)
        {
            RuntimeLog.Write("CHARACTER_SPEND_DRAG_REORDER", "Failed dragging spend rows.", ex);
        }
    }

    private void PersistSpendOrderAndRefresh()
    {
        LiteDbService.UpsertDraft(_draft);
        RefreshSpendRows();
    }

    private List<string> SelectedSpendRowIds()
        => SpendRows.Where(row => row.IsSelected).OrderBy(row => row.Position).Select(row => row.Id).ToList();

    private void ClearSpendSelection()
    {
        foreach (var row in SpendRows)
            row.IsSelected = false;
        OnPropertyChanged(nameof(HasSelectedSpendRows));
    }

    private async void OnReviewEntryInfoClicked(object sender, EventArgs e)
    {
        var parameter = sender switch
        {
            Button button => button.CommandParameter,
            ListItemRowView row => row.ActionCommandParameter,
            _ => null
        };
        if (parameter is not ReviewEntryVm entry)
            return;

        switch (entry.Kind)
        {
            case ReviewEntryKind.Spell:
            {
                var spell = (await SpellService.GetAllAsync())
                    .FirstOrDefault(item => string.Equals(item.name, entry.DetailKey, StringComparison.OrdinalIgnoreCase));
                LabyrintheSession.Shared.RequireVersion(_accountVersion);
                if (spell != null)
                    await Navigation.PushAsync(new SpellCardPage(spell));
                break;
            }
            case ReviewEntryKind.Miracle:
            {
                var miracle = (await MiracleService.GetAllAsync())
                    .FirstOrDefault(item => string.Equals(item.name, entry.DetailKey, StringComparison.OrdinalIgnoreCase));
                LabyrintheSession.Shared.RequireVersion(_accountVersion);
                if (miracle != null)
                    await Navigation.PushAsync(new MiracleCardPage(miracle));
                break;
            }
            case ReviewEntryKind.Evocation:
            {
                var evocation = (await EvocationCatalogService.GetAllAsync())
                    .FirstOrDefault(item => string.Equals(item.name, entry.DetailKey, StringComparison.OrdinalIgnoreCase));
                LabyrintheSession.Shared.RequireVersion(_accountVersion);
                if (evocation != null)
                    await Navigation.PushAsync(new EvocationCardPage(evocation));
                break;
            }
            case ReviewEntryKind.Item when entry.Item != null:
                await Navigation.PushAsync(new ItemDetailCardPage(entry.Item));
                break;
            case ReviewEntryKind.Item:
                await DisplayAlert(entry.PrimaryText, "This older entry only records an item name.", "OK");
                break;
            case ReviewEntryKind.Neuronic:
            {
                var neuronic = (await NeuronicService.GetAllAsync()).FirstOrDefault(item =>
                    string.Equals(item.name, entry.DetailKey, StringComparison.OrdinalIgnoreCase));
                LabyrintheSession.Shared.RequireVersion(_accountVersion);
                if (neuronic != null)
                    await Navigation.PushAsync(new labyItems.Pages.NeuronicCard.NeuronicCard(neuronic));
                break;
            }
        }
    }

    public System.Windows.Input.ICommand EditItemCommand => new Command<ReviewEntryVm>(async entry =>
    {
        if (entry == null)
            return;
        if (entry.Item == null)
        {
            await DisplayAlert("Item settings unavailable", "This older entry only records an item name. Add the item again to record its settings.", "OK");
            return;
        }
        var editor = CreateItemEditor();
        if (ItemDisplayHelper.IsMonsterPointItem(entry.Item))
            await editor.OpenMonsterPointCalculatorAsync(entry.Item);
        else
            await editor.OpenIspItemCalculatorAsync(entry.Item);
    });

    public System.Windows.Input.ICommand PhotographItemCommand => new Command<ReviewEntryVm>(async _ =>
        await DisplayAlert("Photograph item", "Item photographs are coming soon.", "OK"));

    private CharacterItemEditor CreateItemEditor() => new(this, _advanceVm, () =>
    {
        LiteDbService.UpsertDraft(_draft);
        BuildItemReviewEntries();
    });

    private void OnDeleteReviewItemClicked(object sender, EventArgs e)
    {
        if (sender is not ListItemRowView { ActionCommandParameter: ReviewEntryVm entry })
            return;
        if (entry.Item != null)
        {
            _advanceVm.RemoveItemCommand.Execute(new CharacterItemEntryVm(entry.Item));
            _advanceVm.RefreshItems();
        }
        else
            _draft.AdvancementItems.Remove(entry.PrimaryText);
        LiteDbService.UpsertDraft(_draft);
        BuildItemReviewEntries();
    }

    private async void OnAddMpItemClicked(object sender, EventArgs e)
    {
        await CreateItemEditor().OpenMonsterPointCalculatorAsync();
    }

    private async void OnAddIspItemClicked(object sender, EventArgs e)
    {
        await CreateItemEditor().OpenIspItemCalculatorAsync();
    }

    private bool _editingPortrait;

    private async void OnEditPortraitClicked(object sender, EventArgs e)
    {
        if (_editingPortrait)
            return;

        _editingPortrait = true;
        try
        {
            if (await CharacterPortraitEditor.OpenAsync(this, _character, _accountVersion))
            {
                LiteDbService.ApplyAvatarToDraft(_character, _draft);
                await ApplyProfileHeaderStateAsync(CancellationToken.None);
            }
        }
        catch (Exception ex)
        {
            if (LabyrintheSession.Shared.Version == _accountVersion)
                await DisplayAlert("Portrait update failed", ex.Message, "OK");
        }
        finally
        {
            _editingPortrait = false;
        }
    }

    private async void OnExportExcelClicked(object sender, EventArgs e)
    {
        await CloseActionMenuIfOpenAsync();

        var choicesComplete = await GuildBenefitChoicePromptHelper.EnsureChoicesCompletedAsync(
            this,
            _vm.GuildsVm,
            refreshAfterSelection: () => _vm.RefreshReviewAsync(),
            actionLabel: "exporting the battleboard");
        if (!choicesComplete)
            return;

        await _vm.DownloadBattleboardAsExcelAsync();
    }

    private async void OnEditClicked(object sender, EventArgs e)
    {
        await CloseActionMenuIfOpenAsync();
        await Navigation.PushAsync(new Wizard(_draft, async () => await Navigation.PopAsync()));
    }

    private async void OnEditSpecialistsClicked(object sender, EventArgs e)
        => await OpenSpellSearchAsync(teachingScrolls: false);

    private async void OnEditTeachingScrollsClicked(object sender, EventArgs e)
        => await OpenSpellSearchAsync(teachingScrolls: true);

    private async Task OpenSpellSearchAsync(bool teachingScrolls)
    {
        if (_openingSpellSearch || _refreshCts != null)
            return;

        _openingSpellSearch = true;
        try
        {
            var catalogue = await SpellService.GetAllAsync();
            LabyrintheSession.Shared.RequireVersion(_accountVersion);
            if (Navigation.NavigationStack.LastOrDefault() != this)
                return;

            var entries = teachingScrolls
                ? _draft.TeachingScrolls ?? []
                : (_draft.SpellLists ?? []).Where(list => !list.IsBaseList).SelectMany(list => list.Entries ?? []);
            var search = AdvanceListSearchVm.ForSpells(
                catalogue, entries, selected => SaveSpellSelectionsAsync(selected, teachingScrolls),
                specialistFilter: teachingScrolls ? null : _advanceVm.BuildSpecialistSpellFilter(),
                teachingScrollSlots: teachingScrolls ? TeachingScrollSlots : null);
            _returningFromSpellSearch = true;
            await Navigation.PushAsync(new AdvanceListSearchPage(search));
        }
        catch (Exception ex)
        {
            _returningFromSpellSearch = false;
            RuntimeLog.Write("CHARACTER_SPELL_SEARCH", "Failed to open character spell search.", ex);
            if (LabyrintheSession.Shared.Version == _accountVersion)
                await DisplayAlert("Cannot open spell search", ex.Message, "OK");
        }
        finally
        {
            _openingSpellSearch = false;
        }
    }

    private async Task<bool> SaveSpellSelectionsAsync(List<SpellListEntryDraft> entries, bool teachingScrolls)
    {
        LabyrintheSession.Shared.RequireVersion(_accountVersion);
        if (teachingScrolls && entries.Count > TeachingScrollSlots)
            return false;

        var previousScrolls = _draft.TeachingScrolls;
        var previousSpellLists = _draft.SpellLists;
        if (teachingScrolls)
            _draft.TeachingScrolls = entries;
        else
            _draft.SpellLists = [.. (previousSpellLists ?? []).Where(list => list.IsBaseList),
                new SpellListDraft { Name = "Specialists", Entries = entries }];

        try
        {
            await Task.Run(() => LiteDbService.UpsertDraft(_draft, _accountVersion));
            LabyrintheSession.Shared.RequireVersion(_accountVersion);
            _spellSelectionsChanged = true;
            return true;
        }
        catch
        {
            _draft.TeachingScrolls = previousScrolls;
            _draft.SpellLists = previousSpellLists;
            throw;
        }
    }

    private async void OnExportSpellsClicked(object sender, EventArgs e)
    {
        var action = await DisplayActionSheet("Export spells", "Cancel", null, "Email Excel", "Copy", "Save .txt");
        LabyrintheSession.Shared.RequireVersion(_accountVersion);
        var command = action switch
        {
            "Email Excel" => _advanceVm.ExportSpellsToExcelCommand,
            "Copy" => _advanceVm.CopySpellsCommand,
            "Save .txt" => _advanceVm.SaveSpellsTextCommand,
            _ => null
        };
        command?.Execute(null);
    }

    private async void OnAdvanceClicked(object sender, EventArgs e)
    {
        await CloseActionMenuIfOpenAsync();
        await Navigation.PushAsync(new AdvanceCharacterPage(_draft));
    }

    private async void OnBattleboardClicked(object sender, EventArgs e)
    {
        await CloseActionMenuIfOpenAsync();

        var choicesComplete = await GuildBenefitChoicePromptHelper.EnsureChoicesCompletedAsync(
            this,
            _vm.GuildsVm,
            refreshAfterSelection: () => _vm.RefreshReviewAsync(),
            actionLabel: "opening the battleboard");
        if (!choicesComplete)
            return;

        await NavigateAwayFromSummaryAsync(new BattleboardPage(_draft));
    }

    public bool CanOpenApps => PointsAppAccess.CurrentOwnerKey != null;

    private async void OnAppsClicked(object sender, EventArgs e)
    {
        await CloseActionMenuIfOpenAsync();
        if (LabyrintheSession.Shared.Version == _accountVersion)
            await Navigation.PushAsync(new NonStandardWalletPage(_character));
    }

    private async void OnManufacturingClicked(object sender, EventArgs e)
    {
        await CloseActionMenuIfOpenAsync();
        await NavigateAwayFromSummaryAsync(new MakeSheetPage(_character));
    }

    private async void OnDeleteClicked(object sender, EventArgs e)
    {
        await CloseActionMenuIfOpenAsync();

        var name = string.IsNullOrWhiteSpace(_character.Name) ? "this character" : _character.Name;
        var confirmed = await DisplayAlert(
            "Delete character",
            $"Delete {name}?",
            "Delete",
            "Cancel");
        if (!confirmed)
            return;

        await Task.Run(() => LiteDbService.DeleteChar(_character.Id));
        await NavigateBackAfterDeleteAsync();
    }

    private void OnBackToWalletClicked(object sender, EventArgs e)
    {
        OnBackClicked(sender, e);
    }

    private async Task NavigateAwayFromSummaryAsync(Page destination)
    {
        await Navigation.PushAsync(destination);
        if (Navigation.NavigationStack.Contains(this))
            Navigation.RemovePage(this);
    }

    private async Task NavigateBackAfterDeleteAsync()
    {
        if (Navigation.NavigationStack.Contains(this) && Navigation.NavigationStack.Count > 1)
        {
            await Navigation.PopAsync();
            return;
        }

        if (Shell.Current != null)
            await Shell.Current.GoToAsync("..");
    }

    private async Task ApplyProfileHeaderStateAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        LabyrintheSession.Shared.RequireVersion(_accountVersion);
        var portraitReference = BuildAvatarReference(_character);
        var portraitSource = DocumentReferenceImageSourceHelper.CreateImageSource(portraitReference);

        var points = Math.Max(0, _draft.Points);
        var table = CharacterProgressionTables.GetHighestTableReached(points);
        var currentThreshold = CharacterProgressionTables.GetPointsThresholdForTable(table);
        var nextTable = Math.Min(CharacterProgressionTables.MaxTable, table + 1);
        var nextThreshold = CharacterProgressionTables.GetPointsThresholdForTable(nextTable);
        var span = Math.Max(1, nextThreshold - currentThreshold);
        var rawProgress = (points - currentThreshold) / (double)span;
        var clampedProgress = Math.Max(0, Math.Min(1, rawProgress));

        var remainingText = nextThreshold == int.MaxValue
            ? $"{points:n0} Points"
            : $"{Math.Max(0, nextThreshold - points):n0} Points Remaining";

        var raceName = string.IsNullOrWhiteSpace(_draft.Race) ? "Race not set" : _draft.Race.Trim();
        var subtype = (_draft.RaceSubtypeValue ?? _draft.RaceSubtype ?? string.Empty).Trim();
        var alignment = _draft.Alignment;
        var alignmentMoralLabel = ResolveMoralLabel(alignment);
        var alignmentMoralGlyph = ResolveMoralGlyph(alignment);
        var summaryParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(_draft.Class))
            summaryParts.Add(_draft.Class.Trim());
        foreach (var multiClass in _draft.MultiClassLevels
                     .Where(pair => pair.Value > 0 && !string.IsNullOrWhiteSpace(pair.Key))
                     .Select(pair => pair.Key.Trim())
                     .Distinct(StringComparer.OrdinalIgnoreCase)
                     .OrderBy(name => name, StringComparer.OrdinalIgnoreCase))
        {
            summaryParts.Add(multiClass);
        }
        var nameText = string.IsNullOrWhiteSpace(_draft.Name) ? "Unnamed Character" : _draft.Name.Trim();

        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            LabyrintheSession.Shared.RequireVersion(_accountVersion);
            ProfilePortrait.AvatarImageSource = portraitSource;
            ProfileNameLabel.Text = nameText;
            ProfileMetaLabel.Text = string.Join(" · ", summaryParts);
            ProfileRaceLabel.Text = raceName;
            ProfileSubtypeChip.IsVisible = subtype.Length > 0;
            ProfileSubtypeLabel.Text = subtype;
            AlignmentMoralGlyphLabel.Text = alignmentMoralGlyph;
            AlignmentMoralTextLabel.Text = alignmentMoralLabel;
            CurrentTableLabel.Text = $"Table {table}";
            TableProgressBar.Progress = clampedProgress;
            TableProgressTextLabel.Text = remainingText;

            ApplyAlignmentTrack(alignment);
        });

        var classBrackets = await ResolveClassBracketsAsync(_draft.Class, cancellationToken);
        var parsed = ClassBracketIconHelper.ParseBrackets(classBrackets);
        var hasSplitIcon = classBrackets.Count >= 2;
        var singleGlyph = classBrackets.Count == 0 ? parsed.Icon : ClassBracketIconHelper.GetBracketGlyph(classBrackets[0]);
        var splitLeftKey = classBrackets.Count > 0 ? classBrackets[0] : parsed.Category;
        var splitRightKey = classBrackets.Count > 1 ? classBrackets[1] : splitLeftKey;

        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            LabyrintheSession.Shared.RequireVersion(_accountVersion);
            ProfilePortrait.HasSplitIcon = hasSplitIcon;
            ProfilePortrait.SingleGlyph = singleGlyph;
            ProfilePortrait.SingleIconFontFamily = string.Empty;
            ProfilePortrait.SingleBackground = ClassBracketIconHelper.GetBracketColor(splitLeftKey);
            ProfilePortrait.SplitLeftGlyph = ClassBracketIconHelper.GetBracketGlyph(splitLeftKey);
            ProfilePortrait.SplitRightGlyph = ClassBracketIconHelper.GetBracketGlyph(splitRightKey);
            ProfilePortrait.SplitLeftBackground = ClassBracketIconHelper.GetBracketColor(splitLeftKey);
            ProfilePortrait.SplitRightBackground = ClassBracketIconHelper.GetBracketColor(splitRightKey);
        });
    }

    private async Task<IReadOnlyList<string>> ResolveClassBracketsAsync(string? selectedClass, CancellationToken cancellationToken)
    {
        var className = (selectedClass ?? string.Empty).Trim();
        if (className.Length == 0)
            return Array.Empty<string>();

        var classes = await Task.Run(ClassService.GetAllAsync, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        if (classes.TryGetValue(className, out var exact))
            return exact.Brackets;

        var wanted = LifeScalesService.NormalizeKey(className);
        foreach (var pair in classes)
        {
            if (LifeScalesService.NormalizeKey(pair.Key) == wanted)
                return pair.Value.Brackets;
        }

        return Array.Empty<string>();
    }

    private static string ResolveMoralLabel(Alignment? alignment)
    {
        if (!alignment.HasValue)
            return "Neutral";
        return alignment.Value.Moral == MoralAxis.Neutral && alignment.Value.Order == OrderAxis.Neutral
            ? $"True {alignment.Value.Order}"
            : $"{alignment.Value.Order} {alignment.Value.Moral}";
    }

    private static string ResolveMoralGlyph(Alignment? alignment)
    {
        if (!alignment.HasValue)
            return FontAwesomeGlyphs.Neutral;

        return alignment.Value.Moral switch
        {
            MoralAxis.Good => FontAwesomeGlyphs.Goodly,
            MoralAxis.Evil => FontAwesomeGlyphs.Evil,
            _ => FontAwesomeGlyphs.Neutral
        };
    }

    private void ApplyAlignmentTrack(Alignment? alignment)
    {
        var nodes = new[] { AlignNode0, AlignNode1, AlignNode2, AlignNode3, AlignNode4, AlignNode5, AlignNode6, AlignNode7, AlignNode8 };
        foreach (var node in nodes)
        {
            node.WidthRequest = 14;
            node.HeightRequest = 14;
            node.StrokeThickness = 0;
            node.BackgroundColor = global::labyItems.Theming.ThemePalette.Adapt(Colors.White);
            node.Content = null;
        }

        if (!alignment.HasValue)
            return;

        var idx = ResolveAlignmentTrackIndex(alignment.Value);
        if (idx < 0 || idx >= nodes.Length)
            return;

        var selected = nodes[idx];
        selected.WidthRequest = 24;
        selected.HeightRequest = 24;
        var accentColor = global::labyItems.Theming.ThemePalette.Adapt(Colors.White);
        selected.Stroke = new SolidColorBrush(global::labyItems.Theming.ThemePalette.Adapt(Colors.White));
        selected.StrokeThickness = 2;
        selected.BackgroundColor = Color.FromRgba(accentColor.Red, accentColor.Green, accentColor.Blue, 0.22f);
        selected.Content = new Label
        {
            Text = ResolveMoralGlyph(alignment),
            FontFamily = "FASolid",
            FontSize = 11,
            TextColor = accentColor,
            HorizontalTextAlignment = TextAlignment.Center,
            VerticalTextAlignment = TextAlignment.Center
        };
    }

    private static int ResolveAlignmentTrackIndex(Alignment alignment)
    {
        if (alignment.Order == OrderAxis.Chaotic && alignment.Moral == MoralAxis.Evil) return 0;
        if (alignment.Order == OrderAxis.Neutral && alignment.Moral == MoralAxis.Evil) return 1;
        if (alignment.Order == OrderAxis.Lawful && alignment.Moral == MoralAxis.Evil) return 2;
        if (alignment.Order == OrderAxis.Chaotic && alignment.Moral == MoralAxis.Neutral) return 3;
        if (alignment.Order == OrderAxis.Neutral && alignment.Moral == MoralAxis.Neutral) return 4;
        if (alignment.Order == OrderAxis.Lawful && alignment.Moral == MoralAxis.Neutral) return 5;
        if (alignment.Order == OrderAxis.Chaotic && alignment.Moral == MoralAxis.Good) return 6;
        if (alignment.Order == OrderAxis.Neutral && alignment.Moral == MoralAxis.Good) return 7;
        if (alignment.Order == OrderAxis.Lawful && alignment.Moral == MoralAxis.Good) return 8;
        return -1;
    }

    private static DocumentReferenceInfo? BuildAvatarReference(Character character)
    {
        var reference = new DocumentReferenceInfo(
            character.AvatarStorageKind ?? string.Empty,
            character.AvatarPersistentReference ?? string.Empty,
            string.IsNullOrWhiteSpace(character.AvatarSourceUri) ? null : character.AvatarSourceUri,
            string.IsNullOrWhiteSpace(character.AvatarAccessReference) ? null : character.AvatarAccessReference,
            string.IsNullOrWhiteSpace(character.AvatarDisplayPath) ? null : character.AvatarDisplayPath,
            string.IsNullOrWhiteSpace(character.AvatarFileName) ? null : character.AvatarFileName,
            string.IsNullOrWhiteSpace(character.AvatarContentType) ? null : character.AvatarContentType);

        return reference.HasReference ? reference : null;
    }

    private static void ApplyActionButtonOrdering(Layout layout)
    {
        if (layout.Children.Count <= 1)
            return;

        var ordered = CharacterActionOrderHelper.GetOrderedViewsByStyleId(layout.Children);
        layout.Children.Clear();
        foreach (var child in ordered)
            layout.Children.Add(child);
    }

    public sealed class ReviewGroupVm
    {
        public ReviewGroupVm(string title, string subtitle, IReadOnlyList<ReviewEntryVm> entries,
            string? actionKey = null, string? actionLabel = null)
        {
            Title = title;
            Subtitle = subtitle;
            Entries = entries;
            ActionKey = actionKey;
            ActionLabel = actionLabel;
        }

        public string Title { get; }
        public string Subtitle { get; }
        public IReadOnlyList<ReviewEntryVm> Entries { get; }
        public string? ActionKey { get; }
        public string? ActionLabel { get; }
        public bool HasAction => ActionKey != null;
        public bool HasSubtitle => !string.IsNullOrWhiteSpace(Subtitle);
    }

    public sealed class ReviewEntryVm
    {
        public ReviewEntryVm(ReviewEntryKind kind, string primaryText, string secondaryText, string? detailKey = null,
            Item? item = null, string? powerListAction = null)
        {
            Kind = kind;
            PrimaryText = primaryText;
            SecondaryText = secondaryText;
            DetailKey = (detailKey ?? string.Empty).Trim();
            Item = item;
            PowerListAction = powerListAction;
        }

        public ReviewEntryKind Kind { get; }
        public string PrimaryText { get; }
        public string SecondaryText { get; }
        public string DetailKey { get; }
        public Item? Item { get; }
        public string? PowerListAction { get; }
        public bool CanRemoveFromPowerList => PowerListAction != null;
        public bool HasSecondaryText => !string.IsNullOrWhiteSpace(SecondaryText);
    }

    public enum ReviewEntryKind
    {
        Spends,
        Spell,
        Miracle,
        Evocation,
        Neuronic,
        Item
    }

    private static class ReviewSectionKeys
    {
        public const string Details = "details";
        public const string Spends = "spends";
        public const string Guilds = "guilds";
        public const string Spells = "spells";
        public const string Miracles = "miracles";
        public const string Evocations = "evocations";
        public const string Neuronics = "neuronics";
        public const string Items = "items";
    }
}
