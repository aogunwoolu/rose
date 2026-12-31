using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Pickle;

public enum FindKind { Answer, Colour, Link, Email, Path }

/// <summary>Something worth offering about the selected text. Value is what gets copied or opened.</summary>
public sealed record Find(FindKind Kind, string Label, string Value);

/// <summary>Works out what the selected text is, on this PC. Says nothing when it isn't sure.</summary>
public static class Understand
{
    private static readonly CultureInfo Plain = CultureInfo.InvariantCulture;

    public static Find? Look(string text)
    {
        var s = text.Trim();
        if (s.Length is 0 or > 20_000 || IsSecret(s)) return null;
        return Link(s) ?? Email(s) ?? Colour(s) ?? FilePath(s) ?? Units(s) ?? Sum(s) ?? Total(s);
    }

    private static Find? Link(string s)
    {
        if (s.Length > 2000 || Regex.IsMatch(s, @"\s")) return null;
        var url = Regex.IsMatch(s, @"^https?://", RegexOptions.IgnoreCase) ? s
            : Regex.IsMatch(s, @"^(www\.[\w-]+(\.[\w-]+)+|[\w-]+(\.[\w-]+)*\.(com|org|net|io|dev|app|co\.uk|org\.uk|gov\.uk|ac\.uk|uk))(/\S*)?$", RegexOptions.IgnoreCase) ? "https://" + s : null;
        return url is not null && Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" && url is not null
            ? new Find(FindKind.Link, "Open link", url) : null;
    }

    private static Find? Email(string s) =>
        Regex.IsMatch(s, @"^[\w.+'-]{1,64}@[\w-]+(\.[\w-]+)+$") ? new Find(FindKind.Email, "Write email", "mailto:" + s) : null;

    private static Find? Colour(string s)
    {
        var hex = Regex.Match(s, "^#([0-9a-f]{3}|[0-9a-f]{6})$", RegexOptions.IgnoreCase);
        if (hex.Success)
        {
            var h = hex.Groups[1].Value;
            if (h.Length == 3) h = string.Concat(h.Select(c => $"{c}{c}"));
            var v = Convert.ToInt32(h, 16);
            var rgb = $"rgb({v >> 16}, {v >> 8 & 255}, {v & 255})";
            return new Find(FindKind.Colour, rgb, rgb);
        }
        var m = Regex.Match(s, @"^rgb\(\s*(\d{1,3})\s*,\s*(\d{1,3})\s*,\s*(\d{1,3})\s*\)$", RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        var c = Enumerable.Range(1, 3).Select(i => int.Parse(m.Groups[i].Value, Plain)).ToArray();
        if (c.Any(x => x > 255)) return null;
        var back = $"#{c[0]:X2}{c[1]:X2}{c[2]:X2}";
        return new Find(FindKind.Colour, back, back);
    }

    private static Find? FilePath(string s)
    {
        var p = s.Trim('"');
        // Drive letters only: looking at \\server\share would tell that server who you are.
        if (p.Length > 260 || !Regex.IsMatch(p, @"^[A-Za-z]:\\[^<>""|?*\r\n]*$")) return null;
        try { return File.Exists(p) || Directory.Exists(p) ? new Find(FindKind.Path, "Show in folder", p) : null; }
        catch { return null; }
    }

    // Units

    private static readonly (string Names, string To, Func<double, double> Convert)[] UnitTable =
    {
        ("mi|mile|miles", "km", v => v * 1.609344), ("km|kilometre|kilometres|kilometer|kilometers", "miles", v => v / 1.609344),
        ("ft|foot|feet", "m", v => v * 0.3048), ("m|metre|metres|meter|meters", "ft", v => v / 0.3048),
        ("in|inch|inches|\"", "cm", v => v * 2.54), ("cm|centimetre|centimetres|centimeter|centimeters", "in", v => v / 2.54),
        ("lb|lbs|pound|pounds", "kg", v => v * 0.45359237), ("kg|kgs|kilo|kilos|kilogram|kilograms", "lb", v => v / 0.45359237),
        ("st|stone", "kg", v => v * 6.35029318), ("oz|ounce|ounces", "g", v => v * 28.349523125), ("g|gram|grams", "oz", v => v / 28.349523125),
        ("mph", "km/h", v => v * 1.609344), ("km/h|kph|kmh", "mph", v => v / 1.609344),
        ("°f|f|fahrenheit", "°C", v => (v - 32) / 1.8), ("°c|c|celsius", "°F", v => v * 1.8 + 32),
    };

    private static Find? Units(string s)
    {
        var m = Regex.Match(s, @"^(-?[\d,]*\.?\d+)\s*([a-z/°""]+)$", RegexOptions.IgnoreCase);
        if (!m.Success || Number(m.Groups[1].Value.TrimStart('-')) is not { } n) return null;
        var unit = m.Groups[2].Value;
        // A bare "5M" is usually five million and "3G" a phone signal, so single capitals only count for temperature.
        if (unit is "M" or "G") return null;
        foreach (var (names, to, convert) in UnitTable)
        {
            if (!names.Split('|').Contains(unit.ToLowerInvariant())) continue;
            var v = convert((double)(s[0] == '-' ? -n : n));
            var shown = Math.Round(v, Math.Abs(v) >= 100 ? 0 : Math.Abs(v) >= 10 ? 1 : 2).ToString("#,0.##", Plain) + " " + to;
            return new Find(FindKind.Answer, shown, shown);
        }
        return null;
    }

    // Numbers

    private const string NumberPattern = @"(?:\d{1,3}(?:,\d{3})+|\d+)(?:\.\d+)?";

    /// <summary>Reads 1,234.56. Anything unclear, such as 3,50, isn't read at all: a wrong total is worse than none.</summary>
    private static decimal? Number(string s) =>
        Regex.IsMatch(s, $"^{NumberPattern}$") && decimal.TryParse(s, NumberStyles.AllowThousands | NumberStyles.AllowDecimalPoint, Plain, out var v) ? v : null;

    private static string Show(decimal v, string money)
    {
        var places = money.Length > 0 ? "#,0.00" : "#,0.##########";
        return (v < 0 ? "-" : "") + money + Math.Abs(money.Length > 0 ? Math.Round(v, 2, MidpointRounding.AwayFromZero) : Math.Round(v, 10)).ToString(places, Plain);
    }

    /// <summary>A sum written out, such as (12 + 8) * 1.2.</summary>
    private static Find? Sum(string s)
    {
        var e = s.TrimEnd('=', ' ');
        if (e.Length > 200 || !Regex.IsMatch(e, @"^[\d\s.,()+\-*/×÷x^%£$€−]+$") || !Regex.IsMatch(e, @"\d")) return null;
        // 2026-12-31, 31/12 and 10-20 are dates and ranges. With spaces around it, or beside another sign, it's a sum.
        if (!Regex.IsMatch(e, @"[+*×÷x^]|\d\s+[-−/]\s+[\d(£$€]|[()].*[-−/]|[-−/].*[()]")) return null;
        if (Regex.IsMatch(e, @"^\+|\(0\)")) return null; // a phone number
        var signs = Regex.Matches(e, "[£$€]").Select(m => m.Value).Distinct().ToList();
        if (signs.Count > 1) return null;
        try
        {
            var p = new Parser(Regex.Replace(e, "[£$€]", ""));
            var v = p.Read();
            return new Find(FindKind.Answer, "= " + Show(v, signs.FirstOrDefault() ?? ""), Show(v, signs.FirstOrDefault() ?? ""));
        }
        catch (Exception ex) when (ex is FormatException or DivideByZeroException or OverflowException) { return null; }
    }

    private sealed class Parser(string text)
    {
        private readonly List<string> _t = Tokens(text);
        private int _i;

        private static List<string> Tokens(string s)
        {
            var list = new List<string>();
            for (var i = 0; i < s.Length;)
            {
                if (char.IsWhiteSpace(s[i])) { i++; continue; }
                var m = Regex.Match(s[i..], $"^{NumberPattern}(?![\\d,.])");
                if (m.Success) { list.Add(m.Value); i += m.Length; continue; }
                var c = s[i++];
                list.Add(c switch { '×' or 'x' => "*", '÷' => "/", '−' => "-", '+' or '-' or '*' or '/' or '^' or '%' or '(' or ')' => c.ToString(), _ => throw new FormatException() });
            }
            return list;
        }

        private string? Next => _i < _t.Count ? _t[_i] : null;

        public decimal Read() { var v = Add(); if (Next is not null) throw new FormatException(); return v; }

        private decimal Add()
        {
            var v = Multiply();
            while (Next is "+" or "-")
            {
                var plus = _t[_i++] == "+";
                var r = Multiply(out var percent);
                if (percent) r *= v; // 50 + 20% is 60, as on a calculator
                v = plus ? v + r : v - r;
            }
            return v;
        }

        private decimal Multiply() => Multiply(out _);

        private decimal Multiply(out bool percent)
        {
            var v = Unary(out percent);
            while (Next is "*" or "/") { var times = _t[_i++] == "*"; var r = Unary(out _); v = times ? v * r : v / r; percent = false; }
            return v;
        }

        private decimal Unary(out bool percent)
        {
            if (Next == "-") { _i++; return -Unary(out percent); }
            var v = Atom(out percent);
            if (Next != "^") return v;
            _i++;
            var power = Unary(out _);
            var r = Math.Pow((double)v, (double)power);
            return double.IsFinite(r) ? (decimal)r : throw new OverflowException();
        }

        private decimal Atom(out bool percent)
        {
            percent = false;
            decimal v;
            if (Next == "(") { _i++; v = Add(); if (Next != ")") throw new FormatException(); _i++; }
            else { v = Next is { } n && Number(n) is { } d ? d : throw new FormatException(); _i++; }
            if (Next == "%") { _i++; v /= 100; percent = true; }
            return v;
        }
    }

    /// <summary>Adds up a list with exactly one number on every line, such as a bill.</summary>
    private static Find? Total(string s)
    {
        var lines = s.ReplaceLineEndings("\n").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        if (lines.Count < 2) return null;
        decimal sum = 0;
        var money = new HashSet<string>();
        foreach (var line in lines)
        {
            if (Regex.IsMatch(line, @"^\d+[.)]\s")) return null; // a numbered list
            var found = Regex.Matches(line, @"(?<![\w.,/:])(-?)([£$€]?)(-?)(\d[\d.,/:-]*)(?![\w%])");
            if (found.Count != 1 || Regex.Matches(line, @"\d+").Count != Regex.Matches(found[0].Value, @"\d+").Count) return null;
            var g = found[0].Groups;
            var digits = g[4].Value.TrimEnd('.', ',', ':', '-');
            if (digits.Length > 1 && digits[0] == '0' && digits[1] != '.') return null; // a phone or account number
            if (Number(digits) is not { } n) return null;
            sum += g[1].Length + g[3].Length > 0 ? -n : n;
            money.Add(g[2].Value);
        }
        if (money.Count > 1) return null;
        var shown = Show(sum, money.First());
        return new Find(FindKind.Answer, "Total " + shown, shown);
    }

    // Secrets

    /// <summary>Keys, tokens and card numbers. Never offered to a search engine.</summary>
    public static bool IsSecret(string s)
    {
        s = s.Trim();
        if (s.Contains("PRIVATE KEY-----")) return true;
        if (Regex.IsMatch(s, @"\b(sk-[\w-]{16,}|gh[pousr]_\w{20,}|github_pat_\w{20,}|AKIA[0-9A-Z]{16}|xox[abprs]-[\w-]{10,}|AIza[\w-]{30,}|eyJ[\w-]{10,}\.[\w-]{10,}\.[\w-]*|[sr]k_live_\w{10,})")) return true;
        return Regex.Matches(s, @"(?<!\d)\d(?:[ -]?\d){12,18}(?!\d)").Any(m => PassesCardCheck(m.Value));
    }

    private static bool PassesCardCheck(string s)
    {
        var digits = s.Where(char.IsDigit).Select(c => c - '0').Reverse().ToArray();
        return digits.Select((d, i) => i % 2 == 0 ? d : d * 2 > 9 ? d * 2 - 9 : d * 2).Sum() % 10 == 0;
    }
}
