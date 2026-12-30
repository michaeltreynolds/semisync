using SemiSync.Routing;
using Xunit;

namespace SemiSync.Tests;

public class RoutePlannerTests
{
    private static readonly AudioDevice Pc = new("pc", "Speakers", false);
    private static readonly AudioDevice Hb1 = new("hb1", "Headphones (Hoverboard-HY)", true);
    private static readonly AudioDevice Hb2 = new("hb2", "Headphones (2- Hoverboard-HY)", true);

    private static HashSet<string> Set(params string[] ids) => new(ids);

    [Fact]
    public void NothingTicked_IsIdle()
    {
        var plan = RoutePlanner.Plan(new[] { Pc, Hb1 }, Set(), sourceAvailable: true);
        Assert.Equal(RouteMode.Idle, plan.Mode);
        Assert.Empty(plan.DeviceIds);
    }

    [Fact]
    public void TickedDeviceThatIsAway_IsIdle()
    {
        var plan = RoutePlanner.Plan(new[] { Pc }, Set("hb1", "hb2"), sourceAvailable: true);
        Assert.Equal(RouteMode.Idle, plan.Mode);
    }

    [Fact]
    public void OneTickedDevicePresent_PlaysDirect()
    {
        var plan = RoutePlanner.Plan(new[] { Pc, Hb1 }, Set("hb1", "hb2"), sourceAvailable: true);
        Assert.Equal(RouteMode.Direct, plan.Mode);
        Assert.Equal(new[] { "hb1" }, plan.DeviceIds);
    }

    [Fact]
    public void TwoTickedDevicesPresent_PlayTogether()
    {
        var plan = RoutePlanner.Plan(new[] { Pc, Hb1, Hb2 }, Set("hb2", "hb1"), sourceAvailable: true);
        Assert.Equal(RouteMode.Multi, plan.Mode);
        Assert.Equal(new[] { "hb1", "hb2" }, plan.DeviceIds);   // in device order, not tick order
    }

    [Fact]
    public void TwoTickedButNoVirtualDevice_FallsBackToTheBluetoothOne()
    {
        var plan = RoutePlanner.Plan(new[] { Pc, Hb1 }, Set("pc", "hb1"), sourceAvailable: false);
        Assert.Equal(RouteMode.Direct, plan.Mode);
        Assert.Equal(new[] { "hb1" }, plan.DeviceIds);
    }

    [Fact]
    public void SameAs_ComparesModeAndDevices()
    {
        var a = RoutePlanner.Plan(new[] { Pc, Hb1 }, Set("pc", "hb1"), true);
        var b = RoutePlanner.Plan(new[] { Pc, Hb1, Hb2 }, Set("pc", "hb1"), true);
        var c = RoutePlanner.Plan(new[] { Pc, Hb1, Hb2 }, Set("pc", "hb1", "hb2"), true);
        Assert.True(a.SameAs(b));
        Assert.False(a.SameAs(c));
    }
}
