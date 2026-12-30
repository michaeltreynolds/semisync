using System.Runtime.InteropServices;
using SemiSync.Core;

namespace SemiSync.Audio;

/// <summary>
/// A synthetic source for measuring: silence with one chirp at the start of every one-second slot.
/// Its timestamps are ideal, so slot s is known to have been "played" at exactly <see cref="SlotTime"/>.
/// Outputs take turns sounding the chirp (slot number modulo output count), which lets a single
/// microphone time each speaker separately.
/// </summary>
public sealed class TestSource : IAudioSource
{
    public const int Rate = 48000;
    private const int PacketFrames = Rate / 100;

    private readonly float[] _chirp = TestSignal.Chirp(Rate);
    private readonly Thread _thread;
    private SharedRing? _ring;
    private SourceClock? _clock;
    private volatile bool _stop;

    public TestSource() =>
        _thread = new Thread(Run) { IsBackground = true, Name = "semisync-testsource", Priority = ThreadPriority.Highest };

    public string Name => "test signal";
    public string? DeviceId => null;
    public int SampleRate => Rate;
    public int Channels => 2;
    public string? Error { get; private set; }

    public int SlotFrames => Rate;
    public double StartTime { get; private set; }

    /// <summary>The moment the chirp of slot <paramref name="slot"/> entered the source.</summary>
    public double SlotTime(long slot) => StartTime + slot * (double)SlotFrames / Rate;

    public void Start(SharedRing ring, SourceClock clock)
    {
        _ring = ring;
        _clock = clock;
        StartTime = Clock.Now() + 0.05;
        _thread.Start();
    }

    private void Run()
    {
        var ring = _ring!;
        var clock = _clock!;
        var packet = new float[PacketFrames * 2];
        long k = 0;
        timeBeginPeriod(1);
        try
        {
            while (!_stop)
            {
                double due = StartTime + (k + 1) * (double)PacketFrames / Rate;
                while (!_stop && Clock.Now() < due) Thread.Sleep(1);

                long first = k * PacketFrames;
                for (int i = 0; i < PacketFrames; i++)
                {
                    long inSlot = (first + i) % SlotFrames;
                    float v = inSlot < _chirp.Length ? _chirp[inSlot] : 0f;
                    packet[2 * i] = v;
                    packet[2 * i + 1] = v;
                }
                ring.WriteStereo(packet);
                clock.OnPacket(first, StartTime + first / (double)Rate);
                k++;
            }
        }
        catch (Exception ex) { Error = ex.Message; }
        finally { timeEndPeriod(1); }
    }

    public void Dispose()
    {
        _stop = true;
        if (_thread.IsAlive) _thread.Join(1000);
    }

    [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint ms);
    [DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint ms);
}
