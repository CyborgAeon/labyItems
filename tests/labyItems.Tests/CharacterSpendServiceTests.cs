using labyItems.Models.Characters;
using labyItems.Services;
using Xunit;

namespace labyItems.Tests;

public sealed class CharacterSpendServiceTests
{
    private readonly CharacterSpendService _service = new();

    [Fact]
    public void ApplyAdvancement_ProjectsOnlyPurchasesFromTheSelectedSpend()
    {
        var draft = new CharacterDraft();
        var current = _service.GetOrCreateSelected(draft);
        var warrior = new CharacterSpendEntry
        {
            Type = CharacterSpendEntryType.MultiClass, Key = "Warrior", Name = "Warrior", PurchaseLevel = 1,
            ChoiceSelections = new() { ["Warrior::choice"] = "Option" }
        };
        _service.AddEntry(current, warrior);
        _service.AddEntry(current, new CharacterSpendEntry
        {
            Type = CharacterSpendEntryType.MultiRace, Key = "Smith", Name = "Smith", PurchaseLevel = 1
        });
        var alternate = _service.Create(draft, "Alternate");

        _service.ApplyAdvancement(draft, _service.Select(draft, current.Name));
        Assert.Equal(1, draft.MultiClassLevels["Warrior"]);
        Assert.Equal("Option", draft.MultiClassChoiceSelections["Warrior::choice"]);
        Assert.Equal("Smith", draft.MultiRaceKey);

        _service.ApplyAdvancement(draft, _service.Select(draft, alternate.Name));
        Assert.Empty(draft.MultiClassLevels);
        Assert.Empty(draft.MultiClassChoiceSelections);
        Assert.Equal(0, draft.MultiRaceLevel);
        Assert.Equal(2, current.Entries.Count);

        _service.RemoveEntries(current, [warrior.Id]);
        _service.ApplyAdvancement(draft, _service.Select(draft, current.Name));
        Assert.Empty(draft.MultiClassLevels);
        Assert.Empty(draft.MultiClassChoiceSelections);
        Assert.Equal("Smith", draft.MultiRaceKey);
    }

    [Fact]
    public void GuildActivation_KeepsConflictingMembershipsAndUsesSlotsPerSpend()
    {
        var draft = new CharacterDraft { Guilds = ["Arcanum"] };
        _service.GetOrCreateSelected(draft);
        _service.Create(draft, "Alternate");
        _service.ToggleGuildActivity(draft, "Arcanum");

        string GuildType(string name) => name == "Social Guild" ? "social" : "professional";
        _service.AddGuildMembership(draft, "Church of the Soul Forger", GuildType, 1);
        _service.AddGuildMembership(draft, "Social Guild", GuildType, 1);
        Assert.True(draft.IsGuildActive("Church of the Soul Forger"));

        _service.Select(draft, CharacterSpendService.DefaultSpendName);
        Assert.False(draft.IsGuildActive("Church of the Soul Forger"));
        Assert.True(draft.IsGuildActive("Arcanum"));
        Assert.True(draft.IsGuildActive("Social Guild"));

        _service.ToggleGuildActivity(draft, "Church of the Soul Forger", GuildType, 1);
        Assert.True(draft.IsGuildActive("Church of the Soul Forger"));
        Assert.False(draft.IsGuildActive("Arcanum"));
        Assert.True(draft.IsGuildActive("Social Guild"));
        Assert.Equal(3, draft.Guilds.Count);
    }

    [Fact]
    public void LearnEvocation_SavesOnePricedEntryInTheSelectedSpend()
    {
        var draft = new CharacterDraft();
        _service.GetOrCreateSelected(draft);
        var plan = _service.Create(draft, "Druid plan");
        var evocation = new EvocationListEntryDraft { Name = "River Ward", Power = 4, IsAdvanced = true };

        Assert.True(_service.TryLearnEvocation(draft, evocation));
        Assert.False(_service.TryLearnEvocation(draft, evocation));
        var purchase = Assert.Single(plan.Entries);
        Assert.Equal(CharacterSpendEntryType.LearnedEvocation, purchase.Type);
        Assert.Equal("learn: River Ward", purchase.Name);
        Assert.Equal(30, purchase.Cost);

        var reopened = System.Text.Json.JsonSerializer.Deserialize<CharacterDraft>(
            System.Text.Json.JsonSerializer.Serialize(draft))!;
        Assert.Equal("River Ward", Assert.Single(reopened.GetLearnedEvocations()).Name);
        _service.Select(reopened, CharacterSpendService.DefaultSpendName);
        Assert.Empty(reopened.GetLearnedEvocations());
        _service.Select(reopened, "Druid plan");
        _service.RemoveEntries(reopened.Spends["Druid plan"], [purchase.Id]);
        Assert.Empty(reopened.GetLearnedEvocations());
    }

    [Fact]
    public void Select_RestoresIndependentGuildChoicesAfterSavingAndReloading()
    {
        var draft = new CharacterDraft
        {
            SelectedSpendName = "Current",
            Spends = new() { ["Current"] = new() { Name = "Current" }, ["Plan"] = new() { Name = "Plan" } },
            GuildBenefitSelections = new() { ["Guild::Basic::1"] = 1 },
            GuildGrantSelections = new() { ["Guild"] = new() { ["training"] = ["life"] } }
        };
        _service.GetOrCreateSelected(draft);
        draft.GuildBenefitSelections["Guild::Basic::1"] = 2;
        draft.GuildGrantSelections["Guild"]["training"][0] = "dac";

        _service.Select(draft, "Plan");
        Assert.Equal(1, draft.GuildBenefitSelections["Guild::Basic::1"]);
        Assert.Equal("life", draft.GuildGrantSelections["Guild"]["training"][0]);
        draft.GuildGrantSelections["Guild"]["training"][0] = "armour-pac";

        var reloaded = System.Text.Json.JsonSerializer.Deserialize<CharacterDraft>(
            System.Text.Json.JsonSerializer.Serialize(draft))!;
        _service.Select(reloaded, "Current");
        Assert.Equal(2, reloaded.GuildBenefitSelections["Guild::Basic::1"]);
        Assert.Equal("dac", reloaded.GuildGrantSelections["Guild"]["training"][0]);

        _service.Select(reloaded, "Plan");
        Assert.Equal("armour-pac", reloaded.GuildGrantSelections["Guild"]["training"][0]);
    }

    [Fact]
    public void GetOrCreateSelected_SeedsOnlyChosenCreationAbilitiesWithLevelLabels()
    {
        var draft = new CharacterDraft
        {
            Abilities =
            [
                new AbilityDraft { Name = "1st Weapon Mastery", AbilityKey = "weapon-mastery", Source = "Specialisation: Warrior", LevelGained = 1 },
                new AbilityDraft { Name = "See Through Darkness", Source = "Race", LevelGained = 1 }
            ]
        };

        var spend = _service.GetOrCreateSelected(draft);
        var row = Assert.Single(_service.BuildRows(spend));

        Assert.Equal("1st Weapon Mastery", row.Name);
        Assert.Equal("lvl 1", row.CostText);
        Assert.Equal("0", row.TotalText);
    }

    [Fact]
    public void EnsureDefaultSpend_PersistsCreationChoicesWithoutChangingSelectedSpend()
    {
        var draft = new CharacterDraft
        {
            CreationSpecialisationAbilities =
            [
                new AbilityDraft { Name = "Archer choice", AbilityKey = "archer-choice", Source = "Specialisation: Archer", LevelGained = 4 }
            ]
        };
        var alternate = _service.Create(draft, "Alternate");
        _service.AddEntry(alternate, Ability("paid", 10));

        _service.EnsureDefaultSpend(draft);
        var defaultSpend = draft.Spends[CharacterSpendService.DefaultSpendName];
        var entry = Assert.Single(defaultSpend.Entries);
        entry.Cost = 5;

        _service.EnsureDefaultSpend(draft);

        Assert.Equal("Alternate", draft.SelectedSpendName);
        Assert.Same(entry, Assert.Single(defaultSpend.Entries));
        Assert.Equal(0, entry.Cost);
        Assert.Equal(4, entry.CharacterLevel);
        Assert.Contains(alternate.Entries, item => item.Key == "paid");

        var snapshot = System.Text.Json.JsonSerializer.Serialize(draft);
        var reopened = System.Text.Json.JsonSerializer.Deserialize<CharacterDraft>(snapshot)!;
        var savedDefault = reopened.Spends[CharacterSpendService.DefaultSpendName];
        var savedRow = Assert.Single(_service.BuildRows(savedDefault));
        Assert.Equal("Archer choice", savedRow.Name);
        Assert.Equal("lvl 4", savedRow.CostText);
        Assert.Equal("0", savedRow.TotalText);
    }

    [Fact]
    public void AddEntry_RequiresSequentialLevelsForEachMultiPathIndependently()
    {
        var spend = new CharacterSpend { Name = "Test" };
        _service.AddEntry(spend, MultiClass("warrior", 1));
        _service.AddEntry(spend, MultiClass("scout", 1));
        _service.AddEntry(spend, MultiClass("warrior", 2));

        var exception = Assert.Throws<InvalidOperationException>(() =>
            _service.AddEntry(spend, MultiClass("warrior", 4)));

        Assert.Contains("expected level 3", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MoveToPosition_MovesSelectionAsStableBlock()
    {
        var spend = new CharacterSpend
        {
            Name = "Test",
            Entries =
            [
                Ability("a", 1),
                Ability("b", 2),
                Ability("c", 3),
                Ability("d", 4),
                Ability("e", 5)
            ]
        };

        _service.MoveToPosition(spend, ["b", "d"], 1);

        Assert.Equal(["b", "d", "a", "c", "e"], spend.Entries.Select(entry => entry.Id));
        Assert.Equal([1, 2, 3, 4, 5], spend.Entries.Select(entry => entry.Position));
    }

    [Fact]
    public void MoveToTop_AllowsAVisibleMultiClassLevelToBeReorderedIndependently()
    {
        var spend = new CharacterSpend
        {
            Name = "Test",
            Entries =
            [
                Ability("ability", 1),
                new CharacterSpendEntry { Id = "level-1", Position = 2, Type = CharacterSpendEntryType.MultiClass, Key = "armour-master", Name = "Armour Master level 1", PurchaseLevel = 1 },
                new CharacterSpendEntry { Id = "level-2", Position = 3, Type = CharacterSpendEntryType.MultiClass, Key = "armour-master", Name = "Armour Master level 2", PurchaseLevel = 2 }
            ]
        };

        _service.MoveToTop(spend, ["level-2"]);

        Assert.Equal(["level-2", "ability", "level-1"], spend.Entries.Select(entry => entry.Id));
        Assert.Equal([1, 2, 3], spend.Entries.Select(entry => entry.Position));
    }

    [Fact]
    public void BuildRows_AccumulatesPaidCostsButNotCreationChoiceLevels()
    {
        var spend = new CharacterSpend
        {
            Name = "Test",
            Entries =
            [
                new CharacterSpendEntry { Id = "choice", Position = 1, Type = CharacterSpendEntryType.Ability, Name = "Mastery", Cost = 0, CharacterLevel = 2, IsCharacterCreationChoice = true },
                new CharacterSpendEntry { Id = "paid", Position = 2, Type = CharacterSpendEntryType.Ability, Name = "Militant", Cost = 40 }
            ]
        };

        var rows = _service.BuildRows(spend);

        Assert.Equal("lvl 2", rows[0].CostText);
        Assert.Equal("0", rows[0].TotalText);
        Assert.Equal("40", rows[1].CostText);
        Assert.Equal("40", rows[1].TotalText);
    }

    private static CharacterSpendEntry MultiClass(string key, int level)
        => new()
        {
            Type = CharacterSpendEntryType.MultiClass,
            Key = key,
            Name = key,
            PurchaseLevel = level,
            Cost = level * 100
        };

    private static CharacterSpendEntry Ability(string id, int position)
        => new()
        {
            Id = id,
            Position = position,
            Type = CharacterSpendEntryType.Ability,
            Key = id,
            Name = id
        };
}
