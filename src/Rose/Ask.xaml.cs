using System;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace Rose;

/// <summary>
/// The one question somebody new is asked, about whatever they have open. It sits where the notes do and takes the keyboard
/// only if it's clicked. Their answer is an ordinary note, and seeing it again when they come back is what shows what Rose is for.
/// </summary>
public partial class Ask : Window
{
    private readonly App _app = App.Current;
    private Place? _place;
    private string _program = "";

    public Ask()
    {
        InitializeComponent();
        var close = Ui.Button(Ui.Glyph(Ui.Close, 11), "Not now", () => _app.EndIntro());
        close.Width = close.Height = 28;
        CloseSpot.Content = close;
        KeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; _app.EndIntro(); } };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var h = new WindowInteropHelper(this).Handle;
        Native.SetWindowLongPtr(h, -20, Native.GetWindowLongPtr(h, -20) | 0x80 /* not in Alt+Tab */);
        if (_app.Settings.HideFromSharing) Native.SetWindowDisplayAffinity(h, 0x11u);
    }

    /// <summary>Asks about where the person is now. An answer they've started stays with the place it was about.</summary>
    public void About(Here here)
    {
        if (Words.Text.Length > 0 && IsVisible) { Put(); return; }
        _place = here.Places[0]; _program = here.ProgramPath;
        Where.Content = Ui.Heading(Icons.For(_place.Key, _program), _place.Name, false);
        Put();
    }

    private void Put()
    {
        var right = _app.Settings.OnRight;
        Card.Margin = right ? new Thickness(26, 26, 0, 26) : new Thickness(0, 26, 26, 26);
        Card.CornerRadius = right ? new CornerRadius(8, 0, 0, 8) : new CornerRadius(0, 8, 8, 0);
        Top.CornerRadius = right ? new CornerRadius(7, 0, 0, 0) : new CornerRadius(0, 7, 0, 0);
        Card.BorderThickness = right ? new Thickness(1, 1, 0, 1) : new Thickness(0, 1, 1, 1);
        var h = new WindowInteropHelper(this).EnsureHandle();
        var (_, work, scale) = Native.ScreenOf(_app.Window);
        if (!IsVisible) Show();
        UpdateLayout();
        int w = (int)Math.Round(ActualWidth * scale), t = (int)Math.Round(ActualHeight * scale);
        var y = Math.Clamp((int)(work.Top + work.Height * _app.Settings.Height - t / 2.0), work.Top, Math.Max(work.Top, work.Bottom - t));
        Native.SetWindowPos(h, new IntPtr(-1), right ? work.Right - w : work.Left, y, 0, 0, 0x0001 | 0x0010);
    }

    private void Words_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        if (Words.Text.Trim() is { Length: > 0 } said && _place is { } p) _app.Answered(said, p, _program);
    }
}