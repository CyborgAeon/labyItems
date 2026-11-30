using System.Collections.ObjectModel;
using System.Windows.Input;
using labyItems.Infrastructure;
using labyItems.Models.Search;
using labyItems.Pages.Search;

namespace labyItems.Pages.Settings;

/// <summary>Edits the saved default filters for one menu search.</summary>
public sealed class SearchFilterSettingsVm : ObservableObject
{
    private bool _isExpanded;

    public SearchFilterSettingsVm(string title, GlobalSearchKind kind, bool allowAllKinds)
    {
        Title = title;
        Editor = new GlobalSearchVm(new GlobalSearchPickerOptions
        {
            Title = title,
            Kind = kind,
            SelectionOptions = new SelectionOptions { SelectionType = SelectionType.None },
            AllowAllKinds = allowAllKinds
        });
        Editor.BeginDefaultsEdit();
        ToggleExpandedCommand = new Command(async () =>
        {
            IsExpanded = !IsExpanded;
            if (IsExpanded)
                await Editor.EnsureFacetOptionsAsync();
        });
        ToggleChipCommand = new Command<GlobalSearchFilterChipVm>(Editor.ToggleDefaultFilter);
        ResetCommand = new Command(Editor.ResetDefaultFilters);
    }

    public string Title { get; }
    public GlobalSearchVm Editor { get; }
    public ObservableCollection<GlobalSearchFilterSectionVm> FilterSections => Editor.FilterSections;
    public ICommand ToggleExpandedCommand { get; }
    public ICommand ToggleChipCommand { get; }
    public ICommand ResetCommand { get; }

    public bool IsExpanded
    {
        get => _isExpanded;
        private set => SetProperty(ref _isExpanded, value);
    }
}
