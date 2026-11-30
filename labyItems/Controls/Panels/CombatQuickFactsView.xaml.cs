using labyItems.Models.ViewModels;
namespace labyItems.Controls;

public partial class CombatQuickFactsView : ContentView
{
    public static readonly BindableProperty FactsProperty = BindableProperty.Create(
        nameof(Facts), typeof(CombatQuickFactsVm), typeof(CombatQuickFactsView), CombatQuickFactsVm.Empty);

    public CombatQuickFactsVm Facts
    {
        get => (CombatQuickFactsVm)GetValue(FactsProperty);
        set => SetValue(FactsProperty, value);
    }

    public CombatQuickFactsView() => InitializeComponent();
}

