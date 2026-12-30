using System.Runtime.InteropServices;

namespace SemiSync.Audio;

/// <summary>
/// Registers the calling thread with Windows' multimedia scheduler as "Pro Audio", so other work
/// on the PC (a compile, a browser tab) cannot starve it long enough to empty a device buffer.
/// </summary>
internal static class Mmcss
{
    public static IntPtr Enter()
    {
        try
        {
            uint taskIndex = 0;
            return AvSetMmThreadCharacteristics("Pro Audio", ref taskIndex);
        }
        catch (Exception) { return IntPtr.Zero; }
    }

    public static void Leave(IntPtr handle)
    {
        if (handle == IntPtr.Zero) return;
        try { AvRevertMmThreadCharacteristics(handle); } catch { }
    }

    [DllImport("avrt.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr AvSetMmThreadCharacteristics(string taskName, ref uint taskIndex);

    [DllImport("avrt.dll", SetLastError = true)]
    private static extern bool AvRevertMmThreadCharacteristics(IntPtr handle);
}
