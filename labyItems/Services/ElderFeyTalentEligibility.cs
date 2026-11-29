using labyItems.Models.Characters;
using labyItems.Services.Specialisations;

namespace labyItems.Services;

public sealed class ElderFeyTalentEligibility
{
    private readonly bool _magical;
    private readonly bool _spiritual;
    private readonly bool _neuronic;

    private ElderFeyTalentEligibility(bool magical, bool spiritual, bool neuronic)
    {
        _magical = magical;
        _spiritual = spiritual;
        _neuronic = neuronic;
    }

    public static bool AppliesTo(SpecialisationChoiceSet choiceSet)
        => choiceSet.Metadata.TryGetValue("TalentEligibility", out var rule)
            && rule.Equals("ElderFey", StringComparison.OrdinalIgnoreCase);

    public static async Task<ElderFeyTalentEligibility> ResolveAsync(CharacterDraft character)
    {
        var version = LabyrintheSession.Shared.Version;
        var classTask = ClassService.GetAllAsync();
        var raceTask = PeopleService.GetAllAsync();
        await Task.WhenAll(classTask, raceTask).ConfigureAwait(false);
        LabyrintheSession.Shared.RequireVersion(version);
        return Resolve(character, classTask.Result, raceTask.Result);
    }

    public static ElderFeyTalentEligibility Resolve(
        CharacterDraft character,
        IReadOnlyDictionary<string, CharacterClassRecord> classes,
        IReadOnlyDictionary<string, PeopleRecord> races)
    {
        var acquiredBrackets = AbilityAvailabilityService.ResolveAcquiredBrackets(character, classes);
        var firstClass = AbilityAvailabilityService.ResolveClassRecord(classes, character.Class?.Trim() ?? string.Empty);
        var isManaUser = acquiredBrackets.Contains("wizard")
            || firstClass?.Powerbase?.Any(power => Normalize(power) is "magic" or "mana") == true;
        var path = character.Path is { IsActive: true } selectedPath ? selectedPath : null;
        var brackets = AbilityAvailabilityService.ResolveEffectiveBrackets(acquiredBrackets, path);
        var originalRace = character.Race?.Trim() ?? string.Empty;
        var canAcquireNeuronics = AbilityAvailabilityService.CanAcquireNeuronics(character, classes, races);
        return new(
            magical: path != null ? path.Colour != null : !brackets.Contains("priest"),
            spiritual: path != null ? path.Alignment != null
                : !(isManaUser || brackets.Contains("wizard") || originalRace.Equals("Elf", StringComparison.OrdinalIgnoreCase)),
            neuronic: canAcquireNeuronics);
    }

    public bool Allows(ChoiceOption option)
        => option.Metadata.TryGetValue("Category", out var category) && Normalize(category) switch
        {
            "magical" => _magical,
            "spiritual" => _spiritual,
            "neuronic" => _neuronic,
            "earthpower" or "physical" => true,
            _ => false
        };

    private static string Normalize(string value)
        => new(value.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
}
