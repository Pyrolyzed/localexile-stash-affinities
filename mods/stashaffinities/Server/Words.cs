using GameServer.Core;
using System.Globalization;
using System.Text.RegularExpressions;

namespace StashAffinities;

/// <summary>A line an item shows, the same line with '#' for its rolled numbers, and what the numbers come to.</summary>
public sealed record WordedLine(string Text, string Key, double Value);

/// <summary>Stats as the lines the game words them in (stat_descriptions.txt).</summary>
public sealed class Words
{
    readonly Dictionary<string, StatDescriptions.Description> _byStat = new(StringComparer.Ordinal);
    readonly Lazy<Dictionary<int, string>> _passives = new(() => Names("PassiveSkills", "PassiveSkillGraphId", "Name"));
    readonly Lazy<Dictionary<int, string>> _supports = new(() => Names("IndexableSupportGems", "Index", "Name"));
    readonly Lazy<Dictionary<int, string>> _skills = new(() => Names("IndexableSkillGems", "Index", "Name1"));
    readonly Lazy<Dictionary<int, string>> _rewards = new(() => Names("AfflictionRewardTypeVisuals", "AfflictionRewardTypes", "Name"));

    public Words(StatDescriptions descriptions)
    {
        foreach (var description in descriptions.All)
            foreach (string stat in description.Stats) _byStat.TryAdd(stat, description);
    }

    static Dictionary<int, string> Names(string table, string key, string name)
    {
        var names = new Dictionary<int, string>();
        if (!ClientTables.Has(table)) return names;
        foreach (var row in ClientTables.Table(table))
            if (row.IntOrNull(key) is int id && row.TextOrNull(name) is { Length: > 0 } text) names.TryAdd(id, text);
        return names;
    }

    /// <summary>Whether the game words the stat in what the server has: not for tinctures, relics and most heist gear.</summary>
    public bool Has(string stat) => _byStat.ContainsKey(stat);

    /// <summary>The lines for stats without wording, by the game's own names for them.</summary>
    public static List<WordedLine> Plain(IEnumerable<(string Stat, int Value)> stats) =>
        [.. stats.Where(s => s.Value != 0).Select(s => (Name: s.Stat.Replace('_', ' ').Trim(), s.Value)).Select(s => new WordedLine($"{s.Name}: {s.Value}", $"{s.Name}: #", s.Value))];

    /// <summary>Whether the stat's value chooses what is said (which conflux, which warband, which passive), not how much.</summary>
    public bool Chooses(string stat)
    {
        if (!_byStat.TryGetValue(stat, out var description)) return false;
        int at = description.Stats.ToList().IndexOf(stat);
        return Ids(stat).Any() || description.Variants.Where(v => at < v.Conditions.Count && int.TryParse(v.Conditions[at], out int exact) && exact != 0
            && !Placeholder.Matches(v.Text).Select((m, i) => m.Groups[1].Length > 0 ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : i).Contains(at))
            .Select(v => v.Text).Distinct().Skip(1).Any();
    }

    /// <summary>The ids the stat can name (a passive, a gem) instead of an amount.</summary>
    public IEnumerable<int> Ids(string stat)
    {
        if (!_byStat.TryGetValue(stat, out var description)) return [];
        int at = description.Stats.ToList().IndexOf(stat) + 1;
        return description.Variants.SelectMany(v => v.Handlers).Where(h => h.Stat == at).Select(h => h.Name).Distinct().SelectMany(IEnumerable<int> (h) => h switch
        {
            "passive_hash" => _passives.Value.Keys,
            "display_indexable_support" or "display_indexable_non_active_support" => _supports.Value.Keys,
            "display_indexable_skill" => _skills.Value.Keys,
            "affliction_reward_type" => _rewards.Value.Keys,
            _ => [],
        });
    }

    /// <summary>The lines for these stats, in their order.</summary>
    public List<WordedLine> Of(IReadOnlyList<(string Stat, int Value)> stats)
    {
        var lines = new List<WordedLine>();
        var values = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (stat, value) in stats) values[stat] = values.GetValueOrDefault(stat) + value;
        var done = new HashSet<StatDescriptions.Description>(ReferenceEqualityComparer.Instance);
        foreach (var (stat, _) in stats)
        {
            if (!_byStat.TryGetValue(stat, out var description) || !done.Add(description)) continue;
            int[] rolled = [.. description.Stats.Select(s => values.GetValueOrDefault(s))];
            if (rolled.All(v => v == 0)) continue;
            if (description.Variants.FirstOrDefault(v => Holds(v, rolled)) is not { } variant) continue;
            var numbers = new List<double>();
            string text = Fill(variant, rolled, numbers, key: false), key = Fill(variant, rolled, null, key: true);
            string[] texts = Split(text), keys = Split(key);
            for (int i = 0, used = 0; i < texts.Length; i++)
            {
                string line = i < keys.Length ? keys[i] : texts[i];
                var own = numbers.Skip(used).Take(line.Count(c => c == '#')).ToList();
                used += own.Count;
                // Only a range is one amount: in "#% chance to gain Onslaught for # seconds" the first number is what counts.
                lines.Add(new(texts[i], line, own.Count == 0 ? 1 : own.Count > 1 && line.Contains("# to #", StringComparison.Ordinal) ? own.Take(2).Average() : own[0]));
            }
        }
        return lines;
    }

    static string[] Split(string text) => [.. text.Replace("\\n", "\n").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)];

    string Fill(StatDescriptions.Variant variant, int[] rolled, List<double>? numbers, bool key)
    {
        int next = 0;
        return Placeholder.Replace(variant.Text, m =>
        {
            int at = m.Groups[1].Length > 0 && int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int named) ? named : next;
            next = at + 1;
            if (at >= rolled.Length) return m.Value;
            decimal value = rolled[at];
            foreach (var handler in variant.Handlers)
                if (handler.Stat == at + 1)
                {
                    if (Named(handler.Name, rolled[at]) is { } name) return name;
                    value = Show(handler.Name, value);
                }
            string plus = m.Groups[2].Value.Contains('+') && value >= 0 ? "+" : "";
            if (key) return plus + "#";
            numbers?.Add((double)value);
            return plus + value.ToString("0.####", CultureInfo.InvariantCulture);
        });
    }

    string? Named(string handler, int value) => handler switch
    {
        "passive_hash" => _passives.Value.GetValueOrDefault(value & 0xffff),
        "display_indexable_support" or "display_indexable_non_active_support" => _supports.Value.GetValueOrDefault(value),
        "display_indexable_skill" => _skills.Value.GetValueOrDefault(value),
        "affliction_reward_type" => _rewards.Value.GetValueOrDefault(value),
        "tree_expansion_jewel_passive" => ClusterJewels.Themes.FirstOrDefault(t => t.Value == value) is { } theme
            ? string.Join('\n', Of([.. theme.Stats]).Select(l => $"Added Small Passive Skills grant: {l.Text}")) is { Length: > 0 } granted ? granted : theme.Name : null,
        _ => null,
    };

    static bool Holds(StatDescriptions.Variant variant, int[] values)
    {
        for (int i = 0; i < variant.Conditions.Count && i < values.Length; i++)
            if (!Meets(variant.Conditions[i], values[i])) return false;
        return true;
    }

    static bool Meets(string condition, int value)
    {
        if (condition.StartsWith('!')) return !int.TryParse(condition.AsSpan(1), out int not) || value != not;
        int bar = condition.IndexOf('|');
        if (bar < 0) return !int.TryParse(condition, out int exact) || value == exact;
        return (!int.TryParse(condition.AsSpan(0, bar), out int low) || value >= low)
            && (!int.TryParse(condition.AsSpan(bar + 1), out int high) || value <= high);
    }

    /// <summary>How a handler changes a value before it is shown.</summary>
    static decimal Show(string handler, decimal v) => handler switch
    {
        "negate" => -v, "negate_and_double" => -2 * v, "double" => 2 * v, "plus_two_hundred" => v + 200,
        "times_twenty" => v * 20, "times_one_point_five" => v * 1.5m, "30%_of_value" => v * 0.3m, "60%_of_value" => v * 0.6m,
        "divide_by_two_0dp" => Math.Truncate(v / 2), "divide_by_three" => Round(v / 3, 2), "divide_by_four" => v / 4, "divide_by_five" => v / 5,
        "divide_by_six" => Round(v / 6, 2), "divide_by_ten_0dp" => Round(v / 10, 0), "divide_by_ten_1dp" or "divide_by_ten_1dp_if_required" => Round(v / 10, 1),
        "divide_by_twelve" => Round(v / 12, 2), "divide_by_fifteen_0dp" => Round(v / 15, 0), "divide_by_twenty" => v / 20,
        "divide_by_twenty_then_double_0dp" => Round(v / 10, 0), "divide_by_fifty" => v / 50,
        "divide_by_one_hundred" or "divide_by_one_hundred_2dp" or "divide_by_one_hundred_2dp_if_required" => Round(v / 100, 2),
        "divide_by_one_hundred_and_negate" => Round(-v / 100, 2), "divide_by_one_thousand" => v / 1000,
        "per_minute_to_per_second" or "per_minute_to_per_second_1dp" => Round(v / 60, 1), "per_minute_to_per_second_0dp" => Round(v / 60, 0),
        "per_minute_to_per_second_2dp" or "per_minute_to_per_second_2dp_if_required" => Round(v / 60, 2),
        "permyriad_per_minute_to_%_per_second" => Round(v / 6000, 2),
        "milliseconds_to_seconds" or "milliseconds_to_seconds_2dp" or "milliseconds_to_seconds_2dp_if_required" => Round(v / 1000, 2),
        "milliseconds_to_seconds_0dp" => Round(v / 1000, 0), "milliseconds_to_seconds_1dp" => Round(v / 1000, 1),
        "deciseconds_to_seconds" or "locations_to_metres" => v / 10, "old_leech_percent" => v / 5, "old_leech_permyriad" => v / 500,
        _ => v,
    };

    static decimal Round(decimal v, int digits) => Math.Round(v, digits, MidpointRounding.AwayFromZero);

    static readonly Regex Placeholder = new(@"\{(\d*)(:[^}]*)?\}", RegexOptions.CultureInvariant);
}
