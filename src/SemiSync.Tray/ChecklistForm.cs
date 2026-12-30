using SemiSync.Routing;

namespace SemiSync.Tray;

/// <summary>
/// The small window by the clock: one tick box per playback device. Ticks take effect at once.
/// </summary>
public sealed class ChecklistForm : Form
{
    private readonly Router _router;
    private readonly TableLayoutPanel _rows = new();
    private readonly Label _status = new();
    private readonly System.Windows.Forms.Timer _autoHide = new() { Interval = 30_000 };
    private string _shownKey = "";
    private bool _building;

    public ChecklistForm(Router router)
    {
        _router = router;
        Text = "Play sound on";
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Font = SystemFonts.MessageBoxFont ?? Font;
        Padding = new Padding(12, 10, 12, 10);

        var layout = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill,
        };
        _rows.AutoSize = true;
        _rows.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        _rows.ColumnCount = 2;
        _rows.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _rows.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _status.AutoSize = true;
        _status.MaximumSize = new Size(LogicalToDeviceUnits(360), 0);
        _status.Margin = new Padding(3, 10, 3, 0);

        var hint = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(LogicalToDeviceUnits(360), 0),
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(3, 8, 3, 0),
            Text = "Delay holds a device back so slower ones, usually Bluetooth, can catch up. " +
                   "It only applies when two or more devices are ticked. Video will be out of step with the sound then.",
        };

        layout.Controls.Add(_rows);
        layout.Controls.Add(_status);
        layout.Controls.Add(hint);
        Controls.Add(layout);

        _autoHide.Tick += (_, _) => { if (!Bounds.Contains(Cursor.Position)) Hide(); };
        Deactivate += (_, _) => Hide();
        VisibleChanged += (_, _) => _autoHide.Enabled = Visible;
    }

    // Appearing because a speaker connected must not pull the keyboard away from what the user is doing.
    protected override bool ShowWithoutActivation => true;

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
        }
        base.OnFormClosing(e);
    }

    public void ShowNearTray(bool activate)
    {
        Refresh(_router);
        var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);
        int gap = LogicalToDeviceUnits(12);
        Location = new Point(area.Right - Width - gap, area.Bottom - Height - gap);
        if (!Visible) Show();
        _autoHide.Stop();
        _autoHide.Start();
        if (activate) Activate();
    }

    /// <summary>Brings the rows and the status line up to date. Rows are rebuilt only when the device list changes.</summary>
    public void Refresh(Router router)
    {
        string key = string.Join("|", router.Devices.Select(d => d.Id + d.Name));
        if (key != _shownKey)
        {
            _shownKey = key;
            BuildRows(router.Devices);
        }
        _status.Text = router.Status();
    }

    private void BuildRows(IReadOnlyList<AudioDevice> devices)
    {
        _building = true;
        SuspendLayout();
        _rows.Controls.Clear();
        _rows.RowStyles.Clear();
        _rows.RowCount = 0;

        if (devices.Count == 0)
        {
            _rows.Controls.Add(new Label { Text = "No playback devices are connected.", AutoSize = true }, 0, 0);
        }
        else
        {
            _rows.Controls.Add(new Label { Text = "Device", AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(3, 0, 3, 4) }, 0, 0);
            _rows.Controls.Add(new Label { Text = "Delay (ms)", AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(12, 0, 3, 4) }, 1, 0);
        }

        int row = 1;
        foreach (var device in devices)
        {
            var box = new CheckBox
            {
                Text = device.IsBluetooth ? device.Name + "  ·  Bluetooth" : device.Name,
                AutoSize = true,
                Checked = _router.IsTicked(device.Id),
                Margin = new Padding(3, 4, 3, 4),
            };
            box.CheckedChanged += (_, _) =>
            {
                if (_building) return;
                _router.SetTicked(device.Id, box.Checked);
                _status.Text = _router.Status();
            };

            var delay = new NumericUpDown
            {
                Minimum = 0,
                Maximum = 1000,
                Increment = 5,
                Width = LogicalToDeviceUnits(64),
                Value = (decimal)Math.Clamp(Math.Round(_router.OffsetFor(device)), 0, 1000),
                Margin = new Padding(12, 2, 3, 2),
                TextAlign = HorizontalAlignment.Right,
            };
            delay.ValueChanged += (_, _) => { if (!_building) _router.SetOffset(device, (double)delay.Value); };

            _rows.Controls.Add(box, 0, row);
            _rows.Controls.Add(delay, 1, row);
            row++;
        }
        ResumeLayout(true);
        _building = false;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _autoHide.Dispose();
        base.Dispose(disposing);
    }
}
