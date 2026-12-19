using static CanliDuvar.Native;

namespace CanliDuvar;

internal enum PauseLevel
{
    None,   // oynuyor
    Soft,   // son karede donmuş, görünür (CPU/GPU ~0)
    Hidden, // gizli + askıya alınmış (en düşük kaynak); duvar kâğıdı zaten görünmüyorken
}

internal readonly record struct PauseState(PauseLevel Level, string Reason, bool Hideable);

/// <summary>
/// Her ekran için duvar kâğıdının durması gerekip gerekmediğine karar verir.
/// Sadece pencere listesini okur (EnumWindows vb.); başka süreçlere dokunmaz, hook kurmaz.
/// </summary>
internal sealed class PauseMonitor
{
    public bool Locked;
    public bool DisplayOff;
    private readonly uint _ownPid = (uint)Environment.ProcessId;

    public PauseState[] Evaluate(Settings s, Rectangle[] screens)
    {
        var res = new PauseState[screens.Length];

        // Gizlenebilir (kimse görmüyor) sebepler önce.
        PauseState? global = null;
        if (Locked) global = new(PauseLevel.Hidden, "kilit ekranı", true);
        else if (DisplayOff) global = new(PauseLevel.Hidden, "ekran kapalı", true);
        else if (s.IdlePauseMinutes > 0 && IdleTime() >= TimeSpan.FromMinutes(s.IdlePauseMinutes))
            global = new(PauseLevel.Soft, $"bilgisayar {s.IdlePauseMinutes} dakikadır boşta", true);

        if (global is { } g && g.Level == PauseLevel.Hidden)
        {
            Array.Fill(res, g);
            return res;
        }

        var covered = new string?[screens.Length];
        if (s.PauseOnFullscreen || s.PauseOnMaximized)
            FindCoveredScreens(s, screens, covered);

        PauseState? soft = null;
        if (s.UserPaused) soft = new(PauseLevel.Soft, "elle duraklatıldı", false);
        else if (s.PauseOnBattery && OnBattery()) soft = new(PauseLevel.Soft, "pille çalışıyor", false);

        for (int i = 0; i < screens.Length; i++)
        {
            if (covered[i] != null) res[i] = new(PauseLevel.Soft, covered[i]!, true);
            else if (global is { } gg) res[i] = gg;
            else if (soft is { } ss) res[i] = ss;
            else res[i] = new(PauseLevel.None, "oynatılıyor", false);
        }
        return res;
    }

    private static bool OnBattery()
    {
        var p = SystemInformation.PowerStatus;
        return p.PowerLineStatus == PowerLineStatus.Offline && p.BatteryChargeStatus != BatteryChargeStatus.NoSystemBattery;
    }

    private void FindCoveredScreens(Settings s, Rectangle[] screens, string?[] covered)
    {
        IntPtr fg = GetForegroundWindow();
        IntPtr fgRoot = fg != IntPtr.Zero ? GetAncestor(fg, GA_ROOT) : IntPtr.Zero;

        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || IsIconic(h) || IsCloaked(h)) return true;
            GetWindowThreadProcessId(h, out uint pid);
            if (pid == _ownPid) return true;

            string cls = ClassOf(h);
            if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return true;

            bool isFg = h == fgRoot;
            long ex = GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64();
            // Overlay'ler (AMD/Discord/Game Bar vb.) genelde şeffaf/araç penceresidir: sayma.
            if (!isFg && (ex & (WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE)) != 0) return true;

            var r = RectOf(h);
            if (r.Width <= 0 || r.Height <= 0) return true;
            bool zoomed = IsZoomed(h);

            for (int i = 0; i < screens.Length; i++)
            {
                if (covered[i] != null && covered[i]!.StartsWith("oyunda")) continue;
                var b = screens[i];
                bool coversAll = r.Left <= b.Left && r.Top <= b.Top && r.Right >= b.Right && r.Bottom >= b.Bottom;
                if (isFg && coversAll)
                {
                    // Oyun / tam ekran uygulama ÖNDE: sadece "oyundayken duraklat" seçiliyse dur.
                    if (s.PauseOnFullscreen) covered[i] = $"oyunda / tam ekran: {TitleOf(h)}";
                }
                else if (s.PauseOnMaximized && ((zoomed && b.Contains(Center(r))) || (coversAll && (ex & WS_EX_LAYERED) == 0)))
                {
                    // Arkada kalıp masaüstünü kapatan pencere (tam boyut pencere ya da alt-tab yapılmış oyun)
                    covered[i] ??= $"masaüstünü kapatan pencere: {TitleOf(h)}";
                }
            }
            return true;
        }, IntPtr.Zero);
    }

    /// <summary>Pencere başlığı (süreç açmadan, sadece GetWindowText). Oyun süreçlerine handle açılmaz.</summary>
    private static string TitleOf(IntPtr h)
    {
        var sb = new System.Text.StringBuilder(64);
        GetWindowText(h, sb, sb.Capacity);
        var t = sb.ToString().Trim();
        if (t.Length == 0) t = ClassOf(h);
        return t.Length > 40 ? t[..40] + "…" : t;
    }

    private static Point Center(Rectangle r) => new(r.Left + r.Width / 2, r.Top + r.Height / 2);
}
