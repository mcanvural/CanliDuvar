using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CanliDuvar;

internal static class AppPaths
{
    public static readonly string BaseDir = AppContext.BaseDirectory.TrimEnd('\\');
    public static readonly string Root = FindRoot();
    public static string Wallpapers => Path.Combine(Root, "Wallpapers");
    public static string Previews => Path.Combine(Wallpapers, ".previews");
    public static string Web => Path.Combine(BaseDir, "web");
    public static string SettingsFile => Path.Combine(Root, "settings.json");
    public static string LogFile => Path.Combine(Root, "logs", "canliduvar.log");
    public static string WebViewData => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CanliDuvar", "WebView2");
    public static string ExePath => Environment.ProcessPath ?? Path.Combine(BaseDir, "CanliDuvar.exe");

    private static string FindRoot()
    {
        var d = new DirectoryInfo(BaseDir);
        for (int i = 0; i < 7 && d != null; i++, d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "Wallpapers"))) return d.FullName;
        Directory.CreateDirectory(Path.Combine(BaseDir, "Wallpapers"));
        return BaseDir;
    }
}

internal static class Log
{
    private static readonly object Gate = new();

    public static void Write(string msg)
    {
        try
        {
            lock (Gate)
            {
                var f = AppPaths.LogFile;
                Directory.CreateDirectory(Path.GetDirectoryName(f)!);
                var fi = new FileInfo(f);
                if (fi.Exists && fi.Length > 512 * 1024) File.Move(f, f + ".old", true);
                File.AppendAllText(f, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {msg}{Environment.NewLine}");
            }
        }
        catch { }
    }
}

internal sealed class Settings
{
    public string? Wallpaper { get; set; } = "aurora";
    public int FpsLimit { get; set; } = 30;
    public string Quality { get; set; } = "orta"; // dusuk | orta | yuksek
    public bool PauseOnFullscreen { get; set; } = true;
    public bool PauseOnMaximized { get; set; } = true;
    public bool PauseOnBattery { get; set; } = true;
    public bool UserPaused { get; set; }
    public bool VideoAudio { get; set; }
    public int VideoVolume { get; set; } = 50;
    public string VideoFit { get; set; } = "cover"; // cover | contain | fill

    public bool OptimizeVideos { get; set; } = true; // ekrandan büyük videoların hafif kopyasını kullan

    // Görünüm
    public int Dim { get; set; }              // 0..80 (%), ikonlar daha okunur olsun diye karartma
    public double Speed { get; set; } = 1.0;  // animasyon / video hızı

    // Duvar kâğıdı değiştirme
    public string Mode { get; set; } = "single"; // single | rotate | daynight
    public int RotateMinutes { get; set; } = 30;
    public bool RotateShuffle { get; set; }
    public List<string> RotateIds { get; set; } = []; // boşsa hepsi
    public string? DayId { get; set; }
    public string? NightId { get; set; }
    public string DayStart { get; set; } = "07:00";
    public string NightStart { get; set; } = "20:00";

    // Diğer
    public int IdlePauseMinutes { get; set; }  // 0 = kapalı
    public bool Hotkey { get; set; }           // Ctrl+Alt+P ile duraklat/devam

    [JsonIgnore]
    public double Scale => Quality switch { "dusuk" => 0.5, "yuksek" => 1.0, _ => 0.75 };

    private static readonly JsonSerializerOptions Opts = new() { WriteIndented = true };

    public static Settings Load()
    {
        try
        {
            if (File.Exists(AppPaths.SettingsFile))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(AppPaths.SettingsFile), Opts) ?? new Settings();
        }
        catch (Exception ex) { Log.Write("Ayarlar okunamadı: " + ex.Message); }
        return new Settings();
    }

    public void Save()
    {
        try { File.WriteAllText(AppPaths.SettingsFile, JsonSerializer.Serialize(this, Opts)); }
        catch (Exception ex) { Log.Write("Ayarlar kaydedilemedi: " + ex.Message); }
    }
}

internal enum WallKind { Web, Video, Shader }

internal sealed record WallItem(string Id, string Title, WallKind Kind, string FullPath)
{
    public static string ToWallUrl(string fullPath)
    {
        string rel = Path.GetRelativePath(AppPaths.Wallpapers, fullPath).Replace('\\', '/');
        return "https://wallpapers.local/" + string.Join("/", rel.Split('/').Select(Uri.EscapeDataString));
    }

    /// <summary>Dosyanın kendisi (önizleme videosu vb. için).</summary>
    public string RawUrl => ToWallUrl(FullPath);

    /// <summary>Kütüphanede yer aldığı dosya/klasör (silme, klasörde göster).</summary>
    public string EntryPath => Path.Combine(AppPaths.Wallpapers, Id);

    public string PreviewKey => string.Concat(Id.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));

    /// <summary>Otomatik/üretilmiş önizleme dosyasının yolu.</summary>
    public string GeneratedPreview => Path.Combine(AppPaths.Previews, PreviewKey + ".jpg");

    /// <summary>Kart resmi: klasördeki preview/thumbnail ya da üretilmiş önizleme.</summary>
    public string? ThumbUrl
    {
        get
        {
            if (Directory.Exists(EntryPath))
            {
                foreach (var n in new[] { "preview.jpg", "preview.png", "preview.gif", "thumbnail.jpg", "thumbnail.png", "thumbnail.gif" })
                {
                    var p = Path.Combine(EntryPath, n);
                    if (File.Exists(p)) return ToWallUrl(p);
                }
            }
            var g = GeneratedPreview;
            return File.Exists(g) ? ToWallUrl(g) + "?v=" + File.GetLastWriteTimeUtc(g).Ticks : null;
        }
    }

    /// <summary>Oynatma adresi. playPath: orijinal yerine oynatılacak dosya (hafif video kopyası).</summary>
    public string UrlFor(string? playPath = null)
    {
        string url = playPath != null ? ToWallUrl(playPath) : RawUrl;
        return Kind switch
        {
            WallKind.Video => "https://app.local/player.html?src=" + Uri.EscapeDataString(url),
            WallKind.Shader => "https://app.local/glsl.html?src=" + Uri.EscapeDataString(url),
            _ => url,
        };
    }
}

internal static class Library
{
    public static readonly string[] VideoExt = [".mp4", ".webm", ".m4v", ".mov"];
    public static readonly string[] WebExt = [".html", ".htm"];
    public static readonly string[] ShaderExt = [".glsl", ".frag"];

    public static WallKind? KindOf(string path)
    {
        var e = Path.GetExtension(path).ToLowerInvariant();
        if (VideoExt.Contains(e)) return WallKind.Video;
        if (WebExt.Contains(e)) return WallKind.Web;
        if (ShaderExt.Contains(e)) return WallKind.Shader;
        return null;
    }

    public static List<WallItem> Scan()
    {
        var list = new List<WallItem>();
        var root = AppPaths.Wallpapers;
        if (!Directory.Exists(root)) return list;

        foreach (var dir in Directory.EnumerateDirectories(root))
        {
            var name = Path.GetFileName(dir);
            if (name.StartsWith('_') || name.StartsWith('.')) continue;
            try
            {
                string? title = null, file = null;
                var meta = Path.Combine(dir, "wallpaper.json");
                var lively = Path.Combine(dir, "LivelyInfo.json");
                if (File.Exists(meta))
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(meta));
                    title = Str(doc.RootElement, "title");
                    file = Str(doc.RootElement, "file");
                }
                else if (File.Exists(lively)) // LivelyInfo.json biçimindeki klasörler
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(lively));
                    title = Str(doc.RootElement, "Title");
                    var fn = Str(doc.RootElement, "FileName");
                    if (fn != null) file = Path.GetFileName(fn);
                }

                string? full = file != null ? Path.Combine(dir, file) : null;
                if (full == null || !File.Exists(full))
                {
                    full = Path.Combine(dir, "index.html");
                    if (!File.Exists(full))
                        full = Directory.EnumerateFiles(dir).FirstOrDefault(f => KindOf(f) is WallKind.Video or WallKind.Shader);
                }
                if (full == null || !File.Exists(full)) continue;
                var kind = KindOf(full);
                if (kind == null) continue;
                list.Add(new WallItem(name, string.IsNullOrWhiteSpace(title) ? name : title!, kind.Value, full));
            }
            catch (Exception ex) { Log.Write($"Klasör okunamadı ({name}): {ex.Message}"); }
        }

        foreach (var f in Directory.EnumerateFiles(root))
        {
            var kind = KindOf(f);
            if (kind == null) continue;
            list.Add(new WallItem(Path.GetFileName(f), Path.GetFileNameWithoutExtension(f), kind.Value, f));
        }

        var cmp = StringComparer.Create(new CultureInfo("tr-TR"), true);
        return list.OrderBy(i => i.Title, cmp).ToList();
    }

    private static string? Str(JsonElement e, string prop) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
