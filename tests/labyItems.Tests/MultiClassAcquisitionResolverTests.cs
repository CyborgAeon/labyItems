using labyItems.Models.Characters;
using labyItems.Models.Rules;
using labyItems.Services;
using labyItems.Services.Specialisations;
using SQLite;
using System.Text.Json;
using Xunit;

namespace labyItems.Tests;

public sealed class MultiClassAcquisitionResolverTests : ServiceTestBase
{
    [Fact]
    public async Task DetonateUsesOneInnatePoolWithBothPublishedCastingModes()
    {
        var draft = new CharacterDraft { MultiClassLevels = { ["Telekinetic"] = 6 } };
        var resolved = await BattleboardInnateCalculator.ResolveAcquisitionsAsync(draft, []);
        Assert.Equal(3, Rank(resolved, "Detonate"));
        Assert.DoesNotContain(resolved.Innates, ability => ability.Name.StartsWith("Detonate ", StringComparison.OrdinalIgnoreCase));

        var choices = await ReferenceCatalogueDataSynchronizer.GetPackagedPowersAsync(RuleCatalogueKind.Neuronic);
        var index = await SpecialisationDefinitionRepository.GetIndexAsync();
        var rule = index.AbilityReferences["ability.mc.telekinetic.l3"];
        var linked = rule.RuleReferences!.Select(reference => Assert.Single(choices, power => power.Id == reference.Identifier));
        Assert.Equal(new[] { ("Detonate ranged", 9), ("Detonate touch", 3) }, linked.Select(power => (power.Name, power.Level)));
        Assert.Contains(resolved.Abilities, ability => ability.AbilityKey == "ability.mc.telekinetic.l6"
            && ability.BattleboardNameOverride!.Contains("innate PAC", StringComparison.Ordinal));
    }

    [Fact]
    public async Task FocalMageRequiresPurchasedFocusAndOnlyProjectsTheSelectedSecondaryBranch()
    {
        var draft = new CharacterDraft { Class = "Wizard", MultiClassLevels = { ["Focal Mage"] = 4 } };
        var catalogue = await MultiClassService.GetCatalogAsync();
        var route = Assert.Single(catalogue.MultiClasses["Focal Mage"].AvailabilityOptions, option => option.Source == "Wizard");
        var availability = new AbilityAvailabilityService();
        var classes = await ClassService.GetAllAsync();
        var races = await PeopleService.GetAllAsync();
        Assert.False(availability.IsAvailable(route.Rules, draft, classes, races));
        draft.AdvancementAbilities.Add("1|magical-focus-3");
        Assert.True(availability.IsAvailable(route.Rules, draft, classes, races));

        draft.MultiClassChoiceSelections["Focal Mage::choice.mc.focal-mage.primary-focus"] = "Weapon";
        draft.MultiClassChoiceSelections["Focal Mage::choice.mc.focal-mage.secondary-focus"] = "Damage";
        var weapon = await MultiClassAcquisitionResolver.ResolveAsync(draft);
        Assert.Contains(weapon.Abilities, ability => ability.AbilityKey == "ability.mc.focal-mage.primary-block");
        Assert.DoesNotContain(weapon.Abilities, ability => ability.AbilityKey == "ability.mc.focal-mage.secondary-damage");

        draft.MultiClassChoiceSelections["Focal Mage::choice.mc.focal-mage.primary-focus"] = "Non-weapon";
        var secondary = await MultiClassAcquisitionResolver.ResolveAsync(draft);
        Assert.Contains(secondary.Abilities, ability => ability.AbilityKey == "ability.mc.focal-mage.secondary-damage");
        Assert.DoesNotContain(secondary.Abilities, ability => ability.AbilityKey == "ability.mc.focal-mage.primary-block");

        draft.MultiClassLevels["Focal Mage"] = 3;
        var downgraded = await MultiClassAcquisitionResolver.ResolveAsync(draft);
        Assert.DoesNotContain(downgraded.Abilities, ability => ability.AbilityKey == "ability.mc.focal-mage.secondary-damage");
    }

    [Theory]
    [InlineData(1, 2, 0)]
    [InlineData(3, 6, 1)]
    [InlineData(5, 10, 2)]
    [InlineData(6, 12, 3)]
    public async Task ParaPsychicScalesDailyInnatesFromTotalLevel(int level, int penetration, int telekinesis)
    {
        var draft = new CharacterDraft { MultiClassLevels = { ["Para-Psychic"] = level } };
        var snapshot = await BattleboardInnateCalculator.ResolveAcquisitionsAsync(draft, []);

        Assert.Equal(penetration, Rank(snapshot, "Neuronic Penetration"));
        Assert.Equal(telekinesis, Rank(snapshot, "Telekinesis"));
        Assert.Empty(draft.Innates);
    }

    [Fact]
    public async Task PsycherPolicyUsesCombinedCharacterInnatesAndKeepsDailyUses()
    {
        var draft = new CharacterDraft
        {
            MultiClassLevels = { ["Psycher"] = 6, ["Para-Psychic"] = 6 }
        };
        draft.Innates.Add(new() { Name = "Neuronic Penetration", Rank = 11 });

        var insufficient = await BattleboardInnateCalculator.ResolveAcquisitionsAsync(draft, []);
        Assert.Equal(23, Rank(insufficient, "Neuronic Penetration"));
        Assert.Equal(12, Rank(insufficient, "Neuronic Dart"));
        Assert.Empty(insufficient.IntervalAbilities);

        draft.Innates[0].Rank = 12;
        var available = await BattleboardInnateCalculator.ResolveAcquisitionsAsync(draft, []);
        Assert.Equal(24, Rank(available, "Neuronic Penetration"));
        var policy = Assert.Single(available.IntervalAbilities);
        Assert.Equal("Psycher", policy.Source);
        Assert.Equal(2, policy.Policy.Uses);
        Assert.Equal(1, policy.Policy.Minutes);
        Assert.Equal(12, Assert.Single(draft.Innates).Rank);
    }

    [Fact]
    public async Task PsycherAdditionalPurchasedUsesRespectTheirLimitsAndDoNotSatisfyPenetrationRequirement()
    {
        using var seed = JsonDocument.Parse(await ServiceHelper.ReadPackageTextAsync("evolution_classes/merged.json"));
        var seededIds = seed.RootElement.EnumerateArray().Where(row =>
            row.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object
            && (data.TryGetProperty("multiClass", out var source) && source.GetString() == "Psycher"
                || row.GetProperty("index").GetString() == "neuronic-penetration-advanced-neuronics"))
            .Select(row => SQLiteTestStore.AddEvolution(row.GetProperty("index").GetString()!, string.Empty,
                row.GetProperty("cost").GetInt32(), row.GetProperty("table").GetInt32(), row.GetProperty("available").GetRawText(),
                row.GetProperty("CanAddMultiple").GetBoolean() ? 1 : 0, row.GetProperty("preReqs").GetRawText(),
                row.GetRawText(), row.GetProperty("displayName").GetString())).ToArray();
        try
        {
            await VerifyPsycherPurchaseResolutionAsync();
        }
        finally
        {
            foreach (var id in seededIds)
                SQLiteTestStore.RemoveEvolution(id);
        }
    }

    private static async Task VerifyPsycherPurchaseResolutionAsync()
    {
        var draft = new CharacterDraft
        {
            Points = 650,
            Class = "Mystic",
            MultiClassLevels = { ["Psycher"] = 6 },
            Innates = [new() { Name = "Neuronic Penetration", Rank = 23 }],
            AdvancementAbilities = ["7|neuronic-dart-x2-level", "7|neuronic-dart-x2-level",
                "7|neuronic-bolt", "7|neuronic-bolt", "7|neuronic-blast"]
        };

        var snapshot = await BattleboardInnateCalculator.ResolveAcquisitionsAsync(draft, []);
        Assert.Equal(14, Rank(snapshot, "Neuronic Dart"));
        Assert.Equal(3, Rank(snapshot, "Neuronic Bolt"));
        Assert.Equal(4, Rank(snapshot, "Neuronic Blast"));
        Assert.Equal(23, Rank(snapshot, "Neuronic Penetration"));
        Assert.Empty(snapshot.IntervalAbilities);

        draft.AdvancementAbilities.Add("1|neuronic-penetration-advanced-neuronics");
        snapshot = await BattleboardInnateCalculator.ResolveAcquisitionsAsync(draft, []);
        Assert.Equal(24, Rank(snapshot, "Neuronic Penetration"));
        Assert.Single(snapshot.IntervalAbilities);

        draft.Class = "Warrior";
        snapshot = await BattleboardInnateCalculator.ResolveAcquisitionsAsync(draft, []);
        Assert.Equal(23, Rank(snapshot, "Neuronic Penetration"));
        Assert.Empty(snapshot.IntervalAbilities);

        draft.MultiClassLevels["Psycher"] = 5;
        snapshot = await BattleboardInnateCalculator.ResolveAcquisitionsAsync(draft, []);
        Assert.Equal(10, Rank(snapshot, "Neuronic Dart"));
        Assert.Equal(1, Rank(snapshot, "Neuronic Bolt"));

        draft.MultiClassLevels["Psycher"] = 6;
        draft.Points = 649;
        snapshot = await BattleboardInnateCalculator.ResolveAcquisitionsAsync(draft, []);
        Assert.Equal(12, Rank(snapshot, "Neuronic Dart"));
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 1)]
    [InlineData(3, 1)]
    [InlineData(4, 2)]
    [InlineData(5, 2)]
    [InlineData(6, 3)]
    public async Task AdeptUsesCumulativeNacTotalAtEachLevel(int level, int expected)
    {
        var draft = new CharacterDraft { Class = "Awakener", MultiClassLevels = { ["Adept"] = level } };
        var snapshot = await BattleboardInnateCalculator.ResolveAcquisitionsAsync(draft, []);
        Assert.Equal(expected, ArmourBonusResolver.ResolveMaxPerSourceTotals(snapshot.Abilities).Nac);
        if (level >= 3)
        {
            Assert.Contains(snapshot.Abilities, ability => ability.AbilityKey == "ability.half-damage-from-incoming-neuronics");
            Assert.DoesNotContain(snapshot.Abilities, ability => ability.AbilityKey == "ability.mc.adept.l3");
        }
    }

    [Fact]
    public async Task AdeptDefaultLevelThreeAndTelekineticGrantsKeepTheirOwnIdentity()
    {
        var draft = new CharacterDraft
        {
            Class = "Mystic",
            MultiClassLevels = { ["Adept"] = 3, ["Telekinetic"] = 5 }
        };
        var snapshot = await BattleboardInnateCalculator.ResolveAcquisitionsAsync(draft, []);

        Assert.Contains(snapshot.Abilities, ability => ability.AbilityKey == "ability.mc.adept.l3");
        Assert.DoesNotContain(snapshot.Abilities, ability => ability.AbilityKey == "ability.half-damage-from-incoming-neuronics");
        Assert.Contains(snapshot.Abilities, ability => ability.AbilityKey == "ability.neuronic-telekinesis"
            && ability.AbilityType == AbilityType.AtWill);
        Assert.Equal(0, Rank(snapshot, "Telekinesis"));
        Assert.Equal(2, Rank(snapshot, "Greater Telekinesis"));
    }

    [Fact]
    public async Task MasterScoutKeepsIndependentChoicesAndAppliesRankIncreaseBeforeRounding()
    {
        var draft = new CharacterDraft { Class = "Pathfinder", MultiClassLevels = { ["Master Scout"] = 4 } };
        draft.MultiClassChoiceSelections["Master Scout::standard-scout-1"] = "Stealth";
        draft.MultiClassChoiceSelections["Master Scout::standard-scout-2"] = "Athlete";
        draft.MultiClassChoiceSelections["Master Scout::standard-scout-rank-increase-3"] = "Stealth";
        draft.MultiClassChoiceSelections["Master Scout::standard-scout-4"] = "Combat-Wary";
        var snapshot = await BattleboardInnateCalculator.ResolveAcquisitionsAsync(draft, []);
        Assert.Equal(2, Rank(snapshot, "Stealth"));
        Assert.Equal(2, Rank(snapshot, "Athlete"));
        var combatWary = Assert.Single(snapshot.Abilities, ability => ability.AbilityKey == "ability.combat-wary");
        Assert.True(AbilityDraftBuilder.TryResolveFrequencySkillRank(combatWary, out var skillLevels));
        Assert.Equal(4, skillLevels);
        Assert.Equal(4, draft.MultiClassChoiceSelections.Count);
    }

    [Fact]
    public async Task MasterScoutCanImproveExistingBaseSkillWithCapWithoutPersistingDerivedCounts()
    {
        var draft = new CharacterDraft { Class = "Pathfinder", MultiClassLevels = { ["Master Scout"] = 3 } };
        draft.MultiClassChoiceSelections["Master Scout::standard-scout-rank-increase-3"] = "Stealth";
        var skill = new AbilityDraft
        {
            Name = "Stealth", AbilityKey = "ability.stealth", AbilityType = AbilityType.Innate,
            LevelGained = 2, ApplicableLevel = 12, Frequency = "4"
        };
        draft.Abilities.Add(skill);
        draft.Innates.Add(new() { Name = "Stealth", Rank = 3 });
        var boosted = await BattleboardInnateCalculator.ResolveAcquisitionsAsync(draft, []);
        Assert.True(AbilityDraftBuilder.TryResolveFrequencySkillRank(
            Assert.Single(boosted.Abilities, ability => ability.Name == "Stealth"), out var rank));
        Assert.Equal(12, rank);
        Assert.Equal(3, Rank(boosted, "Stealth"));
        Assert.Equal(12, skill.ApplicableLevel);
        Assert.Equal(3, Assert.Single(draft.Innates).Rank);

        skill.ApplicableLevel = 13;
        var capped = await BattleboardInnateCalculator.ResolveAcquisitionsAsync(draft, []);
        Assert.Same(skill, Assert.Single(capped.Abilities, ability => ability.Name == "Stealth"));
    }

    private static int Rank(ResolvedBattleboardAcquisitions result, string name)
        => result.Innates.Where(innate => innate.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Sum(innate => innate.Rank);

    [Fact]
    public async Task MasterScoutRejectsDuplicateStandardSlotsAndAllowsRepeatableSelectedSpendRankPurchases()
    {
        var draft = new CharacterDraft { Class = "Pathfinder", Points = 649, MultiClassLevels = { ["Master Scout"] = 6 } };
        draft.MultiClassChoiceSelections["Master Scout::standard-scout-1"] = "Stealth";
        draft.MultiClassChoiceSelections["Master Scout::standard-scout-2"] = "Stealth";
        draft.MultiClassChoiceSelections["Master Scout::standard-scout-4"] = "Athlete";
        var starter = await BattleboardInnateCalculator.ResolveAcquisitionsAsync(draft, []);
        Assert.Equal(2, Rank(starter, "Stealth"));
        Assert.Single(starter.Abilities, ability => ability.Name == "Stealth");
        Assert.Null(await MultiClassAcquisitionResolver.GetAvailableMasterScoutPurchaseAsync(draft));
        draft.Points = 650;
        draft.MultiClassLevels["Master Scout"] = 5;
        Assert.Null(await MultiClassAcquisitionResolver.GetAvailableMasterScoutPurchaseAsync(draft));

        draft.MultiClassLevels["Master Scout"] = 6;
        var offer = await MultiClassAcquisitionResolver.GetAvailableMasterScoutPurchaseAsync(draft);
        Assert.NotNull(offer);
        Assert.Equal(70, offer.Terms.Cost);
        Assert.DoesNotContain(offer.TalentOptions, option => option.Key == "Bandaging");
        var first = await MultiClassAcquisitionResolver.PurchaseMasterScoutRanksAsync(draft, "Stealth");
        var increased = await BattleboardInnateCalculator.ResolveAcquisitionsAsync(draft, []);
        Assert.Equal(3, Rank(increased, "Stealth"));
        Assert.Equal(9, StealthLevels(increased));
        await MultiClassAcquisitionResolver.PurchaseMasterScoutRanksAsync(draft, "Stealth");
        var reloaded = JsonSerializer.Deserialize<CharacterDraft>(JsonSerializer.Serialize(draft))!;
        Assert.Equal(140, MultiRaceTalentResolver.GetPointsSpent(reloaded));
        Assert.Equal(12, StealthLevels(await BattleboardInnateCalculator.ResolveAcquisitionsAsync(reloaded, [])));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            MultiClassAcquisitionResolver.PurchaseMasterScoutRanksAsync(reloaded, "Stealth"));

        var spends = new CharacterSpendService();
        var originalSpend = reloaded.SelectedSpendName;
        spends.Create(reloaded, "Untrained");
        Assert.Equal(6, StealthLevels(await BattleboardInnateCalculator.ResolveAcquisitionsAsync(reloaded, [])));
        var selected = spends.Select(reloaded, originalSpend);
        spends.RemoveEntries(selected, [first.Id]);
        Assert.Equal(70, MultiRaceTalentResolver.GetPointsSpent(reloaded));
        Assert.Equal(9, StealthLevels(await BattleboardInnateCalculator.ResolveAcquisitionsAsync(reloaded, [])));

        reloaded.MultiClassChoiceSelections.Remove("Master Scout::standard-scout-1");
        reloaded.MultiClassChoiceSelections.Remove("Master Scout::standard-scout-2");
        Assert.Equal(0, Rank(await BattleboardInnateCalculator.ResolveAcquisitionsAsync(reloaded, []), "Stealth"));

        static int StealthLevels(ResolvedBattleboardAcquisitions snapshot)
        {
            var ability = Assert.Single(snapshot.Abilities, ability => ability.Name == "Stealth");
            Assert.True(AbilityDraftBuilder.TryResolveFrequencySkillRank(ability, out var levels));
            return levels;
        }
    }
}
