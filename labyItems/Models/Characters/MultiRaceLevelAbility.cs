namespace labyItems.Models.Characters;

public sealed class MultiRaceLevelAbility : MultiPathLevelAbility
{
    public string? RequiredChoiceSetRef { get; set; }
    public string? RequiredOptionKey { get; set; }
    public AbilityUsagePolicy? Usage { get; set; }
    public int? RacialInnateLevel { get; set; }
}
