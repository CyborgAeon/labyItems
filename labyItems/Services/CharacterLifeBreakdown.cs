using labyItems.Models.Characters;

namespace labyItems.Services;

public static class CharacterLifeBreakdown
{
    public static IReadOnlyList<LifeBreakdownRow> Build(
        IReadOnlyList<LifeScalePoint> levels, IEnumerable<AbilityDraft> abilities,
        LifeScalePoint? baseLifeOverride = null)
    {
        var rows = new List<LifeBreakdownRow>();
        var body = 0;
        var loc = 0;
        foreach (var (point, index) in levels.Take(8).Select((point, index) => (point, index)))
        {
            rows.Add(new LifeBreakdownRow
            {
                Source = $"Level {index + 1}",
                Amount = $"{point.Body - body}/{point.Loc - loc}",
                RunningTotal = $"{point.Body}/{point.Loc}"
            });
            body = point.Body;
            loc = point.Loc;
        }

        if (baseLifeOverride is { } replacement)
        {
            rows.Add(new LifeBreakdownRow
            {
                Source = "Multirace",
                Name = "Base life replacement",
                Amount = $"{replacement.Body - body}/{replacement.Loc - loc}",
                RunningTotal = $"{replacement.Body}/{replacement.Loc}"
            });
            body = replacement.Body;
            loc = replacement.Loc;
        }

        var contributions = (abilities ?? Enumerable.Empty<AbilityDraft>())
            .Where(ability => ability?.AbilityType == AbilityType.Life && !ability.IsActivatedGrant)
            .Select(ability => (Ability: ability, Amount: BattleboardLifeCalculator.GetLifeAmount(ability),
                Source: BattleboardLifeCalculator.GetLifeSource(ability.Source)))
            .Where(entry => entry.Amount.HasValue)
            .ToList();
        var best = contributions.Where(entry => entry.Source != "tables")
            .GroupBy(entry => entry.Source, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.OrderByDescending(entry => entry.Amount!.Value.Tblp)
                .ThenByDescending(entry => entry.Amount!.Value.Loc).First().Ability, StringComparer.OrdinalIgnoreCase);
        var applied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in contributions)
        {
            var use = entry.Source == "tables" || (ReferenceEquals(best[entry.Source], entry.Ability) && applied.Add(entry.Source));
            var amount = entry.Amount!.Value;
            if (use)
            {
                body += amount.Tblp;
                loc += amount.Loc;
            }
            rows.Add(new LifeBreakdownRow
            {
                Source = char.ToUpperInvariant(entry.Source[0]) + entry.Source[1..],
                Name = entry.Ability.Name,
                Amount = use ? $"{amount.Tblp}/{amount.Loc}" : "0/0",
                RunningTotal = $"{body}/{loc}",
                IsSuppressed = !use
            });
        }
        return rows;
    }
}
