using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using GameServer.Core.Protocol.Instance;
using StashAffinitiesShared;

namespace StashAffinities;

/// <summary>A rule and its searches, read once.</summary>
public sealed class ReadyRule(Rule rule, Patience patience)
{
    public Rule Rule { get; } = rule;
    readonly Dictionary<Condition, Search> _searches = Condition.Each(rule.Conditions).Where(c => Fields.Of(c.Field)?.Kind == FieldKind.Text && c.Missing() is null)
        .ToDictionary(c => c, c => new Search(c.Text));

    public string? Error => _searches.Values.Select(s => s.Error ?? (s.TooSlow ? "a search takes too long, so the rule rests for a while; make its regex simpler" : null)).FirstOrDefault(e => e is not null);

    public bool Takes(ItemView item) => Rule is { Enabled: true, Conditions.Count: > 0, Tabs.Count: > 0 } && Rule.Conditions.All(c => Check(item, c).Met);

    public (bool Met, string Has) Check(ItemView item, Condition condition) => item.Check(condition, _searches.GetValueOrDefault, patience);
}

/// <summary>A stash's rules, saved with it: an account's stash has its own in every league, a guild's is shared.</summary>
public static class Rulebook
{
    public const string SaveKey = "stashaffinities.rules";

    sealed record Read(string? Saved, IReadOnlyList<ReadyRule> Rules);
    static readonly ConditionalWeakTable<AccountStash, Read> Cache = new();

    /// <summary>The rules in the order they are tried.</summary>
    public static IReadOnlyList<ReadyRule> Of(AccountStash stash)
    {
        string? saved = stash.ModuleData(SaveKey);
        if (Cache.TryGetValue(stash, out var read) && read.Saved == saved) return read.Rules;
        var patience = new Patience();
        read = new(saved, [.. Rule.InOrder(Parse(saved)).Select(r => new ReadyRule(r, patience))]);
        Cache.AddOrUpdate(stash, read);
        return read.Rules;
    }

    public static void Forget() => Cache.Clear();

    static List<Rule> Parse(string? saved) =>
        [.. Rule.Upgrade(Json.Parse(saved) as JsonArray ?? []).Select(Rule.Read).OfType<Rule>().DistinctBy(r => r.Id)];

    /// <summary>Adds a rule or changes the one with its id; why not, or null. With a stamp (empty for a new rule), only the
    /// rule it was made from is changed: another member of the guild may have changed it since.</summary>
    public static string? Put(AccountStash stash, Rule rule, string? stamp = null)
    {
        string? error = null;
        stash.ChangeModuleData(SaveKey, saved =>
        {
            // The saved nodes stay as they are: what a newer version wrote in another rule is not lost.
            var all = Saved(saved, out error);
            if (all is null) return null;
            int at = all.ToList().FindIndex(n => IdOf(n) == rule.Id);
            if (stamp is not null && stamp != (at < 0 ? "" : Rule.Read(all[at])?.Stamp()))
            {
                error = at < 0 ? "The rule was deleted meanwhile. Saving again makes it anew."
                    : "The rule was changed meanwhile. Saving again replaces that; Undo changes shows it.";
                return null;
            }
            if (at < 0 && all.Count >= Rule.MaxRules) { error = $"There are {Rule.MaxRules} rules already."; return null; }
            if (at < 0) all.Add((JsonNode)rule.Write()); else all[at] = rule.Write();
            string text = all.ToJsonString();
            if (text.Length <= Rule.MaxAllBytes || text.Length <= saved!.Length) return text;
            error = "The rules of this stash take too much room together. Delete some first.";
            return null;
        });
        return error;
    }

    public static string? Remove(AccountStash stash, string id)
    {
        string? error = null;
        stash.ChangeModuleData(SaveKey, saved =>
        {
            var all = Saved(saved, out error);
            if (all?.FirstOrDefault(n => IdOf(n) == id) is not { } node) return null;
            all.Remove(node);
            return all.ToJsonString();
        });
        return error;
    }

    // Saved text that cannot be read is left alone rather than written over.
    static JsonArray? Saved(string? saved, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(saved)) return [];
        if (Json.Parse(saved) is JsonArray all) return Rule.Upgrade(all);
        error = "The saved rules cannot be read, so they were left as they are.";
        return null;
    }

    static string? IdOf(JsonNode? node) => node is JsonObject o ? Json.Text(o, "id") : null;

    /// <summary>Whether a rule can fill the tab: one the panel shows, not a folder.</summary>
    public static bool Usable(AccountStash stash, int tab) => stash.IsShownTab(tab) && stash.TabType(tab) is not (StashRules.Folder or StashRules.Trade);

    /// <summary>The rules that take the item with the tabs they send it to, the first to try first.</summary>
    public static IEnumerable<(ReadyRule Rule, int Tab)> TabsFor(AccountStash stash, IEnumerable<ReadyRule> rules, ItemView item) =>
        rules.Where(r => r.Takes(item)).SelectMany(r => r.Rule.Tabs.Where(t => Usable(stash, t.Index)).Select(t => (r, t.Index))).DistinctBy(t => t.Item2);
}
