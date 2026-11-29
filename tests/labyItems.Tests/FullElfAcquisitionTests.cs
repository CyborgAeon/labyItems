using ClosedXML.Excel;
using System.Text.Json;
using System.Text.Json.Serialization;
using labyItems.Models.Characters;
using labyItems.Models.Rules;
using labyItems.Services;
using Xunit;

namespace labyItems.Tests;

public sealed class FullElfAcquisitionTests : ServiceTestBase
{
    [Theory]
    [InlineData(1, 0, 0)]
    [InlineData(2, 2, 0)]
    [InlineData(3, 3, 1)]
    [InlineData(5, 5, 2)]
    [InlineData(6, 8, 4)]
    public async Task LightElfUsesItsOriginalColourAndPublishedLevelProgression(int level, int light, int ranged)
    {
        var draft = CreateDraft(level);
        draft.MultiRaceChoiceSelections["choice.elfcolourabilities.mapped"] = "Earth";

        var snapshot = await BattleboardInnateCalculator.ResolveAcquisitionsAsync(draft, []);

        Assert.Equal(light, AssertRank(snapshot, "Body of Light"));
        Assert.Equal(ranged, AssertRank(snapshot, "Light Ranged"));
        Assert.Equal(0, AssertRank(snapshot, "Body of Stone"));
        Assert.Equal(level == 6, snapshot.Abilities.Any(ability => ability.AbilityType == AbilityType.Dac));
    }

    [Fact]
    public async Task EarlierTablePurchaseIsOnePoolUntilCompletionAndRevertsOnDowngrade()
    {
        var draft = CreateDraft(5);
        draft.Name = "Full Elf fixture";
        draft.Points = 1000;
        draft.AdvancementAbilities.Add("8|elven-innates-of-race-2");

        var snapshot = await BattleboardInnateCalculator.ResolveAcquisitionsAsync(draft, []);
        Assert.Equal(8, AssertRank(snapshot, "Body of Light"));
        Assert.Equal(4, AssertRank(snapshot, "Light Ranged"));

        draft.MultiRaceLevel = 6;
        snapshot = await BattleboardInnateCalculator.ResolveAcquisitionsAsync(draft, []);
        Assert.Equal(16, AssertRank(snapshot, "Body of Light"));
        Assert.Equal(8, AssertRank(snapshot, "Light Ranged"));

        draft = JsonSerializer.Deserialize<CharacterDraft>(JsonSerializer.Serialize(draft))!;
        var output = await new BattleboardExportService(_ => []).ExportAsync(draft);
        using (var workbook = new XLWorkbook(output))
        {
            var sheet = workbook.Worksheet("BBoard");
            var names = sheet.Range("B17:B54").Cells();
            Assert.Contains(names, cell => cell.GetString().Equals("Body of Light ×16", StringComparison.OrdinalIgnoreCase));
            var lightRanged = Assert.Single(names, cell => cell.GetString() == "Light Ranged");
            var row = lightRanged.Address.RowNumber;
            Assert.All(sheet.Range($"E{row}:L{row}").Cells(), cell =>
                Assert.NotEqual(XLColor.Black, cell.Style.Fill.BackgroundColor));
        }

        draft.MultiRaceKey = "";
        draft.MultiRaceLevel = 0;
        snapshot = await BattleboardInnateCalculator.ResolveAcquisitionsAsync(draft, []);
        Assert.Equal(8, AssertRank(snapshot, "Body of Light"));
        Assert.Equal(4, AssertRank(snapshot, "Light Ranged"));

        draft.Points = 999;
        snapshot = await BattleboardInnateCalculator.ResolveAcquisitionsAsync(draft, []);
        Assert.Empty(snapshot.Innates);
    }

    [Fact]
    public async Task ASeparateDoublePurchaseDoublesRacialInnatesAndDacOnlyWithoutTheEarlierPurchase()
    {
        using var evolution = JsonDocument.Parse(await ServiceHelper.ReadPackageTextAsync("evolution_classes/merged.json"));
        var option = evolution.RootElement.EnumerateArray().Single(entry =>
            entry.GetProperty("index").GetString() == "double-elven-innates");
        var options = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } };
        var rules = option.GetProperty("available").Deserialize<RuleClause[]>(options);
        var classes = new Dictionary<string, CharacterClassRecord>();
        var races = new Dictionary<string, PeopleRecord>();
        var availability = new AbilityAvailabilityService();
        var draft = CreateDraft(5);
        draft.Points = 1000;

        Assert.False(availability.IsAvailable(rules, draft, classes, races));
        draft.MultiRaceLevel = 6;
        Assert.True(availability.IsAvailable(rules, draft, classes, races));
        draft.AdvancementAbilities.Add("1|double-elven-innates");

        var snapshot = await BattleboardInnateCalculator.ResolveAcquisitionsAsync(draft, []);
        Assert.Equal(16, AssertRank(snapshot, "Body of Light"));
        Assert.Equal(2, ArmourBonusResolver.ResolveMaxPerSourceTotals(snapshot.Abilities).Dac);

        draft.AdvancementAbilities.Add("8|elven-innates-of-race-2");
        Assert.False(availability.IsAvailable(rules, draft, classes, races));
        snapshot = await BattleboardInnateCalculator.ResolveAcquisitionsAsync(draft, []);
        Assert.Equal(16, AssertRank(snapshot, "Body of Light"));
        Assert.Equal(1, ArmourBonusResolver.ResolveMaxPerSourceTotals(snapshot.Abilities).Dac);
    }

    [Fact]
    public async Task CompletionBecomesSpiritlessWithoutDestroyingSavedSpiritPoolsOrHalfSpiritAbility()
    {
        var draft = CreateDraft(6);
        draft.PowerPools = new() { ["Spirits"] = 9, ["Mana"] = 12 };
        draft.Abilities.Add(new AbilityDraft { Name = "Half-Spirit", AbilityKey = "ability.half-spirit" });

        var snapshot = await BattleboardInnateCalculator.ResolveAcquisitionsAsync(draft, []);
        Assert.DoesNotContain(snapshot.Abilities, ability => ability.AbilityKey == "ability.half-spirit");
        Assert.Contains(snapshot.Abilities, ability => ability.AbilityKey == "ability.spiritless");
        Assert.Equal(12, Assert.Single(Assert.IsAssignableFrom<IReadOnlyDictionary<string, int>>(snapshot.EffectivePowerPools)).Value);
        Assert.Equal(9, draft.PowerPools["Spirits"]);

        draft.MultiRaceLevel = 5;
        snapshot = await BattleboardInnateCalculator.ResolveAcquisitionsAsync(draft, []);
        Assert.Contains(snapshot.Abilities, ability => ability.AbilityKey == "ability.half-spirit");
        Assert.DoesNotContain(snapshot.Abilities, ability => ability.AbilityKey == "ability.spiritless");
        Assert.Null(snapshot.EffectivePowerPools);
    }

    private static CharacterDraft CreateDraft(int level) => new()
    {
        Race = "Half Elf",
        RaceSubtypeValue = "Light",
        Class = "Warrior",
        MultiRaceKey = "Full Elf",
        MultiRaceLevel = level
    };

    private static int AssertRank(ResolvedBattleboardAcquisitions snapshot, string name)
        => snapshot.Innates.SingleOrDefault(innate => innate.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Rank ?? 0;
}
