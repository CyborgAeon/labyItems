namespace labyItems.Models.Characters;

public sealed class CharacterSpend
{
    public string Name { get; set; } = string.Empty;
    public Dictionary<string, int>? GuildBenefitSelections { get; set; }
    public Dictionary<string, Dictionary<string, List<string>>>? GuildGrantSelections { get; set; }
    public List<string> InactiveGuilds { get; set; } = new();
    public bool AdvancementInitialized { get; set; }
    public CharacterPathSelection? Path { get; set; }
    public Dictionary<string, string>? ElementalStudentSpellSelections { get; set; }
    public List<CharacterSpendEntry> Entries { get; set; } = new();
}
