using Xunit;

namespace Megablock.Tests;

public class IntersectionLayoutTests
{
    [Fact]
    public void A_cross_stops_each_road_by_the_other_roads_half_width()
    {
        var roads = new[]
        {
            new RoadLine(0, 10, 20, 10, 6f, "a"),
            new RoadLine(10, 0, 10, 20, 6f, "a"),
        };

        IntersectionLayout.Plan(roads, null, out var slices, out var asphalt, out _);

        Assert.Equal(4, slices.Count);
        AssertSlice(slices, 0, 0f, 9f);
        AssertSlice(slices, 0, 11f, 20f);
        AssertSlice(slices, 1, 0f, 9f);
        AssertSlice(slices, 1, 11f, 20f);
        Assert.Equal(4, asphalt.Count);
    }

    [Fact]
    public void A_tee_leaves_the_through_road_whole()
    {
        var roads = new[]
        {
            new RoadLine(0, 10, 20, 10, 6f, "a"),
            new RoadLine(10, 10, 10, 20, 6f, "a"),
        };

        IntersectionLayout.Plan(roads, null, out var slices, out var asphalt, out _);

        AssertSlice(slices, 0, 0f, 20f);
        AssertSlice(slices, 1, 1f, 10f);
        Assert.Single(asphalt);
        Assert.Equal(1, asphalt[0].Road);
    }

    [Fact]
    public void Different_designs_meeting_head_on_are_cut()
    {
        var roads = new[]
        {
            new RoadLine(0, 10, 10, 10, 6f, "a"),
            new RoadLine(10, 10, 20, 10, 6f, "b"),
            new RoadLine(10, 10, 10, 20, 6f, "a"),
        };

        IntersectionLayout.Plan(roads, null, out var slices, out _, out _);

        Assert.DoesNotContain(slices, slice => slice.Road == 0 && slice.Along1 > 9.1f);
        Assert.DoesNotContain(slices, slice => slice.Road == 1 && slice.Along0 < 0.9f);
    }

    [Fact]
    public void A_diagonal_cross_is_set_back_farther_than_a_square_one()
    {
        var roads = new[]
        {
            new RoadLine(0, 10, 20, 10, 6f, "a"),
            new RoadLine(0, 0, 20, 20, 6f, "a"),
        };

        IntersectionLayout.Plan(roads, null, out var slices, out _, out _);

        var horizontal = slices.Where(slice => slice.Road == 0).OrderBy(slice => slice.Along0).ToArray();
        Assert.Equal(2, horizontal.Length);
        Assert.InRange(horizontal[0].Along1, 7.5f, 7.7f);
        Assert.InRange(horizontal[1].Along0, 12.3f, 12.5f);
    }

    [Fact]
    public void Sidewalks_turn_the_corner_of_a_cross()
    {
        var roads = new[]
        {
            new RoadLine(0, 10, 20, 10, 6f, "a"),
            new RoadLine(10, 0, 10, 20, 6f, "a"),
        };
        var sidewalks = new[]
        {
            new SidewalkDepth(0.5f, 0.5f),
            new SidewalkDepth(0.5f, 0.5f),
        };

        IntersectionLayout.Plan(roads, sidewalks, out _, out _, out var corners);

        Assert.Equal(4, corners.Count);
        Assert.All(corners, corner => Assert.True(corner.Polygon.Length >= 4));
    }

    [Fact]
    public void The_outer_sidewalk_is_measured_from_the_outside()
    {
        var road = new RoadCrossSection();
        road.Insert(LaneWay.Toward, 0, 3f);
        road.Insert(LaneWay.Toward, 0, RoadLane.Sidewalk);
        road.Insert(LaneWay.Forward, 0, 3f);
        road.Insert(LaneWay.Forward, 0, RoadLane.GrassPatch);

        Assert.Equal(1.5f, road.OuterSidewalkMeters(positivePerp: true));
        Assert.Equal(0f, road.OuterSidewalkMeters(positivePerp: false));
    }

    private static void AssertSlice(List<RoadSlice> slices, int road, float along0, float along1)
    {
        Assert.Contains(slices, slice =>
            slice.Road == road
            && Math.Abs(slice.Along0 - along0) < 0.05f
            && Math.Abs(slice.Along1 - along1) < 0.05f);
    }
}
