using labyItems.Helpers;
using labyItems.Models.Items;
using labyItems.Models.Search;
using labyItems.Services;
using labyItems.Pages.Calendar;
using labyItems.Pages.Calculator;
using labyItems.Pages.Characters;
using labyItems.Pages.NonStandard;
using labyItems.Pages.Trade;

namespace labyItems.Pages;

public partial class ItemRoutePage : ContentPage
{
    private bool _isBusy;

    public ItemRoutePage()
    {
        InitializeComponent();
        BindableLayout.SetItemsSource(SearchSectionCards, SearchSections.Create());
        BindableLayout.SetItemsSource(ItemSectionCards, new ItemSection[]
        {
            new("Scroll Builder", "Create spell scrolls", IconAssets.ScrollBuilderBanner, () => new ScrollBuilderPage()),
            new("ISP Calculator", "Calculate item ISP costs", IconAssets.IspCalculatorBanner, () => new IspCalculator(0)),
            new("MP Item Builder", "Build monster point items", IconAssets.MpCalculatorBanner, () => new MpCalculator()),
            new("Item Crafting", "Create crafting sheets", IconAssets.CraftingBanner, () => new MakeSheetPage()),
            new("Item Wallet", "View your saved items", IconAssets.ItemWalletBanner, () => new ItemWalletPage()),
            new("Trade Items", "Trade items with other players", IconAssets.TradeBanner, () => new TradePage()),
        });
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

    private async void OnItemSectionTapped(object sender, TappedEventArgs e)
    {
        if (e.Parameter is ItemSection section)
            await ExecuteNavigationAsync(() => Navigation.PushAsync(section.CreatePage()));
    }

    private async void OnCharacterWalletTapped(object sender, TappedEventArgs e)
        => await ExecuteNavigationAsync(() => Navigation.PushAsync(new CharacterWalletPage()));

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
