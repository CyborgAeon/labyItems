namespace labyItems.Resources.Styles;

public partial class AppStyles : ResourceDictionary
{
    public AppStyles() : this(null) { }

    /// <param name="colors">The themed colour dictionary. It is merged in first so the styles resolve against it.</param>
    public AppStyles(ResourceDictionary? colors)
    {
        if (colors is not null)
            MergedDictionaries.Add(colors);
        InitializeComponent();
    }
}
