using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace Rose;

public partial class App : Application
{
    private const int HotkeyId = 1;
    private static readonly string Names = @"Local\Rose" + (Settings.IsTest ? ".Test" : "");

    private Mutex? _instance;
    private Forms.NotifyIcon? _tray;
    private SettingsWindow? _settingsWindow;
    private TrayFlyout? _flyout;
    private DateTime _flyoutClosedAt;
    private HwndSource? _messages;
    private Native.WinEventProc? _onWindow; // held so it isn't collected while Windows has it
    private readonly List<IntPtr> _hooks = new();
    private readonly DispatcherTimer _look = new() { Interval = TimeSpan.FromMilliseconds(130) };
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(15) };
    private readonly Finder _finder = new();
    private readonly Dictionary<string, DateTime> _left = new();
    private int _turn;

    public Settings Settings { get; private set; } = new();
    public Store Store { get; private set; } = null!;
    public Here Here { get; private set; } = Here.Nowhere;
    public IntPtr Window { get; private set; }
    public Bead Bead { get; private set; } = null!;
    public Panel Panel { get; private set; } = null!;
    public bool ShortcutFailed { get; private set; }
    public static new App Current => (App)Application.Current;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        FitToScreen.Start();
        DispatcherUnhandledException += (_, args) => { Log(args.Exception); args.Handled = true; };
        TaskScheduler.UnobservedTaskException += (_, args) => { Log(args.Exception); args.SetObserved(); };

        _instance = new Mutex(true, Names + ".SingleInstance", out var first);
        if (!first)
        {
            try { EventWaitHandle.OpenExisting(Names + ".Show").Set(); } catch { }
            Shutdown();
            return;
        }
        Listen(".Show", () => Panel.Open(null));
        Listen(".Settings", OpenSettings);
        Listen(".Quit", Quit); // Buffet uses this around updates

        var firstRun = !Settings.Exists;
        Settings = Settings.Load();
        if (Settings.IsTest) Icons.Folder = Path.Combine(Settings.Folder, "site icons");
        if (StorePackage.IsStoreBuild && !Settings.WelcomeDone)
        {
            Palette.Apply(Resources);
            var hello = new WelcomeWindow();
            if (hello.ShowDialog() != true) { Shutdown(); return; } // asked again next time
            Settings.WelcomeDone = true;
            StartupEntry.Set(Settings.StartWithWindows = hello.WithWindows);
            Settings.Save();
        }
        if (!OpenStore()) { Shutdown(); return; }
        // Somebody who already has notes knows what they're for.
        if (!Settings.IntroDone && Settings.IntroNote is null && Store.Notes.Any()) Settings.IntroDone = true;
        if (firstRun) Settings.Save();
        Palette.Apply(Resources);
        SystemEvents.UserPreferenceChanged += (_, _) => Dispatcher.BeginInvoke(() => { Palette.Apply(Resources); UpdateTray(); });
        SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.BeginInvoke(() => { Bead.Place(); Panel.Hide(); });
        SessionEnding += (_, _) => Panel.SaveNow();

        _messages = new HwndSource(new HwndSourceParameters("RoseMessages") { Width = 0, Height = 0, WindowStyle = 0 });
        _messages.AddHook((IntPtr _, int msg, IntPtr _, IntPtr _, ref bool handled) =>
        {
            if (msg == Native.WM_HOTKEY) { handled = true; if (Panel.IsOpen) Panel.Close2(); else OpenHere(); }
            return IntPtr.Zero;
        });

        _tray = new Forms.NotifyIcon { Visible = true, Text = "Rose" };
        _tray.MouseUp += (_, a) =>
        {
            if (a.Button == Forms.MouseButtons.Left) Panel.Open(null);
            else if (a.Button == Forms.MouseButtons.Right) ToggleFlyout(Forms.Cursor.Position);
        };
        UpdateTray();

        Bead = new Bead();
        Panel = new Panel();
        Icons.Arrived += () => Dispatcher.BeginInvoke(Refresh);
        RegisterShortcut();
        _inbox = new Inbox(Names, Settings.IsTest, TakeIn);

        _onWindow = (_, _, hwnd, obj, child, _, _) =>
        {
            if (obj != 0 || child != 0 || (hwnd != Window && hwnd != Native.GetForegroundWindow())) return;
            // Several come at once when a tab changes. Some apps never stop, with a clock or a spinner in the title: those get a slower look.
            var busy = hwnd == Window && Environment.TickCount64 - _looked < 1500;
            if (busy && _look.IsEnabled) return;
            _look.Stop(); _look.Interval = TimeSpan.FromMilliseconds(busy ? 1200 : 130); _look.Start();
        };
        foreach (var ev in new uint[] { 0x0003 /* in front */, 0x800C /* title */, 0x0017 /* restored */ })
            _hooks.Add(Native.SetWinEventHook(ev, ev, IntPtr.Zero, _onWindow, 0, 0, 0x2 /* not our own */));
        _look.Tick += async (_, _) => { _look.Stop(); await LookNow(); };
        _tick.Tick += (_, _) => Tick();
        _again.Tick += (_, _) => { _again.Stop(); if (!Settings.IntroDone && Settings.IntroNote is null) _ = LookNow(); };
        _tick.Start();
        Store.Prune(DateTime.Now);
        Refresh();
        Bead.Place();
        _ = LookNow();
        if (Settings.IntroDone && !StorePackage.StartedAtSignIn(e.Args)) Panel.Open(null);
    }

    private bool OpenStore()
    {
        while (true)
        {
            try
            {
                Store?.Dispose();
                Store = new Store(Settings.Notes);
                Store.ChangedOutside += () => Dispatcher.BeginInvoke(() => { if (Panel.IsEditing) return; Store.Load(); Refresh(); });
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log(ex);
                if (MessageBox.Show($"Rose can't open its notes folder:\n{Settings.Notes}\n\nIf it's on another drive, connect it and press OK to try again.", "Rose", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return false;
            }
        }
    }

    public void MoveNotes(string? folder) { Panel.SaveNow(); var before = Settings.NotesFolder; Settings.NotesFolder = folder; if (!OpenStore()) { Settings.NotesFolder = before; OpenStore(); } SaveSettings(); }

    private void Listen(string name, Action act)
    {
        var ev = new EventWaitHandle(false, EventResetMode.AutoReset, Names + name);
        new Thread(() => { while (ev.WaitOne()) Dispatcher.BeginInvoke(act); }) { IsBackground = true }.Start();
    }

    // Where the person is

    /// <summary>
    /// Makes sure the place is up to date before anything is written there. Straight after switching windows it may not be yet,
    /// and the note would end up in the app that was just left.
    /// </summary>
    public async Task Settle()
    {
        // One look can be overtaken by another, so what counts is the answer being for the window that's in front.
        for (var i = 0; i < 12; i++)
        {
            var w = Native.GetForegroundWindow();
            if (!IsPlace(w) || (w == Window && _looking == 0 && !_look.IsEnabled && !_answer.AskAgain)) return;
            _look.Stop();
            await LookNow();
            if (w != Window || _answer.AskAgain) await Task.Delay(i < 3 ? 60 : 300);
        }
    }

    public async void NewHere() { await Settle(); Panel.Open(New()); }
    public async void OpenHere() { if (!Panel.IsOpen) await Settle(); Panel.Open(null); }

    public async Task LookNow()
    {
        _looking++;
        try { await Look(); } finally { _looking--; }
    }

    /// <summary>The taskbar, Start and Alt+Tab come and go on the way somewhere, and so does Rose. They aren't places.</summary>
    private static bool IsPlace(IntPtr w)
    {
        Native.GetWindowThreadProcessId(w, out var pid);
        return w != IntPtr.Zero && pid != Environment.ProcessId && Native.ClassOf(w) is not ("Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "NotifyIconOverflowWindow" or "XamlExplorerHostIslandWindow" or "ForegroundStaging" or "Windows.UI.Core.CoreWindow" or "MultitaskingViewFrame");
    }

    private int _looking;
    private long _looked;
    private int _waking;
    private Here _answer = Here.Nowhere;
    public bool Quitting { get; private set; }
    private Inbox? _inbox;

    /// <summary>Text sent by Kimchi. It's put where the person is, without opening anything: they're in the middle of something else.</summary>
    private async Task<bool> TakeIn(string text) => await (await Dispatcher.InvokeAsync(async () =>
    {
        await Settle();
        var n = New(x => { x.Quote = text; Drops.Source(x, Here); });
        Refresh();
        return n.Path is not null;
    }));

    private async Task Look()
    {
        var turn = ++_turn;
        var w = Native.GetForegroundWindow();
        if (!IsPlace(w)) return;
        var here = await _finder.LookAsync(w);
        if (turn != _turn) return;
        _answer = here;
        if (w != Window) _waking = 0;
        if (here.AskAgain && ++_waking <= 6) { _look.Stop(); _look.Interval = TimeSpan.FromMilliseconds(350 * _waking); _look.Start(); if (w == Window) return; }
        else if (!here.AskAgain) _waking = 0;
        var moved = !here.Places.SequenceEqual(Here.Places);
        if (moved)
        {
            foreach (var n in Store.Notes.Where(n => n.Clear.When == ClearWhen.Leave && Here.Has(n.Pin) && !here.Has(n.Pin))) _left[n.Id] = DateTime.Now;
            foreach (var n in Store.Notes.Where(n => here.Has(n.Pin))) _left.Remove(n.Id); // back again, so it wasn't really leaving
        }
        Window = w;
        _looked = Environment.TickCount64;
        Here = here;
        Bead.Place();
        if (moved) Refresh();
        if (moved) Bead.LetGo();
        Intro();
    }

    public List<Note> Mine => Store.Notes.Where(n => !n.PutAway && Here.Has(n.Pin)).ToList();
    public List<Note> Everywhere => Store.Notes.Where(n => !n.PutAway && n.Pin == Here.Everywhere).ToList();

    /// <summary>Hides a note until it's wanted.</summary>
    public void HideUntil(Note n, DateTime until) { Panel.SaveNow(); (n.Hidden, n.Due) = (DateTime.Now, until); Store.Save(n); Refresh(); }
    public void BringBack(Note n) { (n.Hidden, n.Due) = (null, null); Store.Save(n); Refresh(); }

    public void Refresh() { Bead.Refresh(); Panel.Refresh(); }

    // Notes

    /// <summary>Starts a note for where the person is. It isn't written down until there's something in it.</summary>
    public Note New(Action<Note>? fill = null)
    {
        var n = new Note { Clear = Settings.ClearAfterDays > 0 ? ClearRule.At(DateTime.Now.AddDays(Settings.ClearAfterDays)) : ClearRule.Never };
        Pin(n, Here.Places.Count > 0 ? Here.Places[0] : null);
        fill?.Invoke(n);
        Store.Add(n);
        if (!n.IsEmpty) FetchIcon(n);
        return n;
    }

    public void Pin(Note n, Place? p)
    {
        n.Pin = p?.Key ?? Here.Everywhere;
        n.PinName = p?.Name ?? "";
        n.App = p is null ? "" : Here.ProgramPath;
    }

    /// <summary>A site is only contacted once there's a note on it.</summary>
    public void FetchIcon(Note n) { if (Here.Url is { } url && Here.Has(n.Pin) && n.Pin != Here.Everywhere) _ = Icons.FetchAsync(url); }

    public void Done(Note n) { Panel.SaveNow(); Store.Clear(n); Refresh(); }

    public void Opened(Note n)
    {
        if (n.Clear is not { When: ClearWhen.Opens, Opens: > 0 } c) return;
        n.Clear = c with { Opens = c.Opens - 1 };
        Store.Save(n);
    }

    public void Sweep()
    {
        var gone = Store.Sweep(DateTime.Now, n => _left.TryGetValue(n.Id, out var at) && DateTime.Now - at > TimeSpan.FromMinutes(2));
        foreach (var n in gone) _left.Remove(n.Id);
        if (gone.Count > 0) Refresh();
    }

    private DateTime _pruned = DateTime.Now;
    private readonly DispatcherTimer _again = new() { Interval = TimeSpan.FromSeconds(3) };

    private void Tick()
    {
        foreach (var n in Store.Notes.Where(n => n.Due <= DateTime.Now).ToList())
        {
            if (n.Hidden is not null) n.Order = DateTime.UtcNow.Ticks; // back at the top, as it's been out of sight
            (n.Hidden, n.Due) = (null, null);
            // It shouldn't clear itself the moment it's wanted.
            if (n.Clear.When == ClearWhen.Time && n.Clear.Until < DateTime.Now.AddDays(1)) n.Clear = ClearRule.At(DateTime.Now.AddDays(1));
            Store.Save(n);
            Bead.Ring(n);
        }
        if (!Panel.IsOpen) Sweep(); // nothing vanishes while it's being looked at
        if (Store.Problem is not null && !Panel.IsOpen) foreach (var n in Store.Notes.Concat(Store.ClearedNotes).ToList()) if (!Store.Save(n)) break;
        if (DateTime.Now - _pruned > TimeSpan.FromHours(12)) { _pruned = DateTime.Now; Store.Prune(DateTime.Now); }
        Bead.Place(); // a video may have gone full screen without telling anyone
    }

    /// <summary>Goes back to where a note came from.</summary>
    public void GoTo(Note n)
    {
        try
        {
            if (n.Source is not { Length: > 0 } s) return;
            if (Uri.TryCreate(s, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" && u is not null)
                Process.Start(new ProcessStartInfo(Links.ToQuote(s, n.Quote)) { UseShellExecute = true });
            else if (Directory.Exists(s)) Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { s } });
            else Native.EnumWindows((h, _) =>
            {
                if (!Native.IsWindowVisible(h) || Native.TitleOf(h).Length == 0 || !Native.PathOf(h).Equals(s, StringComparison.OrdinalIgnoreCase)) return true;
                if (n.SourceName is { Length: > 0 } name && Titles.IsOffice(Path.GetFileNameWithoutExtension(s)) && !Native.TitleOf(h).Contains(name, StringComparison.CurrentCultureIgnoreCase)) return true;
                if (Native.IsIconic(h)) Native.ShowWindow(h, 9);
                Native.SetForegroundWindow(h);
                return false;
            }, IntPtr.Zero);
            Panel.Close2();
        }
        catch (Exception ex) { Log(ex); }
    }

    // Somebody new

    private Ask? _ask;
    private bool _away = true; // they've been somewhere else since writing their first note
    public bool Asking => _ask is not null;

    /// <summary>Asks one question about whatever's open next. Used the first time Rose runs, and from settings.</summary>
    public void StartIntro()
    {
        if (Panel.IsOpen) Panel.Close2();
        (Settings.IntroDone, Settings.IntroNote) = (false, null);
        Settings.Save();
        Intro();
    }

    /// <summary>Whether a place is worth asking about. The desktop isn't, and nor is Buffet, which has just installed Rose.</summary>
    private static bool Askable(Here h) => h.Places.Count > 0 && !h.Program.Equals("Buffet", StringComparison.OrdinalIgnoreCase) && !(h.Program.Equals("explorer", StringComparison.OrdinalIgnoreCase) && h.Folder is null);

    /// <summary>Called whenever the place may have changed, until the intro is over.</summary>
    private void Intro()
    {
        if (Settings.IntroDone || Quitting) return;
        if (Settings.IntroNote is null)
        {
            // A browser that has only just started can't say which page is open for a while, and nothing says when it can.
            if (_ask is null && !Askable(Here)) { _again.Stop(); _again.Start(); } else _again.Stop();
            if (!Settings.ShowBead || Panel.IsOpen || !Askable(Here) || Native.FillsScreen(Window)) { CloseAsk(); return; }
            _ask ??= new Ask();
            Bead.Place(); // out of the way
            _ask.About(Here);
            return;
        }
        // Their first note. It proves its point when they leave and come back.
        if (Store.Notes.FirstOrDefault(n => n.Id == Settings.IntroNote) is not { } note) { EndIntro(); return; }
        if (!Here.Has(note.Pin)) { if (Here.Places.Count > 0) _away = true; return; }
        if (!_away || note.PutAway || !Bead.IsVisible) return;
        EndIntro();
        Bead.Welcome();
    }

    public void Answered(string said, Place place, string program)
    {
        var n = New(x => { x.Text = said; (x.Pin, x.PinName, x.App) = (place.Key, place.Name, program); });
        Settings.IntroNote = n.Id;
        Settings.Save();
        _away = !Here.Has(place.Key);
        CloseAsk();
        Refresh();
        Native.SetForegroundWindow(Window); // back to what they were doing
    }

    public void EndIntro() { (Settings.IntroDone, Settings.IntroNote) = (true, null); Settings.Save(); CloseAsk(); }
    private void CloseAsk() { if (_ask is not { } a) return; _ask = null; a.Close(); Bead.Place(); }

    private int _opens;
    /// <summary>A line to go under the notes when the list opens, the first time it's any use. Null nearly always.</summary>
    public string? WorthSaying()
    {
        if (!Settings.IntroDone || (Settings.ToldLater && Settings.ToldClears)) return null;
        var shown = Mine.Concat(Everywhere).ToList();
        string? said = null;
        if (!Settings.ToldClears && shown.Any(n => n.Clear is { When: ClearWhen.Time } c && c.Until < DateTime.Now.AddDays(1) && n.Created < DateTime.Now.AddDays(-1)))
            (Settings.ToldClears, said) = (true, "One of these clears itself within a day. Open it to keep it for longer.");
        else if (!Settings.ToldLater && shown.Count > 0 && ++_opens >= 3)
            (Settings.ToldLater, said) = (true, "Not now? Open a note and press Later to hide it until you want it.");
        if (said is not null) Settings.Save();
        return said;
    }
    // Settings, tray and quitting

    public void RegisterShortcut()
    {
        SuspendShortcut();
        ShortcutFailed = !(Shortcuts.TryParse(Settings.Shortcut, out var mods, out var key) && Native.RegisterHotKey(_messages!.Handle, HotkeyId, mods | Native.MOD_NOREPEAT, key));
    }

    public void SuspendShortcut() => Native.UnregisterHotKey(_messages!.Handle, HotkeyId);

    public void SaveSettings() { Settings.Save(); Bead.Place(); Bead.Protect(); Panel.Protect(); Refresh(); }

    public void OpenSettings()
    {
        _flyout?.Close();
        if (_settingsWindow is null) { _settingsWindow = new SettingsWindow(); _settingsWindow.Closed += (_, _) => _settingsWindow = null; }
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    private void UpdateTray() { if (_tray is not null) _tray.Icon = IconStore.Tray(true); }

    private void ToggleFlyout(System.Drawing.Point at)
    {
        if (_flyout is not null) { _flyout.Close(); return; }
        if ((DateTime.UtcNow - _flyoutClosedAt).TotalMilliseconds < 300) return;
        _flyout = new TrayFlyout(at);
        _flyout.Closed += (_, _) => { _flyout = null; _flyoutClosedAt = DateTime.UtcNow; };
        _flyout.Show();
    }

    public void Quit() { Panel?.SaveNow(); Quitting = true; Shutdown(); }

    protected override void OnExit(ExitEventArgs e)
    {
        _inbox?.Dispose();
        Panel?.SaveNow();
        foreach (var h in _hooks) Native.UnhookWinEvent(h);
        if (_messages is not null) SuspendShortcut();
        Store?.Dispose();
        if (_tray is not null) { _tray.Visible = false; _tray.Dispose(); }
        _instance?.Dispose();
        base.OnExit(e);
    }

    /// <summary>Errors go to rose.log beside the settings. Never what's in a note, only what went wrong.</summary>
    public static void Log(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(Settings.Folder);
            var path = Path.Combine(Settings.Folder, "rose.log");
            if (File.Exists(path) && new FileInfo(path).Length > 512 * 1024) File.Move(path, path + ".old", overwrite: true);
            File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {ex}\n\n");
        }
        catch { }
    }
}
