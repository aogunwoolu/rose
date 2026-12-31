using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Rose;

public partial class SettingsWindow : Window
{
    private readonly App _app = App.Current;
    private bool _loading = true, _recording;

    public SettingsWindow()
    {
        InitializeComponent();
        Height = Math.Min(Height, SystemParameters.WorkArea.Height - 24); // small screens
        Fill();
        Closed += (_, _) => { if (_recording) _app.RegisterShortcut(); };
        Deactivated += (_, _) => StopRecording();
    }

    private void Fill()
    {
        _loading = true;
        var s = _app.Settings;
        BeadSwitch.IsChecked = s.ShowBead;
        HideSwitch.IsChecked = s.HideFromSharing;
        StartupSwitch.IsChecked = s.StartWithWindows;
        SideBox.SelectedIndex = s.OnRight ? 1 : 0;
        ClearBox.SelectedItem = ClearBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == s.ClearAfterDays.ToString()) ?? ClearBox.Items[1];
        FolderHint.Text = s.Notes + "\nEach note is a text file. In OneDrive, they reach your other PCs.";
        ShowShortcut();
        _loading = false;
    }

    private void ShowShortcut()
    {
        ShortcutButton.Content = Shortcuts.Display(_app.Settings.Shortcut);
        ShortcutHint.Text = _app.ShortcutFailed ? "Another app is using that shortcut. Pick a different one." : "Click, then press the keys you want.";
    }

    private void Switch_Click(object sender, RoutedEventArgs e)
    {
        var s = _app.Settings;
        s.ShowBead = BeadSwitch.IsChecked == true;
        s.HideFromSharing = HideSwitch.IsChecked == true;
        if (s.StartWithWindows != (StartupSwitch.IsChecked == true)) StartupEntry.Set(s.StartWithWindows = StartupSwitch.IsChecked == true);
        _app.SaveSettings();
    }

    private void Box_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        _app.Settings.OnRight = SideBox.SelectedIndex == 1;
        if (ClearBox.SelectedItem is ComboBoxItem { Tag: string days }) _app.Settings.ClearAfterDays = int.Parse(days);
        _app.SaveSettings();
    }

    private void Intro_Click(object sender, RoutedEventArgs e) { Close(); _app.StartIntro(); }

    private void OpenFolder_Click(object sender, RoutedEventArgs e) => Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { _app.Settings.Notes } });

    private void ChangeFolder_Click(object sender, RoutedEventArgs e)
    {
        var d = new Microsoft.Win32.OpenFolderDialog { Title = "Choose a folder for your notes", InitialDirectory = _app.Settings.Notes };
        if (d.ShowDialog(this) != true) return;
        var before = _app.Settings.Notes;
        _app.MoveNotes(d.FolderName);
        Fill();
        if (!before.Equals(_app.Settings.Notes, StringComparison.OrdinalIgnoreCase)) FolderHint.Text += $"\nYour earlier notes are still in {before}. Move the files across if you want them here.";
    }

    private void Shortcut_Click(object sender, RoutedEventArgs e)
    {
        if (_recording) { StopRecording(); return; }
        _recording = true;
        _app.SuspendShortcut();
        ShortcutButton.Content = "Press the keys";
        ShortcutHint.Text = "Use Ctrl, Alt or Win with another key. Esc keeps the old one.";
    }

    private void StopRecording() { if (!_recording) return; _recording = false; _app.RegisterShortcut(); ShowShortcut(); }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (!_recording) { base.OnPreviewKeyDown(e); return; }
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape) { StopRecording(); return; }
        if (Shortcuts.FromKeyPress(Keyboard.Modifiers, key) is not { } picked) return;
        _app.Settings.Shortcut = picked;
        StopRecording();
        _app.SaveSettings();
    }
}
