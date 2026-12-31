using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Windows.Input;
using Microsoft.Win32;

namespace Rose;

public sealed class Settings
{
    public bool OnRight { get; set; }
    /// <summary>How far down the screen the bead sits, from 0 to 1.</summary>
    public double Height { get; set; } = 0.45;
    public bool ShowBead { get; set; } = true;
    /// <summary>Where the notes are. Null is the Rose folder in Documents.</summary>
    public string? NotesFolder { get; set; }
    /// <summary>New notes clear themselves after this many days. 0 keeps them.</summary>
    public int ClearAfterDays { get; set; } = 7;
    public string Shortcut { get; set; } = "Ctrl+Alt+N";
    public bool StartWithWindows { get; set; }
    /// <summary>Whether somebody new has been shown what Rose is for, or said not now.</summary>
    public bool IntroDone { get; set; }
    /// <summary>The first note they wrote, until they've come back to it.</summary>
    public string? IntroNote { get; set; }
    /// <summary>Things worth saying once, when they first matter.</summary>
    public bool ToldLater { get; set; }
    public bool ToldClears { get; set; }
    /// <summary>In the Store build, whether they've agreed to Rose looking at what's open.</summary>
    public bool WelcomeDone { get; set; }
    /// <summary>Leave the notes out of screen shares, screenshots and recordings.</summary>
    public bool HideFromSharing { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public string Notes => NotesFolder is { Length: > 0 } f ? f : IsTest ? Path.Combine(Folder, "Notes") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Rose");

    private static string? TestFolder =>
#if DEBUG
        Environment.GetEnvironmentVariable("ROSE_DATA");
#else
        null;
#endif
    /// <summary>A test copy keeps everything in its own folder.</summary>
    public static bool IsTest => TestFolder is { Length: > 0 };
    public static string Folder => IsTest ? TestFolder! : StorePackage.DataFolder(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Rose"));
    private static string FilePath => Path.Combine(Folder, "settings.json");
    public static bool Exists => File.Exists(FilePath);

    public static Settings Load()
    {
        try { if (Exists) return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings(); }
        catch { } // damaged: start again from the defaults. The notes are kept elsewhere.
        return new Settings();
    }

    public void Save()
    {
        Directory.CreateDirectory(Folder);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, FilePath, overwrite: true);
    }
}

/// <summary>Keyboard shortcuts stored as text like "Ctrl+Alt+N".</summary>
public static class Shortcuts
{
    public static bool TryParse(string text, out uint modifiers, out uint virtualKey)
    {
        modifiers = virtualKey = 0;
        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return false;
        foreach (var mod in parts[..^1])
            modifiers |= mod switch { "Ctrl" => Native.MOD_CONTROL, "Alt" => Native.MOD_ALT, "Shift" => Native.MOD_SHIFT, "Win" => Native.MOD_WIN, _ => 0u };
        if (!Enum.TryParse<Key>(parts[^1], out var key) || key == Key.None) return false;
        virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key);
        return virtualKey != 0;
    }

    public static string? FromKeyPress(ModifierKeys modifiers, Key key)
    {
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.System or Key.None or Key.Escape) return null;
        if (modifiers is ModifierKeys.None or ModifierKeys.Shift && key is not (>= Key.F1 and <= Key.F24)) return null; // that would just be typing
        var parts = new List<string>();
        if (modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        parts.Add(key.ToString());
        return string.Join("+", parts);
    }

    public static string Display(string text)
    {
        var parts = text.Split('+');
        if (parts[^1] is { Length: 2 } k && k[0] == 'D' && char.IsDigit(k[1])) parts[^1] = k[1..];
        return string.Join("+", parts);
    }
}

public static class StartupEntry
{
    public static void Set(bool enabled)
    {
        if (Settings.IsTest) return;
#if STORE
        StorePackage.SetStartupTask(enabled);
#else
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
        if (key is null) return;
        if (enabled && Environment.ProcessPath is { } exe) key.SetValue("Rose", $"\"{exe}\" --background");
        else key.DeleteValue("Rose", throwOnMissingValue: false);
#endif
    }
}
