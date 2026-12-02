using labyItems.Models.Characters;
using labyItems.Services.Guilds;

namespace labyItems.Services;

public sealed class AdvanceCharacterDataProvider : IAdvanceCharacterDataProvider
{
    public async Task<AdvanceCharacterReferenceData> LoadReferenceDataAsync(bool includeSpells = true, bool includeMiraclesAndEvocations = true)
    {
        var dbInitializer = ServiceHelper.ResolveService<IDatabaseInitializer>();
        if (dbInitializer != null)
            await dbInitializer.InitializeAsync();

        var guildMiracleListsTask = includeMiraclesAndEvocations ? GuildMiracleListCatalogue.GetAllAsync()
            : Task.FromResult<IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>>>(
                new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>>());
        var guildsTask = includeMiraclesAndEvocations ? GuildsService.GetMiracleSearchAsync()
            : Task.FromResult(new Dictionary<string, labyItems.Models.Guilds.GuildRecord>());
        var classesTask = ClassService.GetAllAsync();
        var racesTask = PeopleService.GetAllAsync();
        var miraclesTask = includeMiraclesAndEvocations ? MiracleService.GetAllAsync() : Task.FromResult<IReadOnlyList<MiracleService.MiracRaw>>([]);
        var spellsTask = includeSpells ? SpellService.GetAllAsync() : Task.FromResult(new List<SpellService.SpellRaw>());
        var evocationsTask = includeMiraclesAndEvocations ? EvocationCatalogService.GetAllAsync() : Task.FromResult<IReadOnlyList<DruidEvocationService.EvocRaw>>([]);

        await Task.WhenAll(
            guildMiracleListsTask,
            guildsTask,
            classesTask,
            racesTask,
            miraclesTask,
            spellsTask,
            evocationsTask);

        return new AdvanceCharacterReferenceData(
            GuildMiracleLists: guildMiracleListsTask.Result,
            Guilds: guildsTask.Result,
            Classes: classesTask.Result,
            Races: racesTask.Result,
            Miracles: miraclesTask.Result,
            Spells: spellsTask.Result,
            Evocations: evocationsTask.Result,
            Abilities: Array.Empty<EvolutionService.AbilityResult>());
    }

    public async Task<IReadOnlyList<SpellService.SpellRaw>> LoadSpellsAsync()
        => await SpellService.GetAllAsync();

    public Task<IReadOnlyList<DruidEvocationService.EvocRaw>> LoadEvocationsAsync()
        => EvocationCatalogService.GetAllAsync();

    public Task<IReadOnlyList<EvolutionService.AbilityResult>> SearchAbilitiesAsync(string query)
        => EvolutionService.SearchAbilitiesAsync(query ?? string.Empty);
}

public sealed class AdvanceAbilityLookupService : IAdvanceAbilityLookupService
{
    public Task<EvolutionService.AbilityResult?> FindByNameAsync(string? abilityName)
        => EvolutionService.FindAbilityAsync(abilityName);
}
