using labyItems.Models.Characters;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.Maui.Graphics;

namespace labyItems.Models.ViewModels;

public sealed class CharacterSpendRowVm : INotifyPropertyChanged
{
    private bool _isSelected;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Id { get; init; } = string.Empty;
    public int Position { get; init; }
    public string PositionText => Position.ToString();
    public CharacterSpendEntryType Type { get; init; }
    public string TypeText => Type switch
    {
        CharacterSpendEntryType.MultiClass => "Multi-class",
        CharacterSpendEntryType.MultiRace => "Multi-race",
        CharacterSpendEntryType.TalentEnhancement => "Talent",
        CharacterSpendEntryType.LearnedEvocation => "Evocation",
        _ => "Ability"
    };
    public string Name { get; init; } = string.Empty;
    public int Cost { get; init; }
    public int RunningTotal { get; init; }
    public int? CharacterLevel { get; init; }
    public int? PurchaseLevel { get; init; }
    public string CostText => CharacterLevel is > 0 ? $"lvl {CharacterLevel}" : $"{Cost:n0}";
    public string TotalText => $"{RunningTotal:n0}";
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value)
                return;
            _isSelected = value;
            Raise();
            Raise(nameof(RowBackgroundColor));
            Raise(nameof(BorderColor));
        }
    }

    public Color RowBackgroundColor => IsSelected
        ? global::labyItems.Theming.ThemePalette.Hex("#F4E7C4")
        : Position % 2 == 0 ? global::labyItems.Theming.ThemePalette.Hex("#FAF8F3") : global::labyItems.Theming.ThemePalette.Hex("#FFFFFF");
    public Color BorderColor => IsSelected ? global::labyItems.Theming.ThemePalette.Hex("#530000") : global::labyItems.Theming.ThemePalette.Hex("#00000000");
    public Color TypeBackgroundColor => Type switch
    {
        CharacterSpendEntryType.MultiClass => global::labyItems.Theming.ThemePalette.Hex("#EEE9FA"),
        CharacterSpendEntryType.MultiRace => global::labyItems.Theming.ThemePalette.Hex("#DDF4EA"),
        _ => global::labyItems.Theming.ThemePalette.Hex("#E1EFFB")
    };

    private void Raise([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
