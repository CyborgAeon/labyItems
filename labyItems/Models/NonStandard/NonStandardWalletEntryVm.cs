namespace labyItems.Models.NonStandard;

public sealed class NonStandardWalletEntryVm
{
    public NonStandardWalletEntryVm(NonStandardWalletEntry entry)
    {
        Entry = entry;
    }

    public NonStandardWalletEntry Entry { get; }
    public string Name => Entry.Name;
    public string Subtitle => (Entry.Subtitle ?? string.Empty).Replace("â€¢", "•");
    public string AttachmentButtonText => IsReference ? "Open links & files" : "Links & files";
    public bool IsReference => Entry.EntityType == NonStandardEntityType.AppReference;
    public bool CanReview => !IsReference;
    public bool CanEdit => !IsReference && !IsCharacterView;
    public bool IsCharacterView { get; init; }
    public bool IsAssignedHere { get; init; }
    public bool ShowsAssignment => !string.IsNullOrWhiteSpace(AssignmentText);
    public string AssignmentText => IsAssignedHere
        ? "Assigned to this character"
        : string.IsNullOrWhiteSpace(Entry.AssignedCharacterName) ? string.Empty : $"Assigned to {Entry.AssignedCharacterName}";
    public bool CanAssign => IsCharacterView && !IsAssignedHere;
    public string AssignText => string.IsNullOrWhiteSpace(Entry.AssignedCharacterId) ? "Assign" : "Move here";
    public string UpdatedText => $"Updated {FormatRelativeTime(Entry.UpdatedAtUtc)}";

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
