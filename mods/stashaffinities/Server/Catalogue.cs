using GameServer.Core;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using GameServer.Core.Protocol.Instance;
using StashAffinitiesShared;

namespace StashAffinities;

/// <summary>An affix and its tiers: the mods that differ only in how much they give.</summary>
public sealed record Affix(string Key, string Label, string Detail, IReadOnlyList<ModCatalog.Mod> Tiers)
{
    /// <summary>The key it is picked by: affixes that read the same are one choice.</summary>
    public string PickedAs { get; init; } = Key;
}

/// <summary>A value the editor can pick, by what the rule keeps (Value) and what the player reads.</summary>
public readonly record struct Choice(string Value, string Label, string Detail = "");

/// <summary>What rules can name: base types, classes, uniques, gems, affixes and modifier lines, by the game's own ids.
/// Built once for each state of the item data (mods can add base types and modifiers).</summary>
public sealed class Catalogue
{
    // Mods.dat domains an item's own affixes come from besides its base type's: bench crafts, fossils, veiled, unveiled.
    const int CraftedDomain = 9, DelveDomain = 16, VeiledDomain = 26, UnveiledDomain = 28;
    // The base types without modifiers (currency, gems, cards) share this one; monsters, chests and areas are not items.
    public const int NoAffixDomain = 43;
    const int MonsterDomain = 3, ChestDomain = 4;

    static readonly ConditionalWeakTable<object, Catalogue> Built = new();

    public static Catalogue For(ItemCatalog items) => Built.GetValue(items.Mods.All, _ => new Catalogue(items));

    public static void Forget() => Built.Clear();

    readonly ItemCatalog _items;
    readonly Dictionary<ushort, Affix> _affixOf = [];
    readonly Dictionary<string, Affix> _affixes = new(StringComparer.Ordinal);
    readonly HashSet<int> _domains;
    readonly Lazy<List<Choice>> _affixChoices, _statChoices;
    readonly Lazy<Dictionary<string, string>> _classNames;
    readonly HashSet<(int Gem, int Variant)> _transfigured = [];
    readonly Lazy<Dictionary<int, string>> _stockNames;
    readonly Lazy<(Dictionary<string, string> Names, List<string> Rows)> _gemTags;
    readonly Dictionary<(int Gem, int Variant), int> _gemEffects = [];

    public Words Words { get; } = new(StatDescriptions.Load());

    Catalogue(ItemCatalog items)
    {
        _items = items;
        _domains = [.. items.All.Select(t => t.ModDomain), CraftedDomain, DelveDomain, VeiledDomain, UnveiledDomain];
        _domains.ExceptWith([NoAffixDomain, MonsterDomain, ChestDomain]);
        var chooses = new Dictionary<string, bool>(StringComparer.Ordinal);
        string KeyOf(ModCatalog.Mod mod) => $"{mod.Domain}|{mod.GenerationType}|{mod.ModType}|{string.Join(',', mod.Stats.Select(s =>
        {
            if (s is { Min: 0, Max: 0 }) return $"{s.Name}=0";
            if (!chooses.TryGetValue(s.Name, out bool choice)) chooses[s.Name] = choice = Words.Chooses(s.Name);
            return choice && s.Min == s.Max ? $"{s.Name}={s.Max}" : s.Name; // a roll is an amount
        }))}";
        var affixes = items.Mods.All.Where(m => m.GenerationType is ItemRolls.Prefix or ItemRolls.Suffix && _domains.Contains(m.Domain))
            .GroupBy(KeyOf, StringComparer.Ordinal).Select(g => (g.Key, Tiers: g.OrderByDescending(m => m.Level).ToList()))
            .Select(g => new Affix(g.Key, LabelOf(g.Tiers[0]), KindOf(g.Tiers[0]), g.Tiers));
        // What reads the same on the same side is one choice, whichever ladder (one hand, two hands, an influence) it is from.
        foreach (var same in affixes.GroupBy(a => a.Label.Length > 0 ? (a.Label, a.Detail) : (a.Key, "")))
        {
            string picked = same.Select(a => a.Key).Min(StringComparer.Ordinal)!;
            string[] names = [.. same.OrderByDescending(a => a.Tiers.Count).Select(a => a.Tiers[0].Name).Where(n => n.Length > 0).Distinct()];
            int most = same.Max(a => a.Tiers.Count);
            string detail = $"{same.First().Detail}{string.Concat(names.Take(3).Select(n => $", {n}"))}{(names.Length > 3 ? "..." : "")}, {most} {(most == 1 ? "tier" : "tiers")}";
            foreach (var affix in same.Select(a => a with { PickedAs = picked, Detail = detail }))
            {
                _affixes[affix.Key] = affix;
                foreach (var mod in affix.Tiers) _affixOf[mod.Hash] = affix;
            }
        }
        _gemTags = new(() => ClientTables.Has("GemTags") && ClientTables.Has("GemEffects")
            ? (Column("GemTags", "Id", "Tag"), [.. ClientTables.Table("GemTags").Select(r => r.TextOrNull("Id") ?? "")]) : ([], []));
        // A transfigured gem is its gem's own variant, whose GemEffects row is named ...AltX, AltY or AltZ.
        if (ClientTables.Has("GemEffects") && ClientTables.Has("SkillGems"))
            foreach (var gem in ClientTables.Table("SkillGems"))
                if (gem.IntOrNull("BaseItemTypesKey") is int type)
                    foreach (var (effect, variant) in gem.Ints("GemVariants").Select((e, i) => (e, i)))
                    {
                        _gemEffects[(type, variant)] = effect;
                        if (ClientTables.Table("GemEffects").Row(effect)?.Text("Id") is { } id && Regex.IsMatch(id, "Alt[XYZ]$")) _transfigured.Add((type, variant));
                    }
        _classNames = new(() => Column("ItemClasses", "Id", "Name"));
        _stockNames = new(() =>
        {
            var names = new Dictionary<int, string>();
            if (ClientTables.Has("StashTabAffinities"))
                foreach (var row in ClientTables.Table("StashTabAffinities"))
                    if (row.IntOrNull("Id") is int id && row.TextOrNull("Name") is { } name) names[id] = name;
            return names;
        });
        _classKeys = new(() => OneEach(_classNames.Value.OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => (c.Key, c.Value))));
        _baseKeys = new(() => OneEach(Bases().Select(b => (b.Value, b.Label))));
        _gemKeys = new(() => OneEach(Gems().Select(g => (g.Value, g.Label))));
        _affixChoices = new(() => [.. _affixes.Values.Where(a => a.Label.Length > 0 && a.PickedAs == a.Key).Select(a => new Choice(a.Key, a.Label, a.Detail)).OrderBy(c => c.Label, StringComparer.Ordinal)]);
        _statChoices = new(StatLines);
        _given = new(Given);
    }

    static Dictionary<string, string> Column(string table, string key, string value)
    {
        var all = new Dictionary<string, string>(StringComparer.Ordinal);
        if (ClientTables.Has(table))
            foreach (var row in ClientTables.Table(table))
                if (row.TextOrNull(key) is { } k && row.TextOrNull(value) is { Length: > 0 } v) all.TryAdd(k, v);
        return all;
    }

    // ---- Affixes ----

    // A named affix whose line the game leaves out goes by its stats, so it can still be picked.
    string LabelOf(ModCatalog.Mod mod)
    {
        int[] values = [.. mod.Stats.Select(s => s.Max != 0 ? s.Max : s.Min)];
        var lines = LinesOf(mod, values);
        if (lines.Count == 0 && mod.Name.Length > 0) lines = Words.Plain(Said(mod, values));
        return lines.Count == 0 ? mod.Name : string.Join(" / ", lines.Select(l => l.Key).Distinct());
    }

    /// <summary>A modifier's stats that say something of the item: not those of an aura it gives others ("Nearby Enemies have
    /// -9% to Fire Resistance" carries the enemies' own resistance beside its line).</summary>
    public static IEnumerable<(string Stat, int Value)> Said(ModCatalog.Mod mod, IEnumerable<int> values)
    {
        bool others = GivesOthersAura(mod);
        return mod.Stats.Zip(values).Where(s => !others || s.First.Local || s.First.Name.StartsWith("local_display_", StringComparison.Ordinal)).Select(s => (s.First.Name, s.Second));
    }

    // As ItemModStats tells them.
    public static bool GivesOthersAura(ModCatalog.Mod mod) => mod.Stats.Any(s => s.Name.StartsWith("local_display_", StringComparison.Ordinal)
        && s.Id != Stat.LocalDisplayEnemiesKilledNearbyCountAsBeingKilledByYou && !StatConditions.SourceLocalCondition(s.Name)
        && (s.Name.Contains("nearby", StringComparison.OrdinalIgnoreCase) || s.Name.EndsWith("_debuff", StringComparison.OrdinalIgnoreCase)));

    /// <summary>Whether none of a named modifier's stats has wording.</summary>
    public bool Wordless(ModCatalog.Mod mod) => mod.Name.Length > 0 && !mod.Stats.Any(s => Words.Has(s.Name));

    List<WordedLine> LinesOf(ModCatalog.Mod mod, IEnumerable<int> values) => Wordless(mod) ? Words.Plain(Said(mod, values)) : Words.Of([.. Said(mod, values)]);

    static string KindOf(ModCatalog.Mod mod) => (mod.GenerationType == ItemRolls.Prefix ? "prefix" : "suffix") + mod.Domain switch
        {
            1 => "", 2 => ", flasks", CraftedDomain => ", crafted", 10 => ", jewels", 13 => ", abyss jewels", 5 => ", maps", DelveDomain => ", fossils", 21 => ", cluster jewels",
            VeiledDomain => ", veiled", UnveiledDomain => ", unveiled", 22 => ", contracts and blueprints", 23 => ", heist gear", 34 => ", tinctures", 35 => ", charms", 37 => ", idols",
            38 => ", grafts", 39 => ", charts", _ => ", other",
        };

    public Affix? AffixOf(ModCatalog.Mod mod) => _affixOf.GetValueOrDefault(mod.Hash);

    /// <summary>Whether a rule's kept affixes name this one.</summary>
    public bool Names(IEnumerable<string> picked, Affix affix) => picked.Any(p => (_affixes.GetValueOrDefault(p)?.PickedAs ?? p) == affix.PickedAs);

    /// <summary>The affix's tier on an item with these tags, 1 the best it can roll there; null when it cannot roll there
    /// (an essence's, a bench craft). What only the item's influence lets it roll has tiers of its own: plain is the tags
    /// without it. An Elevated affix is past the best tier.</summary>
    public int? TierOf(ModCatalog.Mod mod, IReadOnlySet<string> tags, IReadOnlySet<string> plain)
    {
        if (AffixOf(mod) is not { } affix) return null;
        if (mod.Name.Contains("Elevated ", StringComparison.Ordinal)) return 1; // "Elevated Shaper's", "of the Elevated Conquest"
        if (mod.WeightFor(tags) <= 0) return null;
        bool influenced = mod.WeightFor(plain) <= 0;
        return 1 + affix.Tiers.Where(t => t.Level > mod.Level && t.WeightFor(tags) > 0 && t.WeightFor(plain) <= 0 == influenced).Select(t => t.Level).Distinct().Count();
    }

    /// <summary>What a modifier says, in short.</summary>
    public string Describe(ModCatalog.Mod mod) => LabelOf(mod) is { Length: > 0 } label ? label : mod.Id;

    readonly Lazy<HashSet<int>> _given;

    /// <summary>Whether nothing gives this prefix or suffix any more: it cannot roll, and no craft adds it.</summary>
    public bool IsRetired(ModCatalog.Mod mod)
    {
        if (mod.GenerationType is not (ItemRolls.Prefix or ItemRolls.Suffix) || !_domains.Contains(mod.Domain) || _given.Value.Contains(mod.Row)) return false;
        // Equipment, flasks and jewels: fossils', veiled, maps', tinctures' and the like go by other tables than the weights.
        return (mod.Domain == CraftedDomain || mod.Domain is 1 or 2 or 10 or 13 or 21 && !Rolls(mod))
            && !Elsewhere.Any(e => mod.Id.Contains(e, StringComparison.OrdinalIgnoreCase)) && !Givers.Contains(mod.Name);
    }

    // Necropolis' crafting is gone, and its tags with it.
    static bool Rolls(ModCatalog.Mod mod) => mod.SpawnWeights.Any(w => w.Weight > 0 && !w.Tag.StartsWith("necropolis", StringComparison.Ordinal));

    // What a craft or encounter adds without a weight, by parts of its id or by its name (as ItemCrafter tells them).
    static readonly string[] Elsewhere = ["Royale", "Delve", "Recombinator", "AspectCrafted", "EnhancedMod", "BreachBody", "DeepwaterSword",
        // An Abyss' belts, the Mutewind warband's boots and Blessing of God.
        "SearchingJewelEffect", "MurderousJewelEffect", "HypnoticJewelEffect", "GhastlyJewelEffect", "CannotBeFrozenWarbands", "ReduceGlobalFlatManaCostStrIntMasterVendor"];
    static readonly HashSet<string> Givers = new(new[] { "Subterranean", "of the Underground", "of Farrul", "of Saqawal", "of Fenumus", "of Craiceann" }
        .Concat(new[] { "Guatelitzi", "Topotante", "Xopec", "Matatl", "Tacati", "Citaqualotl", "Puhuarte" }.SelectMany(a => new[] { a + "'s", "of " + a })), StringComparer.OrdinalIgnoreCase);

    // The rows of the modifiers that crafts name: essences, fossils, beasts, the bench, elevated influence.
    static HashSet<int> Given()
    {
        var rows = new HashSet<int>();
        void Add(string table, Func<string, bool> column, Func<ClientRow, bool>? when = null)
        {
            if (!ClientTables.Has(table)) return;
            var all = ClientTables.Table(table);
            string[] columns = [.. all.Columns.Where(column)];
            foreach (var row in all)
                if (when?.Invoke(row) != false)
                    foreach (string name in columns)
                        foreach (object? value in row.Get(name) as object?[] ?? [row.Get(name)])
                            if (value is long or int) rows.Add(Convert.ToInt32(value));
        }
        Add("Essences", c => c.Contains("ModsKey", StringComparison.OrdinalIgnoreCase) && !c.Contains("Monster", StringComparison.OrdinalIgnoreCase));
        Add("DelveCraftingModifiers", c => c is "AddedModsKeys" or "ForcedAddModsKeys" or "SellPrice_ModsKeys");
        Add("BestiaryFamilies", c => c == "ModsKeys");
        Add("BestiaryRecipes", c => c == "FlaskMod");
        Add("CraftingBenchOptions", c => c == "AddMod", r => !r.Bool("IsDisabled"));
        Add("InfluenceModUpgrades", c => c == "UpgradedMod");
        foreach (string special in new[] { "EclipseMods", "AfflictionEndgameWaveMods", "AfflictionRewardMapMods" }) Add(special, c => c == "ModsKey");
        return rows;
    }

    // ---- Names ----

    // What reads the same is one choice, kept by one id: Map and MapKey are both "Maps", some gems and many base types have an old row.
    readonly Lazy<Dictionary<string, string>> _classKeys, _gemKeys, _baseKeys;

    static Dictionary<string, string> OneEach(IEnumerable<(string Value, string Label)> all) => all.GroupBy(c => c.Label, StringComparer.Ordinal)
        .SelectMany(g => g.Select(c => (c.Value, First: g.First().Value))).DistinctBy(c => c.Value).ToDictionary(c => c.Value, c => c.First, StringComparer.Ordinal);

    /// <summary>The id a value is matched by.</summary>
    public string KeyFor(string field, string value) => (field switch { "class" => _classKeys.Value, "gem" => _gemKeys.Value, "base" => _baseKeys.Value, _ => null })?.GetValueOrDefault(value) ?? value;

    public string ClassName(ItemCatalog.BaseType type) => _classNames.Value.GetValueOrDefault(type.Class) ?? type.Class;

    public bool IsTransfigured(ItemCatalog.GemType gem, ItemCatalog.GemVariant variant) => _transfigured.Contains((gem.Row, variant.Index));

    /// <summary>The gem's tags (GemTags ids) that its tooltip shows.</summary>
    public IEnumerable<string> GemTagsOf(ItemCatalog.BaseType type, int variant) =>
        _gemEffects.TryGetValue((type.Row, variant), out int effect) && _gemTags.Value.Rows is { Count: > 0 } rows && ClientTables.Table("GemEffects").Row(effect) is { } row
            ? row.Ints("GemTags").Where(t => t >= 0 && t < rows.Count).Select(t => rows[t]).Where(_gemTags.Value.Names.ContainsKey) : [];

    /// <summary>The map bonus a quality raises, and by how many percent of it: the ordinary one is quantity.</summary>
    public (uint Stat, int Scale) MapQuality(byte? kind)
    {
        if (kind is byte row && ClientTables.Has("AlternateQualityTypes") && ClientTables.Table("AlternateQualityTypes").Row(row) is { } quality)
            return quality.Ints("MapStats") is [int stat, ..] ? ((uint)stat + 1, quality.IntOrNull("__col5") ?? 100) : (0, 0);
        return (Stat.MapItemDropQuantityPlusPct, 100);
    }

    public static string GemKey(ItemCatalog.BaseType type, int variant) => $"{type.Id}|{variant}";

    /// <summary>What a rule's kept value is called.</summary>
    public string LabelFor(string field, string value) => field switch
    {
        "class" => _classNames.Value.GetValueOrDefault(value) ?? value,
        "base" => _items.All.FirstOrDefault(t => t.Id == value)?.Name ?? value,
        "gem" when value.LastIndexOf('|') is > 0 and int bar && int.TryParse(value.AsSpan(bar + 1), out int variant)
            => _items.All.FirstOrDefault(t => t.Id == value[..bar]) is { } type && _items.Gem(type) is { } gem ? gem.Variant(variant).Name : value,
        "gemtag" => _gemTags.Value.Names.GetValueOrDefault(value) ?? value,
        "stock" => int.TryParse(value, out int id) ? _stockNames.Value.GetValueOrDefault(id) ?? value : value,
        "mod" => _affixes.GetValueOrDefault(value) is { } affix ? $"{affix.Label} ({affix.Detail})" : value,
        _ => value,
    };

    // ---- Searching ----

    IEnumerable<Choice> ChoicesFor(string field) => field switch
    {
        "class" => _items.All.Where(Obtainable).Select(t => t.Class).Distinct().Where(c => _classNames.Value.ContainsKey(c)).Select(c => KeyFor(field, c)).Distinct().Select(c => new Choice(c, _classNames.Value[c])),
        "base" => Bases().Where(b => KeyFor(field, b.Value) == b.Value),
        "gem" => Gems().Where(g => KeyFor(field, g.Value) == g.Value),
        "unique" => GameDataCatalog.Uniques.Select(u => u.Name).Distinct().Select(n => new Choice(n, n)),
        "gemtag" => _gemTags.Value.Names.Select(t => new Choice(t.Key, t.Value)),
        "stock" => _stockNames.Value.Select(n => new Choice(n.Key.ToString(), n.Value)),
        "tag" => _items.All.SelectMany(t => t.Tags).Distinct().Select(t => new Choice(t, t)),
        "mod" => _affixChoices.Value,
        "stat" => _statChoices.Value,
        _ => [],
    };

    IEnumerable<Choice> Bases() => _items.All.Where(t => Obtainable(t) && _items.Gem(t) is null).Select(t => new Choice(t.Id, t.Name, ClassName(t)));

    IEnumerable<Choice> Gems() => _items.All.Where(Obtainable).Select(t => (Type: t, Gem: _items.Gem(t))).Where(g => g.Gem is not null)
        .SelectMany(g => g.Gem!.Variants.Select((v, i) => (g.Type, g.Gem, Variant: v, Index: i))).Where(g => g.Variant.Creatable || g.Gem.IsAwakened && !g.Variant.Name.StartsWith("[", StringComparison.Ordinal))
        .Select(g => new Choice(GemKey(g.Type, g.Index), g.Variant.Name, IsTransfigured(g.Gem, g.Variant) ? "transfigured" : g.Gem.IsSupport ? "support" : g.Gem.IsVaal ? "Vaal" : ""));

    /// <summary>Whether the base type is a real item's, not a placeholder's or another game mode's.</summary>
    public static bool Obtainable(ItemCatalog.BaseType t) => t.Name.Length > 0 && !t.Id.Contains("Royale", StringComparison.Ordinal) && !t.Name.Contains("Playtest", StringComparison.Ordinal)
        && !t.Name.StartsWith("[DNT", StringComparison.Ordinal);

    List<Choice> StatLines()
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var named = new HashSet<string>(StringComparer.Ordinal);
        foreach (var mod in _items.Mods.All)
            if (_domains.Contains(mod.Domain) && mod.Stats.Count > 0 && !mod.Id.Contains("Royale", StringComparison.Ordinal))
            {
                foreach (var line in LinesOf(mod, mod.Stats.Select(s => s.Max))) keys.Add(line.Key);
                // One can be worded another way ("Gain a Charge"), and so can less than nothing.
                foreach (var line in LinesOf(mod, mod.Stats.Select(s => s.Min))) keys.Add(line.Key);
                // A stat that names a passive or gem has a line for each.
                foreach (var stat in mod.Stats)
                    if (named.Add(stat.Name))
                        foreach (int id in Words.Ids(stat.Name))
                            foreach (var line in Words.Of([(stat.Name, id)])) keys.Add(line.Key);
            }
        foreach (var theme in ClusterJewels.Themes)
            foreach (var line in Words.Of([("local_jewel_expansion_passive_node_index", theme.Value)])) keys.Add(line.Key);
        return [.. keys.Order(StringComparer.Ordinal).Select(k => new Choice(k, k))];
    }

    /// <summary>The choices whose name has every word of the query, the closest first, and how many there are.</summary>
    public (List<Choice> Shown, int Total) Find(string field, string query, int most)
    {
        string[] words = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var found = ChoicesFor(field).Where(c => words.All(w => c.Label.Contains(w, StringComparison.OrdinalIgnoreCase) || c.Detail.Contains(w, StringComparison.OrdinalIgnoreCase))).ToList();
        string whole = string.Join(' ', words);
        return ([.. found.OrderBy(c => c.Label.Equals(whole, StringComparison.OrdinalIgnoreCase) ? 0 : c.Label.StartsWith(whole, StringComparison.OrdinalIgnoreCase) ? 1
            : c.Label.Contains(whole, StringComparison.OrdinalIgnoreCase) ? 2 : 3).ThenBy(c => c.Label.Length).ThenBy(c => c.Label, StringComparer.Ordinal).ThenBy(c => c.Detail, StringComparer.Ordinal).Take(most)], found.Count);
    }
}
