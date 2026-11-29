using System.Text.Json;
using ClosedXML.Excel;
using labyItems.Models.Characters;
using labyItems.Services;
using Xunit;

namespace labyItems.Tests;

public sealed class ElementalStudentSpellResolverTests : ServiceTestBase
{
    [Fact]
    public async Task CantripSelectionsAreIndependentAndFollowTheMulticlassLevel()
    {
        var draft = new CharacterDraft { Class = "Rogue", MultiClassLevels = { ["Elemental Student"] = 2 } };
        var catalogue = await ElementalStudentSpellResolver.GetCatalogueAsync();
        var ignite = catalogue.Single(power => power.Name == "Ignite (Touch)" && power.Colour == "Red");
        var air = catalogue.Single(power => power.Name == "Puff of Air" && power.Colour == "Blue");
        var advanced = catalogue.Single(power => power.Name == "Magical Glimpse (Cantrip)");

        Assert.Equal(new[] { "cantrip-1", "cantrip-2" }, ElementalStudentSpellResolver.GetUnlockedSlots(draft));
        Assert.False(ElementalStudentSpellResolver.TrySelect(draft, "cantrip-1", advanced.Id, catalogue));
        Assert.True(ElementalStudentSpellResolver.TrySelect(draft, "cantrip-1", ignite.Id, catalogue));
        Assert.False(ElementalStudentSpellResolver.TrySelect(draft, "cantrip-2", ignite.Id, catalogue));
        Assert.True(ElementalStudentSpellResolver.TrySelect(draft, "cantrip-2", air.Id, catalogue));

        var reloaded = JsonSerializer.Deserialize<CharacterDraft>(JsonSerializer.Serialize(draft))!;
        var board = await BattleboardInnateCalculator.ResolveAcquisitionsAsync(reloaded, []);
        Assert.Equal(new[] { ignite.Id, air.Id }, board.AdditionalCastableSpells.Select(spell => spell.Id));
        Assert.DoesNotContain(board.Innates, innate => innate.Name == ignite.Name || innate.Name == air.Name);

        reloaded.MultiClassLevels["Elemental Student"] = 1;
        ElementalStudentSpellResolver.RemoveLockedSelections(reloaded);
        Assert.Single(reloaded.ElementalStudentSpellSelections);
        Assert.Equal(ignite.Id, Assert.Single((await ElementalStudentSpellResolver.ResolveAsync(reloaded)).Values).Id);
    }

    [Fact]
    public async Task AdvancedDependentGlyphNeedsTheChosenStandardGlyphColourAndStopsAtSix()
    {
        var draft = new CharacterDraft { Name = "Elemental Student fixture", Class = "Rogue", MultiClassLevels = { ["Elemental Student"] = 5 } };
        var catalogue = await ElementalStudentSpellResolver.GetCatalogueAsync();
        var standard = catalogue.Single(power => power.Name == "Ignite (Ranged)" && power.Colour == "Red");
        var redAdvanced = catalogue.Single(power => power.Name == "Fire Trick" && power.Colour == "Red");
        var blue = catalogue.Single(power => power.Name == "Blink" && power.Colour == "Blue");
        var highRed = catalogue.First(power => power.Colour == "Red" && power.Level > 6);

        Assert.Empty(ElementalStudentSpellResolver.GetOptions(draft, "dependent-glyph", catalogue));
        Assert.False(ElementalStudentSpellResolver.TrySelect(draft, "standard-glyph", redAdvanced.Id, catalogue));
        Assert.True(ElementalStudentSpellResolver.TrySelect(draft, "standard-glyph", standard.Id, catalogue));
        Assert.False(ElementalStudentSpellResolver.TrySelect(draft, "dependent-glyph", blue.Id, catalogue));
        Assert.False(ElementalStudentSpellResolver.TrySelect(draft, "dependent-glyph", highRed.Id, catalogue));
        Assert.True(ElementalStudentSpellResolver.TrySelect(draft, "dependent-glyph", redAdvanced.Id, catalogue));

        var allocation = Assert.Single(await CharacterPowerAllocationService.GetOffersAsync(draft));
        Assert.Contains(allocation.CastablePowers, power => power.Id == standard.Id);
        Assert.DoesNotContain(allocation.CastablePowers, power => power.Id == redAdvanced.Id);

        var path = await new BattleboardExportService(_ => []).ExportAsync(draft);
        using var workbook = new XLWorkbook(path);
        Assert.Contains(workbook.Worksheet("BBoard").CellsUsed(),
            cell => cell.GetString() == "Elemental Student – Fire Trick (Red) (6 mana)");

        Assert.True(ElementalStudentSpellResolver.TrySelect(draft, "standard-glyph", blue.Id, catalogue));
        Assert.False(draft.ElementalStudentSpellSelections.ContainsKey("dependent-glyph"));
        Assert.Equal(blue.Id, Assert.Single((await ElementalStudentSpellResolver.ResolveAsync(draft)).Values).Id);
    }
}
