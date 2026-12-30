using NAudio.CoreAudioApi;
using SemiSync.Audio;
using SemiSync.Routing;

namespace SemiSync.Tray;

/// <summary>
/// Keeps Windows audio matching the user's ticks. <see cref="Tick"/> runs about once a second on
/// the UI thread: it looks at which devices are connected, works out the plan, and changes the
/// Windows default device and the engine only when the plan changes.
/// </summary>
public sealed class Router : IDisposable
{
    private readonly TraySettings _settings;
    private readonly Action<string> _log;
    private readonly bool _dryRun;
    private readonly MMDeviceEnumerator _enumerator = new();
    private readonly Dictionary<string, double> _arrived = new();   // Bluetooth device id -> when it connected
    private HashSet<string>? _knownIds;
    private Engine? _engine;
    private EngineOptions? _engineOptions;
    private string? _expectedDefault;
    private double _engineStarted, _nextStats;

    public Router(TraySettings settings, Action<string> log, bool dryRun)
    {
        _settings = settings;
        _log = log;
        _dryRun = dryRun;
    }

    public IReadOnlyList<AudioDevice> Devices { get; private set; } = Array.Empty<AudioDevice>();
    public AudioDevice? Source { get; private set; }
    public RoutePlan Current { get; private set; } = RoutePlan.Idle;

    /// <summary>True after something else changed the Windows output while we were routing.</summary>
    public bool StoodAside { get; private set; }

    /// <summary>Raised when a Bluetooth playback device connects.</summary>
    public event Action<AudioDevice>? BluetoothConnected;

    public bool IsTicked(string deviceId) => _settings.Ticked.Contains(deviceId);

    public double OffsetFor(AudioDevice device) => _settings.OffsetFor(device.Id, device.IsBluetooth);

    public void SetTicked(string deviceId, bool on)
    {
        if (on) _settings.Ticked.Add(deviceId); else _settings.Ticked.Remove(deviceId);
        _settings.Save();
        StoodAside = false;   // the user has spoken; act on it
        Tick();
    }

    public void SetOffset(AudioDevice device, double ms)
    {
        _settings.Offsets[device.Id] = ms;
        _settings.Save();
        if (_engine is null || _engineOptions is null) return;
        int i = _engineOptions.Outputs.FindIndex(s => s.DeviceId == device.Id);
        if (i >= 0) _engineOptions.Outputs[i] = _engineOptions.Outputs[i] with { OffsetMs = ms };
        var running = _engine.Outputs.FirstOrDefault(o => o.DeviceId == device.Id);
        if (running is not null) running.Channel.OffsetMs = ms;
    }

    public void Tick()
    {
        double now = Clock.Now();
        Devices = DeviceCatalog.Outputs(_enumerator);
        Source = DeviceCatalog.FindSource(_enumerator, _settings.SourcePatterns);

        var ids = Devices.Select(d => d.Id).ToHashSet();
        var arrivals = _knownIds is null
            ? new List<AudioDevice>()
            : Devices.Where(d => d.IsBluetooth && !_knownIds.Contains(d.Id)).ToList();
        _knownIds = ids;
        foreach (var d in arrivals)
        {
            _arrived[d.Id] = now;
            _log($"connected: {d.Name}");
            StoodAside = false;
        }

        var plan = StoodAside ? RoutePlan.Idle : RoutePlanner.Plan(Devices, _settings.Ticked, Source is not null);
        if (!plan.SameAs(Current))
        {
            Apply(plan);
        }
        else if (Current.Mode != RouteMode.Idle && !_dryRun)
        {
            string? actual = DeviceCatalog.GetDefault(_enumerator);
            if (actual is not null && _expectedDefault is not null && actual != _expectedDefault)
                DefaultChangedUnderUs(actual, now);
        }

        if (_engine is not null) Maintain(now);
        foreach (var d in arrivals) BluetoothConnected?.Invoke(d);
    }

    /// <summary>
    /// Windows makes a Bluetooth device the default by itself when it connects; that is put right.
    /// Any other change means a person, or a cast to a TV, chose a different output, so let go.
    /// </summary>
    private void DefaultChangedUnderUs(string actual, double now)
    {
        bool justArrived = _arrived.TryGetValue(actual, out double when) && now - when < 15;
        if (justArrived)
        {
            _log("Windows switched to the newly connected device; switching back");
            DeviceCatalog.SetDefault(_expectedDefault!);
            return;
        }

        string name = Devices.FirstOrDefault(d => d.Id == actual)?.Name ?? "another device";
        _log($"output changed to {name} outside semisync; standing aside");
        StopEngine();
        _settings.PreviousDefaultId = null;   // the new choice stands; nothing to put back
        _settings.Save();
        _expectedDefault = null;
        Current = RoutePlan.Idle;
        StoodAside = true;
    }

    private void Apply(RoutePlan plan)
    {
        string Names() => string.Join(" + ", plan.DeviceIds.Select(id => Devices.FirstOrDefault(d => d.Id == id)?.Name ?? id));
        string prefix = _dryRun ? "(dry run) " : "";

        switch (plan.Mode)
        {
            case RouteMode.Idle:
                _log(prefix + "idle: Windows uses its normal output");
                StopEngine();
                RestoreDefault();
                break;

            case RouteMode.Direct:
                _log(prefix + $"direct: {Names()}");
                StopEngine();
                RememberDefault();
                SetDefault(plan.DeviceIds[0]);
                break;

            case RouteMode.Multi:
                _log(prefix + $"together: {Names()} (from {Source!.Name})");
                RememberDefault();
                SetDefault(Source.Id);
                StartOrUpdateEngine(plan);
                break;
        }
        Current = plan;
    }

    private void SetDefault(string deviceId)
    {
        _expectedDefault = deviceId;
        if (_dryRun) return;
        if (DeviceCatalog.GetDefault(_enumerator) == deviceId) return;
        if (!DeviceCatalog.SetDefault(deviceId)) _log("could not change the Windows default output");
    }

    private void RememberDefault()
    {
        if (_dryRun || _settings.PreviousDefaultId is not null) return;
        string? current = DeviceCatalog.GetDefault(_enumerator);
        if (current is null) return;
        // A virtual device is never worth going back to: nothing is listening to it once we stop.
        var wired = Devices.FirstOrDefault(d => !d.IsBluetooth);
        _settings.PreviousDefaultId = current == Source?.Id ? wired?.Id : current;
        _settings.Save();
    }

    private void RestoreDefault()
    {
        _expectedDefault = null;
        if (_dryRun || _settings.PreviousDefaultId is null) return;
        string previous = _settings.PreviousDefaultId;
        _settings.PreviousDefaultId = null;
        _settings.Save();
        bool present = _enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active).Any(d => d.ID == previous);
        if (present && DeviceCatalog.GetDefault(_enumerator) != previous) DeviceCatalog.SetDefault(previous);
    }

    private void StartOrUpdateEngine(RoutePlan plan)
    {
        var specs = plan.DeviceIds
            .Select(id => Devices.First(d => d.Id == id))
            .Select(d => new OutputSpec(d.Name, OffsetFor(d), d.Id))
            .ToList();

        if (_engine is not null && _engineOptions is not null)
        {
            _engineOptions.Outputs.Clear();
            _engineOptions.Outputs.AddRange(specs);
            if (!_dryRun) _engine.Rescan();
            return;
        }

        _engineOptions = new EngineOptions { SourceDeviceId = Source!.Id, DeviceBufferMs = _settings.BufferMs };
        _engineOptions.Sync.TargetMs = _settings.TargetMs;
        _engineOptions.Outputs.AddRange(specs);
        if (_dryRun) return;

        var engine = new Engine(_engineOptions);
        engine.Log += _log;
        try
        {
            engine.Start();
            _engine = engine;
            _engineStarted = Clock.Now();
            _nextStats = _engineStarted + 60;
        }
        catch (Exception ex)
        {
            _log("could not start: " + ex.Message);
            engine.Dispose();
            _engineOptions = null;
        }
    }

    private void Maintain(double now)
    {
        var engine = _engine!;
        if (engine.Source.Error is { } error && now - _engineStarted > 5)
        {
            // The capture side died (the virtual device was reset, say). Start again from scratch.
            _log("capture stopped: " + error + "; restarting");
            var plan = Current;
            StopEngine();
            if (plan.Mode == RouteMode.Multi && Source is not null) StartOrUpdateEngine(plan);
            return;
        }

        engine.Rescan();
        if (now < _nextStats) return;
        _nextStats = now + 60;
        foreach (var o in engine.Outputs)
        {
            var c = o.Channel;
            _log($"stats: {o.Name}  err {c.ErrorMs:F2} ms  rate {c.CorrectionPpm:F0} ppm  underruns {c.Underruns}  resyncs {c.Resyncs}");
        }
    }

    /// <summary>One line for the user about what is happening now.</summary>
    public string Status()
    {
        string Name(string id) => Devices.FirstOrDefault(d => d.Id == id)?.Name ?? "a device";
        if (StoodAside) return "Standing aside: another output was chosen in Windows. Tick a device to take over again.";
        switch (Current.Mode)
        {
            case RouteMode.Direct:
                int wanted = Devices.Count(d => _settings.Ticked.Contains(d.Id));
                return wanted > 1
                    ? $"Playing on {Name(Current.DeviceIds[0])} only. Playing on several devices needs Voicemeeter or VB-CABLE installed."
                    : $"Playing on {Name(Current.DeviceIds[0])}.";
            case RouteMode.Multi:
                if (_dryRun) return $"Would play on {Current.DeviceIds.Count} devices together.";
                if (_engine is null) return "Could not start playing on several devices. See the log.";
                var missing = Current.DeviceIds.Where(id => _engine.Outputs.All(o => o.DeviceId != id)).Select(Name).ToList();
                return missing.Count > 0
                    ? $"Could not open {string.Join(" and ", missing)}. Another program may be holding it."
                    : $"Playing on {Current.DeviceIds.Count} devices together.";
            default:
                return "Not routing. Windows is using its normal output.";
        }
    }

    private void StopEngine()
    {
        _engine?.Dispose();
        _engine = null;
        _engineOptions = null;
    }

    /// <summary>Stops routing and puts the Windows default back.</summary>
    public void Dispose()
    {
        StopEngine();
        if (Current.Mode != RouteMode.Idle) RestoreDefault();
        Current = RoutePlan.Idle;
        _enumerator.Dispose();
    }
}
