using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Rose;

public enum ClearWhen { Never, Time, Opens, Leave }

/// <summary>When a note clears itself.</summary>
public sealed record ClearRule(ClearWhen When, DateTime Until = default, int Opens = 0)
{
    public static readonly ClearRule Never = new(ClearWhen.Never);
    public static ClearRule At(DateTime t) => new(ClearWhen.Time, t);
    /// <summary>Tonight means once you've gone to bed, not in the middle of the evening.</summary>
    public static ClearRule Tonight(DateTime now) => At(now.Hour < 4 ? now.Date.AddHours(4) : now.Date.AddDays(1).AddHours(4));

    public string Describe(DateTime now) => When switch
    {
        ClearWhen.Leave => "Clears when you leave",
        ClearWhen.Opens => Opens > 1 ? $"{Opens} more opens" : Opens == 1 ? "1 more open" : "Clears when closed",
        ClearWhen.Time when Until <= now.AddHours(1) => "Clears within the hour",
        ClearWhen.Time when Until <= Tonight(now).Until => "Clears tonight",
        ClearWhen.Time when Until <= Tonight(now).Until.AddDays(1) => "Clears tomorrow",
        ClearWhen.Time => $"Clears in {(int)Math.Ceiling((Until - now).TotalDays)} days",
        _ => "Stays",
    };

    public string Write() => When switch
    {
        ClearWhen.Time => Until.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),
        ClearWhen.Opens => $"after {Opens} opens",
        ClearWhen.Leave => "on leaving",
        _ => "never",
    };

    /// <summary>Anything that can't be read means never: a note mustn't vanish because of a typing slip in its file.</summary>
    public static ClearRule Read(string? s)
    {
        if (s == "on leaving") return new(ClearWhen.Leave);
        if (s is not null && Regex.Match(s, @"^after (\d{1,4}) opens$") is { Success: true } m) return new(ClearWhen.Opens, Opens: int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture));
        return DateTime.TryParseExact(s, "yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? At(t) : Never;
    }
}

public sealed class Note
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string Text { get; set; } = "";

    /// <summary>The place it belongs to, as in <see cref="Place.Key"/>, and what that place was called.</summary>
    public string Pin { get; set; } = Here.Everywhere;
    public string PinName { get; set; } = "";
    /// <summary>The program it was pinned in, for its icon.</summary>
    public string App { get; set; } = "";

    public string? Quote { get; set; }
    public string? File { get; set; }
    /// <summary>A picture kept beside the notes.</summary>
    public string? Picture { get; set; }

    /// <summary>Where it came from: a web address, a folder or a program.</summary>
    public string? Source { get; set; }
    public string? SourceName { get; set; }

    public ClearRule Clear { get; set; } = ClearRule.Never;
    public DateTime? Due { get; set; }
    /// <summary>When it was put away. It stays out of the list until <see cref="Due"/>.</summary>
    public DateTime? Hidden { get; set; }
    public bool PutAway => Hidden is not null && Due is not null && Cleared is null;
    public DateTime Created { get; set; } = DateTime.Now;
    public DateTime? Cleared { get; set; }
    /// <summary>Higher is nearer the top. Set once, so notes stay where people have learnt to find them.</summary>
    public long Order { get; set; } = DateTime.UtcNow.Ticks;

    /// <summary>Lines in the file's heading that this version doesn't know. Kept, so nothing is lost by saving.</summary>
    public List<string> Unknown { get; set; } = new();
    public string? Path { get; set; }

    public bool IsEmpty => string.IsNullOrWhiteSpace(Text) && Quote is null && File is null && Picture is null;

    public string Title
    {
        get
        {
            var line = (Text.Trim().Length > 0 ? Text : Quote ?? (File is null ? null : System.IO.Path.GetFileName(File)) ?? (Picture is null ? "New note" : "Picture")).Trim().ReplaceLineEndings("\n").Split('\n')[0].Trim();
            return line.Length > 120 ? line[..120] : line;
        }
    }

    public string? Second
    {
        get
        {
            var lines = Text.ReplaceLineEndings("\n").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            return lines.Count > 1 ? lines[1] : lines.Count == 1 ? Quote ?? (File is null ? null : System.IO.Path.GetFileName(File)) : null;
        }
    }

    // The file: a short heading, then the words exactly as typed

    public string Write()
    {
        var sb = new StringBuilder("---\n");
        void Line(string key, string? value) { if (!string.IsNullOrEmpty(value)) sb.Append(key).Append(": ").Append(value).Append('\n'); }
        static string? Text1(string? s) => s is null ? null : JsonSerializer.Serialize(s, Plain);
        Line("id", Id);
        Line("pin", Text1(Pin));
        Line("place", Text1(PinName));
        Line("app", Text1(App.Length > 0 ? App : null));
        Line("clear", Clear.Write());
        Line("due", Due?.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture));
        Line("hidden", Hidden?.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture));
        Line("quote", Text1(Quote));
        Line("file", Text1(File));
        Line("picture", Text1(Picture));
        Line("source", Text1(Source));
        Line("source-name", Text1(SourceName));
        Line("created", Created.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture));
        Line("cleared", Cleared?.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture));
        Line("order", Order.ToString(CultureInfo.InvariantCulture));
        foreach (var u in Unknown) sb.Append(u).Append('\n');
        return sb.Append("---\n").Append(Text).ToString();
    }

    private static readonly JsonSerializerOptions Plain = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Reads a note's file. A plain text file with no heading is a note that shows everywhere.</summary>
    public static Note Read(string s, DateTime written)
    {
        var n = new Note { Created = written, Order = written.ToUniversalTime().Ticks };
        s = s.TrimStart('﻿');
        var m = Regex.Match(s, @"\A---\r?\n(.*?)^---(\r?\n|\z)", RegexOptions.Singleline | RegexOptions.Multiline);
        if (!m.Success) { n.Text = s; return n; }
        n.Text = s[m.Length..];
        foreach (var line in m.Groups[1].Value.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var at = line.IndexOf(':');
            var (key, value) = at > 0 ? (line[..at].Trim(), line[(at + 1)..].Trim()) : (line, "");
            string? Str() { if (!value.StartsWith('"')) return value; try { return JsonSerializer.Deserialize<string>(value); } catch (JsonException) { return value; } }
            DateTime? Time() => DateTime.TryParseExact(value, "yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null;
            switch (key)
            {
                case "id": if (Regex.IsMatch(value, @"^[\w-]{1,40}$")) n.Id = value; break;
                case "pin": n.Pin = Str() is { Length: > 0 } p ? p : Here.Everywhere; break;
                case "place": n.PinName = Str() ?? ""; break;
                case "app": n.App = Str() ?? ""; break;
                case "clear": n.Clear = ClearRule.Read(value); break;
                case "due": n.Due = Time(); break;
                case "hidden": n.Hidden = Time(); break;
                case "quote": n.Quote = Str(); break;
                case "file": n.File = Str(); break;
                case "picture": n.Picture = Str(); break;
                case "source": n.Source = Str(); break;
                case "source-name": n.SourceName = Str(); break;
                case "created": n.Created = Time() ?? n.Created; break;
                case "cleared": n.Cleared = Time(); break;
                case "order": if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var o)) n.Order = o; break;
                default: n.Unknown.Add(line); break;
            }
        }
        return n;
    }
}

/// <summary>How old notes are, and when ones that were put away come back.</summary>
public static class Later
{
    public static string Age(DateTime since, DateTime now)
    {
        var days = (now.Date - since.Date).Days;
        static string Of(int n, string what) => $"{n} {what}{(n == 1 ? "" : "s")} old";
        return days <= 0 ? "New today" : days < 14 ? Of(days, "day") : days < 60 ? Of(days / 7, "week") : days < 730 ? Of((int)(days / 30.44), "month") : Of((int)(days / 365.25), "year");
    }

    public static string Back(DateTime due, DateTime now)
    {
        var time = due.ToString("HH:mm", CultureInfo.InvariantCulture);
        var days = (due.Date - now.Date).Days;
        return due <= now ? "Back now" : days == 0 ? $"Back at {time}" : days == 1 ? $"Back tomorrow {time}" : days < 7 ? $"Back {due:dddd} {time}" : $"Back {due:d MMMM}" + (due.Year == now.Year || days < 300 ? "" : due.ToString(" yyyy", CultureInfo.InvariantCulture));
    }

    /// <summary>The times worth offering. Ones that have gone, or are nearly here, aren't.</summary>
    public static IEnumerable<(string Name, DateTime When)> Times(DateTime now)
    {
        var today = now.Date;
        if (now.Hour < 17) yield return ("This evening", today.AddHours(18));
        else if (now.Hour < 21) yield return ("In an hour", now.AddHours(1));
        yield return ("Tomorrow morning", today.AddDays(1).AddHours(9));
        var saturday = today.AddDays(((int)DayOfWeek.Saturday - (int)today.DayOfWeek + 7) % 7);
        if (saturday > today.AddDays(1)) yield return ("At the weekend", saturday.AddHours(10));
        var monday = today.AddDays(((int)DayOfWeek.Monday - (int)today.DayOfWeek + 6) % 7 + 1);
        if (monday > today.AddDays(1)) yield return ("Next Monday", monday.AddHours(9));
        yield return ("In a month", today.AddMonths(1).AddHours(9));
        yield return ("In a year", today.AddYears(1).AddHours(9));
    }
}

/// <summary>Things worked out from what's typed in a note.</summary>
public static class Lines
{
    /// <summary>The answers to any sums, one for each line that has one. Words in a line are ignored: "rent 940 + bills 120" is 1,060.</summary>
    public static IEnumerable<string> Sums(string text)
    {
        foreach (var line in text.ReplaceLineEndings("\n").Split('\n').Take(200))
        {
            if (line.Length > 200 || !Regex.IsMatch(line, @"\d")) continue;
            // A letter touching a number is part of a name, a time or a unit, such as 3pm or B12.
            if (Regex.IsMatch(line, @"\d[\p{L}:]|\p{L}\d")) continue;
            var sum = Regex.Replace(line, @"[\p{L}'’]+", " ").Trim(' ', '.', ',', '!', '?', ':');
            if (Understand.Look(sum) is { Kind: FindKind.Answer } f && f.Label.StartsWith("= ")) yield return f.Label;
        }
    }

    /// <summary>The next time mentioned, such as "call Sam 3pm", "at 15:30" or "tomorrow 9am".</summary>
    public static DateTime? Due(string text, DateTime now)
    {
        DateTime? first = null;
        foreach (Match m in Regex.Matches(text, @"(?<!\p{L})(?:(?<d>today|tonight|tomorrow)\s+)?(?:at\s+)?(?<![\d:.])(?:(?<h>1[0-2]|0?[1-9])(?:[:.](?<m>[0-5]\d))?\s?(?<p>am|pm)\b|(?<=\bat\s+)(?<h>[01]?\d|2[0-3]):(?<m>[0-5]\d)(?![\d:]))(?:\s+(?<d>today|tonight|tomorrow)\b)?", RegexOptions.IgnoreCase))
        {
            var h = int.Parse(m.Groups["h"].Value, CultureInfo.InvariantCulture);
            if (m.Groups["p"].Success) h = h % 12 + (m.Groups["p"].Value.Equals("pm", StringComparison.OrdinalIgnoreCase) ? 12 : 0);
            var t = now.Date.AddHours(h).AddMinutes(m.Groups["m"].Success ? int.Parse(m.Groups["m"].Value, CultureInfo.InvariantCulture) : 0);
            var day = m.Groups["d"].Value.ToLowerInvariant();
            if (day == "tomorrow" || (day == "" && t <= now)) t = t.AddDays(1);
            if (t > now && (first is null || t < first)) first = t;
        }
        return first;
    }
}
