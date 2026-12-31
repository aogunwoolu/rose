using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Pickle;

/// <summary>
/// The notes, as ordinary text files in one folder, with cleared ones and earlier versions in folders inside it.
/// Every save writes a new file and swaps it in, so a crash or a flat battery leaves either the old note or the new one, never half.
/// </summary>
public sealed class Store : IDisposable
{
    public const int KeepClearedDays = 30, KeepVersions = 20;

    private readonly List<Note> _notes = new();
    private readonly Dictionary<string, string> _written = new(StringComparer.OrdinalIgnoreCase); // what we last wrote, to tell our own changes from other people's
    private FileSystemWatcher? _watch;

    public string Folder { get; }
    public string ClearedFolder => Path.Combine(Folder, "Cleared");
    public string PictureFolder => Path.Combine(Folder, "Pictures");
    private string HistoryFolder => Path.Combine(Folder, ".history");

    /// <summary>A file was changed by something else: another PC through OneDrive, or a text editor. Not raised on the main thread.</summary>
    public event Action? ChangedOutside;
    /// <summary>A note couldn't be saved. It's still in memory and will be tried again.</summary>
    public string? Problem { get; private set; }

    public Store(string folder, bool watch = true)
    {
        Folder = folder;
        Directory.CreateDirectory(ClearedFolder);
        var h = Directory.CreateDirectory(HistoryFolder);
        try { h.Attributes |= FileAttributes.Hidden; } catch { }
        Load();
        if (!watch) return;
        try
        {
            _watch = new FileSystemWatcher(Folder, "*.*") { IncludeSubdirectories = false, NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite };
            void On(object _, FileSystemEventArgs e) { if (IsNote(e.FullPath) && !Ours(e.FullPath)) ChangedOutside?.Invoke(); }
            _watch.Changed += On; _watch.Created += On; _watch.Deleted += On; _watch.Renamed += (_, e) => On(_, e);
            _watch.EnableRaisingEvents = true;
        }
        catch (Exception ex) { App.Log(ex); } // some network folders can't be watched
    }

    public IEnumerable<Note> Notes => _notes.Where(n => n.Cleared is null).OrderByDescending(n => n.Order);
    public IEnumerable<Note> ClearedNotes => _notes.Where(n => n.Cleared is not null).OrderByDescending(n => n.Cleared);
    public Note? Find(string id) => _notes.FirstOrDefault(n => n.Id == id);

    private static bool IsNote(string path) => Path.GetExtension(path).ToLowerInvariant() is ".md" or ".txt";

    private bool Ours(string path)
    {
        string? mine;
        lock (_written) _written.TryGetValue(path, out mine);
        try { return System.IO.File.Exists(path) ? mine is not null && System.IO.File.ReadAllText(path) == mine : mine is null; }
        catch (IOException) { return true; } // still being written; another event follows
        catch (UnauthorizedAccessException) { return true; }
    }

    public void Load()
    {
        var unsaved = _notes.Where(n => n.Path is null && !n.IsEmpty).ToList();
        _notes.Clear();
        lock (_written) _written.Clear();
        var seen = new HashSet<string>();
        foreach (var path in Directory.EnumerateFiles(Folder).Concat(Directory.EnumerateFiles(ClearedFolder)).Where(IsNote))
        {
            try
            {
                if (new FileInfo(path).Length > 2_000_000) continue; // not one of ours
                var text = System.IO.File.ReadAllText(path);
                var n = Note.Read(text, System.IO.File.GetLastWriteTime(path));
                n.Path = path;
                // Which folder it's in decides, so moving a file by hand works too.
                var cleared = Path.GetDirectoryName(path)!.Equals(ClearedFolder, StringComparison.OrdinalIgnoreCase);
                if (cleared) n.Cleared ??= System.IO.File.GetLastWriteTime(path); else n.Cleared = null;
                // OneDrive keeps both when two PCs change a note. Show both.
                if (!seen.Add(n.Id)) { n.Id = Guid.NewGuid().ToString("N")[..10]; seen.Add(n.Id); }
                _notes.Add(n);
                lock (_written) _written[path] = text;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { App.Log(ex); }
        }
        _notes.AddRange(unsaved);
    }

    public void Add(Note n) { if (!_notes.Contains(n)) _notes.Add(n); Save(n); }

    /// <summary>Forgets a new note that was never written in.</summary>
    public void Drop(Note n) { if (n.Path is null) _notes.Remove(n); }

    public bool Save(Note n)
    {
        if (n.IsEmpty && n.Path is null) return true;
        try
        {
            var folder = n.Cleared is null ? Folder : ClearedFolder;
            Directory.CreateDirectory(folder);
            var path = n.Path is { } p && Path.GetDirectoryName(p)!.Equals(folder, StringComparison.OrdinalIgnoreCase) ? p : Path.Combine(folder, n.Path is { } old ? Path.GetFileName(old) : FileName(n));
            if (path != n.Path && System.IO.File.Exists(path)) path = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(path)} {Guid.NewGuid().ToString("N")[..4]}.md");
            var text = n.Write();
            lock (_written) _written[path] = text;
            var tmp = path + ".tmp";
            using (var f = new FileStream(tmp, FileMode.Create, FileAccess.Write))
            {
                f.Write(Encoding.UTF8.GetBytes(text));
                f.Flush(flushToDisk: true);
            }
            System.IO.File.Move(tmp, path, overwrite: true);
            if (n.Path is { } before && before != path) { lock (_written) _written.Remove(before); System.IO.File.Delete(before); }
            n.Path = path;
            Problem = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            App.Log(ex);
            Problem = "Your last change isn't saved yet. Is the disk full, or the notes folder out of reach?";
            return false;
        }
    }

    private static string FileName(Note n)
    {
        var name = Regex.Replace(n.Title, @"[^\p{L}\p{N} _-]+", " ");
        name = Regex.Replace(name, @"\s+", " ").Trim();
        if (name.Length > 48) name = name[..48].Trim();
        return $"{(name.Length > 0 ? name : "Note")} {n.Id}.md"; // the id keeps it clear of names Windows reserves, such as CON
    }

    // Clearing

    public void Clear(Note n)
    {
        if (n.IsEmpty) { Remove(n); return; }
        n.Cleared = DateTime.Now;
        Save(n);
    }

    public void PutBack(Note n)
    {
        n.Cleared = null;
        n.Clear = ClearRule.Never; // or it would go again straight away
        Save(n);
    }

    private void Remove(Note n)
    {
        _notes.Remove(n);
        if (n.Path is null) return;
        lock (_written) _written.Remove(n.Path);
        try { System.IO.File.Delete(n.Path); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { App.Log(ex); }
    }

    /// <summary>Clears notes whose time has come. A note with a reminder still to come waits for it.</summary>
    public List<Note> Sweep(DateTime now, Func<Note, bool>? left = null)
    {
        var go = Notes.Where(n => n.Clear.When switch
        {
            ClearWhen.Time => n.Clear.Until <= now,
            ClearWhen.Opens => n.Clear.Opens <= 0,
            ClearWhen.Leave => left?.Invoke(n) == true,
            _ => false,
        } && !(n.Due > now)).ToList();
        foreach (var n in go) Clear(n);
        return go;
    }

    /// <summary>Cleared notes go for good after 30 days, along with their pictures and earlier versions.</summary>
    public void Prune(DateTime now)
    {
        foreach (var n in ClearedNotes.Where(n => n.Cleared < now.AddDays(-KeepClearedDays)).ToList())
        {
            Remove(n);
            try
            {
                if (PictureOf(n) is { } pic && !_notes.Any(o => o.Picture == n.Picture)) System.IO.File.Delete(pic);
                var h = Path.Combine(HistoryFolder, n.Id);
                if (Directory.Exists(h)) Directory.Delete(h, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { App.Log(ex); }
        }
    }

    // Pictures and earlier versions

    /// <summary>The picture's path, only if it's really in the pictures folder: a note's file could name anything.</summary>
    public string? PictureOf(Note n)
    {
        if (n.Picture is null || n.Picture != Path.GetFileName(n.Picture)) return null;
        var p = Path.Combine(PictureFolder, n.Picture);
        return System.IO.File.Exists(p) ? p : null;
    }

    public string AddPicture(byte[] png)
    {
        Directory.CreateDirectory(PictureFolder);
        var name = $"{DateTime.Now:yyyy-MM-dd HHmmss} {Guid.NewGuid().ToString("N")[..4]}.png";
        System.IO.File.WriteAllBytes(Path.Combine(PictureFolder, name), png);
        return name;
    }

    /// <summary>Keeps what a note said before it was changed.</summary>
    public void KeepVersion(Note n, string before)
    {
        if (before.Trim().Length == 0 || before == n.Text) return;
        try
        {
            var dir = Directory.CreateDirectory(Path.Combine(HistoryFolder, n.Id)).FullName;
            System.IO.File.WriteAllText(Path.Combine(dir, $"{DateTime.Now:yyyyMMdd-HHmmss-fff}.txt"), before);
            foreach (var old in Directory.GetFiles(dir).OrderDescending().Skip(KeepVersions)) System.IO.File.Delete(old);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { App.Log(ex); }
    }

    public List<(DateTime When, string Text)> Versions(Note n)
    {
        var dir = Path.Combine(HistoryFolder, n.Id);
        if (!Directory.Exists(dir)) return new();
        return Directory.GetFiles(dir, "*.txt").OrderDescending().Select(f => (System.IO.File.GetLastWriteTime(f), System.IO.File.ReadAllText(f))).ToList();
    }

    public void Dispose() => _watch?.Dispose();
}
