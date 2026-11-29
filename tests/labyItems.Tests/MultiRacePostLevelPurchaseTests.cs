using System.Text.Json;
using labyItems.Models.Characters;
using labyItems.Services;
using Xunit;

namespace labyItems.Tests;

public sealed class MultiRacePostLevelPurchaseTests : ServiceTestBase
{
    [Theory]
    [InlineData("Angel Touched", "Good")]
    [InlineData("Demon Bound", "Evil")]
    public async Task CompletedTouchedRacesCanBuyOneSpiritItemPermission(string source, string alignment)
    {
        var draft = new CharacterDraft { MultiRaceKey = source, MultiRaceLevel = 5 };
        Assert.Empty(await MultiRaceTalentResolver.GetAvailablePurchasesAsync(draft));

        draft.MultiRaceLevel = 6;
        var offer = Assert.Single(await MultiRaceTalentResolver.GetAvailablePurchasesAsync(draft));
        Assert.Equal($"Utilise {alignment} Spirit Item", offer.Label);
        Assert.Equal(100, offer.Terms.Cost);
        var entry = await MultiRaceTalentResolver.PurchaseAsync(draft, offer.Id, null);
        Assert.Empty(await MultiRaceTalentResolver.GetAvailablePurchasesAsync(draft));
        var acquired = Assert.Single(await MultiRaceTalentResolver.ResolveAbilitiesAsync(draft));
        Assert.Equal(entry.Id, acquired.GrantInstanceId);
        Assert.Equal($"May utilise {alignment} spirit items.", acquired.Effect);
    }

    [Theory]
    [InlineData("Spiritual Vessel")]
    [InlineData("Vessel of the Dragons")]
    public async Task FormlessBeingCapsLifeTransfersExcessAndRevertsOnRemoval(string source)
    {
        var draft = new CharacterDraft { MultiRaceKey = source, MultiRaceLevel = 6, Points = 2999, TBLP = 60, Loc = 20 };
        Assert.DoesNotContain(await MultiRaceTalentResolver.GetAvailablePurchasesAsync(draft), offer => offer.Label == "Formless Being");

        draft.Points = 3000;
        var purchase = Assert.Single(await MultiRaceTalentResolver.GetAvailablePurchasesAsync(draft), offer => offer.Label == "Formless Being");
        Assert.Equal(250, purchase.Terms.Cost);
        var entry = await MultiRaceTalentResolver.PurchaseAsync(draft, purchase.Id, null);
        var acquired = await BattleboardInnateCalculator.ResolveAcquisitionsAsync(draft, []);
        var life = await BattleboardLifeCalculator.CalculateResolvedAsync(draft, [], acquired.Abilities);
        Assert.True(life.HasFormlessBody);
        Assert.Equal(48, life.TotalTblp);
        Assert.Equal(16, life.TotalLoc);
        Assert.Equal(12, life.LifeConvertedToLiveToMinus);

        var spends = new CharacterSpendService();
        spends.RemoveEntries(spends.GetOrCreateSelected(draft), [entry.Id]);
        var reverted = await BattleboardInnateCalculator.ResolveAcquisitionsAsync(draft, []);
        var originalLife = await BattleboardLifeCalculator.CalculateResolvedAsync(draft, [], reverted.Abilities);
        Assert.False(originalLife.HasFormlessBody);
        Assert.Equal(60, originalLife.TotalTblp);
        Assert.Equal(20, originalLife.TotalLoc);
    }

    [Fact]
    public async Task TitansBodyRequiresLevelSixAndTableTenAndKeepsItsWeaponCondition()
    {
        var draft = new CharacterDraft { MultiRaceKey = "Titan", MultiRaceLevel = 5, Points = 3000 };
        Assert.Empty(await MultiRaceTalentResolver.GetAvailablePurchasesAsync(draft));

        draft.MultiRaceLevel = 6;
        draft.Points = 2999;
        Assert.Empty(await MultiRaceTalentResolver.GetAvailablePurchasesAsync(draft));

        draft.Points = 3000;
        var offer = Assert.Single(await MultiRaceTalentResolver.GetAvailablePurchasesAsync(draft));
        Assert.Equal(250, offer.Terms.Cost);
        await MultiRaceTalentResolver.PurchaseAsync(draft, offer.Id, null);
        Assert.Empty(await MultiRaceTalentResolver.GetAvailablePurchasesAsync(draft));

        var purchase = Assert.Single(await MultiRaceTalentResolver.ResolveAbilitiesAsync(draft));
        Assert.Contains("⅓ off weapon blows", purchase.BattleboardNameOverride!);
        Assert.Contains("½ effect with Greater Blade Fury", purchase.BattleboardNameOverride!);
        Assert.Contains("Eye for an Opponent", purchase.BattleboardNameOverride!);
        Assert.Empty(BattleboardAbilityEffectResolver.ResolveFallback([purchase]).ResistanceMultipliers);
    }

    [Fact]
    public async Task TrueImmortalRequiresCompletedMultiraceAndOnePaidPurchase()
    {
        var draft = new CharacterDraft { MultiRaceKey = "Immortal", MultiRaceLevel = 5 };
        Assert.Empty(await MultiRaceTalentResolver.GetAvailablePurchasesAsync(draft));

        draft.MultiRaceLevel = 6;
        var offer = Assert.Single(await MultiRaceTalentResolver.GetAvailablePurchasesAsync(draft));
        Assert.Equal("True Immortal", offer.Label);
        Assert.Equal(100, offer.Terms.Cost);
        Assert.Empty(await MultiRaceTalentResolver.ResolveAbilitiesAsync(draft));
        var purchase = await MultiRaceTalentResolver.PurchaseAsync(draft, offer.Id, null);
        Assert.Empty(await MultiRaceTalentResolver.GetAvailablePurchasesAsync(draft));

        var loaded = JsonSerializer.Deserialize<CharacterDraft>(JsonSerializer.Serialize(draft))!;
        var ability = Assert.Single(await MultiRaceTalentResolver.ResolveAbilitiesAsync(loaded));
        Assert.Equal(purchase.Id, ability.GrantInstanceId);
        Assert.Equal(AbilityType.Immunity, ability.AbilityType);
        Assert.Contains(Assert.Single(ability.GrantSystemEffects!).ImmunityName!, new[] { "Physical" });
        Assert.True(BattleboardAbilityEffectResolver.IsPermanentImmunity(ability));

        var spends = new CharacterSpendService();
        spends.RemoveEntries(spends.GetOrCreateSelected(loaded), [purchase.Id]);
        Assert.Empty(await MultiRaceTalentResolver.ResolveAbilitiesAsync(loaded));
    }
    [Fact]
    public async Task VesselOfTheDeadIntervalUpgradesRequireTheirTablesAndPrecedingPurchase()
    {
        var draft = new CharacterDraft { MultiRaceKey = "Vessel of the Dead", MultiRaceLevel = 6, Points = 1000 };
        Assert.Empty(await MultiRaceTalentResolver.GetAvailablePurchasesAsync(draft));
        Assert.Equal(60, await GetMinutesAsync());

        draft.Points = 1500;
        var thirty = Assert.Single(await MultiRaceTalentResolver.GetAvailablePurchasesAsync(draft));
        Assert.Equal(30, thirty.UsageOverride!.Minutes);
        var first = await MultiRaceTalentResolver.PurchaseAsync(draft, thirty.Id, null);
        Assert.Equal(30, await GetMinutesAsync());
        Assert.Empty(await MultiRaceTalentResolver.GetAvailablePurchasesAsync(draft));

        draft.Points = 3000;
        var fifteen = Assert.Single(await MultiRaceTalentResolver.GetAvailablePurchasesAsync(draft));
        Assert.Equal(15, fifteen.UsageOverride!.Minutes);
        var second = await MultiRaceTalentResolver.PurchaseAsync(draft, fifteen.Id, null);
        Assert.Equal(200, MultiRaceTalentResolver.GetPointsSpent(draft));
        Assert.Equal(15, await GetMinutesAsync());

        var service = new CharacterSpendService();
        service.RemoveEntries(service.GetOrCreateSelected(draft), [second.Id]);
        Assert.Equal(30, await GetMinutesAsync());
        service.RemoveEntries(service.GetOrCreateSelected(draft), [first.Id]);
        Assert.Equal(60, await GetMinutesAsync());

        async Task<int> GetMinutesAsync()
            => Assert.Single((await BattleboardInnateCalculator.ResolveAcquisitionsAsync(draft, [])).IntervalAbilities).Policy.Minutes;
    }
}
