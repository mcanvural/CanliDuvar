using System.Runtime.InteropServices;
using Microsoft.Win32;
using static CanliDuvar.Native;

namespace CanliDuvar;

/// <summary>Windows açılışında başlatma (HKCU\...\Run). Yönetici izni gerekmez.</summary>
internal static class Startup
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string Name = "CanliDuvar";
    private static string Command => $"\"{AppPaths.ExePath}\" --autostart";

    public static bool IsEnabled
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            if (k?.GetValue(Name) is not string) return false;
            using var a = Registry.CurrentUser.OpenSubKey(ApprovedKey);
            // Görev Yöneticisi'nden devre dışı bırakılmışsa ilk baytın son biti 1 olur.
            return !(a?.GetValue(Name) is byte[] b && b.Length > 0 && (b[0] & 1) == 1);
        }
    }

    public static void Set(bool on)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on)
        {
            k.SetValue(Name, Command);
            using var a = Registry.CurrentUser.OpenSubKey(ApprovedKey, true);
            a?.DeleteValue(Name, false);
        }
        else k.DeleteValue(Name, false);
    }

    /// <summary>Klasör taşındıysa kayıttaki yolu güncelle.</summary>
    public static void RefreshPath()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey, true);
            if (k?.GetValue(Name) is string v && v != Command) k.SetValue(Name, Command);
        }
        catch { }
    }
}

/// <summary>Gizli pencere: Explorer yeniden başlaması, ekran değişimi ve monitör açık/kapalı bildirimleri.</summary>
internal sealed class MessageWindow : NativeWindow, IDisposable
{
    private readonly uint _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private readonly IntPtr _powerNotify;

    public event Action? ExplorerRestarted;
    public event Action? DisplayChanged;
    public event Action<bool>? DisplayPower;
    public event Action? HotkeyPressed;
    private bool _hotkey;

    /// <summary>Ctrl+Alt+P kısayolu (RegisterHotKey: standart, hook değildir). Başka program kullanıyorsa false döner.</summary>
    public bool SetHotkey(bool on)
    {
        if (_hotkey) { UnregisterHotKey(Handle, 1); _hotkey = false; }
        if (on) _hotkey = RegisterHotKey(Handle, 1, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, (uint)Keys.P);
        return _hotkey == on;
    }

    public MessageWindow()
    {
        CreateHandle(new CreateParams { Caption = "CanliDuvarMsg" });
        var g = GUID_CONSOLE_DISPLAY_STATE;
        _powerNotify = RegisterPowerSettingNotification(Handle, ref g, 0);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == (int)_taskbarCreated && _taskbarCreated != 0) ExplorerRestarted?.Invoke();
        else if (m.Msg == WM_DISPLAYCHANGE) DisplayChanged?.Invoke();
        else if (m.Msg == WM_HOTKEY && m.WParam.ToInt64() == 1) HotkeyPressed?.Invoke();
        else if (m.Msg == WM_POWERBROADCAST && m.WParam.ToInt64() == PBT_POWERSETTINGCHANGE && m.LParam != IntPtr.Zero)
        {
            var s = Marshal.PtrToStructure<POWERBROADCAST_SETTING>(m.LParam);
            if (s.PowerSetting == GUID_CONSOLE_DISPLAY_STATE) DisplayPower?.Invoke(s.Data != 0);
        }
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        if (_hotkey) UnregisterHotKey(Handle, 1);
        if (_powerNotify != IntPtr.Zero) UnregisterPowerSettingNotification(_powerNotify);
        if (Handle != IntPtr.Zero) DestroyHandle();
    }
}
