using labyItems.Models.Rules;

namespace labyItems.Services;

internal static class MiracleAllocationScope
{
    // Words From Above, printed p. 86 and Appendix II pp. 116–125. The handbook
    // trees include standard Universal miracles whose catalogue sphere omits the tree.
    private static readonly Dictionary<string, (string Sphere, string[] StandardTree)> Scopes = new(StringComparer.Ordinal)
    {
        ["Benediction Tree or Sphere miracles"] = ("Benediction",
            ["Temporary Bless", "Bless", "Befriend Spirit", "Remove Fear and Paralysis", "Spiritual Freedom"]),
        ["Causing Tree or Sphere miracles"] = ("Causing",
            ["Cause Minor Wound", "Cause Wound", "Cause Serious Wounds", "Cause Disease", "Cause Grievous Wounds", "Suspend Life", "Touch of Death"]),
        ["Communication Tree or Sphere miracles"] = ("Communication",
            ["Detect Spirit's Nature", "Spirit of Seeing", "Spirit of Seeing and Hearing", "Talk to Spirit", "Detect Lie", "Communication", "Conceal Lie", "Reveal Truth", "Greater Communication"]),
        ["Control Undead Tree miracles"] = ("",
            ["Control Zombie", "Control Skeleton", "Control Ghoul", "Control Mummy", "Control Wraith", "Control Wight"]),
        ["Dismissal Tree or Sphere miracles"] = ("Dismissal",
            ["Dismiss Zombie", "Dismiss Skeleton", "Dismiss Ghoul", "Dismiss Mummy", "Dismiss Wraith", "Dismiss Wight", "Dismiss Vampire"]),
        ["Dominion Tree or Sphere miracles"] = ("Dominion",
            ["Temporary Curse", "Curse", "Cause Fear", "Beguile Spirit", "Spiritual Mastery"]),
        ["Force Tree or Sphere miracles"] = ("Force",
            ["Halt", "Stasis", "Spirit Bolt", "Voice of Power", "Remove Voice of Power"]),
        ["Necromancy Tree or Sphere miracles"] = ("Necromancy",
            ["Animate Zombie", "Animate Skeleton", "Create Ghoul", "Create Mummy", "Summon Wraith", "Summon Wight", "Summon Vampire"]),
        ["Warding Tree or Sphere miracles"] = ("Warding",
            ["Protection from Spirits", "Spirit Shield", "Rune of Power", "Minor Ward of Power", "Spiritual Invisibility", "Major Ward of Power"])
    };

    public static bool Supports(string scope) => Scopes.ContainsKey(scope);

    public static bool Includes(string scope, DynamicPowerOption power)
    {
        if (power.Kind != RuleCatalogueKind.Miracle || !Scopes.TryGetValue(scope, out var membership))
            return false;

        if (!power.IsAdvanced && membership.StandardTree.Contains(power.Name, StringComparer.OrdinalIgnoreCase))
            return true;
        if (membership.Sphere.Length == 0)
            return false;

        return power.Sphere.Split('/', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(segment => segment.Trim('(', ')', ' '))
            .Any(segment =>
            {
                var name = segment.StartsWith("Major ", StringComparison.OrdinalIgnoreCase)
                    || segment.StartsWith("Minor ", StringComparison.OrdinalIgnoreCase) ? segment[6..].Trim('(', ')', ' ') : segment;
                return name.Equals(membership.Sphere, StringComparison.OrdinalIgnoreCase)
                    || name.Equals(membership.Sphere + "s", StringComparison.OrdinalIgnoreCase);
            });
    }
}
