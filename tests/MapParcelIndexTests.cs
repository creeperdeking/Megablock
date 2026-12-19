using Xunit;

namespace Megablock.Tests;

public sealed class MapParcelIndexTests
{
    [Fact]
    public void OffsetBlocksCanShareBucketsWithoutSharingCells()
    {
        var index = new MapParcelIndex();
        index.Rebuild([new(128, 128, 256, 256), new(384, 128, 256, 256),
                       new(128, 384, 256, 256), new(384, 384, 256, 256)]);

        Assert.Equal(-1, index.Find(127, 128));
        Assert.Equal(0, index.Find(383, 383));
        Assert.Equal(1, index.Find(384, 383));
        Assert.Equal(2, index.Find(383, 384));
        Assert.Equal(3, index.Find(384, 384));
        Assert.Equal(-1, index.Find(640, 384));
    }

    [Fact]
    public void RebuildClearsOldPlacementsAndIncludesLastMapCell()
    {
        const int end = EditorConstants.MaxCitySize;
        var index = new MapParcelIndex();
        index.Rebuild([new(0, 0, 256, 256)]);
        Assert.Equal(0, index.Find(0, 0));
        Assert.Equal(-1, index.Find(-1, 0));

        index.Rebuild([new(end - 256, end - 256, 256, 256)]);
        Assert.Equal(-1, index.Find(0, 0));
        Assert.Equal(0, index.Find(end - 1, end - 1));
        Assert.Equal(-1, index.Find(end, end - 1));
    }
}
