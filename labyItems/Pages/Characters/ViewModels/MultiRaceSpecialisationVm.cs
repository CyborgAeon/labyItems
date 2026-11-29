using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using labyItems.Models.Characters;
using labyItems.Models.Rules;
using labyItems.Helpers;
using labyItems.Services;
using labyItems.Services.Specialisations;
using Microsoft.Maui.ApplicationModel;

namespace labyItems.Pages.Characters.ViewModels;

public sealed class MultiRaceSpecialisationVm : INotifyPropertyChanged
{
    private readonly CharacterDraft _draft;
    private readonly Func<string, IReadOnlyList<DynamicPowerOption>, Task<DynamicPowerOption?>>? _choosePower;
    private readonly Func<string, Task>? _showMessage;
    private IReadOnlyDictionary<string, SpecialisationChoiceSet> _choiceSetsByRef = new Dictionary<string, SpecialisationChoiceSet>();
    private IReadOnlyDictionary<string, AbilityDefinition> _abilityRefs = new Dictionary<string, AbilityDefinition>();
    private IReadOnlyDictionary<string, MultiRaceDefinition> _multiRaceDefinitions = new Dictionary<string, MultiRaceDefinition>();
    private ElderFeyTalentEligibility? _talentEligibility;
    private bool _isRebuilding;
    private bool _choosingPower;

    private string _selectedRaceName = string.Empty;
    private string _selectedLevelsText = string.Empty;

    public event PropertyChangedEventHandler? PropertyChanged;
    public event Func<Task>? CloseRequested;

    public ObservableCollection<ChoiceSetGroupVm> Groups { get; } = new();

    public ICommand BackCommand { get; }
    public ICommand SaveCommand { get; }

    public string SelectedRaceName
    {
        get => _selectedRaceName;
        private set => Set(ref _selectedRaceName, value);
    }

    public string SelectedLevelsText
    {
        get => _selectedLevelsText;
        private set => Set(ref _selectedLevelsText, value);
    }

    public bool HasGroups => Groups.Count > 0;
    public bool HasNoGroups => !HasGroups;

    public MultiRaceSpecialisationVm(
        CharacterDraft draft,
        Func<string, IReadOnlyList<DynamicPowerOption>, Task<DynamicPowerOption?>>? choosePower = null,
        Func<string, Task>? showMessage = null)
    {
        _draft = draft ?? throw new ArgumentNullException(nameof(draft));
        _draft.MultiRaceChoiceSelections ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        _draft.MultiRaceSelectedPowers ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        _choosePower = choosePower;
        _showMessage = showMessage;
        BackCommand = new Command(() => _ = OnBackAsync());
        SaveCommand = new Command(() => _ = OnSaveAsync());
    }

    public async Task LoadAsync()
    {
        var session = LabyrintheSession.Shared;
        var version = session.Version;
        var index = await SpecialisationDefinitionRepository.GetIndexAsync();
        var catalog = await MultiRaceService.GetCatalogAsync();
        session.RequireVersion(version);
        _choiceSetsByRef = index.ChoiceSetTemplates;
        _abilityRefs = index.AbilityReferences;
        _multiRaceDefinitions = catalog.MultiRaces;

        if (TryResolveMultiRaceDefinition(_draft.MultiRaceKey, out _, out var definition)
            && MultiRaceChoiceProgression.Resolve(definition, _draft.MultiRaceLevel,
                    _draft.MultiRaceChoiceSelections, _choiceSetsByRef)
                .Any(item => _choiceSetsByRef.TryGetValue(item.ChoiceSetRef, out var set) && ElderFeyTalentEligibility.AppliesTo(set)))
        {
            _talentEligibility = await ElderFeyTalentEligibility.ResolveAsync(_draft);
            session.RequireVersion(version);
        }

        RebuildGroups();
        foreach (var power in Groups.SelectMany(group => group.PowerChoices))
        {
            if (power.SavedPowerId is not { } saved)
                continue;
            var selected = await DynamicPowerChoiceResolver.ResolveSelectedAsync(power.Selection, saved, _draft);
            session.RequireVersion(version);
            if (selected != null)
                power.SetSelectedPower(selected);
            else
                power.MarkUnavailable();
        }
    }

    private void RebuildGroups()
    {
        _isRebuilding = true;
        try
        {
            Groups.Clear();
            SelectedRaceName = string.Empty;
            SelectedLevelsText = string.Empty;

            var raceKey = (_draft.MultiRaceKey ?? string.Empty).Trim();
            if (raceKey.Length == 0 || _draft.MultiRaceLevel <= 0)
            {
                Raise(nameof(HasGroups));
                Raise(nameof(HasNoGroups));
                return;
            }

            if (!TryResolveMultiRaceDefinition(raceKey, out var resolvedKey, out var definition))
            {
                Raise(nameof(HasGroups));
                Raise(nameof(HasNoGroups));
                return;
            }

            var maxLevel = ResolveMaxLevel(definition);
            var selectedLevel = Math.Clamp(_draft.MultiRaceLevel, 0, maxLevel);
            if (selectedLevel <= 0)
            {
                Raise(nameof(HasGroups));
                Raise(nameof(HasNoGroups));
                return;
            }

            SelectedRaceName = !string.IsNullOrWhiteSpace(definition.DisplayName)
                ? definition.DisplayName.Trim()
                : resolvedKey;
            SelectedLevelsText = $"{selectedLevel}/{maxLevel}";

            _draft.MultiRaceChoiceSelections ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var unlocked = MultiRaceChoiceProgression.Resolve(definition, selectedLevel,
                _draft.MultiRaceChoiceSelections, _choiceSetsByRef);

            var originalMinorCategory = unlocked
                .Select(item => _choiceSetsByRef.GetValueOrDefault(item.ChoiceSetRef))
                .FirstOrDefault(set => set?.Metadata.GetValueOrDefault("TalentSlot") == "minor") is { } minor
                && _draft.MultiRaceChoiceSelections.TryGetValue(minor.Id, out var minorKey)
                ? minor.Options.FirstOrDefault(option => string.Equals(option.Key, minorKey, StringComparison.OrdinalIgnoreCase))
                    ?.Metadata.GetValueOrDefault("Category")
                : null;

            foreach (var item in unlocked)
            {
                if (!_choiceSetsByRef.TryGetValue(item.ChoiceSetRef, out var choiceSet))
                    continue;

                _draft.MultiRaceChoiceSelections.TryGetValue(item.ChoiceSetRef, out var saved);
                var setTitle = (choiceSet.Title ?? string.Empty).Trim();
                if (setTitle.Length == 0)
                    setTitle = item.ChoiceSetRef;
                var group = new ChoiceSetGroupVm(
                    storageKey: item.ChoiceSetRef,
                    choiceSetRef: item.ChoiceSetRef,
                    unlockLevel: item.Level,
                    title: setTitle,
                    choiceSet: choiceSet,
                    abilityRefs: _abilityRefs,
                    savedSelection: saved,
                    onSelectionChanged: OnGroupSelectionChanged,
                    createPowerChoice: (option, grant) =>
                        CreatePowerChoice(resolvedKey, item.ChoiceSetRef, option, grant, item.Level, selectedLevel),
                    isAvailable: ElderFeyTalentEligibility.AppliesTo(choiceSet) && _talentEligibility is { } eligibility
                        ? option => eligibility.Allows(option)
                            && (choiceSet.Metadata.GetValueOrDefault("TalentSlot") != "major"
                                || !string.Equals(option.Metadata.GetValueOrDefault("Category"), originalMinorCategory,
                                    StringComparison.OrdinalIgnoreCase))
                        : item.ChoiceSetRef == GolemConstructEligibility.ChoiceSet
                            ? option => GolemConstructEligibility.AllowsChoice(_draft, option.Key)
                            : null,
                    getGrantId: (option, grant) =>
                        MultiRaceAcquisitionKey.ForGrant(resolvedKey, item.ChoiceSetRef, option.Key, grant),
                    achievedLevel: selectedLevel);

                Groups.Add(group);
            }

            Raise(nameof(HasGroups));
            Raise(nameof(HasNoGroups));
        }
        finally
        {
            _isRebuilding = false;
        }
    }

    private void OnGroupSelectionChanged(ChoiceSetGroupVm group)
    {
        if (_isRebuilding)
            return;

        _draft.MultiRaceChoiceSelections ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(group.SelectedOptionKey))
            _draft.MultiRaceChoiceSelections.Remove(group.ChoiceSetRef);
        else
            _draft.MultiRaceChoiceSelections[group.ChoiceSetRef] = group.SelectedOptionKey;

        if (TryResolveMultiRaceDefinition(_draft.MultiRaceKey, out _, out var definition))
        {
            foreach (var entry in definition.Levels.Values.SelectMany(entries => entries))
            {
                if (!string.Equals(entry.RequiredChoiceSetRef, group.ChoiceSetRef, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(entry.RequiredOptionKey, group.SelectedOptionKey, StringComparison.OrdinalIgnoreCase))
                    continue;
                foreach (var dependent in entry.ChoiceSetRefs ?? [])
                    _draft.MultiRaceChoiceSelections.Remove(dependent);
            }
        }

        if (RequiresGroupRebuild()
            || _choiceSetsByRef.GetValueOrDefault(group.ChoiceSetRef)?.Metadata.GetValueOrDefault("TalentSlot") == "minor"
                && Groups.Any(item => _choiceSetsByRef.GetValueOrDefault(item.ChoiceSetRef)?
                    .Metadata.GetValueOrDefault("TalentSlot") == "major"))
            _ = MainThread.InvokeOnMainThreadAsync(RebuildGroups);
    }

    private bool RequiresGroupRebuild()
    {
        var raceKey = (_draft.MultiRaceKey ?? string.Empty).Trim();
        if (raceKey.Length == 0 || _draft.MultiRaceLevel <= 0)
            return false;

        if (!TryResolveMultiRaceDefinition(raceKey, out _, out var definition))
            return false;

        var maxLevel = ResolveMaxLevel(definition);
        var selectedLevel = Math.Clamp(_draft.MultiRaceLevel, 0, maxLevel);
        if (selectedLevel <= 0)
            return false;

        var selections = _draft.MultiRaceChoiceSelections ?? EmptySelections;
        var unlockedKeys = MultiRaceChoiceProgression.Resolve(definition, selectedLevel, selections, _choiceSetsByRef)
            .Select(item => item.ChoiceSetRef)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var currentKeys = Groups
            .Select(item => item.ChoiceSetRef)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return !unlockedKeys.SetEquals(currentKeys);
    }

    private ChoiceSetPowerChoiceVm? CreatePowerChoice(
        string source, string choiceSetRef, ChoiceOption option, AbilityGrant grant, int unlockLevel, int selectedLevel)
    {
        if (grant.DynamicSelection is not { } selection)
            return null;

        var key = MultiRaceAcquisitionKey.ForGrant(source, choiceSetRef, option.Key, grant);
        return new ChoiceSetPowerChoiceVm(key, option.Label, selection,
            _draft.MultiRaceSelectedPowers.GetValueOrDefault(key), grant,
            grant.Level ?? unlockLevel, selectedLevel, ChoosePowerAsync);
    }

    private async Task ChoosePowerAsync(ChoiceSetPowerChoiceVm row)
    {
        if (_choosePower == null || _choosingPower)
            return;

        var session = LabyrintheSession.Shared;
        var version = session.Version;
        _choosingPower = true;
        try
        {
            var options = await DynamicPowerChoiceResolver.GetOptionsAsync(row.Selection, _draft);
            session.RequireVersion(version);
            if (options.Count == 0)
            {
                if (_showMessage != null)
                    await _showMessage("There are no available powers for this talent.");
                return;
            }
            var selected = await _choosePower(row.Label, options);
            session.RequireVersion(version);
            if (selected == null || !Groups.Any(group => group.PowerChoices.Contains(row))
                || !options.Any(option => string.Equals(option.Id, selected.Id, StringComparison.OrdinalIgnoreCase)))
                return;
            _draft.MultiRaceSelectedPowers[row.SelectionKey] = selected.Id;
            row.SetSelectedPower(selected);
        }
        catch (InvalidOperationException) when (session.Version != version)
        {
        }
        catch (Exception exception)
        {
            RuntimeLog.Write("MULTI_RACE_POWER_CHOICE", "Could not load powers for the selected talent.", exception);
            if (_showMessage != null && session.Version == version)
                await _showMessage("The available powers could not be loaded.");
        }
        finally
        {
            _choosingPower = false;
        }
    }

    private bool TryResolveMultiRaceDefinition(string key, out string resolvedKey, out MultiRaceDefinition definition)
    {
        resolvedKey = string.Empty;
        definition = null!;

        var trimmed = (key ?? string.Empty).Trim();
        if (trimmed.Length == 0)
            return false;

        if (_multiRaceDefinitions.TryGetValue(trimmed, out var direct))
        {
            resolvedKey = trimmed;
            definition = direct;
            return true;
        }

        var normalized = NormalizeToken(trimmed);
        foreach (var pair in _multiRaceDefinitions)
        {
            if (NormalizeToken(pair.Key).Equals(normalized, StringComparison.OrdinalIgnoreCase))
            {
                resolvedKey = pair.Key;
                definition = pair.Value;
                return true;
            }

            var display = (pair.Value.DisplayName ?? string.Empty).Trim();
            if (display.Length > 0
                && NormalizeToken(display).Equals(normalized, StringComparison.OrdinalIgnoreCase))
            {
                resolvedKey = pair.Key;
                definition = pair.Value;
                return true;
            }
        }

        return false;
    }

    private static int ResolveMaxLevel(MultiRaceDefinition definition)
    {
        if (definition.MaxLevel > 0)
            return definition.MaxLevel;

        var parsed = definition.Levels.Keys
            .Select(level => int.TryParse(level, out var parsedLevel) ? parsedLevel : 0)
            .DefaultIfEmpty(0)
            .Max();
        return Math.Max(1, parsed);
    }

    private static string NormalizeToken(string? raw)
        => new string((raw ?? string.Empty)
            .Where(char.IsLetterOrDigit)
            .Select(char.ToLowerInvariant)
            .ToArray());

    private async Task OnBackAsync()
    {
        if (CloseRequested != null)
            await CloseRequested.Invoke();
    }

    private async Task OnSaveAsync()
    {
        if (Groups.SelectMany(group => group.PowerChoices).Any(row => row.SavedPowerId == null))
        {
            if (_showMessage != null)
                await _showMessage("Choose a power for each selected talent before saving.");
            return;
        }
        if (CloseRequested != null)
            await CloseRequested.Invoke();
    }

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;

        field = value;
        Raise(propertyName);
        return true;
    }

    private void Raise([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    private static readonly IReadOnlyDictionary<string, string> EmptySelections =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

}
