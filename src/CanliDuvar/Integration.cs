using Microsoft.Win32;

namespace CanliDuvar;

/// <summary>
/// Windows'a "kurulu uygulama" gibi kayıt: Başlat menüsü kısayolu ve Ayarlar > Uygulamalar'daki kaldırma kaydı.
/// Hepsi kullanıcıya özel (HKCU / kullanıcı klasörleri): yönetici izni gerekmez, UAC çıkmaz.
/// </summary>
internal static class Integration
{
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\CanliDuvar";
    private const string LinkName = "Canlı Duvar.lnk";

    private static string StartMenuLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), LinkName);
    private static string DesktopLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), LinkName);

    public static void Register(string version, bool createDesktopShortcut)
    {
        var exe = AppPaths.ExePath;
        EnsureShortcut(StartMenuLink, exe);
        if (createDesktopShortcut && !File.Exists(DesktopLink)) EnsureShortcut(DesktopLink, exe);

        using var k = Registry.CurrentUser.CreateSubKey(UninstallKey);
        k.SetValue("DisplayName", "Canlı Duvar");
        k.SetValue("DisplayVersion", version);
        k.SetValue("Publisher", "Canlı Duvar");
        k.SetValue("DisplayIcon", $"\"{exe}\",0");
        k.SetValue("InstallLocation", AppPaths.Root);
        k.SetValue("UninstallString", $"\"{exe}\" --uninstall");
        k.SetValue("NoModify", 1, RegistryValueKind.DWord);
        k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        k.SetValue("EstimatedSize", (int)(DirSizeKb(AppPaths.BaseDir)), RegistryValueKind.DWord);
        if (k.GetValue("InstallDate") == null) k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
    }

    private static long DirSizeKb(string dir)
    {
        try { return new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) / 1024; }
        catch { return 0; }
    }

    /// <summary>Kısayolu oluşturur; zaten doğru hedefi gösteriyorsa dokunmaz.</summary>
    private static void EnsureShortcut(string lnk, string exe)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType == null) return;
        dynamic shell = Activator.CreateInstance(shellType)!;
        try
        {
            dynamic sc = shell.CreateShortcut(lnk);
            if (File.Exists(lnk) && string.Equals((string)sc.TargetPath, exe, StringComparison.OrdinalIgnoreCase)) return;
            sc.TargetPath = exe;
            sc.WorkingDirectory = Path.GetDirectoryName(exe);
            sc.IconLocation = exe + ",0";
            sc.Description = "Canlı Duvar – canlı duvar kâğıdı";
            sc.Save();
        }
        finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }
    }

    /// <summary>Ayarlar > Uygulamalar > Kaldır. Duvar kâğıtları ve ayarlar silinmez, klasör kullanıcıya gösterilir.</summary>
    public static void Uninstall(Action stopRunning)
    {
        var answer = MessageBox.Show(
            "Canlı Duvar kaldırılsın mı?\n\nAçılışta başlatma, Başlat menüsü ve masaüstü kısayolları ile uygulama kaydı silinir.\n" +
            "Duvar kâğıtların ve ayarların klasörde kalır, istersen klasörü kendin silebilirsin.",
            "Canlı Duvar'ı kaldır", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer != DialogResult.Yes) return;

        stopRunning();
        try { Startup.Set(false); } catch { }
        foreach (var l in new[] { StartMenuLink, DesktopLink })
            try { if (File.Exists(l)) File.Delete(l); } catch { }
        try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); } catch { }
        try
        {
            var cache = Path.GetDirectoryName(AppPaths.WebViewData)!;
            if (Directory.Exists(cache)) Directory.Delete(cache, true);
        }
        catch { }

        MessageBox.Show($"Canlı Duvar kaldırıldı.\n\nUygulama klasörü açılıyor: {AppPaths.Root}\nTamamen silmek için bu klasörü silebilirsin.",
            "Canlı Duvar", MessageBoxButtons.OK, MessageBoxIcon.Information);
        try { System.Diagnostics.Process.Start("explorer.exe", $"\"{AppPaths.Root}\""); } catch { }
    }
}
