using System.Text.Json.Serialization;
using labyItems.Models.Characters;

namespace labyItems.Services;

public sealed class PeopleRecord
{
    public bool NonStandard { get; set; }
    public bool? CanAcquireNeuronics { get; set; }
    public bool HasMagicalPower { get; set; }

    [JsonConverter(typeof(SingleOrArrayStringListConverter))]
    public List<string> PeopleType { get; set; } = new();
    [JsonConverter(typeof(SingleOrArrayStringListConverter))]
    public List<string> Tags { get; set; } = new();
    public string Description { get; set; } = "";

    [JsonPropertyName("levelledAbilities")]
    public Dictionary<string, List<AbilityDefinition>> LevelledAbilities { get; set; } = new();

    public string? AdditionalInfo { get; set; }

    public PeopleSubtypeRecord? Subtype { get; set; }

    public GuildOverrideRules? GuildOverrides { get; set; }

    // legacy fields you may still have in older JSON
    [JsonPropertyName("Buy-as")]
    public string? BuyAs { get; set; }
    [JsonPropertyName("alignmentRule")]
    public AlignmentRule? AlignmentRule { get; set; }
}
