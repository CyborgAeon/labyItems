using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Input;

namespace labyItems.Models.Search;

public sealed class GlobalSearchFilterSectionVm : INotifyPropertyChanged
{
    private bool _isExpanded;

    public GlobalSearchFilterSectionVm(GlobalSearchKind kind, string title, bool expanded = false)
    {
        Kind = kind;
        _isExpanded = expanded;
        Title = title;
        ToggleExpandedCommand = new Command(() => IsExpanded = !IsExpanded);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public GlobalSearchKind Kind { get; }
    public string Title { get; }
    public ObservableCollection<GlobalSearchFilterChipVm> Chips { get; } = new();
    public ObservableCollection<GlobalSearchFilterSectionVm> Subsections { get; } = new();
    public SearchRangeFilterVm? Range { get; init; }
    public bool HasRange => Range != null;
    public ICommand ToggleExpandedCommand { get; }

    public bool IsExpanded
    {
        get => _isExpanded;
        private set
        {
            if (_isExpanded == value)
                return;

            _isExpanded = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsExpanded)));
        }
    }
}
