using System.Text;
using GameServer.Core;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using StashAffinitiesShared;

namespace StashAffinities;

/// <summary>The game data an item is read with: the player's league's.</summary>
public sealed record Source(ItemCatalog Items, ItemRolls Rolls, UniqueCatalog Uniques, SkillCatalog Skills)
{
    public Catalogue Catalogue { get; } = Catalogue.For(Items);
    public static Source For(Player player) => new(Game.ItemsFor(player), Game.RollsFor(player), Game.UniquesFor(player), Game.SkillsFor(player));
}

/// <summary>One item, and everything a rule can ask of it. An unidentified item's explicit modifiers and name stay unknown,
/// as they are to the player.</summary>
public sealed class ItemView
{
    const int CraftedDomain = 9, VeiledDomain = 26;

    readonly Source _source;
    readonly Item _item;
    readonly ItemCatalog.BaseType? _type;
    readonly ItemCatalog.GemType? _gem;
    readonly List<(ItemMod Mod, ModCatalog.Mod Row, bool Fractured)> _mods;
    readonly Lazy<IReadOnlySet<string>> _tags, _plainTags;
    readonly Lazy<List<(string Section, WordedLine Line)>> _lines;
    readonly Lazy<string> _text, _details;
    readonly Lazy<(ItemWeaponStats.Result Stats, double Crit)?> _weapon;
    readonly Lazy<(int Armour, int Evasion, int Shield, int Ward)?> _defences;
    readonly Lazy<string?> _unique;
    readonly Lazy<(int Str, int Dex, int Int)?> _needs;
    readonly Lazy<(bool? Is, string Why)> _legacy;
    readonly Lazy<(bool? Is, string Why)> _unobtainable;

    public ItemView(Source source, Item item)
    {
        // Only what the player can see of an unidentified item: its hidden modifiers count in no number either.
        if (!item.Identified) item = item with { Mods = [.. item.Mods.Where(m => m.Section != ModSection.Explicit)] };
        (_source, _item) = (source, item);
        _type = source.Items.ByHash(item.TypeHash);
        _gem = _type is { } t ? source.Items.Gem(t) : null;
        int explicits = 0;
        _mods = [.. Shown(source.Items.Mods, item).Select(m => (Mod: m, Row: source.Items.Mods.ByHash(m.Hash), Fractured: m.Section == ModSection.Explicit && explicits++ < item.FracturedCount))
            .Where(m => m.Row is not null && m.Mod.Section != ModSection.Hidden && (item.Identified || m.Mod.Section != ModSection.Explicit)).Select(m => (m.Mod, m.Row!, m.Fractured))];
        _tags = new(() => Tags(item.Influences));
        _plainTags = new(() => Tags(ItemInfluence.None));
        _lines = new(Lines);
        _text = new(() => Describe(details: false));
        _details = new(() => Describe(details: true));
        _weapon = new(Weapon);
        _defences = new(Defences);
        _needs = new(() => _type is { } worn && _gem is null ? ItemModStats.AttributeRequirements(source.Items, item, worn) : null);
        _unique = new(() => item is { Rarity: ItemRarity.Unique, Identified: true } ? source.Uniques.NameOf(item) : null);
        _legacy = new(() => Legacy.Of(source, item));
        _unobtainable = new(() => (Unobtainable.Is(source, item), ""));
    }

    // The item's modifiers with the values its tooltip shows: catalysts, and what raises its other modifiers, included. The
    // game yields them in the item's order, those of the item itself (local) and the others apart; one it leaves out stays raw.
    static IEnumerable<ItemMod> Shown(ModCatalog mods, Item item)
    {
        if (item.Mods.Count == 0) yield break;
        using var local = ItemModStats.Values(item, mods, local: true).GetEnumerator();
        using var other = ItemModStats.Values(item, mods, local: false).GetEnumerator();
        bool hasLocal = local.MoveNext(), hasOther = other.MoveNext();
        foreach (var mod in item.Mods)
        {
            if (mods.ByHash(mod.Hash) is not { } row) { yield return mod; continue; }
            int[] values = [.. mod.Values];
            bool others = Catalogue.GivesOthersAura(row);
            for (int i = 0; i < values.Length && i < row.Stats.Count; i++)
                if (row.Stats[i].Local ? hasLocal && local.Current.Id == row.Stats[i].Id : hasOther && !others && other.Current.Id == row.Stats[i].Id)
                {
                    values[i] = (row.Stats[i].Local ? local : other).Current.Value;
                    if (row.Stats[i].Local) hasLocal = local.MoveNext(); else hasOther = other.MoveNext();
                }
            yield return mod with { Values = values };
        }
    }

    /// <summary>What the item is called.</summary>
    public string Name => _gem is not null ? _source.Items.GemName(_item)
        : _item.CustomName is { Length: > 0 } custom ? custom
        : !_item.Identified ? BaseName
        : _item.Rarity switch
        {
            ItemRarity.Unique => (_item.Foulborn ? "Foulborn " : "") + (_unique.Value ?? BaseName),
            ItemRarity.Rare when _item.NameWords.Count > 0 => $"{_source.Rolls.NameOf(_item.NameWords)} {BaseName}",
            ItemRarity.Magic => string.Join(' ', new[] { AffixName(ItemRolls.Prefix), BaseName, AffixName(ItemRolls.Suffix) }.Where(p => p.Length > 0)),
            _ => BaseName,
        };

    public string BaseName => _type?.Name ?? "?";

    string AffixName(int side) => _mods.FirstOrDefault(m => m.Mod.Section == ModSection.Explicit && m.Row.GenerationType == side).Row?.Name ?? "";

    /// <summary>The item's lines, as its tooltip words them.</summary>
    public string Text => _text.Value;

    // ---- Conditions ----

    /// <summary>Whether the item is what the condition asks, and what it has instead. A condition that says nothing yet, or a
    /// search that cannot be read, is never met, not even turned around.</summary>
    public (bool Met, string Has) Check(Condition condition, Func<Condition, Search?> searches, Patience patience) =>
        Judge(condition, searches, patience) is var (met, has) ? (met == true, has) : default;

    // Null where it cannot be said, turned around or not.
    (bool? Met, string Has) Judge(Condition condition, Func<Condition, Search?> searches, Patience patience)
    {
        if (condition.Missing() is not null || Fields.Of(condition.Field) is not { } field) return (null, "");
        var (met, has) = field.Kind switch
        {
            FieldKind.Count => Count(condition, searches, patience),
            FieldKind.Text => (searches(condition)?.In(field.Id == "details" ? _details.Value : _text.Value, patience), ""),
            FieldKind.Number when !_item.Identified && field.Id is "affixes" or "prefixes" or "suffixes" or "openprefixes" or "opensuffixes" => (null, "unidentified"),
            FieldKind.Number => Compare(condition, Number(field.Id)),
            FieldKind.Flag when field.Id == "legacy" => _legacy.Value,
            FieldKind.Flag when field.Id == "unobtainable" => _unobtainable.Value,
            // What an unidentified item's modifiers are is not known.
            FieldKind.Flag => (Flag(field.Id) || _item.Identified || field.Id is not ("crafted" or "veiled") ? Flag(field.Id) : null, ""),
            FieldKind.Modifier => Affix(condition),
            FieldKind.Stat => Stat(condition),
            _ => Pick(condition, field),
        };
        return (met is bool known ? known != condition.Not : null, has);
    }

    // Of the conditions inside, how many are met. Those that cannot be said matter only where they could tip it.
    (bool?, string) Count(Condition c, Func<Condition, Search?> searches, Patience patience)
    {
        var each = c.Conditions.Select(i => Judge(i, searches, patience).Met).ToList();
        int met = each.Count(m => m == true), most = met + each.Count(m => m is null);
        bool? result = Compare(c, met).Item1;
        for (int n = met + 1; n <= most; n++)
            if (Compare(c, n).Item1 != result) result = null;
        return (result, $"{(most > met ? $"{met} to {most}" : $"{met}")} of {each.Count}");
    }

    static (bool?, string) Compare(Condition c, double? number)
    {
        if (number is not double n) return (false, "none");
        n = Math.Round(n, 2); // as it is shown
        return (c.Compare switch
        {
            StashAffinitiesShared.Compare.AtLeast => n >= c.A, StashAffinitiesShared.Compare.MoreThan => n > c.A,
            StashAffinitiesShared.Compare.AtMost => n <= c.A, StashAffinitiesShared.Compare.LessThan => n < c.A,
            StashAffinitiesShared.Compare.Equal => Math.Abs(n - c.A) < 0.005,
            _ => n >= Math.Min(c.A, c.B) && n <= Math.Max(c.A, c.B),
        }, Json.Show(n));
    }

    (bool?, string) Pick(Condition c, Field field)
    {
        var has = ValuesOf(field.Id);
        if (field.Id == "unique" && _item is { Rarity: ItemRarity.Unique, Identified: false }) return (null, "unidentified");
        List<string> asked = [.. c.Values.Select(v => _source.Catalogue.KeyFor(field.Id, v)).Distinct()];
        bool met = !field.Many || c.Match == Match.Any ? asked.Any(has.Contains)
            : asked.All(has.Contains) && (c.Match == Match.All || Closed(field, has).Count == Closed(field, asked).Count);
        return (met, has.Count == 0 ? "none" : string.Join(", ", has.Take(6).Select(v => field.Options is { } options
            ? options.FirstOrDefault(o => o.Value == v).Label ?? v : _source.Catalogue.LabelFor(field.Id, v))));
    }

    // "Exactly" compares what the values exclude: that a Vaal gem is also a skill gem says nothing against "exactly Vaal".
    static HashSet<string> Closed(Field field, IEnumerable<string> has) =>
        [.. has.Where(v => field.Id != "gemkind" || v is not ("active" or "support"))];

    (bool?, string) Affix(Condition c)
    {
        string has = "none";
        foreach (var (_, row, _) in Affixes())
        {
            if (_source.Catalogue.AffixOf(row) is not { } affix || !_source.Catalogue.Names(c.Values, affix)) continue;
            int? tier = Tier(row);
            has = tier is int t ? $"tier {t}" : "no tier";
            double worst = c.B > 0 ? Math.Max(c.A, c.B) : double.MaxValue, best = c.B > 0 ? Math.Min(c.A, c.B) : c.A;
            if (c.A <= 0 && c.B <= 0 || tier is int n && n >= best && n <= worst) return (true, has);
        }
        return Unseen(has);
    }

    int? Tier(ModCatalog.Mod row) => _source.Catalogue.TierOf(row, _tags.Value, _plainTags.Value);

    // What an unidentified item lacks is not known: neither "has" nor "does not have" holds.
    (bool?, string) Unseen(string has) => _item.Identified ? (false, has) : (null, "unidentified");

    (bool?, string) Stat(Condition c)
    {
        double best = 0;
        bool any = false;
        var sums = _lines.Value.Where(l => c.Values.Contains(l.Line.Key)).GroupBy(l => l.Line.Key).Select(g => g.Sum(l => l.Line.Value)).ToList();
        foreach (double sum in sums)
        {
            (any, best) = (true, sum);
            if (Compare(c, sum) is (true, var has)) return (true, has);
        }
        return Unseen(any ? Json.Show(best) : "none");
    }

    HashSet<string> ValuesOf(string field)
    {
        var has = new HashSet<string>(StringComparer.Ordinal);
        void Add(string value, bool when) { if (when) has.Add(value); }
        switch (field)
        {
            case "class": Add(_source.Catalogue.KeyFor(field, _type?.Class ?? ""), _type is not null); break;
            case "base": Add(_source.Catalogue.KeyFor(field, _type?.Id ?? ""), _type is not null); break;
            case "unique": Add(_unique.Value ?? "", _unique.Value is not null); break;
            case "rarity": Add(_item.Rarity.ToString().ToLowerInvariant(), HasRarity); break;
            case "gemtag" when _gem is not null: has.UnionWith(_source.Catalogue.GemTagsOf(_type!, Variant())); break;
            case "tag": has.UnionWith(_type?.Tags ?? new HashSet<string>()); break;
            case "stock": has.UnionWith(_source.Items.Stash.AffinitiesOf(_item.TypeHash).Select(a => a.ToString())); break;
            case "influence":
                foreach (var influence in Enum.GetValues<ItemInfluence>())
                    Add(influence.ToString().ToLowerInvariant(), influence != ItemInfluence.None && _item.Influences.HasFlag(influence));
                Add("exarch", _mods.Any(m => m.Row.GenerationType == ItemRolls.ExarchImplicit));
                Add("eater", _mods.Any(m => m.Row.GenerationType == ItemRolls.EaterImplicit));
                break;
            case "gem": Add(_type is { } t ? _source.Catalogue.KeyFor(field, Catalogue.GemKey(t, Variant())) : "", _gem is not null); break;
            case "gemcolour" when _gem is { } g: Add(g.Colour switch { 1 => "red", 2 => "green", 3 => "blue", _ => "white" }, true); break;
            case "gemkind" when _gem is { } g:
                var variant = g.Variants.Count > 0 ? g.Variant(_item.GemVariant) : null;
                Add("vaal", g.IsVaal);
                Add("transfigured", variant is not null && _source.Catalogue.IsTransfigured(g, variant));
                Add("trarthan", variant is { IsTrarthan: true });
                Add("awakened", g.IsAwakened);
                Add("exceptional", g.IsExceptional);
                Add("normal", has.Count == 0);
                Add("imbued", _item.SupportGemIndex is > 0);
                Add(g.IsSupport ? "support" : "active", true);
                break;
            case "enchant":
                foreach (var (mod, row, _) in _mods)
                    if (mod.Section == ModSection.Enchant) has.Add(EnchantSource(row));
                break;
        }
        return has;
    }

    // Gems, currency and cards are neither normal nor anything else.
    bool HasRarity => _gem is null && (_item.Rarity != ItemRarity.Normal || _type is not { ModDomain: Catalogue.NoAffixDomain });

    int Variant() => _gem is { } g && _item.GemVariant > 0 && _item.GemVariant < g.Variants.Count ? _item.GemVariant : 0;

    static string EnchantSource(ModCatalog.Mod row) =>
        row.Id.StartsWith("ArmourEnchantmentHeist", StringComparison.Ordinal) ? "tailoring"
        : row.Id.StartsWith("WeaponEnchantmentHeist", StringComparison.Ordinal) ? "tempering"
        : row.Id.StartsWith("FlaskEnchantment", StringComparison.Ordinal) ? "flask"
        : row.Id.StartsWith("BlightEnchantment", StringComparison.Ordinal)
            || row.Stats.Any(s => s.Name.StartsWith("mod_granted_passive_hash", StringComparison.Ordinal)) ? "anoint"
        : row.GenerationType == 10 && (row.Id.StartsWith("Enchantment", StringComparison.Ordinal) || row.Id.Contains("Brand", StringComparison.Ordinal)) ? "labyrinth" : "other";

    IEnumerable<(ItemMod Mod, ModCatalog.Mod Row, bool Fractured)> Affixes() =>
        _mods.Where(m => m.Mod.Section == ModSection.Explicit && m.Row.GenerationType is ItemRolls.Prefix or ItemRolls.Suffix);

    int Side(int side) => Affixes().Count(m => m.Row.GenerationType == side);

    bool Flag(string field) => field switch
    {
        "anything" => true,
        "corrupted" => _item.Corrupted, "identified" => _item.Identified, "fractured" => _item.FracturedCount > 0, "synthesised" => _item.Synthesised,
        "mirrored" => _item.Mirrored, "split" => _item.Split, "foulborn" => _item.Foulborn, "vestigial" => _item.Vestigial, "noted" => _item.Note is { Length: > 0 },
        "socketed" => _item.Sockets.Any(s => s.Gem is not null),
        "crafted" => _mods.Any(m => m.Row.Domain == CraftedDomain), "veiled" => _mods.Any(m => m.Row.Domain == VeiledDomain),
        "gemmax" => _gem is { } g && _source.Items.GemLevel(_item) >= g.MaxLevel,
        _ => false,
    };

    double? Number(string field)
    {
        bool affixes = _type is { ModDomain: not Catalogue.NoAffixDomain } && _gem is null && _item.Rarity != ItemRarity.Unique && _item.Identified;
        return field switch
        {
            "ilvl" => _item.ItemLevel, "quality" => Quality(), "stack" => _item.StackSize, "strands" => _item.MemoryStrands,
            "reqlevel" when _gem is { } g => _source.Skills.PlayerLevelReq(g.Variant(_item.GemVariant).Effect, _source.Items.GemLevel(_item)),
            "reqlevel" => _type is null ? null : ItemModStats.LevelRequirement(_item, _type.DropLevel, _source.Items.Mods),
            "droplevel" => _type?.DropLevel, "width" => _type?.Width, "height" => _type?.Height,
            "reqstr" => _needs.Value?.Str, "reqdex" => _needs.Value?.Dex, "reqint" => _needs.Value?.Int,
            "mapquantity" => MapBonus(global::Stat.MapItemDropQuantityPlusPct), "maprarity" => MapBonus(global::Stat.MapItemDropRarityPlusPct),
            "mappack" => MapBonus(global::Stat.MapPackSizePlusPct),
            "maptier" => _source.Items.Stash.MapTier(_item.TypeHash),
            "influences" => ValuesOf("influence").Count,
            "gemlevel" => _gem is null ? null : _source.Items.GemLevel(_item),
            "sockets" => _item.Sockets.Count, "links" => LargestLink(),
            "red" => Sockets(SocketColour.Red), "green" => Sockets(SocketColour.Green), "blue" => Sockets(SocketColour.Blue),
            "white" => Sockets(SocketColour.White), "abyssal" => Sockets(SocketColour.Abyss),
            "affixes" => affixes ? Affixes().Count() : _item is { Rarity: ItemRarity.Unique, Identified: true } ? _mods.Count(m => m.Mod.Section == ModSection.Explicit) : null,
            "prefixes" => affixes ? Side(ItemRolls.Prefix) : null, "suffixes" => affixes ? Side(ItemRolls.Suffix) : null,
            "openprefixes" => affixes ? Math.Max(0, MostAffixes().Prefix - Side(ItemRolls.Prefix)) : null,
            "opensuffixes" => affixes ? Math.Max(0, MostAffixes().Suffix - Side(ItemRolls.Suffix)) : null,
            "implicits" => _mods.Count(m => m.Mod.Section == ModSection.Implicit),
            "basepercent" => BasePercent(),
            "armour" => _defences.Value?.Armour, "evasion" => _defences.Value?.Evasion, "shield" => _defences.Value?.Shield, "ward" => _defences.Value?.Ward,
            "dps" => Dps(null), "pdps" => Dps([DamageType.Physical]), "edps" => Dps([DamageType.Fire, DamageType.Cold, DamageType.Lightning]),
            "speed" => _weapon.Value is { } w ? 1000.0 / w.Stats.AttackMs : null, "crit" => _weapon.Value?.Crit,
            _ => null,
        };
    }

    int Quality() => _gem is not null ? _item.Quality : Math.Max(0, _item.Quality + ItemModStats.Local(_item, _source.Items.Mods).GetValueOrDefault(global::Stat.LocalItemQualityPlus));

    // A flask or tincture is never rare: one of each at most.
    (int Prefix, int Suffix) MostAffixes() => _source.Rolls.RareMaxAffixes(_item) is var most
        && _type is { } type && (type.Class.Contains("Flask", StringComparison.Ordinal) || type.Class == "Tincture") ? (Math.Min(1, most.Prefix), Math.Min(1, most.Suffix)) : most;

    // A map's own bonus: its modifiers' (the lines do not say it), and its quality's, which is quantity unless a chisel changed it.
    double? MapBonus(uint stat)
    {
        if (!_item.Identified || _source.Items.Stash.MapTier(_item.TypeHash) is null) return null;
        double total = _mods.Sum(m => m.Row.Stats.Zip(m.Mod.Values, (s, v) => s.Id == stat ? v : 0).Sum());
        var (of, scale) = _source.Catalogue.MapQuality(_item.AlternateQualityType);
        return total + (of == stat ? Math.Floor(Quality() * scale / 100.0) : 0);
    }

    int Sockets(SocketColour colour) => _item.Sockets.Count(s => s.Colour == colour);

    int LargestLink() => _item.Sockets.Count == 0 ? 0 : _item.Links is { Count: > 0 } links ? links.Max() : 1;

    /// <summary>The base defences' roll, 0 to 100; null for an item whose base has none to roll.</summary>
    double? BasePercent() => _type is { } type && _source.Items.Defences(type) is { HasVariableRange: true }
        ? _item.DefenceBaseRoll >= Item.SpecialDefenceBaseRoll ? 0 : _item.DefenceBaseRoll * 100.0 / Item.MaximumDefenceBaseRoll : null;

    (int, int, int, int)? Defences()
    {
        if (_type is not { } type || _source.Items.Defences(type) is not { } basis) return null;
        var (armour, evasion, shield) = ItemDefences.Calculate(_item, basis, _source.Items.Mods);
        return (armour, evasion, shield, ItemDefences.Ward(_item, basis, _source.Items.Mods));
    }

    (ItemWeaponStats.Result, double)? Weapon()
    {
        if (_type is not { } type || _source.Skills.WeaponBase(type.Row) is not { } basis) return null;
        var local = ItemModStats.Local(_item, _source.Items.Mods);
        double crit = (_source.Items.WeaponCritical(type) + local.GetValueOrDefault(global::Stat.Of("local_critical_strike_chance")))
            * (1 + local.GetValueOrDefault(global::Stat.LocalCriticalStrikeChancePlusPct) / 100.0) / 100;
        return (ItemWeaponStats.Calculate(_item, basis, _source.Items.Mods), crit);
    }

    double? Dps(DamageType[]? types) => _weapon.Value is not { } w ? null
        : (types is null ? w.Stats.Damage.AverageTotal : types.Sum(t => w.Stats.Damage[t].Average)) * 1000 / w.Stats.AttackMs;

    // The tags the item's affixes roll by: its base's, its influences', a cluster jewel's theme's, and what its enchantments add.
    IReadOnlySet<string> Tags(ItemInfluence influences)
    {
        if (_type is not { } type) return new HashSet<string>();
        var tags = new HashSet<string>(_source.Rolls.TagsWith(type, influences), StringComparer.Ordinal);
        if (ClusterJewels.ThemeOf(type, _item)?.Tag is { Length: > 0 } theme) tags.Add(theme);
        foreach (var (mod, row, _) in _mods)
            if (mod.Section is ModSection.Enchant or ModSection.Implicit) tags.UnionWith(row.AddedTags);
        return tags;
    }

    // ---- Words ----

    List<(string, WordedLine)> Lines()
    {
        var lines = new List<(string, WordedLine)>();
        // A list's modifiers are worded together, as the tooltip adds up two that say the same.
        foreach (var section in _mods.GroupBy(m => m.Mod.Section == ModSection.Enchant ? "enchant" : m.Mod.Section == ModSection.Scourge ? "scourge"
            : m.Mod.Section == ModSection.Implicit ? "implicit" : m.Fractured ? "fractured" : m.Row.Domain == CraftedDomain ? "crafted" : ""))
        {
            var (plain, worded) = (section.Where(m => _source.Catalogue.Wordless(m.Row)), section.Where(m => !_source.Catalogue.Wordless(m.Row)));
            foreach (var line in _source.Catalogue.Words.Of([.. worded.SelectMany(m => Catalogue.Said(m.Row, m.Mod.Values))])
                .Concat(Words.Plain(plain.SelectMany(m => Catalogue.Said(m.Row, m.Mod.Values)))))
                lines.Add((section.Key, line));
        }
        return lines;
    }

    string Describe(bool details)
    {
        var text = new StringBuilder();
        void Line(string line) => text.Append(line).Append('\n');
        void If(bool when, string line) { if (when) Line(line); }
        void Rated(string label, double? value) { if (value is > 0) Line($"{label}: {Json.Show(value.Value)}"); }

        if (_type is not null) Line($"Item Class: {_source.Catalogue.ClassName(_type)}");
        Line($"Rarity: {(_gem is not null ? "Gem" : HasRarity ? _item.Rarity.ToString() : "Currency")}");
        Line(Name);
        If(Name != BaseName, BaseName);
        If(_gem is { IsSupport: true }, "Support");
        If(_gem is not null, string.Join(", ", ValuesOf("gemtag").Select(t => _source.Catalogue.LabelFor("gemtag", t))));
        If(_gem is not null, $"Level: {_source.Items.GemLevel(_item)}{(Flag("gemmax") ? " (Max)" : "")}");
        If(Number("maptier") is not null, $"Map Tier: {Number("maptier")}");
        void Bonus(string label, double? value) { if (value is not (null or 0)) Line($"{label}: {value:+0;-0}%"); }
        Bonus("Item Quantity", Number("mapquantity"));
        Bonus("Item Rarity", Number("maprarity"));
        Bonus("Monster Pack Size", Number("mappack"));
        // A catalyst's or chisel's own: "Quality (Elemental Damage Modifiers)".
        string QualityName() => _item.AlternateQualityType is { } kind && ClientTables.Has("AlternateQualityTypes")
            && ClientTables.Table("AlternateQualityTypes").Row(kind)?.TextOrNull("Description") is { Length: > 0 } name ? name : "Quality";
        If(Quality() > 0, $"{QualityName()}: +{Quality()}%");
        if (_weapon.Value is { } weapon)
        {
            foreach (var type in Enum.GetValues<DamageType>())
                if (weapon.Stats.Damage[type] is { IsZero: false } range) Line($"{type} Damage: {range.Min:0}-{range.Max:0}");
            Line($"Critical Strike Chance: {weapon.Crit.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}%");
            Line($"Attacks per Second: {(1000.0 / weapon.Stats.AttackMs).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}");
        }
        Rated("Armour", Number("armour"));
        Rated("Evasion Rating", Number("evasion"));
        Rated("Energy Shield", Number("shield"));
        Rated("Ward", Number("ward"));
        If(BasePercent() is not null, $"Base Percentile: {Math.Round(BasePercent() ?? 0)}%");
        If(_item.StackSize > 1 || _type is { MaxStack: > 1 }, $"Stack Size: {_item.StackSize}/{_type?.MaxStack}");
        Rated("Requires Level", Number("reqlevel"));
        Rated("Requires Strength", Number("reqstr"));
        Rated("Requires Dexterity", Number("reqdex"));
        Rated("Requires Intelligence", Number("reqint"));
        If(_item.Sockets.Count > 0, $"Sockets: {SocketText()}");
        If(_item.MemoryStrands > 0, $"Memory Strands: {_item.MemoryStrands}");
        If(_gem is null, $"Item Level: {_item.ItemLevel}");
        foreach (var (section, line) in _lines.Value) Line(section.Length == 0 || section == "scourge" ? line.Text : $"{line.Text} ({section})");
        foreach (var (_, row, _) in _mods) If(row.Domain == VeiledDomain, row.GenerationType == ItemRolls.Prefix ? "Veiled Prefix" : "Veiled Suffix");
        if (details)
            foreach (var (_, row, _) in Affixes())
                Line($"{(row.GenerationType == ItemRolls.Prefix ? "Prefix" : "Suffix")}: {row.Name}{(Tier(row) is int tier ? $", Tier {tier}" : "")}");
        If(!_item.Identified, "Unidentified");
        var influences = ValuesOf("influence");
        foreach (var (value, label) in Fields.Of("influence")!.Options!)
            If(influences.Contains(value), $"{label} Item");
        If(_item.Synthesised, "Synthesised Item");
        If(_item.FracturedCount > 0, "Fractured Item");
        If(_item.Split, "Split");
        If(_item.Mirrored, "Mirrored");
        If(_item.Corrupted, "Corrupted");
        If(_item.Note is { Length: > 0 }, $"Note: {_item.Note}");
        return text.ToString();
    }

    string SocketText()
    {
        var text = new StringBuilder();
        var links = _item.Links;
        int group = 0, left = links is { Count: > 0 } ? links[0] : 1;
        for (int i = 0; i < _item.Sockets.Count; i++)
        {
            text.Append(_item.Sockets[i].Colour switch { SocketColour.Red => 'R', SocketColour.Green => 'G', SocketColour.Blue => 'B', SocketColour.White => 'W', SocketColour.Abyss => 'A', _ => 'D' });
            if (i == _item.Sockets.Count - 1) break;
            if (--left > 0) text.Append('-');
            else
            {
                text.Append(' ');
                left = links is not null && ++group < links.Count ? links[group] : 1;
            }
        }
        return text.ToString();
    }
}
