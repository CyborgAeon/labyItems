using Microsoft.Maui.Controls.Shapes;

namespace labyItems.Controls;

/// <summary>
/// Gilded parchment folio: the box a search result's entry sits in on its detail page.
/// Parchment fill, a gold outer edge and a fine inner gilt line, like a large search-list row.
/// </summary>
[ContentProperty(nameof(PanelContent))]
public sealed class FolioPanel : Border
{
    public static readonly BindableProperty PanelContentProperty = BindableProperty.Create(
        nameof(PanelContent), typeof(View), typeof(FolioPanel), null,
        propertyChanged: (b, _, n) => ((FolioPanel)b)._inner.Content = (View?)n);

    public static readonly BindableProperty PanelPaddingProperty = BindableProperty.Create(
        nameof(PanelPadding), typeof(Thickness), typeof(FolioPanel), new Thickness(14),
        propertyChanged: (b, _, n) => ((FolioPanel)b)._inner.Padding = (Thickness)n);

    private readonly Border _inner;

    public FolioPanel()
    {
        var resources = Application.Current?.Resources;
        Color Res(string key, string fallback) =>
            resources != null && resources.TryGetValue(key, out var v) && v is Color c ? c : Color.FromArgb(fallback);

        StrokeThickness = 1;
        Stroke = Res("ParchmentCardStrokeColor", "#C9A24A");
        StrokeShape = new RoundRectangle { CornerRadius = 14 };
        Background = resources != null && resources.TryGetValue("ParchmentCardBrush", out var brush) && brush is Brush b
            ? b
            : new SolidColorBrush(Res("ParchmentCardColor", "#FBF4E2"));
        Padding = new Thickness(3);
        Shadow = new Shadow { Brush = new SolidColorBrush(global::labyItems.Theming.ThemePalette.Hex("#D6B873")), Offset = new Point(0, 2), Radius = 0, Opacity = 1 };

        _inner = new Border
        {
            StrokeThickness = 1,
            Stroke = Res("ParchmentCardInnerLineColor", "#E3C98A"),
            StrokeShape = new RoundRectangle { CornerRadius = 11 },
            Background = Brush.Transparent,
            Padding = PanelPadding
        };
        Content = _inner;
    }

    public View? PanelContent
    {
        get => (View?)GetValue(PanelContentProperty);
        set => SetValue(PanelContentProperty, value);
    }

    public Thickness PanelPadding
    {
        get => (Thickness)GetValue(PanelPaddingProperty);
        set => SetValue(PanelPaddingProperty, value);
    }
}
