using System.Text.Json;
using ClosedXML.Excel;
using labyItems.Models.Characters;
using labyItems.Models.Rules;
using labyItems.Services;
using Xunit;

namespace labyItems.Tests;

public sealed class PowerAllocationResolverTests : ServiceTestBase
{
    [Theory]
    [InlineData("Elemental Student", 1, 3, 4)]
    [InlineData("Focal Mage", 6, 18, 24)]
    [InlineData("Devout Druid", 3, 12, 16)]
    [InlineData("Devout Druid", 6, 24, 32)]
    [InlineData("Devout Priest", 6, 18, 24)]
    [InlineData("Arch-Druid", 6, 36, 48)]
    [InlineData("Arch-Mage", 4, 24, 32)]
    public async Task ResolvesPublishedCumulativeAlternatives(string source, int level, int pool, int budget)
    {
        var definition = await GetDefinitionAsync(source);
        var draft = new CharacterDraft();
        var noPowers = new Dictionary<string, int>();

        var points = PowerAllocationResolver.Resolve(definition, level, false, noPowers, [], draft);
        Assert.NotNull(points);
        Assert.Equal(pool, points.PoolAmount);
        Assert.Equal(0, points.InnateBudget);

        var innates = PowerAllocationResolver.Resolve(definition, level, true, noPowers, [], draft);
        Assert.NotNull(innates);
        Assert.Equal(0, innates.PoolAmount);
        Assert.Equal(budget, innates.InnateBudget);
        Assert.Equal(budget, innates.RemainingBudget);
    }

    [Fact]
    public async Task ElementalStudentBudgetRejectsAdvancedAndUnownedPowersAndConflictingMode()
    {
        var definition = await GetDefinitionAsync("Elemental Student");
        var draft = new CharacterDraft();
        var standard = Spell("known", 3);
        var advanced = Spell("advanced", 1, advanced: true);
        var known = new[] { standard, advanced };

        var result = PowerAllocationResolver.Resolve(definition, 2, true, new Dictionary<string, int> { ["known"] = 2 },
            known, draft);
        Assert.NotNull(result);
        Assert.Equal(8, result.InnateBudget);
        Assert.Equal(2, result.RemainingBudget);
        Assert.Equal(2, result.InnateUses["known"]);
        Assert.True(definition.PoolDoesNotStackWithMultiClass);
        Assert.True(definition.PoolDoesNotStackWithMultiRace);

        Assert.Null(PowerAllocationResolver.Resolve(definition, 2, false, new Dictionary<string, int> { ["known"] = 1 }, known, draft));
        Assert.Null(PowerAllocationResolver.Resolve(definition, 2, true, new Dictionary<string, int> { ["known"] = 3 }, known, draft));
        Assert.Null(PowerAllocationResolver.Resolve(definition, 2, true, new Dictionary<string, int> { ["unknown"] = 1 }, known, draft));
        Assert.Null(PowerAllocationResolver.Resolve(definition, 2, true, new Dictionary<string, int> { ["advanced"] = 1 }, known, draft));
        Assert.Null(PowerAllocationResolver.Resolve(definition, 0, true, new Dictionary<string, int>(), known, draft));
    }

    [Fact]
    public async Task ScopedAllocationRequiresTreeOrSphereEligibility()
    {
        var definition = await GetDefinitionAsync("Spiritual Celebrant");
        var draft = new CharacterDraft();
        var miracle = new DynamicPowerOption("bless", "Bless", 3, RuleCatalogueKind.Miracle, null,
            null, "", "Good", "Minor Benediction", false, []);
        var picks = new Dictionary<string, int> { ["bless"] = 1 };

        var unrelated = miracle with { Name = "Halt", Sphere = "Universal", Alignment = "Neutral" };
        Assert.Null(PowerAllocationResolver.Resolve(definition, 1, true, picks, [unrelated], draft));
        var allocation = PowerAllocationResolver.Resolve(definition, 1, true, picks, [miracle], draft,
            (scope, power) => scope == "Benediction Tree or Sphere miracles" && power.Sphere == "Minor Benediction");
        Assert.NotNull(allocation);
        Assert.Equal(1, allocation.RemainingBudget);
    }

    [Fact]
    public async Task SpecialistAllocationIncludesHandbookTreeAndSphereAndRejectsUnrelatedPowers()
    {
        var draft = new CharacterDraft
        {
            Class = "Priest",
            MultiClassLevels = { ["Spiritual Celebrant"] = 2 },
            PowerPools = { ["Spirits"] = 40 },
            MiracleLists = [new() { Entries =
                [new() { Name = "Bless", Alignment = "Good", Power = 3, Sphere = "Universal" },
                 new() { Name = "Halt", Alignment = "Neutral", Power = 1, Sphere = "Universal" }] }]
        };

        var offer = Assert.Single(await CharacterPowerAllocationService.GetOffersAsync(draft));
        var blessing = Assert.Single(offer.CastablePowers);
        Assert.Equal("Bless", blessing.Name);
        var spherePower = blessing with { Id = "sphere", Name = "Strengthen the Spirit", Sphere = "Major Benediction", IsAdvanced = true };
        Assert.True(MiracleAllocationScope.Includes(offer.Definition.InnateScope!, spherePower));

        draft.DailyPowerAllocations[offer.Source] = new() { ChooseInnates = true, Uses = { [blessing.Id] = 2 } };
        var innates = await BattleboardInnateCalculator.ResolveAcquisitionsAsync(draft, []);
        Assert.Equal(2, Assert.Single(innates.Innates, innate => innate.Name == "Bless").Rank);
        Assert.Equal(40, innates.EffectivePowerPools!["Spirits"]);

        draft.DailyPowerAllocations[offer.Source] = new();
        var pool = await BattleboardInnateCalculator.ResolveAcquisitionsAsync(draft, []);
        Assert.DoesNotContain(pool.Innates, innate => innate.Name == "Bless");
        Assert.Equal(40, pool.EffectivePowerPools!["Spirits"]);
        Assert.Contains(pool.Abilities, ability => ability.Name == "Spiritual Celebrant daily power"
            && ability.Effect!.Contains("+6 spirits", StringComparison.Ordinal));
    }

    [Fact]
    public async Task FocalMageOnlyScopesManaAndPriestlyBelieverHasNoPool()
    {
        var focal = await GetDefinitionAsync("Focal Mage");
        var believer = await GetDefinitionAsync("Priestly Believer");
        var draft = new CharacterDraft();
        var empty = new Dictionary<string, int>();
        var focalPoints = PowerAllocationResolver.Resolve(focal, 6, false, empty, [], draft);

        Assert.NotNull(focalPoints);
        Assert.Equal("Casting with the Primary Magical Focus for additional casting levels", focalPoints.Definition.PoolUseRestriction);
        Assert.Null(focal.InnateScope);
        Assert.Null(PowerAllocationResolver.Resolve(believer, 1, false, empty, [], draft));
    }

    [Fact]
    public async Task DailyAllocationReloadsIntoBothBoardProjectionsAndLosesAccessIfItsPowerIsRemoved()
    {
        var draft = new CharacterDraft
        {
            Name = "Elemental Student fixture",
            Race = "Human",
            Class = "Rogue",
            TBLP = 36,
            Loc = 12,
            MultiClassLevels = { ["Elemental Student"] = 2 },
            PowerPools = { ["Magic"] = 8 },
            SpellLists = [new() { IsBaseList = true, Entries =
                [new() { Name = "Ignite (Ranged)", Colour = "Red", Level = 1 }] }]
        };
        var offer = Assert.Single(await CharacterPowerAllocationService.GetOffersAsync(draft));
        var dart = Assert.Single(offer.CastablePowers);
        Assert.Equal("Ignite (Ranged)", dart.Name);
        draft.DailyPowerAllocations["Elemental Student"] = new() { ChooseInnates = true, Uses = { [dart.Id] = 3 } };
        draft = JsonSerializer.Deserialize<CharacterDraft>(JsonSerializer.Serialize(draft))!;

        var resolved = await BattleboardInnateCalculator.ResolveAcquisitionsAsync(draft, []);
        Assert.Equal(3, Assert.Single(resolved.Innates, ability => ability.Name == "Ignite [Ranged]").Rank);
        Assert.Equal(8, resolved.EffectivePowerPools!["Magic"]);

        draft.SpellLists.Clear();
        resolved = await BattleboardInnateCalculator.ResolveAcquisitionsAsync(draft, []);
        Assert.DoesNotContain(resolved.Innates, ability => ability.Name == "Ignite [Ranged]");

        draft.DailyPowerAllocations["Elemental Student"] = new();
        resolved = await BattleboardInnateCalculator.ResolveAcquisitionsAsync(draft, []);
        Assert.DoesNotContain(resolved.Innates, ability => ability.Name == "Ignite [Ranged]");
        Assert.Equal(14, resolved.EffectivePowerPools!["Magic"]);
        Assert.Equal(8, draft.PowerPools["Magic"]);

        var output = await new BattleboardExportService(_ => []).ExportAsync(draft);
        using var workbook = new XLWorkbook(output);
        Assert.Equal(14, workbook.Worksheet("BBoard").Cell("C17").GetValue<int>());

        draft.MultiClassLevels.Clear();
        resolved = await BattleboardInnateCalculator.ResolveAcquisitionsAsync(draft, []);
        Assert.Null(resolved.EffectivePowerPools);
    }

    [Fact]
    public async Task SimultaneousNonStackingManaPoolsUseTheLargestContribution()
    {
        var draft = new CharacterDraft
        {
            Class = "Wizard",
            MultiClassLevels = { ["Arch-Mage"] = 2, ["Focal Mage"] = 6 },
            PowerPools = { ["Magic"] = 36 },
            DailyPowerAllocations = { ["Arch-Mage"] = new(), ["Focal Mage"] = new() }
        };

        var resolved = await BattleboardInnateCalculator.ResolveAcquisitionsAsync(draft, []);
        Assert.Equal(48, resolved.EffectivePowerPools!["Magic"]);
        var focal = Assert.Single(resolved.Abilities, ability => ability.Name == "Focal Mage daily power");
        Assert.Contains("+18 mana", focal.Effect);
        Assert.Contains("Primary Magical Focus", focal.Effect);
    }

    private static async Task<PowerAllocationDefinition> GetDefinitionAsync(string key)
        => (await MultiClassService.GetCatalogAsync()).MultiClasses[key].PowerAllocation!;

    private static DynamicPowerOption Spell(string key, int cost, bool advanced = false)
        => new(key, key, cost, RuleCatalogueKind.Spell, null, null, "Red", "", "", advanced, []);
}
