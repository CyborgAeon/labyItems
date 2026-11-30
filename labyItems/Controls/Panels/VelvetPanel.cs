using Microsoft.Maui.Controls.Shapes;

namespace labyItems.Controls;

/// <summary>
/// Royal velvet box: deep maroon velvet with a gold outer border, a fine gold inner line and a
/// small gold star in the corner. Used in place of the plain maroon boxes.
/// </summary>
[ContentProperty(nameof(PanelContent))]
public sealed class VelvetPanel : Border
{
    public static readonly BindableProperty PanelContentProperty = BindableProperty.Create(
        nameof(PanelContent), typeof(View), typeof(VelvetPanel), null,
        propertyChanged: (b, _, n) => ((VelvetPanel)b)._body.Content = (View?)n);

    public static readonly BindableProperty PanelPaddingProperty = BindableProperty.Create(
        nameof(PanelPadding), typeof(Thickness), typeof(VelvetPanel), new Thickness(20, 18),
        propertyChanged: (b, _, n) => ((VelvetPanel)b)._body.Padding = (Thickness)n);

    public static readonly BindableProperty ShowOrnamentProperty = BindableProperty.Create(
        nameof(ShowOrnament), typeof(bool), typeof(VelvetPanel), true,
        propertyChanged: (b, _, n) => ((VelvetPanel)b)._ornament.IsVisible = (bool)n);

    private readonly ContentView _body;
    private readonly Label _ornament;

    public VelvetPanel()
    {
        var resources = Application.Current?.Resources;
        Color Res(string key, string fallback) =>
            resources != null && resources.TryGetValue(key, out var v) && v is Color c ? c : Color.FromArgb(fallback);

        StrokeThickness = 2;
        Stroke = Res("VelvetGoldColor", "#C9A24A");
        StrokeShape = new RoundRectangle { CornerRadius = 16 };
        BackgroundColor = Res("VelvetDeepColor", "#4A0000");
        Padding = new Thickness(3);

        _body = new ContentView { Padding = PanelPadding };
        _ornament = new Label
        {
            Text = "✦",
            FontSize = 18,
            TextColor = Res("VelvetGoldLineColor", "#E8C977"),
            Opacity = 0.8,
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.Start,
            Margin = new Thickness(0, 6, 10, 0),
            InputTransparent = true
        };
        SemanticProperties.SetDescription(_ornament, string.Empty);

        var inner = new Border
        {
            StrokeThickness = 1,
            Stroke = Res("VelvetGoldLineColor", "#E8C977"),
            StrokeShape = new RoundRectangle { CornerRadius = 13 },
            Background = resources != null && resources.TryGetValue("VelvetBrush", out var brush) && brush is Brush b
                ? b
                : new SolidColorBrush(Res("VelvetDeepColor", "#4A0000")),
            Padding = 0,
            Content = new Grid { Children = { _body, _ornament } }
        };
        Content = inner;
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

    public bool ShowOrnament
    {
        get => (bool)GetValue(ShowOrnamentProperty);
        set => SetValue(ShowOrnamentProperty, value);
    }
}
