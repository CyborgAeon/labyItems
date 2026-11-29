using System.Collections.ObjectModel;
using System.ComponentModel;
using labyItems.Models.Characters;
using labyItems.Services.Specialisations;

namespace labyItems.Pages.Characters.ViewModels;

public sealed class ChoiceSetGroupVm : INotifyPropertyChanged
{
    private readonly Dictionary<string, ChoiceOption> _optionsByKey = new(StringComparer.OrdinalIgnoreCase);
    private readonly Action<ChoiceSetGroupVm> _onSelectionChanged;
    private readonly IReadOnlyDictionary<string, AbilityDefinition> _abilityRefs;
    private readonly Func<ChoiceOption, AbilityGrant, ChoiceSetPowerChoiceVm?>? _createPowerChoice;
    private readonly Func<ChoiceOption, AbilityGrant, string>? _getGrantId;
    private readonly int? _achievedLevel;
    private string _selectedOptionKey = string.Empty;

    public event PropertyChangedEventHandler? PropertyChanged;

    public ChoiceSetGroupVm(
        string storageKey,
        string choiceSetRef,
        int unlockLevel,
        string title,
        SpecialisationChoiceSet choiceSet,
        IReadOnlyDictionary<string, AbilityDefinition> abilityRefs,
        string? savedSelection,
        Action<ChoiceSetGroupVm> onSelectionChanged,
        Func<ChoiceOption, AbilityGrant, ChoiceSetPowerChoiceVm?>? createPowerChoice = null,
        Func<ChoiceOption, bool>? isAvailable = null,
        Func<ChoiceOption, AbilityGrant, string>? getGrantId = null,
        int? achievedLevel = null)
    {
        StorageKey = storageKey;
        ChoiceSetRef = choiceSetRef;
        UnlockLevel = unlockLevel;
        Title = title;
        _onSelectionChanged = onSelectionChanged;
        _abilityRefs = abilityRefs;
        _createPowerChoice = createPowerChoice;
        _getGrantId = getGrantId;
        _achievedLevel = achievedLevel;
        foreach (var option in choiceSet.Options ?? Array.Empty<ChoiceOption>())
        {
            if (isAvailable?.Invoke(option) == false)
                continue;

            var key = (option.Key ?? string.Empty).Trim();
            if (key.Length > 0)
                _optionsByKey.TryAdd(key, option);
        }

        _selectedOptionKey = ResolveInitialSelectionKey(savedSelection);
        RebuildOptionCells();
        RefreshAbilityRows(abilityRefs);
    }

    public string StorageKey { get; }
    public string ChoiceSetRef { get; }
    public int UnlockLevel { get; }
    public string UnlockLevelText => $"Level {UnlockLevel}";
    public string Title { get; }
    public ObservableCollection<ChoiceSetOptionCellVm> OptionCells { get; } = new();
    public int OptionRowCount => (OptionCells.Count + 1) / 2;
    public ObservableCollection<ChoiceSetAbilityRowVm> AbilityRows { get; } = new();
    public ObservableCollection<ChoiceSetPowerChoiceVm> PowerChoices { get; } = new();
    public bool HasAbilityRows => AbilityRows.Count > 0;
    public string SelectedOptionDescription
        => _optionsByKey.TryGetValue(_selectedOptionKey, out var option) ? option.Description : "";
    public bool HasSelectedOptionDescription => !string.IsNullOrWhiteSpace(SelectedOptionDescription);

    private void ToggleOption(string key)
    {
        _selectedOptionKey = string.Equals(key, _selectedOptionKey, StringComparison.OrdinalIgnoreCase)
            ? string.Empty
            : key;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedOptionKey)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedOptionDescription)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasSelectedOptionDescription)));
        RefreshOptionSelection();
        RefreshAbilityRows(_abilityRefs);
        _onSelectionChanged(this);
    }

    public string SelectedOptionKey => _selectedOptionKey;

    public void RefreshAbilityRows(IReadOnlyDictionary<string, AbilityDefinition> abilityRefs)
    {
        AbilityRows.Clear();
        PowerChoices.Clear();

        if (!_optionsByKey.TryGetValue(_selectedOptionKey, out var option))
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasAbilityRows)));
            return;
        }

        foreach (var grant in option.Grants ?? Array.Empty<AbilityGrant>())
        {
            if (grant != null && _createPowerChoice?.Invoke(option, grant) is { } powerChoice)
            {
                PowerChoices.Add(powerChoice);
                continue;
            }

            var ability = grant?.Ability;
            var lookup = (ability?.AbilityRef ?? ability?.Key ?? string.Empty).Trim();
            if (lookup.Length == 0)
                continue;

            var displayName = (ability?.Name ?? string.Empty).Trim();
            if (displayName.Length == 0
                && abilityRefs.TryGetValue(lookup, out var definition)
                && !string.IsNullOrWhiteSpace(definition.Name))
            {
                displayName = definition.Name.Trim();
            }

            if (displayName.Length == 0)
                displayName = lookup;

            AbilityRows.Add(new ChoiceSetAbilityRowVm(displayName, lookup, ability,
                _getGrantId?.Invoke(option, grant!), grant?.Level ?? UnlockLevel, _achievedLevel));
        }

        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasAbilityRows)));
    }

    private string ResolveInitialSelectionKey(string? savedSelection)
    {
        var saved = (savedSelection ?? string.Empty).Trim();
        if (saved.Length == 0)
            return string.Empty;

        if (_optionsByKey.TryGetValue(saved, out var direct))
            return direct.Key.Trim();

        var matches = _optionsByKey.Where(pair => string.Equals(pair.Value.Label, saved, StringComparison.OrdinalIgnoreCase))
            .Take(2).ToArray();
        return matches.Length == 1 ? matches[0].Key : string.Empty;
    }

    private void RebuildOptionCells()
    {
        OptionCells.Clear();
        var index = 0;
        foreach (var (key, option) in _optionsByKey)
        {
            var label = string.IsNullOrWhiteSpace(option.Label) ? key : option.Label.Trim();
            var isLastOddCell = _optionsByKey.Count % 2 == 1 && index == _optionsByKey.Count - 1;
            OptionCells.Add(new ChoiceSetOptionCellVm(
                key,
                label,
                row: index / 2,
                column: isLastOddCell ? 0 : index % 2,
                columnSpan: isLastOddCell ? 2 : 1,
                select: () => ToggleOption(key)));
            index++;
        }

        RefreshOptionSelection();
    }

    private void RefreshOptionSelection()
    {
        foreach (var option in OptionCells)
            option.IsSelected = option.Key.Equals(_selectedOptionKey, StringComparison.OrdinalIgnoreCase);
    }
}
