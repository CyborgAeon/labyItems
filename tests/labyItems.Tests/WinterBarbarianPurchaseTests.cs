using System.Text.Json;
using ClosedXML.Excel;
using labyItems.Models.Characters;
using labyItems.Services;
using Xunit;

namespace labyItems.Tests;

public sealed class WinterBarbarianPurchaseTests : ServiceTestBase
{
    [Fact]
    public async Task HumanLifeUpgradeIsPurchasedOnceAfterLevelSixAndFollowsTheSelectedSpend()
    {
        var draft = new CharacterDraft
        {
            Name = "Winter Barbarian fixture",
            Class = "Archer",
            Race = "Elf",
            MultiRaceKey = "Winter Barbarian",
            MultiRaceLevel = 5,
            TBLP = 45,
            Loc = 15
        };
        Assert.Empty(await MultiRaceTalentResolver.GetAvailablePurchasesAsync(draft));

        // Evolution — Races p. 99 grants eighth-level Human life for 100 points after completing level six.
        draft.MultiRaceLevel = 6;
        var offer = Assert.Single(await MultiRaceTalentResolver.GetAvailablePurchasesAsync(draft));
        Assert.Equal("Eighth-Level Human Life", offer.Label);
        Assert.Equal(100, offer.Terms.Cost);
        var purchase = await MultiRaceTalentResolver.PurchaseAsync(draft, offer.Id, null);
        Assert.Equal(100, MultiRaceTalentResolver.GetPointsSpent(draft));
        Assert.Empty(await MultiRaceTalentResolver.GetAvailablePurchasesAsync(draft));

        var reloaded = JsonSerializer.Deserialize<CharacterDraft>(JsonSerializer.Serialize(draft))!;
        await AssertLifeAsync(reloaded, 51, 17);
        var reviewBaseLife = await MultiRaceBaseLifeResolver.ResolvePurchasedReplacementAsync(reloaded);
        var review = CharacterLifeBreakdown.Build([new LifeScalePoint(45, 15)], [], reviewBaseLife);
        Assert.Equal("51/17", review[^1].RunningTotal);

        var outputPath = await new BattleboardExportService(_ => []).ExportAsync(reloaded);
        using var workbook = new XLWorkbook(outputPath);
        Assert.Equal(51, workbook.Worksheet("BBoard").Cell("C3").GetValue<int>());
        Assert.Equal(17, workbook.Worksheet("BBoard").Cell("W3").GetValue<int>());

        var spends = new CharacterSpendService();
        spends.Create(reloaded, "No upgrade");
        await AssertLifeAsync(reloaded, 45, 15);
        var upgradedSpend = spends.Select(reloaded, CharacterSpendService.DefaultSpendName);
        await AssertLifeAsync(reloaded, 51, 17);
        reloaded.MultiRaceLevel = 5;
        await AssertLifeAsync(reloaded, 45, 15);
        reloaded.MultiRaceLevel = 6;
        spends.RemoveEntries(upgradedSpend, [purchase.Id]);
        await AssertLifeAsync(reloaded, 45, 15);
    }

    private static async Task AssertLifeAsync(CharacterDraft draft, int body, int location)
    {
        var acquisitions = await BattleboardInnateCalculator.ResolveAcquisitionsAsync(draft, []);
        var life = await BattleboardLifeCalculator.CalculateResolvedAsync(draft, [], acquisitions.Abilities);
        Assert.Equal(body, life.BaseTblp);
        Assert.Equal(location, life.BaseLoc);
        Assert.Equal(body, life.TotalTblp);
        Assert.Equal(location, life.TotalLoc);
        Assert.Equal(45, draft.TBLP);
        Assert.Equal(15, draft.Loc);
    }
}
