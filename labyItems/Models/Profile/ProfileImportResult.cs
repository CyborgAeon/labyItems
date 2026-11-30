namespace labyItems.Models.Profile;

public sealed record ProfileImportResult(
    int CharactersAdded,
    int CharactersUpdated,
    int ItemsAdded,
    int PointsAppsImported,
    int Unchanged,
    IReadOnlyList<string> Failures)
{
    public string Summary
    {
        get
        {
            var text = $"Characters: {CharactersAdded} added, {CharactersUpdated} updated.\n"
                + $"Items: {ItemsAdded} added.\n"
                + $"Points apps: {PointsAppsImported} imported.\n"
                + $"Already up to date or skipped: {Unchanged}.";
            return Failures.Count == 0 ? text : text + "\n\nCould not import:\n" + string.Join("\n", Failures.Take(5));
        }
    }
}
