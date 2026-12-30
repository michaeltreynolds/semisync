using System.Reflection;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace SemiSync.Audio;

/// <summary>
/// Requests Windows' "raw" stream mode, which bypasses the driver's signal processing
/// (echo cancellation, noise suppression, loudness effects). NAudio does not expose this,
/// so the underlying COM object is fetched and called directly. Must run before Initialize.
/// </summary>
internal static class RawMode
{
    public static bool TryEnable(AudioClient client)
    {
        try
        {
            var field = typeof(AudioClient)
                .GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
                .FirstOrDefault(f => f.FieldType.Name.StartsWith("IAudioClient", StringComparison.Ordinal));
            if (field?.GetValue(client) is not { } com) return false;

            var client2 = (IAudioClient2)com;
            var props = new Properties { cbSize = (uint)Marshal.SizeOf<Properties>(), Options = 1 /* AUDCLNT_STREAMOPTIONS_RAW */ };
            return client2.SetClientProperties(ref props) == 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Properties
    {
        public uint cbSize;
        public int bIsOffload;
        public int eCategory;
        public int Options;
    }

    [ComImport, Guid("726778CD-F60A-4EDA-82DE-E47610CD78AA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient2
    {
        // The twelve IAudioClient slots, never called from here.
        void Initialize(); void GetBufferSize(); void GetStreamLatency(); void GetCurrentPadding();
        void IsFormatSupported(); void GetMixFormat(); void GetDevicePeriod(); void Start();
        void Stop(); void Reset(); void SetEventHandle(); void GetService();

        void IsOffloadCapable();
        [PreserveSig] int SetClientProperties(ref Properties properties);
    }
}
