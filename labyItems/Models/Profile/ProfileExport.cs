namespace labyItems.Models.Profile;

/// <summary>Portable copy of one member's saved data. Not encrypted; the owner chooses where it is stored.</summary>
public sealed class ProfileExport
{
    public string Format { get; set; } = string.Empty;
    public int Version { get; set; }
    public string AccountKey { get; set; } = string.Empty;
    public DateTimeOffset ExportedUtc { get; set; }
    public List<Dictionary<string, object?>> Characters { get; set; } = [];
    public List<Dictionary<string, object?>> Items { get; set; } = [];
    public List<ProfilePointsApp> PointsApps { get; set; } = [];
}
