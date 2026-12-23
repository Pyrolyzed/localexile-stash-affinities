using GameServer.Core.Protocol.Instance;

namespace StashAffinities;

/// <summary>Whether an item has a modifier that a new one cannot get as it stands: an affix nothing gives any more, a value
/// outside what the modifier rolls now, or a unique's modifiers from before the unique was changed.</summary>
public static class Legacy
{
    const int OwnModifier = 3;

    /// <summary>The unique an item is; also one on a variant's own base, which the game itself does not look up.</summary>
    public static UniqueCatalog.Definition? DefinitionOf(Source source, Item item)
    {
        if (item.Rarity != ItemRarity.Unique) return null;
        if (source.Uniques.DefinitionOf(item) is { } known) return known;
        string? type = source.Items.ByHash(item.TypeHash)?.Id;
        return type is null ? null : NamedAs(source, item).FirstOrDefault(d => d.Variants?.Any(v => v.BaseTypeId == type) == true);
    }

    static IEnumerable<UniqueCatalog.Definition> NamedAs(Source source, Item item) =>
        item.NameWords.Count == 0 ? [] : source.Uniques.All.Where(d => source.Uniques.NameWord(d) is uint word && item.NameWords.Contains(word));

    /// <summary>Yes, no, or null where an unidentified item hides it; and what is legacy about it.</summary>
    public static (bool? Is, string Why) Of(Source source, Item item)
    {
        if (source.Items.ByHash(item.TypeHash) is not { ModDomain: not Catalogue.NoAffixDomain } type) return (false, "");
        var mods = item.Mods.Where(m => m.Section is ModSection.Explicit or ModSection.Implicit).Select(m => (Mod: m, Row: source.Items.Mods.ByHash(m.Hash)!))
            .Where(m => m.Row is not null && (item.Identified || m.Mod.Section != ModSection.Explicit)).ToList();
        var unique = item.Identified ? DefinitionOf(source, item) : null;
        if (unique is null && item is { Rarity: ItemRarity.Unique, Identified: true } && NamedAs(source, item).Any()) return (true, "its base type");
        var own = unique is null ? null : ModifiersOf(source, unique);

        foreach (var (mod, row) in mods)
        {
            // Reflecting Mist turns an affix into its inverted row.
            if (mod.Section != ModSection.Explicit || own?.Contains(row.Id) == true || item.Mirrored && Inverted(row)) continue;
            if (source.Catalogue.IsRetired(row) || own is not null && row.GenerationType == OwnModifier && !Eaten(row)) return (true, source.Catalogue.Describe(row));
        }
        // What a Foulborn unique has instead of its own is among what it can have, a flask can use its modifiers up,
        // and a map turned into a unique one has none.
        bool flask = type.Class.Contains("Flask", StringComparison.Ordinal);
        if (unique is not null && !item.Foulborn && !flask && type.Class != "MapKey" && Fixed(source, unique).FirstOrDefault(f => mods.All(m => m.Row.Hash != f.Hash)) is { } lost)
            return (true, $"lacks {source.Catalogue.Describe(lost)}");
        if (!flask && !(unique is not null && Chooses(unique)))
        {
            // The rolls are looked up by the base the unique is listed on.
            var listed = unique is not null && source.Items.Find(unique.BaseTypeId) is { } on ? item with { TypeHash = on.Hash } : item;
            var rolls = source.Uniques.RollsOf(listed);
            foreach (var (mod, row) in mods)
                for (int i = 0; i < mod.Values.Count && i < row.Stats.Count; i++)
                    // A random seed is not a roll.
                    if (row.Stats[i].Name?.Contains("seed", StringComparison.Ordinal) != true && !CanBe(mod.Values[i], rolls?.Invoke(row, mod.Section, i) ?? row.RangeAt(i), row, i, item, mod.Section)) return (true, source.Catalogue.Describe(row));
        }
        return item.Identified ? (false, "") : (null, "unidentified");
    }

    // What The Hungry Loop gains for each support gem it consumes.
    static bool Eaten(ModCatalog.Mod row) => row.Stats.Any(s => s.Id == global::Stat.LocalUniqueHungryLoopHasConsumedGem);

    static bool Inverted(ModCatalog.Mod row) => row.Id.Contains("Inverted", StringComparison.Ordinal);

    static bool CanBe(int value, (int Min, int Max) range, ModCatalog.Mod row, int stat, Item item, ModSection section)
    {
        double low = Math.Min(range.Min, range.Max), high = Math.Max(range.Min, range.Max);
        if (section == ModSection.Explicit && row.Stats[stat].Scalable)
        {
            // Reflecting Mist: 30% to 60% more, or as much less than nothing.
            if (item.Mirrored) { high = Math.Max(Math.Abs(low), Math.Abs(high)) * 1.6; low = -high; }
            // Volatile Vaal Orb: 22% more or less.
            else if (item is { Corrupted: true, Rarity: ItemRarity.Unique })
                (low, high) = (Math.Min(low * 0.78, low * 1.22), Math.Max(high * 0.78, high * 1.22));
        }
        return value >= Math.Floor(low) && value <= Math.Ceiling(high);
    }

    /// <summary>Uniques made of choices the data does not list as modifiers: their values say which passive, conqueror or seed.</summary>
    static bool Chooses(UniqueCatalog.Definition unique) =>
        ForbiddenJewels.Is(unique.Name) || unique.Name == "Impossible Escape" || unique.BaseTypeId == TimelessJewelCatalog.BaseId;

    // Uniques that draw modifiers from lists of the game's own rather than their definition's.
    static readonly HashSet<string> Drawn = new(["That Which Was Taken", "Rational Doctrine", "Nebulis"], StringComparer.Ordinal);

    /// <summary>The modifiers every one of them has now.</summary>
    static IEnumerable<ModCatalog.Mod> Fixed(Source source, UniqueCatalog.Definition unique)
    {
        if (Chooses(unique)) return [];
        var some = (unique.Variants ?? []).SelectMany(v => v.Mods).ToHashSet(StringComparer.Ordinal);
        return unique.Mods.Where(m => !some.Contains(m)).Select(source.Items.Mods.ById).OfType<ModCatalog.Mod>();
    }

    /// <summary>Every explicit modifier the unique can have now, by id; null when that is not known.</summary>
    static HashSet<string>? ModifiersOf(Source source, UniqueCatalog.Definition unique)
    {
        if (Chooses(unique) || Drawn.Contains(unique.Name)) return null;
        var all = new HashSet<string>(unique.Mods, StringComparer.Ordinal);
        all.UnionWith((unique.Variants ?? []).SelectMany(v => v.Mods));
        all.UnionWith((unique.RollGroups ?? []).SelectMany(g => g.Options));
        all.UnionWith(MutatedUniqueCatalog.MutatedModsFor(unique.Name, source.Items.Mods).Select(m => m.Id));
        all.UnionWith(GameDataCatalog.VestigialMods.GetValueOrDefault(UniqueCatalog.NameKey(unique.Name)) ?? []);
        // What the game adds to a radius jewel whose own modifiers do not say its radius.
        all.Add("JewelEffectBaseRadiusUnique__1");
        return all;
    }
}
