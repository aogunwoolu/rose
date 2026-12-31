using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Automation;

static partial class Live
{
    /// <summary>Goes through the tour like somebody new: each step has to move on by itself when the thing is really done.</summary>
    static int TourRun(string exe, double idle, string theme)
    {
        for (var waited = Stopwatch.StartNew(); Idle() < idle; Thread.Sleep(500)) if (waited.Elapsed.TotalMinutes > 9) { Say("SKIPPED: the PC was in use"); return 2; }
        var data = Path.Combine(_out, "data-" + theme); if (Directory.Exists(data)) Directory.Delete(data, true); Directory.CreateDirectory(data);
        File.WriteAllText(Path.Combine(data, "settings.json"), "{\"Shortcut\":\"Ctrl+Alt+F10\"}");
        GetCursorPos(out var home);
        using var site = new Site();
        var chrome = @"C:\Program Files\Google\Chrome\Application\chrome.exe"; var profile = $"--user-data-dir=\"{Path.Combine(_out, "tour-chrome")}\"";
        Process.Start(new ProcessStartInfo(chrome, $"{profile} --no-first-run --no-default-browser-check --disable-sync --start-maximized --new-window {site.Url}oak-table") { UseShellExecute = false });
        var page = Find("Oak table", 25); Thread.Sleep(1500);
        Process Start() => Process.Start(new ProcessStartInfo(exe, "--background") { Environment = { ["ROSE_DATA"] = data, ["ROSE_PREVIEW_THEME"] = theme } })!;
        const string card = "How Rose works";
        string Step() { var h = Win(card); return h == default ? "(no card)" : string.Join(" | ", AutomationElement.FromHandle(h).FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text)).Cast<AutomationElement>().Select(x => x.Current.Name)); }
        void At(string what, string starts) { for (var i = 0; i < 25 && !Step().StartsWith(starts); i++) Thread.Sleep(100); Check(what, Step().StartsWith(starts), Step()); Thread.Sleep(250); Shot($"tour-{theme}-{starts[0]}"); }
        var app = Start();
        try
        {
            var up = WaitWin(card) != default || WaitWin(card) != default || WaitWin(card) != default; Check("the card is there", up); // the first start is slow Thread.Sleep(2500); Front(page); Thread.Sleep(700);
            Check("it leaves the keyboard alone", GetForegroundWindow() == page); At("starts at the first step", "1 of 4");
            Hover(Named(Win("Rose bead"), "New note here")!); At("touching the button moves on", "2 of 4");
            Click(Named(Win("Rose bead"), "New note here")!); Check("the panel opens beside it", WaitWin("Rose") != default);
            GetWindowRect(Win("Rose"), out var a); GetWindowRect(Win(card), out var b); Check("and they don't overlap", a.R <= b.L || b.R <= a.L, $"panel {a.L}-{a.R}, card {b.L}-{b.R}"); Shot($"tour-{theme}-panel");
            TypeIn("Ask about delivery"); Thread.Sleep(500);
            GetWindowRect(page, out var r); Go(r.R - 300, r.B - 200); Press(); At("putting a note away moves on", "3 of 4");
            Check("it names the page", Step().Contains("Oak table"), Step());
            Process.Start(new ProcessStartInfo(chrome, $"{profile} {site.Url}flat") { UseShellExecute = false }); Find("Boathouse flat", 15); At("switching page moves on", "4 of 4");
            Keys(0x11, 0x57); Thread.Sleep(1800); // Ctrl+W, back to the first page
            Hover(Named(Win("Rose bead"), "1 note to see here")!); Thread.Sleep(700); Shot($"tour-{theme}-list");
            Click(Buttons(Win("Rose bead")).First(x => x.Current.Name.StartsWith("Done"))); At("ticking it finishes", "All done");
            Click(Named(Win(card), "Done")!); Thread.Sleep(500); Check("Done closes it", Win(card) == default);
            EventWaitHandle.OpenExisting(@"Local\Rose.Test.Quit").Set(); app.WaitForExit(5000); app = Start(); WaitWin("Rose bead"); Thread.Sleep(2500);
            Check("it doesn't come back next time", Win(card) == default);
        }
        catch (InUse) { Say("STOPPED: somebody is using the PC"); _fail++; }
        catch (Exception ex) { Check("ran to the end", false, ex.Message + " / " + Step()); Shot("tour-failed"); }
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
}