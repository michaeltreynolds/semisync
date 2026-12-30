using NAudio.CoreAudioApi;
using NAudio.Wave;
using SemiSync.Core;

namespace SemiSync.Audio;

/// <summary>
/// Records a microphone into a rolling buffer with a time base, and can search a time window
/// for a known chirp. This is how the prototype hears when each speaker actually made its sound.
/// </summary>
public sealed class MicListener : IDisposable
{
    private const int Capacity = 1 << 20;           // about 21 s at 48 kHz
    private const int Mask = Capacity - 1;

    private readonly MMDevice _device;
    private readonly AudioClient _client;
    private readonly WaveFormat _format;
    private readonly float[] _buf = new float[Capacity];
    private readonly SourceClock _clock;
    private readonly Thread _thread;
    private readonly EventWaitHandle _event = new(false, EventResetMode.AutoReset);
    private readonly float[] _template;
    private readonly double _templateEnergy;
    private long _written;
    private volatile bool _stop;

    public MicListener(MMDevice device)
    {
        _device = device;
        _client = device.AudioClient;
        _format = _client.MixFormat;
        if (!Formats.IsFloat32(_format))
            throw new NotSupportedException($"Microphone format is not 32-bit float: {Formats.Describe(_format)}");
        _clock = new SourceClock(_format.SampleRate) { StallSeconds = 1.0 };
        _template = TestSignal.Chirp(_format.SampleRate, amplitude: 1.0);
        foreach (float v in _template) _templateEnergy += v * v;
        _thread = new Thread(Run) { IsBackground = true, Name = "semisync-mic", Priority = ThreadPriority.AboveNormal };
    }

    public string Name => _device.FriendlyName;
    public int SampleRate => _format.SampleRate;
    public string? Error { get; private set; }
    public float Peak { get; private set; }

    public bool Raw { get; private set; }

    public void Start()
    {
        // Ask for the unprocessed signal: Windows' echo cancellation and noise suppression
        // would otherwise remove the very chirps we are listening for.
        Raw = RawMode.TryEnable(_client);

        _client.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.EventCallback,
            100 * 10_000L, 0, _format, Guid.Empty);
        _client.SetEventHandle(_event.SafeWaitHandle.DangerousGetHandle());
        _client.Start();
        _thread.Start();
    }

    private unsafe void Run()
    {
        var capture = _client.AudioCaptureClient;
        int channels = _format.Channels;
        double rate = _format.SampleRate;
        long written = 0;
        bool? useDeviceTime = null;
        try
        {
            while (!_stop)
            {
                _event.WaitOne(100);
                while (!_stop && capture.GetNextPacketSize() > 0)
                {
                    IntPtr data = capture.GetBuffer(out int frames, out AudioClientBufferFlags flags, out long _, out long qpc);
                    double now = Clock.Now();
                    double deviceTime = Clock.FromWasapi(qpc);
                    useDeviceTime ??= qpc != 0 && Math.Abs(now - deviceTime) < 0.5;
                    double firstFrameTime = useDeviceTime.Value ? deviceTime : now - frames / rate;

                    bool silent = (flags & AudioClientBufferFlags.Silent) != 0 || data == IntPtr.Zero;
                    var src = silent ? default : new ReadOnlySpan<float>((void*)data, frames * channels);
                    float peak = 0;
                    for (int i = 0; i < frames; i++)
                    {
                        float v = 0;
                        if (!silent)
                        {
                            for (int c = 0; c < channels; c++) v += src[i * channels + c];
                            v /= channels;
                        }
                        _buf[(int)((written + i) & Mask)] = v;
                        float a = Math.Abs(v);
                        if (a > peak) peak = a;
                    }
                    capture.ReleaseBuffer(frames);
                    _clock.OnPacket(written, firstFrameTime);
                    written += frames;
                    Volatile.Write(ref _written, written);
                    Peak = Math.Max(peak, Peak * 0.95f);
                }
            }
        }
        catch (Exception ex) { Error = ex.Message; }
    }

    /// <summary>
    /// Searches the recording between two times for the chirp.
    /// </summary>
    /// <param name="arrivalTime">When the start of the chirp reached the microphone.</param>
    /// <param name="quality">0 to 1: how closely the best match resembles the chirp.</param>
    /// <returns>False if that stretch of audio is not available (yet, or any more).</returns>
    public bool TryLocate(double from, double to, out double arrivalTime, out double quality)
    {
        arrivalTime = 0;
        quality = 0;
        if (!_clock.Ready) return false;

        int len = _template.Length;
        long i0 = (long)_clock.EstimateWritePosition(from);
        long i1 = (long)_clock.EstimateWritePosition(to);
        long written = Volatile.Read(ref _written);
        if (i1 + len > written || i0 < written - Capacity + len || i0 < 0 || i1 <= i0) return false;

        int lags = (int)(i1 - i0);
        var x = new float[lags + len];
        for (int i = 0; i < x.Length; i++) x[i] = _buf[(int)((i0 + i) & Mask)];

        var corr = new double[lags];
        double energy = 0;
        for (int n = 0; n < len; n++) energy += x[n] * (double)x[n];

        int best = 0;
        double bestScore = 0;
        for (int lag = 0; lag < lags; lag++)
        {
            double c = 0;
            for (int n = 0; n < len; n++) c += x[lag + n] * _template[n];
            corr[lag] = c;
            double score = energy > 1e-12 ? Math.Abs(c) / Math.Sqrt(energy * _templateEnergy) : 0;
            if (score > bestScore) { bestScore = score; best = lag; }
            energy += x[lag + len] * (double)x[lag + len] - x[lag] * (double)x[lag];
        }

        // Refine to a fraction of a sample by fitting a parabola through the peak.
        double fine = best;
        if (best > 0 && best < lags - 1)
        {
            double a = Math.Abs(corr[best - 1]), b = Math.Abs(corr[best]), c = Math.Abs(corr[best + 1]);
            double denom = a - 2 * b + c;
            if (Math.Abs(denom) > 1e-12) fine += 0.5 * (a - c) / denom;
        }

        // Invert the clock model: frames = offset + rate * time.
        double offset = _clock.EstimateWritePosition(0);
        arrivalTime = (i0 + fine - offset) / _clock.SampleRate;
        quality = bestScore;
        return true;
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
