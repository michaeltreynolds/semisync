using NAudio.CoreAudioApi;
using NAudio.Wave;
using SemiSync.Core;

namespace SemiSync.Audio;

/// <summary>
/// Captures whatever Windows is playing into one output device (loopback) and appends it to the ring.
/// Also plays silence into that device, because Windows stops delivering loopback packets when
/// nothing is playing, which would look like the source stalling.
/// </summary>
public sealed class LoopbackSource : IAudioSource
{
    private readonly MMDevice _device;
    private readonly AudioClient _client;
    private readonly WaveFormat _format;
    private readonly Thread _thread;
    private readonly EventWaitHandle _event = new(false, EventResetMode.AutoReset);
    private WasapiOut? _keepAlive;
    private SharedRing? _ring;
    private SourceClock? _clock;
    private volatile bool _stop;
    private bool _eventDriven;

    public LoopbackSource(MMDevice device)
    {
        _device = device;
        _client = device.AudioClient;
        _format = _client.MixFormat;
        if (!Formats.IsFloat32(_format))
            throw new NotSupportedException($"Source format is not 32-bit float: {Formats.Describe(_format)}");
        _thread = new Thread(Run) { IsBackground = true, Name = "semisync-capture", Priority = ThreadPriority.Highest };
    }

    public string Name => _device.FriendlyName;
    public string? DeviceId => _device.ID;
    public int SampleRate => _format.SampleRate;
    public int Channels => _format.Channels;
    public string? Error { get; private set; }
    public long Packets { get; private set; }
    public float Peak { get; private set; }

    public void Start(SharedRing ring, SourceClock clock)
    {
        _ring = ring;
        _clock = clock;

        const long bufferDuration = 100 * 10_000;   // 100 ms, in 100 ns units
        try
        {
            _client.Initialize(AudioClientShareMode.Shared,
                AudioClientStreamFlags.Loopback | AudioClientStreamFlags.EventCallback,
                bufferDuration, 0, _format, Guid.Empty);
            _client.SetEventHandle(_event.SafeWaitHandle.DangerousGetHandle());
            _eventDriven = true;
        }
        catch (Exception)
        {
            // Older systems refuse event-driven loopback; fall back to polling.
            _client.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.Loopback,
                bufferDuration, 0, _format, Guid.Empty);
            _eventDriven = false;
        }

        try
        {
            _keepAlive = new WasapiOut(_device, AudioClientShareMode.Shared, true, 100);
            _keepAlive.Init(new SilenceProvider(_format));
            _keepAlive.Play();
        }
        catch (Exception ex)
        {
            // Not fatal: capture still works while something is playing.
            Error = "keep-alive failed: " + ex.Message;
            _keepAlive = null;
        }

        _client.Start();
        _thread.Start();
    }

    private unsafe void Run()
    {
        var ring = _ring!;
        var clock = _clock!;
        var capture = _client.AudioCaptureClient;
        int channels = _format.Channels;
        double rate = _format.SampleRate;
        float[] stereo = new float[4096];
        long written = 0;
        bool? useDeviceTime = null;
        IntPtr mmcss = Mmcss.Enter();

        try
        {
            while (!_stop)
            {
                if (_eventDriven) _event.WaitOne(100);
                else Thread.Sleep(5);

                while (!_stop && capture.GetNextPacketSize() > 0)
                {
                    IntPtr data = capture.GetBuffer(out int frames, out AudioClientBufferFlags flags,
                        out long _, out long qpc);
                    double now = Clock.Now();

                    // Prefer the device's own timestamp for the packet; fall back to arrival time if it looks wrong.
                    double deviceTime = Clock.FromWasapi(qpc);
                    useDeviceTime ??= qpc != 0 && Math.Abs(now - deviceTime) < 0.5;
                    double firstFrameTime = useDeviceTime.Value ? deviceTime : now - frames / rate;

                    if ((flags & AudioClientBufferFlags.Silent) != 0 || data == IntPtr.Zero)
                    {
                        ring.WriteSilence(frames);
                    }
                    else
                    {
                        if (stereo.Length < frames * 2) stereo = new float[frames * 2];
                        var src = new ReadOnlySpan<float>((void*)data, frames * channels);
                        float peak = 0;
                        for (int i = 0; i < frames; i++)
                        {
                            float l = src[i * channels];
                            float r = channels > 1 ? src[i * channels + 1] : l;
                            stereo[2 * i] = l;
                            stereo[2 * i + 1] = r;
                            float a = Math.Abs(l);
                            if (a > peak) peak = a;
                        }
                        ring.WriteStereo(stereo.AsSpan(0, frames * 2));
                        Peak = Math.Max(peak, Peak * 0.9f);
                    }

                    capture.ReleaseBuffer(frames);
                    clock.OnPacket(written, firstFrameTime);
                    written += frames;
                    Packets++;
                }
            }
        }
        catch (Exception ex)
        {
            Error = ex.Message;
        }
        finally { Mmcss.Leave(mmcss); }
    }

    public void Dispose()
    {
        _stop = true;
        _event.Set();
        if (_thread.IsAlive) _thread.Join(1000);
        try { _client.Stop(); } catch { }
        try { _keepAlive?.Stop(); _keepAlive?.Dispose(); } catch { }
        try { _client.Dispose(); } catch { }
        _event.Dispose();
    }
}
