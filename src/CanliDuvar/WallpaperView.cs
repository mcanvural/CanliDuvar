using Microsoft.Web.WebView2.Core;
using static CanliDuvar.Native;

namespace CanliDuvar;

/// <summary>Bir monitör için masaüstüne gömülü WebView2 duvar kâğıdı.</summary>
internal sealed class WallpaperView : IDisposable
{
    public Rectangle ScreenBounds { get; }
    public PauseLevel Level { get; private set; } = PauseLevel.None;
    public IntPtr Handle => _host.Handle;
    public CoreWebView2? Web => _ctl?.CoreWebView2;

    private readonly HostWindow _host = new();
    private readonly DesktopLayout _layout;
    private CoreWebView2Controller? _ctl;
    private string? _scriptId;
    private string? _url;
    private bool _disposed;

    public event Action<string>? WebMessage;

    public WallpaperView(Rectangle screenBounds, DesktopLayout layout)
    {
        ScreenBounds = screenBounds;
        _layout = layout;
        _host.Create(layout.Parent, LocalRect());
        layout.EnsureBelowIcons(_host.Handle);
    }

    private Rectangle LocalRect()
    {
        var o = _layout.ClientOrigin();
        return new Rectangle(ScreenBounds.X - o.X, ScreenBounds.Y - o.Y, ScreenBounds.Width, ScreenBounds.Height);
    }

    public bool IsAttached => IsWindow(_host.Handle) && GetParent(_host.Handle) == _layout.Parent && _layout.IsAlive;

    public bool EnsureZOrder() => _layout.EnsureBelowIcons(_host.Handle);

    public async Task InitAsync(CoreWebView2Environment env, string injectScript)
    {
        _ctl = await env.CreateCoreWebView2ControllerAsync(_host.Handle);
        if (_disposed) { _ctl.Close(); return; }
        _ctl.DefaultBackgroundColor = Color.Black;
        _ctl.Bounds = new Rectangle(0, 0, ScreenBounds.Width, ScreenBounds.Height);
        _ctl.ShouldDetectMonitorScaleChanges = true;

        var wv = _ctl.CoreWebView2;
        var st = wv.Settings;
        st.AreDefaultContextMenusEnabled = false;
        st.AreDevToolsEnabled = false;
        st.IsStatusBarEnabled = false;
        st.IsZoomControlEnabled = false;
        st.AreBrowserAcceleratorKeysEnabled = false;
        st.IsPinchZoomEnabled = false;
        st.IsSwipeNavigationEnabled = false;
        st.IsGeneralAutofillEnabled = false;
        st.IsPasswordAutosaveEnabled = false;
        st.AreDefaultScriptDialogsEnabled = false;

        wv.SetVirtualHostNameToFolderMapping("app.local", AppPaths.Web, CoreWebView2HostResourceAccessKind.Allow);
        wv.SetVirtualHostNameToFolderMapping("wallpapers.local", AppPaths.Wallpapers, CoreWebView2HostResourceAccessKind.Allow);
        wv.IsMuted = true;
        wv.NewWindowRequested += (_, e) => e.Handled = true;
        wv.WebMessageReceived += (_, e) =>
        {
            try
            {
                var s = e.TryGetWebMessageAsString();
                if (s.Contains("\"type\":\"wantsAudio\"")) { WantsAudio = true; return; }
                WebMessage?.Invoke(s);
            }
            catch { }
        };
        wv.NavigationStarting += (_, _) => WantsAudio = false;
        wv.NavigationCompleted += async (_, e) =>
        {
            if (!e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
                Log.Write($"Sayfa yüklenemedi ({e.WebErrorStatus}): {_url}");
            if (Level != PauseLevel.None) Post("pause"); // yeni sayfa da duraklatılmış başlasın
            if (Level == PauseLevel.Hidden && !_disposed)   // gizliyken yüklendiyse tekrar dondur
                try { await ReleaseVideoAsync(); if (Level == PauseLevel.Hidden) await wv.TrySuspendAsync(); } catch { }
        };
        wv.ProcessFailed += (_, e) =>
        {
            Log.Write($"WebView2 süreci çöktü: {e.ProcessFailedKind} ({e.Reason})");
            if (e.ProcessFailedKind != CoreWebView2ProcessFailedKind.BrowserProcessExited && _url != null)
                try { wv.Reload(); } catch { }
            else Crashed?.Invoke();
        };

        await SetScriptAsync(injectScript);
    }

    public event Action? Crashed;

    public async Task SetScriptAsync(string script)
    {
        var wv = Web;
        if (wv == null) return;
        if (_scriptId != null) wv.RemoveScriptToExecuteOnDocumentCreated(_scriptId);
        _scriptId = await wv.AddScriptToExecuteOnDocumentCreatedAsync(script);
    }

    /// <summary>Sayfa müziğe tepki vermek istiyor (livelyAudioListener ya da __cd.onAudio).</summary>
    public bool WantsAudio { get; private set; }

    private void EnsureAwake()
    {
        try { if (Web is { IsSuspended: true } w) w.Resume(); } catch { }
    }

    public void PostJson(string json)
    {
        try { Web?.PostWebMessageAsJson(json); } catch { }
    }

    private bool _loadOnWake; // gizliyken yükleme istendi: oyun sırasında iş yapma, masaüstü görününce yükle

    public void Navigate(string url)
    {
        _url = url;
        if (Level == PauseLevel.Hidden) { _loadOnWake = true; return; }
        EnsureAwake();
        try { Web?.Navigate(url); } catch (Exception ex) { Log.Write("Navigate hatası: " + ex.Message); }
    }

    public void Reload()
    {
        if (Level == PauseLevel.Hidden) { _loadOnWake = true; return; }
        EnsureAwake();
        try { Web?.Reload(); } catch { }
    }

    private void Post(string msg)
    {
        try { Web?.PostWebMessageAsString(msg); } catch { }
    }

    public async void SetLevel(PauseLevel level)
    {
        if (_ctl == null || level == Level || _disposed) return;
        var old = Level;
        Level = level;
        try
        {
            switch (level)
            {
                case PauseLevel.None:
                    if (old == PauseLevel.Hidden) Wake();
                    Post("resume");
                    break;
                case PauseLevel.Soft:
                    if (old == PauseLevel.Hidden) Wake();
                    Post("pause");
                    break;
                case PauseLevel.Hidden:
                    Post("pause");
                    await ReleaseVideoAsync();
                    if (Level != PauseLevel.Hidden || _disposed || _ctl == null) return; // beklerken durum değişti
                    _ctl.IsVisible = false;
                    ShowWindow(_host.Handle, SW_HIDE); // altında Windows'un sabit duvar kâğıdı görünür
                    try { _ctl.CoreWebView2.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low; } catch { }
                    var wv = Web;
                    if (wv != null) await wv.TrySuspendAsync();
                    if (Level != PauseLevel.Hidden && !_disposed) Wake(); // bekleme sırasında durum değiştiyse
                    break;
            }
        }
        catch (Exception ex) { Log.Write("Duraklatma hatası: " + ex.Message); }
    }

    /// <summary>Askıya almadan önce videonun çözücüsünü ve ekran kartı belleğini bıraktırır (player.html).</summary>
    private Task ReleaseVideoAsync()
    {
        Post("release");
        return Task.Delay(300);
    }

    private void Wake()
    {
        if (_ctl == null) return;
        ShowWindow(_host.Handle, SW_SHOWNA);
        EnsureZOrder();
        try { if (_ctl.CoreWebView2.IsSuspended) _ctl.CoreWebView2.Resume(); } catch { }
        try { _ctl.CoreWebView2.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Normal; } catch { }
        _ctl.IsVisible = true;
        if (!_loadOnWake || _url == null) return;
        _loadOnWake = false;
        try { _ctl.CoreWebView2.Navigate(_url); } catch (Exception ex) { Log.Write("Navigate hatası: " + ex.Message); }
    }

    public async Task<bool> CaptureAsync(Stream target)
    {
        var wv = Web;
        if (wv == null || Level != PauseLevel.None) return false;
        await wv.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, target);
        return target.Length > 0;
    }

    public void SetMuted(bool muted)
    {
        try { if (Web != null) Web.IsMuted = muted; } catch { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _ctl?.Close(); } catch { }
        _ctl = null;
        try { _host.Destroy(); } catch { }
    }
}
