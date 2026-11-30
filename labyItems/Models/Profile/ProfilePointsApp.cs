using labyItems.Models.NonStandard;

namespace labyItems.Models.Profile;

public sealed class ProfilePointsApp
{
    public NonStandardEntityType EntityType { get; set; }
    public string Name { get; set; } = string.Empty;
    public string DataJson { get; set; } = "{}";
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public List<ProfileLifeScale> LifeScales { get; set; } = [];
}
