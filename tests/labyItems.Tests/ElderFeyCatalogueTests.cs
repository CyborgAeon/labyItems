using labyItems.Models.Rules;
using labyItems.Services;
using labyItems.Services.Specialisations;
using Xunit;

namespace labyItems.Tests;

public sealed class ElderFeyCatalogueTests : ServiceTestBase
{
    [Fact]
    public async Task CataloguePreservesThePublishedTalentSlotsAndIndependentKeys()
    {
        var index = await SpecialisationDefinitionRepository.GetIndexAsync();
        foreach (var (tier, level, count) in new[] { ("minor", 3, 31), ("major", 6, 26) })
        {
            var choice = index.ChoiceSetTemplates[$"choice.multi-race.elder-fey.{tier}"];
            Assert.Equal(new[] { level }, choice.Levels.ToArray());
            Assert.Equal(count, choice.Options.Count);
            Assert.Equal(count, choice.Options.Select(option => option.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.Equal(new[] { "Earthpower", "Magical", "Neuronic", "Physical", "Spiritual" },
                choice.Options.Select(option => option.Metadata["Category"]).Distinct().Order().ToArray());
        }
    }

    [Fact]
    public async Task CatalogueKeepsProgressionSeparateFromPostSixthPurchaseTerms()
    {
        var index = await SpecialisationDefinitionRepository.GetIndexAsync();
        var minor = index.ChoiceSetTemplates["choice.multi-race.elder-fey.minor"];
        var major = index.ChoiceSetTemplates["choice.multi-race.elder-fey.major"];
        var spell = Assert.Single(minor.Options.Single(option => option.Key == "Any 2nd Standard Spell Innate").Grants);
        Assert.NotNull(spell.DynamicSelection);
        Assert.Equal(RuleCatalogueKind.Spell, spell.DynamicSelection.Catalogue);
        Assert.True(spell.DynamicSelection.ExactLevel);
        Assert.True(spell.DynamicSelection.RestrictToPath);
        Assert.Equal(2, spell.DynamicSelection.Level);
        Assert.Equal(1, spell.Ability.Progression!.ResolveCount(3));
        Assert.Equal(3, spell.Ability.Progression.ResolveCount(6));
        Assert.Equal(20, spell.AdditionalPurchase!.Cost);
        Assert.False(spell.AdditionalPurchase.AllowsPurchase(5, 0));

        var auric = Assert.Single(minor.Options.Single(option => option.Key == "Auric Colour x2/Level").Grants);
        Assert.Equal("ability.auric-colour-innate", auric.Ability.Key);
        Assert.Null(auric.Ability.Count);
        Assert.Equal(12, auric.Ability.Progression!.ResolveCount(6));
        Assert.Equal("ability.auric-colour", auric.AdditionalPurchase!.ConvertToAbilityRef);
        Assert.True(auric.AdditionalPurchase.AllowsPurchase(6, 0));
        Assert.False(auric.AdditionalPurchase.AllowsPurchase(6, 1));

        var crush = Assert.Single(major.Options.Single(option => option.Key == "Psychic Crush x4/Day").Grants);
        Assert.Equal("ability.psychic-crush", crush.Ability.Key);
        Assert.Equal(4, crush.Ability.Count);
        Assert.Equal(30, crush.AdditionalPurchase!.Cost);
        Assert.True(crush.AdditionalPurchase.AllowsPurchase(6, 5));
        Assert.False(crush.AdditionalPurchase.AllowsPurchase(6, 6));
    }

    [Fact]
    public async Task ConsolidatedReferencesResolveBothStaminaAliasesAndPackagedNeuronicRule()
    {
        var index = await SpecialisationDefinitionRepository.GetIndexAsync();
        Assert.Equal("ability.6-2-stamina", index.AbilityReferences["ability.6-2-stamina.1"].Key);
        Assert.Equal("ability.6-2-stamina", index.AbilityReferences["ability.6-2-stamina.2"].Key);

        var resolution = await RuleCatalogueService.ResolveAbilityAsync("ability.psychic-crush");
        Assert.Contains(resolution.Links, link => link.To.Catalogue == RuleCatalogueKind.Neuronic
            && link.To.Name == "Psychic Crush");
    }
}
