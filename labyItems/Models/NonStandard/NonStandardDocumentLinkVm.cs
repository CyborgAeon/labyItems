namespace labyItems.Models.NonStandard;

public sealed class NonStandardDocumentLinkVm
{
    public NonStandardDocumentLinkVm(NonStandardDocumentLink document)
    {
        Document = document;
    }

    public NonStandardDocumentLink Document { get; }
    public string DisplayName => Document.DisplayName;
    public string FilePath => Document.FilePath;
    public string MetaText => $"{Document.FileKind} • Updated {FormatRelativeTime(Document.UpdatedAtUtc)}";

    private static string FormatRelativeTime(DateTimeOffset timestamp)
    {
        var span = DateTimeOffset.UtcNow - timestamp;
        if (span.TotalDays >= 2)
            return $"{Math.Floor(span.TotalDays)}d ago";
        if (span.TotalDays >= 1)
            return "1d ago";
        if (span.TotalHours >= 2)
            return $"{Math.Floor(span.TotalHours)}h ago";
        if (span.TotalHours >= 1)
            return "1h ago";
        if (span.TotalMinutes >= 2)
            return $"{Math.Floor(span.TotalMinutes)}m ago";
        return "just now";
    }
}
