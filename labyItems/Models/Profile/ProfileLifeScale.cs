using labyItems.Services;

namespace labyItems.Models.Profile;

public sealed record ProfileLifeScale(string Race, string Class, List<LifeScalePoint> Points);
