using System.Diagnostics;

namespace CanliDuvar;

internal static class Program
{
    public static string AddQueueFile => Path.Combine(AppPaths.Root, "logs", "ekle-kuyrugu.txt");

    [STAThread]
    private static void Main(string[] args)
    {
        using var showEvt = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\CanliDuvar.Show");
        using var exitEvt = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\CanliDuvar.Exit");
        using var addEvt = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\CanliDuvar.Add");
        using var mutex = new Mutex(true, @"Local\CanliDuvar.SingleInstance", out bool first);

        if (args.Contains("--exit"))
        {
            if (!first) exitEvt.Set();
            return;
        }
        if (args.Contains("--uninstall"))
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            Integration.Uninstall(() =>
            {
                if (first) return;
                exitEvt.Set(); // çalışan kopyayı kapat ve kapanmasını bekle
                try { mutex.WaitOne(5000); } catch (AbandonedMutexException) { }
            });
            return;
        }
        if (!first)
        {
            Native.AllowSetForegroundWindow(-1); // çalışan kopya pencereyi öne getirebilsin
            // Kısayolun/exe'nin üstüne dosya bırakıldıysa çalışan kopyaya ilet; yoksa pencereyi göster.
            var dropped = args.Where(a => !a.StartsWith("--") && (File.Exists(a) || Directory.Exists(a))).ToArray();
            if (dropped.Length > 0)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(AddQueueFile)!);
                    File.AppendAllLines(AddQueueFile, dropped);
                    addEvt.Set();
                }
                catch { }
            }
            else showEvt.Set();
            return;
        }

        try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.ThreadException += (_, e) => Log.Write("Hata: " + e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("Kritik hata: " + e.ExceptionObject);
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());

        var app = new TrayApp(args);
        ThreadPool.RegisterWaitForSingleObject(showEvt, (_, _) => app.ShowAlreadyRunning(), null, -1, false);
        ThreadPool.RegisterWaitForSingleObject(addEvt, (_, _) => app.TakeQueuedPaths(), null, -1, false);
        ThreadPool.RegisterWaitForSingleObject(exitEvt, (_, _) => app.RequestExit(), null, -1, true);
        Application.Run(app);
    }
}
