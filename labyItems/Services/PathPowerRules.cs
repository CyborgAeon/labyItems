using labyItems.Helpers;
using labyItems.Models.Characters;
using labyItems.Models.Enums;
using labyItems.Models.Rules;

namespace labyItems.Services;

/// <summary>Rules for a character's own casting under the standard Path in Evolution — Classes, pp. 18–21.</summary>
public static class PathPowerRules
{
    private const string PathDevelopmentPrefix = "path:advanced-mantic:";
    private const string DevoteeOfPower = PathDevelopmentPrefix + "devotee";
    private const int DevelopmentCost = 250;

    public static bool AllowsOwnSpell(CharacterPathSelection? path, string? colour)
        => path is not { IsActive: true }
            || path.Colour is { } selected && WizardSpellRules.SpellMatchesWizardSelection(colour, selected.ToString());

    public static bool TryResolveOwnMiracle(
        CharacterPathSelection? path, string name, string? alignment, out string? condition)
    {
        condition = null;
        if (path is not { IsActive: true })
            return true;
        if (path.Alignment is not { } moral)
            return false;

        var value = (alignment ?? "").Trim();
        if (value.Equals(moral.ToString(), StringComparison.OrdinalIgnoreCase)
            || moral == MoralAxis.Good && value.Equals("Goodly", StringComparison.OrdinalIgnoreCase))
            return true;
        if (!value.Equals("Neutral", StringComparison.OrdinalIgnoreCase))
            return false;

        var key = name.Trim().ToUpperInvariant();
        condition = (moral, key) switch
        {
            (MoralAxis.Good, "HALT" or "STASIS" or "VOICE OF POWER") => "Affects evil targets only.",
            (MoralAxis.Good, "PROTECTION FROM SPIRITS") => "Affects evil spirits only.",
            (MoralAxis.Good, "SPIRIT BOLT") => "Harms evil creatures only.",
            (MoralAxis.Good, "REMOVE VOICE OF POWER") => "Goodly with its normal effect.",
            (MoralAxis.Good, "TALK TO SPIRITS" or "TALK TO SPIRIT") => "Use with another goodly miracle.",
            (MoralAxis.Evil, "CONTROL UNDEAD" or "CONTROL ZOMBIE" or "CONTROL SKELETON"
                or "CONTROL GHOUL" or "CONTROL MUMMY" or "CONTROL WRAITH") => "Evil with its normal effect.",
            (MoralAxis.Evil, "HALT" or "STASIS" or "VOICE OF POWER") => "Affects goodly targets only.",
            (MoralAxis.Evil, "PROTECTION FROM SPIRITS") => "Affects goodly spirits only.",
            (MoralAxis.Evil, "TALK TO SPIRITS" or "TALK TO SPIRIT") => "Use with another evil miracle.",
            _ => null
        };
        return condition != null;
    }

    public static bool CanCastStandardMantically(CharacterPathSelection? path, bool isAdvanced)
        => path is { IsActive: true } && !isAdvanced;

    public static IReadOnlyList<(string Key, string Label, int Cost)> GetAdvancedManticOffers(CharacterDraft draft)
        => AdvancedManticEntitlements(draft).Where(offer => !HasPurchase(draft, offer.Key)).ToArray();

    public static CharacterSpendEntry PurchaseAdvancedManticEntitlement(CharacterDraft draft, string key)
    {
        lock (draft.TalentPurchaseGate)
        {
            var offer = GetAdvancedManticOffers(draft).FirstOrDefault(option => option.Key == key);
            if (offer.Key == null)
                throw new InvalidOperationException("This Path purchase is no longer available.");

            var service = new CharacterSpendService();
            var entry = new CharacterSpendEntry
            {
                Type = CharacterSpendEntryType.TalentEnhancement,
                Key = offer.Key,
                Name = offer.Label,
                Cost = offer.Cost
            };
            service.AddEntry(service.GetOrCreateSelected(draft), entry);
            return entry;
        }
    }

    public static bool CanCastAdvancedMantically(CharacterDraft draft, bool isSpell, string? colour, bool isNonStandard)
    {
        if (draft.Path is not { IsActive: true, Level: >= 6 } path || isNonStandard)
            return false;

        return isSpell
            ? path.Colour is { } selected && AllowsOwnSpell(path, colour) && HasPurchase(draft, MasterOf(selected))
            : path.Alignment != null && HasPurchase(draft, DevoteeOfPower);
    }

    public static IReadOnlyList<string> GetPurchasedManticEntitlementLabels(CharacterDraft draft)
        => AdvancedManticEntitlements(draft).Where(offer => HasPurchase(draft, offer.Key)).Select(offer => offer.Label).ToArray();

    internal static async Task<IReadOnlyList<DynamicPowerOption>> ResolveOwnedAdvancedManticPowersAsync(
        CharacterDraft draft, IReadOnlyList<DynamicPowerOption> additionallyKnown)
    {
        var enabled = AdvancedManticEntitlements(draft).Where(offer => HasPurchase(draft, offer.Key)).ToArray();
        if (enabled.Length == 0)
            return [];

        var result = new List<DynamicPowerOption>();
        if (enabled.Any(item => item.Key != DevoteeOfPower))
        {
            var spells = await ReferenceCatalogueDataSynchronizer.GetPackagedPowersAsync(RuleCatalogueKind.Spell).ConfigureAwait(false);
            var known = (draft.SpellLists ?? []).SelectMany(list => list.Entries).Where(entry => entry.IsAdvanced)
                .Select(entry => SpellIdentity(entry.Name, entry.Level, entry.Colour))
                .Concat(additionallyKnown.Where(power => power.IsAdvanced).Select(power => SpellIdentity(power.Name, power.Level, power.Colour)))
                .ToHashSet();
            result.AddRange(spells.Where(power => power.IsAdvanced && CanCastAdvancedMantically(draft, true, power.Colour, false)
                && known.Contains(SpellIdentity(power.Name, power.Level, power.Colour))));
        }
        if (enabled.Any(item => item.Key == DevoteeOfPower))
        {
            var miracles = await ReferenceCatalogueDataSynchronizer.GetPackagedPowersAsync(RuleCatalogueKind.Miracle).ConfigureAwait(false);
            var known = (draft.MiracleLists ?? []).Where(list => !list.IsScriptures).SelectMany(list => list.Entries)
                .Where(entry => entry.IsAdvanced).Select(entry => (Normalize(entry.Name), entry.Power, Normalize(entry.Alignment), Normalize(entry.Sphere)))
                .ToHashSet();
            result.AddRange(miracles.Where(power => power.IsAdvanced && CanCastAdvancedMantically(draft, false, null, false)
                && TryResolveOwnMiracle(draft.Path, power.Name, power.Alignment, out _)
                && known.Contains((Normalize(power.Name), power.Level, Normalize(power.Alignment), Normalize(power.Sphere)))));
        }
        return result;

        static (string, int, string) SpellIdentity(string name, int level, string colour) => (Normalize(name), level, Normalize(colour));
        static string Normalize(string text) => (text ?? string.Empty).Trim().ToUpperInvariant();
    }

    internal static void RemoveAdvancedManticEntitlements(CharacterDraft draft)
    {
        var service = new CharacterSpendService();
        foreach (var spend in (draft.Spends ?? []).Values)
        {
            var ids = (spend.Entries ?? []).Where(entry => entry.Type == CharacterSpendEntryType.TalentEnhancement
                && entry.Key.StartsWith(PathDevelopmentPrefix, StringComparison.OrdinalIgnoreCase)).Select(entry => entry.Id).ToArray();
            if (ids.Length > 0)
                service.RemoveEntries(spend, ids);
        }
    }

    private static IEnumerable<(string Key, string Label, int Cost)> AdvancedManticEntitlements(CharacterDraft draft)
    {
        if (draft.Path is not { IsActive: true, Level: >= 6 } path)
            yield break;

        if (path.Colour is { } colour)
            yield return (MasterOf(colour), $"Master of {colour}", DevelopmentCost);
        if (path.Alignment != null)
            yield return (DevoteeOfPower, "Devotee of Power", DevelopmentCost);
    }

    private static bool HasPurchase(CharacterDraft draft, string key)
    {
        var spend = draft.Spends?.GetValueOrDefault(draft.SelectedSpendName ?? string.Empty)
            ?? draft.Spends?.GetValueOrDefault(CharacterSpendService.DefaultSpendName);
        return spend?.Entries?.Any(entry => entry.Type == CharacterSpendEntryType.TalentEnhancement
            && entry.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) == true;
    }

    private static string MasterOf(MagicColours colour) => PathDevelopmentPrefix + colour;

    internal static void MergeStandardPathPools(
        CharacterDraft draft, IReadOnlyDictionary<string, CharacterClassRecord> classes,
        IDictionary<string, int> pools, bool halveSpirit)
    {
        if (draft.Path is not { IsActive: true, ToClass.Length: > 0 } path)
            return;

        AddPools(path.ToClass, path.Level);
        if (path.FromClass is { Length: > 0 } from
            && !from.Equals(draft.Class, StringComparison.OrdinalIgnoreCase)
            && draft.MultiClassLevels?.TryGetValue(from, out var level) == true)
        {
            AddPools(from, level);
        }

        void AddPools(string className, int level)
        {
            if (level <= 0 || AbilityAvailabilityService.ResolveClassRecord(classes, className)?.PowerCalculations is not { } calculations)
                return;

            foreach (var calculation in calculations)
            {
                var key = calculation.PowerBase.Trim();
                if (key.Length == 0)
                    continue;

                var amount = EvaluatePowerCalculation(calculation.Calculation, level);
                if (halveSpirit && key.Contains("spirit", StringComparison.OrdinalIgnoreCase))
                    amount /= 2;

                pools[key] = Math.Max(pools.TryGetValue(key, out var current) ? current : 0, amount);
            }
        }
    }

    internal static int EvaluatePowerCalculation(string? calculation, int casterLevel)
    {
        var expression = (calculation ?? string.Empty).Trim().ToUpperInvariant().Replace("TM", "1");

        if (expression == "CL^2+CL")
            return casterLevel * casterLevel + casterLevel;
        if (expression == "(CL^2+CL)/2")
            return (int)Math.Round((casterLevel * casterLevel + casterLevel) / 2.0);
        if (!expression.StartsWith("CL*"))
            return 0;

        var rest = expression["CL*".Length..];
        if (int.TryParse(rest, out var factor))
            return casterLevel * factor;
        if (!rest.Contains('*'))
            return 0;

        var amount = casterLevel;
        foreach (var part in rest.Split('*', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (int.TryParse(part, out var multiplier))
                amount *= multiplier;
        }
        return amount;
    }
}
