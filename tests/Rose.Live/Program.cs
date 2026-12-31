using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Rose;

// Opens throwaway windows of real apps and checks that Rose can tell what's open in them.
// "where" doesn't use the mouse or the keyboard. "ui" does: it waits until nobody has touched the PC for a while and stops when somebody does.
// Usage: Rose.Live where <output folder>
//        Rose.Live ui <output folder> <Rose.exe> [idle seconds]
//        Rose.Live intro <output folder> <Rose.exe> [idle seconds] [light|dark]

static partial class Live
{
    static string _out = "";
    static int _pass, _fail;

    [STAThread]
    static int Main(string[] a)
    {
        _out = a[1];
        Directory.CreateDirectory(_out);
        if (a[0] == "ui") return Ui(a[2], a.Length > 3 ? double.Parse(a[3]) : 60);
        if (a[0] == "pictures") return Pictures(a[2], double.Parse(a[3]), a[4], a[5], a[6]);
        if (a[0] == "intro") return IntroRun(a[2], a.Length > 3 ? double.Parse(a[3]) : 60, a.Length > 4 ? a[4] : "light");
        var finder = new Finder();
        using var site = new Site();
        foreach (var (name, exe) in new[] { ("chrome", @"C:\Program Files\Google\Chrome\Application\chrome.exe"), ("edge", @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe") })
            Try(name, () => Browser(finder, name, exe, site));
        if (a.Length > 2) Try("zen", () => Gecko(finder, "zen", a[2], site)); // the path of a Firefox-like browser
        Try("explorer", () => Explorer(finder));
        Try("excel", () => Office(finder, "Excel.Application", "Moving budget - v2.xlsx"));
        Try("word", () => Office(finder, "Word.Application", "Tenancy notes.docx"));
        Say($"{_pass} passed, {_fail} failed");
        return _fail == 0 ? 0 : 1;
    }

    sealed class InUse : Exception { }

    static int Ui(string exe, double idle)
    {
        for (var waited = Stopwatch.StartNew(); Idle() < idle; Thread.Sleep(500)) if (waited.Elapsed.TotalMinutes > 9) { Say("SKIPPED: the PC was in use"); return 2; }
        var data = Path.Combine(_out, "data"); if (Directory.Exists(data)) Directory.Delete(data, true); Directory.CreateDirectory(data);
        File.WriteAllText(Path.Combine(data, "settings.json"), "{\"Shortcut\":\"Ctrl+Alt+F10\",\"IntroDone\":true}");
        GetCursorPos(out var home);
        using var site = new Site();
        var chrome = Process.Start(new ProcessStartInfo(@"C:\Program Files\Google\Chrome\Application\chrome.exe", $"--user-data-dir=\"{Path.Combine(_out, "ui-chrome")}\" --no-first-run --no-default-browser-check --disable-sync --start-maximized --new-window {site.Url}oak-table") { UseShellExecute = false });
        var page = Find("Oak table", 25); Thread.Sleep(1500);
        var app = Process.Start(new ProcessStartInfo(exe, "--background") { Environment = { ["ROSE_DATA"] = data } })!;
        string Notes() => string.Join("\n====\n", Directory.GetFiles(Path.Combine(data, "Notes"), "*.md").Select(File.ReadAllText));
        try
        {
            Thread.Sleep(3500); Front(page); // and straight on: a note added now must still land on this page
            var bead = WaitWin("Rose bead"); Check("the bead is there", bead != default);
            var number = Named(bead, "New note here"); Check("nothing here is a plus", number is not null);
            Check("no icon asked for yet", site.IconAsked == 0);
            Click(number!); var panel = WaitWin("Rose"); Check("plus opens the panel", panel != default); Shot("ui-new");
            TypeIn("Will it fit"); Thread.Sleep(900);
            Check("saved while typing", Notes().Contains("Will it fit") && Notes().Contains("/oak-table"), Notes());
            Check("a week by default", Notes().Contains("clear: " + DateTime.Now.AddDays(7).ToString("yyyy-MM-dd")));
            GetWindowRect(page, out var r); Go(r.R - 300, r.B - 200); Press(); Thread.Sleep(500);
            Check("clicking elsewhere closes it", Win("Rose") == default); Check("and the bead is back", Win("Rose bead") != default);
            Thread.Sleep(1200); Check("the site's icon was fetched once", site.IconAsked == 1 && Directory.GetFiles(Path.Combine(data, "site icons")).Length == 1, $"{site.IconAsked}");

            Front(page); Thread.Sleep(500);
            Hover(Named(Win("Rose bead"), "1 note to see here")!); Thread.Sleep(700); Shot("ui-list");
            var row = Named(Win("Rose bead"), "Open note: Will it fit"); Check("touching it opens the list", row is not null);
            Check("the app underneath kept focus", GetForegroundWindow() == page);
            GetCursorPos(out var c); Go(c.X + 700, c.Y); Thread.Sleep(600); Check("it closes when the mouse leaves", Named(Win("Rose bead"), "Open note: Will it fit") is null);
            Hover(Named(Win("Rose bead"), "1 note to see here")!); Thread.Sleep(600); Click(Named(Win("Rose bead"), "Open note: Will it fit")!); Thread.Sleep(600);
            Check("a row opens the panel", Win("Rose") != default);
            TypeIn(" 12 + 30"); Thread.Sleep(300); Key(0x0D); TypeIn("call sam 11:59pm"); Thread.Sleep(900); Shot("ui-panel");
            Check("a reminder is set", Notes().Contains("due: "), Notes());
            var clock = Buttons(Win("Rose")).FirstOrDefault(b => b.Current.Name.Contains("Choose when it clears")); Click(clock!); Thread.Sleep(500); Shot("ui-menu");
            Check("a menu doesn't close the panel", Win("Rose") != default); Key(0x1B); Thread.Sleep(400); Check("Esc closes only the menu", Win("Rose") != default);
            Key(0x1B); Thread.Sleep(500); Check("then Esc closes the panel", Win("Rose") == default);

            Process.Start(new ProcessStartInfo(chrome!.StartInfo.FileName, $"--user-data-dir=\"{Path.Combine(_out, "ui-chrome")}\" {site.Url}flat") { UseShellExecute = false }); Find("Boathouse flat", 15); Thread.Sleep(1500);
            Check("another page has none of them", Named(Win("Rose bead"), "New note here") is not null);
            Check("only visiting a page doesn't contact it", site.IconAsked == 1);

            Keys(0x11, 0x12, 0x79); Check("the shortcut opens it", WaitWin("Rose") != default); Thread.Sleep(500);
            var where = Buttons(Win("Rose")).FirstOrDefault(b => b.Current.Name.StartsWith("Somewhere else")); Check("notes from elsewhere can be found", where is not null); Click(where!); Thread.Sleep(500); Shot("ui-else");
            Click(Buttons(Win("Rose")).First(b => b.Current.Name.StartsWith("Done, clear it"))); Thread.Sleep(600);
            Check("ticking clears it", !Notes().Contains("Will it fit") && Directory.GetFiles(Path.Combine(data, "Notes", "Cleared")).Length == 1);
            Click(Buttons(Win("Rose")).First(b => b.Current.Name.StartsWith("Cleared"))); Thread.Sleep(400); Click(Buttons(Win("Rose")).First(b => b.Current.Name.StartsWith("Put back"))); Thread.Sleep(600);
            Check("and it can be put back", Notes().Contains("Will it fit") && Notes().Contains("clear: never"), Notes());
            Key(0x1B); Thread.Sleep(400);

            // Hidden until later, then back by itself
            Keys(0x11, 0x12, 0x79); WaitWin("Rose"); Thread.Sleep(500); Click(Buttons(Win("Rose")).First(b => b.Current.Name.StartsWith("Somewhere else"))); Thread.Sleep(400);
            Click(Buttons(Win("Rose")).First(b => b.Current.Name.StartsWith("Hide until later"))); Thread.Sleep(600); Shot("ui-later-menu"); Key(0x28); Key(0x0D); Thread.Sleep(700);
            Check("it's put away", Notes().Contains("hidden: "), Notes()); var later = Buttons(Win("Rose")).FirstOrDefault(b => b.Current.Name.StartsWith("Later (1)")); Check("Later says how many are there", later is not null); Click(later!); Thread.Sleep(500); Shot("ui-later"); Key(0x1B); Thread.Sleep(500);
            var file = Directory.GetFiles(Path.Combine(data, "Notes"), "*.md")[0]; File.WriteAllText(file, System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(file), @"(?m)^due: .*$", "due: " + DateTime.Now.AddSeconds(-1).ToString("yyyy-MM-ddTHH:mm:ss"))); Thread.Sleep(18000); Shot("ui-ready");
            Check("when it's time the list opens by itself", Buttons(Win("Rose bead")).Any(b => b.Current.Name.StartsWith("Open note: Will it fit")), string.Join(",", Buttons(Win("Rose bead")).Select(b => b.Current.Name))); Check("and it isn't hidden any more", !Notes().Contains("hidden: "));

            app.Refresh(); var cpu = app.TotalProcessorTime; Thread.Sleep(4000); app.Refresh();
            Say($"  memory {app.WorkingSet64 / 1048576} MB, processor while idle {(app.TotalProcessorTime - cpu).TotalMilliseconds:F0} ms in 4 s");
        }
        catch (InUse) { Say("STOPPED: somebody is using the PC"); _fail++; }
        catch (Exception ex) { Check("ran to the end", false, ex.Message); Shot("ui-failed"); }
        finally
        {
            try { EventWaitHandle.OpenExisting(@"Local\Rose.Test.Quit").Set(); } catch { }
            Check("quits when asked", app.WaitForExit(5000)); if (!app.HasExited) app.Kill();
            Close(page); SetCursorPos(home.X, home.Y);
            var log = Path.Combine(data, "rose.log"); Say(File.Exists(log) ? "LOG\n" + File.ReadAllText(log) : "no errors logged");
            Say($"{_pass} passed, {_fail} failed");
        }
        return _fail == 0 ? 0 : 1;
    }

    static PxPt _at;
    static void Guard() { GetCursorPos(out var p); if (_at.X != 0 && (Math.Abs(p.X - _at.X) > 3 || Math.Abs(p.Y - _at.Y) > 3)) throw new InUse(); }
    static void Go(int x, int y) { Guard(); SetCursorPos(x, y); mouse_event(1, 0, 0, 0, 0); _at = new PxPt { X = x, Y = y }; Thread.Sleep(40); }
    static void Press() { mouse_event(2, 0, 0, 0, 0); Thread.Sleep(30); mouse_event(4, 0, 0, 0, 0); Thread.Sleep(60); }
    static void Hover(System.Windows.Automation.AutomationElement e) { var r = e.Current.BoundingRectangle; Go((int)(r.Left + Math.Min(r.Width / 2, 120)), (int)(r.Top + r.Height / 2)); }
    static void Click(System.Windows.Automation.AutomationElement e) { Hover(e); Press(); }
    static void Key(ushort k) { Guard(); keybd_event((byte)k, 0, 0, 0); Thread.Sleep(15); keybd_event((byte)k, 0, 2, 0); Thread.Sleep(15); }
    static void Keys(params ushort[] ks) { Guard(); foreach (var k in ks) keybd_event((byte)k, 0, 0, 0); Thread.Sleep(30); foreach (var k in ks.Reverse()) keybd_event((byte)k, 0, 2, 0); }
    static void TypeIn(string s) { foreach (var ch in s) { var v = VkKeyScan(ch); var shift = (v & 0x100) != 0; if (GetForegroundWindow() != Win("Rose")) throw new Exception("the panel lost focus while typing"); if (shift) keybd_event(0x10, 0, 0, 0); Key((ushort)(v & 0xFF)); if (shift) keybd_event(0x10, 0, 2, 0); } }
    static IntPtr Win(string title) { IntPtr f = default; EnumWindows((h, _) => { if (!IsWindowVisible(h) || Native_Title(h) != title) return true; f = h; return false; }, 0); return f; }
    static IntPtr WaitWin(string title) { for (var i = 0; i < 30; i++) { if (Win(title) is var h && h != default) { Thread.Sleep(350); return h; } Thread.Sleep(100); } return default; }
    static List<System.Windows.Automation.AutomationElement> Buttons(IntPtr h) => h == default ? new() : System.Windows.Automation.AutomationElement.FromHandle(h).FindAll(System.Windows.Automation.TreeScope.Descendants, new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.ControlTypeProperty, System.Windows.Automation.ControlType.Button)).Cast<System.Windows.Automation.AutomationElement>().Where(b => !b.Current.IsOffscreen).ToList();
    static System.Windows.Automation.AutomationElement? Named(IntPtr h, string name) { for (var i = 0; i < 8; i++) { if (Buttons(h).FirstOrDefault(b => b.Current.Name == name) is { } b) return b; Thread.Sleep(100); } return null; }
    static void Front(IntPtr h) { for (var i = 0; i < 20 && GetForegroundWindow() != h; i++) { keybd_event(0x87, 0, 0, 0); keybd_event(0x87, 0, 2, 0); SetForegroundWindow(h); Thread.Sleep(120); } if (GetForegroundWindow() != h) { Say("  Windows kept \"" + Native_Title(GetForegroundWindow()) + "\" in front, so the page was clicked"); GetWindowRect(h, out var r); Go(r.R - 300, r.B - 200); Press(); Thread.Sleep(150); } if (GetForegroundWindow() != h) throw new Exception("the page isn't in front"); }
    static double Idle() { var l = new LASTINPUT { cb = 8 }; GetLastInputInfo(ref l); return unchecked((uint)Environment.TickCount - l.t) / 1000.0; }
    static void Shot(string name) { var b = System.Windows.Forms.Screen.PrimaryScreen!.Bounds; using var bmp = new System.Drawing.Bitmap(760, b.Height); using (var g = System.Drawing.Graphics.FromImage(bmp)) g.CopyFromScreen(0, 0, 0, 0, bmp.Size); bmp.Save(Path.Combine(_out, name + ".png")); }

    static void Browser(Finder f, string name, string exe, Site site)
    {
        if (!File.Exists(exe)) { Say(name + " isn't installed"); return; }
        var args = $"--user-data-dir=\"{Path.Combine(_out, name)}\" --no-first-run --no-default-browser-check --disable-sync ";
        Process.Start(new ProcessStartInfo(exe, args + $"--new-window {site.Url}oak-table?utm_source=x&size=6") { UseShellExecute = false });
        var h = Find("Oak table", 25);
        try
        {
            Thread.Sleep(1500);
            var clock = Stopwatch.StartNew();
            var here = f.LookAsync(h, 8000).Result;
            var first = clock.ElapsedMilliseconds; clock.Restart();
            f.LookAsync(h).Wait();
            Say($"  {name}: first look {first} ms, then {clock.ElapsedMilliseconds} ms");
            Check(name + ": page", here.Url?.Contains("/oak-table") == true, here.ToString());
            Check(name + ": tracking left out, the rest kept", here.Places.Count > 0 && here.Places[0].Key.EndsWith("/oak-table?size=6"), here.Places.FirstOrDefault()?.Key);
            Check(name + ": title", here.Name == "Oak table", here.Name);

            Process.Start(new ProcessStartInfo(exe, args + site.Url + "flat") { UseShellExecute = false });
            var tab = Find("Boathouse flat", 15); Thread.Sleep(700);
            Check(name + ": a new tab in the same window", tab == h);
            Check(name + ": follows the tab", f.LookAsync(tab).Result.Url?.EndsWith("/flat") == true, f.LookAsync(tab).Result.Url);

            Process.Start(new ProcessStartInfo(exe, args + (name == "edge" ? "--inprivate " : "--incognito ") + site.Url + "secret") { UseShellExecute = false });
            var hidden = Find("Secret page", 15); Thread.Sleep(900);
            var seen = f.LookAsync(hidden, 8000).Result;
            Check(name + ": a private window is left alone", seen.Url is null && seen.Places.Count == 0, Native_Title(hidden) + " -> " + seen);
            Close(hidden);
        }
        finally { Close(h); Thread.Sleep(600); }
    }

    static void Gecko(Finder f, string name, string exe, Site site)
    {
        var profile = Path.Combine(_out, name); Directory.CreateDirectory(profile);
        File.WriteAllText(Path.Combine(profile, "user.js"), "user_pref(\"browser.shell.checkDefaultBrowser\", false);\nuser_pref(\"browser.aboutwelcome.enabled\", false);\nuser_pref(\"zen.welcome-screen.seen\", true);\nuser_pref(\"datareporting.policy.dataSubmissionEnabled\", false);\nuser_pref(\"app.update.enabled\", false);\n");
        Process.Start(new ProcessStartInfo(exe, $"-no-remote -profile \"{profile}\" -new-window {site.Url}oak-table?utm_source=x&size=6") { UseShellExecute = false });
        var h = Find("Oak table", 100);
        try
        {
            Thread.Sleep(3000); Say("  title: " + Native_Title(h));
            var clock = Stopwatch.StartNew(); var here = f.LookAsync(h, 10000).Result; for (var i = 0; i < 12 && ReferenceEquals(here, Here.Waking); i++) { Thread.Sleep(350); here = f.LookAsync(h, 10000).Result; } var first = clock.ElapsedMilliseconds; clock.Restart(); f.LookAsync(h).Wait(); Say($"  {name}: first look {first} ms, then {clock.ElapsedMilliseconds} ms");
            if (here.Url is null) Tree(System.Windows.Automation.AutomationElement.FromHandle(h), 0); Check(name + ": page", here.Places.Count > 0 && here.Places[0].Key.EndsWith("/oak-table?size=6"), here.ToString()); Check(name + ": title", here.Name == "Oak table", here.Name);
            Process.Start(new ProcessStartInfo(exe, $"-profile \"{profile}\" -new-tab {site.Url}flat") { UseShellExecute = false });
            var tab = Find("Boathouse flat", 30); Thread.Sleep(1200); Check(name + ": follows the tab", f.LookAsync(tab).Result.Url?.EndsWith("/flat") == true, f.LookAsync(tab).Result.ToString());
        }
        finally { Close(h); Thread.Sleep(2500); }
        Process.Start(new ProcessStartInfo(exe, $"-no-remote -profile \"{profile}\" -private-window {site.Url}secret") { UseShellExecute = false });
        var hidden = Find("Secret page", 100);
        try { Thread.Sleep(3000); Say("  title: " + Native_Title(hidden)); var seen = f.LookAsync(hidden, 10000).Result; Check(name + ": a private window is left alone", seen.Places.Count == 0, seen.ToString()); }
        finally { Close(hidden); }
    }

    static void Tree(System.Windows.Automation.AutomationElement e, int deep) { for (var c = System.Windows.Automation.TreeWalker.ControlViewWalker.GetFirstChild(e); c is not null; c = System.Windows.Automation.TreeWalker.ControlViewWalker.GetNextSibling(c)) { var i = c.Current; var t = i.ControlType.ProgrammaticName[12..]; if (t == "Menu") continue; if (i.AutomationId.Contains("tab") || i.AutomationId.Contains("url") || i.AutomationId.Contains("priv") || t is "Document" or "Pane") Say($"  {new string(' ', deep * 2)}{t} #{i.AutomationId} .{i.ClassName} {(c.TryGetCurrentPattern(System.Windows.Automation.ValuePattern.Pattern, out var v) ? ((System.Windows.Automation.ValuePattern)v).Current.Value : "")}"); if (t != "Document" && deep < 9) Tree(c, deep + 1); } }

    static void Explorer(Finder f)
    {
        var folder = Path.Combine(_out, "Tenancy files"); Directory.CreateDirectory(folder);
        Process.Start("explorer.exe", $"\"{folder}\"");
        var h = Find("Tenancy files", 15, "CabinetWClass");
        try { Thread.Sleep(1200); var here = f.LookAsync(h, 5000).Result; Check("explorer: folder", string.Equals(here.Folder, folder, StringComparison.OrdinalIgnoreCase) && here.Places[0].Key.StartsWith("folder:"), here.ToString()); }
        finally { Close(h); }
    }

    static void Office(Finder f, string id, string file)
    {
        var word = id.StartsWith("Word");
        if (Process.GetProcessesByName(word ? "WINWORD" : "EXCEL").Length > 0) { Say(id + " is open already, so it was left alone"); return; }
        var path = Path.Combine(_out, file); File.Delete(path);
        dynamic app = Activator.CreateInstance(Type.GetTypeFromProgID(id)!)!;
        try
        {
            app.Visible = true;
            if (word) { var d = app.Documents.Add(); d.SaveAs2(path, 16); } else { var b = app.Workbooks.Add(); b.SaveAs(path); }
            Thread.Sleep(1500);
            var h = Find(Path.GetFileNameWithoutExtension(file), 10); var here = f.LookAsync(h, 5000).Result;
            Say("  title: " + Native_Title(h));
            Check(id.Split('.')[0].ToLower() + ": file", here.File is { } n && n.StartsWith(Path.GetFileNameWithoutExtension(file)) && !n.Contains("Saved") && here.Places[0].Key.StartsWith("file:") && here.Name == n, here.ToString() + " " + string.Join(",", here.Places));
        }
        finally { if (word) app.Quit(false); else { app.DisplayAlerts = false; app.Quit(); } }
    }

    /// <summary>A small website on this PC only.</summary>
    sealed class Site : IDisposable
    {
        readonly HttpListener _l = new();
        public string Url { get; }
        public int IconAsked;
        static byte[] Icon() { using var b = new System.Drawing.Bitmap(32, 32); using (var g = System.Drawing.Graphics.FromImage(b)) { g.Clear(System.Drawing.Color.SeaGreen); g.FillEllipse(System.Drawing.Brushes.White, 8, 8, 16, 16); } using var m = new MemoryStream(); b.Save(m, System.Drawing.Imaging.ImageFormat.Png); return m.ToArray(); }
        public Site()
        {
            var port = new Random().Next(42000, 48000); Url = $"http://localhost:{port}/"; _l.Prefixes.Add(Url); _l.Start();
            new Thread(() => { while (_l.IsListening) try { var c = _l.GetContext(); if (c.Request.Url!.AbsolutePath == "/favicon.ico") { if (c.Request.UserAgent?.EndsWith("Rose") == true) IconAsked++; var i = Icon(); c.Response.ContentType = "image/png"; c.Response.OutputStream.Write(i); c.Response.Close(); continue; } var t = c.Request.Url!.AbsolutePath switch { "/oak-table" => "Oak table", "/flat" => "Boathouse flat", "/secret" => "Secret page", _ => "Other" }; var b = Encoding.UTF8.GetBytes($"<!doctype html><title>{t}</title><h1>{t}</h1><input value='not the address'>"); c.Response.ContentType = "text/html"; c.Response.OutputStream.Write(b); c.Response.Close(); } catch { } }) { IsBackground = true }.Start();
        }
        public void Dispose() => _l.Close();
    }

    static void Try(string what, Action go) { try { go(); } catch (Exception ex) { Check(what + " ran to the end", false, ex.Message); } }
    static void Close(IntPtr h) => PostMessage(h, 0x10, 0, 0);
    static string Native_Title(IntPtr h) { var sb = new StringBuilder(500); GetWindowText(h, sb, 500); return sb.ToString(); }
    static IntPtr Find(string title, int seconds, string? cls = null)
    {
        for (var i = 0; i < seconds * 5; i++)
        {
            IntPtr found = default;
            EnumWindows((h, _) => { if (!IsWindowVisible(h) || !Native_Title(h).Contains(title)) return true; if (cls is not null) { var sb = new StringBuilder(200); GetClassName(h, sb, 200); if (sb.ToString() != cls) return true; } found = h; return false; }, 0);
            if (found != default) return found;
            Thread.Sleep(200);
        }
        throw new Exception("no window called " + title);
    }
    static void Check(string what, bool ok, string? got = null) { if (ok) _pass++; else _fail++; Say((ok ? "ok    " : "FAIL  ") + what + (ok || got is null ? "" : "  [got: " + got + "]")); }
    static void Say(string s) { Console.WriteLine(s); File.AppendAllText(Path.Combine(_out, "live.txt"), s + "\n"); }

    [StructLayout(LayoutKind.Sequential)] struct PxPt { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct Rc { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] struct LASTINPUT { public uint cb, t; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUT l);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out PxPt p);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Rc r);
    [DllImport("user32.dll")] static extern void mouse_event(uint f, int x, int y, uint d, nint e);
    [DllImport("user32.dll")] static extern void keybd_event(byte k, byte s, uint f, nint e);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern short VkKeyScan(char c);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    delegate bool EnumProc(IntPtr h, nint l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, nint l);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, nint w, nint l);
}
