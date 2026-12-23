// The rules both halves speak: what a rule is, what it can ask of an item, and the messages between the client's editor and
// the server. Compiled into both halves, so they cannot drift.
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace StashAffinitiesShared;

public enum FieldKind
{
    /// <summary>Text or regex over the item's words.</summary>
    Text,
    /// <summary>A fixed list, one or more ticked.</summary>
    Pick,
    /// <summary>A long list the server searches: base types, classes, unique names...</summary>
    Search,
    /// <summary>An affix the server searches, and the tiers of it.</summary>
    Modifier,
    /// <summary>A modifier line the server searches, and what its value adds up to on the item.</summary>
    Stat,
    /// <summary>A number of the item.</summary>
    Number,
    /// <summary>Yes or no.</summary>
    Flag,
    /// <summary>How many of its own conditions the item meets.</summary>
    Count,
}

/// <summary>Something a condition can ask of an item. Many: an item can have several of the values at once.</summary>
public sealed record Field(string Id, string Group, string Label, FieldKind Kind, string Help = "",
    IReadOnlyList<(string Value, string Label)>? Options = null, bool Many = false);

public static class Fields
{
    static (string, string)[] List(params string[] pairs) => [.. pairs.Select(p => p.Split('=')).Select(p => (p[0], p[1]))];

    public static readonly IReadOnlyList<Field> All =
    [
        new("text", "Search", "Search or regex", FieldKind.Text, "As the stash's own search: words are all needed, \"quotes\" keep words (or a regex) together, ! in front means without. Case does not matter."),
        new("details", "Search", "Search with affix tiers", FieldKind.Text, "As the search above, over the item's text with a line like  Prefix: Merciless, Tier 1  added for each affix."),
        new("count", "Search", "Count", FieldKind.Count, "Holds conditions of its own and takes the item when enough of them are met: at least 2, or between 1 and 3 for a minimum and a maximum. At most 0 means none of them."),

        new("class", "Item", "Item class", FieldKind.Search, "Claws, Body Armours, Maps, Skill Gems..."),
        new("base", "Item", "Base type", FieldKind.Search, "The base type, whatever the item is called. Ones of the same name (Two-Stone Ring) are one choice; tell those apart by a modifier value."),
        new("unique", "Item", "Unique name", FieldKind.Search, "An identified unique item."),
        new("rarity", "Item", "Rarity", FieldKind.Pick, "Gems, currency and cards have none.", List("normal=Normal", "magic=Magic", "rare=Rare", "unique=Unique")),
        new("stock", "Item", "Game's own affinity", FieldKind.Search, "The affinity the game itself gives the item: Currency, Essence, Fragment..."),
        new("tag", "Item", "Base tag", FieldKind.Search, "The base type's tags in the game data, such as str_int_armour."),
        new("ilvl", "Item", "Item level", FieldKind.Number),
        new("quality", "Item", "Quality %", FieldKind.Number),
        new("reqlevel", "Item", "Required level", FieldKind.Number),
        new("reqstr", "Item", "Required strength", FieldKind.Number, "Not for gems."),
        new("reqdex", "Item", "Required dexterity", FieldKind.Number, "Not for gems."),
        new("reqint", "Item", "Required intelligence", FieldKind.Number, "Not for gems."),
        new("droplevel", "Item", "Base type's drop level", FieldKind.Number),
        new("stack", "Item", "Stack size", FieldKind.Number),
                new("width", "Item", "Width in cells", FieldKind.Number),
        new("height", "Item", "Height in cells", FieldKind.Number),
        new("strands", "Item", "Memory strands", FieldKind.Number),

        new("maptier", "Maps", "Map tier", FieldKind.Number),
        new("mapquantity", "Maps", "Item quantity %", FieldKind.Number, "The map's own, from its modifiers and quality."),
        new("maprarity", "Maps", "Item rarity %", FieldKind.Number, "The map's own, from its modifiers and quality."),
        new("mappack", "Maps", "Monster pack size %", FieldKind.Number, "The map's own, from its modifiers and quality."),

        new("influence", "State", "Influence", FieldKind.Pick, "", List("shaper=Shaper", "elder=Elder", "crusader=Crusader", "redeemer=Redeemer", "hunter=Hunter", "warlord=Warlord",
            "exarch=Searing Exarch", "eater=Eater of Worlds"), Many: true),
        new("influences", "State", "Number of influences", FieldKind.Number, "Searing Exarch and Eater of Worlds count too."),
        new("corrupted", "State", "Corrupted", FieldKind.Flag),
        new("identified", "State", "Identified", FieldKind.Flag),
        new("fractured", "State", "Fractured", FieldKind.Flag),
        new("synthesised", "State", "Synthesised", FieldKind.Flag),
        new("mirrored", "State", "Mirrored", FieldKind.Flag),
        new("split", "State", "Split", FieldKind.Flag),
        new("foulborn", "State", "Foulborn", FieldKind.Flag),
        new("vestigial", "State", "Vestigial", FieldKind.Flag),
        new("noted", "State", "Has a note or price", FieldKind.Flag),
        new("unobtainable", "State", "Unobtainable", FieldKind.Flag, "Items that can no longer be come by: demigod items, prophecy and other retired league uniques, and bases whose league or recipe is gone. Apart from demigod and other prize items, ones this server still gives out do not count."),
        new("anything", "State", "Any item", FieldKind.Flag, "Every item: for a rule that catches what is left. Give it a high number, so that it is tried last."),

        new("gemkind", "Gems", "Gem kind", FieldKind.Pick, "Normal: not Vaal, transfigured, Awakened, exceptional or Trarthan.", List("normal=Normal", "vaal=Vaal", "transfigured=Transfigured",
            "awakened=Awakened", "exceptional=Exceptional", "trarthan=Trarthan", "imbued=Imbued", "active=Skill gem", "support=Support gem"), Many: true),
        new("gem", "Gems", "Gem name", FieldKind.Search, "An exact gem, transfigured ones included."),
        new("gemtag", "Gems", "Gem tag", FieldKind.Search, "Fire, Spell, Projectile, Aura...", Many: true),
        new("gemlevel", "Gems", "Gem level", FieldKind.Number),
        new("gemmax", "Gems", "At its maximum level", FieldKind.Flag),
        new("gemcolour", "Gems", "Gem colour", FieldKind.Pick, "", List("red=Red", "green=Green", "blue=Blue", "white=White")),

        new("links", "Sockets", "Largest link", FieldKind.Number, "6 for a six-link. An item without sockets has 0."),
        new("sockets", "Sockets", "Sockets", FieldKind.Number),
        new("red", "Sockets", "Red sockets", FieldKind.Number),
        new("green", "Sockets", "Green sockets", FieldKind.Number),
        new("blue", "Sockets", "Blue sockets", FieldKind.Number),
        new("white", "Sockets", "White sockets", FieldKind.Number),
        new("abyssal", "Sockets", "Abyssal sockets", FieldKind.Number),
        new("socketed", "Sockets", "Has gems socketed", FieldKind.Flag),

        new("mod", "Modifiers", "Prefix or suffix", FieldKind.Modifier, "An affix and its tier. Tiers count from 1, the best one the item's base type can have; an Elevated affix counts as 1. Essence and bench crafted affixes have no tier."),
        new("stat", "Modifiers", "Modifier value", FieldKind.Stat, "A modifier line and what it adds up to on the item, catalysts and the like included. Two numbers (Adds # to #) count as their average. A line with a minus (-9% to...) has a negative value: use at most. For what a timeless jewel says, use the search."),
        new("enchant", "Modifiers", "Enchantment from", FieldKind.Pick, "", List("tailoring=Tailoring Orb", "tempering=Tempering Orb", "labyrinth=Labyrinth", "anoint=Anointment",
            "flask=Instilling or Enkindling Orb", "other=Anything else"), Many: true),
        new("affixes", "Modifiers", "Total modifiers", FieldKind.Number, "Prefixes and suffixes together; for a unique, its explicit modifiers. Implicits and enchantments do not count."),
        new("prefixes", "Modifiers", "Prefixes", FieldKind.Number),
        new("suffixes", "Modifiers", "Suffixes", FieldKind.Number),
        new("openprefixes", "Modifiers", "Open prefixes", FieldKind.Number, "How many more prefixes a rare of this base can take (a flask: a magic one)."),
        new("opensuffixes", "Modifiers", "Open suffixes", FieldKind.Number, "How many more suffixes a rare of this base can take (a flask: a magic one)."),
        new("implicits", "Modifiers", "Implicit modifiers", FieldKind.Number),
        new("legacy", "Modifiers", "Has a legacy modifier", FieldKind.Flag, "An affix that nothing gives any more, a value the modifier can no longer roll, or a unique from before its modifiers were changed. Enchantments are not looked at."),
        new("crafted", "Modifiers", "Has a crafted modifier", FieldKind.Flag),
        new("veiled", "Modifiers", "Has a veiled modifier", FieldKind.Flag),

        new("basepercent", "Defences", "Base defence percentile", FieldKind.Number, "The roll of the base defences, 0 to 100. Items without such a roll have none."),
        new("armour", "Defences", "Armour", FieldKind.Number),
        new("evasion", "Defences", "Evasion rating", FieldKind.Number),
        new("shield", "Defences", "Energy shield", FieldKind.Number),
        new("ward", "Defences", "Ward", FieldKind.Number),

        new("dps", "Weapons", "Damage per second", FieldKind.Number),
        new("pdps", "Weapons", "Physical damage per second", FieldKind.Number),
        new("edps", "Weapons", "Elemental damage per second", FieldKind.Number),
        new("speed", "Weapons", "Attacks per second", FieldKind.Number),
        new("crit", "Weapons", "Critical strike chance %", FieldKind.Number),
    ];

    static readonly Dictionary<string, Field> ById = All.ToDictionary(f => f.Id, StringComparer.Ordinal);

    public static Field? Of(string id) => ById.GetValueOrDefault(id);
}

/// <summary>How a condition's ticked values are asked for.</summary>
public enum Match { Any, All, Exactly }

/// <summary>How a number is compared.</summary>
public enum Compare { AtLeast, MoreThan, AtMost, LessThan, Equal, Between }

public sealed class Condition
{
    public string Field = "text";
    public bool Not;
    public Match Match;
    public Compare Compare;
    /// <summary>The number to compare with (and the other end of Between); for an affix, its best and worst tier, 0 for any.</summary>
    public double A, B;
    /// <summary>The search text, for a Text field.</summary>
    public string Text = "";
    public List<string> Values = [];
    /// <summary>What a Count counts. Not another Count.</summary>
    public List<Condition> Conditions = [];

    public Condition Copy() => new() { Field = Field, Not = Not, Match = Match, Compare = Compare, A = A, B = B, Text = Text, Values = [.. Values], Conditions = [.. Conditions.Select(c => c.Copy())] };

    /// <summary>These conditions and the ones inside them.</summary>
    public static IEnumerable<Condition> Each(IEnumerable<Condition> conditions) => conditions.SelectMany(c => c.Conditions.Prepend(c));

    public JsonObject Write()
    {
        var o = new JsonObject { ["f"] = Field };
        if (Not) o["not"] = true;
        if (Match != Match.Any) o["m"] = (int)Match;
        if (Compare != Compare.AtLeast) o["op"] = (int)Compare;
        // JSON has no word for infinity.
        if (A != 0 && double.IsFinite(A)) o["a"] = A;
        if (B != 0 && double.IsFinite(B)) o["b"] = B;
        if (Text.Length > 0) o["t"] = Text;
        if (Values.Count > 0) o["v"] = new JsonArray([.. Values.Select(v => (JsonNode)JsonValue.Create(v))]);
        if (Conditions.Count > 0) o["if"] = new JsonArray([.. Conditions.Select(c => (JsonNode)c.Write())]);
        return o;
    }

    public static Condition? Read(JsonNode? node)
    {
        if (node is not JsonObject o || Json.Text(o, "f") is not { } field || Fields.Of(field) is null) return null;
        int match = Json.Int(o, "m"), compare = Json.Int(o, "op");
        // A comparison or choice of a newer version is not guessed at.
        if (match is < 0 or > (int)Match.Exactly || compare is < 0 or > (int)Compare.Between) return null;
        List<string> values = [.. (o["v"] as JsonArray ?? []).Select(Json.Text).OfType<string>().Where(v => v.Length is > 0 and <= Rule.MaxText).Distinct().Take(Rule.MaxValues)];
        if (Fields.Of(field)!.Options is { } options && values.Any(v => options.All(p => p.Value != v))) return null;
        // One it does not know would change what the others add up to.
        List<Condition?> counted = Fields.Of(field)!.Kind == FieldKind.Count ? [.. (o["if"] as JsonArray ?? []).Select(Read)] : [];
        if (counted.Count > Rule.MaxConditions || counted.Any(c => c is null || Fields.Of(c.Field)!.Kind == FieldKind.Count)) return null;
        return new()
        {
            Field = field, Not = Json.Flag(o, "not"), Match = (Match)match, Compare = (Compare)compare,
            A = Json.Number(o, "a"), B = Json.Number(o, "b"), Text = Json.Cut(Json.Text(o, "t") ?? "", Rule.MaxText), Values = values,
            Conditions = [.. counted.OfType<Condition>()],
        };
    }

    /// <summary>Why the condition cannot say anything yet, or null.</summary>
    public string? Missing() => Fields.Of(Field) switch
    {
        { Kind: FieldKind.Text } when string.IsNullOrWhiteSpace(Text) => "type what to search for",
        { Kind: FieldKind.Pick or FieldKind.Search or FieldKind.Modifier or FieldKind.Stat } when Values.Count == 0 => "choose at least one",
        { Kind: FieldKind.Count } when Conditions.Count == 0 => "add conditions to it",
        { Kind: FieldKind.Count } when Conditions.FirstOrDefault(c => c.Missing() is not null) is { } c => $"{Fields.Of(c.Field)!.Label}: {c.Missing()}",
        _ => null,
    };
}

/// <summary>A tab a rule fills: its index in the stash, which stays its own when tabs are moved or removed.</summary>
public readonly record struct RuleTab(int Index, string Name);

public sealed class Rule
{
    public const int MaxRules = 500, MaxConditions = 40, MaxValues = 200, MaxTabs = 50, MaxText = 2000, MaxName = 80, MaxBytes = 60_000, MaxAllBytes = 1_000_000;

    public string Id = "";
    public string Name = "";
    public bool Enabled = true;
    /// <summary>False when it was read with a condition this version does not know: it stays off, and is not saved over.</summary>
    public bool Whole = true;
    /// <summary>When it is tried: 0 first, then up.</summary>
    public int Priority;
    public List<RuleTab> Tabs = [];
    public List<Condition> Conditions = [];
    /// <summary>The conditions this version does not know, as they were written.</summary>
    List<JsonNode?> _unknown = [];

    public Rule Copy() => new() { Id = Id, Name = Name, Enabled = Enabled, Whole = Whole, Priority = Priority, Tabs = [.. Tabs], Conditions = [.. Conditions.Select(c => c.Copy())], _unknown = _unknown };

    public JsonObject Write() => new()
    {
        ["id"] = Id, ["name"] = Name, ["on"] = Enabled, ["rank"] = Priority,
        ["tabs"] = new JsonArray([.. Tabs.Select(t => (JsonNode)new JsonObject { ["i"] = t.Index, ["n"] = t.Name })]),
        ["if"] = new JsonArray([.. Conditions.Select(c => (JsonNode?)c.Write()), .. _unknown.Select(u => u?.DeepClone())]),
    };

    /// <summary>What the rule says, in short: whether two are the same.</summary>
    public string Stamp() => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Write().ToJsonString())), 0, 16);

    /// <summary>A rule as written, or null when it is not one. A condition this version does not know turns the rule off:
    /// without it the rule would take more than it was meant to.</summary>
    public static Rule? Read(JsonNode? node)
    {
        if (node is not JsonObject o || Json.Text(o, "id") is not { Length: > 0 and <= 40 } id) return null;
        var written = o["if"] as JsonArray ?? [];
        var conditions = written.Select((c, i) => (Written: c, Known: i < MaxConditions ? Condition.Read(c) : null)).ToList();
        bool whole = conditions.All(c => c.Known is not null);
        return new()
        {
            Id = id, Name = Json.Cut(Json.Text(o, "name") ?? "", MaxName), Priority = Math.Max(0, Json.Int(o, "rank")),
            Enabled = Json.Flag(o, "on") && whole, Whole = whole,
            Tabs = [.. (o["tabs"] as JsonArray ?? []).OfType<JsonObject>().Select(t => new RuleTab(Json.Int(t, "i", -1), Json.Cut(Json.Text(t, "n") ?? "", MaxName)))
                .Where(t => t.Index is >= 0 and < ushort.MaxValue).DistinctBy(t => t.Index).Take(MaxTabs)],
            Conditions = [.. conditions.Select(c => c.Known).OfType<Condition>()], _unknown = [.. conditions.Where(c => c.Known is null).Select(c => c.Written)],
        };
    }

    /// <summary>Why the rule sends nothing anywhere yet, or null.</summary>
    public string? Missing() =>
        Conditions.Count == 0 ? "Add at least one condition."
        : Tabs.Count == 0 ? "Choose at least one tab."
        : Conditions.FirstOrDefault(c => c.Missing() is not null) is { } c ? $"{Fields.Of(c.Field)!.Label}: {c.Missing()}." : null;

    /// <summary>Version 1.0 wrote "p", and the highest number was tried first. Such rules are ranked anew in the order they had: 10, 20...</summary>
    public static JsonArray Upgrade(JsonArray rules)
    {
        var old = rules.OfType<JsonObject>().Where(o => Json.Text(o, "id") is not null && !o.ContainsKey("rank")).ToList();
        var order = old.Select(o => Json.Int(o, "p")).Distinct().OrderDescending().ToList();
        foreach (var rule in old)
        {
            rule["rank"] = (order.IndexOf(Json.Int(rule, "p")) + 1) * 10;
            rule.Remove("p");
        }
        return rules;
    }

    /// <summary>The order rules are tried in: priority 0 first, then by name.</summary>
    public static IEnumerable<Rule> InOrder(IEnumerable<Rule> rules) =>
        rules.OrderBy(r => r.Priority).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Id, StringComparer.Ordinal);
}

public static class Json
{
    public static JsonNode? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        try { return JsonNode.Parse(text, documentOptions: new() { MaxDepth = 16 }); }
        catch (JsonException) { return null; }
    }

    public static JsonNode? Parse(ReadOnlySpan<byte> utf8)
    {
        try { return JsonNode.Parse(utf8, documentOptions: new() { MaxDepth = 16 }); }
        catch (JsonException) { return null; }
    }

    // A repeated key throws ArgumentException the first time an object is read.
    static JsonNode? At(JsonObject o, string key)
    {
        try { return o[key]; }
        catch (ArgumentException) { return null; }
    }

    public static string? Text(JsonNode? node)
    {
        try { return node is JsonValue v && v.TryGetValue(out string? s) ? s : null; }
        catch (InvalidOperationException) { return null; } // half a surrogate pair
    }
    public static string? Text(JsonObject o, string key) => Text(At(o, key));
    public static bool Flag(JsonObject o, string key) => At(o, key) is JsonValue v && v.TryGetValue(out bool b) && b;
    public static double Number(JsonObject o, string key) => At(o, key) is JsonValue v && v.TryGetValue(out double d) && double.IsFinite(d) ? d
        : At(o, key) is JsonValue w && w.TryGetValue(out int i) ? i : 0;
    public static int Int(JsonObject o, string key, int missing = 0) =>
        At(o, key) is JsonValue v && (v.TryGetValue(out int i) || v.TryGetValue(out double d) && Whole(d, out i)) ? i : missing;
    static bool Whole(double d, out int i)
    {
        i = double.IsFinite(d) ? (int)Math.Clamp(d, int.MinValue, int.MaxValue) : 0;
        return double.IsFinite(d);
    }

    public static string Cut(string text, int length) => text.Length <= length ? text : text[..length];

    public static string Show(double value) => Math.Round(value, 2).ToString("0.##", CultureInfo.InvariantCulture);
}

/// <summary>
/// The messages: a ruleset action (C→S 0x02ca) with a JSON request, ruleset data (S→C 0x02c9) with a JSON answer. Row 0xf6
/// is no stock ruleset; a client without the mod drops it.
/// Requests: open, labels, put, del, find, test. Answers: begin, tabs, labels, rule, ready, gone, found, tested, error.
/// </summary>
public static class Wire
{
    public const ushort RequestOpcode = 0x02ca;
    public const byte Row = 0xf6;
    public const int MaxBytes = 65_000;
    /// <summary>What a rule's numbers mean: 1 tried the highest priority first, 2 tries 0 first. Halves that differ do not talk.</summary>
    public const int Version = 2;

    /// <summary>A 0x02ca payload after the opcode: the row, a compact length, the JSON.</summary>
    public static byte[] Request(byte[] json)
    {
        int n = json.Length;
        if (n > MaxBytes) throw new ArgumentOutOfRangeException(nameof(json), n, "too long for one message");
        byte[] length = n < 0x80 ? [(byte)n] : n < 0x4000 ? [(byte)(0x80 | n >> 8), (byte)n] : [0xc0, (byte)(n >> 8), (byte)n];
        return [Row, .. length, .. json];
    }
}
