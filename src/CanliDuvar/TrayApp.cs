using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace CanliDuvar;

internal sealed class TrayApp : ApplicationContext
{
    public const string Version = "1.3.0";
    private static readonly TimeSpan HideAfter = TimeSpan.FromSeconds(6);

    private readonly Settings _s = Settings.Load();
    private readonly NotifyIcon _tray;
    private readonly ContextMenuStrip _menu = new();
    private readonly PauseMonitor _pm = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 400 };
    private readonly MessageWindow _msg = new();
    private readonly List<WallpaperView> _views = [];
    private readonly List<DateTime?> _hideableSince = [];
    private readonly SynchronizationContext _ui;
    private readonly Icon _iconPlay, _iconPause, _iconBig;
    private readonly string? _snapshotDir;
    private readonly string? _benchFile;
    private readonly bool _firstRun;
    private readonly string[] _startArgs;
    private readonly HashSet<string> _previewTried = [];
    private readonly AudioService _audio = new();
    private DateTime _nextRotate = DateTime.MaxValue;
    private string? _phase;
    private CancellationTokenSource? _optimizing;
    private DateTime _optimizeAfter = DateTime.MinValue;

    private Task<CoreWebView2Environment>? _envTask;
    private CoreWebView2Environment? _env;
    private DesktopLayout? _layout;
    private List<WallItem> _lib = [];
    private WallItem? _current;
    private UiWindow? _win;
    private bool _building, _exiting, _adding;
    private DateTime? _rebuildAt;
    private DateTime? _playingSince;
    private bool _resetEnvOnRebuild;
    private int _webLogCount;
    private int _zFixes;
    private string _lastTip = "";
    private PauseState _lastState = new(PauseLevel.None, "başlatılıyor", false);

    public TrayApp(string[] args)
    {
        _ui = SynchronizationContext.Current!;
        _startArgs = args;
        _firstRun = !File.Exists(AppPaths.SettingsFile);
        int si = Array.IndexOf(args, "--snapshot");
        if (si >= 0 && si + 1 < args.Length) _snapshotDir = args[si + 1];
        int bi = Array.IndexOf(args, "--bench");
        if (bi >= 0 && bi + 1 < args.Length) _benchFile = args[bi + 1];

        _iconPlay = LoadIcon(SystemInformation.SmallIconSize);
        _iconBig = LoadIcon(new Size(32, 32));
        _iconPause = MakePausedIcon(_iconPlay);

        _menu.Opening += (_, _) => BuildMenu();
        _tray = new NotifyIcon { Icon = _iconPlay, Text = "Canlı Duvar", ContextMenuStrip = _menu, Visible = true };
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowUi(); };
        _tray.BalloonTipClicked += (_, _) => ShowUi();

        _msg.ExplorerRestarted += () => { Log.Write("Explorer yeniden başladı"); ScheduleRebuild(1500); };
        _msg.DisplayChanged += () => { if (ScreensChanged()) { Log.Write("Ekran düzeni değişti"); ScheduleRebuild(1500); } };
        _msg.DisplayPower += on => { _pm.DisplayOff = !on; Tick(); };
        _msg.HotkeyPressed += TogglePause;
        if (_s.Hotkey && !_msg.SetHotkey(true)) Log.Write("Ctrl+Alt+P kısayolu alınamadı (başka program kullanıyor)");
        _audio.Spectrum += json => _ui.Post(_ =>
        {
            foreach (var v in _views)
                if (v.WantsAudio && v.Level == PauseLevel.None) v.PostJson(json);
        }, null);
        ResetRotateTimer();
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

        _timer.Tick += (_, _) => Tick();
        Startup.RefreshPath();
        _s.Save();
        _ = StartAsync(args.Contains("--autostart"));
    }

    // ================================================================ yaşam döngüsü

    private async Task StartAsync(bool autostart)
    {
        Log.Write($"Başlıyor v{Version}. Kök: {AppPaths.Root}{(autostart ? " (otomatik başlatma)" : "")}");
        if (_snapshotDir == null && _benchFile == null)
        {
            try { Integration.Register(Version, createDesktopShortcut: _firstRun); }
            catch (Exception ex) { Log.Write("Kayıt hatası: " + ex.Message); }
        }
        if (autostart) await Task.Delay(3000); // açılışta masaüstü yerleşsin
        _lib = Library.Scan();
        await BuildAsync();
        _timer.Start();
        try { BuildMenu(); Log.Write($"Tepsi menüsü hazır: {_menu.Items.Count} öğe, {_lib.Count} duvar kâğıdı, açılışta başlat={Startup.IsEnabled}"); }
        catch (Exception ex) { Log.Write("Menü hatası: " + ex); }
        if (_snapshotDir != null) { await RunSnapshotsAsync(_snapshotDir); return; }
        if (_benchFile != null) { await RunBenchAsync(_benchFile); return; }
        var dropped = _startArgs.Where(a => !a.StartsWith("--") && (File.Exists(a) || Directory.Exists(a))).ToArray();
        if (dropped.Length > 0) { AddPaths(dropped); return; }
        if (!autostart) ShowUi(); // elle açıldıysa pencere gelsin
    }

    private Task<CoreWebView2Environment> GetEnvAsync() => _envTask ??= CreateEnvAsync();

    private async Task<CoreWebView2Environment> CreateEnvAsync()
    {
        var opts = new CoreWebView2EnvironmentOptions(
            "--autoplay-policy=no-user-gesture-required " +
            "--disable-features=Translate,msSmartScreenProtection,msEdgeEnableNurturingFramework " +
            "--disable-background-networking --no-first-run");
        var env = await CoreWebView2Environment.CreateAsync(null, AppPaths.WebViewData, opts);
        env.ProcessInfosChanged += (_, _) => LowerWebViewPriority();
        env.BrowserProcessExited += (_, _) => { Log.Write("WebView2 tarayıcı süreci kapandı"); _resetEnvOnRebuild = true; ScheduleRebuild(1000); };
        Log.Write("WebView2 " + env.BrowserVersionString);
        _env = env;
        return env;
    }

    /// <summary>Kendi WebView2 süreçlerimizi "normalin altı" önceliğe çeker: Chrome, oyun vb. hep önce gelir.</summary>
    private void LowerWebViewPriority()
    {
        try
        {
            foreach (var pi in _env!.GetProcessInfos())
            {
                try
                {
                    using var p = Process.GetProcessById(pi.ProcessId);
                    if (p.PriorityClass is ProcessPriorityClass.Normal or ProcessPriorityClass.AboveNormal)
                        p.PriorityClass = ProcessPriorityClass.BelowNormal;
                }
                catch { }
            }
        }
        catch { }
    }

    private async Task BuildAsync()
    {
        if (_building) { ScheduleRebuild(1000); return; }
        _building = true;
        try
        {
            DisposeViews();
            if (_resetEnvOnRebuild) { _envTask = null; _env = null; _resetEnvOnRebuild = false; }

            DesktopLayout? layout = null;
            for (int i = 0; i < 30 && layout == null && !_exiting; i++)
            {
                layout = DesktopLayout.Find();
                if (layout == null) await Task.Delay(1000);
            }
            if (layout == null) { Log.Write("Masaüstü penceresi bulunamadı, tekrar denenecek"); ScheduleRebuild(5000); return; }
            _layout = layout;
            Log.Write("Masaüstü: " + layout);

            var env = await GetEnvAsync();
            var script = InjectScript();
            foreach (var scr in Screen.AllScreens)
            {
                var v = new WallpaperView(scr.Bounds, layout);
                v.WebMessage += OnWebMessage;
                v.Crashed += () => { _resetEnvOnRebuild = true; ScheduleRebuild(1500); };
                _views.Add(v);
                _hideableSince.Add(null);
                await v.InitAsync(env, script);
                v.SetMuted(!_s.VideoAudio);
                Log.Write($"Ekran {scr.DeviceName} {scr.Bounds}");
            }
            LowerWebViewPriority();
            NavigateCurrent();
        }
        catch (Exception ex)
        {
            Log.Write("Kurulum hatası: " + ex);
            ScheduleRebuild(5000);
        }
        finally { _building = false; }
    }

    private void DisposeViews()
    {
        foreach (var v in _views) v.Dispose();
        _views.Clear();
        _hideableSince.Clear();
        if (_layout is { Raised: false }) DesktopLayout.RepaintStaticWallpaper();
    }

    private void ScheduleRebuild(int delayMs)
    {
        var at = DateTime.Now.AddMilliseconds(delayMs);
        if (_rebuildAt == null || at > _rebuildAt) _rebuildAt = at;
    }

    private string InjectScript()
    {
        var cfg = JsonSerializer.Serialize(new
        {
            fps = _s.FpsLimit, scale = _s.Scale, fit = _s.VideoFit, audio = _s.VideoAudio, volume = _s.VideoVolume,
            dim = _s.Dim, speed = _s.Speed,
        });
        string js = "";
        try { js = File.ReadAllText(Path.Combine(AppPaths.Web, "inject.js")); }
        catch (Exception ex) { Log.Write("inject.js okunamadı: " + ex.Message); }
        return $"window.__cdConfig = {cfg};\n{js}";
    }

    // ================================================================ periyodik kontrol (400 ms, çok ucuz)

    private void Tick()
    {
        if (_exiting) return;
        if (_rebuildAt is { } at && DateTime.Now >= at && !_building)
        {
            _rebuildAt = null;
            _ = BuildAsync();
            return;
        }
        if (_building || _views.Count == 0) return;

        if (_views.Any(v => !v.IsAttached))
        {
            Log.Write("Masaüstü penceresi değişmiş, yeniden bağlanılıyor");
            ScheduleRebuild(500);
            return;
        }
        foreach (var v in _views)
            if (v.EnsureZOrder() && ++_zFixes % 20 == 1) Log.Write("Z-sırası düzeltildi");

        if (_snapshotDir != null || _benchFile != null) return;

        var states = _pm.Evaluate(_s, _views.Select(v => v.ScreenBounds).ToArray());
        var now = DateTime.Now;
        for (int i = 0; i < _views.Count; i++)
        {
            var st = states[i];
            var level = st.Level;
            if (level != PauseLevel.None && st.Hideable)
            {
                _hideableSince[i] ??= now;
                if (now - _hideableSince[i]!.Value >= HideAfter) level = PauseLevel.Hidden;
            }
            else _hideableSince[i] = null;

            if (_views[i].Level != level)
            {
                Log.Write($"Ekran {i}: {LevelText(level)} ({st.Reason})");
                _views[i].SetLevel(level);
            }
        }
        UpdateStatus(states[0]);
        MaybeCapturePreview();
        UpdateAudio();
        RunSchedule();
        MaybeOptimizeVideo();
    }

    // ================================================================ video hafifletme

    private static Size LargestScreen() =>
        Screen.AllScreens.Select(s => s.Bounds.Size).OrderByDescending(s => (long)s.Width * s.Height).First();

    /// <summary>Oynatılacak adres: hafif kopya hazırsa o, değilse orijinal.</summary>
    private string PlayUrl(WallItem item) =>
        item.UrlFor(_s.OptimizeVideos ? VideoOptimizer.Ready(item, LargestScreen(), _s.FpsLimit) : null);

    /// <summary>Tam ekran oyun/uygulama ya da sunum açık (öndeki pencere olması gerekmez).</summary>
    private static bool GameRunning() =>
        Native.SHQueryUserNotificationState(out var q) == 0 && (int)q is 2 or 3 or 4;

    /// <summary>Seçili video ekrana göre büyükse arka planda hafif kopyasını üretir. Oyun varken yapmaz, oyun açılırsa bırakır.</summary>
    private async void MaybeOptimizeVideo()
    {
        if (_optimizing != null)
        {
            if (GameRunning()) _optimizing.Cancel();
            return;
        }
        if (!_s.OptimizeVideos || _current is not { Kind: WallKind.Video } item || DateTime.Now < _optimizeAfter) return;
        _optimizeAfter = DateTime.Now.AddSeconds(5); // her tikte diske bakma
        var screen = LargestScreen();
        int fps = _s.FpsLimit;
        if (!VideoOptimizer.Undecided(item, screen, fps) || GameRunning()) return;

        using var cts = _optimizing = new CancellationTokenSource();
        bool made;
        try { made = await VideoOptimizer.CreateAsync(item, screen, fps, cts.Token); }
        finally { _optimizing = null; }
        if (_exiting || !made) { _optimizeAfter = DateTime.Now.AddSeconds(30); return; }
        if (_current?.Id == item.Id) { NavigateCurrent(); PushState(); }
        _win?.Toast($"“{item.Title}” ekranına göre hafifletildi.");
    }

    // ================================================================ müzik, otomatik değiştirme, gece/gündüz

    private void UpdateAudio()
    {
        bool need = _views.Any(v => v.WantsAudio && v.Level == PauseLevel.None);
        if (need && !_audio.Running) _audio.Start(_s.FpsLimit);
        else if (!need && _audio.Running) _audio.Stop();
    }

    private void ResetRotateTimer() => _nextRotate = DateTime.Now.AddMinutes(Math.Max(1, _s.RotateMinutes));

    private List<WallItem> RotationPool()
    {
        var pool = _s.RotateIds.Count > 0 ? _lib.Where(i => _s.RotateIds.Contains(i.Id)).ToList() : _lib;
        return pool.Count > 0 ? pool : _lib;
    }

    /// <summary>Sıradaki duvar kâğıdı (döngü listesinden; liste boşsa tüm kütüphaneden).</summary>
    private void Next(bool manual)
    {
        var pool = RotationPool();
        if (pool.Count == 0) return;
        WallItem next;
        if (_s.RotateShuffle && pool.Count > 1)
        {
            do next = pool[Random.Shared.Next(pool.Count)]; while (next.Id == _current?.Id);
        }
        else
        {
            int idx = pool.FindIndex(i => i.Id == _current?.Id);
            next = pool[(idx + 1) % pool.Count];
        }
        if (!manual) Log.Write("Otomatik değiştirme: " + next.Title);
        Select(next, notify: manual);
    }

    private static TimeSpan ParseTime(string s, TimeSpan def) =>
        TimeSpan.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, out var t) && t >= TimeSpan.Zero && t < TimeSpan.FromDays(1) ? t : def;

    private bool IsDay()
    {
        var now = DateTime.Now.TimeOfDay;
        var d = ParseTime(_s.DayStart, TimeSpan.FromHours(7));
        var n = ParseTime(_s.NightStart, TimeSpan.FromHours(20));
        return d <= n ? now >= d && now < n : now >= d || now < n;
    }

    private void RunSchedule()
    {
        if (_s.Mode == "rotate")
        {
            if (_lastState.Level == PauseLevel.None && DateTime.Now >= _nextRotate) Next(manual: false);
        }
        else if (_s.Mode == "daynight")
        {
            var phase = IsDay() ? "day" : "night";
            if (phase == _phase) return;
            _phase = phase;
            var id = phase == "day" ? _s.DayId : _s.NightId;
            var target = _lib.FirstOrDefault(i => i.Id == id);
            if (target != null && target.Id != _current?.Id)
            {
                Log.Write($"{(phase == "day" ? "Gündüz" : "Gece")} duvar kâğıdı: {target.Title}");
                Select(target, notify: false);
            }
        }
    }

    private static string LevelText(PauseLevel l) => l switch
    {
        PauseLevel.None => "oynatılıyor",
        PauseLevel.Soft => "duraklatıldı",
        _ => "askıya alındı",
    };

    private void UpdateStatus(PauseState st)
    {
        if (st != _lastState)
        {
            _lastState = st;
            _playingSince = st.Level == PauseLevel.None ? DateTime.Now : null;
            PushState();
        }
        string title = _current?.Title ?? "duvar kâğıdı yok";
        string tip = st.Level == PauseLevel.None ? $"Canlı Duvar – {title}" : $"Canlı Duvar – {title}\nDuraklatıldı: {st.Reason}";
        if (tip.Length > 127) tip = tip[..127];
        if (tip == _lastTip) return;
        _lastTip = tip;
        _tray.Text = tip;
        _tray.Icon = st.Level == PauseLevel.None ? _iconPlay : _iconPause;
    }

    // ================================================================ otomatik önizleme

    /// <summary>Önizlemesi olmayan duvar kâğıdı birkaç saniye oynayınca bir kare yakalanıp küçük JPEG olarak saklanır.</summary>
    private async void MaybeCapturePreview()
    {
        var item = _current;
        if (item == null || _playingSince == null || DateTime.Now - _playingSince.Value < TimeSpan.FromSeconds(4)) return;
        if (_previewTried.Contains(item.Id) || item.ThumbUrl != null) return;
        _previewTried.Add(item.Id);
        if (await SavePreviewAsync(item)) PushState();
    }

    private async Task<bool> SavePreviewAsync(WallItem item)
    {
        if (_views.Count == 0) return false;
        try
        {
            using var ms = new MemoryStream();
            if (!await _views[0].CaptureAsync(ms)) return false;
            ms.Position = 0;
            await Task.Run(() =>
            {
                using var src = Image.FromStream(ms);
                using var bmp = new Bitmap(480, 270);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(src, 0, 0, 480, 270);
                }
                Directory.CreateDirectory(AppPaths.Previews);
                var enc = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
                using var p = new EncoderParameters(1);
                p.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 85L);
                bmp.Save(item.GeneratedPreview, enc, p);
            });
            Log.Write("Önizleme kaydedildi: " + item.Title);
            return true;
        }
        catch (Exception ex) { Log.Write("Önizleme alınamadı: " + ex.Message); return false; }
    }

    // ================================================================ duvar kâğıdı seçimi ve ayarlar

    private void NavigateCurrent()
    {
        if (_lib.Count == 0) _lib = Library.Scan();
        _current = _lib.FirstOrDefault(i => i.Id == _s.Wallpaper) ?? _lib.FirstOrDefault();
        _webLogCount = 0;
        _playingSince = _lastState.Level == PauseLevel.None ? DateTime.Now : null;
        if (_current == null) { Log.Write("Kütüphane boş"); return; }
        var url = PlayUrl(_current);
        Log.Write($"Duvar kâğıdı: {_current.Title} -> {url}");
        foreach (var v in _views) v.Navigate(url);
        _lastTip = "";
    }

    private void Select(WallItem item, bool notify = true)
    {
        _s.Wallpaper = item.Id;
        if (notify) _s.UserPaused = false;
        _s.Save();
        ResetRotateTimer();
        NavigateCurrent();
        if (notify) Tick();
        PushState();
        if (notify && _lastState.Level != PauseLevel.None && _lastState.Hideable)
        {
            var text = $"Şu an duraklatılmış ({_lastState.Reason}). Masaüstü görününce başlayacak.";
            if (_win != null) _win.Toast($"{item.Title} seçildi. {text}");
            else _tray.ShowBalloonTip(4000, item.Title, "Seçildi. " + text, ToolTipIcon.Info);
        }
    }

    private async void ApplyConfig()
    {
        _s.Save();
        var script = InjectScript();
        foreach (var v in _views)
        {
            v.SetMuted(!_s.VideoAudio);
            await v.SetScriptAsync(script);
            v.Reload();
        }
        PushState();
    }

    private void TogglePause()
    {
        _s.UserPaused = !_s.UserPaused;
        _s.Save();
        Tick();
        PushState();
    }

    private void OnWebMessage(string msg)
    {
        if (++_webLogCount > 30) return;
        try
        {
            using var doc = JsonDocument.Parse(msg);
            Log.Write($"[sayfa] {doc.RootElement.GetProperty("type").GetString()}: {doc.RootElement.GetProperty("msg").GetString()}");
        }
        catch { Log.Write("[sayfa] " + msg); }
    }

    // ================================================================ ana pencere

    private void ShowUi(string? page = null)
    {
        if (_win == null || _win.IsDisposed)
        {
            _win = new UiWindow(GetEnvAsync, HandleUi, _iconBig);
            _win.FormClosed += (_, _) => _win = null; // Close() pencereyi kendisi yok eder
            PushState();
        }
        _win.Show();
        if (_win.WindowState == FormWindowState.Minimized) _win.WindowState = FormWindowState.Normal;
        _win.TopMost = true; // öne getir
        _win.TopMost = false;
        Native.SetForegroundWindow(_win.Handle);
        _win.Activate();
        if (page != null) _win.Post(JsonSerializer.Serialize(new { type = "page", page }));
    }

    private static string KindStr(WallKind k) => k switch { WallKind.Video => "video", WallKind.Shader => "shader", _ => "web" };

    private void PushState()
    {
        if (_win == null) return;
        bool startup = false;
        try { startup = Startup.IsEnabled; } catch { }
        var st = _lastState;
        var json = JsonSerializer.Serialize(new
        {
            type = "state",
            version = Version,
            root = AppPaths.Root,
            currentTitle = _current?.Title,
            startup,
            library = _lib.Select(i => new
            {
                id = i.Id, title = i.Title, kind = KindStr(i.Kind), thumb = i.ThumbUrl,
                video = i.Kind == WallKind.Video ? i.RawUrl : null, current = i.Id == _current?.Id,
                inRotation = _s.RotateIds.Contains(i.Id),
            }),
            status = new { playing = st.Level == PauseLevel.None, reason = st.Reason, hideable = st.Hideable, userPaused = _s.UserPaused },
            settings = new
            {
                pauseOnFullscreen = _s.PauseOnFullscreen, pauseOnMaximized = _s.PauseOnMaximized, pauseOnBattery = _s.PauseOnBattery,
                fpsLimit = _s.FpsLimit, quality = _s.Quality, videoFit = _s.VideoFit, videoAudio = _s.VideoAudio, videoVolume = _s.VideoVolume,
                optimizeVideos = _s.OptimizeVideos,
                dim = _s.Dim, speed = _s.Speed, mode = _s.Mode, rotateMinutes = _s.RotateMinutes, rotateShuffle = _s.RotateShuffle,
                dayId = _s.DayId, nightId = _s.NightId, dayStart = _s.DayStart, nightStart = _s.NightStart,
                idlePauseMinutes = _s.IdlePauseMinutes, hotkey = _s.Hotkey,
            },
            nextChange = _s.Mode == "rotate" && _nextRotate != DateTime.MaxValue ? _nextRotate.ToString("HH:mm") : null,
        });
        _win.Post(json);
    }

    private void HandleUi(UiWindow win, JsonElement m, IReadOnlyList<string> paths)
    {
        string cmd = m.TryGetProperty("cmd", out var c) ? c.GetString() ?? "" : "";
        WallItem? Find() => m.TryGetProperty("id", out var id) ? _lib.FirstOrDefault(i => i.Id == id.GetString()) : null;
        switch (cmd)
        {
            case "ready":
                _lib = Library.Scan();
                PushState();
                break;
            case "select":
                if (Find() is { } sel) Select(sel);
                break;
            case "togglePause":
                TogglePause();
                break;
            case "next":
                Next(manual: true);
                break;
            case "toggleRotate":
                if (Find() is { } rot)
                {
                    if (!_s.RotateIds.Remove(rot.Id)) _s.RotateIds.Add(rot.Id);
                    _s.Save();
                    win.Toast(_s.RotateIds.Contains(rot.Id) ? $"“{rot.Title}” döngü listesine eklendi." : $"“{rot.Title}” döngü listesinden çıkarıldı.");
                    PushState();
                }
                break;
            case "add":
                using (var dlg = new OpenFileDialog
                {
                    Title = "Duvar kâğıdı ekle",
                    Multiselect = true,
                    Filter = "Duvar kâğıtları (video, HTML, shader)|*.mp4;*.webm;*.m4v;*.mov;*.html;*.htm;*.glsl;*.frag|Tüm dosyalar|*.*",
                })
                {
                    if (dlg.ShowDialog(win) == DialogResult.OK) AddPaths(dlg.FileNames);
                }
                break;
            case "drop":
                if (paths.Count > 0) AddPaths(paths.ToArray());
                break;
            case "delete":
                if (Find() is { } del) Delete(del);
                break;
            case "reveal":
                if (Find() is { } rev)
                    Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{rev.EntryPath}\"") { UseShellExecute = true });
                break;
            case "openFolder":
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppPaths.Wallpapers}\"") { UseShellExecute = true });
                break;
            case "openLog":
                if (File.Exists(AppPaths.LogFile))
                    Process.Start(new ProcessStartInfo(AppPaths.LogFile) { UseShellExecute = true });
                break;
            case "set":
                ApplySetting(m.GetProperty("key").GetString() ?? "", m.GetProperty("value"));
                break;
        }
    }

    private void ApplySetting(string key, JsonElement v)
    {
        bool reload = false;
        switch (key)
        {
            case "pauseOnFullscreen": _s.PauseOnFullscreen = v.GetBoolean(); break;
            case "pauseOnMaximized": _s.PauseOnMaximized = v.GetBoolean(); break;
            case "pauseOnBattery": _s.PauseOnBattery = v.GetBoolean(); break;
            case "fpsLimit": _s.FpsLimit = Math.Clamp(v.GetInt32(), 5, 240); reload = true; break;
            case "quality": _s.Quality = v.GetString() is "dusuk" or "yuksek" ? v.GetString()! : "orta"; reload = true; break;
            case "videoFit": _s.VideoFit = v.GetString() is "contain" or "fill" ? v.GetString()! : "cover"; reload = true; break;
            case "videoAudio": _s.VideoAudio = v.GetBoolean(); reload = true; break;
            case "videoVolume": _s.VideoVolume = Math.Clamp(v.GetInt32(), 0, 100); reload = true; break;
            case "optimizeVideos": _s.OptimizeVideos = v.GetBoolean(); _optimizeAfter = DateTime.MinValue; NavigateCurrent(); break;
            case "dim": _s.Dim = Math.Clamp(v.GetInt32(), 0, 80); reload = true; break;
            case "speed": _s.Speed = Math.Clamp(v.GetDouble(), 0.25, 3); reload = true; break;
            case "mode":
                _s.Mode = v.GetString() is "rotate" or "daynight" ? v.GetString()! : "single";
                _phase = null; ResetRotateTimer();
                if (_s.Mode == "daynight")
                {
                    _s.DayId ??= _current?.Id;
                    _s.NightId ??= _lib.FirstOrDefault(i => i.Id == "nebula")?.Id ?? _current?.Id;
                }
                break;
            case "rotateMinutes": _s.RotateMinutes = Math.Clamp(v.GetInt32(), 1, 1440); ResetRotateTimer(); break;
            case "rotateShuffle": _s.RotateShuffle = v.GetBoolean(); break;
            case "dayId": _s.DayId = v.GetString(); _phase = null; break;
            case "nightId": _s.NightId = v.GetString(); _phase = null; break;
            case "dayStart": _s.DayStart = ParseTime(v.GetString() ?? "", TimeSpan.FromHours(7)).ToString(@"hh\:mm"); _phase = null; break;
            case "nightStart": _s.NightStart = ParseTime(v.GetString() ?? "", TimeSpan.FromHours(20)).ToString(@"hh\:mm"); _phase = null; break;
            case "idlePauseMinutes": _s.IdlePauseMinutes = Math.Clamp(v.GetInt32(), 0, 240); break;
            case "hotkey":
                if (_msg.SetHotkey(v.GetBoolean())) _s.Hotkey = v.GetBoolean();
                else { _s.Hotkey = false; _win?.Toast("Ctrl+Alt+P başka bir program tarafından kullanılıyor."); }
                break;
            case "startup":
                try { Startup.Set(v.GetBoolean()); Log.Write("Açılışta başlat: " + v.GetBoolean()); }
                catch (Exception ex) { _win?.Toast("Ayar yazılamadı: " + ex.Message); }
                break;
            default: return;
        }
        _s.Save();
        if (reload) ApplyConfig();
        Tick();
        PushState();
    }

    private void Delete(WallItem item)
    {
        try
        {
            var path = item.EntryPath;
            if (Directory.Exists(path))
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(path,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            else if (File.Exists(path))
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            try { File.Delete(item.GeneratedPreview); } catch { }
            VideoOptimizer.Forget(item);
            Log.Write("Silindi (geri dönüşüm kutusu): " + item.Title);
            _lib = Library.Scan();
            if (_current?.Id == item.Id)
            {
                if (_lib.FirstOrDefault() is { } first) Select(first);
                else { _current = null; foreach (var v in _views) v.Navigate("about:blank"); }
            }
            _win?.Toast($"“{item.Title}” geri dönüşüm kutusuna taşındı.");
        }
        catch (Exception ex) { _win?.Toast("Silinemedi: " + ex.Message); }
        PushState();
    }

    // ================================================================ ekleme

    private static bool IsWallpaperFolder(string dir) =>
        File.Exists(Path.Combine(dir, "index.html")) || File.Exists(Path.Combine(dir, "LivelyInfo.json"))
        || File.Exists(Path.Combine(dir, "wallpaper.json"))
        || Directory.EnumerateFiles(dir).Any(f => Library.KindOf(f) is WallKind.Video or WallKind.Shader);

    /// <summary>Dosya/klasörleri Wallpapers'a kopyalar ve ilkini duvar kâğıdı yapar (pencere, sürükle-bırak, kısayola bırakma).</summary>
    public async void AddPaths(string[] paths)
    {
        void Notify(string title, string text, ToolTipIcon icon)
        {
            if (_win != null) _win.Toast(text);
            else _tray.ShowBalloonTip(3000, title, text, icon);
        }
        if (_adding) { Notify("Canlı Duvar", "Önceki kopyalama bitmeden yenisi eklenemiyor.", ToolTipIcon.Warning); return; }
        _adding = true;
        var added = new List<string>();
        var skipped = new List<string>();
        try
        {
            Notify("Canlı Duvar", "Ekleniyor…", ToolTipIcon.Info);
            await Task.Run(() =>
            {
                var wall = AppPaths.Wallpapers.TrimEnd('\\');
                foreach (var raw in paths)
                {
                    var src = Path.GetFullPath(raw.TrimEnd('\\'));
                    if (string.Equals(Path.GetDirectoryName(src), wall, StringComparison.OrdinalIgnoreCase))
                    {
                        added.Add(Path.GetFileName(src)); // zaten kütüphanede
                        continue;
                    }
                    if (Directory.Exists(src))
                    {
                        if (!IsWallpaperFolder(src)) { skipped.Add(Path.GetFileName(src)); continue; }
                        var dest = UniquePath(Path.Combine(AppPaths.Wallpapers, Path.GetFileName(src)), isDir: true);
                        CopyDir(src, dest);
                        added.Add(Path.GetFileName(dest));
                    }
                    else if (File.Exists(src) && Library.KindOf(src) != null)
                    {
                        var dest = UniquePath(Path.Combine(AppPaths.Wallpapers, Path.GetFileName(src)), isDir: false);
                        File.Copy(src, dest);
                        added.Add(Path.GetFileName(dest));
                    }
                    else skipped.Add(Path.GetFileName(src));
                }
            });
        }
        catch (Exception ex) { Notify("Canlı Duvar", "Kopyalanamadı: " + ex.Message, ToolTipIcon.Error); }
        finally { _adding = false; }

        Log.Write($"Eklendi: {string.Join(", ", added)}{(skipped.Count > 0 ? " | desteklenmeyen: " + string.Join(", ", skipped) : "")}");
        _lib = Library.Scan();
        if (added.Count > 0)
        {
            var first = _lib.FirstOrDefault(i => i.Id == added[0]);
            if (first != null) Select(first);
            Notify("Duvar kâğıdı eklendi", "Eklendi: " + string.Join(", ", added), ToolTipIcon.Info);
        }
        else if (skipped.Count > 0)
            Notify("Eklenemedi", "Desteklenen türler: mp4, webm, mov, m4v, html, glsl/frag ya da index.html içeren klasör.", ToolTipIcon.Warning);
        PushState();
    }

    private static string UniquePath(string path, bool isDir)
    {
        bool Exists(string p) => isDir ? Directory.Exists(p) : File.Exists(p);
        if (!Exists(path)) return path;
        string dir = Path.GetDirectoryName(path)!, name = isDir ? Path.GetFileName(path) : Path.GetFileNameWithoutExtension(path);
        string ext = isDir ? "" : Path.GetExtension(path);
        for (int i = 2; ; i++)
        {
            var p = Path.Combine(dir, $"{name} ({i}){ext}");
            if (!Exists(p)) return p;
        }
    }

    private static void CopyDir(string src, string dest)
    {
        Directory.CreateDirectory(dest);
        foreach (var f in Directory.EnumerateFiles(src)) File.Copy(f, Path.Combine(dest, Path.GetFileName(f)));
        foreach (var d in Directory.EnumerateDirectories(src)) CopyDir(d, Path.Combine(dest, Path.GetFileName(d)));
    }

    // ================================================================ tepsi menüsü (hızlı erişim)

    private void BuildMenu()
    {
        _lib = Library.Scan();
        var old = _menu.Items.Cast<ToolStripItem>().ToList();
        _menu.Items.Clear();
        foreach (var o in old) o.Dispose();

        var open = Item("Canlı Duvar'ı aç", () => ShowUi());
        open.Font = new Font(open.Font, FontStyle.Bold);
        _menu.Items.Add(open);
        _menu.Items.Add(new ToolStripSeparator());

        var walls = new ToolStripMenuItem("Duvar kâğıdı");
        foreach (var item in _lib)
        {
            var mi = new ToolStripMenuItem($"{item.Title}   ·  {KindStr(item.Kind)}") { Checked = item.Id == _current?.Id };
            mi.Click += (_, _) => Select(item);
            walls.DropDownItems.Add(mi);
        }
        if (_lib.Count == 0) walls.DropDownItems.Add(new ToolStripMenuItem("(boş)") { Enabled = false });
        walls.DropDownItems.Add(new ToolStripSeparator());
        walls.DropDownItems.Add(Item("Ekle…", () => ShowUi("library")));
        _menu.Items.Add(walls);

        _menu.Items.Add(Item(_s.UserPaused ? "▶  Devam et" : "❚❚  Duraklat", TogglePause));
        _menu.Items.Add(Item("⏭  Sonraki duvar kâğıdı", () => Next(manual: true)));
        var game = new ToolStripMenuItem("Oyundayken duraklat") { Checked = _s.PauseOnFullscreen };
        game.Click += (_, _) => { _s.PauseOnFullscreen = !_s.PauseOnFullscreen; _s.Save(); Tick(); PushState(); };
        _menu.Items.Add(game);
        _menu.Items.Add(Item("Ayarlar…", () => ShowUi("settings")));
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(Item("Çıkış", ExitThread));
    }

    private static ToolStripMenuItem Item(string text, Action a)
    {
        var mi = new ToolStripMenuItem(text);
        mi.Click += (_, _) => a();
        return mi;
    }

    // ================================================================ sistem olayları

    private void OnSessionSwitch(object? s, SessionSwitchEventArgs e) => _ui.Post(_ =>
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect)
            _pm.Locked = true;
        else if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect)
            _pm.Locked = false;
        Tick();
    }, null);

    private void OnDisplaySettingsChanged(object? s, EventArgs e) => _ui.Post(_ =>
    {
        if (ScreensChanged()) { Log.Write("Ekran ayarları değişti"); ScheduleRebuild(1500); }
    }, null);

    private bool ScreensChanged()
    {
        var now = Screen.AllScreens.Select(sc => sc.Bounds).ToArray();
        var cur = _views.Select(v => v.ScreenBounds).ToArray();
        return _views.Count > 0 && !now.SequenceEqual(cur);
    }

    public void ShowAlreadyRunning() => _ui.Post(_ => ShowUi(), null);

    /// <summary>İkinci kopya (ör. kısayolun üstüne video bırakıldı) dosya yollarını kuyruğa yazar, burada eklenir.</summary>
    public void TakeQueuedPaths() => _ui.Post(_ =>
    {
        var q = Program.AddQueueFile;
        if (!File.Exists(q)) return;
        string[] lines;
        try { lines = File.ReadAllLines(q); File.Delete(q); } catch { return; }
        lines = lines.Where(l => l.Length > 0).Distinct().ToArray();
        if (lines.Length > 0) AddPaths(lines);
    }, null);

    public void RequestExit() => _ui.Post(_ => ExitThread(), null);

    // ================================================================ önizleme üretme modu (--snapshot)

    private async Task RunSnapshotsAsync(string dir)
    {
        Directory.CreateDirectory(dir);
        foreach (var v in _views) v.SetLevel(PauseLevel.None);
        foreach (var item in Library.Scan())
        {
            _s.Wallpaper = item.Id;
            NavigateCurrent();
            await Task.Delay(5000);
            if (_views.Count == 0) break;
            try
            {
                using (var fs = File.Create(Path.Combine(dir, item.PreviewKey + ".png")))
                    await _views[0].CaptureAsync(fs);
                await SavePreviewAsync(item);
                Log.Write("Snapshot: " + item.Title);
            }
            catch (Exception ex) { Log.Write("Snapshot hatası: " + ex.Message); }
        }
        ExitThread();
    }

    /// <summary>Ölçüm modu (--bench dosya): her duvar kâğıdını duraklatma kuralları olmadan 16 sn oynatır,
    /// o an oynayanı dosyaya yazar. tools/olcum.ps1 bu sırada GPU kullanımını okur. Ayarlara dokunmaz.</summary>
    private async Task RunBenchAsync(string file)
    {
        foreach (var item in Library.Scan())
            if (_s.OptimizeVideos && VideoOptimizer.Undecided(item, LargestScreen(), _s.FpsLimit))
                await VideoOptimizer.CreateAsync(item, LargestScreen(), _s.FpsLimit, CancellationToken.None);
        foreach (var v in _views) v.SetLevel(PauseLevel.None);
        foreach (var item in Library.Scan())
        {
            _s.Wallpaper = item.Id;
            NavigateCurrent();
            File.WriteAllText(file, item.Id);
            await Task.Delay(16000);
            if (item.Kind != WallKind.Video) continue;
            foreach (var v in _views) v.SetLevel(PauseLevel.Hidden); // askıdayken kalan bellek
            File.WriteAllText(file, "(askıda) " + item.Id);
            await Task.Delay(14000);
            File.WriteAllText(file, "-");
            foreach (var v in _views) v.SetLevel(PauseLevel.None);
            await Task.Delay(2000);
            try { using var fs = File.Create(file + "." + item.PreviewKey + ".png"); await _views[0].CaptureAsync(fs); } catch { } // dönüş kontrolü
        }
        File.WriteAllText(file, "BITTI");
        ExitThread();
    }

    // ================================================================ ikonlar ve çıkış

    private static Icon LoadIcon(Size size)
    {
        using var s = typeof(TrayApp).Assembly.GetManifestResourceStream("CanliDuvar.app.ico");
        return s != null ? new Icon(s, size) : SystemIcons.Application;
    }

    private static Icon MakePausedIcon(Icon baseIcon)
    {
        using var bmp = baseIcon.ToBitmap();
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int w = bmp.Width, h = bmp.Height;
            using var dim = new SolidBrush(Color.FromArgb(150, 0, 0, 0));
            g.FillRectangle(dim, 0, 0, w, h);
            using var white = new SolidBrush(Color.White);
            float bw = w * 0.16f, bh = h * 0.5f, top = h * 0.25f;
            g.FillRectangle(white, w * 0.28f, top, bw, bh);
            g.FillRectangle(white, w * 0.56f, top, bw, bh);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }

    protected override void ExitThreadCore()
    {
        if (_exiting) return;
        _exiting = true;
        _optimizing?.Cancel();
        Log.Write("Çıkılıyor");
        _timer.Stop();
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        try { _win?.Close(); } catch { }
        _audio.Dispose();
        DisposeViews();
        _tray.Visible = false;
        _tray.Dispose();
        _msg.Dispose();
        base.ExitThreadCore();
    }
}
