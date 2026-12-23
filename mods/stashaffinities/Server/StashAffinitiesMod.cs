// Stash Affinities: a player's own rules for where Ctrl + clicked items go. The server decides, on GameEvents.StashDepositTabs,
// so rules work without the client half; that one (Client/) is the editor. /affinities lists and tests them in chat.
using GameServer.Core.Protocol.Instance;
using StashAffinitiesShared;

namespace StashAffinities;

public sealed class StashAffinitiesMod : IMod, IDisposable
{
    // The client shows the tab an item went to only for an affinity it knows (StashTabAffinities.dat): Currency's stands for ours.
    const byte ShownAffinity = 3;

    IDisposable? _requests;
    Action<string> _log = _ => { };

    public void Load(IModContext mod)
    {
        string id = mod.Manifest.Id;
        _log = mod.Log;
        GameEvents.StashDepositTabs.Add(id, DepositTabs);
        GameEvents.Packet(InstanceStash.MoveToTabId).Add(id, OnMoveToShownTab);
        _requests = Client.OnRuleset(id, Wire.Row, async (channel, payload) =>
        {
            await new EditorRequests(channel, _log).Handle(payload);
            return true;
        });
        GameEvents.Command(id, "affinities", "/affinities [test | on <number> | off <number>]: your stash affinity rules, where they would send what you carry, and turning one on or off",
            OnCommand, "test", "on", "off");
        mod.Log("Stash Affinities: loaded.");
    }

    public void Dispose()
    {
        _requests?.Dispose();
        // The stashes and item data these hang on outlive the mod.
        Rulebook.Forget();
        Catalogue.Forget();
    }

    static IReadOnlyList<(int Tab, byte Affinity)>? DepositTabs(Player player, AccountStash stash, Item item)
    {
        if (stash.IsTrade || Rulebook.Of(stash) is not { Count: > 0 } rules) return null;
        var view = new ItemView(Source.For(player), item);
        return [.. Rulebook.TabsFor(stash, rules, view).Select(t => (t.Tab, ShownAffinity))];
    }

    // An item the client knows no affinity for comes with the tab shown (0xe0), and the answer to that never turns to another
    // tab. For an item a rule takes, it is answered as an affinity's (0xe1), with the tab shown as the last resort.
    static async Task<bool> OnMoveToShownTab(Player player, byte[] message)
    {
        var move = InstanceStash.ReadMoveToTab(message);
        if (player.TradeStashOpen || OpenStash(player, move.Kind) is not { } stash || Rulebook.Of(stash) is not { Count: > 0 } rules) return false;
        var items = Game.ItemsOf(player);
        if (items.RowOf(move.ItemId) is not byte row || items.Items(row).FirstOrDefault(i => i.Id == move.ItemId) is not { } clicked) return false;
        var source = Source.For(player);
        bool all = (move.Flags & InstanceStash.MoveAllOfType) != 0;
        if (!items.Items(row).Where(i => i.Id == clicked.Id || all && i.Item.TypeHash == clicked.Item.TypeHash)
            .Any(i => Rulebook.TabsFor(stash, rules, new ItemView(source, i.Item)).Any())) return false;
        await Game.MoveToAffinityTab(player, new InstanceStash.MoveToAffinityTab(move.ItemId, move.Flags, 0, move.Token, [(move.Tab, ShownAffinity)]),
            Convert.ToHexString(message));
        // No tab took it: the game's own answer can still put it on a special tab's crafting slot.
        if (items.RowOf(clicked.Id) == row) await Game.MoveToStash(player, move);
        return true;
    }

    // The stash whose panel is open, as the Gateway picks it: the guild's before the player's own.
    static AccountStash? OpenStash(Player player, byte kind)
    {
        bool guild = player.GuildStashOpen && !player.Character.Ssf;
        return kind == InstanceStash.Guild && guild || kind == InstanceStash.Personal && !guild && player.StashOpen ? Game.StashByKind(player, kind) : null;
    }

    async Task OnCommand(Player player, string[] args)
    {
        Task Say(string text) => player.Commands!.Reply(text);
        var (kind, stash) = EditorRequests.StashOf(player, null);
        if (stash is null) return;
        var rules = Rulebook.Of(stash);
        string word = args.Length > 0 ? args[0].ToLowerInvariant() : "";
        if (rules.Count == 0) { await Say("No stash affinity rules yet. Make them with the Affinities button beside the stash."); return; }
        if (word is "on" or "off")
        {
            if (args.Length < 2 || !int.TryParse(args[1], out int number) || number < 1 || number > rules.Count) { await Say($"Which rule? /affinities {word} <1-{rules.Count}>"); return; }
            if (!EditorRequests.MayChange(player, kind)) { await Say("You may not change this stash's rules."); return; }
            var rule = rules[number - 1].Rule.Copy();
            if (!rule.Whole) { await Say("That rule has a condition this version does not know."); return; }
            rule.Enabled = word == "on";
            string? why;
            try { why = Rulebook.Put(stash, rule); }
            catch (Exception e) { _log($"Stash Affinities: the rule could not be saved: {e}"); why = "The rule could not be saved; the server's log says why."; }
            await Say(why ?? $"\"{rule.Name}\" is {word}.");
            return;
        }
        if (word == "test")
        {
            var source = Source.For(player);
            foreach (var item in EditorRequests.Carried(player))
            {
                var view = new ItemView(source, item.Item);
                var to = Rulebook.TabsFor(stash, rules, view).Take(1).ToList();
                if (to.Count > 0) await Say($"{view.Name}: {stash.NameOf(to[0].Tab)} (\"{to[0].Rule.Rule.Name}\")");
            }
            await Say("Anything else goes where the game sends it.");
            return;
        }
        for (int i = 0; i < rules.Count; i++)
        {
            var rule = rules[i].Rule;
            string state = !rule.Enabled ? " (off)" : (rule.Missing() ?? rules[i].Error) is { } why ? $" (not working: {why})" : "";
            await Say($"{i + 1}. [{rule.Priority}] {rule.Name} -> {string.Join(", ", rule.Tabs.Select(t => stash.IsShownTab(t.Index) ? stash.NameOf(t.Index) : $"{t.Name} (gone)"))}{state}");
        }
    }
}
