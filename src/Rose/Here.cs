using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Rose;

/// <summary>One place a note can belong to. The key is what's saved in the note.</summary>
public sealed record Place(string Key, string Label, string Name);

/// <summary>
/// Where the person is: the app in front and, when it can be told, the page, file or folder open in it.
/// Places go from the most exact to the least.
/// </summary>
public sealed record Here(string Program, string ProgramPath, string AppName, string? Url = null, string? File = null, string? Folder = null, string? Title = null)
{
    public const string Everywhere = "all";
    public static readonly Here Nowhere = new("", "", "");
    /// <summary>Nothing to say yet, but worth asking again in a moment.</summary>
    public static readonly Here Waking = new("", "", "");
    /// <summary>Only the app is known, because it was too busy to say more. Worth asking again too.</summary>
    public bool Guess { get; init; }
    public bool AskAgain => Guess || ReferenceEquals(this, Waking);

    /// <summary>Worked out from the rest each time, so a changed copy can't keep the places of the one it came from.</summary>
    public IReadOnlyList<Place> Places => Work(Program, AppName, Url, File, Folder, Title).ToList();
    public string Name => Places.Count > 0 ? Places[0].Name : "Everywhere";
    public bool Has(string key) => Places.Any(p => p.Key == key);
    public string? Host => Url is null ? null : Links.HostOf(Url);

    private static IEnumerable<Place> Work(string program, string app, string? url, string? file, string? folder, string? title)
    {
        if (program.Length == 0) yield break;
        if (url is not null)
        {
            var host = Links.HostOf(url);
            yield return new("page:" + Links.KeyOf(url), "This page", string.IsNullOrWhiteSpace(title) ? host : title);
            yield return new("site:" + host, "The whole site", host);
            yield break; // "all of Chrome" would be the whole web
        }
        if (file is not null) yield return new($"file:{program.ToLowerInvariant()}|{file.ToLowerInvariant()}", "This file", file);
        if (folder is not null) yield return new("folder:" + folder.ToLowerInvariant(), "This folder", Path.GetFileName(folder.TrimEnd('\\')) is { Length: > 0 } n ? n : folder);
        yield return new("app:" + program.ToLowerInvariant(), "The whole app", app);
    }

    /// <summary>What to call a place a note was pinned to, when the person is somewhere else.</summary>
    public static string NameOf(string key)
    {
        if (key == Everywhere) return "Everywhere";
        var rest = key[(key.IndexOf(':') + 1)..];
        return key.Split(':')[0] switch
        {
            "file" => rest[(rest.IndexOf('|') + 1)..],
            "folder" => Path.GetFileName(rest.TrimEnd('\\')) is { Length: > 0 } n ? n : rest,
            _ => rest,
        };
    }
}

public static class Links
{
    private static readonly Regex Tracking = new(@"^(utm_\w+|fbclid|gclid|gbraid|wbraid|msclkid|mc_[ce]id|igshid|si|ref_src|_ga)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Reads what a browser's address bar shows. Null for a search being typed, a blank tab or the browser's own pages.</summary>
    public static string? FromAddressBar(string? shown)
    {
        var s = shown?.Trim() ?? "";
        if (s.Length is 0 or > 4000 || s.Any(char.IsWhiteSpace)) return null;
        if (!s.Contains("://"))
        {
            if (Regex.IsMatch(s, @"^[a-z][a-z0-9+.-]*:(?!\d)", RegexOptions.IgnoreCase)) return null; // about:blank and the like
            s = (Regex.IsMatch(s, @"^(localhost|127\.|\[::1\])", RegexOptions.IgnoreCase) ? "http://" : "https://") + s;
        }
        if (!Uri.TryCreate(s, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) return null;
        return u.Host.Contains('.') || u.Host is "localhost" || u.HostNameType == UriHostNameType.IPv6 ? u.AbsoluteUri : null;
    }

    public static string HostOf(string url)
    {
        var u = new Uri(url);
        var host = u.IdnHost.ToLowerInvariant();
        if (host.StartsWith("www.")) host = host[4..];
        return u.IsDefaultPort ? host : $"{host}:{u.Port}";
    }

    /// <summary>The same page, however it was reached: no "www", no place on the page, no tracking tags.</summary>
    public static string KeyOf(string url)
    {
        var u = new Uri(url);
        var query = u.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries).Where(p => !Tracking.IsMatch(p.Split('=')[0])).ToList();
        var path = u.AbsolutePath.TrimEnd('/');
        return HostOf(url) + path + (query.Count > 0 ? "?" + string.Join("&", query) : "");
    }

    /// <summary>A link that opens the page at a quote and marks it. Chrome and Edge understand it; others just open the page.</summary>
    public static string ToQuote(string url, string? quote)
    {
        var u = new Uri(url).GetLeftPart(UriPartial.Query);
        var q = Regex.Replace(quote ?? "", @"\s+", " ").Trim();
        if (q.Length < 3) return url;
        static string Safe(string s) => Uri.EscapeDataString(s).Replace("-", "%2D");
        var words = q.Split(' ');
        // A long quote is found by its first and last few words, which also copes with it crossing paragraphs.
        return u + "#:~:text=" + (words.Length <= 10 ? Safe(q) : Safe(string.Join(" ", words[..5])) + "," + Safe(string.Join(" ", words[^5..])));
    }
}

public static class Titles
{
    private static readonly Dictionary<string, string> Office = new(StringComparer.OrdinalIgnoreCase) { ["EXCEL"] = "Excel", ["WINWORD"] = "Word", ["POWERPNT"] = "PowerPoint" };

    public static bool IsOffice(string program) => Office.ContainsKey(program);

    /// <summary>The file in an Office window's title, such as "Moving budget.xlsx  -  Saved - Excel". Null for one that's never been saved.</summary>
    public static string? FileIn(string program, string title)
    {
        if (!Office.TryGetValue(program, out var app)) return null;
        var m = Regex.Match(title, $@"^(.+?)\s+[-–]\s+{app}(\s.*)?$");
        if (!m.Success) return null;
        var name = m.Groups[1].Value;
        for (var before = ""; before != name;)
        {
            before = name;
            name = Regex.Replace(name, @"\s+([-–•]\s+)?(\[?(Read-Only|Compatibility Mode|Protected View|Group|Repaired|Last Modified.*|Saved.*|Saving.*|AutoSaved|AutoRecovered|Upload.*)\]?)$", "", RegexOptions.IgnoreCase).TrimEnd(' ', '-', '–', '•');
        }
        return name.Length == 0 || Regex.IsMatch(name, @"^(Book|Document|Presentation)\d+$") ? null : name;
    }

    /// <summary>A page's title without the browser's name and tab count at the end.</summary>
    public static string PageIn(string title)
    {
        var t = Regex.Replace(title, @"\s+[-–—]\s+(Google Chrome|Chromium|Mozilla Firefox|Firefox|Zen Browser|Little Zen|Zen|LibreWolf|Waterfox|Floorp|Brave|Vivaldi|Opera|(\S.*\s[-–—]\s)?Microsoft\W+Edge)$", "");
        return Regex.Replace(t, @"\s+and \d+ more pages?$", "").Trim('​', ' ');
    }

    /// <summary>Private windows are never looked into.</summary>
    public static bool IsPrivate(string title, string? accessibleName) =>
        // The browser adds the word in brackets to the title, in whatever language it's in.
        title.Length > 0 && accessibleName is not null && accessibleName.StartsWith(title, StringComparison.Ordinal) && Regex.IsMatch(accessibleName[title.Length..], @"^\s*[(（].+[)）]\s*$")
        || Regex.IsMatch(title + "\n" + accessibleName, @"\((Incognito|InPrivate|Private)\)|\bInPrivate\b|Private Browsing|\(Private\)", RegexOptions.IgnoreCase);
}
