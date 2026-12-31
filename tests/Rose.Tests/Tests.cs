using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Rose.Tests;

internal static class Apart
{
    /// <summary>Keeps anything the tests log out of the real app's folder.</summary>
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void Start() => Environment.SetEnvironmentVariable("ROSE_DATA", Path.Combine(Path.GetTempPath(), "rose-tests", "app"));
}

public class LinkTests
{
    [Theory]
    [InlineData("example.com/a", "https://example.com/a")]
    [InlineData("https://www.example.com", "https://www.example.com/")]
    [InlineData("localhost:3000/x", "http://localhost:3000/x")]
    [InlineData("192.168.1.33:8006", "https://192.168.1.33:8006/")]
    [InlineData("how to rose", null)]
    [InlineData("rose", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    [InlineData("chrome://settings", null)]
    [InlineData("about:blank", null)]
    [InlineData("file:///C:/secret.txt", null)]
    [InlineData("javascript:alert(1)", null)]
    public void Reads_the_address_bar(string? shown, string? url) => Assert.Equal(url, Links.FromAddressBar(shown));

    [Theory]
    [InlineData("https://www.example.com/a/?utm_source=x&id=5#part", "example.com/a?id=5")]
    [InlineData("http://example.com/a", "example.com/a")]
    [InlineData("https://example.com/", "example.com")]
    [InlineData("https://youtube.com/watch?v=abc&si=zzz", "youtube.com/watch?v=abc")]
    [InlineData("https://example.com:8443/A", "example.com:8443/A")]
    public void One_page_has_one_key(string url, string key) => Assert.Equal(key, Links.KeyOf(url));

    [Fact]
    public void Links_to_a_quote()
    {
        Assert.Equal("https://example.com/a?b=1#:~:text=The%20legs%20come%20off", Links.ToQuote("https://example.com/a?b=1#old", "The legs\n come off"));
        Assert.Equal("https://example.com/#:~:text=one%20two%20three%20four%20five,eight%20nine%20ten%20eleven%20twelve", Links.ToQuote("https://example.com/", "one two three four five six seven eight nine ten eleven twelve"));
        Assert.Contains("well%2Dmade", Links.ToQuote("https://example.com/", "well-made")); // a bare dash means something else there
        Assert.Equal("https://example.com/", Links.ToQuote("https://example.com/", null));
    }
}

public class TitleTests
{
    [Theory]
    [InlineData("EXCEL", "Moving budget.xlsx - Excel", "Moving budget.xlsx")]
    [InlineData("EXCEL", "Moving budget - v2.xlsx  -  Saved - Excel", "Moving budget - v2.xlsx")]
    [InlineData("EXCEL", "Budget.xlsx  -  Read-Only - Excel", "Budget.xlsx")]
    [InlineData("WINWORD", "Letter.docx  -  Compatibility Mode - Word", "Letter.docx")]
    [InlineData("WINWORD", "Letter - Word", "Letter")]
    [InlineData("WINWORD", "Letter.docx • Saved to this PC - Word", "Letter.docx")]
    [InlineData("EXCEL", "Book1 - Excel", null)]
    [InlineData("WINWORD", "Document3 - Word", null)]
    [InlineData("EXCEL", "Excel", null)]
    [InlineData("notepad", "a.txt - Notepad", null)]
    public void Finds_the_file(string program, string title, string? file) => Assert.Equal(file, Titles.FileIn(program, title));

    [Theory]
    [InlineData("Oak table - Google Chrome", "Oak table")]
    [InlineData("Oak table - Personal - Microsoft\u200B Edge", "Oak table")]
    [InlineData("Oak table and 3 more pages - Personal - Microsoft\u200B Edge", "Oak table")]
    [InlineData("Tables - Oak - Google Chrome", "Tables - Oak")]
    [InlineData("Oak table — Zen Browser", "Oak table")]
    [InlineData("Oak table — Mozilla Firefox", "Oak table")]
    public void Finds_the_page(string title, string page) => Assert.Equal(page, Titles.PageIn(title));

    [Theory]
    [InlineData("Page - Google Chrome", "Page - Google Chrome (Incognito)", true)]
    [InlineData("Page - Google Chrome", "Page - Google Chrome (Guest)", true)]
    [InlineData("Page - Google Chrome", "Page - Google Chrome (Inkognito)", true)]
    [InlineData("Page - [InPrivate] - Microsoft Edge", "", true)]
    [InlineData("Page — Zen Browser Private Browsing", "", true)]
    [InlineData("Page - Google Chrome", "Page - Google Chrome", false)]
    [InlineData("Page - Google Chrome", "Page - Google Chrome - Work", false)]
    [InlineData("Prices (2026) - Google Chrome", "Prices (2026) - Google Chrome", false)]
    [InlineData("", "(Something)", false)]
    public void Knows_a_private_window(string title, string name, bool hidden) => Assert.Equal(hidden, Titles.IsPrivate(title, name));
}

public class HereTests
{
    [Fact]
    public void Places_go_from_exact_to_wide()
    {
        var web = new Here("chrome", @"C:\chrome.exe", "Google Chrome", Url: "https://www.example.com/a?x=1", Title: "A page");
        Assert.Equal(new[] { "page:example.com/a?x=1", "site:example.com" }, web.Places.Select(p => p.Key));
        Assert.Equal("A page", web.Name);
        var file = new Here("EXCEL", "", "Microsoft Excel", File: "Budget.xlsx");
        Assert.Equal(new[] { "file:excel|budget.xlsx", "app:excel" }, file.Places.Select(p => p.Key));
        Assert.Equal("budget.xlsx", Here.NameOf("file:excel|budget.xlsx"));
        Assert.Equal("file:winword|letter.docx", (new Here("WINWORD", "", "Word") with { File = "Letter.docx" }).Places[0].Key); // as the finder makes it
        Assert.Empty(Here.Nowhere.Places);
        Assert.Equal("Everywhere", Here.Nowhere.Name);
    }
}

public class NoteTests
{
    [Fact]
    public void Survives_being_saved_and_read()
    {
        var n = new Note { Text = "Will it fit?\r\n---\nid: not a heading\n  spaces kept  ", Pin = "page:example.com/a", PinName = "Oak: \"table\"\nline", App = @"C:\x\chrome.exe", Quote = "a\nb — “c”", File = @"C:\a b\c.pdf", Source = "https://example.com/a", SourceName = "Oak", Clear = new(ClearWhen.Opens, Opens: 3), Due = new DateTime(2027, 1, 2, 15, 0, 0), Order = 42 };
        n.Unknown.Add("colour: blue");
        var r = Note.Read(n.Write(), DateTime.Now);
        Assert.Equal((n.Id, n.Text, n.Pin, n.PinName, n.App, n.Quote, n.File, n.Source, n.SourceName, n.Clear, n.Due, n.Order), (r.Id, r.Text, r.Pin, r.PinName, r.App, r.Quote, r.File, r.Source, r.SourceName, r.Clear, r.Due, r.Order));
        Assert.Equal("colour: blue", Assert.Single(r.Unknown));
        Assert.Equal(n.Write(), r.Write());
    }

    [Theory]
    [InlineData("just words")]
    [InlineData("---\nno end to this")]
    [InlineData("")]
    public void A_plain_file_is_a_note_too(string s) { var n = Note.Read(s, DateTime.Now); Assert.Equal(s, n.Text); Assert.Equal(Here.Everywhere, n.Pin); }

    [Theory]
    [InlineData("tomorrow")] [InlineData("after x opens")] [InlineData("")] [InlineData(null)] [InlineData("2027-13-45T00:00:00")]
    public void A_damaged_rule_never_clears_anything(string? s) => Assert.Equal(ClearRule.Never, ClearRule.Read(s));

    [Fact]
    public void Says_when_it_goes()
    {
        var now = new DateTime(2026, 12, 31, 14, 0, 0);
        Assert.Equal("Clears tonight", ClearRule.Tonight(now).Describe(now));
        Assert.Equal("Clears within the hour", ClearRule.At(now.AddMinutes(50)).Describe(now));
        Assert.Equal("Clears tomorrow", ClearRule.At(now.AddDays(1)).Describe(now));
        Assert.Equal("Clears in 7 days", ClearRule.At(now.AddDays(7)).Describe(now));
        Assert.Equal(new DateTime(2027, 1, 1, 4, 0, 0), ClearRule.Tonight(new DateTime(2027, 1, 1, 1, 0, 0)).Until);
    }

    [Theory]
    [InlineData("rent 940 + bills 120", "= 1,060")]
    [InlineData("(12 + 8) * 1.5", "= 30")]
    [InlineData("£940 + £120", "= £1,060.00")]
    [InlineData("call 020 7946 0000", null)]
    [InlineData("2026-12-31", null)]
    [InlineData("meet 10-20 people", null)]
    [InlineData("4 + 5pm", null)]
    [InlineData("Boathouse Lane 14", null)]
    public void Adds_up(string line, string? answer) => Assert.Equal(answer, Lines.Sums(line).FirstOrDefault());

    [Theory]
    [InlineData("call Sam 3pm", 31, 15, 0)]
    [InlineData("call Sam at 3:30 pm", 31, 15, 30)]
    [InlineData("call Sam 9am", 32, 9, 0)] // that's gone today, so tomorrow
    [InlineData("tomorrow 3pm dentist", 32, 15, 0)]
    [InlineData("dentist 3pm tomorrow", 32, 15, 0)]
    [InlineData("at 15:45 leave", 31, 15, 45)]
    [InlineData("12am", 32, 0, 0)]
    [InlineData("9am and 3pm", 31, 15, 0)]
    public void Hears_a_time(string text, int day, int hour, int minute) => Assert.Equal(new DateTime(2026, 12, 1).AddDays(day - 1).AddHours(hour).AddMinutes(minute), Lines.Due(text, new DateTime(2026, 12, 31, 14, 0, 0)));

    [Theory]
    [InlineData("ratio 15:45")] [InlineData("13pm")] [InlineData("I am 3 people")] [InlineData("spam")] [InlineData("today 9am")] [InlineData("10.3 pm2.5")] [InlineData("")]
    public void Not_a_time(string text) => Assert.Null(Lines.Due(text, new DateTime(2026, 12, 31, 14, 0, 0)));
}

public sealed class StoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rose-tests", Guid.NewGuid().ToString("N"));
    private Store Open() => new(_dir, watch: false);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public void Keeps_notes_as_files()
    {
        var s = Open();
        s.Add(new Note { Text = "CON: what/ever? \"yes\" *" }); s.Add(new Note { Text = "" });
        var file = Assert.Single(Directory.GetFiles(_dir));
        Assert.StartsWith("CON what ever yes", Path.GetFileName(file));
        Assert.Equal("CON: what/ever? \"yes\" *", Assert.Single(Open().Notes).Text);
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
    }

    [Fact]
    public void Clears_and_puts_back()
    {
        var s = Open(); var now = DateTime.Now;
        var a = new Note { Text = "goes", Clear = ClearRule.At(now.AddMinutes(-1)) }; var b = new Note { Text = "stays" }; var c = new Note { Text = "waits for its reminder", Clear = ClearRule.At(now.AddMinutes(-1)), Due = now.AddHours(1) }; var d = new Note { Text = "opened enough", Clear = new(ClearWhen.Opens, Opens: 0) }; var e = new Note { Text = "left behind", Clear = new(ClearWhen.Leave) };
        foreach (var n in new[] { a, b, c, d, e }) s.Add(n);
        Assert.Equal(new[] { "goes", "opened enough" }, s.Sweep(now).Select(n => n.Text).Order());
        Assert.Equal("left behind", Assert.Single(s.Sweep(now, n => n == e)).Text);
        s = Open();
        Assert.Equal(2, s.Notes.Count()); Assert.Equal(3, s.ClearedNotes.Count());
        s.PutBack(s.ClearedNotes.First(n => n.Text == "goes"));
        Assert.Empty(s.Sweep(now.AddYears(1)).Where(n => n.Text == "goes"));
        Assert.Contains(Open().Notes, n => n.Text == "goes");
    }

    [Fact]
    public void Cleared_notes_are_kept_for_30_days()
    {
        var s = Open(); var n = new Note { Text = "old", Picture = null }; s.Add(n); s.KeepVersion(n, "older"); s.Clear(n);
        s.Prune(DateTime.Now.AddDays(29)); Assert.Single(s.ClearedNotes);
        s.Prune(DateTime.Now.AddDays(31)); Assert.Empty(s.ClearedNotes); Assert.Empty(Open().ClearedNotes);
    }

    [Fact]
    public void Keeps_earlier_versions()
    {
        var s = Open(); var n = new Note { Text = "one" }; s.Add(n);
        for (var i = 0; i < 25; i++) { var before = n.Text; n.Text = "version " + i; s.KeepVersion(n, before); s.Save(n); System.Threading.Thread.Sleep(3); }
        Assert.Equal(Store.KeepVersions, s.Versions(n).Count); Assert.Equal("version 23", s.Versions(n)[0].Text);
    }

    [Fact]
    public void Two_copies_from_onedrive_are_both_shown()
    {
        var s = Open(); s.Add(new Note { Text = "mine" }); var f = Directory.GetFiles(_dir)[0];
        File.WriteAllText(f.Replace(".md", "-LAPTOP.md"), File.ReadAllText(f).Replace("mine", "theirs"));
        var notes = Open().Notes.ToList(); Assert.Equal(new[] { "mine", "theirs" }, notes.Select(n => n.Text).Order()); Assert.Equal(2, notes.Select(n => n.Id).Distinct().Count());
    }

    [Fact]
    public void A_note_that_cannot_be_saved_is_not_lost()
    {
        var s = Open(); var n = new Note { Text = "first" }; s.Add(n);
        using (new FileStream(n.Path!, FileMode.Open, FileAccess.Read, FileShare.None)) { n.Text = "second"; Assert.False(s.Save(n)); Assert.NotNull(s.Problem); Assert.Equal("second", s.Notes.Single().Text); }
        Assert.Equal("first", Open().Notes.Single().Text); // the old one is whole
        Assert.True(s.Save(n)); Assert.Null(s.Problem); Assert.Equal("second", Open().Notes.Single().Text);
    }

    [Theory]
    [InlineData(@"..\..\secret.png")] [InlineData(@"C:\Windows\explorer.exe")] [InlineData("missing.png")]
    public void A_picture_only_comes_from_the_pictures_folder(string name) => Assert.Null(Open().PictureOf(new Note { Picture = name }));
}

public class IconTests
{
    private static readonly Uri Page = new("https://example.com/shop/");

    [Theory]
    [InlineData("<link rel=\"icon\" href=\"/a.png\" sizes=\"16x16\"><link rel='apple-touch-icon' href='b.png' sizes='180x180'><link rel=icon href=/c.png sizes=48x48>", "https://example.com/c.png")]
    [InlineData("<LINK REL='shortcut icon' HREF='//cdn.example.com/i.ico'>", "https://cdn.example.com/i.ico")]
    [InlineData("<link rel=icon type=image/svg+xml href=/a.svg><link rel=icon href=/b.ico>", "https://example.com/b.ico")]
    [InlineData("<link rel=icon href='data:image/png;base64,AAAA'>", null)]
    [InlineData("<link rel=stylesheet href=/icon.png>", null)]
    [InlineData("", null)]
    public void Picks_the_icon_a_page_names(string html, string? url) => Assert.Equal(url, Icons.Best(html, Page)?.AbsoluteUri);
}

public class LaterTests
{
    private static readonly DateTime Now = new(2026, 12, 31, 14, 0, 0); // a Thursday

    [Theory]
    [InlineData(0, "New today")] [InlineData(1, "1 day old")] [InlineData(13, "13 days old")] [InlineData(20, "2 weeks old")] [InlineData(100, "3 months old")] [InlineData(364, "11 months old")] [InlineData(800, "2 years old")]
    public void Knows_its_age(int days, string age) => Assert.Equal(age, Later.Age(Now.AddDays(-days), Now));

    [Theory]
    [InlineData(0.1, "Back at 16:24")] [InlineData(1, "Back tomorrow 14:00")] [InlineData(3, "Back Sunday 14:00")] [InlineData(30, "Back 30 January")] [InlineData(400, "Back 4 February 2028")] [InlineData(-1, "Back now")]
    public void Says_when_it_comes_back(double days, string words) { System.Globalization.CultureInfo.CurrentCulture = new("en-GB"); Assert.Equal(words, Later.Back(Now.AddDays(days), Now)); }

    [Fact]
    public void Only_offers_times_still_to_come()
    {
        for (var t = Now.Date; t < Now.Date.AddDays(8); t = t.AddHours(1))
        {
            var times = Later.Times(t).ToList();
            Assert.All(times, x => Assert.True(x.When > t.AddMinutes(50)));
            Assert.Equal(times.Count, times.Select(x => x.When).Distinct().Count());
            Assert.Equal(times.Select(x => x.When).Order(), times.Select(x => x.When));
        }
    }

    [Fact]
    public void Is_kept_in_the_file_and_never_cleared_while_away()
    {
        var n = new Note { Text = "a", Hidden = Now, Due = Now.AddDays(30), Clear = ClearRule.At(Now.AddDays(7)) };
        var r = Note.Read(n.Write(), Now); Assert.True(r.PutAway); Assert.Equal((n.Hidden, n.Due), (r.Hidden, r.Due));
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "rose-tests", Guid.NewGuid().ToString("N")); var s = new Store(dir, watch: false); s.Add(n);
        Assert.Empty(s.Sweep(Now.AddDays(20))); System.IO.Directory.Delete(dir, true);
    }
}

public class InboxTests
{
    [Theory]
    [InlineData("{\"text\":\" hello \"}\n", "hello")] [InlineData("{\"text\":\"\"}", null)] [InlineData("{\"text\":5}", null)] [InlineData("[1]", null)] [InlineData("nonsense", null)] [InlineData("", null)] [InlineData(null, null)]
    public void Reads_only_what_it_expects(string? line, string? text) => Assert.Equal(text, Inbox.Read(line));

    [Fact] public void Refuses_far_too_much() => Assert.Null(Inbox.Read("{\"text\":\"" + new string('a', 100_001) + "\"}"));
}