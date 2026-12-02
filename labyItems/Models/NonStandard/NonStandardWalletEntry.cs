using labyItems.Services;

namespace labyItems.Models.NonStandard;

public sealed record NonStandardWalletEntry(
    NonStandardEntityType EntityType,
    string Name,
    string DataJson,
    string Subtitle)
{
    public string Id { get; init; } = string.Empty;
    public string DocumentKey => EntityType == NonStandardEntityType.AppReference ? Id : Name;
    public bool HasPhoto { get; init; }
    public string? AssignedCharacterId { get; init; }
    public string? AssignedCharacterName { get; init; }
    public string OwnerAccountKey { get; init; } = string.Empty;
    public DateTimeOffset UpdatedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}
