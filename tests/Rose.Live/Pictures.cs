using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

// Pictures for the website: a real page in Chrome with real notes on it. Not a test.
// Usage: Rose.Live pictures <output folder> <Rose.exe> [idle seconds] [light|dark] <page address> <part of its title>

static partial class Live
{
    static int Pictures(string exe, double idle, string theme, string url, string title)
    {
        while (Idle() < idle) Thread.Sleep(500);
        var data = Path.Combine(_out, "data-" + theme); if (Directory.Exists(data)) Directory.Delete(data, true); Directory.CreateDirectory(data);
        File.WriteAllText(Path.Combine(data, "settings.json"), "{\"Shortcut\":\"Ctrl+Alt+F10\",\"IntroDone\":true}");
        GetCursorPos(out var home);
        Process.Start(new ProcessStartInfo(@"C:\Program Files\Google\Chrome\Application\chrome.exe", $"--user-data-dir=\"{Path.Combine(_out, "chrome")}\" --no-first-run --no-default-browser-check --disable-sync --start-maximized --new-window {url}") { UseShellExecute = false });
        var page = Find(title, 25); Thread.Sleep(1500);
        var app = Process.Start(new ProcessStartInfo(exe, "--background") { Environment = { ["ROSE_DATA"] = data, ["ROSE_PREVIEW_THEME"] = theme } })!;
        try
        {
            Thread.Sleep(5000); Front(page); Thread.Sleep(700); GetWindowRect(page, out var r);
            void Away() { Go(r.R - 300, r.B - 200); Press(); Thread.Sleep(900); }
            foreach (var note in new[] { "Ask if bills are included", "Is there parking for the van" })
            {
                Keys(0x11, 0x12, 0x79); WaitWin("Rose"); Thread.Sleep(400); Keys(0x11, 0x4E); Thread.Sleep(500); TypeIn(note); Thread.Sleep(700); Shot("panel-" + theme); Away();
            }
            Shot("closed-" + theme);
            Hover(Buttons(Win("Rose bead")).First()); Thread.Sleep(900);
            using var bmp = new System.Drawing.Bitmap(1360, 900); using (var g = System.Drawing.Graphics.FromImage(bmp)) g.CopyFromScreen(0, 112, 0, 0, bmp.Size); bmp.Save(Path.Combine(_out, "list-" + theme + ".png"));
        }
        catch (InUse) { Say("STOPPED: somebody is using the PC"); return 1; }
        catch (Exception ex) { Say("FAILED " + ex.Message); Shot("failed"); return 1; }
        finally
        {
            try { EventWaitHandle.OpenExisting(@"Local\Rose.Test.Quit").Set(); } catch { }
            if (!app.WaitForExit(5000)) app.Kill();
            Close(page); SetCursorPos(home.X, home.Y);
        }
        return 0;
    }
}