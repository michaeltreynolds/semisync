namespace SemiSync.Core;

/// <summary>
/// One output's reader. It pulls audio out of the shared ring at a fractional position, resampling
/// to the device rate, and continuously measures how far behind the source it is ("delay").
/// A PI controller nudges the read speed by a few ppm to hold that delay at the target, which is
/// what prevents both buffer run-outs (choppiness) and slow creep (drift).
/// </summary>
public sealed class OutputChannel
{
    private readonly SharedRing _ring;
    private readonly SourceClock _clock;
    private readonly SyncSettings _settings;
    private readonly SincTable _table;
    private readonly double _srcRate;
    private readonly double _dstRate;

    private long _readInt;        // read position, whole frames
    private double _readFrac;     // read position, fraction of a frame
    private double _delayFiltered;
    private double _integral;
    private double _correction;   // relative speed change, e.g. 1e-4 = +100 ppm
    private double _lastTime;
    private int _warm;
    private int _stepCount;
    private int _epoch = -1;
    private double _offsetMs;

    public OutputChannel(SharedRing ring, SourceClock clock, double dstRate, SyncSettings settings)
    {
        _ring = ring;
        _clock = clock;
        _settings = settings;
        _srcRate = clock.SampleRate;
        _dstRate = dstRate;
        _table = SincTable.ForRates(_srcRate, dstRate);
    }

    /// <summary>Extra delay for this output on top of the shared target, to line it up with slower speakers.</summary>
    public double OffsetMs
    {
        get => Volatile.Read(ref _offsetMs);
        set => Volatile.Write(ref _offsetMs, value);
    }

    /// <summary>Output gain. Zero runs the whole pipeline silently, for measuring without being heard.</summary>
    public float Gain { get; set; } = 1f;

    /// <summary>
    /// Measurement gate: when <see cref="GateSlotFrames"/> is non-zero, this output is audible only
    /// during source slots whose number modulo <see cref="GateModulo"/> equals <see cref="GateIndex"/>,
    /// so several outputs can take turns sounding a test signal.
    /// </summary>
    public int GateSlotFrames { get; set; }
    public int GateModulo { get; set; } = 1;
    public int GateIndex { get; set; }

    /// <summary>
    /// Level of a quiet steady tone added while gating. Many Bluetooth speakers mute themselves during
    /// silence and take a moment to wake, which would swallow a short test chirp.
    /// </summary>
    public float PilotAmplitude { get; set; } = 0.02f;
    private double _pilotPhase;

    // Statistics, written by the render thread and read by the UI.
    public double DelayMs { get; private set; }
    public double ErrorMs { get; private set; }
    public double CorrectionPpm { get; private set; }
    public long Underruns { get; private set; }
    public long Resyncs { get; private set; }
    public bool SourceIdle { get; private set; }
    public bool Locked { get; private set; }

    /// <summary>Current read position in source frames (diagnostics and tests).</summary>
    public double ReadPosition => _readInt + _readFrac;

    /// <summary>Fills <paramref name="dst"/> with <paramref name="frames"/> frames for the device.</summary>
    /// <param name="channels">Device channel count; left and right go to the first two.</param>
    /// <param name="now">Current time in seconds, on the same clock as the capture timestamps.</param>
    /// <param name="paddingFrames">Frames already queued in the device buffer, at the device rate.</param>
    public void Render(Span<float> dst, int frames, int channels, double now, int paddingFrames)
    {
        var s = _settings;
        dst = dst.Slice(0, frames * channels);

        if (!_clock.Ready || !_clock.IsFlowing(now))
        {
            dst.Clear();
            _epoch = -1;
            SourceIdle = true;
            Locked = false;
            return;
        }
        SourceIdle = false;

        double ratio = _srcRate / _dstRate;
        double target = (s.TargetMs + OffsetMs) * 0.001 * _srcRate;
        double paddingSrc = paddingFrames * ratio;
        double writeEst = _clock.EstimateWritePosition(now);

        if (_epoch != _clock.Epoch)
        {
            // First callback, or the source restarted: start reading "target" behind the source.
            _epoch = _clock.Epoch;
            SetReadPosition(writeEst + paddingSrc - target);
            _warm = 0;
            _delayFiltered = 0;
            _lastTime = now;
            Locked = false;
        }

        // Delay = audio captured but not yet played: what is still in the ring plus what is queued in the device.
        double delay = writeEst - (_readInt + _readFrac) + paddingSrc;
        double dt = Math.Clamp(now - _lastTime, 0, 0.1);
        _lastTime = now;

        if (_warm < s.WarmupCallbacks)
        {
            _warm++;
            _delayFiltered += (delay - _delayFiltered) / _warm;
            if (_warm == s.WarmupCallbacks)
            {
                Snap(target);
                Locked = true;
            }
        }
        else
        {
            double alpha = 1 - Math.Exp(-dt / s.FilterSeconds);
            _delayFiltered += alpha * (delay - _delayFiltered);
            double errSeconds = (_delayFiltered - target) / _srcRate;
            double maxCorr = s.MaxPpm * 1e-6;
            double resync = s.ResyncMs * 0.001;

            // A stall (the device or this thread stopped for a moment) shows up as a sudden step in
            // the unfiltered delay. Gliding back from that takes many seconds at an audible pitch
            // change, so once the step has been seen a few callbacks running, jump straight back.
            double rawErrSeconds = (delay - target) / _srcRate;
            _stepCount = Math.Abs(rawErrSeconds) > resync ? _stepCount + 1 : 0;

            if (_stepCount >= 3 || Math.Abs(errSeconds) > resync)
            {
                // Jump by the current measurement, not the filtered one, which lags behind a step.
                SetReadPosition(_readInt + _readFrac + (delay - target));
                _delayFiltered = target;
                _stepCount = 0;
                _correction = Math.Clamp(s.Ki * _integral, -maxCorr, maxCorr);
                Resyncs++;
            }
            else
            {
                // The integral only has to learn a device's clock offset, which is never large.
                // Capping it, and not growing it while the output is already at its limit, stops it
                // winding up during a disturbance and overshooting afterwards.
                double integralLimit = s.Ki > 0 ? Math.Min(maxCorr, s.MaxClockPpm * 1e-6) / s.Ki : 0;
                if (Math.Abs(s.Kp * errSeconds + s.Ki * _integral) < maxCorr)
                    _integral = Math.Clamp(_integral + errSeconds * dt, -integralLimit, integralLimit);
                // Too far behind (positive error) means read faster.
                _correction = Math.Clamp(s.Kp * errSeconds + s.Ki * _integral, -maxCorr, maxCorr);
            }
        }

        long written = _ring.WriteCount;
        if (written - _readInt > _ring.CapacityFrames - 4096)
        {
            // Fell so far behind that the writer is about to lap us.
            SetReadPosition(writeEst + paddingSrc - target);
            _delayFiltered = target;
            Resyncs++;
        }

        DelayMs = _delayFiltered / _srcRate * 1000;
        ErrorMs = (_delayFiltered - target) / _srcRate * 1000;
        CorrectionPpm = _correction * 1e6;

        double step = ratio * (1 + _correction);
        float[] buf = _ring.RawBuffer;
        long mask = _ring.Mask;
        float[] co = _table.Coeffs;
        float fullGain = Gain;
        float gain = fullGain;
        int gateSlot = GateSlotFrames, gateModulo = Math.Max(GateModulo, 1), gateIndex = GateIndex;
        const int taps = SincTable.Taps;

        int i = 0;
        for (; i < frames; i++)
        {
            if (_readInt + SincTable.Half >= written) break;   // not enough captured audio yet
            if (gateSlot > 0) gain = (_readInt / gateSlot) % gateModulo == gateIndex ? fullGain : 0f;

            double fp = _readFrac * SincTable.Phases;
            int p = (int)fp;
            float blend = (float)(fp - p);
            int row = p * taps;
            long first = _readInt - (SincTable.Half - 1);
            float l = 0, r = 0;
            for (int j = 0; j < taps; j++)
            {
                float c = co[row + j];
                c += blend * (co[row + taps + j] - c);
                int idx = (int)((first + j) & mask) << 1;
                l += c * buf[idx];
                r += c * buf[idx + 1];
            }

            if (gateSlot > 0)
            {
                float pilot = PilotAmplitude * fullGain * (float)Math.Sin(_pilotPhase);
                _pilotPhase += 2 * Math.PI * 300 / _dstRate;
                if (_pilotPhase > 2 * Math.PI) _pilotPhase -= 2 * Math.PI;
                l = l * gain + pilot;
                r = r * gain + pilot;
                gain = 1f;
            }

            int o = i * channels;
            if (channels == 1)
            {
                dst[o] = 0.5f * (l + r) * gain;
            }
            else
            {
                dst[o] = l * gain;
                dst[o + 1] = r * gain;
                for (int ch = 2; ch < channels; ch++) dst[o + ch] = 0f;
            }

            _readFrac += step;
            int advance = (int)_readFrac;
            _readInt += advance;
            _readFrac -= advance;
        }

        if (i < frames)
        {
            dst.Slice(i * channels).Clear();
            Underruns++;
        }
    }

    /// <summary>Jumps the read position so the measured delay equals the target exactly.</summary>
    private void Snap(double target)
    {
        SetReadPosition(_readInt + _readFrac + (_delayFiltered - target));
        _delayFiltered = target;
    }

    private void SetReadPosition(double position)
    {
        long written = _ring.WriteCount;
        double max = written - SincTable.Half - 1;
        double min = written - _ring.CapacityFrames + 8192;
        position = Math.Max(Math.Min(position, max), Math.Max(min, 0));
        _readInt = (long)Math.Floor(position);
        _readFrac = position - _readInt;
    }
}
