using labyItems.Models.Search;

namespace labyItems.Helpers;

public static class SearchSections
{
    /// <summary>Search subsections in the order they appear on the home page.</summary>
    public static IReadOnlyList<SearchSection> Create() =>
    [
        new(GlobalSearchKind.Global, "Everything", "Search every archive", "Global", IconAssets.SearchBanner),
        new(GlobalSearchKind.Spell, "Spells", "Wizard's Grimoire", "Wizard's Grimoire", IconAssets.SpellsBanner),
        new(GlobalSearchKind.Miracle, "Miracles", "Words from Above", "Words from Above", IconAssets.MiraclesBanner),
        new(GlobalSearchKind.Evocation, "Evocations", "Druid's Way", "Druid's Way", IconAssets.EvocationsBanner),
        new(GlobalSearchKind.Neuronic, "Neuronics", "Oraculum Insight", "Oraculum Insight", IconAssets.NeuronicsBanner),
        new(GlobalSearchKind.Ability, "Abilities", "Post 8th abilities", "Post 8th Abilities", IconAssets.AbilitiesBanner),
        new(GlobalSearchKind.Class, "Classes", "Callings and brackets", "Character Classes", IconAssets.ClassesBanner),
        new(GlobalSearchKind.Race, "Races", "Peoples of Primus", "Character Races", IconAssets.RacesBanner),
        new(GlobalSearchKind.MultiClass, "Multi-classes", "Evolution classes", "Evolution Classes", IconAssets.MultiClassesBanner),
        new(GlobalSearchKind.MultiRace, "Multi-races", "Evolution races", "Evolution Races", IconAssets.MultiRacesBanner),
        new(GlobalSearchKind.Guild, "Guilds", "Halls and benefits", "Guilds", IconAssets.GuildsBanner),
    ];
}
