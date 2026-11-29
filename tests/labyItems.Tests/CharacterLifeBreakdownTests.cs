using labyItems.Models.Characters;
using labyItems.Services;
using labyItems.Services.Guilds;
using Xunit;

namespace labyItems.Tests;

public sealed class CharacterLifeBreakdownTests
{
    [Theory]
    [InlineData("6-2-guild-life", "Guild")]
    [InlineData("1st-stamina", "Tables")]
    public async Task Build_UsesSelectedLegionLife(string selected, string expectedSource)
    {
        const string guildName = "18th Imperial Legion";
        var guild = (await GuildsService.GetAllAsync())[guildName];
        var draft = new CharacterDraft { Points = 10, Guilds = [guildName] };
        draft.GuildGrantSelections[guildName] = new() { ["b.choice-1"] = [selected] };
        var resolution = GuildCharacterBenefitResolver.ResolveGrants(guild, draft, guildName);
        var abilities = resolution.Grants.SelectMany(grant =>
        {
            var parsed = AbilityDraftBuilder.ParseAbility(GuildCharacterBenefitResolver.MaterializeGrant(guild, grant), null);
            foreach (var ability in parsed)
                ability.Source = GuildCharacterBenefitResolver.GetGrantSource(guildName, grant);
            return parsed;
        }).ToList();
        var rows = CharacterLifeBreakdown.Build([new LifeScalePoint(49, 25)], abilities);
        var life = Assert.Single(rows.Skip(1));
        Assert.Equal(expectedSource, life.Source);
        Assert.Equal("6/2", life.Amount);
        Assert.Equal("55/27", life.RunningTotal);
    }

    [Fact]
    public void Build_ShowsLevelsAndSelectedGuildLife()
    {
        var levels = new[]
        {
            new LifeScalePoint(28, 14), new LifeScalePoint(31, 16),
            new LifeScalePoint(34, 17), new LifeScalePoint(37, 19),
            new LifeScalePoint(40, 20), new LifeScalePoint(43, 22),
            new LifeScalePoint(46, 23), new LifeScalePoint(49, 25)
        };
        var rows = CharacterLifeBreakdown.Build(levels,
        [
            new AbilityDraft { Name = "Legion life", AbilityType = AbilityType.Life, Source = "Guild:18th Imperial Legion", Amount = [6, 2] }
        ]);

        Assert.Equal(9, rows.Count);
        Assert.Equal("28/14", rows[0].Amount);
        Assert.Equal("49/25", rows[7].RunningTotal);
        Assert.Equal("Guild", rows[8].Source);
        Assert.Equal("6/2", rows[8].Amount);
        Assert.Equal("55/27", rows[8].RunningTotal);
    }

    [Fact]
    public void Build_SuppressesLowerGuildLifeAndStacksTables()
    {
        var rows = CharacterLifeBreakdown.Build([new LifeScalePoint(49, 25)],
        [
            new AbilityDraft { Name = "Smaller", AbilityType = AbilityType.Life, Source = "Guild:First", Amount = [6, 2] },
            new AbilityDraft { Name = "Larger", AbilityType = AbilityType.Life, Source = "Guild:Second", Amount = [9, 3] },
            new AbilityDraft { Name = "Stamina", AbilityType = AbilityType.Life, Source = "Tables", Amount = [6, 2] },
            new AbilityDraft { Name = "More stamina", AbilityType = AbilityType.Life, Source = "Tables", Amount = [3, 1] },
            new AbilityDraft { Name = "Temporary", AbilityType = AbilityType.Life, Source = "Guild", Amount = [50, 10], GrantInstanceId = "temp", GrantDuration = "5 minutes" }
        ]);

        Assert.Equal(5, rows.Count);
        Assert.True(rows[1].IsSuppressed);
        Assert.Equal("0/0", rows[1].Amount);
        Assert.Equal("49/25", rows[1].RunningTotal);
        Assert.Equal("67/31", rows[^1].RunningTotal);
    }
}