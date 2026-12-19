using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace CanliDuvar;

/// <summary>
/// Ana pencere (kütüphane + ayarlar). Arayüz web/ui altındaki HTML'dir; pencere kapanınca WebView tamamen kapatılır,
/// yani arka planda hiç kaynak harcamaz.
/// </summary>
internal sealed class UiWindow : Form
{
    private readonly Func<Task<CoreWebView2Environment>> _env;
    private readonly Action<UiWindow, JsonElement, IReadOnlyList<string>> _onCommand;
    private CoreWebView2Controller? _ctl;
    private string? _pendingState;

    public UiWindow(Func<Task<CoreWebView2Environment>> env, Action<UiWindow, JsonElement, IReadOnlyList<string>> onCommand, Icon icon)
    {
        _env = env;
        _onCommand = onCommand;
        Text = "Canlı Duvar";
        Icon = icon;
        BackColor = Color.FromArgb(14, 16, 22);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        MinimumSize = new Size(900, 600);
        var wa = Screen.PrimaryScreen!.WorkingArea;
        Size = new Size(Math.Min(1180, wa.Width - 40), Math.Min(780, wa.Height - 40));
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // Koyu başlık çubuğu (Windows 11)
        int on = 1;
        DwmSetWindowAttribute(Handle, 20, ref on, sizeof(int));
        int caption = 0x0016100E; // COLORREF (0x00BBGGRR) = #0e1016, arka planla aynı
        DwmSetWindowAttribute(Handle, 35, ref caption, sizeof(int));
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        try
        {
            var env = await _env();
            if (IsDisposed) return;
            _ctl = await env.CreateCoreWebView2ControllerAsync(Handle);
            if (IsDisposed) { _ctl.Close(); return; }
            _ctl.DefaultBackgroundColor = BackColor;
            _ctl.Bounds = ClientRectangle;
            var wv = _ctl.CoreWebView2;
            var st = wv.Settings;
            st.AreDefaultContextMenusEnabled = false;
            st.AreDevToolsEnabled = false;
            st.IsStatusBarEnabled = false;
            st.IsZoomControlEnabled = false;
            st.IsPinchZoomEnabled = false;
            st.IsSwipeNavigationEnabled = false;
            st.IsGeneralAutofillEnabled = false;
            st.IsPasswordAutosaveEnabled = false;
            st.AreBrowserAcceleratorKeysEnabled = false;
            wv.SetVirtualHostNameToFolderMapping("app.local", AppPaths.Web, CoreWebView2HostResourceAccessKind.Allow);
            wv.SetVirtualHostNameToFolderMapping("wallpapers.local", AppPaths.Wallpapers, CoreWebView2HostResourceAccessKind.Allow);
            wv.IsMuted = true;
            wv.NewWindowRequested += (_, a) => a.Handled = true;
            wv.NavigationStarting += (_, a) =>
            {
                // Sayfaya bırakılan dosya yüzünden başka yere gitmesin
                if (!a.Uri.StartsWith("https://app.local/ui/", StringComparison.OrdinalIgnoreCase)) a.Cancel = true;
            };
            wv.WebMessageReceived += OnMessage;
            wv.Navigate("https://app.local/ui/index.html");
        }
        catch (Exception ex)
        {
            Log.Write("Pencere açılamadı: " + ex);
            MessageBox.Show(this, "Arayüz yüklenemedi: " + ex.Message, "Canlı Duvar", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var paths = new List<string>();
            if (e.AdditionalObjects != null)
                foreach (var o in e.AdditionalObjects)
                    if (o is CoreWebView2File f && !string.IsNullOrEmpty(f.Path)) paths.Add(f.Path);
            var root = doc.RootElement.Clone();
            if (root.TryGetProperty("cmd", out var c) && c.GetString() == "ready" && _pendingState != null)
                Post(_pendingState);
            _onCommand(this, root, paths);
        }
        catch (Exception ex) { Log.Write("Arayüz mesajı işlenemedi: " + ex.Message); }
    }

    /// <summary>Durumu (JSON) sayfaya yollar.</summary>
    public void Post(string json)
    {
        _pendingState = json.Contains("\"type\":\"state\"") ? json : _pendingState;
        try { _ctl?.CoreWebView2?.PostWebMessageAsJson(json); } catch { }
    }

    public void Toast(string text) => Post(JsonSerializer.Serialize(new { type = "toast", text }));

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (_ctl != null) _ctl.Bounds = ClientRectangle;
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        try { _ctl?.Close(); } catch { }
        _ctl = null;
        base.OnFormClosed(e);
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);
}
