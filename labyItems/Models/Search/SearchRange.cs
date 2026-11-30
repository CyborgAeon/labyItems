using System.Globalization;

namespace labyItems.Models.Search;

internal readonly record struct SearchRange(int Minimum, int Maximum)
{
    public bool Contains(int value) => value >= Minimum && value <= Maximum;

    public static bool TryParse(string token, out SearchRange range)
    {
        range = default;
        var parts = token.Split("..", StringSplitOptions.None);
        if (parts.Length != 2
            || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var min)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var max)
            || min > max)
            return false;

        range = new(min, max);
        return true;
    }

    public override string ToString() => FormattableString.Invariant($"{Minimum}..{Maximum}");
}
