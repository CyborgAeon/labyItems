using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Linq;
using System.Windows.Input;
using System.Text.RegularExpressions;
using labyItems.Models.Characters;
using labyItems.Models.ViewModels;
using labyItems.Helpers;
using labyItems.Services;
using labyItems.Models.Enums;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Graphics;

namespace labyItems.Pages.Characters;

public sealed class ClassCardVm : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    private bool _isSelected;
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            Raise();
        }
    }
    public int Id { get; set; }
    public string Key { get; init; } = "";
    public string Name { get; init; } = "";
    public string Category { get; init; } = "";
    public string Subtitle => Category;
    public string Icon { get; init; } = "🛡️";
    public string IconGlyph { get; init; } = "";
    public string IconBackground { get; init; } = "";
    public string Summary { get; init; } = "";
    public int MaxAc { get; init; }
    public int TBLP { get; init; }
    public string? PowerBase { get; init; } = "";
    public bool IsNonStandard { get; init; }
    private Color _cardBackgroundColor = global::labyItems.Theming.ThemePalette.Adapt(Colors.White);

    public Color CardBackgroundColor
    {
        get => _cardBackgroundColor;
        set
        {
            if (_cardBackgroundColor == value) return;
            _cardBackgroundColor = value;
            Raise();
        }
    }

    public Dictionary<int, string> CardTags { get; set; }
    public string Tag1 => MaxAc > 0 ? $"AC {MaxAc}" : string.Empty;
    public string Tag2 => ResolveTags().Tag2;
    public string Tag3 => ResolveTags().Tag3;
    public IReadOnlyList<string> TagChips => BuildTagChips();

    public ObservableCollection<LevelAbilityRowVm> LevelRows { get; init; } = new();
    private bool _showBodyAndLoc = true;
    public bool ShowBodyAndLoc
    {
        get => _showBodyAndLoc;
        set
        {
            if (_showBodyAndLoc == value)
                return;
            _showBodyAndLoc = value;
            Raise();
        }
    }

    public string RaceName { get; set; } = "";

    private bool _progressionLoaded;
    public IReadOnlyList<string> BracketTags { get; init; } = Array.Empty<string>();

    public IReadOnlyList<string> Brackets => BracketTags
        .Where(t => !string.IsNullOrWhiteSpace(t))
        .Select(t => t.Trim())
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToList();

    public IReadOnlyList<string> BracketLabels => ClassBracketIconHelper.BuildBracketLabels(Brackets);

    public string BracketSubheading => ClassBracketIconHelper.BuildBracketSubheading(Brackets, Category);

    public bool HasFontIcon => !string.IsNullOrWhiteSpace(IconGlyph);
    public bool HasSplitIcon => !HasFontIcon && Brackets.Count >= 2;

    public string SingleEmoji => HasFontIcon
        ? IconGlyph
        : Brackets.Count == 0 ? Icon : ClassBracketIconHelper.GetBracketGlyph(Brackets[0]);

    public string SingleIconFontFamily => HasFontIcon ? "FASolid" : string.Empty;

    public Color SingleBg
    {
        get
        {
            var fallback = ClassBracketIconHelper.GetBracketColor(Brackets.Count == 0 ? Category : Brackets[0]);
            return ClassBracketIconHelper.GetColorOrDefault(IconBackground, fallback);
        }
    }

    public string SplitLeftEmoji => ClassBracketIconHelper.GetBracketGlyph(GetBracketAt(0, Category));
    public string SplitRightEmoji => ClassBracketIconHelper.GetBracketGlyph(GetBracketAt(1, GetBracketAt(0, Category)));

    public Color SplitLeftBg => ClassBracketIconHelper.GetBracketColor(GetBracketAt(0, Category));
    public Color SplitRightBg => ClassBracketIconHelper.GetBracketColor(GetBracketAt(1, GetBracketAt(0, Category)));

    private string GetBracketAt(int index, string fallback)
    {
        if (index >= 0 && index < Brackets.Count)
            return Brackets[index];
        return fallback;
    }

    private static string GetBracketEmoji(string? bracket)
    {
        var (emoji, label) = ParseBracketParts(bracket);
        if (!string.IsNullOrWhiteSpace(emoji))
            return emoji;

        var b = label;

        if (b.Equals("Neuro", StringComparison.OrdinalIgnoreCase)) return "🧠";
        if (b.Equals("Wizard", StringComparison.OrdinalIgnoreCase)) return "🪄";
        if (b.Equals("Warrior", StringComparison.OrdinalIgnoreCase)) return "⚔️";
        if (b.Equals("Priest", StringComparison.OrdinalIgnoreCase)) return "✨";
        if (b.Equals("Druid", StringComparison.OrdinalIgnoreCase)) return "🌿";
        if (b.Equals("Scout", StringComparison.OrdinalIgnoreCase)) return "🛡️";

        return "❔";
    }

    private static string GetBracketLabel(string? bracket)
    {
        var (_, label) = ParseBracketParts(bracket);
        return string.IsNullOrWhiteSpace(label) ? string.Empty : label;
    }

    private static (string Emoji, string Label) ParseBracketParts(string? bracket)
    {
        var text = (bracket ?? string.Empty).Trim();
        if (text.Length == 0)
            return (string.Empty, string.Empty);

        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length > 1 && LooksLikeEmoji(parts[0]))
            return (parts[0], string.Join(" ", parts.Skip(1)));

        return (string.Empty, text);
    }

    private static bool LooksLikeEmoji(string token)
    {
        foreach (var ch in token)
        {
            if (!char.IsLetterOrDigit(ch))
                return true;
        }

        return false;
    }

    public static (string Icon, string Category, IReadOnlyList<string> Tags) ParseBrackets(IReadOnlyList<string>? brackets)
    {
        return ClassBracketIconHelper.ParseBrackets(brackets);

        if (brackets == null || brackets.Count == 0)
            return ("🛡️", "warrior", Array.Empty<string>());

        var parsed = new List<(string Icon, string Category, string Tag)>();
        foreach (var raw in brackets)
        {
            var entry = ParseBracketToken(raw);
            if (string.IsNullOrWhiteSpace(entry.Tag))
                continue;
            parsed.Add(entry);
        }

        if (parsed.Count == 0)
            return ("🛡️", "warrior", Array.Empty<string>());

        var primary = parsed[0];
        var tags = parsed
            .Select(p => p.Tag)
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return (primary.Icon, primary.Category, tags);
    }

    private static (string Icon, string Category, string Tag) ParseBracketToken(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return ("🛡️", "warrior", string.Empty);

        var parts = raw.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
            return ("🛡️", "warrior", string.Empty);

        if (parts.Length == 1)
        {
            var token = parts[0].Trim();
            return ("🛡️", token, token);
        }

        var icon = parts[0];
        var category = string.Join(" ", parts.Skip(1));
        var tag = $"{icon} {category}".Trim();

        return (string.IsNullOrWhiteSpace(icon) ? "🛡️" : icon, category, tag);
    }

    public static string BuildSummaryFromLevels(Dictionary<string, List<AbilityDefinition>> levels)
    {
        var firstNonEmpty = levels
            .OrderBy(k => int.TryParse(k.Key, out var n) ? n : 999)
            .SelectMany(k => k.Value ?? new List<AbilityDefinition>())
            .Select(ToDisplayName)
            .FirstOrDefault(s => !string.IsNullOrWhiteSpace(s));

        return firstNonEmpty ?? "";
    }

    public static string ExtractPowerBase(labyItems.Services.CharacterClassRecord rec)
    {
        var baseName = rec.Powerbase?.FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(baseName))
            return baseName;

        return rec.PowerCalculations?.FirstOrDefault()?.PowerBase ?? "";
    }
    public async Task EnsureProgressionLoadedAsync()
    {
        if (_progressionLoaded) return;
        _progressionLoaded = true;

        var rows = await Task.Run(async () =>
        {
            var abilitiesByLevel = await GetAbilitiesByLevelAsync().ConfigureAwait(false);
            var lifeByLevel = await GetLifeByLevelAsync().ConfigureAwait(false);
            var builtRows = new List<LevelAbilityRowVm>(8);

            for (var level = 1; level <= 8; level++)
            {
                var hasLife = lifeByLevel.TryGetValue(level, out var p);
                var abilities = abilitiesByLevel.TryGetValue(level, out var defs)
                    ? defs
                    : Array.Empty<AbilityDefinition>();

                builtRows.Add(LevelAbilityRowBuilder.Build(
                    level: level,
                    abilityDefinitions: abilities,
                    body: hasLife ? p.Body.ToString() : string.Empty,
                    loc: hasLife ? p.Loc.ToString() : string.Empty));
            }

            return builtRows;
        }).ConfigureAwait(false);

        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            LevelRows.Clear();
            foreach (var row in rows)
                LevelRows.Add(row);
        });
    }

    public Task ReloadProgressionAsync()
    {
        _progressionLoaded = false;
        return EnsureProgressionLoadedAsync();
    }

    public void MarkProgressionDirty()
    {
        _progressionLoaded = false;
    }

    private async Task<Dictionary<int, IReadOnlyList<AbilityDefinition>>> GetAbilitiesByLevelAsync()
    {
        var result = new Dictionary<int, IReadOnlyList<AbilityDefinition>>();
        var all = await ClassService.GetAllAsync();
        var wanted = LifeScalesService.NormalizeKey(string.IsNullOrWhiteSpace(Key) ? Name : Key);

        var classKey = all.Keys.FirstOrDefault(k => LifeScalesService.NormalizeKey(k) == wanted)
                       ?? all.Keys.FirstOrDefault(k => LifeScalesService.NormalizeKey(k).Contains(wanted) || wanted.Contains(LifeScalesService.NormalizeKey(k)));

        if (classKey == null) return result;
        if (!all.TryGetValue(classKey, out var record) || record?.Levels == null) return result;

        foreach (var kvp in record.Levels)
        {
            var level = ExtractLevel(kvp.Key);
            if (level is < 1 or > 8) continue;

            var abilities = kvp.Value?
                .Where(def => def != null)
                .ToList()
                ?? new List<AbilityDefinition>();

            result[level.Value] = abilities;
        }

        return result;
    }
    private async Task<Dictionary<int, LifeScalePoint>> GetLifeByLevelAsync()
    {
        var result = new Dictionary<int, LifeScalePoint>();

        var className = string.IsNullOrWhiteSpace(Key) ? Name : Key;
        var points = await LifeScalesService.GetLifeScaleAsync(RaceName, className);

        for (var i = 0; i < points.Count && i < 8; i++)
            result[i + 1] = points[i];

        return result;
    }
    private static int? ExtractLevel(string key)
    {
        if (int.TryParse(key, out var n)) return n;
        var m = Regex.Match(key ?? "", "\\d+");
        return m.Success && int.TryParse(m.Value, out n) ? n : null;
    }

    public static string ToDisplayName(AbilityDefinition def)
        => LevelAbilityRowBuilder.ToDisplayName(def);

    private bool _isExpanded;
    public bool IsExpanded
    {
        get => _isExpanded;
        set { if (_isExpanded == value) return; _isExpanded = value; Raise(); }
    }

    private (string Tag2, string Tag3) ResolveTags()
    {
        var tag2 = PowerBase ?? "";
        var tag3 = TBLP > 0 ? $"{TBLP} TBLP" : "";

        if (!string.IsNullOrWhiteSpace(tag2) && !string.IsNullOrWhiteSpace(tag3))
            return (tag2, tag3);

        var tags = BracketLabels
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (tags.Count > 1)
        {
            var primary = tags[0];
            tags.RemoveAt(0);
            tags.Add(primary);
        }

        var idx = 0;
        if (string.IsNullOrWhiteSpace(tag2) && idx < tags.Count)
            tag2 = tags[idx++];

        if (string.IsNullOrWhiteSpace(tag3) && idx < tags.Count)
            tag3 = tags[idx++];

        return (tag2, tag3);
    }

    private IReadOnlyList<string> BuildTagChips()
    {
        var chips = new[] { Tag1, Tag2, Tag3 }
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (IsNonStandard)
            chips.Add("Non-standard");

        return chips;
    }
}
