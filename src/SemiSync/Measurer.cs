using SemiSync.Audio;

namespace SemiSync;

/// <summary>
/// Times each output's chirp with the microphone. "Latency" is from the chirp entering the source
/// to it reaching the microphone, so it includes the microphone's own (constant) delay; the
/// differences between outputs, and how they change over time, are what matter.
/// </summary>
internal sealed class Measurer
{
    private const double MinQuality = 0.25;

    private sealed record Sample(double Seconds, double LatencyMs, double Quality);

    private readonly Engine _engine;
    private readonly MicListener _mic;
    private readonly TestSource _test;
    private readonly bool _autoOffset;
    private readonly Dictionary<string, List<Sample>> _all = new();
    private readonly Dictionary<string, List<double>> _fresh = new();
    private readonly List<string> _order = new();
    private long _nextSlot = 4;
    private long _ignoreUntilSlot;

    public Measurer(Engine engine, MicListener mic, TestSource test, bool autoOffset)
    {
        _engine = engine;
        _mic = mic;
        _test = test;
        _autoOffset = autoOffset;
    }

    public StreamWriter? Log { get; set; }

    public void Poll(double now)
    {
        // A slot can be analysed once the microphone has recorded all of it.
        while (now > _test.SlotTime(_nextSlot + 1) + 0.15) Measure(_nextSlot++);
    }

    private void Measure(long slot)
    {
        var outputs = _engine.Outputs;
        if (outputs.Count == 0) return;
        var output = outputs[(int)(slot % outputs.Count)];
        if (!output.Channel.Locked || slot < _ignoreUntilSlot) return;

        double slotTime = _test.SlotTime(slot);
        if (!_mic.TryLocate(slotTime + 0.02, slotTime + 0.95, out double arrival, out double quality)) return;

        double latencyMs = (arrival - slotTime) * 1000;
        double seconds = slotTime - _test.StartTime;
        bool good = quality >= MinQuality;
        Console.WriteLine($"          heard {Short(output.Name),-30} latency {latencyMs,7:F2} ms  quality {quality:F2}{(good ? "" : "  (too faint, ignored)")}");
        Log?.WriteLine($"{seconds:F1},\"{output.Name}\",{latencyMs:F3},{quality:F3},{output.Channel.OffsetMs:F2}");
        Log?.Flush();
        if (!good) return;

        if (!_all.TryGetValue(output.Name, out var list))
        {
            _all[output.Name] = list = new List<Sample>();
            _order.Add(output.Name);
        }
        list.Add(new Sample(seconds, latencyMs, quality));

        if (!_autoOffset) return;
        if (!_fresh.TryGetValue(output.Name, out var fresh)) _fresh[output.Name] = fresh = new List<double>();
        fresh.Add(latencyMs);
        AdjustOffsets(slot);
    }

    /// <summary>Once every output has been heard a few times, delay the early ones to match the latest.</summary>
    private void AdjustOffsets(long slot)
    {
        var outputs = _engine.Outputs;
        if (outputs.Count < 2) return;
        var medians = new double[outputs.Count];
        for (int i = 0; i < outputs.Count; i++)
        {
            if (!_fresh.TryGetValue(outputs[i].Name, out var f) || f.Count < 3) return;
            var sorted = f.OrderBy(v => v).ToArray();
            medians[i] = sorted[sorted.Length / 2];
        }

        double latest = medians.Max();
        var wanted = new double[outputs.Count];
        for (int i = 0; i < outputs.Count; i++) wanted[i] = outputs[i].Channel.OffsetMs + (latest - medians[i]);
        double floor = wanted.Min();
        bool changed = false;
        for (int i = 0; i < outputs.Count; i++)
        {
            double offset = wanted[i] - floor;
            if (Math.Abs(offset - outputs[i].Channel.OffsetMs) < 0.3) continue;
            outputs[i].Channel.OffsetMs = offset;
            Console.WriteLine($"          auto-offset {Short(outputs[i].Name)}: {offset:+0.0;-0.0;0.0} ms");
            changed = true;
        }

        _fresh.Clear();
        if (changed) _ignoreUntilSlot = slot + 1 + 3 * outputs.Count;   // let the change settle before measuring again
    }

    public void PrintSummary()
    {
        if (_order.Count == 0)
        {
            Console.WriteLine("measurement: the microphone did not pick up any chirps.");
            return;
        }

        Console.WriteLine();
        Console.WriteLine("measurement summary (latency includes the microphone's own delay):");
        double? reference = null;
        foreach (string name in _order)
        {
            var s = _all[name];
            double mean = s.Average(x => x.LatencyMs);
            double sd = Math.Sqrt(s.Average(x => (x.LatencyMs - mean) * (x.LatencyMs - mean)));
            double slope = Slope(s);
            reference ??= mean;
            Console.WriteLine($"  {Short(name),-30} n={s.Count,-4} mean {mean,7:F2} ms  spread {sd,5:F2} ms  " +
                              $"range {s.Min(x => x.LatencyMs):F2}..{s.Max(x => x.LatencyMs):F2}  trend {slope:+0.00;-0.00;0.00} ms/min  " +
                              $"vs first {mean - reference.Value:+0.00;-0.00;0.00} ms");
        }
    }

    /// <summary>Least-squares trend in ms per minute.</summary>
    private static double Slope(List<Sample> s)
    {
        if (s.Count < 3) return 0;
        double mt = s.Average(x => x.Seconds), ml = s.Average(x => x.LatencyMs);
        double num = 0, den = 0;
        foreach (var x in s)
        {
            num += (x.Seconds - mt) * (x.LatencyMs - ml);
            den += (x.Seconds - mt) * (x.Seconds - mt);
        }
        return den > 0 ? num / den * 60 : 0;
    }

    private static string Short(string s) => s.Length <= 30 ? s : s[..30];
}
