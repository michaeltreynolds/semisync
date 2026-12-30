# Synthesises a short original piece (plucked arpeggios over a four-chord loop with a bass and a
# simple melody) and writes it as a 16-bit stereo WAV. Used as listening material for semisync.
param([string]$Path)

Add-Type -TypeDefinition @'
using System;
using System.IO;
public static class Tune {
  static double Hz(int midi) { return 440.0 * Math.Pow(2, (midi - 69) / 12.0); }

  static void Pluck(double[] l, double[] r, int rate, double start, double dur, int midi, double amp, double pan) {
    int s0 = (int)(start * rate), n = (int)(dur * rate);
    double f = Hz(midi);
    for (int i = 0; i < n && s0 + i < l.Length; i++) {
      double t = i / (double)rate;
      double env = Math.Exp(-t * 3.2) * Math.Min(1, t * 400) * Math.Min(1, (n - i) / (0.01 * rate));
      double v = Math.Sin(2 * Math.PI * f * t) + 0.45 * Math.Sin(4 * Math.PI * f * t) * Math.Exp(-t * 5)
               + 0.2 * Math.Sin(6 * Math.PI * f * t) * Math.Exp(-t * 8);
      v *= env * amp;
      l[s0 + i] += v * (1 - pan);
      r[s0 + i] += v * pan;
    }
  }

  public static void Write(string path) {
    const int rate = 48000;
    double beat = 0.25;                       // one eighth note at 120 bpm
    int[][] chords = {
      new[] { 48, 60, 64, 67, 72 },           // C
      new[] { 43, 59, 62, 67, 71 },           // G
      new[] { 45, 57, 60, 64, 69 },           // Am
      new[] { 41, 57, 60, 65, 69 },           // F
    };
    int[] melody = { 76, 79, 84, 83, 79, 76, 74, 79, 72, 76, 81, 79, 77, 76, 72, 74 };
    int bars = 16;
    int total = (int)((bars * 8 * beat + 2.0) * rate);
    var l = new double[total]; var r = new double[total];

    for (int bar = 0; bar < bars; bar++) {
      var c = chords[bar % 4];
      double t0 = bar * 8 * beat;
      Pluck(l, r, rate, t0, 8 * beat, c[0] - 12, 0.55, 0.5);                  // bass
      int[] pattern = { 1, 2, 3, 4, 3, 2, 3, 2 };
      for (int k = 0; k < 8; k++)
        Pluck(l, r, rate, t0 + k * beat, 1.2, c[pattern[k]], 0.28, k % 2 == 0 ? 0.3 : 0.7);
      if (bar >= 4) {                                                        // melody enters after four bars
        Pluck(l, r, rate, t0, 1.6, melody[(bar * 2) % melody.Length], 0.34, 0.5);
        Pluck(l, r, rate, t0 + 4 * beat, 1.6, melody[(bar * 2 + 1) % melody.Length], 0.34, 0.5);
      }
      if (bar >= 8)                                                          // light click on the off-beats
        for (int k = 1; k < 8; k += 2) Pluck(l, r, rate, t0 + k * beat, 0.05, 96, 0.08, 0.5);
    }

    double peak = 1e-9;
    for (int i = 0; i < total; i++) peak = Math.Max(peak, Math.Max(Math.Abs(l[i]), Math.Abs(r[i])));
    double g = 0.7 / peak;

    using (var w = new BinaryWriter(File.Create(path))) {
      int bytes = total * 4;
      w.Write(new[] { 'R', 'I', 'F', 'F' }); w.Write(36 + bytes); w.Write(new[] { 'W', 'A', 'V', 'E' });
      w.Write(new[] { 'f', 'm', 't', ' ' }); w.Write(16); w.Write((short)1); w.Write((short)2);
      w.Write(rate); w.Write(rate * 4); w.Write((short)4); w.Write((short)16);
      w.Write(new[] { 'd', 'a', 't', 'a' }); w.Write(bytes);
      for (int i = 0; i < total; i++) { w.Write((short)(l[i] * g * 32767)); w.Write((short)(r[i] * g * 32767)); }
    }
  }
}
'@
[Tune]::Write($Path)
Get-Item $Path | Select-Object FullName, Length
