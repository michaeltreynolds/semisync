namespace SemiSync.Core;

/// <summary>
/// A single-writer ring of stereo float frames at the source sample rate.
/// The capture thread appends; every output reads from it at its own position,
/// so the ring doubles as each output's delay line.
/// </summary>
public sealed class SharedRing
{
    private readonly float[] _buf;
    private readonly long _mask;
    private long _writeCount;

    public SharedRing(int minFrames)
    {
        int cap = 1;
        while (cap < minFrames) cap <<= 1;
        CapacityFrames = cap;
        _mask = cap - 1;
        _buf = new float[cap * 2];
    }

    public int CapacityFrames { get; }

    /// <summary>Total frames ever written. Frames below this index are safe to read.</summary>
    public long WriteCount => Volatile.Read(ref _writeCount);

    internal float[] RawBuffer => _buf;
    internal long Mask => _mask;

    public void WriteStereo(ReadOnlySpan<float> interleaved)
    {
        long w = _writeCount;
        int frames = interleaved.Length / 2;
        for (int i = 0; i < frames; i++)
        {
            int idx = (int)((w + i) & _mask) << 1;
            _buf[idx] = interleaved[2 * i];
            _buf[idx + 1] = interleaved[2 * i + 1];
        }
        Volatile.Write(ref _writeCount, w + frames);
    }

    public void WriteSilence(int frames)
    {
        long w = _writeCount;
        for (int i = 0; i < frames; i++)
        {
            int idx = (int)((w + i) & _mask) << 1;
            _buf[idx] = 0f;
            _buf[idx + 1] = 0f;
        }
        Volatile.Write(ref _writeCount, w + frames);
    }
}
