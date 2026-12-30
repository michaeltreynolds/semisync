using System.Runtime.InteropServices;
using NAudio.Wave;
using SemiSync.Core;

namespace SemiSync.Audio;

/// <summary>
/// Feeds a WAV file into the ring in real time, looping. Useful for listening tests because it
/// needs no capture device and its timing is ideal.
/// </summary>
public sealed class FileSource : IAudioSource
{
    private readonly float[] _samples;      // interleaved stereo
    private readonly Thread _thread;
    private SharedRing? _ring;
    private SourceClock? _clock;
    private volatile bool _stop;

    public FileSource(string path)
    {
        using var reader = new WaveFileReader(path);
        var provider = reader.ToSampleProvider();
        SampleRate = provider.WaveFormat.SampleRate;
        int channels = provider.WaveFormat.Channels;

        var all = new List<float>();
        var chunk = new float[SampleRate * channels];
        int read;
        while ((read = provider.Read(chunk, 0, chunk.Length)) > 0)
        {
            for (int i = 0; i + channels <= read; i += channels)
            {
                all.Add(chunk[i]);
                all.Add(channels > 1 ? chunk[i + 1] : chunk[i]);
            }
        }
        if (all.Count == 0) throw new InvalidOperationException("The file has no audio.");
        _samples = all.ToArray();
        Name = Path.GetFileName(path);
        _thread = new Thread(Run) { IsBackground = true, Name = "semisync-file", Priority = ThreadPriority.Highest };
    }

    public string Name { get; }
    public string? DeviceId => null;
    public int SampleRate { get; }
    public int Channels => 2;
    public string? Error { get; private set; }

    public void Start(SharedRing ring, SourceClock clock)
    {
        _ring = ring;
        _clock = clock;
        _thread.Start();
    }

    private void Run()
    {
        var ring = _ring!;
        var clock = _clock!;
        int packetFrames = SampleRate / 100;
        var packet = new float[packetFrames * 2];
        long totalFrames = _samples.Length / 2;
        double start = Clock.Now() + 0.05;
        long k = 0;
        timeBeginPeriod(1);
        try
        {
            while (!_stop)
            {
                double due = start + (k + 1) * (double)packetFrames / SampleRate;
                while (!_stop && Clock.Now() < due) Thread.Sleep(1);

                long first = k * packetFrames;
                for (int i = 0; i < packetFrames; i++)
                {
                    long f = (first + i) % totalFrames;
                    packet[2 * i] = _samples[2 * f];
                    packet[2 * i + 1] = _samples[2 * f + 1];
                }
                ring.WriteStereo(packet);
                clock.OnPacket(first, start + first / (double)SampleRate);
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
