using System.Text.Json;
using labyItems.Models.Characters;
using labyItems.Services;
using labyItems.Services.Specialisations;
using Xunit;

namespace labyItems.Tests;

public sealed class ElderFeyPurchaseTests : ServiceTestBase
{
    private const string Minor = "choice.multi-race.elder-fey.minor";
    private const string Major = "choice.multi-race.elder-fey.major";

    [Fact]
    public async Task DynamicPurchasesPersistIndependentlyAndRemoveOnlyOneInnate()
    {
        var draft = DraftWithTalent("Any 2nd Standard Spell Innate", level: 3);
        var index = await SpecialisationDefinitionRepository.GetIndexAsync();
        var option = index.ChoiceSetTemplates[Minor].Options.Single(option => option.Key == draft.MultiRaceChoiceSelections[Minor]);
        var grant = Assert.Single(option.Grants);
        var selectionId = MultiRaceAcquisitionKey.ForGrant(draft.MultiRaceKey, Minor, option.Key, grant);
        var eligible = await DynamicPowerChoiceResolver.GetOptionsAsync(grant.DynamicSelection!, draft);
        var first = eligible[0];
        var second = eligible.First(power => power.Id != first.Id && power.Name != first.Name);
        draft.MultiRaceSelectedPowers[selectionId] = first.Id;

        Assert.Equal(1, Innates(await MultiRaceTalentResolver.ResolveAbilitiesAsync(draft), first.Id));
        Assert.Empty(await MultiRaceTalentResolver.GetAvailablePurchasesAsync(draft));
        draft.MultiRaceLevel = 6;
        var offer = Assert.Single(await MultiRaceTalentResolver.GetAvailablePurchasesAsync(draft),
            offer => offer.Grant?.DynamicSelection != null);
        Assert.Equal("*", offer.Terms.MaxAvailable);
        Assert.Equal(20, offer.Terms.Cost);

        var a = await MultiRaceTalentResolver.PurchaseAsync(draft, offer.Id, second.Id);
        var b = await MultiRaceTalentResolver.PurchaseAsync(draft, offer.Id, second.Id);
        await MultiRaceTalentResolver.PurchaseAsync(draft, offer.Id, first.Id);
        Assert.NotEqual(a.Id, b.Id);
        Assert.Equal(60, MultiRaceTalentResolver.GetPointsSpent(draft));

        var loaded = JsonSerializer.Deserialize<CharacterDraft>(JsonSerializer.Serialize(draft))!;
        Assert.Equal(first.Id, loaded.MultiRaceSelectedPowers[selectionId]);
        var resolved = await MultiRaceTalentResolver.ResolveAbilitiesAsync(loaded);
        Assert.Equal(4, Innates(resolved, first.Id));
        Assert.Equal(2, Innates(resolved, second.Id));

        var spends = new CharacterSpendService();
        spends.RemoveEntries(spends.GetOrCreateSelected(loaded), [a.Id]);
        resolved = await MultiRaceTalentResolver.ResolveAbilitiesAsync(loaded);
        Assert.Equal(4, Innates(resolved, first.Id));
        Assert.Equal(1, Innates(resolved, second.Id));
    }

    [Fact]
    public async Task NeuronicPenetrationLimitCountsOnlyAdditionalPurchases()
    {
        var draft = DraftWithTalent("Neuronic Penetration x1/Level");
        var offer = Assert.Single(await MultiRaceTalentResolver.GetAvailablePurchasesAsync(draft),
            offer => offer.Grant != null);
        Assert.Equal(15, offer.Terms.Cost);
        for (var count = 0; count < 8; count++)
            await MultiRaceTalentResolver.PurchaseAsync(draft, offer.Id, null);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => MultiRaceTalentResolver.PurchaseAsync(draft, offer.Id, null));
        var result = await MultiRaceTalentResolver.ResolveAbilitiesAsync(draft);
        Assert.Equal(14, result.Sum(ability => AbilityDraftBuilder.ResolveInnateRank(ability)));
        Assert.Equal(120, MultiRaceTalentResolver.GetPointsSpent(draft));
    }

    [Fact]
    public async Task ConversionSuppressesOnlyTheTargetAndIsReversible()
    {
        var draft = DraftWithTalent("Auric Colour x2/Level");
        var original = Assert.Single(await MultiRaceTalentResolver.ResolveAbilitiesAsync(draft));
        Assert.Equal(12, original.Count);
        var offer = Assert.Single(await MultiRaceTalentResolver.GetAvailablePurchasesAsync(draft),
            offer => offer.Terms.ConvertToAbilityRef != null);
        Assert.Equal(20, offer.Terms.Cost);

        var purchase = await MultiRaceTalentResolver.PurchaseAsync(draft, offer.Id, null);
        var converted = Assert.Single(await MultiRaceTalentResolver.ResolveAbilitiesAsync(draft));
        Assert.Equal(AbilityType.AtWill, converted.AbilityType);

        var spends = new CharacterSpendService();
        spends.RemoveEntries(spends.GetOrCreateSelected(draft), [purchase.Id]);
        var restored = Assert.Single(await MultiRaceTalentResolver.ResolveAbilitiesAsync(draft));
        Assert.Equal(12, restored.Count);
        Assert.Equal(original.GrantInstanceId, restored.GrantInstanceId);
    }

    [Fact]
    public async Task SecondMinorMayShareTheOriginalMajorCategory()
    {
        var draft = DraftWithTalent("Enhanced Recognise Mana");
        draft.MultiRaceChoiceSelections[Major] = "+5 Innate PAC";

        var offers = await MultiRaceTalentResolver.GetAvailablePurchasesAsync(draft);
        var minor = Assert.Single(offers, offer => offer.Terms.Cost == 50 && offer.Grant == null);
        Assert.DoesNotContain(offers, offer => offer.Grant == null && offer.Terms.Cost == 100);
        Assert.Contains(minor.TalentOptions, option => option.Key == "Salmon Leap x1/Level");
        Assert.DoesNotContain(minor.TalentOptions, option => option.Metadata.GetValueOrDefault("Category") == "Magical");

        await MultiRaceTalentResolver.PurchaseAsync(draft, minor.Id, null, "Salmon Leap x1/Level");
        offers = await MultiRaceTalentResolver.GetAvailablePurchasesAsync(draft);
        var major = Assert.Single(offers, offer => offer.Grant == null && offer.Terms.Cost == 100);
        Assert.DoesNotContain(major.TalentOptions, option => option.Metadata.GetValueOrDefault("Category") == "Physical");
        Assert.Equal("Enhanced Recognise Mana", draft.MultiRaceChoiceSelections[Minor]);
        Assert.Equal("+5 Innate PAC", draft.MultiRaceChoiceSelections[Major]);
    }

    [Fact]
    public async Task AFiniteDynamicLimitIsSharedAcrossDistinctPowers()
    {
        var draft = DraftWithTalent("Salmon Leap x1/Level");
        draft.MultiRaceChoiceSelections[Major] = "Any 6th Standard Spell Innate";
        var index = await SpecialisationDefinitionRepository.GetIndexAsync();
        var option = index.ChoiceSetTemplates[Major].Options.Single(option => option.Key == draft.MultiRaceChoiceSelections[Major]);
        var grant = Assert.Single(option.Grants);
        var powers = await DynamicPowerChoiceResolver.GetOptionsAsync(grant.DynamicSelection!, draft);
        Assert.True(powers.Count >= 2);
        draft.MultiRaceSelectedPowers[MultiRaceAcquisitionKey.ForGrant(draft.MultiRaceKey, Major, option.Key, grant)] = powers[0].Id;
        var offer = Assert.Single(await MultiRaceTalentResolver.GetAvailablePurchasesAsync(draft),
            item => item.Grant?.DynamicSelection != null);
        Assert.Equal("6", offer.Terms.MaxAvailable);
        for (var i = 0; i < 6; i++)
            await MultiRaceTalentResolver.PurchaseAsync(draft, offer.Id, powers[i % 2].Id);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => MultiRaceTalentResolver.PurchaseAsync(draft, offer.Id, powers[1].Id));
    }

    [Fact]
    public async Task PsychicCrushPurchaseAddsOneToTheOriginalFour()
    {
        var draft = DraftWithTalent("Salmon Leap x1/Level");
        draft.MultiRaceChoiceSelections[Major] = "Psychic Crush x4/Day";
        var offer = Assert.Single(await MultiRaceTalentResolver.GetAvailablePurchasesAsync(draft),
            item => item.Label.Contains("Psychic Crush", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(30, offer.Terms.Cost);
        var before = await MultiRaceTalentResolver.ResolveAbilitiesAsync(draft);
        Assert.Equal(4, before.Where(ability => ability.Name.Contains("Psychic Crush", StringComparison.OrdinalIgnoreCase))
            .Sum(ability => AbilityDraftBuilder.ResolveInnateRank(ability)));

        await MultiRaceTalentResolver.PurchaseAsync(draft, offer.Id, null);
        var after = await MultiRaceTalentResolver.ResolveAbilitiesAsync(draft);
        Assert.Equal(5, after.Where(ability => ability.Name.Contains("Psychic Crush", StringComparison.OrdinalIgnoreCase))
            .Sum(ability => AbilityDraftBuilder.ResolveInnateRank(ability)));
    }

    [Theory]
    [InlineData("Primal Bound", "primal-bound")]
    [InlineData("Predator", "predator")]
    [InlineData("Prey", "prey")]
    public async Task PrimalSoulUnlocksOnlyTheSelectedTree(string selection, string path)
    {
        const string tree = "choice.multi-race.primal-soul.tree";
        var index = await SpecialisationDefinitionRepository.GetIndexAsync();
        var definition = (await MultiRaceService.GetCatalogAsync()).MultiRaces["Primal Soul"];
        var selected = new Dictionary<string, string>();
        Assert.Equal(tree, Assert.Single(MultiRaceChoiceProgression.Resolve(definition, 6, selected, index.ChoiceSetTemplates)).ChoiceSetRef);

        selected[tree] = selection;
        var unlocked = MultiRaceChoiceProgression.Resolve(definition, 6, selected, index.ChoiceSetTemplates);
        Assert.Equal(4, unlocked.Count);
        Assert.All(unlocked.Skip(1), choice => Assert.Contains($".{path}.", choice.ChoiceSetRef));
    }

    private static CharacterDraft DraftWithTalent(string option, int level = 6)
    {
        var draft = new CharacterDraft { Race = "Human", Class = "Fighter", MultiRaceKey = "Elder Fey", MultiRaceLevel = level };
        draft.MultiRaceChoiceSelections[Minor] = option;
        return draft;
    }

    private static int Innates(IEnumerable<AbilityDraft> abilities, string key)
        => abilities.Where(ability => ability.AbilityKey == key).Sum(ability => AbilityDraftBuilder.ResolveInnateRank(ability));
}
