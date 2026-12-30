using System.Drawing.Imaging;
using System.Globalization;
using NAudio.CoreAudioApi;
using SemiSync.Routing;

namespace SemiSync.Tray;

internal static class Program
{
    // Options, all for testing:
    //   --dry-run            show and log what would happen without changing the Windows output
    //   --settings <file>    use this settings file instead of the one in AppData
    //   --log <file>         write the log here
    //   --snapshot <png>     draw the device window to a picture and exit (implies --dry-run)
    //   --devices <txt>      write what Windows reports about every playback device and exit
    [STAThread]
    private static int Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        bool dryRun = false;
        string settingsPath = TraySettings.DefaultPath, logPath = TrayLog.DefaultPath;
        string? snapshot = null, devices = null;
        for (int i = 0; i < args.Length; i++)
        {
            string? Next() => i + 1 < args.Length ? args[++i] : null;
            switch (args[i])
            {
                case "--dry-run": dryRun = true; break;
                case "--settings": settingsPath = Next() ?? settingsPath; break;
                case "--log": logPath = Next() ?? logPath; break;
                case "--snapshot": snapshot = Next(); dryRun = true; break;
                case "--devices": devices = Next(); break;
            }
        }

        if (devices is not null) return DumpDevices(devices);

        ApplicationConfiguration.Initialize();
        var settings = TraySettings.Load(settingsPath);
        var log = new TrayLog(logPath);

        if (snapshot is not null) return Snapshot(settings, log, snapshot);

        using var single = new Mutex(true, dryRun ? "semisync-tray-dry-run" : "semisync-tray", out bool first);
        if (!first) return 0;   // already running

        Application.ThreadException += (_, e) => log.Write("error: " + e.Exception.Message);
        Application.Run(new TrayContext(settings, log, dryRun));
        return 0;
    }

    private static int Snapshot(TraySettings settings, TrayLog log, string path)
    {
        using var router = new Router(settings, log.Write, dryRun: true);
        router.Tick();
        using var form = new ChecklistForm(router);
        form.ShowNearTray(activate: false);
        Application.DoEvents();
        using var bitmap = new Bitmap(form.Width, form.Height);
        form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size));
        bitmap.Save(path, ImageFormat.Png);
        return 0;
    }

    private static int DumpDevices(string path)
    {
        using var enumerator = new MMDeviceEnumerator();
        using var writer = new StreamWriter(path);
        var offered = DeviceCatalog.Outputs(enumerator).ToDictionary(d => d.Id);
        string? defaultId = DeviceCatalog.GetDefault(enumerator);
        foreach (var d in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.All))
        {
            string name;
            try { name = d.FriendlyName; } catch { name = "(no name)"; }
            string role = offered.TryGetValue(d.ID, out var o) ? (o.IsBluetooth ? "offered, Bluetooth" : "offered") : "";
            writer.WriteLine($"{d.State,-10} {DeviceCatalog.Enumerator(d),-10} {(d.ID == defaultId ? "*" : " ")} {name,-50} {role,-20} {d.ID}");
        }
        return 0;
    }
}
