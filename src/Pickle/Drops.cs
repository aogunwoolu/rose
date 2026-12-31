using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media.Imaging;

namespace Pickle;

/// <summary>Makes a note from whatever is dropped on the edge: words, a link, a picture or files.</summary>
public static class Drops
{
    public static bool Useful(IDataObject d) => d.GetDataPresent(DataFormats.FileDrop) || d.GetDataPresent(DataFormats.UnicodeText) || d.GetDataPresent(DataFormats.Bitmap);

    public static void Take(IDataObject d)
    {
        var app = App.Current;
        try
        {
            Note? last = null;
            if (d.GetDataPresent(DataFormats.FileDrop) && d.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
                foreach (var f in files.Take(10).Reverse()) last = app.New(n => { n.File = f; Source(n, app.Here); });
            else if (d.GetDataPresent(DataFormats.UnicodeText) && d.GetData(DataFormats.UnicodeText) is string s && s.Trim().Length > 0)
                last = app.New(n => { n.Quote = s.Trim() is { Length: > 20_000 } big ? big[..20_000] : s.Trim(); Source(n, app.Here, PageIn(d)); });
            else if (d.GetDataPresent(DataFormats.Bitmap) && d.GetData(DataFormats.Bitmap, true) is BitmapSource pic)
            {
                var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(pic));
                using var m = new MemoryStream(); png.Save(m);
                last = app.New(n => { n.Picture = app.Store.AddPicture(m.ToArray()); Source(n, app.Here); });
            }
            if (last is null) return;
            app.Refresh();
            app.Panel.Open(last);
        }
        catch (Exception ex) { App.Log(ex); }
    }

    private static void Source(Note n, Here here, string? page = null)
    {
        n.Source = page ?? here.Url ?? here.Folder ?? (here.Program.Length > 0 && here.Places.Count > 0 ? here.ProgramPath : null);
        n.SourceName = page is not null && here.Url is not null && Links.KeyOf(page) != Links.KeyOf(here.Url) ? Links.HostOf(page) : n.Source is null ? null : here.Name;
    }

    /// <summary>Browsers say which page dragged text came from. A private window's page is left out.</summary>
    private static string? PageIn(IDataObject d)
    {
        if (App.Current.Here.Url is null || !d.GetDataPresent(DataFormats.Html) || d.GetData(DataFormats.Html) is not string html) return null;
        var m = Regex.Match(html.Length > 4000 ? html[..4000] : html, @"^SourceURL:(https?://\S+)", RegexOptions.Multiline);
        return m.Success && Uri.TryCreate(m.Groups[1].Value, UriKind.Absolute, out var u) ? u.AbsoluteUri : null;
    }
}
