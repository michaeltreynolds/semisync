using System.Diagnostics;

namespace SemiSync.Audio;

/// <summary>The one time base everything is measured on: Windows' performance counter, in seconds.</summary>
internal static class Clock
{
    public static double Now() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    /// <summary>WASAPI reports packet timestamps on the same counter, in 100-nanosecond units.</summary>
    public static double FromWasapi(long qpc100ns) => qpc100ns * 1e-7;
}
