using labyItems.Controls;

namespace labyItems.Models.Items;

public sealed record StickyFooterContent(
    IReadOnlyList<ContributionRow> Rows,
    bool HasRows,
    string EmptyMessage);
