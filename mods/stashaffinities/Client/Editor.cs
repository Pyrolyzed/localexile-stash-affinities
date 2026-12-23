using System.Text.Json.Nodes;
using LocalExile.Client.Sdk.Engine;
using StashAffinitiesShared;

namespace StashAffinities.Client;

/// <summary>The rule editor: the rules by priority on the left, the chosen one on the right. A changed rule is a draft until
/// it is saved, and stays one while others are looked at. All of it runs on the game's thread.</summary>
public sealed class Editor(Action<JsonObject> send, Action<string> copy, Func<string?> paste, Theme theme)
{
    sealed record Tested(string Name, string Text, int Tab, string? Rule, List<(bool Met, string Has)> Checks);

    const int PatienceMs = 6000;

    readonly Dictionary<string, Rule> _saved = new(StringComparer.Ordinal);
    // Every stash's drafts are kept while the game runs, whichever character or stash is looked at meanwhile.
    readonly Dictionary<string, Dictionary<string, Rule>> _draftsOf = new(StringComparer.Ordinal);
    Dictionary<string, Rule> _drafts = new(StringComparer.Ordinal);
    string _stash = "";
    // The stamp of the saved rule each draft was made from: only that one may be saved over.
    readonly Dictionary<string, string> _bases = new(StringComparer.Ordinal);
    // The rules whose saving or deleting is not answered yet, and since when.
    readonly Dictionary<string, long> _saving = new(StringComparer.Ordinal);
    // The rules in order and the ones that differ from what is saved, until something changes.
    List<Rule>? _rules;
    readonly HashSet<string> _changed = new(StringComparer.Ordinal);
    readonly Dictionary<string, string> _labels = new(StringComparer.Ordinal);
    readonly List<(int Index, string Name)> _tabs = [];
    bool _open, _mayEdit = true, _loading, _answered, _older;
    long _loadAt;
    int _kind;
    string? _chosen;
    string _status = "", _rulesFilter = "";
    bool _problem, _deleting, _addingTab, _addingField;
    // The count a condition is being added to; none, the rule itself.
    Condition? _addingTo;
    string _tabFilter = "", _fieldFilter = "";
    bool _focusNew;
    // Widths that follow the window's.
    float _label, _combo, _number;
    bool _narrow;

    // The open search: whose condition, what for, and what the server found.
    Condition? _finding;
    string _findText = "";
    string? _findSent;
    long _findAt;
    int _findNumber, _findTotal;
    List<(string Value, string Label, string Detail)> _found = [];

    List<Tested>? _tested;
    readonly List<Tested> _testing = [];
    int _testNumber;
    string? _testedRule, _testedAs, _shownFor;
    string _testError = "";
    long _testAt;
    bool _testOpen;

    /// <summary>Open, and for long enough that no press from before it can still be held. A quick second click on the button that
    /// opened it can reach the game without being reported, and its release has to follow.</summary>
    public bool KeepsClicks => _open && Environment.TickCount64 - _openedAt > 700;
    long _openedAt;

    public void Toggle() { if (_open) _open = false; else Show(); }

    public void Show()
    {
        if (!_open) _openedAt = Environment.TickCount64;
        _open = true;
        Load();
    }

    /// <summary>The game joined an area, maybe as another character: what is shown is asked for anew. Drafts stay.</summary>
    public void Reset()
    {
        if (_open) Load();
    }

    void Load()
    {
        (_loading, _loadAt) = (true, Environment.TickCount64);
        Ask(new() { ["q"] = "open" });
    }

    // The stash whose rules come now. Its drafts are its own.
    void Turn(string stash)
    {
        if (stash == _stash) return;
        _draftsOf[_stash] = _drafts;
        _drafts = _draftsOf.GetValueOrDefault(stash) ?? new(StringComparer.Ordinal);
        _stash = stash;
        Choose(null);
    }

    void Say(string text, bool problem = false) => (_status, _problem) = (text, problem);

    void Ask(JsonObject request)
    {
        request["v"] = Wire.Version;
        try { send(request); }
        catch (Exception ex) { _loading = false; Say($"Not sent: {ex.Message}", problem: true); }
    }

    // ---- Answers ----

    public void Receive(JsonObject answer)
    {
        _rules = null;
        switch (Json.Text(answer, "a"))
        {
            case "begin":
                Turn(Json.Text(answer, "stash") ?? "");
                (_kind, _mayEdit, _answered) = (Json.Int(answer, "kind"), Json.Flag(answer, "edit"), true);
                // Its rules would read as priority 0, all of them.
                _older = Json.Int(answer, "v") != Wire.Version;
                _mayEdit &= !_older;
                _saved.Clear();
                _tabs.Clear();
                break;
            case "tabs":
                foreach (var tab in Entries(answer)) _tabs.Add((Json.Int(tab, "i"), Json.Text(tab, "n") ?? ""));
                break;
            case "labels":
                foreach (var label in Entries(answer)) if (Json.Text(label, "k") is { } key) _labels[key] = Json.Text(label, "l") ?? key;
                break;
            case "rule":
                if (_older || Rule.Read(answer["rule"]) is not { } rule) break;
                _saved[rule.Id] = rule;
                bool isSaved = Json.Flag(answer, "saved");
                // A draft goes on from what was just saved, or from what stood in its way.
                if (isSaved || Json.Flag(answer, "refused")) { _saving.Remove(rule.Id); if (_drafts.ContainsKey(rule.Id)) _bases[BaseKey(rule.Id)] = rule.Stamp(); }
                if (!isSaved) break;
                // What was saved is no draft any more, unless it was changed again since.
                if (_drafts.GetValueOrDefault(rule.Id) is { } draft && Same(draft, rule)) _drafts.Remove(rule.Id);
                Say($"Saved \"{rule.Name}\".");
                break;
            case "gone":
                if (Json.Text(answer, "id") is not { } id) break;
                // Deleted by someone else while it was changed here: the changes stay, as a rule not saved yet.
                _saving.Remove(id);
                if (Json.Flag(answer, "lost")) { _saved.Remove(id); _bases[BaseKey(id)] = ""; break; }
                Say($"Deleted \"{_saved.GetValueOrDefault(id)?.Name}\".");
                _saved.Remove(id);
                _drafts.Remove(id);
                if (_chosen == id) Choose(null);
                break;
            case "ready":
                _loading = false;
                // Drafts that say nothing new: the same as saved, or never changed since they were made.
                foreach (string same in _drafts.Where(d => _saved.GetValueOrDefault(d.Key) is { } s && (Same(s, d.Value) || d.Value.Stamp() == _bases.GetValueOrDefault(BaseKey(d.Key)))).Select(d => d.Key).ToList())
                {
                    _drafts.Remove(same);
                    if (same == _chosen) _finding = null;
                }
                if (_chosen is null || !_saved.ContainsKey(_chosen) && !_drafts.ContainsKey(_chosen)) Choose(Rules().FirstOrDefault()?.Id);
                if (_older) Say("The server runs another version of Stash Affinities. Restart LocalExile and the game.", problem: true); else Say("");
                break;
            case "found":
                if (Json.Int(answer, "n") != _findNumber) break;
                _findTotal = Json.Int(answer, "total");
                _found = [.. (answer["found"] as JsonArray ?? []).OfType<JsonObject>().Select(f => (Json.Text(f, "v") ?? "", Json.Text(f, "l") ?? "", Json.Text(f, "d") ?? ""))];
                break;
            case "testing":
                if (Json.Int(answer, "n") == _testNumber) _testing.Clear();
                break;
            case "tested":
                if (Json.Int(answer, "n") != _testNumber) break;
                foreach (var item in Entries(answer))
                    _testing.Add(new(Json.Text(item, "name") ?? "", Json.Text(item, "text") ?? "", Json.Int(item, "tab", -1), Json.Text(item, "rule"),
                        [.. (item["checks"] as JsonArray ?? []).OfType<JsonObject>().Select(c => (Json.Flag(c, "ok"), Json.Text(c, "has") ?? ""))]));
                break;
            case "testdone":
                if (Json.Int(answer, "n") != _testNumber) break;
                _shownFor = _testedAs;
                (_tested, _testError) = ([.. _testing], Json.Text(answer, "bad") ?? "");
                break;
            case "error":
                _loading = false;
                if (Json.Text(answer, "id") is { } about) _saving.Remove(about); else _saving.Clear();
                Say(Json.Text(answer, "why") ?? "The server refused.", problem: true);
                break;
        }
    }

    static IEnumerable<JsonObject> Entries(JsonObject answer) => (answer["all"] as JsonArray ?? []).OfType<JsonObject>();

    static bool Same(Rule a, Rule b) => a.Write().ToJsonString() == b.Write().ToJsonString();

    List<Rule> Rules()
    {
        if (_rules is not null) return _rules;
        _changed.Clear();
        _changed.UnionWith(_drafts.Where(d => !(_saved.GetValueOrDefault(d.Key) is { } saved && Same(d.Value, saved))).Select(d => d.Key));
        return _rules = [.. Rule.InOrder(_saved.Values.Where(r => !_drafts.ContainsKey(r.Id)).Concat(_drafts.Values))];
    }

    bool Changed(string id) { Rules(); return _changed.Contains(id); }

    string BaseKey(string id) => $"{_stash}|{id}";

    void Keep(Rule draft)
    {
        if (!_drafts.ContainsKey(draft.Id)) _bases[BaseKey(draft.Id)] = _saved.GetValueOrDefault(draft.Id)?.Stamp() ?? "";
        (_drafts[draft.Id], _rules) = (draft, null);
    }

    bool Busy(string id) => _saving.TryGetValue(id, out long since) && Environment.TickCount64 - since < PatienceMs;
    void Drop(string id) { _drafts.Remove(id); _rules = null; }

    // The rule to draw: its draft, or a copy that becomes one at the first change.
    Rule? Chosen() => _chosen is null ? null : _drafts.GetValueOrDefault(_chosen) ?? _saved.GetValueOrDefault(_chosen)?.Copy();

    void Add(Rule rule)
    {
        Keep(rule);
        Choose(rule.Id);
        _focusNew = true;
    }

    void Choose(string? id)
    {
        if (_chosen == id) return;
        _chosen = id;
        // What was tried was another rule.
        (_tested, _testedAs, _testError) = (null, null, "");
        (_finding, _deleting, _addingTab, _addingField) = (null, false, false, false);
    }

    // After the rules there are, with room for some between.
    int Last()
    {
        var rules = Rules().ToLookup(r => r.Conditions.Any(c => c.Field == "anything"), r => r.Priority);
        long last = rules[false].DefaultIfEmpty(0).Max();
        // A rule for any item leaves nothing to those after it.
        long before = rules[true].Where(p => p > last).DefaultIfEmpty(int.MaxValue).Min();
        return (int)Math.Min(last + 10, before == int.MaxValue ? before : before - 1);
    }

    static string NewId() => Guid.NewGuid().ToString("N");

    void Save(Rule rule)
    {
        string stamp = _drafts.ContainsKey(rule.Id) ? _bases.GetValueOrDefault(BaseKey(rule.Id)) ?? "" : _saved.GetValueOrDefault(rule.Id)?.Stamp() ?? "";
        _saving[rule.Id] = Environment.TickCount64;
        Ask(new() { ["q"] = "put", ["kind"] = _kind, ["stash"] = _stash, ["stamp"] = stamp, ["rule"] = rule.Write() });
    }

    // ---- Drawing ----

    public void Draw(IOverlayDraw d)
    {
        if (!_open) return;
        float s = Math.Max(0.5f, d.Scale);
        if (_loading && Environment.TickCount64 - _loadAt > PatienceMs)
        {
            _loading = false;
            Say("The server did not answer. Is Stash Affinities installed on it, and are you in an area?", problem: true);
        }
        float wide = d.State.DisplayWidth, high = d.State.DisplayHeight;
        float width = Math.Min(1200 * s, wide * 0.74f);
        // Beside the stash where there is room for it.
        d.SetNextWindowPos(Math.Min(wide * 0.355f, wide - width - 10 * s), high * 0.06f);
        d.SetNextWindowSize(width, Math.Min(900 * s, high * 0.86f));
        d.SetNextWindowSizeConstraints(Math.Min(980 * s, width), Math.Min(400 * s, high * 0.5f), 4000 * s, 4000 * s);
        d.SetNextWindowBgAlpha(1f);
        theme.Push(d, s);
        // Not the id of version 1.0, whose window was kept smaller.
        d.BeginWindow("Stash Affinities###stashaffinities.rules", ref _open, OverlayWindowFlags.NoCollapse);
        theme.Begin(d);
        // As last drawn, so nothing yet the first time.
        if (d.GetWindowSize().X is > 0 and var drawn) width = drawn;
        float list = Math.Clamp(width * 0.275f, 235 * s, 330 * s);
        _label = Math.Clamp(width * 0.213f, 190 * s, 255 * s);
        // What the borders, spaces and scrollbar leave for a condition's middle column.
        float middle = width - list - _label - (RemoveWidth + 115) * s;
        (_combo, _number) = (Math.Clamp(middle * 0.4f, 130 * s, 170 * s), Math.Clamp(middle * 0.2f, 55 * s, 85 * s));
        _narrow = middle < 400 * s;
        Header(d, s);
        d.BeginChild("rules", list, 0, OverlayChildFlags.Borders);
        RuleList(d, s);
        d.EndChild();
        d.SameLine();
        d.BeginChild("rule", 0, 0, OverlayChildFlags.Borders);
        if (Chosen() is { } rule) RulePane(d, s, rule);
        else d.TextWrapped(_loading ? "Asking the server for your rules..." : "A rule sends the items it matches to the tabs you choose when you Ctrl+click them. Make one with New rule.", Theme.Grey);
        d.EndChild();
        theme.End(d);
        d.EndWindow();
        theme.Pop(d);
        SendSearch();
        SendTest();
    }

    // A row with something at its left and buttons at its right end.
    static void Split(IOverlayDraw d, string id)
    {
        d.BeginTable(id, 2, OverlayTableFlags.SizingFixedFit);
        d.TableSetupColumn("left", OverlayTableColumnFlags.WidthStretch);
        d.TableSetupColumn("right", OverlayTableColumnFlags.WidthFixed);
        d.TableNextRow();
        d.TableNextColumn();
    }

    void Header(IOverlayDraw d, float s)
    {
        Split(d, "header");
        string whose = _kind == 0 ? "Your stash, this league" : _mayEdit ? "Guild stash" : "Guild stash (you may only look)";
        Theme.Label(d, _status.Length > 0 ? _status : whose, "status", _status.Length == 0 ? Theme.Grey : _problem ? Theme.Red : Theme.Green);
        // A long one does not fit beside the buttons.
        Theme.Help(d, _status);
        d.TableNextColumn();
        if (d.Button("Reload###reload")) Load();
        d.SameLine();
        if (d.Button("Copy all rules###copyall")) Copy(Rules());
        d.SameLine();
        d.BeginDisabled(!_mayEdit || _loading || !_answered);
        if (d.Button("Paste rules###paste")) Import();
        d.EndDisabled();
        d.EndTable();
    }

    // Through the clipboard itself: the overlay's own text box and copy button cut what is longer than they take.
    void Copy(IReadOnlyCollection<Rule> rules)
    {
        try
        {
            copy(new JsonArray([.. rules.Select(r => (JsonNode)r.Write())]).ToJsonString());
            Say($"Copied {rules.Count} {(rules.Count == 1 ? "rule" : "rules")}.");
        }
        catch (Exception ex) { Say($"Not copied: {ex.Message}", problem: true); }
    }

    void Import()
    {
        string? text;
        try { text = paste(); }
        catch (Exception ex) { Say($"The clipboard could not be read: {ex.Message}", problem: true); return; }
        var node = text is { Length: <= 4 * Rule.MaxAllBytes } ? Json.Parse(text.Trim()) : null;
        if (node is JsonObject one) node = new JsonArray(one);
        // Rules copied from version 1.0 among them.
        var rules = (node is JsonArray all ? Rule.Upgrade(all).Select(Rule.Read) : []).OfType<Rule>().Take(Rule.MaxRules).ToList();
        if (rules.Count == 0) { Say("There are no rules on the clipboard. Copy some first.", problem: true); return; }
        foreach (var rule in rules)
        {
            rule.Id = NewId();
            // Another stash has other tabs: the one of the same name, or none.
            rule.Tabs = [.. rule.Tabs.Select(t => _tabs.Contains((t.Index, t.Name)) ? t.Index : _tabs.Where(o => o.Name == t.Name).Select(o => (int?)o.Index).FirstOrDefault() ?? -1)
                .Where(i => i >= 0).Distinct().Select(i => new RuleTab(i, TabName(i)))];
            Keep(rule);
        }
        Choose(rules[0].Id);
        Say($"{rules.Count} pasted. Look at their tabs and priorities, then save each.");
    }

    string TabName(int index) => _tabs.Where(t => t.Index == index).Select(t => t.Name).FirstOrDefault() ?? "";

    void RuleList(IOverlayDraw d, float s)
    {
        d.BeginDisabled(!_mayEdit || _loading || !_answered);
        if (Theme.Main(d, "New rule###new", 110 * s)) Add(new Rule { Id = NewId(), Name = "New rule", Priority = Last() });
        d.EndDisabled();
        d.SameLine();
        d.SetNextItemWidth(-1);
        d.InputText("###rulesfilter", ref _rulesFilter, "Filter", 80);
        d.TextDisabled("Priority 0 is tried first.");
        d.BeginTable("list", 3, OverlayTableFlags.SizingFixedFit | OverlayTableFlags.BordersInnerH);
        d.TableSetupColumn("on", OverlayTableColumnFlags.WidthFixed);
        d.TableSetupColumn("priority", OverlayTableColumnFlags.WidthFixed);
        d.TableSetupColumn("rule", OverlayTableColumnFlags.WidthStretch);
        foreach (var rule in Rules().ToList())
        {
            string tabs = rule.Tabs.Count == 0 ? "no tab" : string.Join(", ", rule.Tabs.Select(t => TabName(t.Index) is { Length: > 0 } name ? name : $"{t.Name} (gone)"));
            if (_rulesFilter.Length > 0 && !$"{rule.Name} {tabs}".Contains(_rulesFilter, StringComparison.OrdinalIgnoreCase)) continue;
            d.PushId(rule.Id);
            d.TableNextRow();
            d.TableNextColumn();
            bool on = rule.Enabled, draft = Changed(rule.Id);
            d.BeginDisabled(!_mayEdit || _loading || !rule.Whole || Busy(rule.Id));
            if (d.Checkbox("###on", ref on))
            {
                var changed = rule.Copy();
                changed.Enabled = on;
                if (draft) Keep(changed); else { Drop(rule.Id); Save(changed); }
            }
            d.EndDisabled();
            d.TableNextColumn();
            d.TextColored(Theme.Yellow, $"{rule.Priority}");
            d.TableNextColumn();
            if (d.Selectable($"{Plain(rule.Name)}{(draft ? " *" : "")}###pick", _chosen == rule.Id)) Choose(rule.Id);
            // The list can be narrower than a name.
            if (rule.Name.Length > 15) Theme.Help(d, rule.Name);
            bool stuck = !rule.Whole || rule.Missing() is not null;
            if (stuck) d.TextColored(Theme.Orange, rule.Whole ? "not finished" : "needs a newer version"); else d.TextWrapped($"to {tabs}", Theme.Grey);
            d.PopId();
        }
        d.EndTable();
    }

    // Two ## in a row start a label's id.
    public static string Plain(string text)
    {
        while (text.Contains("##", StringComparison.Ordinal)) text = text.Replace("##", "# #", StringComparison.Ordinal);
        return text;
    }

    void RulePane(IOverlayDraw d, float s, Rule rule)
    {
        bool changed = false;
        AskNames(rule);
        d.PushId(rule.Id);
        bool draft = Changed(rule.Id);
        bool discard = false;
        Split(d, "actions");
        d.BeginDisabled(!draft || !_mayEdit || _loading || !rule.Whole || Busy(rule.Id));
        if (Theme.Main(d, "Save###save", 80 * s)) { if (rule.Name.Trim().Length == 0) rule.Name = "Rule"; Save(rule); }
        d.EndDisabled();
        d.SameLine();
        d.BeginDisabled(!draft || Busy(rule.Id));
        discard = d.Button(_saved.ContainsKey(rule.Id) ? "Undo changes###revert" : "Discard###revert");
        d.EndDisabled();
        d.SameLine();
        d.BeginDisabled(!_mayEdit || !rule.Whole);
        if (d.Button("Duplicate###dup")) { var copy = rule.Copy(); (copy.Id, copy.Name) = (NewId(), Json.Cut(rule.Name + " copy", Rule.MaxName)); Add(copy); }
        d.EndDisabled();
        d.SameLine();
        if (d.Button("Copy###copy")) Copy([rule]);
        if (draft && !_deleting) { d.SameLine(); d.TextColored(Theme.Orange, "Not saved yet"); }
        d.TableNextColumn();
        if (_saved.ContainsKey(rule.Id))
        {
            d.BeginDisabled(!_mayEdit || _loading || Busy(rule.Id));
            if (!_deleting) _deleting = Theme.Danger(d, "Delete###delete");
            else
            {
                if (Theme.Danger(d, "Really delete###delete2")) { _saving[rule.Id] = Environment.TickCount64; Ask(new() { ["q"] = "del", ["kind"] = _kind, ["stash"] = _stash, ["id"] = rule.Id }); _deleting = false; }
                d.SameLine();
                if (d.Button("Keep###keep")) _deleting = false;
            }
            d.EndDisabled();
        }
        d.EndTable();
        if (discard)
        {
            Drop(rule.Id);
            _finding = null;
            if (!_saved.ContainsKey(rule.Id)) Choose(Rules().FirstOrDefault()?.Id);
            d.PopId();
            return;
        }
        if (!rule.Whole) d.TextWrapped("This rule has a condition this version of the mod does not know. It is off until the mod is updated.", Theme.Orange);

        // Not while it is being saved: what comes back would be another rule than the one changed here.
        d.BeginDisabled(!_mayEdit || !rule.Whole || Busy(rule.Id));
        d.BeginTable("names", 5, OverlayTableFlags.SizingFixedFit);
        d.TableSetupColumn("name", OverlayTableColumnFlags.WidthFixed);
        d.TableSetupColumn("its name", OverlayTableColumnFlags.WidthStretch);
        d.TableSetupColumn("priority", OverlayTableColumnFlags.WidthFixed);
        d.TableSetupColumn("its priority", OverlayTableColumnFlags.WidthFixed, 80 * s);
        d.TableSetupColumn("on", OverlayTableColumnFlags.WidthFixed);
        d.TableNextRow();
        d.TableNextColumn();
        Theme.Label(d, "Name", "label.name", Theme.Grey);
        d.TableNextColumn();
        if (_focusNew && _chosen == rule.Id) { d.SetKeyboardFocusHere(); _focusNew = false; }
        d.SetNextItemWidth(-1);
        changed |= d.InputText("###name", ref rule.Name, "Name", Rule.MaxName).Changed;
        d.TableNextColumn();
        Theme.Label(d, "Priority", "label.priority", Theme.Grey);
        Theme.Help(d, "0 is tried first, then 1, 2 and so on. When an item fits several rules, the lowest number gets it.");
        d.TableNextColumn();
        d.SetNextItemWidth(-1);
        if (d.InputInt("###priority", ref rule.Priority, 0)) (rule.Priority, changed) = (Math.Max(0, rule.Priority), true);
        d.TableNextColumn();
        changed |= d.Checkbox("On###enabled", ref rule.Enabled);
        d.EndTable();
        if (rule.Whole && rule.Missing() is { } missing) d.TextColored(Theme.Orange, missing);

        theme.Heading(d, "Send to these tabs, the first with room");
        changed |= Tabs(d, s, rule);
        theme.Heading(d, "Items that meet all of these");
        changed |= Conditions(d, s, rule.Conditions, null);
        d.EndDisabled();
        if (changed) Keep(rule);

        theme.Heading(d, "Try it on what you carry");
        Test(d, s, rule);
        d.PopId();
    }

    bool Tabs(IOverlayDraw d, float s, Rule rule)
    {
        bool changed = false;
        // Taken out after the list is drawn: a click counts for its id the whole frame, and the next entry would take the id over.
        int removed = -1;
        if (rule.Tabs.Count > 0)
        {
            d.BeginTable("chosen", 4, OverlayTableFlags.SizingFixedFit | OverlayTableFlags.BordersInnerH);
            d.TableSetupColumn("number", OverlayTableColumnFlags.WidthFixed);
            d.TableSetupColumn("tab", OverlayTableColumnFlags.WidthStretch);
            d.TableSetupColumn("up", OverlayTableColumnFlags.WidthFixed, 50 * s);
            d.TableSetupColumn("remove", OverlayTableColumnFlags.WidthFixed, RemoveWidth * s);
            for (int i = 0; i < rule.Tabs.Count; i++)
            {
                d.PushId(i);
                d.TableNextRow();
                d.TableNextColumn();
                Theme.Label(d, $"{i + 1}.", "number", Theme.Grey);
                d.TableNextColumn();
                string name = TabName(rule.Tabs[i].Index);
                Theme.Label(d, name.Length > 0 ? name : $"{rule.Tabs[i].Name} (gone)", "tabname", name.Length > 0 ? Theme.Text : Theme.Red);
                d.TableNextColumn();
                if (i > 0 && d.Button("Up###up", -1)) { (rule.Tabs[i - 1], rule.Tabs[i]) = (rule.Tabs[i], rule.Tabs[i - 1]); changed = true; }
                d.TableNextColumn();
                if (Theme.Danger(d, "Remove###removetab", -1)) removed = i;
                d.PopId();
            }
            d.EndTable();
            d.Separator();
        }
        if (removed >= 0) { rule.Tabs.RemoveAt(removed); changed = true; }
        if (d.Button(_addingTab ? "Close###addtab" : "Add a tab###addtab", AddWidth * s)) (_addingTab, _tabFilter) = (!_addingTab, "");
        if (!_addingTab) return changed;
        d.SameLine();
        d.SetNextItemWidth(-1);
        d.InputText("###tabfilter", ref _tabFilter, "Tab name", 60);
        d.BeginChild("tabs", 0, 190 * s, OverlayChildFlags.Borders);
        foreach (var (index, name) in _tabs)
            if (name.Contains(_tabFilter.Trim(), StringComparison.OrdinalIgnoreCase) && rule.Tabs.All(t => t.Index != index)
                && d.Selectable($"{Plain(name)}###tab{index}") && rule.Tabs.Count < Rule.MaxTabs)
            {
                rule.Tabs.Add(new(index, name));
                changed = true;
                _addingTab = false;
            }
        d.EndChild();
        return changed;
    }

    static readonly string[] Is = ["is", "is not"], Has = ["has", "does not have"], Matches = ["matches", "does not match"],
        Several = ["any of", "all of", "exactly", "none of"], Compares = ["at least", "more than", "at most", "less than", "exactly", "between"];

    // The rule's, or those in one of its counts.
    bool Conditions(IOverlayDraw d, float s, List<Condition> conditions, Condition? count)
    {
        bool changed = false;
        int removed = -1;
        for (int i = 0; i < conditions.Count; i++)
        {
            var c = conditions[i];
            if (Fields.Of(c.Field) is not { } field) continue;
            d.PushId(i);
            d.BeginTable("condition", 3, OverlayTableFlags.SizingFixedFit);
            d.TableSetupColumn("what", OverlayTableColumnFlags.WidthFixed, _label);
            d.TableSetupColumn("how", OverlayTableColumnFlags.WidthStretch);
            d.TableSetupColumn("remove", OverlayTableColumnFlags.WidthFixed, RemoveWidth * s);
            d.TableNextRow();
            d.TableNextColumn();
            Theme.Label(d, field.Label, "label", Theme.Aqua);
            // A narrow window can cut the label off.
            Theme.Help(d, field.Help.Length == 0 ? field.Label : _narrow ? $"{field.Label}\n{field.Help}" : field.Help);
            d.TableNextColumn();
            changed |= One(d, s, c, field, () => { if (Theme.Danger(d, "Remove###remove", -1)) removed = i; });
            d.EndTable();
            if (field.Kind == FieldKind.Count)
            {
                d.Indent(CountIndent * s);
                d.TextDisabled(c.Conditions.Count == 1 ? "of this condition:" : $"of these {c.Conditions.Count} conditions:");
                d.PushId("counted");
                changed |= Conditions(d, s, c.Conditions, c);
                d.PopId();
                d.Unindent(CountIndent * s);
            }
            d.Separator();
            d.PopId();
        }
        if (removed >= 0)
        {
            conditions.RemoveAt(removed);
            _finding = null;
            changed = true;
        }
        bool adding = _addingField && ReferenceEquals(_addingTo, count);
        if (d.Button(adding ? "Close###addfield" : count is null ? "Add a condition###addfield" : "Add to the count###addfield", AddWidth * s))
        {
            (_addingField, _addingTo, _fieldFilter) = (!adding, count, "");
            // The count is the draft's, so the rule becomes one.
            changed |= count is not null && !adding;
            adding = !adding;
        }
        if (!adding) return changed;
        d.SameLine();
        d.SetNextItemWidth(-1);
        d.InputText("###fieldfilter", ref _fieldFilter, "What to look at", 60);
        d.BeginChild("fields", 0, 300 * s, OverlayChildFlags.Borders);
        foreach (var group in Fields.All.Where(f => count is null || f.Kind != FieldKind.Count).GroupBy(f => f.Group))
        {
            var fields = group.Where(f => $"{f.Group} {f.Label} {f.Help}".Contains(_fieldFilter.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
            if (fields.Count == 0) continue;
            theme.Group(d, group.Key);
            foreach (var field in fields)
            {
                if (d.Selectable($"{field.Label}###field_{field.Id}") && conditions.Count < Rule.MaxConditions)
                {
                    var added = new Condition { Field = field.Id, A = field.Kind == FieldKind.Count ? 1 : 0 };
                    conditions.Add(added);
                    changed = true;
                    // A count is of no use empty.
                    (_addingField, _addingTo, _fieldFilter) = (field.Kind == FieldKind.Count, added, "");
                    if (field.Kind is FieldKind.Search or FieldKind.Modifier or FieldKind.Stat) Find(added);
                }
                Theme.Help(d, field.Help);
            }
        }
        d.EndChild();
        return changed;
    }

    const float RemoveWidth = 90, AddWidth = 160, CountIndent = 26;

    // In the middle column. The last is filled right after the first line, so that its button stands beside that.
    bool One(IOverlayDraw d, float s, Condition c, Field field, Action remove)
    {
        bool changed = false;
        bool Not(string[] words)
        {
            int not = c.Not ? 1 : 0;
            d.SetNextItemWidth(170 * s);
            if (!d.Combo("###not", ref not, words)) return false;
            c.Not = not == 1;
            return true;
        }
        void Below()
        {
            d.TableNextColumn();
            remove();
            d.TableNextRow();
            d.TableNextColumn();
            d.TableNextColumn();
        }
        switch (field.Kind)
        {
            case FieldKind.Flag:
                if (field.Id != "anything") changed |= Not(["yes", "no"]); else Theme.Label(d, "whatever it is", "whatever", Theme.Grey);
                d.TableNextColumn();
                remove();
                break;
            case FieldKind.Text:
                changed |= Not(Matches);
                Below();
                d.SetNextItemWidth(-1);
                changed |= d.InputText("###text", ref c.Text, "word \"two words\" !without regex.*", Rule.MaxText).Changed;
                if (!string.IsNullOrWhiteSpace(c.Text) && ErrorOf(c.Text) is { } error) d.TextWrapped(error, Theme.Red);
                break;
            case FieldKind.Number or FieldKind.Count:
                changed |= Numbers(d, s, c);
                d.TableNextColumn();
                remove();
                break;
            case FieldKind.Pick:
                if (field.Many)
                {
                    int how = c.Not ? 3 : (int)c.Match;
                    d.SetNextItemWidth(170 * s);
                    if (d.Combo("###how", ref how, Several)) { c.Not = how == 3; c.Match = how == 3 ? Match.Any : (Match)how; changed = true; }
                }
                else changed |= Not(Is);
                Below();
                d.BeginTable("options", field.Options!.Max(o => o.Label.Length) <= 7 && !_narrow ? 4 : 2, OverlayTableFlags.SizingStretchSame);
                foreach (var (value, label) in field.Options!)
                {
                    d.TableNextColumn();
                    bool ticked = c.Values.Contains(value);
                    if (d.Checkbox($"{label}###{value}", ref ticked)) { if (ticked) c.Values.Add(value); else c.Values.Remove(value); changed = true; }
                }
                d.EndTable();
                break;
            default:
                changed |= Not(field.Kind == FieldKind.Search ? Is : Has);
                if (field.Kind is FieldKind.Stat or FieldKind.Modifier)
                {
                    Below();
                    changed |= field.Kind == FieldKind.Stat ? Numbers(d, s, c) : Tiers(d, s, c);
                    d.TableNextRow();
                    d.TableNextColumn();
                    d.TableNextColumn();
                }
                else Below();
                int dropped = -1;
                for (int i = 0; i < c.Values.Count; i++)
                {
                    if (Theme.Danger(d, $"x###drop{i}", 30 * s)) dropped = i;
                    d.SameLine();
                    d.TextWrapped(LabelOf(field, c.Values[i]));
                }
                if (dropped >= 0) { c.Values.RemoveAt(dropped); changed = true; }
                bool open = _finding is not null && ReferenceEquals(_finding, c);
                if (d.Button(open ? "Close###find" : c.Values.Count == 0 ? "Choose###find" : "Choose more###find", 145 * s))
                {
                    // The search belongs to the draft's condition, so the rule becomes one.
                    if (open) _finding = null; else { Find(c); changed = true; }
                }
                else if (open) changed |= Search(d, s, c, field);
                break;
        }
        return changed;
    }

    readonly Dictionary<string, string?> _errors = new(StringComparer.Ordinal);

    string? ErrorOf(string text)
    {
        if (_errors.TryGetValue(text, out string? error)) return error;
        if (_errors.Count > 200) _errors.Clear();
        return _errors[text] = new Search(text).Error;
    }

    static bool Number(IOverlayDraw d, string id, ref double value)
    {
        double typed = value;
        if (!d.InputDouble(id, ref typed, format: "%.10g")) return false;
        // The box takes 1e999, which is infinite.
        value = double.IsFinite(typed) ? Math.Clamp(typed, -1e9, 1e9) : 0;
        return true;
    }

    bool Numbers(IOverlayDraw d, float s, Condition c)
    {
        int how = (int)c.Compare;
        d.SetNextItemWidth(_combo);
        bool changed = d.Combo("###compare", ref how, Compares);
        if (changed) c.Compare = (Compare)how;
        d.SameLine();
        d.SetNextItemWidth(_number);
        changed |= Number(d, "###a", ref c.A);
        if (c.Compare != Compare.Between) return changed;
        d.SameLine();
        d.Text("and");
        d.SameLine();
        d.SetNextItemWidth(_number);
        return changed | Number(d, "###b", ref c.B);
    }

    bool Tiers(IOverlayDraw d, float s, Condition c)
    {
        int best = (int)c.A, worst = (int)c.B;
        Theme.Label(d, "tier", "tier", Theme.Text);
        d.SameLine();
        d.SetNextItemWidth(55 * s);
        bool changed = d.InputInt("###best", ref best, 0);
        d.SameLine();
        d.Text("to");
        d.SameLine();
        d.SetNextItemWidth(55 * s);
        changed |= d.InputInt("###worst", ref worst, 0);
        if (changed) (c.A, c.B) = (Math.Clamp(best, 0, 99), Math.Clamp(worst, 0, 99));
        d.SameLine();
        d.TextDisabled(c is { A: <= 0, B: <= 0 } ? "(0 to 0: any tier)" : c.B <= 0 ? $"({c.A:0} or worse)" : Math.Abs(c.A - c.B) < 0.5 ? $"(only tier {c.A:0})" : "");
        return changed;
    }

    string LabelOf(Field field, string value) => _labels.GetValueOrDefault($"{field.Id}:{value}") ?? value;

    // A pasted rule has only the game's ids: the server is asked once what they are called.
    readonly HashSet<string> _named = new(StringComparer.Ordinal);

    void AskNames(Rule rule)
    {
        if (_loading || !_answered || !_named.Add(rule.Id) || Condition.Each(rule.Conditions).All(c => Fields.Of(c.Field) is not { Options: null } || c.Values.All(v => _labels.ContainsKey($"{c.Field}:{v}")))) return;
        Ask(new() { ["q"] = "labels", ["kind"] = _kind, ["rule"] = rule.Write() });
    }

    // ---- Searching the game's names ----

    void Find(Condition condition)
    {
        (_finding, _findText, _findSent, _found, _findTotal) = (condition, "", null, [], 0);
        _findAt = 0;
    }

    bool Search(IOverlayDraw d, float s, Condition c, Field field)
    {
        d.SameLine();
        d.SetNextItemWidth(-1);
        if (d.InputText("###findtext", ref _findText, "Type part of the name", 200).Changed) _findAt = Environment.TickCount64 + 200;
        d.TextDisabled(_findTotal > _found.Count ? $"{_found.Count} of {_findTotal}: type more to narrow it" : $"{_findTotal} found");
        bool changed = false;
        d.BeginChild("found", 0, 230 * s, OverlayChildFlags.Borders);
        foreach (var (value, label, detail) in _found)
        {
            bool has = c.Values.Contains(value);
            if (!d.Selectable($"{(has ? "[x] " : "")}{Plain(label)}{(detail.Length > 0 ? $"   ({Plain(detail)})" : "")}###f_{value}", has)) continue;
            if (has) c.Values.Remove(value);
            else if (c.Values.Count < Rule.MaxValues)
            {
                c.Values.Add(value);
                _labels[$"{field.Id}:{value}"] = field.Kind == FieldKind.Modifier && detail.Length > 0 ? $"{label} ({detail})" : label;
            }
            changed = true;
        }
        d.EndChild();
        return changed;
    }

    void SendSearch()
    {
        if (_finding is null || _findSent == _findText || Environment.TickCount64 < _findAt) return;
        _findSent = _findText;
        Ask(new() { ["q"] = "find", ["field"] = _finding.Field, ["text"] = _findText, ["n"] = ++_findNumber });
    }

    // ---- Trying a rule ----

    void Test(IOverlayDraw d, float s, Rule rule)
    {
        if (d.Button(_testOpen ? "Hide###test" : "Show where your items would go###test")) (_testOpen, _testedAs) = (!_testOpen, null);
        if (!_testOpen) return;
        d.SameLine();
        if (d.Button("Look again###again")) _testedAs = null;
        if (_testError.Length > 0) d.TextWrapped(_testError, Theme.Red);
        // Asked again half a second after the last change.
        string now = rule.Write().ToJsonString();
        if (_testedAs != now)
        {
            if (_testedAs is null || _testedRule != rule.Id) _testAt = 0;
            else if (_testAt == 0) _testAt = Environment.TickCount64 + 500;
            if (Environment.TickCount64 >= _testAt) (_testWanted, _testedAs, _testedRule, _testAt) = (rule.Copy(), now, rule.Id, 0);
        }
        if (_tested is not { } tested)
        {
            d.TextDisabled(Environment.TickCount64 - _testSentAt > PatienceMs && _testWanted is null ? "The server did not answer. Try Look again." : "Asking the server...");
            return;
        }
        if (tested.Count == 0) { d.TextDisabled("You carry nothing."); return; }
        d.BeginTable("tested by width", 3, OverlayTableFlags.RowBg | OverlayTableFlags.Borders | OverlayTableFlags.Resizable | OverlayTableFlags.SizingStretchProp);
        d.TableSetupColumn("Item (point at it for its text)", OverlayTableColumnFlags.WidthStretch, 3);
        d.TableSetupColumn("Goes to, if there is room", OverlayTableColumnFlags.WidthStretch, 3);
        d.TableSetupColumn("This rule", OverlayTableColumnFlags.WidthStretch, 3.5f);
        d.TableHeadersRow();
        for (int i = 0; i < tested.Count; i++)
        {
            var item = tested[i];
            d.PushId(i);
            d.TableNextRow();
            d.TableNextColumn();
            d.Text(item.Name);
            Theme.Help(d, item.Text);
            d.TableNextColumn();
            string by = item.Rule is null ? "" : item.Rule == rule.Id ? "this rule" : (_drafts.GetValueOrDefault(item.Rule) ?? _saved.GetValueOrDefault(item.Rule))?.Name ?? "another rule";
            if (item.Tab >= 0) d.TextColored(item.Rule == rule.Id ? Theme.Green : Theme.Text, $"{TabName(item.Tab)} ({by})"); else d.TextDisabled("where the game puts it");
            d.TableNextColumn();
            if (_shownFor != now) { d.TextDisabled("trying again..."); d.PopId(); continue; }
            var failed = item.Checks.Zip(rule.Conditions, (check, c) => (check, c)).Where(p => !p.check.Met)
                .Select(p => $"{Fields.Of(p.c.Field)?.Label}{(p.check.Has.Length > 0 ? $": {p.check.Has}" : "")}").ToList();
            if (failed.Count > 0) d.TextWrapped("not: " + string.Join("; ", failed), Theme.Grey);
            else if (item.Checks.Count > 0) d.TextColored(Theme.Green, "meets it");
            d.PopId();
        }
        d.EndTable();
    }

    Rule? _testWanted;
    long _testSentAt;

    void SendTest()
    {
        if (_testWanted is not { } rule) return;
        (_testWanted, _testSentAt) = (null, Environment.TickCount64);
        // A rule that is off is tried as if it were on.
        rule.Enabled = true;
        Ask(new() { ["q"] = "test", ["kind"] = _kind, ["n"] = ++_testNumber, ["rule"] = rule.Write() });
    }
}
