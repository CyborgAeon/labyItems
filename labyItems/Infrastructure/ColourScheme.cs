using System.Collections.Generic;

namespace labyItems.Infrastructure;

public static class ColourScheme
{
    public static Color Primary => global::labyItems.Theming.ThemePalette.Hex("#9A0000");
    public static Color Secondary => global::labyItems.Theming.ThemePalette.Hex("#5C2A2A");
    public static Color Tertiary => global::labyItems.Theming.ThemePalette.Hex("#C98F8F");
    public static Color Disabled => global::labyItems.Theming.ThemePalette.Hex("#D6D6D6");
}
