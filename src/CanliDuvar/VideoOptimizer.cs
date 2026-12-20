using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;

namespace CanliDuvar;

/// <summary>
/// Ekrandan büyük (ör. 1080p monitörde 4K) ya da gereğinden yüksek kare hızlı videoların ekran boyutunda bir
/// kopyasını çıkarır. Video çözme maliyeti piksel sayısıyla arttığı için GPU yükünü belirgin düşürür.
/// Windows'un kendi dönüştürücüsünü kullanır. Orijinal dosyaya dokunulmaz; kopya Wallpapers\.optimized altındadır.
/// </summary>
internal static class VideoOptimizer
{
    private static string Dir => Path.Combine(AppPaths.Wallpapers, ".optimized");

    private const int Format = 2; // dönüştürme ayarları değişince artır: eski kopyalar yenilenir

    private static string Prefix(string id) =>
        Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(id.ToLowerInvariant())))[..12] + "_";

    /// <summary>Kaynak dosya, ekran boyutu ya da FPS sınırı değişirse ad da değişir, eski kopya kullanılmaz.</summary>
    private static string OutputPath(WallItem item, Size screen, int fpsLimit)
    {
        var fi = new FileInfo(item.FullPath);
        return Path.Combine(Dir, string.Create(CultureInfo.InvariantCulture,
            $"{Prefix(item.Id)}{fi.Length:x}{fi.LastWriteTimeUtc.Ticks:x}_{screen.Width}x{screen.Height}_{fpsLimit}_v{Format}.mp4"));
    }

    private static string SkipMark(string output) => output + ".atla";

    /// <summary>Hazır hafif kopya varsa yolu, yoksa null.</summary>
    public static string? Ready(WallItem item, Size screen, int fpsLimit)
    {
        try
        {
            if (item.Kind != WallKind.Video) return null;
            var p = OutputPath(item, screen, fpsLimit);
            return File.Exists(p) ? p : null;
        }
        catch { return null; }
    }

    /// <summary>Bu video için daha önce karar verilmemiş (ne kopya var ne de "gerek yok" işareti).</summary>
    public static bool Undecided(WallItem item, Size screen, int fpsLimit)
    {
        try
        {
            if (item.Kind != WallKind.Video || !File.Exists(item.FullPath)) return false;
            var p = OutputPath(item, screen, fpsLimit);
            return !File.Exists(p) && !File.Exists(SkipMark(p));
        }
        catch { return false; }
    }

    /// <summary>Gerekliyse hafif kopyayı üretir. Üretildiyse true.</summary>
    public static async Task<bool> CreateAsync(WallItem item, Size screen, int fpsLimit, CancellationToken ct)
    {
        var output = OutputPath(item, screen, fpsLimit);
        var temp = Path.ChangeExtension(output, ".tmp.mp4");
        Directory.CreateDirectory(Dir);
        try
        {
            var src = await StorageFile.GetFileFromPathAsync(item.FullPath);
            var info = await MediaEncodingProfile.CreateFromFileAsync(src);
            // Profildeki boyut kodlayıcının dolgu satırlarını da sayabilir (ör. 2176), gerçek görüntü boyutu dosya özelliğindedir.
            var props = await src.Properties.GetVideoPropertiesAsync();
            if (props.Orientation != Windows.Storage.FileProperties.VideoOrientation.Normal) { Skip(output, "döndürülmüş video"); return false; }
            uint sw = props.Width > 0 ? props.Width : info.Video?.Width ?? 0, sh = props.Height > 0 ? props.Height : info.Video?.Height ?? 0;
            if (info.Video == null || sw == 0 || sh == 0) { Skip(output, "video bilgisi okunamadı"); return false; }

            uint num = info.Video.FrameRate.Numerator, den = Math.Max(1, info.Video.FrameRate.Denominator);
            double fps = num > 0 ? (double)num / den : 30;
            double scale = Math.Max((double)screen.Width / sw, (double)screen.Height / sh);
            bool shrink = scale < 0.85, halve = fps > fpsLimit * 1.5; // yarıya bölmek takılma yapmaz
            if (!shrink && !halve) { Skip(output, "zaten uygun boyutta"); return false; }
            if (!shrink) scale = 1;

            uint w = Even(sw * scale), h = Even(sh * scale);
            double outFps = halve ? fps / 2 : fps;
            var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p);
            profile.Video.Width = w;
            profile.Video.Height = h;
            profile.Video.PixelAspectRatio.Numerator = profile.Video.PixelAspectRatio.Denominator = 1;
            if (num > 0)
            {
                profile.Video.FrameRate.Numerator = num;
                profile.Video.FrameRate.Denominator = halve ? den * 2 : den;
            }
            profile.Video.Bitrate = (uint)Math.Clamp(w * (double)h * outFps * 0.16, 2e6, 40e6);
            if (info.Audio == null) profile.Audio = null;

            var folder = await StorageFolder.GetFolderFromPathAsync(Dir);
            var dst = await folder.CreateFileAsync(Path.GetFileName(temp), CreationCollisionOption.ReplaceExisting);
            var coder = new MediaTranscoder { HardwareAccelerationEnabled = true, AlwaysReencode = true };
            var prep = await coder.PrepareFileTranscodeAsync(src, dst, profile);
            if (!prep.CanTranscode)
            {
                TryDelete(temp);
                Skip(output, "dönüştürülemiyor: " + prep.FailureReason);
                return false;
            }
            var t0 = DateTime.Now;
            await prep.TranscodeAsync().AsTask(ct);
            if (new FileInfo(temp).Length == 0) throw new IOException("boş çıktı");
            Forget(item, except: temp); // eski ekran boyutunun kopyası kalmasın
            File.Move(temp, output, true);
            Log.Write(string.Create(CultureInfo.InvariantCulture,
                $"Video hafifletildi: {item.Title} {sw}x{sh}@{fps:0.#} -> {w}x{h}@{outFps:0.#}, {(DateTime.Now - t0).TotalSeconds:0} sn"));
            return true;
        }
        catch (OperationCanceledException)
        {
            TryDelete(temp);
            Log.Write("Video hafifletme durduruldu, sonra tekrar denenecek");
            return false;
        }
        catch (Exception ex)
        {
            TryDelete(temp);
            Skip(output, ex.Message);
            return false;
        }

        static uint Even(double v) => (uint)Math.Max(2, Math.Ceiling(v / 2 - 0.01) * 2);
    }

    /// <summary>Duvar kâğıdının üretilmiş kopyalarını ve işaretlerini siler.</summary>
    public static void Forget(WallItem item, string? except = null)
    {
        if (!Directory.Exists(Dir)) return;
        foreach (var f in Directory.EnumerateFiles(Dir, Prefix(item.Id) + "*").ToList())
            if (!string.Equals(f, except, StringComparison.OrdinalIgnoreCase)) TryDelete(f);
    }

    private static void Skip(string output, string why)
    {
        Log.Write("Video hafifletme atlandı: " + why);
        try { File.WriteAllText(SkipMark(output), why); } catch { }
    }

    private static void TryDelete(string f) { try { File.Delete(f); } catch { } }
}
