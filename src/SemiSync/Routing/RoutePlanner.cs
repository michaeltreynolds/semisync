namespace SemiSync.Routing;

/// <summary>A playback device the user can choose.</summary>
public sealed record AudioDevice(string Id, string Name, bool IsBluetooth);

public enum RouteMode
{
    /// <summary>Leave Windows alone.</summary>
    Idle,

    /// <summary>One device: make it the Windows default, with nothing in between.</summary>
    Direct,

    /// <summary>Several devices: Windows plays into the virtual device and the engine feeds them all.</summary>
    Multi,
}

public sealed record RoutePlan(RouteMode Mode, IReadOnlyList<string> DeviceIds)
{
    public static readonly RoutePlan Idle = new(RouteMode.Idle, Array.Empty<string>());

    public bool SameAs(RoutePlan other) => Mode == other.Mode && DeviceIds.SequenceEqual(other.DeviceIds);
}

/// <summary>
/// Decides what to do from which devices are connected and which the user has ticked.
/// Ticks are remembered while a device is away, so only ticked devices that are present count.
/// </summary>
public static class RoutePlanner
{
    public static RoutePlan Plan(IEnumerable<AudioDevice> present, IReadOnlySet<string> ticked, bool sourceAvailable)
    {
        var chosen = present.Where(d => ticked.Contains(d.Id)).ToList();
        if (chosen.Count == 0) return RoutePlan.Idle;
        if (chosen.Count == 1) return new RoutePlan(RouteMode.Direct, new[] { chosen[0].Id });

        if (!sourceAvailable)
        {
            // Without a virtual device to capture from, only one output can play. Prefer the
            // Bluetooth one: it is the device the user just switched on.
            var one = chosen.FirstOrDefault(d => d.IsBluetooth) ?? chosen[0];
            return new RoutePlan(RouteMode.Direct, new[] { one.Id });
        }
        return new RoutePlan(RouteMode.Multi, chosen.Select(d => d.Id).ToArray());
    }
}
