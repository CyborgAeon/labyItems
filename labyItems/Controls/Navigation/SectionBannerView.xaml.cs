using System.Windows.Input;

namespace labyItems.Controls;

/// <summary>
/// Etched section header. As a card it shows the artwork with the title over its clear left side.
/// With <see cref="IsHero"/> it runs full width at the top of the page, with the menu button,
/// the page's own controls and the title laid over the artwork.
/// </summary>
public partial class SectionBannerView : ContentView
{
    public static readonly BindableProperty SourceProperty = BindableProperty.Create(
        nameof(Source), typeof(string), typeof(SectionBannerView), string.Empty);

    public static readonly BindableProperty TitleProperty = BindableProperty.Create(
        nameof(Title), typeof(string), typeof(SectionBannerView), string.Empty);

    public static readonly BindableProperty SubtitleProperty = BindableProperty.Create(
        nameof(Subtitle), typeof(string), typeof(SectionBannerView), string.Empty);

    public static readonly BindableProperty BannerHeightProperty = BindableProperty.Create(
        nameof(BannerHeight), typeof(double), typeof(SectionBannerView), 112d);

    public static readonly BindableProperty IsHeroProperty = BindableProperty.Create(
        nameof(IsHero), typeof(bool), typeof(SectionBannerView), false,
        propertyChanged: (b, _, _) => ((SectionBannerView)b).ApplyLayout());

    public static readonly BindableProperty HeroHeightProperty = BindableProperty.Create(
        nameof(HeroHeight), typeof(double), typeof(SectionBannerView), 178d,
        propertyChanged: (b, _, _) => ((SectionBannerView)b).ApplyLayout());

    public static readonly BindableProperty ShowArtworkProperty = BindableProperty.Create(
        nameof(ShowArtwork), typeof(bool), typeof(SectionBannerView), true,
        propertyChanged: (b, _, _) => ((SectionBannerView)b).ApplyLayout());

    public static readonly BindableProperty MenuCommandProperty = BindableProperty.Create(
        nameof(MenuCommand), typeof(ICommand), typeof(SectionBannerView), null,
        propertyChanged: (b, _, _) => ((SectionBannerView)b).ApplyLayout());

    public static readonly BindableProperty ShowMenuProperty = BindableProperty.Create(
        nameof(ShowMenu), typeof(bool), typeof(SectionBannerView), true,
        propertyChanged: (b, _, _) => ((SectionBannerView)b).ApplyLayout());

    public static readonly BindableProperty ShowBackProperty = BindableProperty.Create(
        nameof(ShowBack), typeof(bool), typeof(SectionBannerView), false,
        propertyChanged: (b, _, _) => ((SectionBannerView)b).ApplyLayout());

    public static readonly BindableProperty TopBarContentProperty = BindableProperty.Create(
        nameof(TopBarContent), typeof(View), typeof(SectionBannerView), null,
        propertyChanged: (b, _, n) => ((SectionBannerView)b).HeroCenterHost.Content = n as View);

    public static readonly BindableProperty TrailingContentProperty = BindableProperty.Create(
        nameof(TrailingContent), typeof(View), typeof(SectionBannerView), null,
        propertyChanged: (b, _, n) => ((SectionBannerView)b).HeroTrailingHost.Content = n as View);

    public SectionBannerView()
    {
        InitializeComponent();
        ApplyLayout();
    }

    public string Source { get => (string)GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string Subtitle { get => (string)GetValue(SubtitleProperty); set => SetValue(SubtitleProperty, value); }
    public double BannerHeight { get => (double)GetValue(BannerHeightProperty); set => SetValue(BannerHeightProperty, value); }
    public bool IsHero { get => (bool)GetValue(IsHeroProperty); set => SetValue(IsHeroProperty, value); }
    public double HeroHeight { get => (double)GetValue(HeroHeightProperty); set => SetValue(HeroHeightProperty, value); }

    /// <summary>When false the hero shows only its top bar (for example a search used as a picker).</summary>
    public bool ShowArtwork { get => (bool)GetValue(ShowArtworkProperty); set => SetValue(ShowArtworkProperty, value); }
    public ICommand? MenuCommand { get => (ICommand?)GetValue(MenuCommandProperty); set => SetValue(MenuCommandProperty, value); }
    public bool ShowMenu { get => (bool)GetValue(ShowMenuProperty); set => SetValue(ShowMenuProperty, value); }
    /// <summary>Shows a brass back button in place of the menu button, for pages opened from inside other pages.</summary>
    public bool ShowBack { get => (bool)GetValue(ShowBackProperty); set => SetValue(ShowBackProperty, value); }
    public View? TopBarContent { get => (View?)GetValue(TopBarContentProperty); set => SetValue(TopBarContentProperty, value); }
    public View? TrailingContent { get => (View?)GetValue(TrailingContentProperty); set => SetValue(TrailingContentProperty, value); }

    private void ApplyLayout()
    {
        if (CardLayout is null)
            return;

        CardLayout.IsVisible = !IsHero;
        HeroLayout.IsVisible = IsHero;
        HeroMenuButton.IsVisible = ShowMenu && MenuCommand is not null;
        HeroMenuButton.Command = MenuCommand;
        HeroBackButton.IsVisible = ShowBack;
        if (ShowBack)
            HeroMenuButton.IsVisible = false;

        // Without artwork the hero collapses to its top bar.
        var art = ShowArtwork;
        HeroImage.IsVisible = art;
        HeroTitleStack.IsVisible = art;
        HeroLayout.HeightRequest = art ? HeroHeight : -1;
        HeroTopBar.Margin = art ? new Thickness(12, 10, 12, 0) : new Thickness(12, 10, 12, 10);
        foreach (var child in HeroLayout.Children.OfType<BoxView>())
            child.IsVisible = art;
    }

    private async void OnBackClicked(object? sender, EventArgs e)
    {
        Element? node = this;
        while (node is not null and not Page)
            node = node.Parent;
        if (node is not Page page)
            return;

        // Let the page run its own back handling first (pickers complete their result there).
        if (page.SendBackButtonPressed())
            return;

        var nav = page.Navigation;
        if (nav.NavigationStack.Count > 1)
            await nav.PopAsync();
        else if (nav.ModalStack.Count > 0)
            await nav.PopModalAsync();
    }
}
