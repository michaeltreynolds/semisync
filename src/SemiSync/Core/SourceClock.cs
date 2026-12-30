namespace SemiSync.Core;

/// <summary>
/// Turns bursty capture packets into a smooth answer to "how many source frames exist at time t?".
/// Each packet contributes one sample of (frames - rate * time); the smoothed value is the offset
/// of a line with the nominal slope, which tracks the real source clock as it drifts by ppm.
/// </summary>
public sealed class SourceClock
{
    private const int WarmupPackets = 50;

    private readonly double _rate;
    private double _offset;
    private double _lastPacketTime = double.NaN;
    private int _count;
    private volatile bool _ready;
    private volatile int _epoch;

    public SourceClock(double sampleRate) => _rate = sampleRate;

    public double SampleRate => _rate;

    /// <summary>A gap longer than this between packets means the source stopped and restarted.</summary>
    public double StallSeconds { get; init; } = 0.3;

    public double SmoothingSeconds { get; init; } = 1.0;

    /// <summary>True once enough packets have arrived to trust the estimate.</summary>
    public bool Ready => _ready;

    /// <summary>Increments whenever the source restarts; outputs re-prime when it changes.</summary>
    public int Epoch => _epoch;

    /// <param name="framesBefore">Frames written before this packet.</param>
    /// <param name="timeOfFirstFrame">Timestamp, in seconds, of the packet's first frame.</param>
    public void OnPacket(long framesBefore, double timeOfFirstFrame)
    {
        double last = _lastPacketTime;
        double dt = double.IsNaN(last) ? 0 : timeOfFirstFrame - last;
        if (dt > StallSeconds)
        {
            _count = 0;
            _ready = false;
            _epoch++;
        }

        double sample = framesBefore - _rate * timeOfFirstFrame;
        double offset = _offset;
        if (_count < WarmupPackets)
        {
            _count++;
            offset += (sample - offset) / _count;
        }
        else
        {
            double alpha = 1 - Math.Exp(-Math.Max(dt, 0) / SmoothingSeconds);
            offset += alpha * (sample - offset);
        }

        Volatile.Write(ref _offset, offset);
        Volatile.Write(ref _lastPacketTime, timeOfFirstFrame);
        if (_count == WarmupPackets) _ready = true;
    }

    public bool IsFlowing(double now)
    {
        double last = Volatile.Read(ref _lastPacketTime);
        return !double.IsNaN(last) && now - last < StallSeconds;
    }

    /// <summary>Estimated number of source frames in existence at time <paramref name="t"/>.</summary>
    public double EstimateWritePosition(double t) => Volatile.Read(ref _offset) + _rate * t;
}
