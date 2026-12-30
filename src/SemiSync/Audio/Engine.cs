using NAudio.CoreAudioApi;
using SemiSync.Core;

namespace SemiSync.Audio;

/// <summary>An output to play on: any active device whose name contains <see cref="Pattern"/>.</summary>
/// <summary>
/// When <see cref="DeviceId"/> is given it selects exactly that device and the pattern is ignored;
/// identical devices share a name, so a program that knows the id should use it.
/// </summary>
public sealed record OutputSpec(string Pattern, double OffsetMs, string? DeviceId = null)
{
    public bool Matches(MMDevice device) => DeviceId is not null
        ? DeviceId == device.ID
        : device.FriendlyName.Contains(Pattern, StringComparison.OrdinalIgnoreCase);
}

public sealed class EngineOptions
{
    public string SourcePattern { get; set; } = "Voicemeeter Input";

    /// <summary>Capture from exactly this device, ignoring <see cref="SourcePattern"/>.</summary>
    public string? SourceDeviceId { get; set; }

    /// <summary>May be changed while running; <see cref="Engine.Rescan"/> applies the change.</summary>
    public List<OutputSpec> Outputs { get; } = new();
    public SyncSettings Sync { get; } = new();
    public int DeviceBufferMs { get; set; } = 60;
    public bool Silent { get; set; }

    /// <summary>Replace the captured audio with chirps that the outputs take turns playing.</summary>
    public bool TestSignal { get; set; }

    /// <summary>Play this WAV file (looped) instead of capturing a device.</summary>
    public string? FilePath { get; set; }
}

/// <summary>
/// Owns the audio source and the set of running outputs. <see cref="Rescan"/> is called
/// periodically so outputs start when a matching device appears and stop when it goes away.
/// </summary>
public sealed class Engine : IDisposable
{
    private readonly EngineOptions _options;
    private readonly MMDeviceEnumerator _enumerator = new();
    private readonly List<RenderOutput> _outputs = new();
    private readonly Dictionary<string, double> _offsets = new();   // remembered per device across reconnects
    private IAudioSource? _source;
    private SharedRing? _ring;
    private SourceClock? _clock;

    public Engine(EngineOptions options) => _options = options;

    public IAudioSource Source => _source ?? throw new InvalidOperationException("Not started.");
    public TestSource? TestSource => _source as TestSource;
    public IReadOnlyList<RenderOutput> Outputs => _outputs;
    public MMDeviceEnumerator Enumerator => _enumerator;
    public event Action<string>? Log;

    public static IEnumerable<MMDevice> ActiveRenderDevices(MMDeviceEnumerator enumerator) =>
        enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);

    public void Start()
    {
        if (_options.TestSignal)
        {
            _source = new TestSource();
        }
        else if (_options.FilePath is not null)
        {
            _source = new FileSource(_options.FilePath);
        }
        else
        {
            var sourceDevice = ActiveRenderDevices(_enumerator)
                .FirstOrDefault(d => _options.SourceDeviceId is not null ? d.ID == _options.SourceDeviceId : d.FriendlyName.Contains(_options.SourcePattern, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException($"No active playback device matches source '{_options.SourcePattern}'.");
            _source = new LoopbackSource(sourceDevice);
        }

        _ring = new SharedRing(_source.SampleRate * 4);
        _clock = new SourceClock(_source.SampleRate);
        _source.Start(_ring, _clock);
        Log?.Invoke($"source: {_source.Name} ({_source.SampleRate} Hz, {_source.Channels} ch)");
        Rescan();
    }

    /// <summary>Starts outputs for newly connected matching devices and drops ones that failed or vanished.</summary>
    public void Rescan()
    {
        if (_source is null || _ring is null || _clock is null) return;
        bool changed = false;

        for (int i = _outputs.Count - 1; i >= 0; i--)
        {
            var o = _outputs[i];
            bool wanted = _options.Outputs.Any(s => s.DeviceId is not null ? s.DeviceId == o.DeviceId : o.Name.Contains(s.Pattern, StringComparison.OrdinalIgnoreCase));
            if (!o.Failed && wanted) continue;
            Log?.Invoke(o.Failed ? $"stopped: {o.Name} ({o.Error})" : $"removed: {o.Name}");
            if (o.Failed) _offsets[o.DeviceId] = o.Channel.OffsetMs; else _offsets.Remove(o.DeviceId);
            o.Dispose();
            _outputs.RemoveAt(i);
            changed = true;
        }

        foreach (var device in ActiveRenderDevices(_enumerator))
        {
            if (device.ID == _source.DeviceId) continue;
            if (_outputs.Any(o => o.DeviceId == device.ID)) continue;
            var spec = _options.Outputs.FirstOrDefault(s => s.Matches(device));
            if (spec is null) continue;

            try
            {
                var output = new RenderOutput(device, _ring, _clock, _options.Sync, _options.DeviceBufferMs);
                output.Channel.OffsetMs = _offsets.TryGetValue(device.ID, out double saved) ? saved : spec.OffsetMs;
                if (_options.Silent) output.Channel.Gain = 0f;
                output.Start();
                _outputs.Add(output);
                changed = true;
                Log?.Invoke($"started: {output.Name} ({output.SampleRate} Hz, {output.Channels} ch, " +
                            $"buffer {output.BufferMs:F0} ms, offset {output.Channel.OffsetMs:+0;-0;0} ms)");
            }
            catch (Exception ex)
            {
                Log?.Invoke($"could not start {device.FriendlyName}: {ex.Message}");
            }
        }

        if (changed && _source is TestSource test)
        {
            // Outputs take turns: output i sounds the chirp in slots where slot % count == i.
            for (int i = 0; i < _outputs.Count; i++)
            {
                var ch = _outputs[i].Channel;
                ch.GateModulo = _outputs.Count;
                ch.GateIndex = i;
                ch.GateSlotFrames = test.SlotFrames;
            }
        }
    }

    public void Dispose()
    {
        foreach (var o in _outputs) o.Dispose();
        _outputs.Clear();
        _source?.Dispose();
        _enumerator.Dispose();
    }
}
