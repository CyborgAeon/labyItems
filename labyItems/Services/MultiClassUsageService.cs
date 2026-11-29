using labyItems.Models.Characters;

namespace labyItems.Services;

public static class MultiClassUsageService
{
    public static async Task<IReadOnlyList<ResolvedAbilityUsage>> ResolveAsync(CharacterDraft draft)
        => (await BattleboardInnateCalculator.ResolveAcquisitionsAsync(draft, []).ConfigureAwait(false)).IntervalAbilities;
}
