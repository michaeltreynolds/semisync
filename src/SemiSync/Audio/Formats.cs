using NAudio.Dmo;
using NAudio.Wave;

namespace SemiSync.Audio;

internal static class Formats
{
    /// <summary>Windows' shared-mode mix format is 32-bit float on every normal device; the prototype relies on that.</summary>
    public static bool IsFloat32(WaveFormat f)
    {
        if (f.BitsPerSample != 32) return false;
        if (f.Encoding == WaveFormatEncoding.IeeeFloat) return true;
        return f is WaveFormatExtensible ext && ext.SubFormat == AudioMediaSubtypes.MEDIASUBTYPE_IEEE_FLOAT;
    }

    public static string Describe(WaveFormat f) => $"{f.SampleRate} Hz, {f.Channels} ch, {f.BitsPerSample}-bit";
}
