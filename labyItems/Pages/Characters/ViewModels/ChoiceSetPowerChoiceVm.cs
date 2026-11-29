using System.ComponentModel;
using System.Windows.Input;
using labyItems.Models.Rules;
using labyItems.Services;
using labyItems.Services.Specialisations;

namespace labyItems.Pages.Characters.ViewModels;

public sealed class ChoiceSetPowerChoiceVm : INotifyPropertyChanged
{
    private string _selectedName;
    private readonly AbilityGrant _grant;
    private readonly int _acquiredLevel;
    private readonly int _achievedLevel;

    public ChoiceSetPowerChoiceVm(
        string selectionKey,
        string label,
        DynamicPowerSelection selection,
        string? savedPowerId,
        AbilityGrant grant,
        int acquiredLevel,
        int achievedLevel,
        Func<ChoiceSetPowerChoiceVm, Task> onSelect)
    {
        SelectionKey = selectionKey;
        Label = label;
        Selection = selection;
        SavedPowerId = savedPowerId;
        _grant = grant;
        _acquiredLevel = acquiredLevel;
        _achievedLevel = achievedLevel;
        _selectedName = string.IsNullOrWhiteSpace(savedPowerId) ? "" : "Power selected";
        SelectCommand = new Command(async () => await onSelect(this));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string SelectionKey { get; }
    public string Label { get; }
    public DynamicPowerSelection Selection { get; }
    public string? SavedPowerId { get; private set; }
    public ICommand SelectCommand { get; }
    public ChoiceSetAbilityRowVm? InfoRow { get; private set; }
    public bool HasInfo => InfoRow != null;
    public string ButtonText => string.IsNullOrWhiteSpace(_selectedName)
        ? Selection.StrategyId switch
        {
            "UndeadDiscern:0" => "Choose undead type",
            "OpposingFear:0" => "Choose target alignment",
            _ => "Choose power"
        }
        : _selectedName;

    public void SetSelectedPower(DynamicPowerOption option)
    {
        SavedPowerId = option.Id;
        _selectedName = option.DisplayName;
        var ability = DynamicPowerChoiceResolver.Materialize(_grant, option);
        InfoRow = new ChoiceSetAbilityRowVm(ability.Name, ability.Key ?? option.Id,
            ability, SelectionKey, _acquiredLevel, _achievedLevel);
        RaiseSelectionChanged();
    }

    public void MarkUnavailable()
    {
        SavedPowerId = null;
        _selectedName = "Replace unavailable power";
        InfoRow = null;
        RaiseSelectionChanged();
    }

    private void RaiseSelectionChanged()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ButtonText)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(InfoRow)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasInfo)));
    }
}
