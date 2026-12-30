using NAudio.CoreAudioApi;
using NAudio.Wave;
using SemiSync.Core;

namespace SemiSync.Audio;

/// <summary>
/// Plays one output device. Each time Windows asks for more audio, it tops up the device buffer
/// from this output's <see cref="OutputChannel"/>, telling it how much is already queued.
/// </summary>
public sealed class RenderOutput : IDisposable
{
    private readonly MMDevice _device;
    private readonly AudioClient _client;
    private readonly WaveFormat _format;
    private readonly Thread _thread;
    private readonly EventWaitHandle _event = new(false, EventResetMode.AutoReset);
    private volatile bool _stop;
    private int _bufferFrames;

    public RenderOutput(MMDevice device, SharedRing ring, SourceClock clock, SyncSettings settings, int bufferMs)
    {
        _device = device;
        Name = device.FriendlyName;
        DeviceId = device.ID;
        _client = device.AudioClient;
        _format = _client.MixFormat;
        if (!Formats.IsFloat32(_format))
            throw new NotSupportedException($"Output format is not 32-bit float: {Formats.Describe(_format)}");

        Channel = new OutputChannel(ring, clock, _format.SampleRate, settings);

        _client.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.EventCallback,
            bufferMs * 10_000L, 0, _format, Guid.Empty);
        _client.SetEventHandle(_event.SafeWaitHandle.DangerousGetHandle());
        _bufferFrames = _client.BufferSize;

        _thread = new Thread(Run) { IsBackground = true, Name = "semisync-render", Priority = ThreadPriority.Highest };
    }

    public string Name { get; }
    public string DeviceId { get; }
    public OutputChannel Channel { get; }
    public int SampleRate => _format.SampleRate;
    public int Channels => _format.Channels;
    public double BufferMs => _bufferFrames * 1000.0 / _format.SampleRate;
    public double PaddingMs { get; private set; }
    public bool Failed { get; private set; }
    public string? Error { get; private set; }

    public void Start()
    {
        _client.Start();
        _thread.Start();
    }

    private unsafe void Run()
    {
        var render = _client.AudioRenderClient;
        int channels = _format.Channels;
        double rate = _format.SampleRate;
        IntPtr mmcss = Mmcss.Enter();
        try
        {
            while (!_stop)
            {
                if (!_event.WaitOne(500)) continue;
                if (_stop) break;

                int padding = _client.CurrentPadding;
                int frames = _bufferFrames - padding;
                if (frames <= 0) continue;

                IntPtr data = render.GetBuffer(frames);
                var dst = new Span<float>((void*)data, frames * channels);
                Channel.Render(dst, frames, channels, Clock.Now(), padding);
                render.ReleaseBuffer(frames, AudioClientBufferFlags.None);

                PaddingMs += 0.05 * (padding * 1000.0 / rate - PaddingMs);
            }
        }
        catch (Exception ex)
        {
            // Usually the device was switched off or disconnected.
            Error = ex.Message;
            Failed = true;
        }
        finally { Mmcss.Leave(mmcss); }
    }

    public void Dispose()
    {
        _stop = true;
        _event.Set();
        if (_thread.IsAlive) _thread.Join(1000);
        try { _client.Stop(); } catch { }
        try { _client.Dispose(); } catch { }
        _event.Dispose();
    }
}
