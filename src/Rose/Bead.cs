using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace Rose;

/// <summary>
/// What's on the screen while Rose is closed: a number on the edge, which grows into the list when it's touched.
/// It never takes focus. The window is bigger than the bead so the list has room, and the empty part lets clicks through.
/// </summary>
public sealed class Bead : Window
{
    private const double Wide = 290, RestWide = 24, RestTall = 44, Shadow = 26, Most = 7;

    private readonly App _app = App.Current;
    private readonly Border _box = new() { Cursor = Cursors.Hand, ClipToBounds = true };
    private readonly Button _number;
    private readonly StackPanel _list = new() { Width = Wide, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    private readonly DispatcherTimer _wait = new();
    private readonly HashSet<string> _rung = new(); // reminders that went off and haven't been seen
    private bool _open, _dropping, _keep;
    private string? _hint; // a line under the notes, said once
    private int _count = -1;
    private Point? _grab;
    private double _tall;
    private (int, int, int, int) _spot;

    public Bead()
    {
        Title = "Rose bead";
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; AllowsTransparency = true; Background = Brushes.Transparent;
        ShowInTaskbar = false; ShowActivated = false; Topmost = true; Focusable = false;
        Width = Wide + Shadow; Height = 640;
        _number = new Button { Style = (Style)FindResource("Bare"), FontWeight = FontWeights.SemiBold, FontSize = 13, Focusable = false };
        _number.Click += (_, _) => { if (_count == 0) _app.NewHere(); else Fan(true); };
        var inside = new Grid { Children = { _list, _number } };
        // Rounded where the bead is rounded, and square against the edge of the screen.
        inside.SizeChanged += (_, e) => inside.Clip = new RectangleGeometry(new Rect(_app.Settings.OnRight ? 0 : -10, 0, e.NewSize.Width + 10, e.NewSize.Height), 7, 7);
        _box.Child = inside;
        _box.Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 3, Direction = 270, Opacity = 0.24 };
        _box.VerticalAlignment = VerticalAlignment.Center;
        _box.AllowDrop = true;
        Content = _box;

        _box.MouseEnter += (_, _) => { if (_grab is null) Soon(true, 90); };
        _box.MouseLeave += (_, _) => { _keep = false; Soon(false, 220); };
        _wait.Tick += (_, _) => { _wait.Stop(); Fan((bool)_wait.Tag); };
        _number.PreviewMouseLeftButtonDown += (_, e) => _grab = e.GetPosition(this);
        _number.PreviewMouseMove += Drag;
        _number.PreviewMouseLeftButtonUp += (_, e) => { if (_grab is null) return; var moved = _grab is { X: double.NaN }; _grab = null; if (moved) { _number.ReleaseMouseCapture(); _app.SaveSettings(); e.Handled = true; } };
        _box.DragEnter += (_, e) => { if (Drops.Useful(e.Data)) { _dropping = true; Shape(); } };
        _box.DragLeave += (_, _) => { _dropping = false; Shape(); };
        _box.DragOver += (_, e) => { e.Effects = Drops.Useful(e.Data) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
        _box.Drop += (_, e) => { _dropping = false; Shape(); e.Handled = true; Drops.Take(e.Data); };
        Shape(still: true);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var h = new WindowInteropHelper(this).Handle;
        Native.SetWindowLongPtr(h, -20, Native.GetWindowLongPtr(h, -20) | 0x08000000 /* never active */ | 0x80 /* not in Alt+Tab */);
        Protect();
    }

    public void Protect() { var h = new WindowInteropHelper(this).Handle; if (h != IntPtr.Zero) Native.SetWindowDisplayAffinity(h, _app.Settings.HideFromSharing ? 0x11u : 0u); }

    /// <summary>Puts the bead on the edge of the screen being used, or away if something fills it.</summary>
    public void Place()
    {
        if (_app.Quitting) return;
        if (!_app.Settings.ShowBead || _app.Panel?.IsOpen == true || _app.Asking || Native.FillsScreen(_app.Window)) { Hide(); return; }
        var h = new WindowInteropHelper(this).EnsureHandle();
        var (_, work, scale) = Native.ScreenOf(_app.Window);
        int w = (int)Math.Round(Width * scale), t = (int)Math.Round(Height * scale);
        var middle = work.Top + work.Height * Math.Clamp(_app.Settings.Height, 0.08, 0.92);
        var spot = (_app.Settings.OnRight ? work.Right - w : work.Left, (int)(middle - t / 2.0), w, t);
        if (IsVisible && spot == _spot) return; // drawing it again for nothing would use the processor all day
        _spot = spot;
        if (!IsVisible) Show();
        Native.SetWindowPos(h, new IntPtr(-1), spot.Item1, spot.Item2, w, t, 0x0010 /* no focus */);
        _box.HorizontalAlignment = _app.Settings.OnRight ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        Shape(still: true);
    }

    private void Drag(object sender, MouseEventArgs e)
    {
        if (_grab is not { } from || e.LeftButton != MouseButtonState.Pressed) return;
        if (!double.IsNaN(from.X))
        {
            if (Math.Abs(e.GetPosition(this).Y - from.Y) < 5) return;
            _grab = new Point(double.NaN, 0); // from here on it's a move, not a click
            _wait.Stop(); Fan(false); _number.CaptureMouse();
        }
        var (_, work, _) = Native.ScreenOf(_app.Window);
        _app.Settings.Height = Math.Clamp((PointToScreen(e.GetPosition(this)).Y - work.Top) / work.Height, 0.08, 0.92);
        Place();
    }

    // The list

    public void Refresh()
    {
        List<Note> mine = _app.Mine, all = _app.Everywhere;
        var count = mine.Count + all.Count;
        _number.Content = count == 0 ? "+" : count.ToString();
        AutomationProperties.SetName(_number, count == 0 ? "New note here" : count == 1 ? "1 note to see here" : $"{count} notes to see here");
        _list.Children.Clear();
        var room = (int)Most;
        void Part(ImageSource? icon, string name, bool everywhere, List<Note> notes)
        {
            var some = notes.Take(room).ToList();
            room -= some.Count;
            if (some.Count == 0) return;
            var top = new Border { Child = Ui.Heading(icon, name, everywhere), Padding = new Thickness(14, 8, 14, 8) };
            top.SetResourceReference(Border.BackgroundProperty, "Paper");
            _list.Children.Add(top);
            _list.Children.Add(Ui.Rule());
            foreach (var n in some) { _list.Children.Add(Row(n)); _list.Children.Add(Ui.Rule()); }
        }
        Part(mine.Count > 0 ? Icons.For(_app.Here.Places[0].Key, _app.Here.ProgramPath) : null, _app.Here.Name, false, mine);
        Part(null, "Everywhere", true, all);
        if (count > Most) { _list.Children.Add(Link($"and {count - (int)Most} more", () => _app.Panel.Open(null))); _list.Children.Add(Ui.Rule()); }
        if (_hint is not null && count > 0)
        {
            var said = Ui.Text(_hint, 13, "Ink2"); said.TextWrapping = TextWrapping.Wrap; said.TextTrimming = TextTrimming.None; said.Margin = new Thickness(14, 10, 14, 11);
            _list.Children.Add(said); _list.Children.Add(Ui.Rule());
        }
        _list.Children.Add(Link("New note here", _app.NewHere));
        _list.Measure(new Size(Wide, double.PositiveInfinity));
        _tall = Math.Min(_list.DesiredSize.Height, Height - Shadow * 2);

        if (count != _count && _count >= 0 && count > 0 && !_open && !Ui.Still)
        {
            var bump = new DoubleAnimationUsingKeyFrames { KeyFrames = { new EasingDoubleKeyFrame(1.3, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(130)), new QuadraticEase()), new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(320)), new QuadraticEase()) } };
            var s = new ScaleTransform(1, 1); _number.RenderTransformOrigin = new Point(0.5, 0.5); _number.RenderTransform = s;
            s.BeginAnimation(ScaleTransform.ScaleXProperty, bump); s.BeginAnimation(ScaleTransform.ScaleYProperty, bump);
        }
        _count = count;
        Shape(still: !_open);
    }

    private static Button Link(string words, Action go)
    {
        var b = Ui.Button(Ui.Text(words, 13, "Ink2"), words, go, "Row");
        b.Padding = new Thickness(14, 10, 14, 11); b.ToolTip = null;
        return b;
    }

    private FrameworkElement Row(Note n)
    {
        var words = new StackPanel { Children = { Ui.Text(n.Title, 13, bold: true) } };
        if (n.Second is { Length: > 0 } s) words.Children.Add(Ui.Text(s, 12, "Ink2"));
        var open = Ui.Button(words, "Open note: " + n.Title, () => { _app.Opened(n); _app.Panel.Open(n); }, "Row");
        open.Padding = new Thickness(38, 9, 14, 10); open.ToolTip = null;
        var tick = Ui.Tick(n, () => _app.Done(n));
        tick.HorizontalAlignment = HorizontalAlignment.Left; tick.VerticalAlignment = VerticalAlignment.Top; tick.Margin = new Thickness(7, 4, 0, 0);
        var row = new Grid { Children = { open, tick } };
        if (_rung.Contains(n.Id)) { var mark = new Border { Width = 4, HorizontalAlignment = HorizontalAlignment.Left }; mark.SetResourceReference(Border.BackgroundProperty, "Ink"); row.Children.Add(mark); }
        return row;
    }

    /// <summary>A reminder is due: the list opens by itself with the note marked, and stays until it's been seen.</summary>
    public void Ring(Note n)
    {
        _rung.Add(n.Id);
        // It may belong somewhere else, so bring it here for now.
        Refresh();
        if (!_app.Mine.Concat(_app.Everywhere).Take((int)Most).Contains(n))
        {
            var top = new Border { Child = Ui.Heading(null, "Reminder", false), Padding = new Thickness(14, 8, 14, 8) };
            top.SetResourceReference(Border.BackgroundProperty, "Paper");
            _list.Children.Insert(0, top); _list.Children.Insert(1, Ui.Rule()); _list.Children.Insert(2, Row(n)); _list.Children.Insert(3, Ui.Rule());
            _list.Measure(new Size(Wide, double.PositiveInfinity)); _tall = Math.Min(_list.DesiredSize.Height, Height - Shadow * 2);
        }
        _keep = true;
        System.Media.SystemSounds.Asterisk.Play();
        Fan(true);
    }

    private readonly DispatcherTimer _seen = new() { Interval = TimeSpan.FromSeconds(12) };

    /// <summary>Somebody new has come back to their first note: the list opens by itself, this once, and goes again if it isn't wanted.</summary>
    public void Welcome()
    {
        _hint = "You left this here. Tick it when it\u2019s done.";
        Refresh();
        _keep = true;
        Fan(true);
        _seen.Tick += (_, _) => { _seen.Stop(); if (!_box.IsMouseOver) LetGo(); };
        _seen.Start();
    }

    /// <summary>Closes the list if it only opened by itself.</summary>
    public void LetGo() { if (!_keep || _rung.Count > 0) return; _keep = false; Fan(false); }

    // Opening and closing

    private void Soon(bool open, int ms) { _wait.Stop(); _wait.Tag = open; _wait.Interval = TimeSpan.FromMilliseconds(ms); _wait.Start(); }

    public void Fan(bool open)
    {
        if (!open && _keep) return;
        if (open == _open) return;
        _open = open;
        if (open)
        {
            _ = _app.LookNow(); // some pages change their address without changing their title
            if (_hint is null && _app.WorthSaying() is { } words) { _hint = words; Refresh(); }
        }
        else if (_rung.Count > 0 || _hint is not null) { _rung.Clear(); _hint = null; Refresh(); }
        Shape();
    }

    private void Shape(bool still = false)
    {
        still |= Ui.Still;
        var open = _open && !_dropping;
        double w = _dropping ? 104 : open ? Wide : RestWide, h = _dropping ? 150 : open ? _tall : RestTall;
        var right = _app.Settings.OnRight;
        _box.CornerRadius = right ? new CornerRadius(8, 0, 0, 8) : new CornerRadius(0, 8, 8, 0);
        _box.SetResourceReference(Border.BackgroundProperty, open || _dropping ? "Surface" : "Ink");
        _box.SetResourceReference(Border.BorderBrushProperty, open || _dropping ? "Line" : "Surface");
        _box.BorderThickness = right ? new Thickness(1, 1, 0, 1) : new Thickness(0, 1, 1, 1);
        _box.Opacity = _count == 0 && !open && !_dropping ? 0.4 : 1;
        _number.SetResourceReference(ForegroundProperty, _dropping ? "Ink" : "Surface");
        _number.Content = _dropping ? "Drop it" : _count <= 0 ? "+" : _count.ToString();
        _number.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        _list.Visibility = open ? Visibility.Visible : Visibility.Hidden;
        void To(DependencyProperty p, double v)
        {
            if (still) { _box.BeginAnimation(p, null); _box.SetValue(p, v); return; }
            var from = p == WidthProperty ? _box.ActualWidth : _box.ActualHeight;
            _box.BeginAnimation(p, new DoubleAnimation(from, v, TimeSpan.FromMilliseconds(180)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
        To(WidthProperty, w); To(HeightProperty, h);
        if (open && !still) _list.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)) { BeginTime = TimeSpan.FromMilliseconds(50) });
        else { _list.BeginAnimation(OpacityProperty, null); _list.Opacity = 1; }
    }
}
