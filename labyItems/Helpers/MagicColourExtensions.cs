using Microsoft.Maui.Graphics;
using labyItems.Models.Enums;

namespace labyItems.Helpers;

public static class MagicColourExtensions
{
    public static Color ToColour(this MagicColours colour)
        => colour switch
        {
            MagicColours.Red => global::labyItems.Theming.ThemePalette.Hex("#EF4444"),
            MagicColours.Blue => global::labyItems.Theming.ThemePalette.Hex("#3B82F6"),
            MagicColours.Green => global::labyItems.Theming.ThemePalette.Hex("#10B981"),
            MagicColours.Brown => global::labyItems.Theming.ThemePalette.Hex("#8B5E3C"),
            MagicColours.White => global::labyItems.Theming.ThemePalette.Hex("#F3F4F6"),
            MagicColours.Black => global::labyItems.Theming.ThemePalette.Hex("#111827"),
            MagicColours.Grey => global::labyItems.Theming.ThemePalette.Hex("#9CA3AF"),
            MagicColours.Gold => global::labyItems.Theming.ThemePalette.Hex("#D4AF37"),
            MagicColours.Bronze => global::labyItems.Theming.ThemePalette.Hex("#CD7F32"),
            MagicColours.Silver => global::labyItems.Theming.ThemePalette.Hex("#C0C0C0"),
            MagicColours.Ivory => global::labyItems.Theming.ThemePalette.Hex("#F5F5DC"),
            MagicColours.Ebony => global::labyItems.Theming.ThemePalette.Hex("#2F1B0C"),
            MagicColours.Jade => global::labyItems.Theming.ThemePalette.Hex("#00A86B"),
            MagicColours.Onyx => global::labyItems.Theming.ThemePalette.Hex("#353839"),
            _ => global::labyItems.Theming.ThemePalette.Hex("#6B7280")
        };
}
