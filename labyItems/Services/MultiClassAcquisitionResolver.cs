using System.Globalization;
using labyItems.Helpers;
using labyItems.Models.Characters;
using labyItems.Services.Specialisations;

namespace labyItems.Services;

public static class MultiClassAcquisitionResolver
{
    internal const string MasterScoutPurchaseId = "multi-class:master-scout:additional-skill-levels";
    private const string MasterScoutClass = "Master Scout";
    private const string ScoutSkillChoiceRef = "choice.standard-scout-skill.primary";
    private const string SelectedSkillKey = "selected-talent";
    private const int ScoutRankLimit = 12;
    private const int ScoutRankIncrement = 3;
    private static readonly AcquisitionPurchaseTerms MasterScoutTerms = new()
    {
        Cost = 70,
        MaxAvailable = "*",
        MinimumTable = 7,
        AvailableFromLevel = 6
    };

    public static async Task<ResolvedMultiClassAcquisitions> ResolveAsync(CharacterDraft draft)
    {
        if (draft.MultiClassLevels is not { Count: > 0 })
            return new([], [], new HashSet<AbilityDraft>());

        var session = LabyrintheSession.Shared;
        var version = session.Version;
        var inputs = await LoadInputsAsync().ConfigureAwait(false);
        session.RequireVersion(version);
        return Resolve(draft, inputs.Catalogue, inputs.Index, inputs.Classes, inputs.Races);
    }

    public static async Task<TalentPurchaseOffer?> GetAvailableMasterScoutPurchaseAsync(CharacterDraft draft)
    {
        if (!CanPurchaseScoutRanks(draft))
            return null;

        var session = LabyrintheSession.Shared;
        var version = session.Version;
        var inputs = await LoadInputsAsync().ConfigureAwait(false);
        session.RequireVersion(version);
        return GetScoutOffer(draft, inputs);
    }

    public static async Task<CharacterSpendEntry> PurchaseMasterScoutRanksAsync(CharacterDraft draft, string? skillKey)
    {
        var session = LabyrintheSession.Shared;
        var version = session.Version;
        var spendName = draft.SelectedSpendName;
        var inputs = await LoadInputsAsync().ConfigureAwait(false);
        CharacterSpendEntry? result = null;
        session.Publish(version, () =>
        {
            lock (draft.TalentPurchaseGate)
            {
                if (!string.Equals(spendName, draft.SelectedSpendName, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("The selected spend changed during this purchase.");

                var offer = GetScoutOffer(draft, inputs);
                var skill = offer?.TalentOptions.FirstOrDefault(option => option.Key.Equals(skillKey, StringComparison.OrdinalIgnoreCase));
                if (offer == null || skill == null)
                    throw new InvalidOperationException("Select an eligible owned Scout skill.");

                var spendService = new CharacterSpendService();
                var spend = spendService.GetOrCreateSelected(draft);
                result = new CharacterSpendEntry
                {
                    Type = CharacterSpendEntryType.TalentEnhancement,
                    Key = offer.Id,
                    Name = $"{offer.Label}: {skill.Label}",
                    Cost = offer.Terms.Cost,
                    ChoiceSelections = new(StringComparer.OrdinalIgnoreCase)
                    {
                        [SelectedSkillKey] = skill.Key,
                        ["acquisition-source"] = offer.Source
                    }
                };
                spendService.AddEntry(spend, result);
            }
        });
        return result!;
    }

    public static ResolvedMultiClassAcquisitions Resolve(
        CharacterDraft draft,
        MultiClassCatalog catalogue,
        SpecialisationIndex index,
        IReadOnlyDictionary<string, CharacterClassRecord> classes,
        IReadOnlyDictionary<string, PeopleRecord> races)
    {
        var abilities = new List<AbilityDraft>();
        var usage = new List<ResolvedAbilityUsage>();
        var availability = new AbilityAvailabilityService();
        var achievedTable = CharacterProgressionTables.GetHighestTableReached(draft.Points);
        var owned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var existingAbilities = (draft.Abilities ?? []).Where(ability => ability != null && !IsDerivedAbility(ability)).ToArray();
        var replaced = new HashSet<AbilityDraft>(ReferenceEqualityComparer.Instance);

        foreach (var ability in existingAbilities)
        {
            AddOwned(ability.AbilityKey);
            AddOwned(ability.Name);
        }

        foreach (var ability in draft.AdvancementAbilities ?? [])
            AddOwned(ability);

        foreach (var (key, acquiredLevel) in draft.MultiClassLevels ?? [])
        {
            var resolved = catalogue.MultiClasses.FirstOrDefault(entry =>
                entry.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
            if (resolved.Value is not { } definition)
                continue;

            var cap = definition.MaxLevel > 0 ? definition.MaxLevel : 6;
            var level = Math.Min(acquiredLevel, cap);
            var source = $"MultiClass:{resolved.Key}";
            var unlocked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var stage = 1; stage <= level; stage++)
            {
                if (!definition.Levels.TryGetValue(stage.ToString(CultureInfo.InvariantCulture), out var grants))
                    continue;

                foreach (var grant in grants)
                {
                    if (!HasPrerequisites(grant.PreReqs) || !availability.IsAvailable(grant.Rules, draft, classes, races))
                        continue;

                    var grantId = $"{source}::{stage}::{grant.AbilityRef}";
                    if (grant.Usage is { } policy)
                    {
                        usage.Add(new(resolved.Key, grant.AbilityRef, grant.Name, grant.Effect, policy));
                    }
                    else if (!string.IsNullOrWhiteSpace(grant.Name) && grant.ChoiceInstanceId == null)
                    {
                        var ability = SpecialisationDefinitionRepository.ResolveAbilityGrant(new AbilityDefinition
                        {
                            AbilityRef = grant.AbilityRef,
                            Name = grant.Name,
                            Type = grant.Type,
                            Effect = grant.Effect,
                            BattleboardNameOverride = grant.ShowEffectOnBattleboard ? grant.Effect : null,
                            Count = grant.Count,
                            Progression = grant.Progression,
                            Frequency = grant.Frequency,
                            Duration = grant.Duration
                        }, index.AbilityReferences);
                        Project(ability, stage, level, source, grantId);
                    }

                    AddOwned(grant.AbilityRef);
                    AddOwned(grant.Name);
                    foreach (var choice in grant.ChoiceSetRefs ?? [])
                        SelectOption(choice, grant, stage, level, source, resolved.Key, unlocked);
                }
            }
        }

        if (CanPurchaseScoutRanks(draft) && index.ChoiceSetTemplates.TryGetValue(ScoutSkillChoiceRef, out var standardSkills))
        {
            foreach (var purchase in ScoutPurchases(draft))
            {
                var target = purchase.ChoiceSelections?.GetValueOrDefault(SelectedSkillKey);
                var option = standardSkills.Options.FirstOrDefault(item => item.Key.Equals(target, StringComparison.OrdinalIgnoreCase));
                if (option?.Grants is [var skill])
                    IncreaseOwnedSkill(skill.Ability, ScoutRankIncrement, ScoutRankLimit);
            }
        }

        return new(abilities, usage, replaced);

        void Project(AbilityDefinition definition, int stage, int level, string source, string identity)
        {
            foreach (var ability in AbilityDraftBuilder.ParseAbility(
                         definition, stage, level, achievedTable: achievedTable))
            {
                ability.Source = source;
                ability.GrantInstanceId = identity;
                ability.GrantDuration = definition.Duration;
                ability.GrantSystemEffects = definition.SystemEffects?.ToList();
                abilities.Add(ability);
                AddOwned(ability.AbilityKey);
                AddOwned(ability.Name);
            }
        }

        void SelectOption(string choiceRef, MultiClassLevelAbility? owner, int unlockedAt, int level, string source,
            string classKey, HashSet<string> unlocked)
        {
            var storage = ChoiceStorageKey(classKey, choiceRef, owner?.ChoiceInstanceId);
            if (!unlocked.Add(storage) || !index.ChoiceSetTemplates.TryGetValue(choiceRef, out var set)
                || draft.MultiClassChoiceSelections?.TryGetValue(storage, out var selection) != true)
                return;

            var option = set.Options.FirstOrDefault(item =>
                item.Key.Equals(selection, StringComparison.OrdinalIgnoreCase)
                || item.Label.Equals(selection, StringComparison.OrdinalIgnoreCase));
            if (option == null)
                return;

            if (owner?.ChoiceSkillRankIncrease is > 0)
            {
                foreach (var skill in option.Grants)
                    IncreaseOwnedSkill(skill.Ability, owner.ChoiceSkillRankIncrease.Value, owner.ChoiceSkillRankMaximum ?? int.MaxValue);
                return;
            }

            if (owner?.DistinctChoiceOptions == true && HasOwnedChoiceGrant(option, owned))
                return;

            foreach (var grant in option.Grants)
            {
                if (grant.DynamicSelection != null || !HasPrerequisites(grant.Ability.PreReqs)
                    || grant.Table is int table && table > achievedTable)
                    continue;

                var acquiredAt = Math.Max(unlockedAt, grant.Level ?? unlockedAt);
                if (acquiredAt > level)
                    continue;

                var grantKey = grant.Id.Length > 0 ? grant.Id : grant.Ability.Key ?? grant.Ability.Name;
                var rankAcquiredAt = owner?.UseSourceLevelForChoiceRanks == true ? 1 : acquiredAt;
                Project(grant.Ability, rankAcquiredAt, level, source, $"{storage}::{option.Key}::{grantKey}");
                foreach (var nested in grant.Ability.ChoiceSetRefs ?? [])
                    SelectOption(nested, null, acquiredAt, level, source, classKey, unlocked);
            }
        }

        void IncreaseOwnedSkill(AbilityDefinition skill, int increment, int maximum)
        {
            var existing = FindOwnedSkill(skill, existingAbilities.Where(ability => !replaced.Contains(ability)).Concat(abilities));
            if (existing == null)
                return;

            var ranks = GetSkillLevels(existing);
            var effective = (int)Math.Min(maximum, (long)ranks + increment);
            if (effective <= ranks)
                return;

            var enhanced = existing.WithEffectiveSkillLevels(effective);
            var index = abilities.IndexOf(existing);
            if (index >= 0)
                abilities[index] = enhanced;
            else
            {
                replaced.Add(existing);
                abilities.Add(enhanced);
            }
        }

        void AddOwned(string? name)
        {
            var token = AbilityDefinitionLookupService.NormalizeKey(name);
            if (token.Length > 0)
                owned.Add(token);
        }

        bool HasPrerequisites(IEnumerable<string>? prerequisites)
            => prerequisites == null || prerequisites
                .Select(AbilityDefinitionLookupService.NormalizeKey)
                .Where(token => token.Length > 0)
                .All(owned.Contains);
    }

    private static async Task<ResolutionInputs> LoadInputsAsync()
    {
        var catalogue = MultiClassService.GetCatalogAsync();
        var choices = SpecialisationDefinitionRepository.GetIndexAsync();
        var classes = ClassService.GetAllAsync();
        var races = PeopleService.GetAllAsync();
        await Task.WhenAll(catalogue, choices, classes, races).ConfigureAwait(false);
        return new(catalogue.Result, choices.Result, classes.Result, races.Result);
    }

    private static TalentPurchaseOffer? GetScoutOffer(CharacterDraft draft, ResolutionInputs inputs)
    {
        if (!CanPurchaseScoutRanks(draft) || !inputs.Index.ChoiceSetTemplates.TryGetValue(ScoutSkillChoiceRef, out var skills))
            return null;

        var resolved = Resolve(draft, inputs.Catalogue, inputs.Index, inputs.Classes, inputs.Races);
        var owned = (draft.Abilities ?? []).Where(ability =>
            ability != null && !IsDerivedAbility(ability) && !resolved.ReplacedAbilities.Contains(ability))
            .Concat(resolved.Abilities).ToArray();
        var eligible = skills.Options.Where(option => option.Grants is [var grant]
            && FindOwnedSkill(grant.Ability, owned) is { } skill && GetSkillLevels(skill) < ScoutRankLimit).ToArray();
        return eligible.Length == 0 ? null
            : new TalentPurchaseOffer(MasterScoutPurchaseId, MasterScoutClass, "+3 Scout skill levels", null, MasterScoutTerms)
            {
                TalentOptions = eligible
            };
    }

    private static bool CanPurchaseScoutRanks(CharacterDraft draft)
        => draft.MultiClassLevels?.Any(entry => entry.Key.Equals(MasterScoutClass, StringComparison.OrdinalIgnoreCase)
            && MasterScoutTerms.AllowsPurchase(entry.Value, 0)) == true
            && CharacterProgressionTables.HasReachedTable(draft.Points, MasterScoutTerms.MinimumTable);

    private static IEnumerable<CharacterSpendEntry> ScoutPurchases(CharacterDraft draft)
    {
        var spend = draft.Spends?.GetValueOrDefault(draft.SelectedSpendName ?? string.Empty)
            ?? draft.Spends?.GetValueOrDefault(CharacterSpendService.DefaultSpendName);
        return (spend?.Entries ?? []).Where(entry => entry.Type == CharacterSpendEntryType.TalentEnhancement
            && entry.Key.Equals(MasterScoutPurchaseId, StringComparison.OrdinalIgnoreCase));
    }

    private static AbilityDraft? FindOwnedSkill(AbilityDefinition skill, IEnumerable<AbilityDraft> owned)
    {
        var key = AbilityDefinitionLookupService.NormalizeKey(skill.Key ?? skill.AbilityRef ?? skill.Name);
        var name = AbilityDefinitionLookupService.NormalizeKey(skill.Name);
        return owned.FirstOrDefault(ability => AbilityDefinitionLookupService.NormalizeKey(ability.AbilityKey) == key
            || AbilityDefinitionLookupService.NormalizeKey(ability.Name) == name);
    }

    private static int GetSkillLevels(AbilityDraft ability)
        => AbilityQuantityResolver.GetEffectiveLevels(ability.ApplicableLevel ?? 8, ability.LevelGained ?? 1);

    internal static bool HasOwnedChoiceGrant(ChoiceOption option, IReadOnlySet<string> owned)
        => option.Grants.Any(grant =>
            owned.Contains(AbilityDefinitionLookupService.NormalizeKey(grant.Ability.Key ?? grant.Ability.AbilityRef))
            || owned.Contains(AbilityDefinitionLookupService.NormalizeKey(grant.Ability.Name)));

    private sealed record ResolutionInputs(
        MultiClassCatalog Catalogue,
        SpecialisationIndex Index,
        IReadOnlyDictionary<string, CharacterClassRecord> Classes,
        IReadOnlyDictionary<string, PeopleRecord> Races);

    public static string ChoiceStorageKey(string classKey, string choiceSetRef, string? instanceId)
        => $"{classKey.Trim()}::{(string.IsNullOrWhiteSpace(instanceId) ? choiceSetRef : instanceId).Trim()}";

    public static bool IsDerivedAbility(AbilityDraft ability)
        => ability.GrantInstanceId != null && ability.Source?.StartsWith("MultiClass:", StringComparison.OrdinalIgnoreCase) == true;
}
