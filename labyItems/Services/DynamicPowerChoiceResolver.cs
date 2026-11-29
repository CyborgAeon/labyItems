using labyItems.Models.Characters;
using labyItems.Models.Rules;
using labyItems.Services.Specialisations;

namespace labyItems.Services;

public static class DynamicPowerChoiceResolver
{
    public static async Task<IReadOnlyList<DynamicPowerOption>> GetOptionsAsync(
        DynamicPowerSelection selection, CharacterDraft? character = null)
    {
        if (selection.Catalogue == RuleCatalogueKind.SystemRule)
            return GetCustomisations(selection, character);

        var powers = await ReferenceCatalogueDataSynchronizer.GetPackagedPowersAsync(selection.Catalogue).ConfigureAwait(false);
        var ownColours = GetOwnColours(selection, character);
        return powers.Where(power => IsEligible(selection, power, character, ownColours)).ToArray();
    }

    public static async Task<DynamicPowerOption?> ResolveSelectedAsync(
        DynamicPowerSelection selection, string? selectedPowerId, CharacterDraft? character = null)
    {
        if (selection.Catalogue == RuleCatalogueKind.SystemRule)
        {
            var options = GetCustomisations(selection, character);
            if (selection.StrategyId == "OpposingFear:0" && options.Count == 1)
                return options[0];

            return options.FirstOrDefault(option => option.Id.Equals(selectedPowerId, StringComparison.OrdinalIgnoreCase));
        }

        if (string.IsNullOrWhiteSpace(selectedPowerId))
            return null;

        var powers = await ReferenceCatalogueDataSynchronizer.GetPackagedPowersAsync(selection.Catalogue).ConfigureAwait(false);
        var match = powers.FirstOrDefault(power => power.Id.Equals(selectedPowerId.Trim(), StringComparison.OrdinalIgnoreCase));
        return match != null && IsEligible(selection, match, character) ? match : null;
    }

    private static readonly IReadOnlyList<DynamicPowerOption> HandbookUndead = Array.AsReadOnly(
        new[] { "Zombie", "Skeleton", "Ghoul", "Mummy", "Wraith", "Wight", "Vampire" }
            .Select(name => Customisation("undead", name)).ToArray());
    private static readonly DynamicPowerOption Good = Customisation("fear", "Good");
    private static readonly DynamicPowerOption Evil = Customisation("fear", "Evil");

    private static IReadOnlyList<DynamicPowerOption> GetCustomisations(
        DynamicPowerSelection selection, CharacterDraft? character)
        => selection.StrategyId switch
        {
            "UndeadDiscern:0" => HandbookUndead,
            "OpposingFear:0" => character?.Alignment?.Moral switch
            {
                MoralAxis.Good => [Evil],
                MoralAxis.Evil => [Good],
                MoralAxis.Neutral => [Good, Evil],
                _ => []
            },
            _ => []
        };

    private static DynamicPowerOption Customisation(string scope, string name)
        => new($"{scope}:{name.ToLowerInvariant()}", name, 0, RuleCatalogueKind.SystemRule,
            null, null, string.Empty, string.Empty, string.Empty, false, []);

    public static AbilityDefinition Materialize(AbilityGrant grant, DynamicPowerOption selected)
        => new()
        {
            Key = selected.Kind == RuleCatalogueKind.SystemRule ? grant.Ability.Key : selected.Id,
            AbilityRef = selected.Kind == RuleCatalogueKind.SystemRule
                ? grant.Ability.AbilityRef ?? grant.Ability.Key
                : selected.Id,
            Name = selected.Kind == RuleCatalogueKind.SystemRule
                ? $"{grant.Ability.Name} ({selected.Name})"
                : selected.Name,
            Type = string.IsNullOrWhiteSpace(grant.Ability.Type) ? "Innate" : grant.Ability.Type,
            GrantId = grant.Ability.GrantId,
            GrantType = grant.Ability.GrantType,
            BattleboardNameOverride = grant.Ability.BattleboardNameOverride,
            Effect = string.IsNullOrWhiteSpace(grant.Ability.Effect) ? selected.Effect : grant.Ability.Effect,
            Source = grant.Ability.Source ?? selected.Source,
            Count = grant.Ability.Count,
            Progression = grant.Ability.Progression,
            Amount = grant.Ability.Amount,
            Frequency = grant.Ability.Frequency,
            Duration = grant.Ability.Duration,
            SystemEffects = grant.Ability.SystemEffects,
            PreReqs = grant.Ability.PreReqs,
            RuleReferences = grant.Ability.RuleReferences
        };

    public static bool IsEligible(DynamicPowerSelection selection, DynamicPowerOption option, CharacterDraft? character = null)
        => IsEligible(selection, option, character, GetOwnColours(selection, character));

    private static bool IsEligible(
        DynamicPowerSelection selection, DynamicPowerOption option, CharacterDraft? character, IReadOnlyList<string> ownColours)
    {
        if (selection.Catalogue != option.Kind || !selection.MatchesLevel(option.Level))
        {
            return false;
        }

        return selection.Rules.All(rule => rule.IsValid && HasKnownFields(rule.Field))
            && ResolveCharacterRestrictions(selection, option, character)
            && RuleTreeEvaluator.Evaluate(selection.Rules, ResolveField);

        IEnumerable<string> ResolveField(string field) => Normalize(field) switch
        {
            "colour" or "color" or "manacolour" => [option.Colour],
            "alignment" => [option.Alignment],
            "sphere" => [option.Sphere],
            "field" or "fields" or "evocationfield" => option.Fields,
            "isadvanced" => [option.IsAdvanced.ToString()],
            "isstandard" or "ishandbook" or "isbasic" => [(!option.IsAdvanced).ToString()],
            "iscantrip" => [(option.Kind == RuleCatalogueKind.Spell && option.Level == 0).ToString()],
            "ownalignment" => [MatchesAlignment(option.Alignment, character?.Alignment).ToString()],
            "owncolour" => [ownColours.Contains(option.Colour, StringComparer.OrdinalIgnoreCase).ToString()],
            _ => []
        };
    }

    private static bool HasKnownFields(string field)
        => SplitFields(field).All(value => Normalize(value) is "colour" or "color" or "manacolour" or "alignment" or "sphere"
                or "field" or "fields" or "evocationfield" or "isadvanced" or "isstandard" or "ishandbook"
                or "isbasic" or "iscantrip" or "ownalignment" or "owncolour");

    private static bool MatchesAlignment(string alignment, Alignment? character)
        => character is { } value
            && MatchesAlignment(alignment, value.Moral);

    private static bool MatchesAlignment(string alignment, MoralAxis moral)
        => alignment.Equals(moral.ToString(), StringComparison.OrdinalIgnoreCase)
            || moral == MoralAxis.Good && alignment.Equals("Goodly", StringComparison.OrdinalIgnoreCase);

    private static IReadOnlyList<string> GetOwnColours(DynamicPowerSelection selection, CharacterDraft? character)
        => character != null && selection.Rules.Any(rule => SplitFields(rule.Field).Any(field => Normalize(field) == "owncolour"))
            ? AbilityAvailabilityService.ResolveManaColours(character)
            : [];

    private static bool ResolveCharacterRestrictions(DynamicPowerSelection selection, DynamicPowerOption option, CharacterDraft? character)
    {
        if (!selection.RestrictToPath || character?.Path is not { IsActive: true } path)
            return true;

        return option.Kind switch
        {
            RuleCatalogueKind.Spell => path.Colour is { } colour
                && colour.ToString().Equals(option.Colour, StringComparison.OrdinalIgnoreCase),
            RuleCatalogueKind.Miracle => path.Alignment is { } alignment
                && MatchesAlignment(option.Alignment, alignment),
            _ => true
        };
    }

    private static string[] SplitFields(string field)
        => field.Split(['|', ',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string Normalize(string value)
        => new(value.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
}
