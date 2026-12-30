using SemiSync.Core;
using Xunit;

namespace SemiSync.Tests;

/// <summary>
/// Runs the real ring, clock and output channel against a simulated source and device whose
/// clocks are deliberately wrong by different amounts, with bursty packets and late callbacks.
/// This is the experiment in miniature: does the watcher hold the delay steady with no run-outs?
/// </summary>
public class SimulationTests
{
    private sealed record Result(double MeanErrorMs, double StdDevMs, double MeanPpm, long Underruns, long Resyncs, long DeviceGlitches);

    private static Result Simulate(int srcRate, int dstRate, double srcPpm, double dstPpm, double seconds, double jitterMs)
    {
        var settings = new SyncSettings();
        var ring = new SharedRing(srcRate * 4);
        var clock = new SourceClock(srcRate);
        var channel = new OutputChannel(ring, clock, dstRate, settings);
        var random = new Random(12345);

        double srcTrue = srcRate * (1 + srcPpm * 1e-6);
        double dstTrue = dstRate * (1 + dstPpm * 1e-6);
        int packet = srcRate / 100;              // 10 ms capture packets
        int period = dstRate / 100;              // device consumes 10 ms at a time
        int bufferFrames = period * 3;
        double ratio = (double)srcRate / dstRate;

        var packetData = new float[packet * 2];
        var deviceData = new float[bufferFrames * 2];
        long packetIndex = 0;                    // next packet to arrive
        long tickIndex = 1;                      // next device tick
        int padding = 0;
        long glitches = 0;
        double phase = 0;

        var errors = new List<double>();
        var ppm = new List<double>();
        double measureFrom = seconds - 30;
        double targetFrames = settings.TargetMs * 0.001 * srcRate;

        while (true)
        {
            // A packet holding frames [k*P, (k+1)*P) arrives once its last frame has been captured.
            double packetTime = (packetIndex + 1) * packet / srcTrue + random.NextDouble() * 0.001;
            double tickTime = tickIndex * period / dstTrue;
            if (Math.Min(packetTime, tickTime) > seconds) break;

            if (packetTime <= tickTime)
            {
                for (int i = 0; i < packet; i++)
                {
                    float v = (float)Math.Sin(phase);
                    phase += 2 * Math.PI * 440 / srcRate;
                    packetData[2 * i] = v;
                    packetData[2 * i + 1] = v;
                }
                long before = packetIndex * packet;
                ring.WriteStereo(packetData);
                clock.OnPacket(before, before / srcTrue);
                packetIndex++;
            }
            else
            {
                // The device consumes one period, then our callback runs a little late and refills the buffer.
                if (padding < period && tickTime > 2) glitches++;
                padding = Math.Max(0, padding - period);
                double callbackTime = tickTime + random.NextDouble() * jitterMs * 0.001;
                int frames = bufferFrames - padding;

                // True delay at the instant the device consumed, before the callback's own lateness.
                double trueDelay = srcTrue * tickTime - channel.ReadPosition + padding * ratio;
                channel.Render(deviceData, frames, 2, callbackTime, padding);
                padding = bufferFrames;
                tickIndex++;

                if (callbackTime >= measureFrom && channel.Locked)
                {
                    errors.Add((trueDelay - targetFrames) / srcRate * 1000);
                    ppm.Add(channel.CorrectionPpm);
                }
            }
        }

        double mean = errors.Average();
        double std = Math.Sqrt(errors.Average(e => (e - mean) * (e - mean)));
        return new Result(mean, std, ppm.Average(), channel.Underruns, channel.Resyncs, glitches);
    }

    [Theory]
    [InlineData(48000, 48000, 150, -100)]    // wired speakers on a different crystal
    [InlineData(48000, 44100, -200, 120)]    // Bluetooth-style rate conversion
    [InlineData(44100, 48000, 80, 300)]
    public void HoldsDelaySteadyDespiteClockMismatch(int srcRate, int dstRate, double srcPpm, double dstPpm)
    {
        var r = Simulate(srcRate, dstRate, srcPpm, dstPpm, seconds: 150, jitterMs: 3);

        Assert.Equal(0, r.Underruns);
        Assert.Equal(0, r.Resyncs);
        Assert.Equal(0, r.DeviceGlitches);
        // The watcher measures when its callback runs, on average 1.5 ms after the device consumed,
        // so it holds the true delay that much below target. The bias is constant and the same for
        // every output, so it does not affect how well outputs line up with each other.
        Assert.InRange(r.MeanErrorMs + 1.5, -0.5, 0.5);
        Assert.InRange(r.StdDevMs, 0, 0.5);
        // The watcher should have learned the actual clock mismatch.
        Assert.InRange(r.MeanPpm, srcPpm - dstPpm - 25, srcPpm - dstPpm + 25);
    }

    [Fact]
    public void TwoOutputsWithDifferentClocksStayTogether()
    {
        var a = Simulate(48000, 44100, 50, -180, seconds: 150, jitterMs: 3);
        var b = Simulate(48000, 44100, 50, 220, seconds: 150, jitterMs: 3);

        // Both are held to the same target, so the gap between them stays well under a millisecond.
        Assert.InRange(Math.Abs(a.MeanErrorMs - b.MeanErrorMs), 0, 0.3);
    }
}
