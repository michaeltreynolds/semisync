namespace SemiSync.Core;

public static class TestSignal
{
    /// <summary>
    /// A short rising sweep with a smooth envelope. Its sharp autocorrelation peak lets a microphone
    /// recording be searched for the exact moment it arrived.
    /// </summary>
    public static float[] Chirp(double sampleRate, double milliseconds = 80, double startHz = 1500, double endHz = 6500, double amplitude = 0.6)
    {
        int n = (int)(sampleRate * milliseconds / 1000);
        double duration = n / sampleRate;
        var chirp = new float[n];
        for (int i = 0; i < n; i++)
        {
            double t = i / sampleRate;
            double phase = 2 * Math.PI * (startHz * t + (endHz - startHz) * t * t / (2 * duration));
            double window = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (n - 1));
            chirp[i] = (float)(amplitude * window * Math.Sin(phase));
        }
        return chirp;
    }
}
