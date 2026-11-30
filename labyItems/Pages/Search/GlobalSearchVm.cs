using System.Text.Json;
using labyItems.Helpers;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using labyItems.Controls;
using labyItems.Infrastructure;
using labyItems.Models.Characters;
using labyItems.Models.Enums;
using labyItems.Models.Search;
using labyItems.Models.ViewModels;
using labyItems.Pages.Characters;
using labyItems.Pages.Characters.ViewModels;
using labyItems.Services;

namespace labyItems.Pages.Search;

public sealed class GlobalSearchVm : INotifyPropertyChanged
{
    private readonly long _accountVersion = LabyrintheSession.Shared.Version;
    public event PropertyChangedEventHandler? PropertyChanged;

    private static readonly GlobalSearchKind[] QueryKinds =
        [GlobalSearchKind.Ability, GlobalSearchKind.Spell, GlobalSearchKind.Miracle, GlobalSearchKind.Evocation, GlobalSearchKind.Neuronic];

    private const int MaxVisibleResults = 300;
    private const string TierHandbook = "Handbook";
    private const string TierAdvanced = "Advanced";
    private const string KindKeyPrefix = "kind:";

    private static readonly IReadOnlyList<(GlobalSearchKind Kind, string Label)> KindOrder =
    [
        (GlobalSearchKind.Spell, "Spells"),
        (GlobalSearchKind.Miracle, "Miracles"),
        (GlobalSearchKind.Evocation, "Evocations"),
        (GlobalSearchKind.Neuronic, "Neuronics"),
        (GlobalSearchKind.Class, "Classes"),
        (GlobalSearchKind.Race, "Races"),
        (GlobalSearchKind.Ability, "Abilities"),
        (GlobalSearchKind.Guild, "Guilds"),
        (GlobalSearchKind.MultiClass, "Multi-Classes"),
        (GlobalSearchKind.MultiRace, "Multi-Races")
    ];

    private static readonly IReadOnlyList<FilterOption> SpellColourOptions = BuildSpellColourOptions();
    private static readonly IReadOnlyList<FilterOption> MiracleSphereOptions = BuildMiracleSphereOptions();
    private static readonly IReadOnlyList<FilterOption> EvocationFieldOptions = BuildEvocationFieldOptions();
    private static readonly IReadOnlyList<FilterOption> NeuroTypeOptions = BuildNeuroTypeOptions();
    private static readonly HashSet<string> EvocationFieldTokens = new(EvocationFieldOptions.Select(o => o.Token), StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, string> EvocationFieldAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["forest"] = NormalizeToken(EvocationFields.Forests.ToString()),
        ["river"] = NormalizeToken(EvocationFields.Rivers.ToString()),
        ["mountain"] = NormalizeToken(EvocationFields.Mountains.ToString()),
        ["desert"] = NormalizeToken(EvocationFields.Deserts.ToString()),
        ["city"] = NormalizeToken(EvocationFields.Cities.ToString()),
        ["sky"] = NormalizeToken(EvocationFields.Skies.ToString()),
        ["keeperofthewind"] = NormalizeToken(EvocationFields.KeeperOfWinds.ToString())
    };

    private readonly OptimizedSearchService _optimizedSearchService = new();
    private readonly CancellationTokenSource _cts = new();
    private DebouncedAsyncAction? _searchDebounce;

    private FilterSnapshot _applied = FilterSnapshot.Empty();
    private FilterSnapshot _pending = FilterSnapshot.Empty();

    private bool _isLoaded;
    private int _searchVersion;

    public ObservableCollection<GlobalSearchFilterSectionVm> FilterSections { get; } = new();

    public ICommand OpenFiltersCommand { get; }
    public ICommand CancelFiltersCommand { get; }
    public ICommand ApplyFiltersCommand { get; }
    public ICommand ToggleFilterChipCommand { get; }

    private bool _isFilterModalOpen;
    public bool IsFilterModalOpen
    {
        get => _isFilterModalOpen;
        private set => Set(ref _isFilterModalOpen, value);
    }

    private IReadOnlyList<GlobalSearchResultVm> _filteredResults = Array.Empty<GlobalSearchResultVm>();
    public IReadOnlyList<GlobalSearchResultVm> FilteredResults
    {
        get => _filteredResults;
        private set
        {
            _filteredResults = value ?? Array.Empty<GlobalSearchResultVm>();
            Raise();
            Raise(nameof(HasNoResults));
            Raise(nameof(EmptyStateText));
        }
    }

    private string _searchText = string.Empty;
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (!Set(ref _searchText, value ?? string.Empty))
                return;

            // Debounce search with 300ms delay to avoid excessive filtering
            _searchDebounce ??= new DebouncedAsyncAction(300, ApplyFiltersAsync);
            _searchDebounce.Trigger();
        }
    }

    private bool _isLoading;
    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            if (!Set(ref _isLoading, value))
                return;

            Raise(nameof(HasNoResults));
            Raise(nameof(EmptyStateText));
        }
    }

    public bool HasNoResults => !IsLoading && FilteredResults.Count == 0;

    public string EmptyStateText
    {
        get
        {
            if (IsLoading)
                return "Loading search data...";

            if (string.IsNullOrWhiteSpace(SearchText))
                return "Type to search spells, miracles, evocations, neuronics, classes, races, abilities, guilds, multi-classes, and multi-races.";

            return "No matches found.";
        }
    }

    public GlobalSearchVm(GlobalSearchPickerOptions picker)
    {
        _picker = picker;
        InitializeFilters(useSavedDefaults: true);

        _searchDebounce = new DebouncedAsyncAction(300, ApplyFiltersAsync);
        OpenFiltersCommand = new Command(OpenFilters);
        CancelFiltersCommand = new Command(CancelFilters);
        ApplyFiltersCommand = new Command(ApplyPendingFilters);
        ToggleFilterChipCommand = new Command<GlobalSearchFilterChipVm>(ToggleFilterChip);
        ToggleResultSelectionCommand = new Command<GlobalSearchResultVm>(ToggleResultSelection);
    }

    private static readonly FilterOption[] GuildTypeOptions =
        [new("church", "Church"), new("city", "City"), new("professional", "Professional"),
         new("political", "Political"), new("social", "Social")];
    private readonly Dictionary<string, string[]> _facetOptions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<GlobalSearchKind, int> _powerLimits = new();
    private Task? _facetLoad;
    private bool _editingDefaults;
    private readonly GlobalSearchPickerOptions? _picker;
    private readonly Dictionary<string, GlobalSearchResultVm> _selectedResults = new(StringComparer.OrdinalIgnoreCase);

    private void InitializeFilters(bool useSavedDefaults)
    {
        _applied = FilterSnapshot.Empty();
        if (_picker is { AllowAllKinds: false })
            _applied.Kinds.Add(_picker.Kind);
        else
            _applied.Kinds.UnionWith(KindOrder.Select(k => k.Kind));

        // Pickers are scoped by their caller; only the menu searches use the saved defaults.
        if (useSavedDefaults && _picker != null && !IsPickerMode && GlobalSearchFilterDefaults.Load(_picker.Kind) is { } keys)
        {
            var saved = FilterSnapshot.FromKeys(keys);
            if (!_picker.AllowAllKinds || saved.Kinds.Count == 0)
            {
                saved.Kinds.Clear();
                saved.Kinds.UnionWith(_applied.Kinds);
            }

            _applied = saved;
        }

        _pending = _applied.Clone();
    }

    public void BeginDefaultsEdit()
    {
        _editingDefaults = true;
        _pending = _applied.Clone();
        RebuildModal(resetRanges: true);
    }

    public void ToggleDefaultFilter(GlobalSearchFilterChipVm? chip)
    {
        ToggleFilterChip(chip);
        SaveDefaultFilters();
    }

    private void SaveDefaultFilters()
    {
        _applied = _pending.Clone();
        if (_picker != null)
            GlobalSearchFilterDefaults.Save(_picker.Kind, _applied.ToKeys());
    }

    public void ResetDefaultFilters()
    {
        if (_picker != null)
            GlobalSearchFilterDefaults.Clear(_picker.Kind);
        InitializeFilters(useSavedDefaults: false);
        RebuildModal(resetRanges: true);
    }

    public ICommand ToggleResultSelectionCommand { get; }
    public bool IsPickerMode => _picker?.SelectionOptions.SelectionType is SelectionType.Single or SelectionType.Multiple;
    public bool ShowNavigationMenu => !IsPickerMode;
    public bool ShowKindChips => _picker == null || _picker.AllowAllKinds;
    public string PickerTitle => _picker?.Title ?? string.Empty;
    public string PickerConfirmText => _picker?.FooterOptions?.ConfirmText ?? "Save";

    /// <summary>Etched section header: one per search kind, plus the global search page.</summary>
    public string? SectionBannerSource => _picker is null or { AllowAllKinds: true }
        ? IconAssets.SearchBanner
        : _picker.Kind switch
        {
            GlobalSearchKind.Race => IconAssets.RacesBanner,
            GlobalSearchKind.MultiRace => IconAssets.MultiRacesBanner,
            GlobalSearchKind.Class => IconAssets.ClassesBanner,
            GlobalSearchKind.MultiClass => IconAssets.MultiClassesBanner,
            GlobalSearchKind.Ability => IconAssets.AbilitiesBanner,
            GlobalSearchKind.Spell => IconAssets.SpellsBanner,
            GlobalSearchKind.Miracle => IconAssets.MiraclesBanner,
            GlobalSearchKind.Evocation => IconAssets.EvocationsBanner,
            GlobalSearchKind.Neuronic => IconAssets.NeuronicsBanner,
            GlobalSearchKind.Guild => IconAssets.GuildsBanner,
            _ => IconAssets.SearchBanner
        };

    public bool HasSectionBanner => SectionBannerSource != null && !IsPickerMode;
    public string SectionBannerTitle => _picker is null or { AllowAllKinds: true }
        ? "Search"
        : _picker.Kind switch
        {
            GlobalSearchKind.Race => "Races",
            GlobalSearchKind.MultiRace => "Multi-Races",
            GlobalSearchKind.Class => "Classes",
            GlobalSearchKind.MultiClass => "Multi-Classes",
            GlobalSearchKind.Ability => "Abilities",
            GlobalSearchKind.Spell => "Spells",
            GlobalSearchKind.Miracle => "Miracles",
            GlobalSearchKind.Evocation => "Evocations",
            GlobalSearchKind.Neuronic => "Neuronics",
            GlobalSearchKind.Guild => "Guilds",
            _ => "Search"
        };

    public string SearchPlaceholder => _picker == null
        ? "Search abilities, spells, miracles, evocations, neuronics..."
        : "Search...";

    private static string SelectionKey(GlobalSearchResultVm result)
        => $"{result.Kind}|{(string.IsNullOrWhiteSpace(result.DetailKey) ? result.Name : result.DetailKey)}";

    private void ToggleResultSelection(GlobalSearchResultVm? result)
    {
        if (!IsPickerMode || result == null)
            return;

        var key = SelectionKey(result);
        if (_selectedResults.Remove(key))
        {
            result.IsSelected = false;
        }
        else
        {
            if (_picker?.SelectionOptions.SelectionType == SelectionType.Single)
            {
                foreach (var selected in _selectedResults.Values)
                    selected.IsSelected = false;
                _selectedResults.Clear();
            }

            result.IsSelected = true;
            _selectedResults[key] = result;
        }
    }

    public IReadOnlyList<GlobalSearchResultVm> GetPickedResults() => _selectedResults.Values.ToList();

    private void OpenFilters()
    {
        _pending = _applied.Clone();
        RebuildModal(resetRanges: true);
        IsFilterModalOpen = true;
        _ = EnsureFacetOptionsAsync();
    }

    internal Task EnsureFacetOptionsAsync() => _facetLoad ??= LoadFacetOptionsAsync();

    private async Task LoadFacetOptionsAsync()
    {
        try
        {
            var session = LabyrintheSession.Shared;
            session.RequireVersion(_accountVersion);
            bool Show(GlobalSearchKind kind) => ShowKindChips || _picker?.Kind == kind;
            var options = new Dictionary<string, string[]>();
            var limits = new Dictionary<GlobalSearchKind, int>();
            var races = Show(GlobalSearchKind.Ability) || Show(GlobalSearchKind.Race) || Show(GlobalSearchKind.MultiRace)
                ? await PeopleService.GetAllAsync()
                : new Dictionary<string, PeopleRecord>();
            var classes = Show(GlobalSearchKind.Ability) || Show(GlobalSearchKind.Race) || Show(GlobalSearchKind.MultiClass)
                ? await ClassService.GetAllAsync()
                : new Dictionary<string, CharacterClassRecord>();

            if (Show(GlobalSearchKind.Race))
            {
                var lifeClasses = await LifeScalesService.GetClassNamesAsync();
                options["race-class"] = Sorted(lifeClasses.Where(name =>
                    classes.Any(pair => !pair.Value.NonStandard && SearchFacets.Normalize(pair.Key) == SearchFacets.Normalize(name))));
                options["race-people"] = Sorted(races.Values.Where(race => !race.NonStandard).SelectMany(race => race.PeopleType ?? []));
            }

            if (Show(GlobalSearchKind.Ability))
            {
                using var document = JsonDocument.Parse(await ServiceHelper.ReadPackageTextAsync("evolution_classes/merged.json"));
                var rules = document.RootElement.EnumerateArray()
                    .SelectMany(item => SearchFacets.ReadRules(SearchFacets.Property(item, "available"))).ToList();
                limits[GlobalSearchKind.Ability] = ReadPowerLimit(document, "cost");
                foreach (var group in SearchFacets.AvailabilityTitles.Keys)
                    options[$"ability-{group}"] = RuleOptions(rules, group);

                options["ability-class"] = Sorted(options["ability-class"].Concat(classes.Where(pair => !pair.Value.NonStandard).Select(pair => pair.Key)));
                options["ability-race"] = Sorted(options["ability-race"].Concat(races.Where(pair => !pair.Value.NonStandard).Select(pair => pair.Key)));
                options["ability-bracket"] = Sorted(options["ability-bracket"].Concat(classes.Values
                    .Where(record => !record.NonStandard).SelectMany(record => record.Brackets ?? []).Select(SearchFacets.CleanRuleValue)));
            }

            if (Show(GlobalSearchKind.Guild))
            {
                var guilds = await GuildsService.GetAllAsync();
                options["guild-people"] = RuleOptions(guilds.Values.SelectMany(guild => guild.Availability?.Rules ?? []), "people");
            }

            if (Show(GlobalSearchKind.MultiClass))
            {
                var catalogue = await MultiClassService.GetCatalogAsync();
                var rules = catalogue.MultiClasses.Values.SelectMany(item => item.AvailabilityOptions ?? [])
                    .SelectMany(option => option.Rules ?? []).ToList();
                options["multiclass-class"] = Sorted(RuleOptions(rules, "class")
                    .Concat(classes.Where(pair => !pair.Value.NonStandard).Select(pair => pair.Key)));
                options["multiclass-bracket"] = Sorted(RuleOptions(rules, "bracket")
                    .Concat(classes.Values.Where(record => !record.NonStandard)
                        .SelectMany(record => record.Brackets ?? []).Select(SearchFacets.CleanRuleValue)));
                limits[GlobalSearchKind.MultiClass] = catalogue.MultiClasses.Values.Select(item => item.MaxLevel).DefaultIfEmpty().Max();
            }

            if (Show(GlobalSearchKind.MultiRace))
            {
                var catalogue = await MultiRaceService.GetCatalogAsync();
                options["multirace-race"] = Sorted(RuleOptions(catalogue.MultiRaces.Values.SelectMany(item => item.AvailabilityOptions ?? [])
                    .SelectMany(option => option.Rules ?? []), "race")
                    .Concat(races.Where(pair => !pair.Value.NonStandard).Select(pair => pair.Key)));
                limits[GlobalSearchKind.MultiRace] = catalogue.MultiRaces.Values.Select(item => item.MaxLevel).DefaultIfEmpty().Max();
            }

            // Bounds come from public catalogue data so account content does not affect device-wide defaults.
            foreach (var (kind, path, field) in PowerCatalogues)
            {
                if (!Show(kind))
                    continue;

                using var document = JsonDocument.Parse(await ServiceHelper.ReadPackageTextAsync(path));
                limits[kind] = ReadPowerLimit(document, field);
            }

            session.Publish(_accountVersion, () =>
            {
                foreach (var (key, values) in options)
                    _facetOptions[key] = values;
                foreach (var (kind, limit) in limits)
                    _powerLimits[kind] = limit;
                RebuildModal(resetRanges: true);
            });
        }
        catch (Exception ex)
        {
            ServiceHelper.LogDbError("Search filter options load failed", ex);
        }
    }

    private static readonly (GlobalSearchKind Kind, string Path, string Field)[] PowerCatalogues =
    [
        (GlobalSearchKind.Spell, "grimoire/allSpells.json", "level"),
        (GlobalSearchKind.Miracle, "words_from_above/miracles.json", "power"),
        (GlobalSearchKind.Evocation, "druids_way/evocs.json", "power"),
        (GlobalSearchKind.Neuronic, "o-insight/o_insight_neuronics.json", "power")
    ];

    private static int ReadPowerLimit(JsonDocument document, string field)
        => document.RootElement.EnumerateArray()
            .Select(row => SearchFacets.Property(row, field))
            .Select(value => int.TryParse(value.ToString(), out var number) ? number : 0)
            .DefaultIfEmpty().Max();

    private static string[] RuleOptions(IEnumerable<labyItems.Models.Rules.RuleClause> rules, string group)
        => Sorted(rules.Where(rule => SearchFacets.RuleGroups(rule.Field).Contains(group))
            .SelectMany(rule => rule.Value).Select(SearchFacets.CleanRuleValue));

    private static string[] Sorted(IEnumerable<string> options)
        => options.Where(value => !string.IsNullOrWhiteSpace(value)).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(value => value, StringComparer.OrdinalIgnoreCase).ToArray();

    private void CancelFilters() => IsFilterModalOpen = false;

    private void ApplyPendingFilters()
    {
        _applied = _pending.Clone();
        IsFilterModalOpen = false;
        ApplyFilters();
    }

    private void ToggleFilterChip(GlobalSearchFilterChipVm? chip)
    {
        if (chip == null || !chip.IsEnabled)
            return;

        if (chip.Key.StartsWith(KindKeyPrefix, StringComparison.Ordinal))
        {
            if (_picker is { AllowAllKinds: false } || !Enum.TryParse<GlobalSearchKind>(chip.Key[KindKeyPrefix.Length..], out var kind))
                return;

            if (!_pending.Kinds.Add(kind))
                _pending.Kinds.Remove(kind);
        }
        else
        {
            var separator = chip.Key.IndexOf(':');
            if (separator <= 0)
                return;

            var set = _pending.GetTokens(chip.Key[..(separator + 1)]);
            var token = chip.Key[(separator + 1)..];
            if (set == null || token.Length == 0)
                return;

            if (!set.Add(token))
                set.Remove(token);
        }

        RebuildModal();
    }

    private void RebuildModal(bool resetRanges = false)
    {
        var kindChips = KindOrder.Select(k => new GlobalSearchFilterChipVm($"{KindKeyPrefix}{k.Kind}", k.Label,
            _pending.Kinds.Contains(k.Kind), false)).ToList();
        var sections = new List<GlobalSearchFilterSectionVm>();
        var target = sections;
        var prior = FlattenSections(FilterSections).ToArray();

        GlobalSearchFilterSectionVm? Existing(GlobalSearchKind kind, string title)
            => prior.FirstOrDefault(section => section.Kind == kind && section.Title == title);

        void AddChips(GlobalSearchKind kind, string title, List<GlobalSearchFilterChipVm> chips)
        {
            if (chips.Count == 0)
                return;
            if (_picker?.IsFilterAvailable is { } enabled)
                foreach (var chip in chips)
                    chip.IsEnabled = enabled(chip.Key);

            var section = Existing(kind, title) ?? new GlobalSearchFilterSectionVm(kind, title);
            PatchCollection(section.Chips, chips);
            target.Add(section);
        }

        void AddFacet(GlobalSearchKind kind, string title, string key, IEnumerable<string> values,
            Func<string, string>? token = null)
        {
            var chips = new List<GlobalSearchFilterChipVm>();
            AddOptionChips(chips, $"facet-{key}:", values.Select(value => new FilterOption((token ?? SearchFacets.Normalize)(value), value))
                .DistinctBy(option => option.Token, StringComparer.OrdinalIgnoreCase).ToArray(), _pending.Facet(key));
            AddChips(kind, title, chips);
        }

        void AddRange(GlobalSearchKind kind, string title, string key, int limit)
        {
            if (limit <= 0)
                return;
            var existing = Existing(kind, title);
            if (!resetRanges && existing is not null)
            {
                target.Add(existing);
                return;
            }

            var selected = new SearchRange(0, limit);
            var saved = _pending.Facet(key).FirstOrDefault();
            if (saved != null && SearchRange.TryParse(saved, out var range))
                selected = range;


            target.Add(new GlobalSearchFilterSectionVm(kind, title, existing?.IsExpanded ?? false)
            {
                Range = new SearchRangeFilterVm(title, limit, selected, range =>
                {
                    _pending.SetRange(key, range);
                    if (_editingDefaults)
                        SaveDefaultFilters();
                })
            });
        }

        void AddGroup(GlobalSearchKind kind, string title, Action build)
        {
            var parent = target;
            var group = Existing(kind, title) ?? new GlobalSearchFilterSectionVm(kind, title);
            var children = new List<GlobalSearchFilterSectionVm>();
            target = children;
            build();
            target = parent;
            if (children.Count == 0)
                return;
            if (!group.Subsections.SequenceEqual(children))
            {
                group.Subsections.Clear();
                foreach (var child in children)
                    group.Subsections.Add(child);
            }
            target.Add(group);
        }

        if (ShowKindChips)
        {
            AddChips(GlobalSearchKind.Global, "Categories", kindChips);
            AddFacet(GlobalSearchKind.Global, "Source", "source", SearchFacets.Books, SearchFacets.SourceKey);
        }
        foreach (var (kind, label) in KindOrder)
        {
            if (_pending.Kinds.Count != 0 && !_pending.Kinds.Contains(kind))
                continue;

            void BuildKind()
            {
                AddChips(kind, kind == GlobalSearchKind.Guild ? "Guild types" : "Catalogue filters", BuildSectionChips(kind));
                if (kind == GlobalSearchKind.Ability)
                {
                    AddRange(kind, "Tables", "ability-table", Enum.GetValues<AbilityTables>().Select(value => (int)value).Max());
                    if (!ShowKindChips)
                        AddFacet(kind, "Source book", "source", SearchFacets.Books, SearchFacets.SourceKey);
                    AddGroup(kind, "Availability", () =>
                    {
                        foreach (var (group, title) in SearchFacets.AvailabilityTitles)
                            AddFacet(kind, title, $"ability-{group}", Options($"ability-{group}"));
                    });
                }
                if (kind == GlobalSearchKind.Miracle)
                    AddFacet(kind, "Alignment", "miracle-moral", SearchFacets.Morals);
                if (kind == GlobalSearchKind.Race)
                {
                    AddFacet(kind, "Playable classes", "race-class", Options("race-class"));
                    AddFacet(kind, "People types", "race-people", Options("race-people"));
                    AddFacet(kind, "Traits", "race-trait", SearchFacets.RaceTraits);
                }
                if (kind == GlobalSearchKind.Guild)
                {
                    AddFacet(kind, "Alignment restrictions", "guild-moral", SearchFacets.Morals);
                    AddFacet(kind, "30k gift", "guild-gift", ["Has a 30k gift", "No 30k gift"]);
                    AddFacet(kind, "People types", "guild-people", Options("guild-people"));
                }
                if (kind == GlobalSearchKind.MultiClass)
                {
                    AddGroup(kind, "Availability", () =>
                    {
                        AddFacet(kind, "Classes", "multiclass-class", Options("multiclass-class"));
                        AddFacet(kind, "Brackets", "multiclass-bracket", Options("multiclass-bracket"));
                    });
                }
                if (kind == GlobalSearchKind.MultiRace)
                    AddGroup(kind, "Availability", () => AddFacet(kind, "Races", "multirace-race", Options("multirace-race")));

                var rangeTitle = kind switch
                {
                    GlobalSearchKind.Ability => "Points cost",
                    GlobalSearchKind.Spell => "Mana level",
                    GlobalSearchKind.Miracle => "Spirits",
                    GlobalSearchKind.Evocation => "Earth power (EP)",
                    GlobalSearchKind.Neuronic => "Power (TBLP)",
                    GlobalSearchKind.MultiClass or GlobalSearchKind.MultiRace => "Maximum level",
                    _ => null
                };
                if (rangeTitle != null && _powerLimits.TryGetValue(kind, out var limit))
                    AddRange(kind, rangeTitle, $"{kind.ToString().ToLowerInvariant()}-power", limit);
            }

            if (ShowKindChips)
                AddGroup(kind, label, BuildKind);
            else
                BuildKind();
        }

        if (sections.SequenceEqual(FilterSections))
            return;
        FilterSections.Clear();
        foreach (var section in sections)
            FilterSections.Add(section);
    }

    private static IEnumerable<GlobalSearchFilterSectionVm> FlattenSections(IEnumerable<GlobalSearchFilterSectionVm> sections)
        => sections.SelectMany(section => new[] { section }.Concat(FlattenSections(section.Subsections)));

    private string[] Options(string key) => _facetOptions.GetValueOrDefault(key) ?? [];

    private static void PatchCollection(ObservableCollection<GlobalSearchFilterChipVm> target, List<GlobalSearchFilterChipVm> desired)
    {
        if (target.Count == desired.Count
            && target.Zip(desired).All(p => string.Equals(p.First.Key, p.Second.Key, StringComparison.Ordinal)))
        {
            for (var i = 0; i < desired.Count; i++)
                target[i].UpdateFrom(desired[i]);
            return;
        }

        target.Clear();
        foreach (var chip in desired)
            target.Add(chip);
    }

    private List<GlobalSearchFilterChipVm> BuildSectionChips(GlobalSearchKind kind)
    {
        var chips = new List<GlobalSearchFilterChipVm>();
        switch (kind)
        {
            case GlobalSearchKind.Spell:
                AddTierChips(chips, "spell-tier:", _pending.SpellTiers);
                AddOptionChips(chips, "spell-colour:", SpellColourOptions, _pending.SpellColours);
                break;
            case GlobalSearchKind.Miracle:
                AddTierChips(chips, "miracle-tier:", _pending.MiracleTiers);
                AddOptionChips(chips, "miracle-sphere:", MiracleSphereOptions, _pending.MiracleSpheres);
                break;
            case GlobalSearchKind.Evocation:
                AddTierChips(chips, "evocation-tier:", _pending.EvocationTiers);
                AddOptionChips(chips, "evocation-field:", EvocationFieldOptions, _pending.EvocationFields);
                break;
            case GlobalSearchKind.Neuronic:
                AddOptionChips(chips, "neuro-type:", NeuroTypeOptions, _pending.NeuroTypes);
                break;
            case GlobalSearchKind.Guild:
                AddOptionChips(chips, "guild-type:", GuildTypeOptions, _pending.GuildTypes);
                break;
        }

        if (_picker?.IsFilterAvailable is { } isAvailable)
        {
            foreach (var chip in chips)
                chip.IsEnabled = isAvailable(chip.Key);
        }

        return chips;
    }

    public async Task EnsureLoadedAsync()
    {
        if (_isLoaded)
        {
            await ApplyFiltersAsync();
            return;
        }

        IsLoading = true;
        try
        {
            // No need to preload all results - OptimizedSearchService queries database directly
            _isLoaded = true;
            await ApplyFiltersAsync();
        }
        catch (Exception ex)
        {
            ServiceHelper.LogDbError("Search data load failed", ex);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void ApplyFilters()
    {
        if (!_isLoaded)
            return;

        // Use debounced filtering instead of immediate
        _searchDebounce?.Trigger();
    }

    private async Task ApplyFiltersAsync(CancellationToken cancellationToken = default)
    {
        if (!_isLoaded)
            return;

        var version = Interlocked.Increment(ref _searchVersion);
        var snapshot = _applied.Clone();
        var allFilters = snapshot.ToFilterSet();
        var query = _searchText;

        try
        {
            LabyrintheSession.Shared.RequireVersion(_accountVersion);
            var merged = new List<OptimizedSearchService.SearchResultDto>();
            var fetchSize = _picker?.AllowedNames != null ? 5000 : MaxVisibleResults;
            foreach (var kind in QueryKinds)
            {
                if (snapshot.Kinds.Count != 0 && !snapshot.Kinds.Contains(kind))
                    continue;

                cancellationToken.ThrowIfCancellationRequested();
                LabyrintheSession.Shared.RequireVersion(_accountVersion);
                var part = await _optimizedSearchService.SearchByKindAsync(kind, query, allFilters,
                    pageSize: fetchSize, cancellationToken: cancellationToken);
                merged.AddRange(part.Results);
            }

            var dtos = merged.Where(row => _picker?.AllowedNames == null || _picker.AllowedNames.Contains(row.Name))
                .OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase).ThenBy(row => row.Kind)
                .Take(MaxVisibleResults).ToList();

            var supplemental = await SearchEntitiesAsync(query, snapshot, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (version != _searchVersion)
                return;

            var converted = ConvertOptimizedResults(dtos);
            converted.AddRange(supplemental);
            if (_picker?.AllowedNames is { } allowed)
                converted = converted.Where(result => allowed.Contains(result.Name)).ToList();
            converted = converted.OrderBy(result => result.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(result => result.Kind).Take(MaxVisibleResults).ToList();

            if (IsPickerMode && _picker?.SelectionOptions.SelectedKeys is { Count: > 0 } initial)
            {
                foreach (var result in converted.Where(result => initial.Contains(result.Name)))
                {
                    result.IsSelected = true;
                    _selectedResults.TryAdd(SelectionKey(result), result);
                }
            }
            
            cancellationToken.ThrowIfCancellationRequested();
            for (var i = 0; i < converted.Count; i++)
                converted[i].IsAlternate = i % 2 == 1;

            LabyrintheSession.Shared.Publish(_accountVersion, () => FilteredResults = converted);
        }
        catch (OperationCanceledException)
        {
            // Search was cancelled by new search, ignore
        }
        catch (Exception ex)
        {
            ServiceHelper.LogDbError("ApplyFiltersAsync", ex);
        }
    }

    private async Task<List<GlobalSearchResultVm>> SearchEntitiesAsync(
        string query,
        FilterSnapshot filters,
        CancellationToken cancellationToken)
    {
        var selectedKinds = filters.Kinds;
        var results = new List<GlobalSearchResultVm>();
        var includeAll = selectedKinds.Count == 0;
        var source = filters.Facet("source");
        var q = (query ?? string.Empty).Trim().ToLowerInvariant();

        // 1. Classes
        if (includeAll || selectedKinds.Contains(GlobalSearchKind.Class))
        {
            var classes = await ClassService.GetAllAsync();
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var kvp in classes)
            {
                var name = kvp.Key;
                var rec = kvp.Value;
                if (rec == null || !SearchFacets.MatchesSource(source, rec.SourceBook ?? (rec.NonStandard ? null : "Classes"))) continue;

                var (_, category, bracketTags) = ClassCardVm.ParseBrackets(rec.Brackets);
                var summary = ClassCardVm.BuildSummaryFromLevels(rec.Levels);
                var bracketText = bracketTags != null ? string.Join(" ", bracketTags) : string.Empty;

                if (q.Length == 0 ||
                    name.ToLowerInvariant().Contains(q) ||
                    category.ToLowerInvariant().Contains(q) ||
                    bracketText.ToLowerInvariant().Contains(q) ||
                    summary.ToLowerInvariant().Contains(q))
                {
                    results.Add(new GlobalSearchResultVm(
                        GlobalSearchKind.Class,
                        name,
                        category.Length > 0 ? category : "Class",
                        FontAwesomeGlyphs.CharacterClass,
                        $"Class · {bracketText}",
                        summary,
                        null, null, null, null, null)
                    {
                        DetailKey = name
                    });
                }
            }
        }

        // 2. Races
        if (includeAll || selectedKinds.Contains(GlobalSearchKind.Race))
        {
            var races = await PeopleService.GetAllAsync();
            cancellationToken.ThrowIfCancellationRequested();
            var classFilter = filters.Facet("race-class");
            var playableRaces = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (classFilter.Count > 0)
            {
                var classNames = await LifeScalesService.GetClassNamesAsync();
                foreach (var className in classNames.Where(name => classFilter.Contains(SearchFacets.Normalize(name))))
                {
                    var names = await LifeScalesService.GetRacesForClassAsync(className);
                    playableRaces.UnionWith(names.Select(SearchFacets.Normalize));
                }
            }

            foreach (var kvp in races)
            {
                var name = kvp.Key;
                var rec = kvp.Value;
                if (rec == null || !SearchFacets.MatchesSource(source, rec.NonStandard ? null : "Races")
                    || (classFilter.Count > 0 && !playableRaces.Contains(SearchFacets.Normalize(name)))
                    || !SearchFacets.Matches(filters.Facet("race-people"), (rec.PeopleType ?? []).Select(SearchFacets.Normalize))
                    || !SearchFacets.Matches(filters.Facet("race-trait"), (rec.Tags ?? []).Select(SearchFacets.Normalize)))
                    continue;

                var peopleType = rec.PeopleType != null ? string.Join(", ", rec.PeopleType) : string.Empty;
                var desc = rec.Description ?? string.Empty;

                if (q.Length == 0 ||
                    name.ToLowerInvariant().Contains(q) ||
                    peopleType.ToLowerInvariant().Contains(q) ||
                    desc.ToLowerInvariant().Contains(q))
                {
                    results.Add(new GlobalSearchResultVm(
                        GlobalSearchKind.Race,
                        name,
                        peopleType.Length > 0 ? peopleType : "Race",
                        FontAwesomeGlyphs.Race,
                        $"Race · {peopleType}",
                        desc,
                        null, null, null, null, null)
                    {
                        DetailKey = name
                    });
                }
            }
        }

        // 3. Guilds
        if (includeAll || selectedKinds.Contains(GlobalSearchKind.Guild))
        {
            var guilds = await GuildsService.GetAllAsync();
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var kvp in guilds)
            {
                var name = kvp.Key;
                var rec = kvp.Value;
                if (rec == null) continue;

                var ethos = rec.Ethos ?? string.Empty;
                var background = rec.Background ?? string.Empty;
                var type = (rec.Type ?? string.Empty).Trim();
                var rules = rec.Availability?.Rules;
                var church = type.Equals("church", StringComparison.OrdinalIgnoreCase)
                    || name.StartsWith("Church ", StringComparison.OrdinalIgnoreCase);
                var matchesType = GuildsService.MatchesTypeFilter(type, filters.GuildTypes)
                    || (church && filters.GuildTypes.Contains("church"));
                if (!matchesType || !SearchFacets.MatchesSource(source, rec.Source)
                    || !SearchFacets.MatchesRules(rules, "moral", filters.Facet("guild-moral"), requireRestriction: true)
                    || !SearchFacets.MatchesRules(rules, "people", filters.Facet("guild-people"), requireRestriction: true)
                    || !SearchFacets.Matches(filters.Facet("guild-gift"), [rec.Has30KGift ? "hasa30kgift" : "no30kgift"]))
                    continue;

                if (q.Length == 0 ||
                    name.ToLowerInvariant().Contains(q) ||
                    type.ToLowerInvariant().Contains(q) ||
                    ethos.ToLowerInvariant().Contains(q) ||
                    background.ToLowerInvariant().Contains(q))
                {
                    results.Add(new GlobalSearchResultVm(
                        GlobalSearchKind.Guild,
                        name,
                        type.Length > 0 ? type : "Guild",
                        FontAwesomeGlyphs.Guild,
                        $"Guild · {type}",
                        ethos.Length > 0 ? ethos : background,
                        null, null, null, null, null)
                    {
                        DetailKey = name
                    });
                }
            }
        }

        // 4. Multi-Classes
        if (includeAll || selectedKinds.Contains(GlobalSearchKind.MultiClass))
        {
            var mcCatalog = await MultiClassService.GetCatalogAsync();
            cancellationToken.ThrowIfCancellationRequested();
            var classFilter = filters.Facet("multiclass-class");
            var bracketFilter = filters.Facet("multiclass-bracket");
            var classBrackets = classFilter.Count > 0 || bracketFilter.Count > 0
                ? SearchFacets.ClassBrackets(await ClassService.GetAllAsync())
                : null;
            foreach (var pair in mcCatalog.MultiClasses)
            {
                var name = !string.IsNullOrWhiteSpace(pair.Value.DisplayName) ? pair.Value.DisplayName.Trim() : pair.Key;
                var powerBase = MultiPathWizardHelpers.ResolvePowerBase<
                    MultiClassDefinition, MultiClassAvailabilityOption, MultiClassLevelAbility, MultiClassSystemEffect>(pair.Value);
                var maxLevel = MultiPathWizardHelpers.ResolveMaxLevel<
                    MultiClassDefinition, MultiClassAvailabilityOption, MultiClassLevelAbility, MultiClassSystemEffect>(pair.Value);

                if (!SearchFacets.MatchesSource(source, "Classes")
                    || !SearchFacets.MatchesRange(filters, "multiclass-power", maxLevel)
                    || (classBrackets != null && !(pair.Value.AvailabilityOptions ?? []).Any(option =>
                        SearchFacets.MatchesClassAvailability(option.Rules, classFilter, bracketFilter, classBrackets))))
                    continue;

                if (q.Length == 0 ||
                    name.ToLowerInvariant().Contains(q) ||
                    powerBase.ToLowerInvariant().Contains(q))
                {
                    results.Add(new GlobalSearchResultVm(
                        GlobalSearchKind.MultiClass,
                        name,
                        powerBase.Length > 0 ? powerBase : "Multi-Class",
                        FontAwesomeGlyphs.MultiClass,
                        $"Multi-Class · Max Level {maxLevel}",
                        $"Progress up to level {maxLevel} in {powerBase}",
                        null, null, null, null, null)
                    {
                        DetailKey = pair.Key
                    });
                }
            }
        }

        // 5. Multi-Races
        if (includeAll || selectedKinds.Contains(GlobalSearchKind.MultiRace))
        {
            var mrCatalog = await MultiRaceService.GetCatalogAsync();
            var selectedRaces = filters.Facet("multirace-race");
            var raceTraits = selectedRaces.Count == 0 ? null : (await PeopleService.GetAllAsync())
                .GroupBy(pair => SearchFacets.Normalize(pair.Key)).ToDictionary(group => group.Key, group =>
                    group.SelectMany(pair => pair.Value.Tags ?? []).ToArray());
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var pair in mrCatalog.MultiRaces)
            {
                var name = !string.IsNullOrWhiteSpace(pair.Value.DisplayName) ? pair.Value.DisplayName.Trim() : pair.Key;
                var powerBase = MultiPathWizardHelpers.ResolvePowerBase<
                    MultiRaceDefinition, MultiRaceAvailabilityOption, MultiRaceLevelAbility, MultiRaceSystemEffect>(pair.Value);
                var maxLevel = MultiPathWizardHelpers.ResolveMaxLevel<
                    MultiRaceDefinition, MultiRaceAvailabilityOption, MultiRaceLevelAbility, MultiRaceSystemEffect>(pair.Value);

                if (!SearchFacets.MatchesSource(source, "Races")
                    || !SearchFacets.MatchesRange(filters, "multirace-power", maxLevel)
                    || (raceTraits != null && !(pair.Value.AvailabilityOptions ?? []).Any(option =>
                        SearchFacets.MatchesRaceAvailability(option.Rules, selectedRaces, raceTraits))))
                    continue;

                if (q.Length == 0 ||
                    name.ToLowerInvariant().Contains(q) ||
                    powerBase.ToLowerInvariant().Contains(q))
                {
                    results.Add(new GlobalSearchResultVm(
                        GlobalSearchKind.MultiRace,
                        name,
                        powerBase.Length > 0 ? powerBase : "Multi-Race",
                        FontAwesomeGlyphs.MultiRace,
                        $"Multi-Race · Max Level {maxLevel}",
                        $"Progress up to level {maxLevel} in {powerBase}",
                        null, null, null, null, null)
                    {
                        DetailKey = pair.Key
                    });
                }
            }
        }

        return results;
    }

    /// <summary>
    /// Converts OptimizedSearchService results back to GlobalSearchResultVm format.
    /// This bridges the optimized database queries with the existing UI model.
    /// </summary>
    private List<GlobalSearchResultVm> ConvertOptimizedResults(IReadOnlyList<OptimizedSearchService.SearchResultDto> results)
    {
        var converted = new List<GlobalSearchResultVm>();

        foreach (var result in results)
        {
            var kind = (GlobalSearchKind)result.Kind;
            var vm = kind switch
            {
                GlobalSearchKind.Ability => CreateAbilityResultFromDto(result),
                GlobalSearchKind.Spell => CreateSpellResultFromDto(result),
                GlobalSearchKind.Miracle => CreateMiracleResultFromDto(result),
                GlobalSearchKind.Evocation => CreateEvocationResultFromDto(result),
                GlobalSearchKind.Neuronic => CreateNeuronicResultFromDto(result),
                _ => null
            };

            if (vm != null)
            {
                if (_selectedResults.TryGetValue(SelectionKey(vm), out var selected))
                {
                    vm = selected;
                }

                converted.Add(vm);
            }
        }

        return converted;
    }

    private GlobalSearchResultVm CreateAbilityResultFromDto(OptimizedSearchService.SearchResultDto dto)
    {
        return new GlobalSearchResultVm(
            Kind: GlobalSearchKind.Ability,
            Name: dto.Name,
            GroupText: dto.ExtraInfo ?? string.Empty,
            IconGlyph: FontAwesomeGlyphs.Settings,
            MetaText: $"Ability · {dto.ExtraInfo}",
            DescriptionText: dto.Description,
            Ability: null, // Loaded lazily when the card is opened.
            Spell: null,
            Miracle: null,
            Evocation: null,
            Neuronic: null)
        {
            DetailKey = string.IsNullOrWhiteSpace(dto.LookupKey) ? dto.Name : dto.LookupKey,
            AbilityTable = dto.AbilityTable
        };
    }

    private GlobalSearchResultVm CreateSpellResultFromDto(OptimizedSearchService.SearchResultDto dto)
    {
        return new GlobalSearchResultVm(
            Kind: GlobalSearchKind.Spell,
            Name: dto.Name,
            GroupText: dto.ExtraInfo ?? string.Empty,
            IconGlyph: FontAwesomeGlyphs.Specialisation,
            MetaText: $"Spell · {dto.ExtraInfo}",
            DescriptionText: dto.Description,
            Ability: null,
            Spell: null,
            Miracle: null,
            Evocation: null,
            Neuronic: null)
        {
            DetailKey = string.IsNullOrWhiteSpace(dto.LookupKey) ? dto.Name : dto.LookupKey
        };
    }

    private GlobalSearchResultVm CreateMiracleResultFromDto(OptimizedSearchService.SearchResultDto dto)
    {
        return new GlobalSearchResultVm(
            Kind: GlobalSearchKind.Miracle,
            Name: dto.Name,
            GroupText: dto.ExtraInfo ?? string.Empty,
            IconGlyph: FontAwesomeGlyphs.Star,
            MetaText: $"Miracle · {dto.ExtraInfo}",
            DescriptionText: dto.Description,
            Ability: null,
            Spell: null,
            Miracle: null,
            Evocation: null,
            Neuronic: null)
        {
            DetailKey = string.IsNullOrWhiteSpace(dto.LookupKey) ? dto.Name : dto.LookupKey
        };
    }

    private GlobalSearchResultVm CreateEvocationResultFromDto(OptimizedSearchService.SearchResultDto dto)
    {
        return new GlobalSearchResultVm(
            Kind: GlobalSearchKind.Evocation,
            Name: dto.Name,
            GroupText: dto.ExtraInfo ?? string.Empty,
            IconGlyph: FontAwesomeGlyphs.Tree,
            MetaText: $"Evocation · {dto.ExtraInfo}",
            DescriptionText: dto.Description,
            Ability: null,
            Spell: null,
            Miracle: null,
            Evocation: null,
            Neuronic: null)
        {
            DetailKey = string.IsNullOrWhiteSpace(dto.LookupKey) ? dto.Name : dto.LookupKey
        };
    }

    private GlobalSearchResultVm CreateNeuronicResultFromDto(OptimizedSearchService.SearchResultDto dto)
    {
        return new GlobalSearchResultVm(
            Kind: GlobalSearchKind.Neuronic,
            Name: dto.Name,
            GroupText: dto.ExtraInfo ?? string.Empty,
            IconGlyph: string.Empty,
            MetaText: $"Neuronic - {dto.ExtraInfo}",
            DescriptionText: dto.Description,
            Ability: null,
            Spell: null,
            Miracle: null,
            Evocation: null,
            Neuronic: null)
        {
            DetailKey = string.IsNullOrWhiteSpace(dto.LookupKey) ? dto.Name : dto.LookupKey
        };
    }

    private static void AddTierChips(List<GlobalSearchFilterChipVm> chips, string prefix, IReadOnlySet<string> selectedTokens)
    {
        var handbookToken = NormalizeToken(TierHandbook);
        var advancedToken = NormalizeToken(TierAdvanced);

        chips.Add(new GlobalSearchFilterChipVm($"{prefix}{handbookToken}", TierHandbook, selectedTokens.Contains(handbookToken), false));
        chips.Add(new GlobalSearchFilterChipVm($"{prefix}{advancedToken}", TierAdvanced, selectedTokens.Contains(advancedToken), false));
    }

    private static void AddOptionChips(
        List<GlobalSearchFilterChipVm> chips,
        string prefix,
        IReadOnlyList<FilterOption> options,
        IReadOnlySet<string> selectedTokens)
    {
        foreach (var option in options)
        {
            chips.Add(new GlobalSearchFilterChipVm(
                key: $"{prefix}{option.Token}",
                label: option.Label,
                isSelected: selectedTokens.Contains(option.Token),
                isBack: false));
        }
    }

    private static string StripMajorMinorPrefix(string? raw)
    {
        var text = (raw ?? string.Empty).Trim();
        if (text.Length == 0)
            return string.Empty;

        if (text.StartsWith("Major", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("Minor", StringComparison.OrdinalIgnoreCase))
        {
            if (text.Length <= 5)
                return string.Empty;

            return text[5..].TrimStart(' ', ':', '-').Trim();
        }

        return text;
    }

    private static string NormalizeToken(string? value)
    {
        var text = value ?? string.Empty;
        var chars = text.Where(char.IsLetterOrDigit).ToArray();
        return new string(chars).ToLowerInvariant();
    }

    private static IReadOnlyList<FilterOption> BuildSpellColourOptions()
    {
        var options = Enum.GetValues<MagicColours>()
            .Select(c => new FilterOption(
                Token: NormalizeToken(c.ToString()),
                Label: EnumDisplayFormatter.Format(c)))
            .ToList();

        if (options.All(o => !string.Equals(o.Label, "Sorcorial", StringComparison.OrdinalIgnoreCase)))
            options.Add(new FilterOption(NormalizeToken("Sorcorial"), "Sorcorial"));

        return options;
    }

    private static IReadOnlyList<FilterOption> BuildMiracleSphereOptions()
    {
        return Enum.GetValues<SpiritualSpheres>()
            .Select(s => s is SpiritualSpheres.GoodlyWitchcraft or SpiritualSpheres.EvilWitchcraft
                ? "Witchcraft" : StripMajorMinorPrefix(EnumDisplayFormatter.Format(s)))
            .Where(label => !string.IsNullOrWhiteSpace(label))
            .Where(label => !string.Equals(NormalizeToken(label), "universal", StringComparison.OrdinalIgnoreCase))
            .Select(label => new FilterOption(NormalizeToken(label), label))
            .Distinct()
            .ToList();
    }

    private static IReadOnlyList<FilterOption> BuildEvocationFieldOptions()
    {
        return Enum.GetValues<EvocationFields>()
            .Select(field => new FilterOption(
                Token: NormalizeToken(field.ToString()),
                Label: EnumDisplayFormatter.Format(field)))
            .ToList();
    }

    private static IReadOnlyList<FilterOption> BuildNeuroTypeOptions()
    {
        return new[]
        {
            new FilterOption(NormalizeToken(NeuroOptionType.Active.ToString()), "Active"),
            new FilterOption(NormalizeToken(NeuroOptionType.Passive.ToString()), "Passive")
        };
    }

    private static GlobalSearchResultVm CreateAbilityResult(EvolutionService.AbilityResult ability)
    {
        var title = (string.IsNullOrWhiteSpace(ability.DisplayName)
            ? ability.Index
            : ability.DisplayName).Trim();
        var avail = BuildAvailabilityDisplay(ability.Available);
        var cost = BuildAbilityCostDisplay(ability);
        var meta = avail.Length > 0
            ? $"Ability · Table {ability.Table} · Cost {cost} · {avail}"
            : $"Ability · Table {ability.Table} · Cost {cost}";

        if (ability.IsNonStandard)
            meta += " · Non-standard";

        return new GlobalSearchResultVm(
            Kind: GlobalSearchKind.Ability,
            Name: title,
            GroupText: $"Table {ability.Table}",
            IconGlyph: FontAwesomeGlyphs.Settings,
            MetaText: meta,
            DescriptionText: (ability.Description ?? string.Empty).Trim(),
            Ability: ability,
            Spell: null,
            Miracle: null,
            Evocation: null,
            Neuronic: null);
    }

    private static string BuildAbilityCostDisplay(EvolutionService.AbilityResult ability)
    {
        var cost = Math.Max(0, ability.Cost);
        if (!ability.CanBuyMultiple)
            return cost.ToString();

        if (ability.MaxAvailable is { } max && max > 0)
            return $"({cost}/{max})";

        return $"({cost}/∞)";
    }

    private static string BuildAvailabilityDisplay(string? rawAvailability)
    {
        var text = (rawAvailability ?? string.Empty).Trim();
        if (text.Length == 0)
            return string.Empty;

        try
        {
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.ValueKind == JsonValueKind.String)
                return (doc.RootElement.GetString() ?? string.Empty).Trim();

            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                var parts = doc.RootElement
                    .EnumerateArray()
                    .Where(e => e.ValueKind == JsonValueKind.String)
                    .Select(e => (e.GetString() ?? string.Empty).Trim())
                    .Where(e => e.Length > 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                return parts.Count == 0 ? string.Empty : string.Join(", ", parts);
            }

            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in doc.RootElement.EnumerateObject())
                {
                    if (!property.Name.Equals("Display", StringComparison.OrdinalIgnoreCase)
                        && !property.Name.Equals("Label", StringComparison.OrdinalIgnoreCase)
                        && !property.Name.Equals("Value", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (property.Value.ValueKind == JsonValueKind.String)
                        return (property.Value.GetString() ?? string.Empty).Trim();

                    if (property.Value.ValueKind == JsonValueKind.Array)
                    {
                        var parts = property.Value
                            .EnumerateArray()
                            .Where(e => e.ValueKind == JsonValueKind.String)
                            .Select(e => (e.GetString() ?? string.Empty).Trim())
                            .Where(e => e.Length > 0)
                            .Distinct(StringComparer.OrdinalIgnoreCase)
                            .ToList();

                        return parts.Count == 0 ? string.Empty : string.Join(", ", parts);
                    }
                }
            }
        }
        catch
        {
            // non-JSON availability string
        }

        return text;
    }

    private static GlobalSearchResultVm CreateSpellResult(SpellService.SpellRaw spell)
    {
        var colour = (spell.colour ?? string.Empty).Trim();
        var meta = colour.Length > 0
            ? $"Spell · Lvl {Math.Max(0, spell.level)} · {colour}"
            : $"Spell · Lvl {Math.Max(0, spell.level)}";

        if (spell.nonStandard)
            meta += " · Non-standard";

        return new GlobalSearchResultVm(
            Kind: GlobalSearchKind.Spell,
            Name: (spell.name ?? string.Empty).Trim(),
            GroupText: colour,
            IconGlyph: FontAwesomeGlyphs.Specialisation,
            MetaText: meta,
            DescriptionText: (spell.description ?? string.Empty).Trim(),
            Ability: null,
            Spell: spell,
            Miracle: null,
            Evocation: null,
            Neuronic: null);
    }

    private static GlobalSearchResultVm CreateMiracleResult(MiracleService.MiracRaw miracle)
    {
        var alignment = (miracle.alignment ?? string.Empty).Trim();
        var sphere = (miracle.sphere ?? string.Empty).Trim();
        var tags = new List<string> { $"P{Math.Max(0, miracle.power)}" };
        if (alignment.Length > 0) tags.Add(alignment);
        if (sphere.Length > 0) tags.Add(sphere);

        var meta = tags.Count > 0
            ? $"Miracle · {string.Join(" · ", tags)}"
            : "Miracle";

        if (miracle.nonStandard)
            meta += " · Non-standard";

        return new GlobalSearchResultVm(
            Kind: GlobalSearchKind.Miracle,
            Name: (miracle.name ?? string.Empty).Trim(),
            GroupText: sphere,
            IconGlyph: FontAwesomeGlyphs.Star,
            MetaText: meta,
            DescriptionText: (miracle.description ?? string.Empty).Trim(),
            Ability: null,
            Spell: null,
            Miracle: miracle,
            Evocation: null,
            Neuronic: null);
    }

    private static GlobalSearchResultVm CreateEvocationResult(DruidEvocationService.EvocRaw evocation)
    {
        var fields = (evocation.fields ?? new List<string>())
            .Select(f => (f ?? string.Empty).Trim())
            .Where(f => f.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var meta = fields.Count > 0
            ? $"Evocation · {Math.Max(0, evocation.power)} EP · {string.Join(", ", fields)}"
            : $"Evocation · {Math.Max(0, evocation.power)} EP";

        if (evocation.nonStandard)
            meta += " · Non-standard";

        return new GlobalSearchResultVm(
            Kind: GlobalSearchKind.Evocation,
            Name: (evocation.name ?? string.Empty).Trim(),
            GroupText: string.Join(", ", fields),
            IconGlyph: FontAwesomeGlyphs.Tree,
            MetaText: meta,
            DescriptionText: (evocation.description ?? string.Empty).Trim(),
            Ability: null,
            Spell: null,
            Miracle: null,
            Evocation: evocation,
            Neuronic: null);
    }

    private static GlobalSearchResultVm CreateNeuronicResult(NeuronicService.NeuronicRaw neuronic)
    {
        var type = NeuronicService.FormatType(neuronic.Type);
        var meta = $"Neuronic - {Math.Max(0, neuronic.power)} TBLP";
        if (!type.Equals("None", StringComparison.OrdinalIgnoreCase))
            meta += $" - {type}";

        return new GlobalSearchResultVm(
            Kind: GlobalSearchKind.Neuronic,
            Name: (neuronic.name ?? string.Empty).Trim(),
            GroupText: type,
            IconGlyph: string.Empty,
            MetaText: meta,
            DescriptionText: (neuronic.description ?? string.Empty).Trim(),
            Ability: null,
            Spell: null,
            Miracle: null,
            Evocation: null,
            Neuronic: neuronic);
    }

    private void Raise([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;

        field = value;
        Raise(name);
        return true;
    }

}
