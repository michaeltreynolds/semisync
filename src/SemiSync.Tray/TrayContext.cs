using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using SemiSync.Routing;

namespace SemiSync.Tray;

/// <summary>The icon by the clock, its menu, and the once-a-second timer that drives the <see cref="Router"/>.</summary>
public sealed class TrayContext : ApplicationContext
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunName = "semisync-tray";

    private readonly Router _router;
    private readonly TrayLog _log;
    private readonly ChecklistForm _form;
    private readonly NotifyIcon _icon;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    private readonly Icon _idleIcon = DrawIcon(Color.FromArgb(150, 150, 150));
    private readonly Icon _activeIcon = DrawIcon(Color.FromArgb(40, 170, 90));
    private double _formHiddenAt;

    public TrayContext(TraySettings settings, TrayLog log, bool dryRun)
    {
        _log = log;
        _router = new Router(settings, log.Write, dryRun);
        _form = new ChecklistForm(_router);
        _form.VisibleChanged += (_, _) => { if (!_form.Visible) _formHiddenAt = Audio.Clock.Now(); };

        var startWithWindows = new ToolStripMenuItem("Start with Windows") { Checked = IsAutoStart(), CheckOnClick = true };
        startWithWindows.CheckedChanged += (_, _) => SetAutoStart(startWithWindows.Checked);

        var menu = new ContextMenuStrip();
        menu.Items.Add("Choose outputs…", null, (_, _) => _form.ShowNearTray(activate: true));
        menu.Items.Add(startWithWindows);
        menu.Items.Add("Open log", null, (_, _) => OpenLog());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitThread());

        _icon = new NotifyIcon { Icon = _idleIcon, Text = "semisync", ContextMenuStrip = menu, Visible = true };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            // Clicking the icon while the window is open hides it first (it loses focus), so a
            // window that vanished a moment ago means this click was meant to close it.
            if (_form.Visible) _form.Hide();
            else if (Audio.Clock.Now() - _formHiddenAt > 0.3) _form.ShowNearTray(activate: true);
        };

        _router.BluetoothConnected += _ => _form.ShowNearTray(activate: false);
        _timer.Tick += (_, _) => Tick();
        log.Write(dryRun ? "started (dry run: nothing will be changed)" : "started");
        Tick();
        // A Bluetooth device that is already on when the app starts deserves the same question.
        if (_router.Devices.Any(d => d.IsBluetooth)) _form.ShowNearTray(activate: false);
        _timer.Start();
    }

    private void Tick()
    {
        try
        {
            _router.Tick();
            bool active = _router.Current.Mode != RouteMode.Idle;
            _icon.Icon = active ? _activeIcon : _idleIcon;
            string text = "semisync: " + _router.Status();
            _icon.Text = text.Length > 120 ? text[..120] : text;
            if (_form.Visible) _form.Refresh(_router);
        }
        catch (Exception ex)
        {
            _log.Write("error: " + ex.Message);
        }
    }

    protected override void ExitThreadCore()
    {
        _timer.Stop();
        _icon.Visible = false;
        _router.Dispose();
        _log.Write("stopped");
        _icon.Dispose();
        _form.Dispose();
        base.ExitThreadCore();
    }

    private void OpenLog()
    {
        try { Process.Start(new ProcessStartInfo(_log.Path) { UseShellExecute = true }); }
        catch (Exception ex) { _log.Write("could not open the log: " + ex.Message); }
    }

    private static bool IsAutoStart()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(RunName) is string;
    }

    private static void SetAutoStart(bool on)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) key.SetValue(RunName, $"\"{Environment.ProcessPath}\"");
        else key.DeleteValue(RunName, throwOnMissingValue: false);
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);

    /// <summary>Two speakers side by side, drawn here so the app needs no icon file.</summary>
    private static Icon DrawIcon(Color color)
    {
        using var bitmap = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bitmap))
        using (var brush = new SolidBrush(color))
        using (var hole = new SolidBrush(Color.FromArgb(250, 250, 250)))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            foreach (int x in new[] { 2, 18 })
            {
                using var body = new GraphicsPath();
                var r = new Rectangle(x, 3, 12, 26);
                int c = 6;
                body.AddArc(r.X, r.Y, c, c, 180, 90);
                body.AddArc(r.Right - c, r.Y, c, c, 270, 90);
                body.AddArc(r.Right - c, r.Bottom - c, c, c, 0, 90);
                body.AddArc(r.X, r.Bottom - c, c, c, 90, 90);
                body.CloseFigure();
                g.FillPath(brush, body);
                g.FillEllipse(hole, x + 4, 7, 4, 4);
                g.FillEllipse(hole, x + 2, 15, 8, 8);
            }
        }
        IntPtr handle = bitmap.GetHicon();
        try { return (Icon)Icon.FromHandle(handle).Clone(); }
        finally { DestroyIcon(handle); }
    }
}

/// <summary>A small text log. Consecutive repeats are dropped so a stuck device cannot fill the disk.</summary>
public sealed class TrayLog
{
    private readonly object _lock = new();
    private string _last = "";

    public TrayLog(string path)
    {
        Path = path;
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            if (File.Exists(path) && new FileInfo(path).Length > 1_000_000)
                File.WriteAllLines(path, File.ReadLines(path).TakeLast(2000).ToArray());
        }
        catch { }
    }

    public string Path { get; }

    public static string DefaultPath => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "semisync", "tray.log");

    public void Write(string message)
    {
        lock (_lock)
        {
            if (message == _last) return;
            _last = message;
            try { File.AppendAllText(Path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {message}{Environment.NewLine}"); }
            catch { }
        }
    }
}
