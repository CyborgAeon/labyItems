using labyItems.Helpers;

namespace labyItems.Models.ViewModels;

public sealed class GuildReviewSummaryRowVm
{
    public GuildReviewSummaryRowVm(
        string guildName,
        string guildType,
        bool hasChoices,
        bool hasMissingChoices,
        string statusText,
        bool isActive = true)
    {
        IsActive = isActive;
        GuildName = (guildName ?? string.Empty).Trim();
        GuildType = (guildType ?? string.Empty).Trim();
        HasChoices = hasChoices;
        HasMissingChoices = hasMissingChoices;
        StatusText = (statusText ?? string.Empty).Trim();
    }

    public string GuildName { get; }
    public string GuildType { get; }
    public bool IsActive { get; }
    public string ActivityText => IsActive ? "Active" : "Inactive";
    public string ActivityGlyph => IsActive ? FontAwesomeGlyphs.CheckboxChecked : FontAwesomeGlyphs.CheckboxUnchecked;
    public string ActivityActionText => IsActive ? "Deactivate guild for this spend" : "Activate guild for this spend";
    public bool HasChoices { get; }
    public string ReviewSubtitle => GuildType.Length > 0 ? $"{GuildType} · {StatusText}" : StatusText;
    public bool HasMissingChoices { get; }
    public string StatusText { get; }
    public bool HasStatusText => StatusText.Length > 0;
    public string RowBackgroundColor => HasMissingChoices ? "#FFF8E1" : "Transparent";
    public string StatusTextColor => HasMissingChoices ? "#D97706" : "#15803D";
}
