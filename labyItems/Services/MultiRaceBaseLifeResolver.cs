using System.Globalization;
using System.Text.Json;
using labyItems.Models.Characters;

namespace labyItems.Services;

public static class MultiRaceBaseLifeResolver
{
    private const string RaceLifeReplacement = "BaseLifeFromLifeScaleByCurrentClass";
    private const string BandedLifeReplacement = "BaseLifeFromOriginalLifeBand";

    internal static bool HasBaseLifeEffects(MultiRaceDefinition definition)
        => definition.SystemEffectsByLevel.Values.SelectMany(effects => effects).Any(effect =>
            effect.EffectType is RaceLifeReplacement or BandedLifeReplacement or "LifeBonusTotal");

    internal static string ResolveOriginalRaceScaleKey(CharacterDraft draft)
    {
        if (!string.IsNullOrWhiteSpace(draft.LifeScaleKeyOverride))
            return draft.LifeScaleKeyOverride;

        var race = (draft.Race ?? string.Empty).Trim();
        if (!race.Equals("Elf", StringComparison.OrdinalIgnoreCase))
            return race;

        var subtype = (draft.RaceSubtype ?? string.Empty).Trim();
        if (subtype.Equals("Winter", StringComparison.OrdinalIgnoreCase))
            return "Winter Elf";
        return subtype.Equals("Summer", StringComparison.OrdinalIgnoreCase) ? "Drowe" : race;
    }

    public static async Task<LifeScalePoint?> ResolvePurchasedReplacementAsync(CharacterDraft draft)
    {
        if (MultiRaceTalentResolver.GetPointsSpent(draft) == 0)
            return null;

        var session = LabyrintheSession.Shared;
        var version = session.Version;
        var abilities = await MultiRaceTalentResolver.ResolveAbilitiesAsync(draft).ConfigureAwait(false);
        session.RequireVersion(version);
        return await ResolvePurchasedReplacementAsync(draft.Class, abilities).ConfigureAwait(false);
    }

    public static async Task<LifeScalePoint?> ResolvePurchasedReplacementAsync(
        string? characterClass, IEnumerable<AbilityDraft> resolvedAbilities)
    {
        if (string.IsNullOrWhiteSpace(characterClass))
            return null;

        foreach (var ability in resolvedAbilities)
        {
            if (ability.GrantInstanceId == null
                || ability.Source?.StartsWith("MultiRace:", StringComparison.OrdinalIgnoreCase) != true)
                continue;

            var replacement = ability.GrantSystemEffects?.FirstOrDefault(effect =>
                effect.EffectType == RaceLifeReplacement && effect.Race is { Length: > 0 } && effect.Level > 0);
            if (replacement?.Race is { } race && replacement.Level is int level)
            {
                var session = LabyrintheSession.Shared;
                var version = session.Version;
                var life = await FindRaceLifeAsync(race, characterClass, level).ConfigureAwait(false);
                session.RequireVersion(version);
                return life;
            }
        }

        return null;
    }

    public static async Task<LifeScalePoint> ApplyAsync(
        MultiRaceDefinition definition,
        int level,
        LifeScalePoint baseLife,
        Func<string, int, Task<LifeScalePoint?>> resolveRaceLife,
        Func<string, string, int, Task<LifeScalePoint?>>? resolveNamedLifeScale = null)
    {
        var cap = definition.MaxLevel > 0 ? definition.MaxLevel : 6;
        var bonus = default(LifeScalePoint);
        string? race = null;
        (string Race, string Class)? lifeBand = null;
        var activeLevel = Math.Clamp(level, 0, cap);
        for (var current = 1; current <= activeLevel; current++)
        {
            if (!definition.SystemEffectsByLevel.TryGetValue(current.ToString(CultureInfo.InvariantCulture), out var effects))
                continue;

            foreach (var effect in effects)
            {
                if (effect.Conditions.Count > 0)
                    continue;
                if (effect.EffectType == RaceLifeReplacement && effect.Race is { Length: > 0 } reference)
                    race = reference;
                if (effect.EffectType == BandedLifeReplacement)
                    lifeBand = ResolveLifeBand(effect.Value, baseLife.Body);
                if (effect.EffectType == "LifeBonusTotal" && effect.Value is { ValueKind: JsonValueKind.Object } value
                    && value.TryGetProperty("TBLP", out var body) && body.TryGetInt32(out var bodyBonus)
                    && value.TryGetProperty("PerLocation", out var location) && location.TryGetInt32(out var locationBonus))
                    bonus = new LifeScalePoint(bodyBonus, locationBonus);
            }
        }

        if (lifeBand is { } band && resolveNamedLifeScale != null
            && await resolveNamedLifeScale(band.Race, band.Class, activeLevel).ConfigureAwait(false) is { } bandLife)
            baseLife = bandLife;
        else if (race != null && await resolveRaceLife(race, activeLevel).ConfigureAwait(false) is { } replacement)
            baseLife = replacement;
        return new LifeScalePoint(baseLife.Body + bonus.Body, baseLife.Loc + bonus.Loc);
    }

    private static (string Race, string Class)? ResolveLifeBand(JsonElement bands, int originalBody)
    {
        if (bands.ValueKind != JsonValueKind.Array)
            return null;

        foreach (var band in bands.EnumerateArray())
        {
            if (band.ValueKind != JsonValueKind.Object
                || !band.TryGetProperty("Race", out var race) || race.ValueKind != JsonValueKind.String
                || !band.TryGetProperty("Class", out var characterClass) || characterClass.ValueKind != JsonValueKind.String)
                continue;

            if (band.TryGetProperty("MaximumOriginalTBLP", out var threshold)
                && (!threshold.TryGetInt32(out var maximum) || originalBody > maximum))
                continue;

            return (race.GetString()!, characterClass.GetString()!);
        }

        return null;
    }

    public static async Task<LifeScalePoint?> FindRaceLifeAsync(string race, string characterClass, int level)
    {
        var points = await LifeScalesService.GetLifeScaleAsync(race, characterClass).ConfigureAwait(false);
        return level > 0 && level <= points.Count ? points[level - 1] : null;
    }
}
