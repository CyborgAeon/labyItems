using Microsoft.Maui.Graphics;

namespace labyItems.Theming;

// Linked view models use the light palette in the headless test project.
internal static class ThemePalette
{
    public static Color Hex(string hex) => Color.FromArgb(hex);
}
