using static CanliDuvar.Native;

namespace CanliDuvar;

/// <summary>
/// Masaüstü ikonlarının arkasındaki pencereyi bulur (bilinen WorkerW/Progman tekniği).
/// Klasik düzen: 0x052C sonrası ikonlar (SHELLDLL_DefView) bir WorkerW içine taşınır, arkasındaki
/// boş WorkerW'ye çocuk pencere olarak gireriz.
/// Yeni düzen (Win11 24H2+): DefView ve WorkerW Progman'in çocuklarıdır; Progman'e çocuk olarak girip
/// kendimizi DefView'in hemen altına (WorkerW'nin üstüne) yerleştiririz.
/// </summary>
internal sealed class DesktopLayout
{
    public IntPtr Parent;   // içine gireceğimiz pencere
    public IntPtr DefView;  // ikonlar
    public bool Raised;     // 24H2+ düzeni

    public override string ToString() =>
        $"{(Raised ? "Progman (24H2+)" : "WorkerW (klasik)")} parent=0x{Parent:X} defview=0x{DefView:X}";

    public bool IsAlive => IsWindow(Parent) && (DefView == IntPtr.Zero || IsWindow(DefView));

    public Point ClientOrigin()
    {
        var p = new POINT();
        ClientToScreen(Parent, ref p);
        return new Point(p.X, p.Y);
    }

    /// <summary>Pencereyi ikonların arkasına koyar. Zaten doğru yerdeyse hiçbir şey yapmaz.</summary>
    public bool EnsureBelowIcons(IntPtr hwnd)
    {
        if (!Raised || DefView == IntPtr.Zero) return false;
        if (GetWindow(DefView, GW_HWNDNEXT) == hwnd) return false;
        SetWindowPos(hwnd, DefView, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        return true;
    }

    public static DesktopLayout? Find()
    {
        IntPtr progman = FindWindow("Progman", null);
        if (progman == IntPtr.Zero) return null;

        // Explorer'dan ikonların arkasında bir WorkerW oluşturmasını iste.
        SendMessageTimeout(progman, 0x052C, new IntPtr(0xD), new IntPtr(0x1), SMTO_NORMAL, 1000, out _);
        var l = Detect(progman);
        if (l != null) return l;
        SendMessageTimeout(progman, 0x052C, IntPtr.Zero, IntPtr.Zero, SMTO_NORMAL, 1000, out _);
        return Detect(progman);
    }

    private static DesktopLayout? Detect(IntPtr progman)
    {
        IntPtr defInProgman = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        if (defInProgman != IntPtr.Zero)
        {
            IntPtr w = FindWindowEx(progman, IntPtr.Zero, "WorkerW", null);
            if (w != IntPtr.Zero)
                return new DesktopLayout { Parent = progman, DefView = defInProgman, Raised = true };
            return null;
        }

        IntPtr workerw = IntPtr.Zero, defview = IntPtr.Zero;
        EnumWindows((h, _) =>
        {
            IntPtr d = FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (d != IntPtr.Zero)
            {
                defview = d;
                workerw = FindWindowEx(IntPtr.Zero, h, "WorkerW", null);
            }
            return true;
        }, IntPtr.Zero);
        return workerw != IntPtr.Zero ? new DesktopLayout { Parent = workerw, DefView = defview, Raised = false } : null;
    }

    /// <summary>Klasik düzende WorkerW son kareyi tutabildiği için sabit duvar kâğıdını yeniden çizdirir.</summary>
    public static void RepaintStaticWallpaper()
    {
        try
        {
            var sb = new System.Text.StringBuilder(520);
            if (SystemParametersInfo(SPI_GETDESKWALLPAPER, (uint)sb.Capacity, sb, 0) && sb.Length > 0)
                SystemParametersInfo(SPI_SETDESKWALLPAPER, 0, sb, 0);
        }
        catch { }
    }
}

/// <summary>Masaüstüne çocuk pencere olarak eklenen, WebView2'yi barındıran sade pencere.</summary>
internal sealed class HostWindow : NativeWindow
{
    public void Create(IntPtr parent, Rectangle r)
    {
        var cp = new CreateParams
        {
            Caption = "CanliDuvarHost",
            Style = WS_CHILD | WS_VISIBLE | WS_CLIPCHILDREN | WS_CLIPSIBLINGS,
            ExStyle = WS_EX_NOACTIVATE,
            Parent = parent,
            X = r.X, Y = r.Y, Width = r.Width, Height = r.Height,
        };
        CreateHandle(cp);
    }

    public void Move(Rectangle r) =>
        SetWindowPos(Handle, IntPtr.Zero, r.X, r.Y, r.Width, r.Height, SWP_NOZORDER | SWP_NOACTIVATE);

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case WM_ERASEBKGND:
                using (var g = Graphics.FromHdc(m.WParam)) g.Clear(Color.Black);
                m.Result = 1;
                return;
            case WM_MOUSEACTIVATE:
                m.Result = MA_NOACTIVATE;
                return;
        }
        base.WndProc(ref m);
    }

    public void Destroy()
    {
        if (Handle != IntPtr.Zero) DestroyHandle();
    }
}
