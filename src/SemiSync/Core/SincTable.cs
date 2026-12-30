namespace SemiSync.Core;

/// <summary>
/// Kaiser-windowed sinc interpolation coefficients for reading the ring at a fractional
/// position. Row p holds the taps for a fractional offset of p / Phases; the reader blends
/// two adjacent rows, so the read speed can change smoothly by parts per million.
/// </summary>
public sealed class SincTable
{
    public const int Taps = 32;
    public const int Half = Taps / 2;
    public const int Phases = 512;

    public readonly float[] Coeffs = new float[(Phases + 1) * Taps];

    /// <param name="cutoff">Passband edge as a fraction of the source Nyquist (1.0 = no band-limiting).</param>
    public SincTable(double cutoff, double beta = 9.0)
    {
        double i0Beta = I0(beta);
        for (int p = 0; p <= Phases; p++)
        {
            double frac = p / (double)Phases;
            double sum = 0;
            var row = new double[Taps];
            for (int j = 0; j < Taps; j++)
            {
                double d = (j - (Half - 1)) - frac;          // distance from the interpolation point
                double wArg = d / Half;
                double win = Math.Abs(wArg) >= 1 ? 0 : I0(beta * Math.Sqrt(1 - wArg * wArg)) / i0Beta;
                double x = Math.PI * cutoff * d;
                double sinc = Math.Abs(x) < 1e-12 ? 1 : Math.Sin(x) / x;
                row[j] = cutoff * sinc * win;
                sum += row[j];
            }
            for (int j = 0; j < Taps; j++) Coeffs[p * Taps + j] = (float)(row[j] / sum);
        }
    }

    /// <summary>Picks a cutoff that avoids aliasing when the output rate is lower than the source rate.</summary>
    public static SincTable ForRates(double srcRate, double dstRate) =>
        new(dstRate >= srcRate ? 1.0 : 0.95 * dstRate / srcRate);

    private static double I0(double x)
    {
        double sum = 1, term = 1, q = x * x / 4;
        for (int k = 1; k < 40; k++)
        {
            term *= q / (k * (double)k);
            sum += term;
            if (term < 1e-12 * sum) break;
        }
        return sum;
    }
}
