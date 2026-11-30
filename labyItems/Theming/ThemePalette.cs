namespace labyItems.Theming;

/// <summary>
/// Light / dark theme support. The light theme is the app's designed palette. The dark theme is
/// derived from it: every colour keeps its hue but has its lightness inverted, so parchment becomes
/// a warm near-black and ink becomes near-white, and any light-on-dark or dark-on-light pairing keeps
/// its contrast. A few brand elements are pinned instead: velvet panels stay maroon, gold lines stay
/// gold, and brass buttons become maroon with gold lettering.
/// Colours are resolved when a page is built, so after switching theme the page stack is rebuilt.
/// </summary>
public static class ThemePalette
{
    public const string PreferenceKey = "labyrinthe.app-theme.v1";
    public const string LightName = "light";
    public const string DarkName = "dark";

    public static bool IsDark { get; private set; }

    /// <summary>Reads the saved choice. Call before any page or style is built.</summary>
    public static void LoadPreference()
    {
        try { IsDark = Preferences.Default.Get(PreferenceKey, LightName) == DarkName; }
        catch { IsDark = false; }
    }

    public static void SavePreference(bool dark)
    {
        IsDark = dark;
        try { Preferences.Default.Set(PreferenceKey, dark ? DarkName : LightName); }
        catch { /* preference storage unavailable: the choice still applies for this session */ }
    }

    // Resource keys whose dark value is set by hand rather than derived.
    private static readonly Dictionary<string, Color> DarkKeyOverrides = new(StringComparer.Ordinal)
    {
        ["Primary"] = Color.FromArgb("#E58B7B"),
        ["Secondary"] = Color.FromArgb("#F0A090"),
        ["AccentMaroonColor"] = Color.FromArgb("#E58B7B"),
        ["BrassInkColor"] = Color.FromArgb("#F3D98C"),
        ["BrassDarkInkColor"] = Color.FromArgb("#E8C977"),
        ["BrassEdgeColor"] = Color.FromArgb("#C9A24A"),
        ["BrassGoldColor"] = Color.FromArgb("#C9A24A"),
        ["BrassDisabledTextColor"] = Color.FromArgb("#8C7F68"),
        ["ParchmentCardStrokeColor"] = Color.FromArgb("#B08A3A"),
        ["ParchmentCardInnerLineColor"] = Color.FromArgb("#5E4820"),
        ["ParchmentStrokeColor"] = Color.FromArgb("#7A5E2E"),
        ["GiltColor"] = Color.FromArgb("#B08A3A"),
    };

    // Keys left exactly as designed in both themes.
    private static readonly HashSet<string> PinnedKeys = new(StringComparer.Ordinal)
    {
        "VelvetDeepColor", "VelvetLightColor", "VelvetGoldColor", "VelvetGoldLineColor",
        "VelvetGoldTextColor", "VelvetCreamTextColor", "OnVelvetTextColor", "VelvetBrush",
        "ShadowColor", "ModalScrimColor", "OverlayBackdropColor", "DividerShadowColor", "GlassOverlayColor",
        "TransparentBrush",
    };

    private static readonly Dictionary<string, Brush> DarkBrushOverrides = new(StringComparer.Ordinal)
    {
        ["BrassBrush"] = Gradient("#8A1F1F", "#5C0B0B", "#3E0000"),
        ["BrassDisabledBrush"] = Gradient("#3A302A", "#2A221C"),
    };

    private static LinearGradientBrush Gradient(params string[] hex)
    {
        var stops = new GradientStopCollection();
        for (var i = 0; i < hex.Length; i++)
            stops.Add(new GradientStop(Color.FromArgb(hex[i]), hex.Length == 1 ? 0f : i / (float)(hex.Length - 1)));
        return new LinearGradientBrush(stops, new Point(0, 0), new Point(0, 1));
    }

    /// <summary>A literal colour from a page or control, adjusted for the current theme.</summary>
    public static Color Hex(string hex) => Adapt(Color.FromArgb(hex));

    /// <summary>Adjusts a designed (light theme) colour for the current theme.</summary>
    public static Color Adapt(Color? color)
    {
        if (color is null) return Colors.Transparent;
        if (!IsDark || color.Alpha <= 0.001f) return color;

        var r = color.Red; var g = color.Green; var b = color.Blue;
        var isNeutralExtreme = Math.Abs(r - g) < 0.01f && Math.Abs(g - b) < 0.01f && (r < 0.01f || r > 0.99f);
        // Translucent pure black or white are scrims, shadows and sheens: they work on either theme.
        if (isNeutralExtreme && color.Alpha < 0.95f) return color;

        var h = color.GetHue();
        var s = color.GetSaturation();
        var l = color.GetLuminosity();

        // Saturated mid tones (gold, reds, blues used as accents) already read on both themes.
        if (s > 0.45f && l >= 0.38f && l <= 0.66f) return color;
        // Saturated darker tones are lifted so they stay legible on the dark background.
        if (s > 0.45f && l >= 0.25f && l < 0.38f) return Color.FromHsla(h, Math.Min(s, 0.75f), 0.64f, color.Alpha);

        var nl = 1f - l;
        if (s < 0.08f)
        {
            // Greys pick up the parchment's warmth, so the dark theme stays a warm near-black.
            h = 0.105f;
            s = nl < 0.5f ? 0.28f : 0.18f;
        }
        else if (nl > 0.6f)
        {
            s = Math.Min(s, 0.55f);
        }
        nl = Math.Clamp(nl, 0.055f, 0.93f);
        return Color.FromHsla(h, s, nl, color.Alpha);
    }

    public static Brush AdaptBrush(Brush brush)
    {
        if (!IsDark) return brush;
        switch (brush)
        {
            case SolidColorBrush solid:
                return new SolidColorBrush(Adapt(solid.Color));
            case LinearGradientBrush linear:
            {
                var stops = new GradientStopCollection();
                foreach (var stop in linear.GradientStops) stops.Add(new GradientStop(Adapt(stop.Color), stop.Offset));
                return new LinearGradientBrush(stops, linear.StartPoint, linear.EndPoint);
            }
            case RadialGradientBrush radial:
            {
                var stops = new GradientStopCollection();
                foreach (var stop in radial.GradientStops) stops.Add(new GradientStop(Adapt(stop.Color), stop.Offset));
                return new RadialGradientBrush(stops, radial.Center, radial.Radius);
            }
            default:
                return brush;
        }
    }

    /// <summary>Rewrites the colour dictionary in place for the current theme.</summary>
    public static void ApplyToColorDictionary(ResourceDictionary colors)
    {
        if (IsDark)
            ApplyDarkColors(colors);

        ApplyControlColors(colors);
    }

    private static void ApplyDarkColors(ResourceDictionary colors)
    {
        foreach (var key in colors.Keys.ToList())
        {
            if (PinnedKeys.Contains(key)) continue;
            var value = colors[key];
            if (value is Color c)
                colors[key] = DarkKeyOverrides.TryGetValue(key, out var o) ? o : Adapt(c);
            else if (value is Brush brush)
                colors[key] = DarkBrushOverrides.TryGetValue(key, out var ob) ? ob : AdaptBrush(brush);
        }
        // Brushes that pointed at overridden colours.
        if (colors.ContainsKey("PrimaryBrush")) colors["PrimaryBrush"] = new SolidColorBrush(DarkKeyOverrides["Primary"]);
        if (colors.ContainsKey("SecondaryBrush")) colors["SecondaryBrush"] = new SolidColorBrush(DarkKeyOverrides["Secondary"]);
    }

    private static void ApplyControlColors(ResourceDictionary colors)
    {
        colors["Transparent"] = Colors.Transparent;

        void Use(string key, string light, string dark) =>
            colors[key] = colors[IsDark ? dark : light];

        Use("ChevronButtonBrush", "TransparentBrush", "BrassBrush");
        Use("ChevronButtonTextColor", "MutedTextColor", "BrassInkColor");
        Use("ChevronButtonBorderColor", "Transparent", "BrassEdgeColor");
        Use("FilterPillBrush", "Gray500Brush", "BrassParchmentBrush");
        Use("FilterPillStrokeColor", "Gray600", "BrassGoldColor");
        colors["SelectedFilterPillBrush"] = IsDark
            ? colors["BrassBrush"]
            : new SolidColorBrush((Color)colors["AccentMaroonColor"]);
        Use("SelectedFilterPillStrokeColor", "Primary", "BrassEdgeColor");
        Use("FilterPillTextColor", "White", "BrassDarkInkColor");
        Use("ControlGlyphColor", "GlyphIconButtonColor", "BrassEdgeColor");
        Use("SwitchTrackColor", "Primary", "BrassGoldColor");
        Use("SwitchThumbColor", "White", "BrassParchmentColor");
        Use("OnSwitchTrackColor", "Secondary", "BrassGoldColor");
        Use("OnSwitchThumbColor", "Primary", "BrassParchmentColor");
        Use("SearchFilterButtonBrush", "TransparentBrush", "BrassBrush");
        Use("SearchFilterButtonTextColor", "SubtleTextColor", "BrassInkColor");
        Use("SearchFilterButtonBorderColor", "Transparent", "BrassEdgeColor");

        colors["CheckBoxAccentColor"] = IsDark ? Hex("#B08A3A") : colors["Primary"];
        colors["DisabledButtonBorderColor"] = IsDark ? Hex("#BFB093") : colors["Transparent"];
        colors["PrimaryButtonShadowBrush"] = new SolidColorBrush(IsDark ? Hex("#7A5418") : Colors.Transparent);
        colors["SecondaryButtonShadowBrush"] = new SolidColorBrush(IsDark ? Hex("#D6B873") : Colors.Transparent);
        colors["MetaChipBackgroundColor"] = IsDark ? Hex("#F6EAD0") : colors["SurfaceMutedBackgroundColor"];
        colors["TagPillBackgroundColor"] = IsDark ? Hex("#F6EAD0") : colors["Transparent"];
        colors["LoginFieldIconColor"] = IsDark ? Hex("#A07A2C") : colors["Primary"];
        colors["SearchFilterSurfaceColor"] = IsDark ? colors["BrassParchmentColor"] : Color.FromArgb("#F9FAFB");

        if (IsDark)
            return;

        colors["BrassInkColor"] = colors["White"];
        colors["BrassDarkInkColor"] = colors["Gray950"];
        colors["BrassEdgeColor"] = colors["Primary"];
        colors["BrassGoldColor"] = colors["SurfaceBorderColor"];
        colors["BrassParchmentColor"] = colors["SurfaceMutedBackgroundColor"];
        colors["BrassDisabledTextColor"] = colors["Gray950"];
        colors["BrassBrush"] = colors["PrimaryBrush"];
        colors["BrassParchmentBrush"] = new SolidColorBrush((Color)colors["SurfaceMutedBackgroundColor"]);
        colors["BrassDisabledBrush"] = colors["Gray200Brush"];
    }

    /// <summary>Looks up an application colour by key (already themed), with a designed fallback.</summary>
    public static Color Resource(string key, string fallbackHex)
        => Application.Current?.Resources.TryGetValue(key, out var v) == true && v is Color c ? c : Hex(fallbackHex);

    public static Brush ResourceBrush(string key, Brush fallback)
        => Application.Current?.Resources.TryGetValue(key, out var v) == true && v is Brush b ? b : fallback;

    /// <summary>Image name for the current theme: header pictures and parchment textures have dark versions.</summary>
    public static string Image(string name)
    {
        if (!IsDark) return name;
        var dot = name.LastIndexOf('.');
        return dot < 0 ? name + "_dark" : name[..dot] + "_dark" + name[dot..];
    }
}
