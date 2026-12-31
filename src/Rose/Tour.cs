using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace Rose;

/// <summary>
/// Shows somebody new how Rose works by having them do it: each step waits for the real thing and then moves on.
/// It stands beside the notes, never on top of them, and never takes the keyboard.
/// </summary>
public sealed class Tour : Window
{
    /// <summary>What a step waits for.</summary>
    public enum Did { Touched, Wrote, Moved, Ticked }

    private sealed record Step(Did? Until, string Title, Func<App, string> Words);

    private static readonly Step[] Steps =
    {
        new(Did.Touched, "Hi, this is Rose", a => $"Your notes live behind the small button on the {Side(a)} edge of the screen. Touch it with your mouse."),
        new(Did.Wrote, "Write a note", _ => "Press \u201CNew note here\u201D and type anything. Then click somewhere else to put it away."),
        new(Did.Moved, "It stays where you put it", a => a.Here.Places.Count > 0 ? $"That note belongs to {Short(a.Here.Name)}. Switch to another app or web page, and it\u2019s out of your way." : "Notes belong to the app or page you\u2019re in. Switch to another one and see."),
        new(Did.Ticked, "Tick it when you\u2019re done", _ => "Go back to where you wrote it, touch the number, and press the circle beside your note."),
        new(null, "That\u2019s it", a => (a.Settings.ClearAfterDays > 0 ? $"Notes also clear themselves after {(a.Settings.ClearAfterDays == 7 ? "a week" : a.Settings.ClearAfterDays == 1 ? "a day" : a.Settings.ClearAfterDays + " days")}, so they don\u2019t pile up. Change that on any note. " : "") + "Press Later on a note to hide it until you need it."),
    };

    private static string Side(App a) => a.Settings.OnRight ? "right" : "left";
    private static string Short(string s) => s.Length > 40 ? s[..39].TrimEnd() + "\u2026" : s;

    private readonly App _app = App.Current;
    private readonly TextBlock _count = Ui.Text("", 12, "Ink2"), _title = Ui.Text("", 17, bold: true), _words = Ui.Text("", 14, "Ink2");
    private readonly Button _skip, _next;
    private int _at;

    public Tour()
    {
        Title = "How Rose works"; Width = 320; SizeToContent = SizeToContent.Height;
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ShowActivated = false; Topmost = true; Focusable = false;
        SetResourceReference(BackgroundProperty, "Surface"); SetResourceReference(BorderBrushProperty, "Line"); BorderThickness = new Thickness(1);
        _title.Margin = new Thickness(0, 6, 0, 5);
        _words.TextWrapping = TextWrapping.Wrap; _words.TextTrimming = TextTrimming.None; _words.LineHeight = 21;
        AutomationProperties.SetLiveSetting(_words, AutomationLiveSetting.Polite);
        _next = Ui.Button(Ui.Text("Done", 13), "Done", Close, "Quiet"); _next.ToolTip = null;
        _skip = Ui.Button(Ui.Text("Skip", 13, "Ink2"), "Skip this", Close); _skip.ToolTip = null;
        Content = new StackPanel { Margin = new Thickness(20, 16, 20, 14), Children = { _count, _title, _words, new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-5, 12, 0, 0), Children = { _next, _skip } } } };
        _next.Margin = new Thickness(5, 0, 8, 0);
        _app.DidThat += On;
        Closed += (_, _) => { _app.DidThat -= On; if (!_app.Quitting) { _app.Settings.TourDone = true; _app.Settings.Save(); } };
        Fill();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var h = new WindowInteropHelper(this).Handle;
        Native.SetWindowLongPtr(h, -20, Native.GetWindowLongPtr(h, -20) | 0x08000000 /* never active */ | 0x80);
        var round = 2; Native.DwmSetWindowAttribute(h, 33, ref round, sizeof(int));
        Place();
    }

    /// <summary>Beside the bead, with room between them for the list or the whole panel.</summary>
    public void Place()
    {
        var h = new WindowInteropHelper(this).Handle;
        if (h == IntPtr.Zero) return;
        var (_, work, scale) = Native.ScreenOf(_app.Window);
        UpdateLayout();
        int away = (int)(370 * scale), w = (int)(ActualWidth * scale), t = (int)(ActualHeight * scale);
        var y = Math.Clamp((int)(work.Top + work.Height * _app.Settings.Height - t / 2.0), work.Top + 12, Math.Max(work.Top + 12, work.Bottom - t - 12));
        Native.SetWindowPos(h, new IntPtr(-1), _app.Settings.OnRight ? work.Right - away - w : work.Left + away, y, 0, 0, 0x0001 | 0x0010);
    }

    private void On(Did what)
    {
        if (Steps[_at].Until != what) return;
        _at++;
        Fill();
        Place();
    }

    private void Fill()
    {
        var s = Steps[_at];
        _count.Text = s.Until is null ? "All done" : $"{_at + 1} of {Steps.Length - 1}";
        _title.Text = s.Title;
        _words.Text = s.Words(_app);
        _next.Visibility = s.Until is null ? Visibility.Visible : Visibility.Collapsed;
        _skip.Visibility = s.Until is null ? Visibility.Collapsed : Visibility.Visible;
        UIElementAutomationPeer.CreatePeerForElement(_words)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}