using labyItems.Helpers;
using labyItems.Models.Characters;
using labyItems.Services.Specialisations;

namespace labyItems.Services;

public static class MultiRaceTalentResolver
{
    private const string SelectedPower = "selected-power";
    private const string AcquisitionSource = "acquisition-source";
    private const string SelectedTalent = "selected-talent";
    private const string SecondMinor = "::second-minor";
    private const string SecondMajor = "::second-major";

    public static async Task<IReadOnlyList<TalentPurchaseOffer>> GetAvailablePurchasesAsync(CharacterDraft draft)
    {
        var directOffers = await LoadDirectOffersAsync(draft).ConfigureAwait(false);
        var choices = await LoadTalentChoicesAsync(draft).ConfigureAwait(false);
        var quantities = Purchases(draft).ToLookup(entry => entry.Key, StringComparer.OrdinalIgnoreCase);
        var completedDirect = GetActiveDirectPurchases(draft, directOffers, quantities);
        var offers = directOffers.Where(offer => offer.RequiredEntitlementId == null
            || completedDirect.ContainsKey(offer.RequiredEntitlementId)).ToList();
        if (choices.Count > 0)
        {
            var eligibility = await ElderFeyTalentEligibility.ResolveAsync(draft).ConfigureAwait(false);
            choices = GetEligibleOriginalChoices(choices, eligibility);
            var talents = await ResolveTalentsAsync(draft, choices, eligibility).ConfigureAwait(false);
            offers.AddRange(talents.Select(CreateOffer).OfType<TalentPurchaseOffer>());
            offers.AddRange(GetAdditionalTalentOffers(draft.MultiRaceKey, choices, quantities, eligibility));
        }
        return offers.Where(offer => IsPurchaseAvailable(draft, offer.Terms, quantities[offer.Id].Count())).ToArray();
    }

    public static async Task<CharacterSpendEntry> PurchaseAsync(CharacterDraft draft, string entitlementId, string? powerId, string? talentOptionKey = null)
    {
        var session = LabyrintheSession.Shared;
        var version = session.Version;
        var spendName = draft.SelectedSpendName;
        var offers = await GetAvailablePurchasesAsync(draft).ConfigureAwait(false);
        var offer = offers.FirstOrDefault(item => item.Id.Equals(entitlementId, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("This talent purchase is no longer available.");
        var talentOption = offer.TalentOptions.FirstOrDefault(option =>
            string.Equals(option.Key, talentOptionKey, StringComparison.OrdinalIgnoreCase));
        if (offer.Grant == null && talentOption == null)
            throw new InvalidOperationException("Select an eligible talent for this purchase.");

        var dynamicSelection = offer.Grant?.DynamicSelection
            ?? talentOption?.Grants.Select(grant => grant.DynamicSelection).OfType<labyItems.Models.Rules.DynamicPowerSelection>().SingleOrDefault();
        var selected = dynamicSelection == null
            ? null
            : await DynamicPowerChoiceResolver.ResolveSelectedAsync(dynamicSelection, powerId, draft).ConfigureAwait(false);
        if (dynamicSelection != null && selected == null)
            throw new InvalidOperationException("Select an eligible power for this purchase.");

        session.RequireVersion(version);
        lock (draft.TalentPurchaseGate)
        {
            if (!string.Equals(spendName, draft.SelectedSpendName, StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(spendName))
                throw new InvalidOperationException("The selected spend changed during this purchase.");

            if (!string.Equals(draft.MultiRaceKey, offer.Source, StringComparison.OrdinalIgnoreCase)
                || !IsPurchaseAvailable(draft, offer.Terms,
                    Purchases(draft).Count(entry => entry.Key.Equals(offer.Id, StringComparison.OrdinalIgnoreCase))))
                throw new InvalidOperationException("This talent purchase is no longer available.");

            var spendService = new CharacterSpendService();
            var spend = spendService.GetOrCreateSelected(draft);
            var entry = new CharacterSpendEntry
            {
                Type = CharacterSpendEntryType.TalentEnhancement,
                Key = offer.Id,
                Name = talentOption != null
                    ? $"{offer.Label}: {selected?.Name ?? talentOption.Label}"
                    : selected == null ? offer.Label : $"{selected.Name} (additional innate)",
                Cost = offer.Terms.Cost,
                ChoiceSelections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [AcquisitionSource] = offer.Source
                }
            };
            if (selected != null)
                entry.ChoiceSelections[SelectedPower] = selected.Id;
            if (talentOption != null)
                entry.ChoiceSelections[SelectedTalent] = talentOption.Key;
            spendService.AddEntry(spend, entry);
            return entry;
        }
    }

    public static async Task<IReadOnlyList<AbilityDraft>> ResolveAbilitiesAsync(CharacterDraft draft)
    {
        var purchases = Purchases(draft).ToLookup(entry => entry.Key, StringComparer.OrdinalIgnoreCase);
        var direct = purchases.Count == 0 ? [] : await LoadDirectOffersAsync(draft).ConfigureAwait(false);
        var result = new List<AbilityDraft>();
        var activeDirect = GetActiveDirectPurchases(draft, direct, purchases);
        foreach (var offer in direct)
        {
            if (!activeDirect.TryGetValue(offer.Id, out var entry) || offer.Grant == null || offer.UsageOverride != null)
                continue;
            foreach (var ability in AbilityDraftBuilder.ParseAbility(offer.Grant.Ability, offer.Terms.AvailableFromLevel, draft.MultiRaceLevel))
            {
                ability.GrantInstanceId = entry.Id;
                ability.GrantSystemEffects = offer.Grant.Ability.SystemEffects?.ToList();
                ability.Source = $"MultiRace:{offer.Source}";
                result.Add(ability);
            }
        }

        var choices = await LoadTalentChoicesAsync(draft).ConfigureAwait(false);
        if (choices.Count == 0)
            return result;
        var eligibility = await ElderFeyTalentEligibility.ResolveAsync(draft).ConfigureAwait(false);
        choices = GetEligibleOriginalChoices(choices, eligibility);
        var talents = await ResolveTalentsAsync(draft, choices, eligibility).ConfigureAwait(false);

        foreach (var talent in talents)
        {
            var offer = CreateOffer(talent);
            var converted = false;
            var purchaseCount = 0;
            foreach (var purchase in purchases[talent.Id])
            {
                if (offer == null || !IsPurchaseAvailable(draft, offer.Terms, purchaseCount))
                    break;

                if (offer.Terms.ConvertToAbilityRef is { } replacement)
                {
                    var index = await SpecialisationDefinitionRepository.GetIndexAsync().ConfigureAwait(false);
                    if (!index.AbilityReferences.TryGetValue(replacement, out var target))
                        continue;
                    Project(target, purchase.Id);
                    converted = true;
                }
                else if (talent.Grant.DynamicSelection is { } dynamic)
                {
                    var power = await DynamicPowerChoiceResolver.ResolveSelectedAsync(
                        dynamic, purchase.ChoiceSelections?.GetValueOrDefault(SelectedPower), draft).ConfigureAwait(false);
                    if (power == null)
                        continue;
                    Project(DynamicPowerChoiceResolver.Materialize(talent.Grant, power), purchase.Id, additionalInnate: true);
                }
                else
                {
                    Project(talent.Ability, purchase.Id, additionalInnate: true);
                }

                purchaseCount++;
            }

            if (!converted)
                Project(talent.Ability, talent.Id);

            void Project(AbilityDefinition definition, string id, bool additionalInnate = false)
            {
                foreach (var ability in AbilityDraftBuilder.ParseAbility(definition, talent.Level, draft.MultiRaceLevel))
                {
                    ability.GrantInstanceId = id;
                    ability.GrantDuration = definition.Duration;
                    ability.GrantSystemEffects = definition.SystemEffects?.ToList();
                    ability.Source = $"MultiRace:{talent.Source}";
                    if (additionalInnate)
                    {
                        ability.AbilityType = AbilityType.Innate;
                        ability.Count = 1;
                        ability.Progression = null;
                        ability.Frequency = null;
                    }
                    result.Add(ability);
                }
            }
        }
        return result;
    }

    public static async Task<IReadOnlyList<ResolvedAbilityUsage>> ResolveIntervalPoliciesAsync(CharacterDraft draft)
    {
        if (draft.MultiRaceLevel <= 0 || string.IsNullOrWhiteSpace(draft.MultiRaceKey))
            return [];

        var session = LabyrintheSession.Shared;
        var version = session.Version;
        var catalogue = await MultiRaceService.GetCatalogAsync().ConfigureAwait(false);
        session.RequireVersion(version);
        if (!catalogue.MultiRaces.TryGetValue(draft.MultiRaceKey, out var definition))
            return [];

        var hasIntervals = definition.Levels.Values.SelectMany(level => level).Any(ability => ability.Usage != null);
        if (!hasIntervals)
            return [];
        var index = await SpecialisationDefinitionRepository.GetIndexAsync().ConfigureAwait(false);
        session.RequireVersion(version);
        var selected = draft.MultiRaceChoiceSelections ?? new(StringComparer.OrdinalIgnoreCase);
        var grants = MultiRaceChoiceProgression.ResolveActiveGrants(definition, draft.MultiRaceLevel, selected, index.ChoiceSetTemplates);
        var result = grants.Where(grant => grant.Usage != null)
            .Select(grant => new ResolvedAbilityUsage(draft.MultiRaceKey, grant.AbilityRef, grant.Name, grant.Effect, grant.Usage!))
            .ToList();

        var offers = BuildDirectOffers(draft.MultiRaceKey, definition.PostLevelPurchases, index.AbilityReferences);
        var purchased = GetActiveDirectPurchases(draft, offers, Purchases(draft).ToLookup(entry => entry.Key, StringComparer.OrdinalIgnoreCase));
        foreach (var offer in offers)
        {
            if (offer.UsageOverride is { } policy && offer.Grant is { } grant && purchased.ContainsKey(offer.Id))
            {
                var ability = grant.Ability;
                result.Add(new ResolvedAbilityUsage(draft.MultiRaceKey, ability.Key!, ability.Name,
                    offer.UsageWording ?? string.Empty, policy));
            }
        }
        return result;
    }

    private static Dictionary<string, CharacterSpendEntry> GetActiveDirectPurchases(
        CharacterDraft draft, IReadOnlyList<TalentPurchaseOffer> offers, ILookup<string, CharacterSpendEntry> purchases)
    {
        var active = new Dictionary<string, CharacterSpendEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var offer in offers)
        {
            if (offer.RequiredEntitlementId != null && !active.ContainsKey(offer.RequiredEntitlementId))
                continue;
            var entry = purchases[offer.Id].FirstOrDefault();
            if (entry != null && IsPurchaseAvailable(draft, offer.Terms, 0))
                active.Add(offer.Id, entry);
        }
        return active;
    }

    private static bool IsPurchaseAvailable(CharacterDraft draft, AcquisitionPurchaseTerms terms, int existingCount)
        => terms.AllowsPurchase(draft.MultiRaceLevel, existingCount)
            && CharacterProgressionTables.HasReachedTable(draft.Points, terms.MinimumTable);

    private static async Task<IReadOnlyList<TalentPurchaseOffer>> LoadDirectOffersAsync(CharacterDraft draft)
    {
        if (string.IsNullOrWhiteSpace(draft.MultiRaceKey) || draft.MultiRaceLevel <= 0)
            return [];
        var session = LabyrintheSession.Shared;
        var version = session.Version;
        var catalogue = await MultiRaceService.GetCatalogAsync().ConfigureAwait(false);
        session.RequireVersion(version);
        if (!catalogue.MultiRaces.TryGetValue(draft.MultiRaceKey, out var definition)
            || definition.PostLevelPurchases is not { Count: > 0 } purchases)
            return [];

        var index = await SpecialisationDefinitionRepository.GetIndexAsync().ConfigureAwait(false);
        session.RequireVersion(version);
        return BuildDirectOffers(draft.MultiRaceKey, purchases, index.AbilityReferences);
    }

    private static IReadOnlyList<TalentPurchaseOffer> BuildDirectOffers(
        string source, IReadOnlyList<MultiRacePostLevelPurchase> purchases, IReadOnlyDictionary<string, AbilityDefinition> abilities)
    {
        var byId = purchases.ToDictionary(purchase => purchase.Id, StringComparer.OrdinalIgnoreCase);
        var result = new List<TalentPurchaseOffer>();
        foreach (var purchase in purchases)
        {
            if (!abilities.TryGetValue(purchase.AbilityRef, out var ability))
                continue;
            string? requiredId = null;
            if (purchase.RequiresPurchaseId != null)
            {
                if (!byId.TryGetValue(purchase.RequiresPurchaseId, out var required))
                    continue;
                requiredId = PurchaseId(required);
            }
            var label = purchase.UsageOverride is { } usage
                ? $"{ability.Name} ({usage.Uses}/{usage.Minutes} min)"
                : ability.Name;
            result.Add(new(PurchaseId(purchase), source, label, new AbilityGrant { Ability = ability }, purchase.Terms)
            {
                RequiredEntitlementId = requiredId,
                UsageOverride = purchase.UsageOverride,
                UsageWording = purchase.UsageWording
            });
        }
        return result;

        string PurchaseId(MultiRacePostLevelPurchase purchase)
            => MultiRaceAcquisitionKey.ForGrant(source, "post-level", purchase.Id, purchase.AbilityRef);
    }

    private static TalentPurchaseOffer? CreateOffer(
        (string Id, string Source, string Label, int Level, AbilityGrant Grant, AbilityDefinition Ability) talent)
        => talent.Grant.AdditionalPurchase is { } terms
            ? new(talent.Id, talent.Source,
                terms.ConvertToAbilityRef == null ? $"{talent.Label} (additional innate)" : $"{talent.Label} (at will)",
                talent.Grant, terms)
            : null;

    public static int GetPointsSpent(CharacterDraft draft) => Purchases(draft).Sum(entry => entry.Cost);

    private static IEnumerable<CharacterSpendEntry> Purchases(CharacterDraft draft)
    {
        if (draft.Spends == null)
            return [];
        var spend = draft.Spends.GetValueOrDefault(draft.SelectedSpendName ?? string.Empty)
            ?? draft.Spends.GetValueOrDefault(CharacterSpendService.DefaultSpendName);
        return (spend?.Entries ?? []).Where(entry => entry.Type == CharacterSpendEntryType.TalentEnhancement);
    }

    private static async Task<IReadOnlyList<(SpecialisationChoiceSet Set, ChoiceOption Option, int Level)>> LoadTalentChoicesAsync(
        CharacterDraft draft)
    {
        if (draft.MultiRaceLevel <= 0 || string.IsNullOrWhiteSpace(draft.MultiRaceKey)
            || draft.MultiRaceChoiceSelections is not { Count: > 0 } selections)
            return [];

        var session = LabyrintheSession.Shared;
        var version = session.Version;
        var catalog = await MultiRaceService.GetCatalogAsync().ConfigureAwait(false);
        session.RequireVersion(version);
        if (!catalog.MultiRaces.TryGetValue(draft.MultiRaceKey, out var definition))
            return [];
        var index = await SpecialisationDefinitionRepository.GetIndexAsync().ConfigureAwait(false);
        session.RequireVersion(version);

        var result = new List<(SpecialisationChoiceSet, ChoiceOption, int)>();
        foreach (var (reference, level) in MultiRaceChoiceProgression.Resolve(definition, draft.MultiRaceLevel,
                     selections, index.ChoiceSetTemplates))
        {
            if (!selections.TryGetValue(reference, out var selected)
                || !index.ChoiceSetTemplates.TryGetValue(reference, out var set)
                || !set.Metadata.ContainsKey("TalentEligibility"))
                continue;
            var option = set.Options.FirstOrDefault(item => string.Equals(item.Key, selected, StringComparison.OrdinalIgnoreCase));
            if (option != null)
                result.Add((set, option, level));
        }
        return result;
    }

    private static IReadOnlyList<(SpecialisationChoiceSet Set, ChoiceOption Option, int Level)> GetEligibleOriginalChoices(
        IReadOnlyList<(SpecialisationChoiceSet Set, ChoiceOption Option, int Level)> choices,
        ElderFeyTalentEligibility eligibility)
    {
        var minorCategory = choices.FirstOrDefault(choice => choice.Set.Metadata.GetValueOrDefault("TalentSlot") == "minor")
            .Option?.Metadata.GetValueOrDefault("Category");
        return choices.Where(choice => eligibility.Allows(choice.Option)
            && (choice.Set.Metadata.GetValueOrDefault("TalentSlot") != "major"
                || !string.Equals(choice.Option.Metadata.GetValueOrDefault("Category"), minorCategory,
                    StringComparison.OrdinalIgnoreCase))).ToArray();
    }

    private static IEnumerable<TalentPurchaseOffer> GetAdditionalTalentOffers(
        string source, IReadOnlyList<(SpecialisationChoiceSet Set, ChoiceOption Option, int Level)> original,
        ILookup<string, CharacterSpendEntry> purchases, ElderFeyTalentEligibility eligibility)
    {
        var minor = original.FirstOrDefault(choice =>
            choice.Set.Metadata.GetValueOrDefault("TalentSlot") == "minor");
        if (minor.Set == null)
            yield break;

        var minorOffer = SlotOffer(minor.Set, minor.Option, SecondMinor, 50);
        yield return minorOffer;

        var minorPurchase = purchases[minorOffer.Id].FirstOrDefault();
        var minorOption = minorPurchase?.ChoiceSelections?.GetValueOrDefault(SelectedTalent);
        if (!minorOffer.TalentOptions.Any(option => string.Equals(option.Key, minorOption, StringComparison.OrdinalIgnoreCase)))
            yield break;

        var major = original.FirstOrDefault(choice =>
            choice.Set.Metadata.GetValueOrDefault("TalentSlot") == "major");
        if (major.Set != null)
            yield return SlotOffer(major.Set, major.Option, SecondMajor, 100);

        TalentPurchaseOffer SlotOffer(SpecialisationChoiceSet set, ChoiceOption existing, string suffix, int cost)
        {
            var originalCategory = existing.Metadata.GetValueOrDefault("Category");
            var options = set.Options.Where(option => eligibility.Allows(option) && !string.Equals(
                option.Metadata.GetValueOrDefault("Category"), originalCategory, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            return new TalentPurchaseOffer(set.Id + suffix, source,
                cost == 50 ? "Second Minor talent" : "Second Major talent", null,
                new AcquisitionPurchaseTerms { Cost = cost, MaxAvailable = "1" }) { TalentOptions = options };
        }
    }

    private static async Task<List<(string Id, string Source, string Label, int Level, AbilityGrant Grant, AbilityDefinition Ability)>>
        ResolveTalentsAsync(CharacterDraft draft, IReadOnlyList<(SpecialisationChoiceSet Set, ChoiceOption Option, int Level)> original,
            ElderFeyTalentEligibility eligibility)
    {
        var result = new List<(string, string, string, int, AbilityGrant, AbilityDefinition)>();
        var session = LabyrintheSession.Shared;
        var version = session.Version;
        foreach (var (set, option, level) in original)
            await AddOptionAsync(set.Id, option, level, null).ConfigureAwait(false);

        if (draft.MultiRaceLevel >= 6)
        {
            var purchases = Purchases(draft).ToLookup(entry => entry.Key, StringComparer.OrdinalIgnoreCase);
            foreach (var slot in GetAdditionalTalentOffers(draft.MultiRaceKey, original, purchases, eligibility))
            {
                var entry = purchases[slot.Id].FirstOrDefault();
                var key = entry?.ChoiceSelections?.GetValueOrDefault(SelectedTalent);
                var option = slot.TalentOptions.FirstOrDefault(item => string.Equals(item.Key, key, StringComparison.OrdinalIgnoreCase));
                if (option != null && entry != null)
                    await AddOptionAsync(slot.Id, option, 6, entry).ConfigureAwait(false);
            }
        }

        return result;

        async Task AddOptionAsync(string acquisition, ChoiceOption option, int level, CharacterSpendEntry? purchase)
        {
            foreach (var grant in option.Grants)
            {
                var id = MultiRaceAcquisitionKey.ForGrant(draft.MultiRaceKey, acquisition, option.Key, grant);
                if (purchase != null)
                    id += "::" + purchase.Id;
                var ability = grant.Ability;
                if (grant.DynamicSelection is { } selection)
                {
                    var powerId = purchase == null
                        ? draft.MultiRaceSelectedPowers?.GetValueOrDefault(id)
                        : purchase.ChoiceSelections?.GetValueOrDefault(SelectedPower);
                    var selectedPower = await DynamicPowerChoiceResolver.ResolveSelectedAsync(
                        selection, powerId, draft).ConfigureAwait(false);
                    session.RequireVersion(version);
                    if (selectedPower == null)
                        continue;
                    ability = DynamicPowerChoiceResolver.Materialize(grant, selectedPower);
                }
                result.Add((id, draft.MultiRaceKey, option.Label, level, grant, ability));
            }
        }
    }
}
