namespace SemiSync.Core;

/// <summary>Tuning knobs for the delay watcher. These are the things the prototype exists to experiment with.</summary>
public sealed class SyncSettings
{
    /// <summary>Delay every output is held at, from capture to the device's buffer, in milliseconds.</summary>
    public double TargetMs { get; set; } = 120;

    /// <summary>Proportional gain: rate correction per second of delay error.</summary>
    public double Kp { get; set; } = 0.2;

    /// <summary>Integral gain: learns each device's steady clock offset.</summary>
    public double Ki { get; set; } = 0.01;

    /// <summary>Largest speed change the watcher may apply, in parts per million (3000 ppm is about 5 cents of pitch).</summary>
    public double MaxPpm { get; set; } = 3000;

    /// <summary>Largest steady clock mismatch the integral term is allowed to learn, in parts per million.</summary>
    public double MaxClockPpm { get; set; } = 500;

    /// <summary>If the delay error exceeds this, jump straight back to the target instead of gliding (audible click).</summary>
    public double ResyncMs { get; set; } = 12;

    /// <summary>Smoothing applied to the delay measurement before the controller sees it.</summary>
    public double FilterSeconds { get; set; } = 0.5;

    /// <summary>Callbacks spent measuring before the first exact alignment.</summary>
    public int WarmupCallbacks { get; set; } = 30;
}
