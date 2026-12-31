using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Automation;

static partial class Live
{
    /// <summary>Somebody new: they're asked one question, go somewhere else, and find their note when they come back.</summary>
    static int IntroRun(string exe, double idle, string theme)
    {
        for (var waited = Stopwatch.StartNew(); Idle() < idle; Thread.Sleep(500)) if (waited.Elapsed.TotalMinutes > 9) { Say("SKIPPED: the PC was in use"); return 2; }
        var data = Path.Combine(_out, "data-" + theme); if (Directory.Exists(data)) Directory.Delete(data, true); Directory.CreateDirectory(data);
        File.WriteAllText(Path.Combine(data, "settings.json"), "{\"Shortcut\":\"Ctrl+Alt+F10\"}");
        GetCursorPos(out var home);
        using var site = new Site();
        var chrome = @"C:\Program Files\Google\Chrome\Application\chrome.exe"; var profile = $"--user-data-dir=\"{Path.Combine(_out, "intro-chrome")}\"";
        Process.Start(new ProcessStartInfo(chrome, $"{profile} --no-first-run --no-default-browser-check --disable-sync --start-maximized --new-window {site.Url}oak-table") { UseShellExecute = false });
        var page = Find("Oak table", 25); Thread.Sleep(1500);
        Process Start() => Process.Start(new ProcessStartInfo(exe, "--background") { Environment = { ["ROSE_DATA"] = data, ["ROSE_PREVIEW_THEME"] = theme } })!;
        string Settled() => File.ReadAllText(Path.Combine(data, "settings.json"));
        string Notes() => string.Join("\n====\n", Directory.GetFiles(Path.Combine(data, "Notes"), "*.md").Select(File.ReadAllText));
        string Texts(IntPtr h) => h == default ? "(not there)" : string.Join(" | ", AutomationElement.FromHandle(h).FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text)).Cast<AutomationElement>().Select(x => x.Current.Name));
        void Visit(string where, string title) { Process.Start(new ProcessStartInfo(chrome, $"{profile} {site.Url}{where}") { UseShellExecute = false }); Find(title, 15); Thread.Sleep(1600); }
        const string card = "Rose asks";
        var app = Start();
        try
        {
            Thread.Sleep(1500); Front(page); { var took = Stopwatch.StartNew(); while (Win(card) == default && took.Elapsed.TotalSeconds < 45) Thread.Sleep(100); Say($"  asked after {took.Elapsed.TotalSeconds:F1} s"); }
            Front(page); Thread.Sleep(1200); var ask = Win(card);
            Check("it asks", ask != default); Check("about the page that's open", Texts(ask).Contains("Oak table"), Texts(ask)); Check("and leaves the keyboard alone", GetForegroundWindow() == page); Check("with nothing else on the edge", Win("Rose bead") == default); Shot($"intro-{theme}-1");
            Visit("flat", "Boathouse flat"); Check("it follows to another page", Texts(Win(card)).Contains("Boathouse flat"), Texts(Win(card)));
            Keys(0x11, 0x57); Thread.Sleep(1600);
            var box = AutomationElement.FromHandle(Win(card)).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit)); Click(box); Thread.Sleep(300);
            Check("a click gives it the keyboard", GetForegroundWindow() == Win(card));
            foreach (var ch in "ask if it fits") { Key((ushort)(VkKeyScan(ch) & 0xFF)); } Shot($"intro-{theme}-2"); Key(0x0D); Thread.Sleep(1200);
            Check("Enter saves a note on that page", Notes().Contains("ask if it fits") && Notes().Contains("/oak-table"), Notes()); Check("and it goes", Win(card) == default); Check("the page is in front again", GetForegroundWindow() == page);
            Check("one note is counted", Named(Win("Rose bead"), "1 note to see here") is not null); Check("nothing opens yet", !Texts(Win("Rose bead")).Contains("You left this here")); Shot($"intro-{theme}-3");
            Visit("flat", "Boathouse flat"); Check("the other page has nothing", Named(Win("Rose bead"), "New note here") is not null); Check("and isn't asked about", Win(card) == default);
            Keys(0x11, 0x57); Thread.Sleep(1800);
            Check("coming back opens it by itself", Texts(Win("Rose bead")).Contains("You left this here") && Named(Win("Rose bead"), "Open note: ask if it fits") is not null, Texts(Win("Rose bead"))); Check("without taking the keyboard", GetForegroundWindow() == page); Shot($"intro-{theme}-4");
            Visit("flat", "Boathouse flat"); Check("leaving closes it", !Texts(Win("Rose bead")).Contains("You left this here")); Keys(0x11, 0x57); Thread.Sleep(1800);
            Check("it only happens once", Named(Win("Rose bead"), "1 note to see here") is not null); Check("and that's remembered", Settled().Contains("\"IntroDone\": true"), Settled());
            for (var i = 0; i < 3; i++) { Hover(Named(Win("Rose bead"), "1 note to see here")!); Thread.Sleep(700); if (i < 2) { GetCursorPos(out var c); Go(c.X + 700, c.Y); Thread.Sleep(700); } }
            Check("Later is mentioned the third time", Texts(Win("Rose bead")).Contains("press Later"), Texts(Win("Rose bead"))); Shot($"intro-{theme}-5"); { GetCursorPos(out var c); Go(c.X + 700, c.Y); Thread.Sleep(700); }
            EventWaitHandle.OpenExisting(@"Local\Rose.Test.Quit").Set(); app.WaitForExit(5000);

            // Turned away
            Directory.Delete(data, true); Directory.CreateDirectory(data); File.WriteAllText(Path.Combine(data, "settings.json"), "{\"Shortcut\":\"Ctrl+Alt+F10\"}");
            app = Start(); Thread.Sleep(1500); Front(page); for (var i = 0; i < 100 && Win(card) == default; i++) Thread.Sleep(100); Thread.Sleep(600);
            Click(Named(Win(card), "Not now")!); Thread.Sleep(700); Check("Not now closes it", Win(card) == default && Win("Rose bead") != default); Check("for good", Settled().Contains("\"IntroDone\": true"));
        }
        catch (InUse) { Say("STOPPED: somebody is using the PC"); _fail++; }
        catch (Exception ex) { Check("ran to the end", false, ex.Message + " / " + Texts(Win(card))); Shot("intro-failed"); }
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