using System.Text.Json;
using System.Text.Json.Serialization;
using labyItems.Models.Characters;
using labyItems.Models.Rules;
using labyItems.Services;
using Xunit;

namespace labyItems.Tests;

public sealed class MulticlassPostSixthTests : ServiceTestBase
{
    [Fact]
    public async Task EveryPublishedAdditionalInnateRecordRequiresItsOwnCompletedMulticlass()
    {
        using var document = JsonDocument.Parse(await ServiceHelper.ReadPackageTextAsync("evolution_classes/merged.json"));
        var options = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } };
        var service = new AbilityAvailabilityService();
        var classes = new Dictionary<string, CharacterClassRecord>();
        var races = new Dictionary<string, PeopleRecord>();
        var tagged = document.RootElement.EnumerateArray().Where(row =>
            row.TryGetProperty("data", out var data)
            && data.ValueKind == JsonValueKind.Object
            && data.TryGetProperty("postSixthMultiClassOption", out var completion)
            && completion.ValueKind == JsonValueKind.True).ToArray();
        Assert.NotEmpty(tagged);

        foreach (var row in tagged)
        {
            var source = row.GetProperty("data").GetProperty("multiClass").GetString()!;
            var contextualRules = row.GetProperty("available").Deserialize<RuleClause[]>(options)!;
            var completionRule = Assert.Single(contextualRules, rule => rule.Field == "CompletedMultiClass");
            Assert.Equal(source, Assert.Single(completionRule.Value));

            var draft = new CharacterDraft
            {
                Class = source,
                MultiClassLevels = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
                {
                    [source] = 5,
                    ["Other multiclass"] = 6
                }
            };
            Assert.False(service.IsAvailable([completionRule], draft, classes, races));
            draft.MultiClassLevels[source] = 6;
            Assert.True(service.IsAvailable([completionRule], draft, classes, races));
        }
    }

    [Theory]
    [InlineData("telekinesis", "Greater Telekinesis", "ability.greater-telekinesis", 25, 4)]
    [InlineData("telekinesis-2", "Telekinetic Crush", "ability.telekinetic-crush", 55, 2)]
    public async Task TelekineticRulesKeepIndependentPurchaseIdentities(string key, string name, string reference,
        int cost, int maximum)
    {
        using var document = JsonDocument.Parse(await ServiceHelper.ReadPackageTextAsync("evolution_classes/merged.json"));
        var row = Assert.Single(document.RootElement.EnumerateArray(), row => row.GetProperty("index").GetString() == key);
        Assert.Equal(name, row.GetProperty("displayName").GetString());
        Assert.Equal(reference, row.GetProperty("data").GetProperty("abilityRef").GetString());
        Assert.Equal(cost, row.GetProperty("cost").GetInt32());
        Assert.Equal(maximum, row.GetProperty("maxAvailable").GetInt32());
    }
}
