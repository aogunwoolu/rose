using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;

namespace Rose;

/// <summary>
/// Works out what's open in a window. Asks the window itself, the way a screen reader would; nothing is installed in the browser
/// and nothing is written down unless a note is put there.
/// </summary>
public sealed class Finder
{
    private static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase) { "chrome", "msedge", "brave", "vivaldi", "opera", "firefox", "chromium", "zen", "librewolf", "waterfox", "floorp", "thorium" };

    private BlockingCollection<Action> _work = new();
    private readonly Dictionary<IntPtr, AutomationElement> _bars = new(); // each window's address bar, so it's only looked for once
    private readonly Dictionary<IntPtr, Here> _last = new();
    private static readonly ConcurrentDictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase);

    public Finder() => Start();

    private void Start()
    {
        var work = _work = new BlockingCollection<Action>();
        var t = new Thread(() => { foreach (var a in work.GetConsumingEnumerable()) a(); }) { IsBackground = true, Name = "Rose finder" };
        t.SetApartmentState(ApartmentState.STA); // File Explorer's windows need it
        t.Start();
    }

    public async Task<Here> LookAsync(IntPtr window, int timeout = 1500)
    {
        var done = new TaskCompletionSource<Here>(TaskCreationOptions.RunContinuationsAsynchronously);
        _work.Add(() => { try { done.TrySetResult(Look(window)); } catch (Exception ex) { App.Log(ex); done.TrySetResult(JustApp(window) with { Guess = true }); } });
        if (await Task.WhenAny(done.Task, Task.Delay(timeout)) == done.Task) return await done.Task;
        // The app isn't answering. Leave that thread to it and carry on with a new one.
        _work.CompleteAdding();
        lock (_bars) { _bars.Clear(); _last.Clear(); }
        Start();
        return JustApp(window) with { Guess = true };
    }

    private static Here JustApp(IntPtr window)
    {
        var path = Native.PathOf(window);
        return path.Length == 0 ? Here.Nowhere : new Here(Path.GetFileNameWithoutExtension(path), path, NameOf(path));
    }

    private Here Look(IntPtr window)
    {
        if (Native.ClassOf(window) is "Progman" or "WorkerW") return Here.Nowhere; // the desktop
        var app = JustApp(window);
        if (app.Program.Length == 0) return app;
        var title = Native.TitleOf(window);

        if (Browsers.Contains(app.Program)) return Native.ClassOf(window).StartsWith("Mozilla", StringComparison.Ordinal) ? Gecko(window, app, title) : Browser(window, app, title);
        if (Titles.FileIn(app.Program, title) is { } file) return app with { File = file };
        if (app.Program.Equals("explorer", StringComparison.OrdinalIgnoreCase)) return Native.ClassOf(window) == "CabinetWClass" && Folder(window, title) is { } folder ? new Here(app.Program, app.ProgramPath, app.AppName, Folder: folder) : Here.Nowhere;
        return app;
    }

    private Here Browser(IntPtr window, Here app, string title)
    {
        AutomationElement? bar;
        lock (_bars) _bars.TryGetValue(window, out bar);
        string? shown = null;
        var typing = false;
        for (var go = 0; go < 2; go++)
        {
            try
            {
                if (bar is null)
                {
                    var top = AutomationElement.FromHandle(window);
                    bar = AddressBar(top, title, out var hidden);
                    if (hidden) return Here.Nowhere;
                    if (bar is null) return Here.Waking; // a browser can take a moment to start answering
                    lock (_bars) { if (_bars.Count > 60) _bars.Clear(); _bars[window] = bar; }
                }
                typing = bar.Current.HasKeyboardFocus;
                shown = ((ValuePattern)bar.GetCurrentPattern(ValuePattern.Pattern)).Current.Value;
                break;
            }
            catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or System.Runtime.InteropServices.COMException)
            {
                bar = null; // the browser rebuilt its window
                lock (_bars) _bars.Remove(window);
            }
        }
        var url = Links.FromAddressBar(shown);
        // Half-typed addresses aren't places. Stay on the page that's still showing.
        if (typing) lock (_bars) if (_last.TryGetValue(window, out var before) && (url is null || before.Title == Titles.PageIn(title))) return before;
        if (url is null) return Here.Nowhere;
        var here = new Here(app.Program, app.ProgramPath, app.AppName, Url: url, Title: Titles.PageIn(title));
        lock (_bars) { if (_last.Count > 60) _last.Clear(); _last[window] = here; }
        return here;
    }

    /// <summary>
    /// Firefox and its relatives. Zen can shorten what its address bar shows, so the page is asked for its address instead.
    /// Only the page's own frame is touched, not what's in it.
    /// </summary>
    private Here Gecko(IntPtr window, Here app, string title)
    {
        AutomationElement? pages;
        lock (_bars) _bars.TryGetValue(window, out pages);
        for (var go = 0; go < 2; go++)
        {
            try
            {
                if (pages is null)
                {
                    var top = AutomationElement.FromHandle(window);
                    if (Titles.IsPrivate(title, top.Current.Name)) return Here.Nowhere;
                    pages = PagesOf(top, out var hidden);
                    if (hidden) return Here.Nowhere;
                    if (pages is null) return Here.Waking; // these browsers only start answering once they've been asked
                    lock (_bars) { if (_bars.Count > 60) _bars.Clear(); _bars[window] = pages; }
                }
                var walk = TreeWalker.ControlViewWalker;
                for (var tab = walk.GetFirstChild(pages); tab is not null; tab = walk.GetNextSibling(tab))
                {
                    if (!tab.Current.ClassName.Contains("deck-selected")) continue;
                    // The first page in the tab. A bar above it, asking to save a password say, comes before it.
                    var queue = new Queue<AutomationElement>();
                    queue.Enqueue(tab);
                    for (var seen = 0; queue.Count > 0 && seen < 80; seen++)
                        for (var e = walk.GetFirstChild(queue.Dequeue()); e is not null; e = walk.GetNextSibling(e))
                        {
                            if (e.Current.ControlType != ControlType.Document) { queue.Enqueue(e); continue; }
                            if (e.TryGetCurrentPattern(ValuePattern.Pattern, out var v) && Links.FromAddressBar(((ValuePattern)v).Current.Value) is { } url)
                                return new Here(app.Program, app.ProgramPath, app.AppName, Url: url, Title: Titles.PageIn(title));
                        }
                }
                return Here.Waking; // a page that's still loading, or one with no address
            }
            catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or System.Runtime.InteropServices.COMException)
            {
                pages = null;
                lock (_bars) _bars.Remove(window);
            }
        }
        return Here.Nowhere;
    }

    private static AutomationElement? PagesOf(AutomationElement top, out bool hidden)
    {
        hidden = false;
        AutomationElement? found = null;
        var queue = new Queue<AutomationElement>();
        queue.Enqueue(top);
        for (var seen = 0; queue.Count > 0 && seen < 400; seen++)
        {
            for (var e = TreeWalker.ControlViewWalker.GetFirstChild(queue.Dequeue()); e is not null; e = TreeWalker.ControlViewWalker.GetNextSibling(e))
            {
                var id = e.Current.AutomationId;
                if (id.StartsWith("private-browsing", StringComparison.Ordinal)) { hidden = true; return null; } // the mask, whatever language the title is in
                if (id == "tabbrowser-tabpanels") { found = e; continue; }
                var type = e.Current.ControlType;
                if (type != ControlType.Document && type != ControlType.Menu && type != ControlType.TabItem) queue.Enqueue(e);
            }
        }
        return found;
    }

    /// <summary>Looks through the browser's own controls and never into the page, which can be huge and has text boxes of its own.</summary>
    /// <param name="hidden">True for a private window, which is never read.</param>
    private static AutomationElement? AddressBar(AutomationElement top, string title, out bool hidden)
    {
        hidden = Titles.IsPrivate(title, top.Current.Name);
        if (hidden) return null;
        var queue = new Queue<AutomationElement>();
        queue.Enqueue(top);
        for (var seen = 0; queue.Count > 0 && seen < 600; seen++)
        {
            for (var e = TreeWalker.ControlViewWalker.GetFirstChild(queue.Dequeue()); e is not null; e = TreeWalker.ControlViewWalker.GetNextSibling(e))
            {
                var type = e.Current.ControlType;
                if (type == ControlType.Document || type == ControlType.TabItem) continue;
                // Chrome says "(Incognito)" or "(Guest)" only on a pane inside the window, before any address bar.
                if (type == ControlType.Pane && Titles.IsPrivate(title, e.Current.Name)) { hidden = true; return null; }
                if ((type == ControlType.Edit || type == ControlType.ComboBox) && e.TryGetCurrentPattern(ValuePattern.Pattern, out _)) return e;
                queue.Enqueue(e);
            }
        }
        return null;
    }

    private static string? Folder(IntPtr window, string title)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        string? only = null;
        var count = 0;
        foreach (var w in shell.Windows())
        {
            try
            {
                if ((long)w.HWND != window.ToInt64()) continue;
                string url = w.LocationURL ?? "", name = w.LocationName ?? "";
                if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || !u.IsFile) continue; // This PC, the bin and so on
                count++;
                only = u.LocalPath;
                // Every tab reports the same window. The one in front is the one in the title.
                if (title == name || title.StartsWith(name + " - ", StringComparison.CurrentCulture) || title.StartsWith(name + " and ", StringComparison.CurrentCulture) || title.StartsWith(u.LocalPath, StringComparison.OrdinalIgnoreCase)) return only;
            }
            catch { }
        }
        return count == 1 && title.Length > 0 && only is not null && title.Contains(Path.GetFileName(only.TrimEnd('\\')), StringComparison.CurrentCultureIgnoreCase) ? only : null;
    }

    private static string NameOf(string path) => Names.GetOrAdd(path, p =>
    {
        if (Path.GetFileName(p).Equals("explorer.exe", StringComparison.OrdinalIgnoreCase)) return "File Explorer"; // it calls itself Windows Explorer
        try { if (FileVersionInfo.GetVersionInfo(p).FileDescription is { Length: > 0 and < 60 } d) return d.Trim(); } catch { }
        return Path.GetFileNameWithoutExtension(p);
    });
}
