using System.Linq;
using labyItems.Helpers;
using labyItems.Models.Search;
using labyItems.Services;
using labyItems.Pages.Calendar;
using labyItems.Pages.Calculator;
using labyItems.Pages.NonStandard;

namespace labyItems.Pages;

public partial class ItemRoutePage : ContentPage
{
    private bool _isBusy;

    public ItemRoutePage()
    {
        InitializeComponent();
        BindableLayout.SetItemsSource(SearchSectionCards, SearchSections.Create());
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (_isBusy == value)
                return;

            _isBusy = value;
            OnPropertyChanged(nameof(IsBusy));
        }
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        var session = LabyrintheSession.Shared;
        var firstName = session.IsFallback ? session.DisplayName : session.Account?.FirstName?.Trim();
        WelcomeLabel.Text = string.IsNullOrWhiteSpace(firstName) ? "Welcome back." : $"Welcome back, {firstName}.";
        SessionNameSpan.Text = string.IsNullOrWhiteSpace(firstName) ? session.DisplayName : firstName;
        var allowed = LabyrintheSession.Shared.CanViewCalendar;
        CalendarCard.IsEnabled = allowed;
        CalendarCard.Opacity = allowed ? 1 : 0.55;
        SemanticProperties.SetDescription(CalendarCard, allowed ? "Calendar" : "Calendar locked. Sign in with a member account.");
    }

    private async void OnSwitchAccountClicked(object sender, EventArgs e)
    {
        if (Window == null) return;
        try { await AccountNavigation.SwitchAsync(Window); }
        catch (Exception) { /* The coordinator leaves a locked screen on failure. */ }
    }

    private async void OnOpenCalendarTapped(object sender, TappedEventArgs e)
    {
        if (!LabyrintheSession.Shared.CanViewCalendar) return;
        await ExecuteNavigationAsync(() => Navigation.PushAsync(new UnifiedCalendarPage()));
    }

    private async void OnSearchSectionTapped(object sender, TappedEventArgs e)
    {
        if (e.Parameter is SearchSection section)
            await ExecuteNavigationAsync(() => Navigation.PushAsync(section.CreatePage()));
    }

    private async void OnOpenNonStandardDashboardTapped(object sender, TappedEventArgs e)
    {
        await ExecuteNavigationAsync(() => Navigation.PushAsync(new NonStandardWalletPage()));
    }

    private async Task ExecuteNavigationAsync(Func<Task> navigationAction, string errorTitle = "Navigation failed")
    {
        if (IsBusy)
            return;

        try
        {
            IsBusy = true;
            await navigationAction();
        }
        catch (Exception ex)
        {
            await DisplayAlert(errorTitle, ex.Message, "OK");
        }
        finally
        {
            IsBusy = false;
        }
    }
}
