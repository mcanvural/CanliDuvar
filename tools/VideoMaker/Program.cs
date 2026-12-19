using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

// Kullanım: VideoMaker.exe <çıktı yolu (uzantısız)> [saniye]
// lava.html'i 1920x1080 çizer, MediaRecorder ile kaydeder, parçaları buraya yollar.
internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        string outBase = args.Length > 0 ? args[0] : Path.Combine(AppContext.BaseDirectory, "lava");
        int seconds = args.Length > 1 ? int.Parse(args[1]) : 20;
        ApplicationConfiguration.Initialize();
        var form = new Form { Text = "Canlı Duvar – video hazırlanıyor", Width = 660, Height = 420, StartPosition = FormStartPosition.CenterScreen };
        var wv = new WebView2 { Dock = DockStyle.Fill };
        form.Controls.Add(wv);
        FileStream? fs = null;
        string? outFile = null;
        form.Load += async (_, _) =>
        {
            var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Path.GetTempPath(), "CanliDuvarVideoMaker"));
            await wv.EnsureCoreWebView2Async(env);
            wv.CoreWebView2.SetVirtualHostNameToFolderMapping("maker.local", AppContext.BaseDirectory, CoreWebView2HostResourceAccessKind.Allow);
            wv.CoreWebView2.WebMessageReceived += (_, e) =>
            {
                using var doc = JsonDocument.Parse(e.WebMessageAsJson);
                var root = doc.RootElement;
                switch (root.GetProperty("type").GetString())
                {
                    case "start":
                        outFile = outBase + root.GetProperty("ext").GetString();
                        fs = File.Create(outFile);
                        Console.WriteLine("Kayıt: " + root.GetProperty("mime").GetString());
                        break;
                    case "chunk":
                        var b64 = root.GetProperty("data").GetString()!;
                        var bytes = Convert.FromBase64String(b64[(b64.IndexOf(',') + 1)..]);
                        fs!.Write(bytes);
                        break;
                    case "log":
                        File.AppendAllText(outBase + ".log", root.GetProperty("msg").GetString() + Environment.NewLine);
                        break;
                    case "done":
                        fs?.Dispose();
                        File.AppendAllText(outBase + ".log", "OK " + outFile + Environment.NewLine);
                        form.Close();
                        break;
                }
            };
            wv.CoreWebView2.Navigate($"https://maker.local/lava.html?s={seconds}");
        };
        Application.Run(form);
    }
}
