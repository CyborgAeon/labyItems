using labyItems.Models.Rules;

namespace labyItems.Models.Characters;

public sealed class MultiClassLevelAbility : MultiPathLevelAbility
{
    public AbilityUsagePolicy? Usage { get; set; }
    public string? Frequency { get; set; }
    public string? Duration { get; set; }
    public bool ShowEffectOnBattleboard { get; set; }
    public string? ChoiceInstanceId { get; set; }
    public bool UseSourceLevelForChoiceRanks { get; set; }
    public bool DistinctChoiceOptions { get; set; }
    public int? ChoiceSkillRankIncrease { get; set; }
    public int? ChoiceSkillRankMaximum { get; set; }
    public List<RuleClause>? Rules { get; set; }
}
