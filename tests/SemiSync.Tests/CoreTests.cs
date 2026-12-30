using SemiSync.Core;
using Xunit;

namespace SemiSync.Tests;

public class CoreTests
{
    [Theory]
    [InlineData(440)]
    [InlineData(5000)]
    [InlineData(12000)]
    public void SincTableInterpolatesASineAccurately(double frequency)
    {
        const double rate = 48000;
        var table = new SincTable(1.0);
        double worst = 0;

        for (int p = 0; p <= SincTable.Phases; p += 37)
        {
            double frac = p / (double)SincTable.Phases;
            double sum = 0;
            for (int j = 0; j < SincTable.Taps; j++)
            {
                int k = j - (SincTable.Half - 1);
                sum += table.Coeffs[p * SincTable.Taps + j] * Math.Sin(2 * Math.PI * frequency * (1000 + k) / rate);
            }
            double exact = Math.Sin(2 * Math.PI * frequency * (1000 + frac) / rate);
            worst = Math.Max(worst, Math.Abs(sum - exact));
        }

        Assert.True(worst < 1e-3, $"worst interpolation error {worst:E2} at {frequency} Hz");   // better than -60 dB
    }

    [Fact]
    public void RingWrapsAndCountsFrames()
    {
        var ring = new SharedRing(1000);
        Assert.Equal(1024, ring.CapacityFrames);

        var chunk = new float[600];
        for (int n = 0; n < 5; n++)
        {
            for (int i = 0; i < 300; i++) chunk[2 * i] = chunk[2 * i + 1] = n * 300 + i;
            ring.WriteStereo(chunk);
        }

        Assert.Equal(1500, ring.WriteCount);
        long frame = 1400;
        Assert.Equal(1400f, ring.RawBuffer[(int)(frame & ring.Mask) * 2]);
    }

    [Fact]
    public void SourceClockDetectsARestart()
    {
        var clock = new SourceClock(48000);
        long frames = 0;
        double t = 0;
        for (int i = 0; i < 100; i++, frames += 480, t += 0.01) clock.OnPacket(frames, t);

        Assert.True(clock.Ready);
        Assert.Equal(0, clock.Epoch);
        Assert.InRange(clock.EstimateWritePosition(t) - frames, -1, 1);
        Assert.True(clock.IsFlowing(t));
        Assert.False(clock.IsFlowing(t + 1));

        t += 2;   // the source went quiet for two seconds
        clock.OnPacket(frames, t);
        Assert.Equal(1, clock.Epoch);
        Assert.False(clock.Ready);
    }
}
