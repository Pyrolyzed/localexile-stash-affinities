using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace StashAffinitiesShared;

/// <summary>
/// A search as the stash's own box takes it: words that all have to be there, "quotes" around what belongs together, a
/// ! before what must not be there, each a regular expression over the item's lines. Case does not matter.
/// A search that keeps running out of time rests for a while, so it cannot hold up the game.
/// </summary>
public sealed class Search
{
    readonly List<(Regex Regex, bool Not)> _terms = [];

    /// <summary>Why the search cannot be read, or null.</summary>
    public string? Error { get; }

    const int LimitMs = 50, RestMs = 10_000, MostTerms = 40;
    static readonly TimeSpan Limit = TimeSpan.FromMilliseconds(LimitMs);
    int _late;
    long _restUntil;

    /// <summary>Whether it takes too long to be used now.</summary>
    public bool TooSlow => Environment.TickCount64 < Interlocked.Read(ref _restUntil);

    public Search(string text)
    {
        foreach (var (term, not) in Terms(text))
            try { _terms.Add((new Regex(term, RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant, Limit), not)); }
            catch (ArgumentException e) { Error = $"\"{term}\" is not a valid regex: {e.Message}"; return; }
        if (_terms.Count == 0) Error = "nothing to search for";
        else if (_terms.Count > MostTerms) Error = $"a search can have {MostTerms} words; use another condition for more";
    }

    /// <summary>Whether the text has it; null when the search cannot be read or takes too long.</summary>
    public bool? In(string text, Patience patience)
    {
        if (Error is not null || TooSlow || patience.Over) return null;
        long start = Stopwatch.GetTimestamp();
        try
        {
            bool all = true;
            foreach (var (regex, not) in _terms)
            {
                if (regex.IsMatch(text) == not) { all = false; break; }
                if (Stopwatch.GetElapsedTime(start) > Limit) throw new RegexMatchTimeoutException();
            }
            _late = 0;
            return all;
        }
        catch (RegexMatchTimeoutException)
        {
            // Once can be the computer's fault, twice in a row is the search's.
            patience.Spend();
            if (Interlocked.Increment(ref _late) >= 2) Interlocked.Exchange(ref _restUntil, Environment.TickCount64 + RestMs);
            return null;
        }
    }

    public static List<(string Term, bool Not)> Terms(string text)
    {
        var terms = new List<(string, bool)>();
        var term = new StringBuilder();
        bool quoted = false, not = false, any = false;
        void End()
        {
            if (term.Length > 0) terms.Add((term.ToString(), not));
            term.Clear();
            not = any = false;
        }
        foreach (char c in text)
        {
            if (c == '"') { if (quoted) End(); quoted = !quoted; any = quoted; }
            else if (!quoted && char.IsWhiteSpace(c)) End();
            else if (c == '!' && !any && term.Length == 0)
            {
                not = true;
                any = true;
            }
            else { term.Append(c); any = true; }
        }
        End();
        // "!text" inside the quotes is a negation too, as the game reads it.
        return [.. terms.Select(t => !t.Item2 && t.Item1.Length > 1 && t.Item1[0] == '!' ? (t.Item1[1..], true) : t)];
    }
}

/// <summary>How many searches of one stash may run out of time before the rest are skipped, in ten seconds.</summary>
public sealed class Patience
{
    const int Most = 8, WindowMs = 10_000;
    int _spent;
    long _since;

    public bool Over => Volatile.Read(ref _spent) >= Most && Environment.TickCount64 - Interlocked.Read(ref _since) < WindowMs;

    public void Spend()
    {
        long now = Environment.TickCount64;
        if (now - Interlocked.Read(ref _since) >= WindowMs)
        {
            Interlocked.Exchange(ref _since, now);
            Volatile.Write(ref _spent, 0);
        }
        Interlocked.Increment(ref _spent);
    }
}
