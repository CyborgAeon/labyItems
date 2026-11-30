namespace labyItems.Theming;

/// <summary>A literal colour in XAML that follows the light / dark theme: {th:Hex Value='#F9FAFB'}.</summary>
[ContentProperty(nameof(Value))]
[AcceptEmptyServiceProvider]
public sealed class HexExtension : IMarkupExtension<Color>
{
    public string Value { get; set; } = "#00000000";
    public Color ProvideValue(IServiceProvider serviceProvider) => ThemePalette.Hex(Value);
    object IMarkupExtension.ProvideValue(IServiceProvider serviceProvider) => ProvideValue(serviceProvider);
}
