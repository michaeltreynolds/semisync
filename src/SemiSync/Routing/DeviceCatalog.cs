using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace SemiSync.Routing;

/// <summary>Finds the playback devices worth offering to a user, and reads and sets the Windows default.</summary>
public static class DeviceCatalog
{
    // PKEY_Device_EnumeratorName: which bus the device hangs off. "BTHENUM" is Bluetooth stereo
    // audio; "BTHHFENUM" is the low-quality hands-free (phone call) side of the same device.
    private static readonly PropertyKey EnumeratorName =
        new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 24);

    public static string Enumerator(MMDevice device)
    {
        try { return device.Properties[EnumeratorName]?.Value as string ?? ""; }
        catch { return ""; }
    }

    /// <summary>Virtual devices are where audio is captured from, never somewhere to play to.</summary>
    public static bool IsVirtual(string name) =>
        name.Contains("VB-Audio", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Voicemeeter", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("CABLE", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Active playback devices a user could tick. Hands-free endpoints are left out: opening one
    /// switches the headset into call mode, which drops its music quality.
    /// </summary>
    public static List<AudioDevice> Outputs(MMDeviceEnumerator enumerator)
    {
        var list = new List<AudioDevice>();
        foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            string name = device.FriendlyName;
            if (IsVirtual(name)) continue;
            string bus = Enumerator(device);
            bool handsFree = bus.Equals("BTHHFENUM", StringComparison.OrdinalIgnoreCase) ||
                             name.Contains("Hands-Free", StringComparison.OrdinalIgnoreCase);
            if (handsFree) continue;
            list.Add(new AudioDevice(device.ID, name, bus.StartsWith("BTH", StringComparison.OrdinalIgnoreCase)));
        }
        // Wired first, then Bluetooth, each by name, so the list does not shuffle as devices come and go.
        return list.OrderBy(d => d.IsBluetooth).ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The first active playback device whose name contains one of the patterns, in pattern order.</summary>
    public static AudioDevice? FindSource(MMDeviceEnumerator enumerator, IEnumerable<string> patterns)
    {
        var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active).ToList();
        foreach (string pattern in patterns)
        {
            var match = devices.FirstOrDefault(d => d.FriendlyName.Contains(pattern, StringComparison.OrdinalIgnoreCase));
            if (match is not null) return new AudioDevice(match.ID, match.FriendlyName, false);
        }
        return null;
    }

    public static string? GetDefault(MMDeviceEnumerator enumerator)
    {
        try { return enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia).ID; }
        catch { return null; }
    }

    /// <summary>
    /// Makes a device the Windows default for ordinary sound. The default used for calls is left
    /// alone. Windows has no documented way to do this; IPolicyConfig is what its own settings use.
    /// </summary>
    public static bool SetDefault(string deviceId)
    {
        try
        {
            var policy = (IPolicyConfig)new PolicyConfigClient();
            int a = policy.SetDefaultEndpoint(deviceId, 0);   // console
            int b = policy.SetDefaultEndpoint(deviceId, 1);   // multimedia
            return a == 0 && b == 0;
        }
        catch { return false; }
    }

    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
    private class PolicyConfigClient { }

    // Only SetDefaultEndpoint is called; the others hold its place in the method table.
    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat();
        [PreserveSig] int GetDeviceFormat();
        [PreserveSig] int ResetDeviceFormat();
        [PreserveSig] int SetDeviceFormat();
        [PreserveSig] int GetProcessingPeriod();
        [PreserveSig] int SetProcessingPeriod();
        [PreserveSig] int GetShareMode();
        [PreserveSig] int SetShareMode();
        [PreserveSig] int GetPropertyValue();
        [PreserveSig] int SetPropertyValue();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int role);
    }
}
