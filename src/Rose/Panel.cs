using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Rose;

/// <summary>The notes, opened out. Clicking anywhere else closes it.</summary>
public sealed class Panel : Window
{
    private readonly App _app = App.Current;
    private readonly StackPanel _list = new() { Margin = new Thickness(12, 0, 12, 14) };
    private readonly ScrollViewer _scroll;
    private readonly TextBox _find;
    private readonly TextBlock _sub = Ui.Text("", 12, "Ink2");
    private readonly TextBlock _problem = Ui.Text("", 12);
    private readonly DispatcherTimer _save = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly HashSet<Note> _dirty = new();
    private readonly HashSet<string> _counted = new();
    private bool _elsewhere, _cleared, _later, _menu;
    private Note? _show;

    public bool IsOpen { get; private set; }
    public bool IsEditing => _dirty.Count > 0 || (IsOpen && Keyboard.FocusedElement is TextBox { Tag: Note });

    public Panel()
    {
        Title = "Rose"; Width = 340; Height = 600;
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true;
        SetResourceReference(BackgroundProperty, "Paper"); SetResourceReference(BorderBrushProperty, "Line"); BorderThickness = new Thickness(1);

        var top = new DockPanel { Margin = new Thickness(16, 10, 8, 8) };
        foreach (var (g, name, go) in new (string, string, Action)[] { (Ui.Close, "Close (Esc)", Close2), (Ui.Plus, "New note here (Ctrl+N)", () => Open(_app.New())), (Ui.Gear, "Settings", () => { Close2(); _app.OpenSettings(); }) })
        {
            var b = Ui.Button(Ui.Glyph(g, g == Ui.Close ? 11 : 15, "Ink"), name, go, "Icon");
            DockPanel.SetDock(b, Dock.Right); top.Children.Add(b);
        }
        top.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { Ui.Text("Notes", 15, bold: true), _sub } });

        _find = new TextBox { Style = (Style)FindResource("Find"), Margin = new Thickness(12, 0, 12, 4), Tag = "Search all notes" };
        AutomationProperties.SetName(_find, "Search all notes");
        _find.TextChanged += (_, _) => Fill();
        _problem.TextWrapping = TextWrapping.Wrap; _problem.TextTrimming = TextTrimming.None; _problem.Margin = new Thickness(16, 6, 16, 6);
        _scroll = new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        var all = new DockPanel();
        foreach (FrameworkElement e in new FrameworkElement[] { top, _find, _problem }) { DockPanel.SetDock(e, Dock.Top); all.Children.Add(e); }
        all.Children.Add(_scroll);
        Content = all;

        _save.Tick += (_, _) => SaveNow();
        Deactivated += (_, _) => { if (!_menu) Close2(); };
        AllowDrop = true;
        Drop += (_, e) => { e.Handled = true; Drops.Take(e.Data); };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var h = new WindowInteropHelper(this).Handle;
        Native.SetWindowLongPtr(h, -20, Native.GetWindowLongPtr(h, -20) | 0x80);
        var round = 2; Native.DwmSetWindowAttribute(h, 33, ref round, sizeof(int));
        Protect();
    }

    public void Protect() { var h = new WindowInteropHelper(this).Handle; if (h != IntPtr.Zero) Native.SetWindowDisplayAffinity(h, _app.Settings.HideFromSharing ? 0x11u : 0u); }

    /// <param name="show">The note to go to and mark, if there is one.</param>
    public void Open(Note? show)
    {
        _show = show;
        if (_find.Text.Length > 0) _find.Text = "";
        if (show is not null && !_app.Here.Has(show.Pin) && show.Pin != Here.Everywhere) _elsewhere = true;
        if (!IsOpen)
        {
            IsOpen = true;
            _counted.Clear();
            if (show is not null) _counted.Add(show.Id);
            _app.Bead.Hide();
            var h = new WindowInteropHelper(this).EnsureHandle();
            var (_, work, scale) = Native.ScreenOf(_app.Window);
            int gap = (int)(10 * scale), w = (int)(Width * scale), tall = Math.Min(work.Height - gap * 2, (int)(900 * scale));
            Native.SetWindowPos(h, IntPtr.Zero, work.Left, work.Top, 0, 0, 0x0001 | 0x0004 | 0x0010); // to that screen first, for its scaling
            Native.SetWindowPos(h, IntPtr.Zero, _app.Settings.OnRight ? work.Right - gap - w : work.Left + gap, work.Top + gap, w, tall, 0x0004 | 0x0010);
            Fill();
            Show();
            if (!Ui.Still)
            {
                var slide = new TranslateTransform(); ((FrameworkElement)Content).RenderTransform = slide;
                slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(_app.Settings.OnRight ? 24 : -24, 0, TimeSpan.FromMilliseconds(170)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
                BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(110)));
            }
        }
        else Fill();
        Activate();
        Native.SetForegroundWindow(new WindowInteropHelper(this).Handle);
        if (show is null) _scroll.ScrollToTop();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (_list.Children.OfType<FrameworkElement>().FirstOrDefault(c => c.Tag == show && show is not null) is not { } card) { _find.Focus(); return; }
            card.BringIntoView();
            if (Boxes(card).FirstOrDefault() is { } box) { box.Focus(); box.CaretIndex = box.Text.Length; }
        });
    }

    /// <summary>Puts the panel away. (Close would end the window for good.)</summary>
    public void Close2()
    {
        if (!IsOpen) return;
        SaveNow();
        IsOpen = false;
        _show = null; _elsewhere = _cleared = _later = false;
        Hide();
        if (_app.Store.Notes.Any(n => !n.IsEmpty && _app.Here.Has(n.Pin))) _app.Tell(Tour.Did.Wrote);
        foreach (var n in _app.Store.Notes.Where(n => n.IsEmpty).ToList()) _app.Store.Drop(n);
        _app.Sweep();
        _app.Bead.Refresh();
        _app.Bead.Place();
        _ = _app.LookNow();
    }

    public void SaveNow()
    {
        _save.Stop();
        foreach (var n in _dirty.ToList()) if (_app.Store.Save(n)) _dirty.Remove(n);
        _problem.Text = _app.Store.Problem ?? "";
        _problem.Visibility = _problem.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_dirty.Count > 0) _save.Start(); // keep trying
    }

    public void Refresh() { if (IsOpen && !IsEditing) Fill(); }

    // What's in it

    private void Fill()
    {
        var at = _scroll.VerticalOffset;
        var here = _app.Here;
        _list.Children.Clear();
        _sub.Text = here.Host is { } host ? "On " + host : here.Program.Length > 0 && here.Places.Count > 0 ? "In " + here.AppName : "Everywhere";
        _problem.Visibility = _problem.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        List<Note> mine = _app.Mine, all = _app.Everywhere, rest = _app.Store.Notes.Where(n => !n.PutAway).Except(mine).Except(all).ToList(), laid = _app.Store.Notes.Where(n => n.PutAway).OrderBy(n => n.Due).ToList(), gone = _app.Store.ClearedNotes.ToList();

        if (_find.Text.Trim() is { Length: > 0 } words)
        {
            bool Hit(Note n) => words.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => $"{n.Text}\n{n.Quote}\n{n.File}\n{n.PinName}\n{n.SourceName}\n{Here.NameOf(n.Pin)}".Contains(w, StringComparison.CurrentCultureIgnoreCase));
            var found = _app.Store.Notes.Where(Hit).ToList();
            Head(null, found.Count == 0 ? "Nothing found" : $"{found.Count} found", null);
            foreach (var n in found.Take(60)) _list.Children.Add(Card(n));
            var old = gone.Where(Hit).Take(30).ToList();
            if (old.Count > 0) { Head(null, "Cleared", null); foreach (var n in old) _list.Children.Add(Gone(n)); }
            return;
        }

        if (here.Places.Count > 0)
        {
            Head(Icons.For(here.Places[0].Key, here.ProgramPath), here.Name, null);
            foreach (var n in mine) _list.Children.Add(Card(n));
            if (mine.Count == 0) { var t = Ui.Text("Nothing here yet. Press + or drop something in.", 13, "Ink2"); t.TextWrapping = TextWrapping.Wrap; t.Margin = new Thickness(2, 2, 2, 8); _list.Children.Add(t); }
        }
        if (all.Count > 0) { Head(null, "Everywhere", null, everywhere: true); foreach (var n in all) _list.Children.Add(Card(n)); }
        if (laid.Count > 0) { Head(null, $"Later ({laid.Count})", () => { _later = !_later; Fill(); }, open: _later); if (_later) foreach (var n in laid.Take(100)) _list.Children.Add(Away(n)); }
        if (rest.Count > 0) { Head(null, $"Somewhere else ({rest.Count})", () => { _elsewhere = !_elsewhere; Fill(); }, open: _elsewhere); if (_elsewhere) foreach (var n in rest.Take(100)) _list.Children.Add(Card(n)); }
        if (gone.Count > 0) { Head(null, $"Cleared ({gone.Count})", () => { _cleared = !_cleared; Fill(); }, open: _cleared); if (_cleared) foreach (var n in gone.Take(60)) _list.Children.Add(Gone(n)); }
        _scroll.ScrollToVerticalOffset(at);
    }

    private void Head(ImageSource? icon, string name, Action? toggle, bool everywhere = false, bool open = false)
    {
        FrameworkElement h;
        if (toggle is not null)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Children = { Ui.Glyph(open ? Ui.Down : Ui.Right, 10), Ui.Text(name, 12, "Ink2", bold: true) } };
            ((FrameworkElement)row.Children[0]).Margin = new Thickness(0, 0, 8, 0);
            h = Ui.Button(row, name, toggle); ((Button)h).ToolTip = null; h.HorizontalAlignment = HorizontalAlignment.Left; h.Margin = new Thickness(-4, 8, 0, 4);
        }
        else { h = icon is null && !everywhere ? Ui.Text(name, 12, "Ink2", bold: true) : Ui.Heading(icon, name, everywhere); h.Margin = new Thickness(2, 12, 2, 8); }
        _list.Children.Add(h);
    }

    private FrameworkElement Card(Note n)
    {
        var inside = new StackPanel();
        var card = new Border { Child = inside, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 8), Tag = n };
        card.SetResourceReference(Border.BackgroundProperty, "Surface");
        void Edge(bool on) => card.SetResourceReference(Border.BorderBrushProperty, on ? "Ink" : "Line");
        Edge(n == _show);
        card.IsKeyboardFocusWithinChanged += (_, e) => Edge((bool)e.NewValue);

        if (n.Quote is not null)
        {
            var q = Ui.Text(n.Quote.Length > 600 ? n.Quote[..600].TrimEnd() + "…" : n.Quote); q.TextWrapping = TextWrapping.Wrap; q.TextTrimming = TextTrimming.None;
            var bar = new Border { Child = q, BorderThickness = new Thickness(2, 0, 0, 0), Padding = new Thickness(10, 0, 0, 0), Margin = new Thickness(12, 11, 12, 0) };
            bar.SetResourceReference(Border.BorderBrushProperty, "Ink"); inside.Children.Add(bar);
        }
        if (n.File is not null)
        {
            var there = File.Exists(n.File) || Directory.Exists(n.File);
            var row = new DockPanel { Children = { Ui.Glyph(Ui.File, 15), Ui.Text(Path.GetFileName(n.File.TrimEnd('\\')) + (there ? "" : " (moved or deleted)")) } }; ((FrameworkElement)row.Children[0]).Margin = new Thickness(0, 0, 8, 0);
            var b = Ui.Button(row, there ? "Show in folder" : "This file has been moved or deleted", () => { if (File.Exists(n.File) || Directory.Exists(n.File)) Process.Start(new ProcessStartInfo("explorer.exe") { Arguments = $"/select,\"{n.File}\"" }); }, "Quiet");
            b.HorizontalContentAlignment = HorizontalAlignment.Left; b.Margin = new Thickness(12, 11, 12, 0); inside.Children.Add(b);
        }
        if (_app.Store.PictureOf(n) is { } pic) inside.Children.Add(Picture(pic));
        if (n.Source is not null)
        {
            var from = Ui.Text("from " + (n.SourceName is { Length: > 0 } s ? s : n.Source), 12, "Ink2"); from.TextDecorations = TextDecorations.Underline;
            var b = Ui.Button(from, "Go back to where this came from", () => _app.GoTo(n)); b.HorizontalAlignment = HorizontalAlignment.Left; b.Margin = new Thickness(18, 3, 12, 0); inside.Children.Add(b);
        }

        var tick = Ui.Tick(n, () => _app.Done(n)); tick.VerticalAlignment = VerticalAlignment.Top; tick.Margin = new Thickness(5, 4, 0, 0); DockPanel.SetDock(tick, Dock.Left);
        var box = new TextBox { Style = (Style)FindResource("Words"), Text = n.Text, Tag = n, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MaxLength = 200_000 };
        AutomationProperties.SetName(box, "Note"); box.SpellCheck.IsEnabled = true;
        inside.Children.Add(new DockPanel { Children = { tick, box } });
        var live = new WrapPanel { Margin = new Thickness(12, 0, 12, 4) }; inside.Children.Add(live);
        void Live()
        {
            live.Children.Clear();
            foreach (var s in Lines.Sums(n.Text).Take(8)) live.Children.Add(Chip(null, s));
            if (n.Due is { } due) live.Children.Add(Chip(Ui.Bell, "Reminder " + (due.Date == DateTime.Today ? "" : due.Date == DateTime.Today.AddDays(1) ? "tomorrow " : due.ToString("ddd d MMM ")) + due.ToString("HH:mm")));
        }
        Live();

        var foot = new DockPanel { Margin = new Thickness(7, 0, 5, 5), LastChildFill = false };
        var pinIcon = _app.Here.Has(n.Pin) || n.Pin == Here.Everywhere ? null : Icons.For(n.Pin, n.App);
        var pin = Foot(n.Pin == Here.Everywhere ? Ui.Globe : Ui.Pin, pinIcon, PinWords(n), "Change where this shows", b => Menu(b, PinMenu(n)));
        ((TextBlock)((StackPanel)pin.Content).Children[1]).MaxWidth = 88;
        var when = Foot(Ui.Clock, null, Stay(n), "Choose when it clears itself", b => Menu(b, ClearMenu(n)));
        DockPanel.SetDock(when, Dock.Right); DockPanel.SetDock(pin, Dock.Left);
        Button? down = null; down = Ui.Button(Ui.Text("Later", 12, "Ink2"), "Hide until later", () => Menu(down!, LaterMenu(n))); DockPanel.SetDock(down, Dock.Right); down.Padding = new Thickness(7, 3, 7, 3);
        if (_app.Store.Versions(n).Count > 0) { var h = Foot(Ui.History, null, null, "Earlier versions", b => Menu(b, OldMenu(n))); DockPanel.SetDock(h, Dock.Right); foot.Children.Add(h); }
        foot.Children.Add(down); foot.Children.Add(when); foot.Children.Add(pin); inside.Children.Add(foot);

        var before = n.Text;
        box.GotKeyboardFocus += (_, _) => { before = n.Text; if (_counted.Add(n.Id)) { _app.Opened(n); ((TextBlock)((StackPanel)when.Content).Children[1]).Text = Stay(n); } };
        box.TextChanged += (_, _) =>
        {
            if (box.Text == n.Text) return;
            var (was, now) = (Lines.Due(n.Text, DateTime.Now), Lines.Due(box.Text, DateTime.Now));
            var first = n.IsEmpty;
            n.Text = box.Text;
            if (was != now) n.Due = now; // only when the time itself was changed, or a reminder that's been and gone would come back
            _dirty.Add(n); _save.Stop(); _save.Start(); Live();
            if (first) _app.FetchIcon(n);
        };
        box.LostKeyboardFocus += (_, _) => { if (n.Text != before) { _app.Store.KeepVersion(n, before); before = n.Text; SaveNow(); } };
        return card;
    }

    private static FrameworkElement Chip(string? glyph, string words)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        if (glyph is not null) { var g = Ui.Glyph(glyph, 12); g.Margin = new Thickness(0, 0, 6, 0); row.Children.Add(g); }
        row.Children.Add(Ui.Text(words, 12, bold: glyph is null));
        var b = new Border { Child = row, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), Padding = new Thickness(8, 2, 8, 3), Margin = new Thickness(0, 0, 6, 5) };
        b.SetResourceReference(Border.BackgroundProperty, "Paper"); b.SetResourceReference(Border.BorderBrushProperty, "Line");
        return b;
    }

    private static Button Foot(string glyph, ImageSource? icon, string? words, string name, Action<Button> click)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Children = { icon is null ? Ui.Glyph(glyph, 13) : new Image { Source = icon, Width = 14, Height = 14 } } };
        if (words is not null) { ((FrameworkElement)row.Children[0]).Margin = new Thickness(0, 0, 6, 0); row.Children.Add(Ui.Text(words, 12, "Ink2")); }
        Button? b = null; b = Ui.Button(row, words is null ? name : $"{words}. {name}", () => click(b!)); b.ToolTip = name;
        return b;
    }

    private FrameworkElement Picture(string path)
    {
        var img = new Image { MaxHeight = 150, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left };
        try { var s = new BitmapImage(); s.BeginInit(); s.CacheOption = BitmapCacheOption.OnLoad; s.DecodePixelWidth = 560; s.UriSource = new Uri(path); s.EndInit(); s.Freeze(); img.Source = s; } catch (Exception ex) { App.Log(ex); }
        var b = Ui.Button(img, "Open the picture", () => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })); b.HorizontalAlignment = HorizontalAlignment.Left; b.Margin = new Thickness(8, 9, 8, 0);
        return b;
    }

    /// <summary>When it clears or, for one that's kept, how old it is.</summary>
    private static string Stay(Note n) => n.Clear.When == ClearWhen.Never ? Later.Age(n.Created, DateTime.Now) : n.Clear.Describe(DateTime.Now);

    private FrameworkElement Away(Note n)
    {
        var up = Ui.Button(Ui.Text("Bring back", 12), "Bring it back now: " + n.Title, () => { _show = n; _app.BringBack(n); }); up.ToolTip = null; up.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(up, Dock.Right);
        return new DockPanel { Margin = new Thickness(4, 3, 0, 7), Children = { up, new StackPanel { Children = { Ui.Text(n.Title, 13, bold: true), Ui.Text($"{Later.Back(n.Due!.Value, DateTime.Now)}. {Later.Age(n.Created, DateTime.Now)}.", 12, "Ink2") } } } };
    }

    private IEnumerable<object> LaterMenu(Note n)
    {
        yield return new MenuItem { Header = "Hide it until", IsEnabled = false };
        foreach (var (name, when) in Later.Times(DateTime.Now)) yield return Item(name, false, () => { _show = null; _app.HideUntil(n, when); Fill(); }, when.Date == DateTime.Today ? when.ToString("HH:mm") : when.ToString(when < DateTime.Now.AddDays(300) ? "ddd d MMM" : "d MMM yyyy"));
    }

    private FrameworkElement Gone(Note n)
    {
        var back = Ui.Button(Ui.Text("Put back", 12), "Put back: " + n.Title, () => { _app.Store.PutBack(n); _show = n; _app.Refresh(); }); DockPanel.SetDock(back, Dock.Right); back.ToolTip = null;
        return new DockPanel { Margin = new Thickness(4, 1, 0, 1), Children = { back, Ui.Text(n.Title, 13, "Ink2") } };
    }

    // Menus

    private void Menu(Button from, IEnumerable<object> items)
    {
        var m = new ContextMenu { PlacementTarget = from, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var i in items) m.Items.Add(i);
        _menu = true;
        m.Closed += (_, _) => { _menu = false; Dispatcher.BeginInvoke(DispatcherPriority.Input, () => { if (IsOpen && !IsActive) Close2(); }); };
        m.IsOpen = true;
    }

    private static MenuItem Item(string words, bool on, Action go, string? note = null)
    {
        var i = new MenuItem { Header = words.Replace("_", "__"), IsChecked = on, InputGestureText = note ?? "" };
        i.Click += (_, _) => go();
        return i;
    }

    private void Change(Note n, Action change) { SaveNow(); change(); _app.Store.Save(n); _show = n; Fill(); _app.Bead.Refresh(); }

    private string PinWords(Note n)
    {
        if (n.Pin == Here.Everywhere) return "Everywhere";
        if (_app.Here.Places.FirstOrDefault(p => p.Key == n.Pin) is { } p) return p.Key.StartsWith("site:") ? p.Name : p.Label;
        return n.PinName.Length > 0 ? n.PinName : Here.NameOf(n.Pin);
    }

    private IEnumerable<object> PinMenu(Note n)
    {
        foreach (var p in _app.Here.Places) yield return Item(p.Label, n.Pin == p.Key, () => Change(n, () => { _app.Pin(n, p); _app.FetchIcon(n); }), Short(p.Name));
        if (!_app.Here.Has(n.Pin) && n.Pin != Here.Everywhere) yield return Item(Short(PinWords(n)), true, () => { });
        yield return Item("Everywhere", n.Pin == Here.Everywhere, () => Change(n, () => _app.Pin(n, null)));
    }

    private static string Short(string s) => s.Length > 28 ? s[..27].TrimEnd() + "…" : s;

    private IEnumerable<object> ClearMenu(Note n)
    {
        MenuItem Way(string words, ClearRule r, bool on) => Item(words, on, () => Change(n, () => n.Clear = r));
        var now = DateTime.Now; var c = n.Clear;
        yield return Way("Never", ClearRule.Never, c.When == ClearWhen.Never);
        if (n.Pin != Here.Everywhere) yield return Way("When I leave here", new(ClearWhen.Leave), c.When == ClearWhen.Leave);
        yield return Way("In an hour", ClearRule.At(now.AddHours(1)), false);
        yield return Way("Tonight", ClearRule.Tonight(now), c.When == ClearWhen.Time && c.Until == ClearRule.Tonight(now).Until);
        yield return Way("In a week", ClearRule.At(now.AddDays(7)), false);
        yield return Way("After I open it once more", new(ClearWhen.Opens, Opens: 1), c is { When: ClearWhen.Opens, Opens: 1 });
        yield return Way("After I open it 3 times", new(ClearWhen.Opens, Opens: 3), c is { When: ClearWhen.Opens, Opens: 3 });
        yield return Way("After I open it 10 times", new(ClearWhen.Opens, Opens: 10), c is { When: ClearWhen.Opens, Opens: 10 });
        yield return new Separator();
        yield return Item("Clear it now", false, () => _app.Done(n));
    }

    private IEnumerable<object> OldMenu(Note n) => _app.Store.Versions(n).Take(10).Select(v => (object)Item(Short(v.Text.Trim().ReplaceLineEndings("\n").Split('\n')[0]), false, () => Change(n, () => { _app.Store.KeepVersion(n, n.Text); var before = n.Text; n.Text = v.Text; if (before.Length > 0 && _app.Store.Versions(n).All(o => o.Text != before)) _app.Store.KeepVersion(n, before); }), v.When.Date == DateTime.Today ? v.When.ToString("HH:mm") : v.When.ToString("d MMM HH:mm")));

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { e.Handled = true; if (_find.Text.Length > 0) _find.Text = ""; else Close2(); }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.N) { e.Handled = true; Open(_app.New()); }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F) { e.Handled = true; _find.Focus(); }
        base.OnPreviewKeyDown(e);
    }

    private static IEnumerable<TextBox> Boxes(DependencyObject o)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) { var c = VisualTreeHelper.GetChild(o, i); if (c is TextBox t) yield return t; foreach (var x in Boxes(c)) yield return x; }
    }
}
