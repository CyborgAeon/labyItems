using labyItems.Models.Characters;
using labyItems.Models.Enums;
using labyItems.Models.Search;
using labyItems.Pages.Characters.ViewModels;
using labyItems.Pages.Search;
using labyItems.Services;
using labyItems.Services.Guilds;

namespace labyItems.Pages.Characters;

public partial class CharacterReviewPage
{
    private const string HermitMiracles = "hermit-miracles";
    private const string Scriptures = "scriptures";
    private const string BaseEvocations = "base-evocations";
    private const string LearnedEvocations = "learned-evocations";

    private readonly CharacterAdvancementDomainService _powerListRules = new();
    private IReadOnlyList<MiracleService.MiracRaw> _reviewMiracles = [];
    private IReadOnlyList<DruidEvocationService.EvocRaw> _reviewEvocations = [];
    private bool _hasGuildMiracleList;
    private bool _hasGuildEvocationList;
    private readonly List<EvocationListEntryDraft> _guildEvocations = new();
    private bool _editingPowerLists;

    private async Task CheckGuildPowerListAccessAsync(CancellationToken token)
    {
        _hasGuildMiracleList = _hasGuildEvocationList = false;
        if (_draft.Guilds.Count == 0)
            return;

        var miracles = await GuildMiracleListCatalogue.GetAllAsync();
        var guilds = await GuildCatalogue.GetAllAsync();
        token.ThrowIfCancellationRequested();
        LabyrintheSession.Shared.RequireVersion(_accountVersion);
        _hasGuildMiracleList = GuildMiracleAccessResolver.ResolveCharacterMembership(_draft, miracles).List != null;
        _hasGuildEvocationList = _draft.Guilds.Any(name =>
            guilds.TryGetValue(name, out var guild) && guild.EvocationList is { Count: > 0 });
    }

    private async Task LoadMiracleReviewAsync(CancellationToken token)
    {
        var catalogue = await MiracleService.GetAllAsync();
        token.ThrowIfCancellationRequested();
        LabyrintheSession.Shared.RequireVersion(_accountVersion);
        var guildLists = await _advanceVm.LoadReviewGuildMiracleListsAsync(catalogue, _accountVersion);
        token.ThrowIfCancellationRequested();
        LabyrintheSession.Shared.RequireVersion(_accountVersion);
        _reviewMiracles = catalogue;
        _hasGuildMiracleList = guildLists.Count > 0;

        MiracleReviewGroups.Clear();
        foreach (var list in guildLists)
            AddMiracleGroup(list.Name, list.Entries);
        if (!_hasGuildMiracleList && (_advanceVm.ShowPriestMiracleLists || FindMiracleDraft(false)?.Entries?.Count > 0))
            AddMiracleGroup("Base List (Hermit Priest)", FindMiracleDraft(false)?.Entries, HermitMiracles);

        if (_hasGuildMiracleList || _advanceVm.ShowPriestMiracleLists || FindMiracleDraft(true)?.Entries?.Count > 0)
            AddMiracleGroup("Scriptures of Faith", FindMiracleDraft(true)?.Entries, Scriptures);

        if (_advanceVm.ShowEvilStairway || _draft.EvilStairwayList?.Entries?.Count > 0)
            AddMiracleGroup("Evil Stairway", _draft.EvilStairwayList?.Entries, "evil-stairway");
    }

    private MiracleListDraft? FindMiracleDraft(bool scriptures)
        => (_draft.MiracleLists ?? []).FirstOrDefault(list => list.IsScriptures == scriptures && !list.IsImported);

    private void AddMiracleGroup(string title, IReadOnlyList<MiracleListEntryDraft>? entries, string? action = null)
    {
        var list = entries ?? [];
        var summary = action == Scriptures
            ? $"{list.Count}/{_powerListRules.GetScriptureTablesReached(_draft.Points)} scriptures"
            : action == HermitMiracles ? $"{list.Sum(entry => entry.Power)}/60 spirits" : string.Empty;
        MiracleReviewGroups.Add(new ReviewGroupVm(title, summary,
            list.OrderBy(entry => entry.Power).ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
                .Select(entry => new ReviewEntryVm(ReviewEntryKind.Miracle, entry.Name,
                    string.Join(" · ", new[] { $"P{entry.Power}", entry.Alignment, entry.Sphere }
                        .Where(value => !string.IsNullOrWhiteSpace(value))), detailKey: entry.Name,
                    powerListAction: action is HermitMiracles or Scriptures ? action : null))
                .ToList(), action, action == "evil-stairway" ? "Edit Evil Stairway" : "Add miracles"));
    }

    private async Task LoadEvocationReviewAsync(CancellationToken token)
    {
        var catalogue = await EvocationCatalogService.GetAllAsync();
        var guilds = await GuildCatalogue.GetAllAsync();
        token.ThrowIfCancellationRequested();
        LabyrintheSession.Shared.RequireVersion(_accountVersion);
        _reviewEvocations = catalogue;
        _guildEvocations.Clear();
        EvocationReviewGroups.Clear();
        _hasGuildEvocationList = false;
        foreach (var name in _draft.Guilds.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!guilds.TryGetValue(name, out var guild) || guild.EvocationList is not { Count: > 0 } names)
                continue;

            _hasGuildEvocationList = true;
            var entries = names.Distinct(StringComparer.OrdinalIgnoreCase).Select(entryName =>
            {
                var evocation = catalogue.FirstOrDefault(item => string.Equals(item.name, entryName, StringComparison.OrdinalIgnoreCase));
                return evocation == null ? new EvocationListEntryDraft { Name = entryName } : ToEvocationEntry(evocation);
            }).ToList();
            _guildEvocations.AddRange(entries);
            AddEvocationGroup($"Base List ({name})", entries);
        }

        if (!_hasGuildEvocationList)
            AddEvocationGroup("Base List", FindBaseEvocationDraft()?.Entries ?? [], BaseEvocations);

        var acquired = (_draft.EvocationLists ?? []).Where(list => list.IsPost8th).SelectMany(list => list.Entries ?? [])
            .Concat(_draft.GetLearnedEvocations())
            .DistinctBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase);
        AddEvocationGroup("Acquired Evocations", acquired, LearnedEvocations);
    }

    private EvocationListDraft? FindBaseEvocationDraft()
        => (_draft.EvocationLists ?? []).FirstOrDefault(list => !list.IsPost8th);

    private void AddEvocationGroup(string title, IEnumerable<EvocationListEntryDraft> entries, string? action = null)
        => EvocationReviewGroups.Add(new ReviewGroupVm(title,
            action == LearnedEvocations ? _selectedSpend?.Name ?? string.Empty : string.Empty,
            entries.OrderBy(entry => entry.Power).ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
                .Select(entry => new ReviewEntryVm(ReviewEntryKind.Evocation, entry.Name,
                    $"P{entry.Power}{(entry.IsAdvanced ? " · Advanced" : string.Empty)}", detailKey: entry.Name,
                    powerListAction: action))
                .ToList(), action, action == LearnedEvocations ? "Learn evocations" : "Add evocations"));

    private async void OnPowerListAddClicked(object sender, EventArgs e)
    {
        if (_editingPowerLists || sender is not Button { CommandParameter: string action })
            return;

        _editingPowerLists = true;
        try
        {
            LabyrintheSession.Shared.RequireVersion(_accountVersion);
            if (action == "evil-stairway")
                await Navigation.PushAsync(new AdvanceCharacterPage(_draft, AdvanceCharacterTab.Miracles));
            else if (action is HermitMiracles or Scriptures)
                await EditReviewMiraclesAsync(action == Scriptures);
            else
                await EditReviewEvocationsAsync(action == LearnedEvocations);
        }
        catch (Exception ex)
        {
            Helpers.RuntimeLog.Write("CHARACTER_REVIEW_POWER_LIST", "Could not update a character power list.", ex);
            if (LabyrintheSession.Shared.Version == _accountVersion)
                await DisplayAlert("Could not update list", ex.Message, "OK");
        }
        finally
        {
            _editingPowerLists = false;
        }
    }

    private async void OnPowerListRemoveClicked(object sender, EventArgs e)
    {
        if (_editingPowerLists
            || sender is not Controls.ListItemRowView { ActionCommandParameter: ReviewEntryVm { PowerListAction: { } action } row }
            || LabyrintheSession.Shared.Version != _accountVersion)
            return;

        _editingPowerLists = true;
        try
        {
            bool Matches(string name) => string.Equals(name, row.DetailKey, StringComparison.OrdinalIgnoreCase);
            switch (action)
            {
                case HermitMiracles:
                case Scriptures:
                    FindMiracleDraft(action == Scriptures)?.Entries.RemoveAll(entry => Matches(entry.Name));
                    break;
                case BaseEvocations:
                    FindBaseEvocationDraft()?.Entries.RemoveAll(entry => Matches(entry.Name));
                    break;
                case LearnedEvocations:
                    if (_selectedSpend != null)
                    {
                        var ids = _selectedSpend.Entries.Where(entry => entry.Type == CharacterSpendEntryType.LearnedEvocation
                            && Matches(entry.Key)).Select(entry => entry.Id).ToArray();
                        _spendService.RemoveEntries(_selectedSpend, ids);
                    }
                    foreach (var list in (_draft.EvocationLists ?? []).Where(list => list.IsPost8th))
                        list.Entries.RemoveAll(entry => Matches(entry.Name));
                    RefreshSpendRows();
                    break;
            }

            await SavePowerListsAsync();
        }
        catch (Exception ex)
        {
            Helpers.RuntimeLog.Write("CHARACTER_REVIEW_POWER_LIST", "Could not remove a power from a character list.", ex);
            if (LabyrintheSession.Shared.Version == _accountVersion)
                await DisplayAlert("Could not update list", ex.Message, "OK");
        }
        finally
        {
            _editingPowerLists = false;
        }
    }

    private async Task EditReviewMiraclesAsync(bool scriptures)
    {
        if (!scriptures && _hasGuildMiracleList)
            return;

        var current = FindMiracleDraft(scriptures);
        var entries = current?.Entries ?? [];
        var known = entries.Select(entry => entry.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var alignments = _powerListRules.GetAllowedMiracleAlignments(_draft.Alignment, entries, lockTrueNeutral: true);
        var allowed = _reviewMiracles.Where(miracle => !known.Contains(miracle.name)
                && alignments.Contains(_powerListRules.NormalizeAlignmentToken(miracle.alignment))
                && !string.Equals(miracle.sphere, "Denominational", StringComparison.OrdinalIgnoreCase)
                && PathPowerRules.TryResolveOwnMiracle(_draft.Path, miracle.name, miracle.alignment, out _))
            .Select(miracle => miracle.name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var selected = await PickPowerListEntriesAsync(GlobalSearchKind.Miracle,
            scriptures ? "Add Scriptures of Faith" : "Add base miracles", allowed);
        var additions = selected.Select(result => result.Miracle ?? _reviewMiracles.FirstOrDefault(item =>
                string.Equals(item.name, result.Name, StringComparison.OrdinalIgnoreCase))).OfType<MiracleService.MiracRaw>()
            .Where(miracle => allowed.Contains(miracle.name)).DistinctBy(miracle => miracle.name, StringComparer.OrdinalIgnoreCase)
            .Select(miracle => new MiracleListEntryDraft
            {
                Name = miracle.name, Power = miracle.power, Alignment = miracle.alignment,
                Sphere = miracle.sphere, IsAdvanced = miracle.isAdvanced
            }).ToArray();
        if (additions.Length == 0)
            return;

        var candidate = new MiracleListDraft
        {
            Name = scriptures ? "Scriptures of Faith" : "Base List",
            IsScriptures = scriptures,
            NeutralAlignmentChoice = current?.NeutralAlignmentChoice,
            Entries = [.. entries, .. additions]
        };
        var validator = new MiracleListVm(candidate, _reviewMiracles, _powerListRules, () => {},
            () => _draft.Alignment, () => _draft.Points, null, () => _draft.Path);
        if (!scriptures && validator.ShowNeutralAlignmentChoice && string.IsNullOrWhiteSpace(candidate.NeutralAlignmentChoice))
        {
            candidate.NeutralAlignmentChoice = validator.GoodPoints > 0 ? "Good" : "Evil";
            validator = new MiracleListVm(candidate, _reviewMiracles, _powerListRules, () => {},
                () => _draft.Alignment, () => _draft.Points, null, () => _draft.Path);
        }
        if (!validator.IsAlignmentCompatible(_draft.Alignment))
        {
            await DisplayAlert("Cannot add miracles",
                validator.HasValidationError ? validator.ValidationMessage : "These miracles are incompatible with the character's alignment.", "OK");
            return;
        }

        _draft.MiracleLists ??= [];
        if (current != null)
            _draft.MiracleLists.Remove(current);
        _draft.MiracleLists.Add(candidate);
        await SavePowerListsAsync();
    }

    private async Task EditReviewEvocationsAsync(bool learned)
    {
        if (!learned && _hasGuildEvocationList)
            return;
        if (learned && _selectedSpend == null)
            await InitializeSpendEditorAsync(CancellationToken.None);

        var spend = _selectedSpend;
        var known = (_draft.EvocationLists ?? []).SelectMany(list => list.Entries ?? [])
            .Concat(_guildEvocations).Concat(_draft.GetLearnedEvocations())
            .Select(entry => entry.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var allowed = _reviewEvocations.Where(item => !known.Contains(item.name))
            .Select(item => item.name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var picked = await PickPowerListEntriesAsync(GlobalSearchKind.Evocation,
            learned ? "Learn evocations" : "Add base evocations", allowed);
        var additions = picked.Select(result => result.Evocation ?? _reviewEvocations.FirstOrDefault(item =>
                string.Equals(item.name, result.Name, StringComparison.OrdinalIgnoreCase))).OfType<DruidEvocationService.EvocRaw>()
            .Where(item => allowed.Contains(item.name)).DistinctBy(item => item.name, StringComparer.OrdinalIgnoreCase)
            .Select(ToEvocationEntry).ToArray();
        if (additions.Length == 0 || learned && !ReferenceEquals(spend, _selectedSpend))
            return;

        if (learned)
        {
            var cost = additions.Sum(entry => checked(5 * entry.Power + 10));
            if (!await DisplayAlert("Learn evocations", $"Add {additions.Length} evocation(s) to {spend?.Name} for {cost} points?", "Learn", "Cancel"))
                return;

            LabyrintheSession.Shared.RequireVersion(_accountVersion);
            if (!ReferenceEquals(spend, _selectedSpend))
                return;
            foreach (var entry in additions)
                _spendService.TryLearnEvocation(_draft, entry);
            RefreshSpendRows();
        }
        else
        {
            var current = FindBaseEvocationDraft();
            var candidate = new EvocationListDraft
            {
                Name = "Base List",
                Entries = [.. current?.Entries ?? [], .. additions]
            };
            var validator = new EvocationListVm(candidate, _reviewEvocations, _powerListRules);
            if (validator.HasValidationError)
            {
                await DisplayAlert("Cannot add evocations", validator.ValidationMessage, "OK");
                return;
            }

            _draft.EvocationLists ??= [];
            if (current != null)
                _draft.EvocationLists.Remove(current);
            _draft.EvocationLists.Add(candidate);
        }

        await SavePowerListsAsync();
    }

    private async Task<IReadOnlyList<GlobalSearchResultVm>> PickPowerListEntriesAsync(
        GlobalSearchKind kind, string title, IReadOnlySet<string> allowed)
    {
        if (allowed.Count == 0)
        {
            await DisplayAlert(title, "No eligible entries are available.", "OK");
            return [];
        }

        var page = new GlobalSearchPage(new GlobalSearchPickerOptions
        {
            Kind = kind,
            Title = title,
            AllowedNames = allowed,
            SelectionOptions = new SelectionOptions { SelectionType = SelectionType.Multiple }
        });
        var picked = await page.PickAsync(Navigation);
        LabyrintheSession.Shared.RequireVersion(_accountVersion);
        return picked;
    }

    private async Task SavePowerListsAsync()
    {
        LabyrintheSession.Shared.RequireVersion(_accountVersion);
        LiteDbService.UpsertDraft(_draft);
        await RefreshReviewSafelyAsync();
    }

    private static EvocationListEntryDraft ToEvocationEntry(DruidEvocationService.EvocRaw evocation)
        => new() { Name = evocation.name, Power = evocation.power, IsAdvanced = evocation.isAdvanced };

    private IEnumerable<string> NeuronicOwnershipNames()
        => (_draft.Abilities ?? []).Select(ability => ability.Name)
            .Concat(_draft.AdvancementAbilities ?? [])
            .Concat((_draft.Spends?.GetValueOrDefault(_draft.SelectedSpendName ?? string.Empty)?.Entries ?? [])
                .Where(entry => entry.Type == CharacterSpendEntryType.Ability)
                .Select(entry => entry.Name));

    private async Task LoadNeuronicReviewAsync(CancellationToken token)
    {
        var catalogue = await NeuronicService.GetAllAsync();
        token.ThrowIfCancellationRequested();
        LabyrintheSession.Shared.RequireVersion(_accountVersion);
        var owned = NeuronicOwnershipNames().Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(NormalizeNeuronicName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        NeuronicReviewGroups.Clear();
        var trees = new[] { ("Passive", NeuroOptionType.Passive), ("Active", NeuroOptionType.Active) };
        foreach (var (tree, type) in trees)
        {
            var ownsTree = owned.Contains($"{tree} Neuronic Tree") || owned.Contains($"{tree} Tree");
            var entries = catalogue.Where(item => item.Type == type
                    && owned.Contains(NormalizeNeuronicName(item.name)))
                .OrderBy(item => item.power).ThenBy(item => item.name, StringComparer.OrdinalIgnoreCase)
                .Select(item => new ReviewEntryVm(ReviewEntryKind.Neuronic, item.name, $"P{item.power}", item.name))
                .ToList();
            if (ownsTree || entries.Count > 0)
                NeuronicReviewGroups.Add(new ReviewGroupVm($"{tree} Neuronics",
                    ownsTree ? $"{tree} tree acquired" : string.Empty, entries));
        }

        var other = catalogue.Where(item => item.Type is not (NeuroOptionType.Active or NeuroOptionType.Passive)
                && owned.Contains(NormalizeNeuronicName(item.name)))
            .OrderBy(item => item.power).ThenBy(item => item.name, StringComparer.OrdinalIgnoreCase)
            .Select(item => new ReviewEntryVm(ReviewEntryKind.Neuronic, item.name, $"P{item.power}", item.name)).ToList();
        if (other.Count > 0)
            NeuronicReviewGroups.Add(new ReviewGroupVm("Other Neuronics", string.Empty, other));
        OnPropertyChanged(nameof(HasNeuronicReviewGroups));
    }

    private static string NormalizeNeuronicName(string name)
        => name.Trim().StartsWith("learn:", StringComparison.OrdinalIgnoreCase) ? name.Trim()[6..].Trim() : name.Trim();
}
