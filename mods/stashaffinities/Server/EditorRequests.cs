using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using GameServer.Core.Protocol.Instance;
using StashAffinitiesShared;

namespace StashAffinities;

/// <summary>Answers the editor: the stash's tabs and rules, saving and deleting a rule, searching the game's names, and what
/// the rules make of the items carried.</summary>
public sealed class EditorRequests(IClientChannel channel, Action<string> log)
{
    const int FoundAtOnce = 80, MostTested = 60, PartBytes = 60_000;

    Player Player => channel.Player;

    /// <summary>The stash rules are edited for: the one asked for, or else the one whose panel is open, or else the player's own.</summary>
    public static (byte Kind, AccountStash? Stash) StashOf(Player player, int? asked)
    {
        byte kind = asked is int k ? k == InstanceStash.Guild ? InstanceStash.Guild : InstanceStash.Personal
            : player.GuildStashOpen && !player.Character.Ssf ? InstanceStash.Guild : InstanceStash.Personal;
        // A guild's rules are its members' to see at its stash only.
        return (kind, kind == InstanceStash.Guild && !player.GuildStashOpen ? null : Game.StashByKind(player, kind));
    }

    // Which stash it is, for the editor to keep its drafts with: another character may have another.
    string NameOfStash(byte kind)
    {
        var who = Player.Character;
        string owner = (kind == InstanceStash.Guild ? GameEvents.ResolveGuildStorageKey(Player) : null) ?? who.Account ?? who.Name ?? "";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{kind}|{owner}|{who.League}|{who.Ssf}")), 0, 16);
    }

    public static bool MayChange(Player player, byte kind) => kind == InstanceStash.Personal || Game.CanManageStashKind(player, kind);

    public static IEnumerable<InventoryItem> Carried(Player player)
    {
        var items = Game.ItemsOf(player);
        return items.Items(PlayerInventories.MainInventory).Concat(items.Items(PlayerInventories.ExpandedInventory));
    }

    public async Task Handle(ReadOnlyMemory<byte> payload)
    {
        if (Json.Parse(payload.Span) is not JsonObject request) return;
        string what = Json.Text(request, "q") ?? "";
        // The mod was updated under a running game: its editor would read the priorities the other way round.
        if (Json.Int(request, "v") != Wire.Version) { await Problem("Stash Affinities was updated. Restart the game to change rules.", Json.Text(request, "id")); return; }
        if (what == "find") { await Find(request); return; }
        var (kind, stash) = StashOf(Player, what == "open" ? null : Json.Int(request, "kind"));
        if (stash is null) { await Problem("Open the guild stash to see or change its rules."); return; }
        if (what is "put" or "del" && Json.Text(request, "stash") is { } meant && meant != NameOfStash(kind)) { await Problem("That was for another stash. Press Reload first."); return; }
        switch (what)
        {
            case "open": await Open(kind, stash); break;
            case "labels": if (Rule.Read(request["rule"]) is { } unnamed) await SendLabels(unnamed); break;
            case "put": await Put(request, kind, stash); break;
            case "del":
                if (!MayChange(Player, kind)) { await Problem("You may not change the guild stash's rules."); return; }
                string id = Json.Text(request, "id") ?? "";
                if (Try(() => Rulebook.Remove(stash, id)) is { } why) await Problem(why, id);
                else await Send(new() { ["a"] = "gone", ["id"] = id });
                break;
            case "test": await Test(request, stash); break;
        }
    }

    async Task Open(byte kind, AccountStash stash)
    {
        var tabs = Enumerable.Range(0, stash.Count).Where(t => Rulebook.Usable(stash, t)).ToList();
        await Send(new() { ["a"] = "begin", ["v"] = Wire.Version, ["kind"] = (int)kind, ["edit"] = MayChange(Player, kind), ["stash"] = NameOfStash(kind) });
        await SendParts("tabs", tabs.Select(t => new JsonObject { ["i"] = t, ["n"] = Json.Cut(stash.NameOf(t), Rule.MaxName) }));
        foreach (var rule in Rulebook.Of(stash)) await SendRule(rule);
        await Send(new() { ["a"] = "ready" });
    }

    // The names of what a rule keeps go ahead of it, on their own: together they could be more than one message takes.
    async Task SendRule(ReadyRule rule, bool saved = false, bool refused = false)
    {
        await SendLabels(rule.Rule);
        await Send(new() { ["a"] = "rule", ["rule"] = rule.Rule.Write(), ["saved"] = saved, ["refused"] = refused });
    }

    async Task SendLabels(Rule rule)
    {
        var catalogue = Source.For(Player).Catalogue;
        var labels = new Dictionary<string, string>();
        foreach (var condition in Condition.Each(rule.Conditions))
            if (Fields.Of(condition.Field) is { Options: null } field)
                foreach (string value in condition.Values)
                    if (catalogue.LabelFor(field.Id, value) is var label && label != value) labels[$"{field.Id}:{value}"] = label;
        await SendParts("labels", labels.Select(l => new JsonObject { ["k"] = l.Key, ["l"] = l.Value }));
    }

    async Task Put(JsonObject request, byte kind, AccountStash stash)
    {
        if (Rule.Read(request["rule"]) is not { } rule) { await Problem("The rule could not be read."); return; }
        string? why = !MayChange(Player, kind) ? "You may not change the guild stash's rules."
            : !rule.Whole ? "The rule has a condition this version does not know, so it was not saved."
            : Encoding.UTF8.GetByteCount(rule.Write().ToJsonString()) > Rule.MaxBytes ? "The rule is too long." : null;
        if (why is null && Try(() => Rulebook.Put(stash, rule, Json.Text(request, "stamp"))) is { } refused)
        {
            // What is saved now, so that the editor's next try starts from that.
            if (Rulebook.Of(stash).FirstOrDefault(r => r.Rule.Id == rule.Id) is { } now) await SendRule(now, refused: true);
            else await Send(new() { ["a"] = "gone", ["id"] = rule.Id, ["lost"] = true });
            why = refused;
        }
        if (why is not null) { await Problem(why, rule.Id); return; }
        log($"Stash Affinities: {Player.Character.Name} saved rule \"{rule.Name}\" (priority {rule.Priority}).");
        await SendRule(new ReadyRule(rule, new()), saved: true);
    }

    async Task Find(JsonObject request)
    {
        string field = Json.Text(request, "field") ?? "";
        var (shown, total) = Source.For(Player).Catalogue.Find(field, Json.Cut(Json.Text(request, "text") ?? "", 200), FoundAtOnce);
        await Send(new()
        {
            ["a"] = "found", ["n"] = Json.Int(request, "n"), ["total"] = total,
            ["found"] = new JsonArray([.. shown.Select(c => (JsonNode)new JsonObject { ["v"] = c.Value, ["l"] = c.Label, ["d"] = c.Detail })]),
        });
    }

    /// <summary>Where each carried item would go with the draft in its rule's place, and what the draft's conditions make of it.</summary>
    async Task Test(JsonObject request, AccountStash stash)
    {
        var rules = Rulebook.Of(stash).ToList();
        ReadyRule? draft = null;
        if (Rule.Read(request["rule"]) is { } rule)
        {
            draft = new(rule, new());
            rules = [.. Rule.InOrder(rules.Select(r => r.Rule).Where(r => r.Id != rule.Id).Append(rule)).Select(r => r == rule ? draft : rules.First(o => o.Rule == r))];
        }
        var source = Source.For(Player);
        int n = Json.Int(request, "n");
        var items = new List<JsonObject>();
        foreach (var carried in Carried(Player).Take(MostTested))
        {
            var view = new ItemView(source, carried.Item);
            var to = Rulebook.TabsFor(stash, rules, view).Take(1).ToList();
            var item = new JsonObject { ["name"] = Json.Cut(view.Name, 100), ["text"] = Json.Cut(view.Text, 3000) };
            if (to.Count > 0) (item["tab"], item["rule"]) = (to[0].Tab, to[0].Rule.Rule.Id);
            if (draft is not null)
                item["checks"] = new JsonArray([.. draft.Rule.Conditions.Select(c =>
                {
                    var (met, has) = draft.Check(view, c);
                    return (JsonNode)new JsonObject { ["ok"] = met, ["has"] = Json.Cut(has, 80) };
                })]);
            items.Add(item);
        }
        await Send(new() { ["a"] = "testing", ["n"] = n });
        await SendParts("tested", items, n);
        await Send(new() { ["a"] = "testdone", ["n"] = n, ["bad"] = Json.Cut(draft?.Error ?? "", 500) });
    }

    // A save that fails (a full or locked disk) is said, not left without an answer.
    string? Try(Func<string?> change)
    {
        try { return change(); }
        catch (Exception e)
        {
            log($"Stash Affinities: the rules could not be saved: {e}");
            return "The server could not save it; its log says why.";
        }
    }

    /// <summary>A list in as many messages as it needs.</summary>
    async Task SendParts(string what, IEnumerable<JsonObject> entries, int number = 0)
    {
        var part = new JsonArray();
        int bytes = 0;
        foreach (var entry in entries)
        {
            int size = Encoding.UTF8.GetByteCount(entry.ToJsonString()) + 1;
            if (part.Count > 0 && bytes + size > PartBytes)
            {
                await Send(new() { ["a"] = what, ["n"] = number, ["all"] = part });
                (part, bytes) = ([], 0);
            }
            part.Add((JsonNode)entry);
            bytes += size;
        }
        if (part.Count > 0) await Send(new() { ["a"] = what, ["n"] = number, ["all"] = part });
    }

    Task Problem(string why, string? id = null) => Send(new() { ["a"] = "error", ["why"] = why, ["id"] = id });

    Task Send(JsonObject answer)
    {
        byte[] json = Encoding.UTF8.GetBytes(answer.ToJsonString());
        if (json.Length <= Wire.MaxBytes) return channel.SendRuleset(Wire.Row, json);
        log($"Stash Affinities: an answer of {json.Length} bytes is too long to send.");
        return Problem("The answer was too long to send.");
    }
}
