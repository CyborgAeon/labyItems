using labyItems.Models.Characters;
using labyItems.Models.Enums;
using labyItems.Models.Rules;
using labyItems.Services;
using System.Text.Json;
using Xunit;

namespace labyItems.Tests;

public sealed class PathPowerRulesTests : ServiceTestBase
{
    [Fact]
    public async Task CompletedPathCanBuyPublishedAdvancedManticCastingForItsOwnPowers()
    {
        var draft = new CharacterDraft
        {
            Path = new("Wizard", "Priest", 5, MagicColours.Red, MoralAxis.Good),
            SpellLists = [new() { Entries =
            [
                new() { Name = "Burn Wood", Level = 2, Colour = "Red", IsAdvanced = true },
                new() { Name = "Unpublished Fire", Level = 2, Colour = "Red", IsAdvanced = true }
            ] }],
            MiracleLists = [new() { Entries =
            [
                new() { Name = "Halt Undead", Power = 2, Alignment = "Good", Sphere = "Minor Dismissal", IsAdvanced = true }
            ] }]
        };
        Assert.Empty(PathPowerRules.GetAdvancedManticOffers(draft));
        draft.Path = draft.Path with { Level = 6 };
        Assert.Empty(await PathPowerRules.ResolveOwnedAdvancedManticPowersAsync(draft, []));
        var master = Assert.Single(PathPowerRules.GetAdvancedManticOffers(draft), option => option.Label == "Master of Red");
        var devotee = Assert.Single(PathPowerRules.GetAdvancedManticOffers(draft), option => option.Label == "Devotee of Power");
        Assert.Equal(250, master.Cost);
        Assert.Equal(250, devotee.Cost);
        PathPowerRules.PurchaseAdvancedManticEntitlement(draft, master.Key);
        Assert.Single(await PathPowerRules.ResolveOwnedAdvancedManticPowersAsync(draft, []), option => option.Name == "Burn Wood");
        Assert.False(PathPowerRules.CanCastAdvancedMantically(draft, true, "Blue", false));
        Assert.False(PathPowerRules.CanCastAdvancedMantically(draft, true, "Red", true));
        PathPowerRules.PurchaseAdvancedManticEntitlement(draft, devotee.Key);
        Assert.Empty(PathPowerRules.GetAdvancedManticOffers(draft));

        var reopened = JsonSerializer.Deserialize<CharacterDraft>(JsonSerializer.Serialize(draft))!;
        var options = await PathPowerRules.ResolveOwnedAdvancedManticPowersAsync(reopened, []);
        Assert.Equal(2, options.Count);
        Assert.Contains(options, power => power.Kind == RuleCatalogueKind.Miracle && power.Name == "Halt Undead");

        PathAcquisitionService.Remove(reopened);
        Assert.Empty(await PathPowerRules.ResolveOwnedAdvancedManticPowersAsync(reopened, []));
        Assert.Equal(0, MultiRaceTalentResolver.GetPointsSpent(reopened));
    }

    [Theory]
    [InlineData(MoralAxis.Good, "Halt", "Affects evil targets only.")]
    [InlineData(MoralAxis.Evil, "Stasis", "Affects goodly targets only.")]
    [InlineData(MoralAxis.Good, "Spirit Bolt", "Harms evil creatures only.")]
    [InlineData(MoralAxis.Evil, "Spirit Bolt", null)]
    [InlineData(MoralAxis.Good, "Remove Voice of Power", "Goodly with its normal effect.")]
    [InlineData(MoralAxis.Good, "Talk to Spirit", "Use with another goodly miracle.")]
    [InlineData(MoralAxis.Evil, "Control Skeleton", "Evil with its normal effect.")]
    [InlineData(MoralAxis.Good, "Power Meld", null)]
    public void OnlyPublishedNeutralMiraclesConvert(MoralAxis moral, string name, string? expectedCondition)
    {
        var path = new CharacterPathSelection("Wizard", "Priest", 6, MagicColours.Red, moral);
        Assert.Equal(expectedCondition != null, PathPowerRules.TryResolveOwnMiracle(path, name, "Neutral", out var condition));
        Assert.Equal(expectedCondition, condition);
        Assert.True(PathPowerRules.TryResolveOwnMiracle(null, name, "Neutral", out _));
    }

    [Fact]
    public void NativePowersKeepTheirPathRestrictions()
    {
        var path = new CharacterPathSelection("Wizard", "Priest", 1, MagicColours.Red, MoralAxis.Good);

        Assert.True(PathPowerRules.AllowsOwnSpell(path, "Red"));
        Assert.True(PathPowerRules.AllowsOwnSpell(path, "All"));
        Assert.False(PathPowerRules.AllowsOwnSpell(path, "Grey"));
        Assert.True(PathPowerRules.TryResolveOwnMiracle(path, "Dismiss Ghoul", "Goodly", out var condition));
        Assert.Null(condition);
        Assert.False(PathPowerRules.TryResolveOwnMiracle(path, "Weakness", "Evil", out _));
        Assert.True(PathPowerRules.CanCastStandardMantically(path, isAdvanced: false));
        Assert.False(PathPowerRules.CanCastStandardMantically(path, isAdvanced: true));
    }

    [Fact]
    public async Task SecondaryPriestPathGrantsBothLevelBasedPoolsWithoutStacking()
    {
        var draft = new CharacterDraft
        {
            Class = "Warrior",
            Path = new("Priest", "Wizard", 6, MagicColours.Red, MoralAxis.Good)
            {
                FromClass = "Warrior-Priest", ToClass = "Wizard"
            },
            MultiClassLevels = new(StringComparer.OrdinalIgnoreCase) { ["Warrior-Priest"] = 6, ["Wizard"] = 6 }
        };
        var classes = await ClassService.GetAllAsync();
        var pools = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["Magic"] = 8, ["Spirit"] = 32 };
        PathPowerRules.MergeStandardPathPools(draft, classes, pools, halveSpirit: false);
        Assert.Equal(42, pools["Magic"]);
        Assert.Equal(32, pools["Spirit"]);

        pools.Clear();
        PathPowerRules.MergeStandardPathPools(draft, classes, pools, halveSpirit: false);
        Assert.Equal(42, pools["Magic"]);
        Assert.Equal(18, pools["Spirit"]);
    }

    [Fact]
    public async Task RemovingPathStopsItsPoolContribution()
    {
        var draft = new CharacterDraft
        {
            Class = "Wizard",
            Path = new("Wizard", "Priest", 2, MagicColours.Red, MoralAxis.Good)
            {
                FromClass = "Wizard", ToClass = "Pure-Priest"
            },
            MultiClassLevels = new(StringComparer.OrdinalIgnoreCase) { ["Pure-Priest"] = 2 }
        };
        var classes = await ClassService.GetAllAsync();
        var pools = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["Magic"] = 72 };
        PathPowerRules.MergeStandardPathPools(draft, classes, pools, halveSpirit: false);
        Assert.Equal(10, pools["Spirit"]);
        Assert.Equal(72, pools["Magic"]);

        PathAcquisitionService.Remove(draft);
        pools.Remove("Spirit");
        PathPowerRules.MergeStandardPathPools(draft, classes, pools, halveSpirit: false);
        Assert.Single(pools);
    }
}
