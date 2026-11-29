using labyItems.Models.Characters;
using labyItems.Models.Rules;
using labyItems.Pages.Characters.ViewModels;

namespace labyItems.Pages.Characters;

public partial class MultiRaceSpecialisationPage : ContentPage
{
    private readonly MultiRaceSpecialisationVm _vm;
    private bool _initialized;

    public MultiRaceSpecialisationPage(CharacterDraft draft)
    {
        _vm = new MultiRaceSpecialisationVm(draft, ChoosePowerAsync,
            message => DisplayAlert("Multi-Race Specialisation", message, "OK"));
        InitializeComponent();
        _vm.CloseRequested += OnCloseRequestedAsync;
        BindingContext = _vm;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_initialized)
            return;

        _initialized = true;
        try
        {
            await _vm.LoadAsync();
        }
        catch (Exception ex)
        {
            await DisplayAlert("Multi-Race Specialisation", $"Failed to load multi-race choices: {ex.Message}", "OK");
            await OnCloseRequestedAsync();
        }
    }

    private async Task<DynamicPowerOption?> ChoosePowerAsync(
        string title, IReadOnlyList<DynamicPowerOption> options)
    {
        var byLabel = new Dictionary<string, DynamicPowerOption>(StringComparer.OrdinalIgnoreCase);
        foreach (var option in options)
        {
            var label = option.DisplayName;
            if (!byLabel.TryAdd(label, option))
                byLabel.TryAdd($"{label} ({option.Id})", option);
        }

        var selection = await DisplayActionSheet(title, "Cancel", null, byLabel.Keys.ToArray());
        return selection != null ? byLabel.GetValueOrDefault(selection) : null;
    }

    private async Task OnCloseRequestedAsync()
    {
        if (Navigation.NavigationStack.LastOrDefault() == this)
        {
            await Navigation.PopAsync();
            return;
        }

        if (Navigation.ModalStack.LastOrDefault() == this)
        {
            await Navigation.PopModalAsync();
            return;
        }

        if (Shell.Current != null)
            await Shell.Current.GoToAsync("..");
    }
}
