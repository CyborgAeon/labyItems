using labyItems.Pages.Search;

namespace labyItems.Models.Search;

/// <summary>
/// One searchable archive (spells, races, guilds...) shown as a card on the home page.
/// </summary>
public sealed record SearchSection(
    GlobalSearchKind Kind,
    string Name,
    string Blurb,
    string PageTitle,
    string Banner)
{
    public GlobalSearchPage CreatePage() => new(new GlobalSearchPickerOptions
    {
        Title = PageTitle,
        Kind = Kind,
        SelectionOptions = new SelectionOptions { SelectionType = SelectionType.None },
        IsFilterAvailable = _ => true,
        AllowAllKinds = Kind == GlobalSearchKind.Global
    });
}
