using ClosedXML.Excel;
using System.Text.Json;
using labyItems.Models.Characters;
using labyItems.Services;
using Xunit;

namespace labyItems.Tests;

public sealed class SpiritualVesselPurchaseTests : ServiceTestBase
{
    [Fact]
    public async Task SpiritualNatureRequiresLevelSixAndRetainsItsQualifiedRuleAfterReload()
    {
        var draft = new CharacterDraft
        {
            Name = "Spiritual Vessel fixture",
            Class = "Priest",
            Race = "Human",
            MultiRaceKey = "Spiritual Vessel",
            MultiRaceLevel = 5
        };
        Assert.Empty(await MultiRaceTalentResolver.GetAvailablePurchasesAsync(draft));

        draft.MultiRaceLevel = 6;
        var offer = Assert.Single(await MultiRaceTalentResolver.GetAvailablePurchasesAsync(draft));
        Assert.Equal("Spiritual Nature", offer.Label);
        Assert.Equal(200, offer.Terms.Cost);
        var purchase = await MultiRaceTalentResolver.PurchaseAsync(draft, offer.Id, null);
        Assert.Empty(await MultiRaceTalentResolver.GetAvailablePurchasesAsync(draft));

        var reloaded = JsonSerializer.Deserialize<CharacterDraft>(JsonSerializer.Serialize(draft))!;
        var acquisitions = await BattleboardInnateCalculator.ResolveAcquisitionsAsync(reloaded, []);
        var ability = Assert.Single(acquisitions.Abilities, item => item.GrantInstanceId == purchase.Id);
        Assert.Equal(AbilityType.Static, ability.AbilityType);
        Assert.Contains("magic based mantics", ability.Effect!);
        Assert.Equal("Spiritual Nature – half effect from magic-based mantics", ability.BattleboardNameOverride);
        Assert.Empty(BattleboardAbilityEffectResolver.ResolveFallback([ability]).ResistanceMultipliers);

        var outputPath = await new BattleboardExportService(_ => []).ExportAsync(reloaded);
        using var workbook = new XLWorkbook(outputPath);
        Assert.Contains(workbook.Worksheet("BBoard").Range("N4:N54").Cells(),
            cell => cell.GetString() == ability.BattleboardNameOverride);

        var spends = new CharacterSpendService();
        spends.RemoveEntries(spends.GetOrCreateSelected(reloaded), [purchase.Id]);
        Assert.Empty(await MultiRaceTalentResolver.ResolveAbilitiesAsync(reloaded));
    }
}
