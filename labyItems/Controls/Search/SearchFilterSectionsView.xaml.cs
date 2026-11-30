using System.Collections;
using System.Windows.Input;

namespace labyItems.Controls;

public partial class SearchFilterSectionsView : ContentView
{
    public static readonly BindableProperty SectionsProperty =
        BindableProperty.Create(nameof(Sections), typeof(IEnumerable), typeof(SearchFilterSectionsView));

    public static readonly BindableProperty ToggleChipCommandProperty =
        BindableProperty.Create(nameof(ToggleChipCommand), typeof(ICommand), typeof(SearchFilterSectionsView));

    public SearchFilterSectionsView() => InitializeComponent();

    public IEnumerable? Sections
    {
        get => (IEnumerable?)GetValue(SectionsProperty);
        set => SetValue(SectionsProperty, value);
    }

    public ICommand? ToggleChipCommand
    {
        get => (ICommand?)GetValue(ToggleChipCommandProperty);
        set => SetValue(ToggleChipCommandProperty, value);
    }
}
