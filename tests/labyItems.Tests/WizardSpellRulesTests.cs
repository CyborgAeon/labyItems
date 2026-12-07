using labyItems.Helpers;
using labyItems.Models.Enums;
using labyItems.Services;
using Xunit;

namespace labyItems.Tests;

public sealed class WizardSpellRulesTests
{
    [Theory]
    [InlineData(0, 1)]
    [InlineData(250, 4)]
    [InlineData(999, 10)]
    [InlineData(1000, 12)]
    public void TeachingScrollSlots_AreBasedOnWholeSlotsAtCurrentTable(int points, int expected)
        => Assert.Equal(expected, CharacterProgressionTables.GetTeachingScrollSlots(points));

    [Theory]
    [InlineData(MagicColours.Black, true)]
    [InlineData(MagicColours.Brown, true)]
    [InlineData(MagicColours.White, false)]
    [InlineData(MagicColours.Blue, false)]
    [InlineData(MagicColours.Red, false)]
    [InlineData(MagicColours.Grey, true)]
    public void SecondColour_RespectsNeutralEvilAlignment(MagicColours colour, bool expected)
    {
        var alignment = new Alignment(OrderAxis.Neutral, MoralAxis.Evil);
        Assert.Equal(expected, WizardSpellRules.CanChooseSecondColour(colour, Array.Empty<MagicColours>(), alignment, false));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReviewHandbookGreyEntries_OnlyIncludesOwnedHandbookTiers(bool ownsGrey)
    {
        var catalogue = new List<SpellService.SpellRaw>
        {
            new() { name = "Cantrip", level = 0, colour = "Grey" },
            new() { name = "Handbook VIII", level = 8, colour = "Grey" },
            new() { name = "Handbook X", level = 10, colour = "Grey" },
            new() { name = "Specialist", level = 5, colour = "Grey", isAdvanced = true },
            new() { name = "Coloured spell", level = 5, colour = "Red" }
        };

        var entries = WizardSpellRules.BuildReviewHandbookGreyEntries(catalogue, ownsGrey);
        Assert.Equal(ownsGrey
            ? new[] { "Cantrip", "Handbook VIII", "Handbook X" }
            : new[] { "Cantrip", "Handbook VIII" },
            entries.Select(entry => entry.Name));
    }

    [Fact]
    public void SecondColour_RejectsOppositesEvenForFaeries()
    {
        Assert.False(WizardSpellRules.CanChooseSecondColour(MagicColours.Brown, [MagicColours.Blue], null, true));
        Assert.False(WizardSpellRules.CanChooseSecondColour(MagicColours.White, [MagicColours.Black], null, true));
        Assert.True(WizardSpellRules.CanChooseSecondColour(MagicColours.White, [MagicColours.Blue], null, true));
        Assert.True(WizardSpellRules.CanChooseSecondColour(MagicColours.Grey, [MagicColours.Blue, MagicColours.Brown], null, false));
    }

    [Fact]
    public void GreyWizard_GetsAllHandbookLevelsButNoAdvancedSpells()
    {
        var spells = new List<SpellService.SpellRaw>
        {
            new() { name = "Grey Nine", level = 9, colour = "Grey", isAdvanced = false },
            new() { name = "Advanced Grey", level = 2, colour = "Grey", isAdvanced = true }
        };

        var entries = WizardSpellRules.BuildBaseSpellEntries(spells, ["Grey"], includeGreyBonus: false);
        Assert.Equal("Grey Nine", Assert.Single(entries).Name);
    }

    [Fact]
    public void BuildBaseSpellEntries_WithoutAColour_DoesNotGrantEverySpell()
    {
        var spells = new List<SpellService.SpellRaw>
        {
            new() { name = "Red Spell", level = 1, colour = "Red", isAdvanced = false }
        };

        Assert.Empty(WizardSpellRules.BuildBaseSpellEntries(spells, Array.Empty<string>(), includeGreyBonus: false));
    }

    [Fact]
    public void BuildBaseSpellEntries_Includes_All_NonAdvanced_And_Assigns_Selected_Colour()
    {
        var spells = new List<SpellService.SpellRaw>
        {
            new() { name = "Elemental Warding", level = 1, colour = "All", isAdvanced = false },
            new() { name = "Elemental Warding (Advanced)", level = 6, colour = "All", isAdvanced = true }
        };

        var result = WizardSpellRules.BuildBaseSpellEntries(spells, new[] { "White" }, includeGreyBonus: false);

        var entry = Assert.Single(result, s => s.Name == "Elemental Warding");
        Assert.Equal("White", entry.Colour);
        Assert.DoesNotContain(result, s => s.Name == "Elemental Warding (Advanced)");
    }

    [Fact]
    public void SpellMatchesWizardSelection_Ele_Matches_Elemental_Colours()
    {
        Assert.True(WizardSpellRules.SpellMatchesWizardSelection("Ele", "Red"));
        Assert.False(WizardSpellRules.SpellMatchesWizardSelection("Ele", "Sorcorial"));
    }

    [Fact]
    public void SpellMatchesWizardSelection_EleAndSoc_Matches_Elemental_And_Sorcorial()
    {
        Assert.True(WizardSpellRules.SpellMatchesWizardSelection("Ele & Soc.", "Green"));
        Assert.True(WizardSpellRules.SpellMatchesWizardSelection("Ele & Soc.", "Sorcorial"));
    }

    [Fact]
    public void SpellMatchesWizardSelection_EleBarGrey_Excludes_Grey()
    {
        Assert.True(WizardSpellRules.SpellMatchesWizardSelection("Ele bar Grey", "Red"));
        Assert.False(WizardSpellRules.SpellMatchesWizardSelection("Ele bar Grey", "Grey"));
    }

    [Fact]
    public void BuildBaseSpellEntries_Assigns_Selected_Elemental_Colour_For_EleAndSoc()
    {
        var spells = new List<SpellService.SpellRaw>
        {
            new() { name = "Palewise's Reforge The Fallen Child", level = 4, colour = "Ele & Soc.", isAdvanced = false }
        };

        var result = WizardSpellRules.BuildBaseSpellEntries(spells, new[] { MagicColours.Green.ToString() }, includeGreyBonus: false);

        var entry = Assert.Single(result);
        Assert.Equal("Palewise's Reforge The Fallen Child", entry.Name);
        Assert.Equal(MagicColours.Green.ToString(), entry.Colour);
    }

    [Fact]
    public void BuildBaseSpellEntries_Includes_Sorcery_When_Sorcorial_Selected()
    {
        var spells = new List<SpellService.SpellRaw>
        {
            new() { name = "Sorcery Bolt", level = 2, colour = "Sorcery", isAdvanced = false },
            new() { name = "Elemental Bolt", level = 2, colour = "Red", isAdvanced = false }
        };

        var result = WizardSpellRules.BuildBaseSpellEntries(spells, new[] { "Sorcorial" }, includeGreyBonus: false);

        Assert.Single(result);
        Assert.Equal("Sorcery Bolt", result[0].Name);
    }

    [Fact]
    public void BuildBaseSpellEntries_GreyBonus_Includes_UpTo_Level8_Only()
    {
        var spells = new List<SpellService.SpellRaw>
        {
            new() { name = "Grey Eight", level = 8, colour = "Grey", isAdvanced = false },
            new() { name = "Grey Nine", level = 9, colour = "Grey", isAdvanced = false }
        };

        var result = WizardSpellRules.BuildBaseSpellEntries(spells, new[] { "Green" }, includeGreyBonus: true);

        Assert.Contains(result, entry => entry.Name == "Grey Eight");
        Assert.DoesNotContain(result, entry => entry.Name == "Grey Nine");
    }

    [Fact]
    public void BuildSorcererSpellEntries_Uses_Explicit_Sorcerer_List()
    {
        var spells = new List<SpellService.SpellRaw>
        {
            new() { name = "Detect Magic", level = 0, colour = "Grey", isAdvanced = false },
            new() { name = "Dispel Magic I", level = 1, colour = "Grey", isAdvanced = false },
            new() { name = "Dispel Magic X", level = 10, colour = "Grey", isAdvanced = false },
            new() { name = "Dispel Magic XI", level = 11, colour = "Grey", isAdvanced = true },
            new() { name = "See Through Magical Darkness (Self)", level = 3, colour = "Grey", isAdvanced = false },
            new() { name = "See Through Magical Darkness (Other)", level = 4, colour = "White", isAdvanced = false },
            new() { name = "Animate Scarecrow", level = 4, colour = "Black", isAdvanced = false },
            new() { name = "Unseen Servant", level = 4, colour = "Green", isAdvanced = false },
            new() { name = "Summon Undine", level = 4, colour = "Green", isAdvanced = false },
            new() { name = "Talk to Elementals", level = 8, colour = "Grey", isAdvanced = true },
            new() { name = "Silence", level = 6, colour = "Grey", isAdvanced = false },
            new() { name = "Sword of Power", level = 6, colour = "Red", isAdvanced = false },
            new() { name = "Summon Gnome 'Child'", level = 6, colour = "Brown", isAdvanced = false },
            new() { name = "Summon Elemental 'Child'", level = 8, colour = "Grey", isAdvanced = false },
            new() { name = "Summon Sprite 'Lord'", level = 10, colour = "White", isAdvanced = false },
            new() { name = "Summon Elemental 'Champion'", level = 12, colour = "Ele bar Grey", isAdvanced = true },
            new() { name = "Dancing Venom Sword", level = 8, colour = "Black", isAdvanced = false },
            new() { name = "Sorcery Bolt", level = 2, colour = "Sorcery", isAdvanced = false }
        };

        var result = WizardSpellRules.BuildSorcererSpellEntries(spells);
        var names = result.Select(entry => entry.Name).OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToList();
        var expectedNames = new[]
        {
            "Animate Scarecrow",
            "Dancing Venom Sword",
            "Detect Magic",
            "Dispel Magic I",
            "Dispel Magic X",
            "See Through Magical Darkness (Self)",
            "Silence",
            "Summon Elemental 'Child'",
            "Summon Gnome 'Child'",
            "Summon Sprite 'Lord'",
            "Summon Undine",
            "Sword of Power",
            "Talk to Elementals",
            "Unseen Servant"
        }.OrderBy(name => name, StringComparer.OrdinalIgnoreCase);

        Assert.Equal(expectedNames, names);
        Assert.Contains(result, entry => entry.Name == "Talk to Elementals" && entry.IsAdvanced);
    }
}
