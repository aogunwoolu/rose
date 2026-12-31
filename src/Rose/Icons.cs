using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Rose;

/// <summary>
/// The pictures at the top of each section: a website's own icon, or the app's.
/// A site's icon comes from the site itself, once, when a note is first put there. Pages you only visit are never contacted,
/// and no icon service is told which sites you use.
/// </summary>
public static class Icons
{
    private static readonly ConcurrentDictionary<string, ImageSource?> Apps = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, ImageSource> Sites = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, byte> Tried = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HttpClient Web = Client();
    private const int MaxBytes = 512 * 1024;

    /// <summary>A site's icon has arrived. Not raised on the main thread.</summary>
    public static event Action? Arrived;

    public static string Folder { get; set; } = Path.Combine(StorePackage.DataFolder(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Rose")), "site icons");

    private static HttpClient Client()
    {
        var c = new HttpClient(new SocketsHttpHandler { UseCookies = false, AllowAutoRedirect = true, MaxAutomaticRedirections = 5, ConnectTimeout = TimeSpan.FromSeconds(6) }) { Timeout = TimeSpan.FromSeconds(12), MaxResponseContentBufferSize = 2 * 1024 * 1024 };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) Rose");
        return c;
    }

    // Websites

    public static ImageSource? OfSite(string host)
    {
        if (Sites.TryGetValue(host, out var have)) return have;
        var path = PathFor(host);
        if (!File.Exists(path)) return null;
        try { return Sites[host] = Decode(File.ReadAllBytes(path)) ?? throw new InvalidDataException(); }
        catch { return null; }
    }

    private static string PathFor(string host) => Path.Combine(Folder, Regex.Replace(host.ToLowerInvariant(), @"[^\w.-]", "_") + ".png");

    /// <summary>Gets a site's icon if it isn't here yet. Tried once each time Rose runs.</summary>
    public static async Task FetchAsync(string pageUrl)
    {
        var host = Links.HostOf(pageUrl);
        if (OfSite(host) is not null || !Tried.TryAdd(host, 0)) return;
        try
        {
            var root = new Uri(new Uri(pageUrl).GetLeftPart(UriPartial.Authority) + "/");
            foreach (var find in new Func<Task<Uri?>>[] { () => NamedInPage(root), () => Task.FromResult<Uri?>(new Uri(root, "favicon.ico")) })
            {
                try
                {
                    if (await find() is not { } at || at.Scheme is not ("http" or "https")) continue;
                    if (Decode(await Download(at)) is not { } icon) continue;
                    Directory.CreateDirectory(Folder);
                    var png = new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create((BitmapSource)icon));
                    using (var f = File.Create(PathFor(host))) png.Save(f);
                    Sites[host] = icon;
                    Arrived?.Invoke();
                    return;
                }
                catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or UriFormatException or InvalidDataException) { } // no icon there; try the next place
            }
        }
        catch (Exception ex) { App.Log(ex); }
    }

    private static async Task<byte[]> Download(Uri at)
    {
        using var r = await Web.GetAsync(at, HttpCompletionOption.ResponseHeadersRead);
        r.EnsureSuccessStatusCode();
        if (r.Content.Headers.ContentLength > MaxBytes) throw new InvalidDataException();
        using var from = await r.Content.ReadAsStreamAsync();
        using var to = new MemoryStream();
        var buffer = new byte[16384];
        for (int n; (n = await from.ReadAsync(buffer)) > 0;) { to.Write(buffer, 0, n); if (to.Length > MaxBytes) throw new InvalidDataException(); }
        return to.ToArray();
    }

    private static async Task<Uri?> NamedInPage(Uri root)
    {
        using var r = await Web.GetAsync(root);
        r.EnsureSuccessStatusCode();
        return Best(await r.Content.ReadAsStringAsync(), r.RequestMessage?.RequestUri ?? root);
    }

    /// <summary>Picks the icon a page names that's nearest to 64 pixels. Drawings (SVG) are left out: Windows can't show them.</summary>
    public static Uri? Best(string html, Uri page)
    {
        if (html.Length > 600_000) html = html[..600_000];
        static string? Attr(string tag, string name) => Regex.Match(tag, $@"\b{name}\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))", RegexOptions.IgnoreCase) is { Success: true } m ? System.Net.WebUtility.HtmlDecode(m.Groups[1].Value + m.Groups[2].Value + m.Groups[3].Value) : null;
        return Regex.Matches(html, @"<link\b[^>]{0,2000}>", RegexOptions.IgnoreCase).Select(m => m.Value)
            .Where(t => Regex.IsMatch(Attr(t, "rel") ?? "", @"(^|\s)(icon|apple-touch-icon)(\s|$)", RegexOptions.IgnoreCase))
            .Select(t => (Href: Attr(t, "href"), Type: Attr(t, "type") ?? "", Size: int.TryParse((Attr(t, "sizes") ?? "").Split('x', 'X')[0], out var s) ? s : 32))
            .Where(i => i.Href is { Length: > 0 and < 2000 } h && !h.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && !i.Type.Contains("svg") && !Regex.IsMatch(h, @"\.svg(\?|$)", RegexOptions.IgnoreCase))
            .OrderBy(i => Math.Abs(i.Size - 64))
            .Select(i => Uri.TryCreate(page, i.Href, out var u) ? u : null).FirstOrDefault(u => u is not null);
    }

    private static ImageSource? Decode(byte[] data)
    {
        try
        {
            var frames = BitmapDecoder.Create(new MemoryStream(data), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames;
            BitmapSource best = frames.OrderBy(f => Math.Abs(f.PixelWidth - 64)).First();
            if (best.PixelWidth is 0 or > 1024 || best.PixelHeight > 1024) return null;
            if (best.PixelWidth > 96) best = new TransformedBitmap(best, new ScaleTransform(64.0 / best.PixelWidth, 64.0 / best.PixelWidth));
            best = new FormatConvertedBitmap(best, PixelFormats.Bgra32, null, 0);
            best.Freeze();
            return best;
        }
        catch (Exception ex) when (ex is NotSupportedException or FileFormatException or ArgumentException or OverflowException or InvalidOperationException or COMException or IOException) { return null; }
    }

    // Apps

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint PrivateExtractIcons(string file, int index, int cx, int cy, IntPtr[] icons, uint[] ids, uint count, uint flags);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);

    public static ImageSource? OfApp(string path) => path.Length == 0 ? null : Apps.GetOrAdd(path, p =>
    {
        if (!File.Exists(p)) return null;
        var h = new IntPtr[1];
        if (PrivateExtractIcons(p, 0, 48, 48, h, new uint[1], 1, 0) is 0 or uint.MaxValue || h[0] == IntPtr.Zero) return null;
        try { var s = Imaging.CreateBitmapSourceFromHIcon(h[0], Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); s.Freeze(); return s; }
        catch { return null; }
        finally { DestroyIcon(h[0]); }
    });

    /// <summary>The icon for a place a note is pinned to. A site with no icon of its own shows the browser's.</summary>
    public static ImageSource? For(string pin, string app)
    {
        if (pin == Here.Everywhere) return null;
        var rest = pin[(pin.IndexOf(':') + 1)..];
        return (pin.StartsWith("page:") || pin.StartsWith("site:") ? OfSite(rest.Split('/', '?')[0]) : null) ?? OfApp(app);
    }
}
