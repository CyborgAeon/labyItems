using labyItems.Services.Specialisations;

namespace labyItems.Models.Characters;

public static class MultiRaceAcquisitionKey
{
    public static string ForGrant(string source, string choiceSetId, string optionKey, AbilityGrant grant)
        => ForGrant(source, choiceSetId, optionKey, new[]
        {
            grant.Id, grant.Ability.AbilityRef, grant.Ability.Key, grant.DynamicSelection?.StrategyId
        }.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? "");

    public static string ForGrant(string source, string choiceSetId, string optionKey, string grantKey)
        => string.Join("::", Uri.EscapeDataString(source.Trim()), Uri.EscapeDataString(choiceSetId.Trim()),
            Uri.EscapeDataString(optionKey.Trim()), Uri.EscapeDataString(grantKey.Trim()));
}
