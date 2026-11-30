namespace labyItems.Services;

/// <summary>Persists the chosen theme and swaps the palette override on the application.</summary>
public static class ThemeService
{
    private const string PreferenceKey = "labyrinthe.app-theme.v1";

    public static AppTheme Current
        => Preferences.Default.Get(PreferenceKey, "light") == "dark" ? AppTheme.Dark : AppTheme.Light;

    public static void Set(AppTheme theme)
    {
        Preferences.Default.Set(PreferenceKey, theme == AppTheme.Dark ? "dark" : "light");
        Apply(Application.Current);
    }

    public static void Apply(Application? app)
    {
        if (app == null) return;
        var dictionaries = app.Resources.MergedDictionaries;
        var existing = dictionaries.OfType<labyItems.Resources.Styles.DarkTheme>().ToList();
        foreach (var dictionary in existing) dictionaries.Remove(dictionary);
        // UserAppTheme stays Light until the dark palette is designed; native controls would otherwise change.
        if (Current == AppTheme.Dark)
            dictionaries.Add(new labyItems.Resources.Styles.DarkTheme());
    }
}
