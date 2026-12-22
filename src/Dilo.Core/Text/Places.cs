using System.Text.RegularExpressions;

namespace Dilo.Core.Text;

/// <summary>Where the thing asked for should be looked for.</summary>
public enum PlaceKind
{
    /// <summary>Wherever it's open: an app's window or a browser tab.</summary>
    Any,
    /// <summary>In a browser ("Claude in Chrome", "the Gmail tab", "the Claude website").</summary>
    Web,
    /// <summary>The app itself ("the Claude app", "desktop Claude").</summary>
    App,
}

/// <summary>A browser account (a Chrome profile) and the words that mean it: its name, a nickname, "personal", "work".</summary>
public sealed record AccountName(string Key, IReadOnlyList<string> Says);

/// <summary>
/// What "go to …" named, taken apart: the thing ("claude"), where to look for it, which browser account, and whether
/// "the other one" was asked for. "My personal Gmail" is Gmail, in a browser, in the personal account.
/// </summary>
public sealed record PlaceAsk(string Name, PlaceKind Where = PlaceKind.Any, string? Account = null, bool Other = false);

/// <summary>
/// Tells one place from another when several go by the same name: the Claude app and Claude in a browser tab, Gmail in
/// the work account and Gmail in the personal one.
/// </summary>
public static partial class Places
{
    public static PlaceAsk Parse(string said, IReadOnlyList<AccountName>? accounts = null)
    {
        var t = Spaces().Replace(said.ToLowerInvariant().Replace('’', '\''), " ").Trim().Trim('.', ',', '!', '?');
        t = Article().Replace(t, "");
        var other = false;
        // "The other Claude". "Another window" on its own names nothing: it's left as words (a window may be called that).
        if (OtherOne().Match(t) is { Success: true } o && (o.Groups["a"].Value + o.Groups["b"].Value).Trim() is { Length: > 0 } rest
            && rest is not ("window" or "one" or "tab" or "app" or "screen" or "monitor" or "side"))
        {
            other = true;
            t = Article().Replace(rest, "");
        }

        // The account: by its own words, longest first ("work two" before "work").
        string? account = null;
        foreach (var (key, say) in (accounts ?? []).SelectMany(a => a.Says.Select(s => (a.Key, Say: s.Trim().ToLowerInvariant())))
                     .Where(a => a.Say.Length > 0).OrderByDescending(a => a.Say.Length))
        {
            var w = Regex.Escape(say);
            var whole = Regex.Match(t, $@"^{w}(?:'s)?(?: {Thing})?$");
            if (whole.Success) { account = key; t = ""; break; }
            var after = Regex.Match(t, $@"^(?<n>.+?) (?:in|on|for|from|under|with|using|inside|at|of) (?:my |the |our )?{w}(?:'s)?(?: {Thing})?$");
            if (after.Success) { account = key; t = after.Groups["n"].Value; break; }
            var before = Regex.Match(t, $@"^{w}(?:'s)? (?:(?:{Thing})(?:'s)? )?(?<n>.+)$");
            if (before.Success) { account = key; t = before.Groups["n"].Value; break; }
            var last = Regex.Match(t, $@"^(?<n>.+?) {w}(?: {Thing})?$");
            if (last.Success) { account = key; t = last.Groups["n"].Value; break; }
        }
        t = Article().Replace(t.Trim(), "");
        // Only the account was named ("my work Chrome", "the personal one"): its browser window.
        if (account is not null && JustTheBrowser().IsMatch(t)) t = "";

        var where = account is null ? PlaceKind.Any : PlaceKind.Web;
        if (t.Length > 0)
        {
            if (WebEnd().Match(t) is { Success: true } web && web.Index > 0) { where = PlaceKind.Web; t = t[..web.Index]; }
            else if (WebStart().Match(t) is { Success: true } lead && lead.Length < t.Length) { where = PlaceKind.Web; t = t[lead.Length..]; }
            else if (account is null && AppEnd().Match(t) is { Success: true } app && app.Index > 0) { where = PlaceKind.App; t = t[..app.Index]; }
            else if (account is null && AppStart().Match(t) is { Success: true } desk && desk.Length < t.Length) { where = PlaceKind.App; t = t[desk.Length..]; }
            // "The Claude window", "the Gmail page": the word adds nothing.
            else if (Plain().Match(t) is { Success: true } plain && plain.Index > 0) t = t[..plain.Index];
        }
        return new PlaceAsk(Article().Replace(t.Trim(), ""), where, account, other);
    }

    /// <summary>
    /// How well a browser tab's title answers a name: 0 when the name is the page's own (it stands at the start or
    /// the end of the title, where sites put their name: "Inbox - Gmail", "Claude"), 1 when it's only somewhere in
    /// it (a search for "claude pricing"), -1 when it isn't there.
    /// </summary>
    public static int TabRank(string name, string title)
    {
        var n = Bare(name);
        if (n.Length == 0) return -1;
        var parts = Separators().Split(title).Select(Bare).Where(p => p.Length > 0).ToList();
        if (parts.Count == 0) return -1;
        if (parts[0] == n || parts[^1] == n || parts.Count > 2 && parts[^2] == n && parts[^1].Length <= 12) return 0;
        // "Google Docs" for "docs", "Claude AI" for "claude": the site's name with a word beside it.
        if (parts[^1].Split(' ') is { Length: <= 3 } site && site.Contains(n)) return 0;
        var words = Bare(title).Split(' ');
        var asked = n.Split(' ');
        for (var i = 0; i + asked.Length <= words.Length; i++)
            if (words.Skip(i).Take(asked.Length).SequenceEqual(asked)) return 1;
        return -1;
    }

    /// <summary>The words that mean each browser account: its name, a nickname given in Dilo, and "personal" or "work" where the address makes that plain.</summary>
    /// <param name="profiles">Each account's key, its name in the browser, its e-mail address (may be empty) and its nickname (may be empty).</param>
    public static IReadOnlyList<AccountName> Accounts(IReadOnlyList<(string Key, string Name, string Email, string Nick)> profiles)
    {
        static bool Home(string email) => HomeMail().IsMatch(email);
        var home = profiles.Where(p => p.Email.Length > 0 && Home(p.Email)).ToList();
        var work = profiles.Where(p => p.Email.Length > 0 && !Home(p.Email)).ToList();
        var taken = profiles.SelectMany(p => Nicks(p.Nick)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var list = new List<AccountName>();
        foreach (var p in profiles)
        {
            var says = new List<string>(Nicks(p.Nick));
            if (Bare(p.Name) is { Length: > 1 } name) says.Add(name);
            // "Personal" and "work" only where one account is plainly that, and the person hasn't given the word to another.
            if (home.Count == 1 && home[0].Key == p.Key) says.AddRange(new[] { "personal", "private" }.Where(w => !taken.Contains(w)));
            if (work.Count == 1 && work[0].Key == p.Key) says.AddRange(new[] { "work", "business", "company" }.Where(w => !taken.Contains(w)));
            if (p.Email.Split('@') is [var who, var domain])
            {
                // "My Noctera account" for someone@noctera.com.
                if (!Home(p.Email) && Bare(domain.Split('.')[0]) is { Length: > 2 } firm) says.Add(firm);
                if (Bare(who) is { Length: > 2 } mailbox) says.Add(mailbox);
            }
            list.Add(new AccountName(p.Key, says.Select(s => s.ToLowerInvariant()).Distinct().ToList()));
        }
        // A word that would mean two accounts means neither.
        var twice = list.SelectMany(a => a.Says).GroupBy(s => s).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        return list.Select(a => a with { Says = a.Says.Where(s => !twice.Contains(s)).ToList() }).ToList();
    }

    /// <summary>
    /// The browser account a window belongs to, from the id Windows keeps for the window (what gives each account
    /// its own taskbar button): "Chrome" is the first account, "Chrome.UserData.Profile1" the one in "Profile 1".
    /// Null when it names none of them.
    /// </summary>
    public static string? FolderFromAppId(string? appId, IReadOnlyList<string> folders)
    {
        if (string.IsNullOrWhiteSpace(appId)) return null;
        static string Norm(string s) => new(s.Where(char.IsAsciiLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        var parts = appId.Split('.', StringSplitOptions.RemoveEmptyEntries);
        // The browser's own id and nothing more: the account it starts with.
        if (parts.Length == 1) return folders.FirstOrDefault(f => f.Equals("Default", StringComparison.OrdinalIgnoreCase));
        var last = Norm(parts[^1]);
        return folders.FirstOrDefault(f => Norm(f) == last);
    }

    private static IEnumerable<string> Nicks(string nick) => nick.Split(',', ';').Select(Bare).Where(n => n.Length > 0);

    private static string Bare(string s) => Spaces().Replace(NotWords().Replace(s.ToLowerInvariant(), " "), " ").Trim();

    private const string Thing = "(?:google account|google chrome|accounts?|profile|chrome|google|browser|window|one|email|e-mail|mail|user|login|side|edge)";

    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"[^\p{L}\p{N} ]")] private static partial Regex NotWords();
    [GeneratedRegex(@"^(?:(?:the|my|our|a|an|that|this) )+")] private static partial Regex Article();
    [GeneratedRegex(@"^(?<a>)(?:other|second|next|different) (?<b>.+)$|^(?<a>.+?) (?<b>)(?:other one|other window|other tab|other account)$|^(?<a>)(?:other|another) (?:one|window|tab)(?<b>)$")] private static partial Regex OtherOne();
    [GeneratedRegex(@"^(?:" + Thing + @"|tab|chrome window|browser window)?$")] private static partial Regex JustTheBrowser();
    [GeneratedRegex(@" (?:(?:in|on|inside|from|through|using|with|via) (?:the |my |a |google )?(?:chrome|browser|web browser|edge|firefox|brave|web|website|internet|tab|google)(?: tab| window| browser| website)?|website|web site|web page|webpage|site|tab|web app|online|dot com|dot ai|\.com|\.ai)$")] private static partial Regex WebEnd();
    [GeneratedRegex(@"^(?:web|browser|online|chrome's|website) ")] private static partial Regex WebStart();
    [GeneratedRegex(@" (?:app|desktop app|desktop|application|program|windows app|on (?:my |the )?(?:desktop|computer|pc))$")] private static partial Regex AppEnd();
    [GeneratedRegex(@"^(?:desktop|installed) ")] private static partial Regex AppStart();
    [GeneratedRegex(@" (?:window|page|screen)$")] private static partial Regex Plain();
    [GeneratedRegex(@"\s+[-–—|·•:]\s+|\s*[|·•]\s*")] private static partial Regex Separators();
    [GeneratedRegex(@"@(?:gmail|googlemail|outlook|hotmail|live|msn|yahoo|ymail|icloud|me|mac|aol|proton|protonmail|pm|gmx|mail|zoho|fastmail)\.[a-z.]+$", RegexOptions.IgnoreCase)] private static partial Regex HomeMail();
}
