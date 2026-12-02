using System.Linq;
using labyItems.Services;
using System.Windows.Input;
using labyItems.Models.Search;
using labyItems.Pages;
using labyItems.Pages.Characters;
using labyItems.Pages.Calendar;
using labyItems.Pages.Calculator;
using labyItems.Pages.NonStandard;
using labyItems.Pages.Search;
using labyItems.Pages.Settings;
using labyItems.Pages.Trade;
using labyItems.Theming;

namespace labyItems.Controls;

public partial class ToolsetNavigationMenu : ContentView
{
    private bool _isMenuAnimating;
    private static Color MenuInk => global::labyItems.Theming.ThemePalette.Hex("#3B2A1E");
    private static Color BrassEdge => global::labyItems.Theming.ThemePalette.Resource("BrassEdgeColor", "#8A5E1C");
    private static Color PlaqueInk => global::labyItems.Theming.ThemePalette.Resource("BrassInkColor", "#3B2A1E");
    private static readonly Color SealInk = Color.FromArgb("#3B2A1E");
    private static Color BrassGold => global::labyItems.Theming.ThemePalette.Hex("#C9A24A");
    private static Color GoldText => global::labyItems.Theming.ThemePalette.Hex("#F3D98C");
    private static Color SubIcon => global::labyItems.Theming.ThemePalette.Hex("#A07A2C");
    private static Brush BrassBrush => global::labyItems.Theming.ThemePalette.ResourceBrush("BrassBrush", new LinearGradientBrush(
        [new GradientStop(Color.FromArgb("#F3D98C"), 0f), new GradientStop(Color.FromArgb("#C9A24A"), 0.55f), new GradientStop(Color.FromArgb("#A07A2C"), 1f)],
        new Point(0, 0), new Point(0, 1)));
    private static LinearGradientBrush ParchmentBrush => new(
        [new GradientStop(global::labyItems.Theming.ThemePalette.Hex("#FBF4E2"), 0f), new GradientStop(global::labyItems.Theming.ThemePalette.Hex("#EFE1C0"), 1f)],
        new Point(0, 0), new Point(0, 1));

    public ToolsetNavigationMenu()
    {
        OpenMenuCommand = new Command(async () => await SetMenuOpenAsync(true));
        InitializeComponent();
    }

    public ICommand OpenMenuCommand { get; }

    public static readonly BindableProperty SelectedRouteProperty = BindableProperty.Create(
        nameof(SelectedRoute),
        typeof(string),
        typeof(ToolsetNavigationMenu),
        string.Empty,
        propertyChanged: static (bindable, _, _) =>
        {
            if (bindable is ToolsetNavigationMenu menu)
                menu.ApplySelectionState();
        });

    public string SelectedRoute
    {
        get => (string)GetValue(SelectedRouteProperty);
        set => SetValue(SelectedRouteProperty, value);
    }

    public static readonly BindableProperty ItemsExpandedProperty = BindableProperty.Create(
        nameof(ItemsExpanded),
        typeof(bool),
        typeof(ToolsetNavigationMenu),
        false);

    public bool ItemsExpanded
    {
        get => (bool)GetValue(ItemsExpandedProperty);
        set => SetValue(ItemsExpandedProperty, value);
    }

    public static readonly BindableProperty SearchExpandedProperty = BindableProperty.Create(
        nameof(SearchExpanded),
        typeof(bool),
        typeof(ToolsetNavigationMenu),
        false);

    public bool SearchExpanded
    {
        get => (bool)GetValue(SearchExpandedProperty);
        set => SetValue(SearchExpandedProperty, value);
    }

    private async void OnCloseMenuClicked(object sender, EventArgs e)
        => await SetMenuOpenAsync(false);
    private async void OnCloseMenuTapped(object sender, TappedEventArgs e)
        => await SetMenuOpenAsync(false);
    private async void OnHomeTapped(object sender, TappedEventArgs e)
        => await ExecuteNavigationAsync(() => Navigation.PushAsync(new ItemRoutePage()));
    private async void OnOpenPrimusMapClicked(object sender, EventArgs e)
        => await ExecuteNavigationAsync(() => Navigation.PushAsync(new labyItems.Pages.WorldMap.PrimusMapPage()));
    private async void OnOpenCalendarTapped(object sender, TappedEventArgs e)
    {
        if (!LabyrintheSession.Shared.CanViewCalendar) return;
        await ExecuteNavigationAsync(() => Navigation.PushAsync(new UnifiedCalendarPage()));
    }
    private async void OnMakeCharacterTapped(object sender, TappedEventArgs e)
        => await ExecuteNavigationAsync(() => Navigation.PushAsync(new CharacterWalletPage()));
    private async void OnCalculateIspTapped(object sender, TappedEventArgs e)
        => await ExecuteNavigationAsync(() => Navigation.PushAsync(new IspCalculator(0)));
    private async void OnCreateMpTapped(object sender, TappedEventArgs e)
        => await ExecuteNavigationAsync(() => Navigation.PushAsync(new MpCalculator()));
    private async void OnScrollBuilderTapped(object sender, TappedEventArgs e)
        => await ExecuteNavigationAsync(() => Navigation.PushAsync(new ScrollBuilderPage()));
    private async void OnCraftingTapped(object sender, TappedEventArgs e)
        => await ExecuteNavigationAsync(() => Navigation.PushAsync(new MakeSheetPage()));

    private void OnSearchGroupTapped(object sender, TappedEventArgs e)
        => SearchExpanded = !SearchExpanded;
    private void OnItemsGroupTapped(object sender, TappedEventArgs e)
        => ItemsExpanded = !ItemsExpanded;
    private async void OnGlobalSearchTapped(object sender, TappedEventArgs e)
        => await ExecuteNavigationAsync(() => Navigation.PushAsync(new GlobalSearchPage(new GlobalSearchPickerOptions {
            Title = "Global",
            Kind = GlobalSearchKind.Global,
            SelectionOptions = new SelectionOptions {SelectionType = SelectionType.None},
            IsFilterAvailable = _ => true,
            AllowAllKinds = true
        })));
    private async void OnSearchSpellsTapped(object sender, TappedEventArgs e)
        => await ExecuteNavigationAsync(() => Navigation.PushAsync(new GlobalSearchPage(new GlobalSearchPickerOptions {
            Title = "Wizard's Grimoire",
            Kind = GlobalSearchKind.Spell,
            SelectionOptions = new SelectionOptions {SelectionType = SelectionType.None},
            IsFilterAvailable = _ => true,
            AllowAllKinds = false
        })));
    private async void OnSearchMiraclesTapped(object sender, TappedEventArgs e)
        => await ExecuteNavigationAsync(() => Navigation.PushAsync(new GlobalSearchPage(new GlobalSearchPickerOptions {
            Title = "Words from Above",
            Kind = GlobalSearchKind.Miracle,
            SelectionOptions = new SelectionOptions {SelectionType = SelectionType.None},
            IsFilterAvailable = _ => true,
            AllowAllKinds = false
        })));
    private async void OnSearchEvocationsTapped(object sender, TappedEventArgs e)
        => await ExecuteNavigationAsync(() => Navigation.PushAsync(new GlobalSearchPage(new GlobalSearchPickerOptions {
            Title = "Druid's Way",
            Kind = GlobalSearchKind.Evocation,
            SelectionOptions = new SelectionOptions {SelectionType = SelectionType.None},
            IsFilterAvailable = _ => true,
            AllowAllKinds = false
        })));
    private async void OnSearchNeuronicsTapped(object sender, TappedEventArgs e)
        => await ExecuteNavigationAsync(() => Navigation.PushAsync(new GlobalSearchPage(new GlobalSearchPickerOptions {
            Title = "Oraculum Insight",
            Kind = GlobalSearchKind.Neuronic,
            SelectionOptions = new SelectionOptions {SelectionType = SelectionType.None},
            IsFilterAvailable = _ => true,
            AllowAllKinds = false
        })));
    private async void OnSearchClassesTapped(object sender, TappedEventArgs e)
        => await ExecuteNavigationAsync(() => Navigation.PushAsync(new GlobalSearchPage(new GlobalSearchPickerOptions {
            Title = "Character Classes",
            Kind = GlobalSearchKind.Class,
            SelectionOptions = new SelectionOptions {SelectionType = SelectionType.None},
            IsFilterAvailable = _ => true,
            AllowAllKinds = false
        })));
    private async void OnSearchRacesTapped(object sender, TappedEventArgs e)
        => await ExecuteNavigationAsync(() => Navigation.PushAsync(new GlobalSearchPage(new GlobalSearchPickerOptions {
            Title = "Character Races",
            Kind = GlobalSearchKind.Race,
            SelectionOptions = new SelectionOptions {SelectionType = SelectionType.None},
            IsFilterAvailable = _ => true,
            AllowAllKinds = false
        })));
    private async void OnSearchAbilitiesTapped(object sender, TappedEventArgs e)
        => await ExecuteNavigationAsync(() => Navigation.PushAsync(new GlobalSearchPage(new GlobalSearchPickerOptions {
            Title = "Post 8th Abilities",
            Kind = GlobalSearchKind.Ability,
            SelectionOptions = new SelectionOptions {SelectionType = SelectionType.None},
            IsFilterAvailable = _ => true,
            AllowAllKinds = false
        })));

    private async void OnSearchMultiClassesTapped(object sender, TappedEventArgs e)
        => await ExecuteNavigationAsync(() => Navigation.PushAsync(new GlobalSearchPage(new GlobalSearchPickerOptions {
            Title = "Evolution Classes",
            Kind = GlobalSearchKind.MultiClass,
            SelectionOptions = new SelectionOptions {SelectionType = SelectionType.None},
            IsFilterAvailable = _ => true,
            AllowAllKinds = false
        })));
    private async void OnSearchMultiRacesTapped(object sender, TappedEventArgs e)
        => await ExecuteNavigationAsync(() => Navigation.PushAsync(new GlobalSearchPage(new GlobalSearchPickerOptions {
            Title = "Evolution Races",
            Kind = GlobalSearchKind.MultiRace,
            SelectionOptions = new SelectionOptions {SelectionType = SelectionType.None},
            IsFilterAvailable = _ => true,
            AllowAllKinds = false
        })));
    private async void OnSearchGuildsTapped(object sender, TappedEventArgs e)
        => await ExecuteNavigationAsync(() => Navigation.PushAsync(new GlobalSearchPage(new GlobalSearchPickerOptions {
            Title = "Wizard's Grimoire",
            Kind = GlobalSearchKind.Guild,
            SelectionOptions = new SelectionOptions {SelectionType = SelectionType.None},
            IsFilterAvailable = _ => true,
            AllowAllKinds = false
        })));
    private async void OnOpenNonStandardDashboardTapped(object sender, TappedEventArgs e)
        => await ExecuteNavigationAsync(() => Navigation.PushAsync(new NonStandardWalletPage()));
    private async void OnItemWalletTapped(object sender, TappedEventArgs e)
        => await ExecuteNavigationAsync(() => Navigation.PushAsync(new ItemWalletPage()));
    private async void OnInitiateTradeTapped(object sender, TappedEventArgs e)
        => await ExecuteNavigationAsync(() => Navigation.PushAsync(new TradePage()));

    private async void OnSwitchAccountClicked(object sender, EventArgs e)
    {
        if (Window == null) return;
        try { await AccountNavigation.SwitchAsync(Window); }
        catch (Exception) { /* The coordinator leaves a locked screen on failure. */ }
    }

    private async void OnSettingsClicked(object sender, EventArgs e)
        => await ExecuteNavigationAsync(() => Navigation.PushAsync(new SettingsPage()));

    private async void OnSettingsTapped(object sender, TappedEventArgs e)
        => await ExecuteNavigationAsync(() => Navigation.PushAsync(new SettingsPage()));

    private async Task ExecuteNavigationAsync(Func<Task> navigationAction, string errorTitle = "Navigation failed")
    {
        try
        {
            await SetMenuOpenAsync(false);
            await navigationAction();
        }
        catch (Exception ex)
        {
            var page = Application.Current?.Windows.FirstOrDefault()?.Page ?? Application.Current?.MainPage;
            if (page != null)
                await page.DisplayAlert(errorTitle, ex.Message, "OK");
        }
    }

    private async Task SetMenuOpenAsync(bool shouldOpen, bool immediate = false)
    {
        if (MenuOverlay == null || MenuPanel == null)
            return;

        if (_isMenuAnimating && !immediate)
            return;

        _isMenuAnimating = true;
        try
        {
            if (shouldOpen)
            {
                ApplySelectionState();
                MenuPanel.TranslationX = -320;
                MenuOverlay.Opacity = 0;
                MenuOverlay.IsVisible = true;
                // The full-screen ContentView must participate in hit testing only while open.
                IsVisible = true;

                if (immediate)
                {
                    MenuPanel.TranslationX = 0;
                    MenuOverlay.Opacity = 1;
                }
                else
                {
                    await Task.WhenAll(
                        MenuPanel.TranslateTo(0, 0, 180, Easing.CubicOut),
                        MenuOverlay.FadeTo(1, 180, Easing.CubicOut));
                }

                return;
            }

            if (!MenuOverlay.IsVisible)
            {
                IsVisible = false;
                return;
            }

            if (immediate)
            {
                MenuPanel.TranslationX = -320;
                MenuOverlay.Opacity = 0;
            }
            else
            {
                await Task.WhenAll(
                    MenuPanel.TranslateTo(-320, 0, 140, Easing.CubicIn),
                    MenuOverlay.FadeTo(0, 140, Easing.CubicIn));
            }

            MenuOverlay.IsVisible = false;
            IsVisible = false;
        }
        finally
        {
            _isMenuAnimating = false;
        }
    }

    private void ApplySelectionState()
    {
        ItemsExpanded = IsItemsRoute(SelectedRoute);
        SearchExpanded = IsSearchRoute(SelectedRoute);

        ApplyRowState(HomeRow, ToolsetRouteKeys.Home);
        ApplyRowState(CharactersRow, ToolsetRouteKeys.Characters);
        ApplyRowState(ItemsRow, SelectedRoute, IsItemsRoute);
        ApplyRowState(CalculateIspRow, ToolsetRouteKeys.ItemsIsp);
        ApplyRowState(CreateMpRow, ToolsetRouteKeys.ItemsMp);
        ApplyRowState(ScrollBuilderRow, ToolsetRouteKeys.ScrollBuilder);
        ApplyRowState(CraftingRow, ToolsetRouteKeys.ItemsCrafting);
        ApplyRowState(ItemWalletRow, ToolsetRouteKeys.ItemsWallet);
        ApplyRowState(CreationsRow, ToolsetRouteKeys.NonStandard);
        ApplyRowState(CalendarRow, ToolsetRouteKeys.Calendar);
        ApplyRowState(SearchRow, SelectedRoute, IsSearchRoute);
        ApplyRowState(SearchGlobalRow, ToolsetRouteKeys.SearchGlobal);
        ApplyRowState(SearchSpellsRow, ToolsetRouteKeys.SearchSpells);
        ApplyRowState(SearchMiraclesRow, ToolsetRouteKeys.SearchMiracles);
        ApplyRowState(SearchEvocationsRow, ToolsetRouteKeys.SearchEvocations);
        ApplyRowState(SearchNeuronicsRow, ToolsetRouteKeys.SearchNeuronics);
        ApplyRowState(SearchClassesRow, ToolsetRouteKeys.SearchClasses);
        ApplyRowState(SearchRacesRow, ToolsetRouteKeys.SearchRaces);
        ApplyRowState(SearchAbilitiesRow, ToolsetRouteKeys.SearchAbilities);
        ApplyRowState(SearchGuildsRow, ToolsetRouteKeys.SearchGuilds);
        ApplyRowState(SearchMultiClassesRow, ToolsetRouteKeys.SearchMultiClasses);
        ApplyRowState(SearchMultiRacesRow, ToolsetRouteKeys.SearchMultiRaces);
        ApplyRowState(TradeRow, ToolsetRouteKeys.Trade);
        ApplyRowState(SettingsRow, ToolsetRouteKeys.Settings);
        ApplyCalendarAccess();
    }

    private void ApplyCalendarAccess()
    {
        if (CalendarRow == null || CalendarLockIcon == null) return;
        var allowed = LabyrintheSession.Shared.CanViewCalendar;
        CalendarRow.IsEnabled = allowed;
        CalendarLockIcon.IsVisible = !allowed;
        SemanticProperties.SetDescription(CalendarRow, allowed ? "Calendar" : "Calendar locked. Sign in with a member account.");
        if (allowed) return;
        CalendarRow.Background = new SolidColorBrush(ThemePalette.IsDark
            ? ThemePalette.Hex("#E7DFCD")
            : ThemePalette.Resource("SurfaceMutedBackgroundColor", "#F3F4F6"));
        var disabledText = ThemePalette.IsDark
            ? ThemePalette.Hex("#9A8D73")
            : ThemePalette.Resource("MutedTextColor", "#6B7280");
        foreach (var label in GetDescendants<Label>(CalendarRow))
            label.TextColor = disabledText;
    }

    private void ApplyRowState(Border? border, string routeKey)
        => ApplyRowState(border, SelectedRoute, key => string.Equals(key, routeKey, StringComparison.OrdinalIgnoreCase));

    private void ApplyRowState(Border? border, string selectedRoute, Func<string, bool> matcher)
    {
        if (border == null)
            return;

        var isSelected = matcher(selectedRoute ?? string.Empty);
        // Group rows (Items, Search) hold their sub-list, so they mark the
        // open section with gold lettering instead of a brass plaque.
        var isGroup = GetDescendants<AnimatedExpandView>(border).Any();
        var plaque = isSelected && !isGroup;

        if (!ThemePalette.IsDark)
        {
            ApplyLightRowColors(border, isSelected, plaque);
            return;
        }

        border.Background = plaque ? BrassBrush : Brush.Transparent;
        border.Stroke = plaque ? new SolidColorBrush(BrassEdge) : Brush.Transparent;
        border.StrokeThickness = plaque ? 1 : 0;

        foreach (var button in GetDescendants<Button>(border))
            button.TextColor = plaque ? PlaqueInk : MenuInk;

        foreach (var label in GetDescendants<Label>(border))
        {
            if (label.Parent is Border { StyleId: "seal" } seal)
            {
                seal.Background = plaque ? new SolidColorBrush(SealInk) : ParchmentBrush;
                seal.Stroke = new SolidColorBrush(plaque ? SealInk : BrassGold);
                label.TextColor = plaque ? GoldText : BrassEdge;
            }
            else if (label.FontFamily == "FASolid")
                label.TextColor = plaque ? PlaqueInk : isSelected ? MenuInk : SubIcon;
            else
                label.TextColor = plaque ? PlaqueInk : isSelected && isGroup ? BrassEdge : MenuInk;
        }
    }

    private static void ApplyLightRowColors(Border border, bool isSelected, bool highlightRow)
    {
        var ink = ThemePalette.Resource("PrimaryTextStrongColor", "#1F2937");
        var accent = ThemePalette.Resource("Primary", "#530000");
        var outline = ThemePalette.Resource("SurfaceBorderColor", "#E5E7EB");
        var sealBackground = ThemePalette.Resource("SurfaceMutedBackgroundColor", "#F3F4F6");

        border.Background = highlightRow ? new SolidColorBrush(Color.FromRgba(127, 29, 29, 22)) : Brush.Transparent;
        border.Stroke = Brush.Transparent;
        border.StrokeThickness = 0;

        foreach (var button in GetDescendants<Button>(border))
            button.TextColor = ink;

        foreach (var label in GetDescendants<Label>(border))
        {
            if (label.Parent is Border { StyleId: "seal" } seal)
            {
                seal.Background = new SolidColorBrush(sealBackground);
                seal.Stroke = new SolidColorBrush(outline);
            }

            label.TextColor = isSelected && !highlightRow ? accent : ink;
        }
    }

    private static bool IsItemsRoute(string? route)
        => string.Equals(route, ToolsetRouteKeys.ItemsIsp, StringComparison.OrdinalIgnoreCase)
           || string.Equals(route, ToolsetRouteKeys.ItemsMp, StringComparison.OrdinalIgnoreCase)
           || string.Equals(route, ToolsetRouteKeys.ItemsCrafting, StringComparison.OrdinalIgnoreCase)
           || string.Equals(route, ToolsetRouteKeys.ScrollBuilder, StringComparison.OrdinalIgnoreCase)
           || string.Equals(route, ToolsetRouteKeys.ItemsWallet, StringComparison.OrdinalIgnoreCase)
           || string.Equals(route, ToolsetRouteKeys.Trade, StringComparison.OrdinalIgnoreCase);

    private static bool IsSearchRoute(string? route)
        => string.Equals(route, ToolsetRouteKeys.Search, StringComparison.OrdinalIgnoreCase)
           || string.Equals(route, ToolsetRouteKeys.SearchGlobal, StringComparison.OrdinalIgnoreCase)
           || string.Equals(route, ToolsetRouteKeys.SearchSpells, StringComparison.OrdinalIgnoreCase)
           || string.Equals(route, ToolsetRouteKeys.SearchMiracles, StringComparison.OrdinalIgnoreCase)
           || string.Equals(route, ToolsetRouteKeys.SearchEvocations, StringComparison.OrdinalIgnoreCase)
           || string.Equals(route, ToolsetRouteKeys.SearchNeuronics, StringComparison.OrdinalIgnoreCase)
           || string.Equals(route, ToolsetRouteKeys.SearchClasses, StringComparison.OrdinalIgnoreCase)
           || string.Equals(route, ToolsetRouteKeys.SearchRaces, StringComparison.OrdinalIgnoreCase)
           || string.Equals(route, ToolsetRouteKeys.SearchAbilities, StringComparison.OrdinalIgnoreCase)
           || string.Equals(route, ToolsetRouteKeys.SearchGuilds, StringComparison.OrdinalIgnoreCase)
           || string.Equals(route, ToolsetRouteKeys.SearchMultiClasses, StringComparison.OrdinalIgnoreCase)
           || string.Equals(route, ToolsetRouteKeys.SearchMultiRaces, StringComparison.OrdinalIgnoreCase)
           || string.Equals(route, ToolsetRouteKeys.Guilds, StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<T> GetDescendants<T>(Element root) where T : Element
    {
        foreach (var child in root.LogicalChildren.OfType<Element>())
        {
            if (child is T match)
                yield return match;

            foreach (var nested in GetDescendants<T>(child))
                yield return nested;
        }
    }
}
