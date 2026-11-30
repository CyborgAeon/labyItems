namespace labyItems.Theming;

/// <summary>A literal solid brush in XAML that follows the light / dark theme.</summary>
[ContentProperty(nameof(Value))]
[AcceptEmptyServiceProvider]
public sealed class HexBrushExtension : IMarkupExtension<Brush>
{
    public string Value { get; set; } = "#00000000";
    public Brush ProvideValue(IServiceProvider serviceProvider) => new SolidColorBrush(ThemePalette.Hex(Value));
    object IMarkupExtension.ProvideValue(IServiceProvider serviceProvider) => ProvideValue(serviceProvider);
}
