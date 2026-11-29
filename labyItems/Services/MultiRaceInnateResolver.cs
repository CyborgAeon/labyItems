using labyItems.Helpers;
using labyItems.Models.Characters;
using labyItems.Services.Specialisations;

namespace labyItems.Services;

public static class MultiRaceInnateResolver
{
    private const string FullElf = "Full Elf";
    private const string FullElfInnatePurchase = "8|elven-innates-of-race-2";
    private const string DoubleElvenInnatesPurchase = "1|double-elven-innates";

    public static async Task<IReadOnlyList<InnateAbilityDraft>> ResolveAsync(CharacterDraft draft)
    {
        if (draft.MultiRaceLevel <= 0 || string.IsNullOrWhiteSpace(draft.MultiRaceKey))
            return [];

        var session = LabyrintheSession.Shared;
        var version = session.Version;
        var catalog = await MultiRaceService.GetCatalogAsync().ConfigureAwait(false);
        session.RequireVersion(version);
        if (!catalog.MultiRaces.TryGetValue(draft.MultiRaceKey, out var definition))
            return [];

        var level = Math.Min(draft.MultiRaceLevel, definition.MaxLevel > 0 ? definition.MaxLevel : 6);
        var index = await SpecialisationDefinitionRepository.GetIndexAsync().ConfigureAwait(false);
        session.RequireVersion(version);
        var selections = draft.MultiRaceChoiceSelections ?? [];
        var hasGolemPowerPrerequisite = string.Equals(draft.MultiRaceKey, "Golem", StringComparison.OrdinalIgnoreCase)
            && selections.TryGetValue(GolemConstructEligibility.ChoiceSet, out var construct)
            && GolemConstructEligibility.HasPowerPrerequisite(draft, construct);
        var active = new List<(MultiRaceLevelAbility Grant, int Stage)>();
        var choiceSets = MultiRaceChoiceProgression.Resolve(definition, level, selections, index.ChoiceSetTemplates,
            (grant, stage) => active.Add((grant, stage)));
        var result = new List<InnateAbilityDraft>();
        var racialProjection = active.LastOrDefault(entry => entry.Grant.RacialInnateLevel.HasValue).Grant;
        var racialChoiceRefs = new HashSet<string>(racialProjection?.ChoiceSetRefs ?? [], StringComparer.OrdinalIgnoreCase);

        foreach (var (grant, stage) in active)
        {
            if (!grant.Type.Equals("Innate", StringComparison.OrdinalIgnoreCase)
                || grant.PreReqs is { Count: > 0 } && !hasGolemPowerPrerequisite)
                continue;

            var ability = SpecialisationDefinitionRepository.ResolveAbilityGrant(new AbilityDefinition
            {
                AbilityRef = grant.AbilityRef,
                Name = grant.Name,
                Type = grant.Type,
                Effect = grant.Effect,
                Count = grant.Count,
                Progression = grant.Progression
            }, index.AbilityReferences);
            AddAbility(result, ability, stage, level);
        }

        foreach (var (reference, stage) in choiceSets)
        {
            if (!selections.TryGetValue(reference, out var key)
                || !index.ChoiceSetTemplates.TryGetValue(reference, out var choices)
                || ElderFeyTalentEligibility.AppliesTo(choices))
                continue;

            var option = choices.Options.FirstOrDefault(candidate =>
                string.Equals(candidate.Key, key, StringComparison.OrdinalIgnoreCase)
                || string.Equals(candidate.Label, key, StringComparison.OrdinalIgnoreCase));
            if (option == null)
                continue;

            if (racialChoiceRefs.Contains(reference))
            {
                var racialLevel = racialProjection!.RacialInnateLevel.GetValueOrDefault();
                result.AddRange(ResolveRacialInnates(option, racialLevel > 0 ? racialLevel : level));
                continue;
            }

            foreach (var grant in option.Grants)
            {
                var ability = grant.Ability;
                if (grant.DynamicSelection is { } selection)
                {
                    var id = MultiRaceAcquisitionKey.ForGrant(draft.MultiRaceKey, reference, option.Key, grant);
                    var power = await DynamicPowerChoiceResolver.ResolveSelectedAsync(
                        selection, draft.MultiRaceSelectedPowers?.GetValueOrDefault(id), draft).ConfigureAwait(false);
                    session.RequireVersion(version);
                    if (power == null)
                        continue;
                    ability = DynamicPowerChoiceResolver.Materialize(grant, power);
                }
                AddAbility(result, ability, Math.Max(stage, grant.Level ?? stage), level);
            }
        }

        return result;
    }

    public static IReadOnlyList<InnateAbilityDraft> ResolveRacialInnates(ChoiceOption option, int level)
    {
        var result = new List<InnateAbilityDraft>();
        foreach (var grant in option.Grants)
        {
            if (!grant.Ability.Type.Equals("Innate", StringComparison.OrdinalIgnoreCase))
                continue;

            foreach (var ability in AbilityDraftBuilder.ParseAbility(grant.Ability, grant.Level, level))
                Add(result, ability.Name, AbilityDraftBuilder.ResolveInnateRank(ability));
        }

        return result;
    }

    internal static async Task<IReadOnlyList<AbilityDraft>> ResolveFullElfAbilitiesAsync(CharacterDraft draft)
    {
        var race = AbilityDefinitionLookupService.NormalizeKey(draft.Race);
        if (race is not ("halfelf" or "halfdrave"))
            return [];

        var level = string.Equals(draft.MultiRaceKey, FullElf, StringComparison.OrdinalIgnoreCase)
            ? Math.Clamp(draft.MultiRaceLevel, 0, 6)
            : 0;
        var purchased = HasPurchasedFullElfInnates(draft);
        if (level < 2 && !purchased)
            return [];

        var subtypeKey = ResolveOriginalElfSubtype(draft);
        if (subtypeKey == null)
            return [];

        var session = LabyrintheSession.Shared;
        var version = session.Version;
        var catalogue = await MultiRaceService.GetCatalogAsync().ConfigureAwait(false);
        var index = await SpecialisationDefinitionRepository.GetIndexAsync().ConfigureAwait(false);
        session.RequireVersion(version);
        var result = new List<AbilityDraft>();
        var complete = level >= 6;
        var purchasedDouble = complete && !purchased
            && draft.AdvancementAbilities?.Any(key => MatchesPurchase(key, DoubleElvenInnatesPurchase, "Double Elven Innates")) == true;
        if (complete && index.AbilityReferences.TryGetValue("ability.spiritless", out var spiritless))
            AddGrant(spiritless, 6, level, "progression");

        if (!catalogue.MultiRaces.TryGetValue(FullElf, out var definition)
            || definition.RacialProgressionRef is not { } reference
            || !index.ChoiceSetTemplates.TryGetValue(reference, out var choices))
            return result;

        var option = choices.Options.FirstOrDefault(candidate =>
            string.Equals(candidate.Key, subtypeKey, StringComparison.OrdinalIgnoreCase));
        if (option == null)
            return result;

        const int fullRacialLevel = 8;
        var racialLevel = complete ? definition.InnateLevelOverride ?? fullRacialLevel : level;
        foreach (var grant in option.Grants)
        {
            var type = grant.Ability.Type;
            var isInnate = type.Equals("Innate", StringComparison.OrdinalIgnoreCase);
            if (isInnate && (purchased || purchasedDouble))
            {
                // The existing table purchase supplies one full Elf pool until the multirace is complete.
                AddGrant(grant.Ability, grant.Level, fullRacialLevel, "purchased");
                if (!complete)
                    continue;
            }

            if (level >= 2 && (complete || isInnate
                || type.Equals("Immunity", StringComparison.OrdinalIgnoreCase)))
                AddGrant(grant.Ability, grant.Level, racialLevel, "progression");
        }

        return result;

        void AddGrant(AbilityDefinition definition, int? unlockLevel, int achievedLevel, string acquisition)
        {
            foreach (var ability in AbilityDraftBuilder.ParseAbility(definition, unlockLevel, achievedLevel))
            {
                ability.Source = "MultiRace:Full Elf";
                ability.GrantInstanceId = $"full-elf::{subtypeKey}::{acquisition}::{definition.Key ?? definition.Name}";
                ability.GrantDuration = definition.Duration;
                ability.GrantSystemEffects = definition.SystemEffects?.ToList();
                if (purchasedDouble && ability.AbilityType == AbilityType.Dac && ability.Count is int racialDac)
                    ability.Count = racialDac * 2;

                result.Add(ability);
            }
        }
    }

    internal static bool IsCompletedFullElf(CharacterDraft? draft)
        => draft is { MultiRaceLevel: >= 6 }
            && string.Equals(draft.MultiRaceKey, FullElf, StringComparison.OrdinalIgnoreCase)
            && AbilityDefinitionLookupService.NormalizeKey(draft.Race) is "halfelf" or "halfdrave"
            && ResolveOriginalElfSubtype(draft) != null;

    internal static bool HasPurchasedFullElfInnates(CharacterDraft? draft)
        => draft != null
            && AbilityDefinitionLookupService.NormalizeKey(draft.Race) is "halfelf" or "halfdrave"
            && CharacterProgressionTables.HasReachedTable(draft.Points, 8)
            && ResolveOriginalElfSubtype(draft) != null
            && draft.AdvancementAbilities?.Any(key => MatchesPurchase(key, FullElfInnatePurchase, "Elven innates of race")) == true;

    internal static bool IsSpiritPowerPool(string? name)
        => name?.Contains("Spirit", StringComparison.OrdinalIgnoreCase) == true;

    private static string? ResolveOriginalElfSubtype(CharacterDraft draft)
    {
        var subtype = string.IsNullOrWhiteSpace(draft.RaceSubtypeValue) ? draft.RaceSubtype : draft.RaceSubtypeValue;
        var key = AbilityDefinitionLookupService.NormalizeKey(subtype);
        return key is "drowe" or "winter" or "autumn" or "spring" or "summer" ? null : key;
    }

    private static bool MatchesPurchase(string? key, string canonicalKey, string legacyName)
        => string.Equals(key?.Trim(), canonicalKey, StringComparison.OrdinalIgnoreCase)
            || string.Equals(key?.Trim(), legacyName, StringComparison.OrdinalIgnoreCase);

    private static void AddAbility(List<InnateAbilityDraft> result, AbilityDefinition ability, int stage, int level)
    {
        if (!ability.Type.Equals("Innate", StringComparison.OrdinalIgnoreCase))
            return;

        foreach (var parsed in AbilityDraftBuilder.ParseAbility(ability, stage, level))
            Add(result, parsed.BattleboardNameOverride ?? parsed.Name, AbilityDraftBuilder.ResolveInnateRank(parsed));
    }

    private static void Add(List<InnateAbilityDraft> result, string name, int rank)
    {
        if (rank > 0 && !string.IsNullOrWhiteSpace(name))
            result.Add(new InnateAbilityDraft { Name = name, Rank = rank });
    }
}
