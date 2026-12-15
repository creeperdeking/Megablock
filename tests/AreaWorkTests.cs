using Xunit;

namespace Megablock.Tests;

public sealed class AreaWorkTests
{
    [Fact]
    public void SharedCrossings()
    {
        // Build backwards as in the actual work tree and shopping policy.
        var empty=default(AreaPath);
        var trunk=empty.Add(100,false).Add(9,true).Add(8,false).Add(7,true);
        var alternate=empty.Add(101,false).Add(9,true).Add(8,false).Add(7,true);
        Assert.Equal(3,trunk.Count);
        Assert.Equal(trunk.Middle,alternate.Middle);
        Assert.Equal(0UL,empty.Add(1,false).Middle);
        var a=trunk.Add(3,false);
        var b=alternate.Add(4,false).Add(5,false);
        var tied=empty.Join(a,.25,true).Join(b,.75,false);
        Assert.Equal(5.75,tied.Length);
        Assert.Equal(a.Middle,tied.Middle);
        // A new upstream boundary makes those different approaches internal.
        Assert.Equal(AreaPath.Mixed,tied.Add(1,true).Middle);
        var diverge=empty.Add(9,true).Add(6,false).Add(7,true);
        Assert.Equal(trunk.Ends,diverge.Ends);
        Assert.NotEqual(trunk.Middle,diverge.Middle);
        Assert.Equal(AreaPath.Mixed,empty.Join(trunk,.5,true).Join(diverge,.5,false).Middle);
        Assert.Equal(AreaPath.Mixed,empty.Join(trunk,.5,true).Join(empty,.5,false).Middle);
        Assert.NotEqual(trunk.Middle,empty.Add(7,true).Add(8,false).Add(9,true).Middle);
    }
}
