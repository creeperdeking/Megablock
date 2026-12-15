using Xunit;

namespace Megablock.Tests;

public class RoadCrossSectionTests
{
    [Fact]
    public void Lanes_on_the_left_of_the_divider_come_toward_you()
    {
        var road = new RoadCrossSection();
        Assert.True(road.Insert(LaneWay.Toward, 0, 3f));
        Assert.True(road.Insert(LaneWay.Toward, 0, 3f));
        Assert.True(road.Insert(LaneWay.Forward, 0, 3f));
        Assert.True(road.Insert(LaneWay.Forward, 1, 3f));

        Assert.Equal(2, road.Divider);
        Assert.Equal(4, road.Count);
        Assert.Equal(12f, road.TotalMeters);
        Assert.Equal(LaneWay.Toward, road.Way(0));
        Assert.Equal(LaneWay.Toward, road.Way(1));
        Assert.Equal(LaneWay.Forward, road.Way(2));
        Assert.Equal(LaneWay.Forward, road.Way(3));

        Assert.True(road.Remove(1));
        Assert.Equal(1, road.Divider);
        Assert.Equal(LaneWay.Toward, road.Way(0));
        Assert.Equal(LaneWay.Forward, road.Way(1));

        Assert.True(road.Remove(1));
        Assert.Equal(1, road.Divider);
        Assert.Equal(LaneWay.Toward, road.Way(0));
        Assert.False(road.Remove(4));
        Assert.False(road.Insert(LaneWay.Forward, 0, 0f));
    }

    [Fact]
    public void A_new_road_editor_starts_as_one_lane_each_way()
    {
        var road = RoadCrossSection.TwoWay();
        Assert.Equal(1, road.Divider);
        Assert.Equal(EditorConstants.LaneThicknessMeters, road.Widths[0]);
        Assert.Equal(EditorConstants.LaneThicknessMeters, road.Widths[1]);
        Assert.Equal(LaneWay.Toward, road.Way(0));
        Assert.Equal(LaneWay.Forward, road.Way(1));
    }

    [Fact]
    public void Max_speed_sets_the_lane_width_and_90_plus_is_three_and_a_half_meters()
    {
        Assert.Equal(new[] { "30 km/h", "50 km/h", "70 km/h", "90+ km/h" }, LaneSpeed.Choices.Select(choice => choice.Label));
        Assert.Equal(2.5f, LaneSpeed.Choices[0].WidthMeters);
        Assert.Equal(3f, LaneSpeed.Choices[1].WidthMeters);
        Assert.Equal(3.2f, LaneSpeed.Choices[2].WidthMeters);
        Assert.Equal(3.25f, LaneSpeed.Choices[3].WidthMeters);
        Assert.Equal(3.5f, LaneSpeed.Choices[3].OuterMeters);
        Assert.Equal(EditorConstants.LaneThicknessMeters, LaneSpeed.Choices[LaneSpeed.DefaultIndex].WidthMeters);
    }

    [Fact]
    public void A_highway_shoulder_is_paved_plus_grass_and_the_median_is_wider()
    {
        Assert.Equal(2f, RoadLane.Shoulder.PavedMeters);
        Assert.Equal(1f, RoadLane.Shoulder.GrassMeters);
        Assert.Equal(3f, RoadLane.Shoulder.WidthMeters);
        Assert.Equal(6f, RoadLane.Median.WidthMeters);
        Assert.True(RoadLane.Median.WidthMeters > RoadLane.Shoulder.WidthMeters);
        Assert.True(RoadLane.Median.WidthMeters > LaneSpeed.Choices.Max(choice => choice.OuterMeters));

        var road = new RoadCrossSection();
        Assert.True(road.Insert(LaneWay.Toward, 0, RoadLane.Shoulder));
        Assert.True(road.Insert(LaneWay.Forward, 0, RoadLane.Median));
        Assert.Equal(LaneKind.Shoulder, road.Lanes[0].Kind);
        Assert.Equal(LaneKind.Median, road.Lanes[1].Kind);
        Assert.Equal(9f, road.TotalMeters);
    }

    [Fact]
    public void Arrows_belong_on_a_one_way_road_only()
    {
        var both = RoadCrossSection.TwoWay();
        Assert.False(both.IsOneWay);

        var oneWay = new RoadCrossSection();
        Assert.True(oneWay.Insert(LaneWay.Forward, 0, 3f));
        Assert.True(oneWay.Insert(LaneWay.Forward, 1, 3f));
        Assert.True(oneWay.IsOneWay);

        Assert.True(oneWay.Insert(LaneWay.Toward, 0, RoadLane.Shoulder));
        Assert.True(oneWay.IsOneWay);
        Assert.True(oneWay.Insert(LaneWay.Toward, 1, 3f));
        Assert.False(oneWay.IsOneWay);
    }

    [Fact]
    public void Max_speed_resizes_travel_lanes_already_on_the_road()
    {
        var road = RoadCrossSection.TwoWay();
        Assert.True(road.Insert(LaneWay.Forward, 1, RoadLane.Shoulder));
        Assert.True(road.Insert(LaneWay.Forward, 2, RoadLane.Median));
        road.SetTravelWidth(3.5f);
        Assert.Equal(3.5f, road.Lanes[0].WidthMeters);
        Assert.Equal(RoadLane.Median, road.Lanes[1]);
        Assert.Equal(3.5f, road.Lanes[2].WidthMeters);
        Assert.Equal(RoadLane.Shoulder, road.Lanes[3]);
    }

    [Fact]
    public void At_90_the_lane_farthest_from_the_divider_is_wider()
    {
        var fast = LaneSpeed.Choices.Single(choice => choice.Label == "90+ km/h");
        var road = new RoadCrossSection();
        Assert.True(road.Insert(LaneWay.Toward, 0, 3f));
        Assert.True(road.Insert(LaneWay.Toward, 1, 3f));
        Assert.True(road.Insert(LaneWay.Toward, 0, RoadLane.Shoulder));
        Assert.True(road.Insert(LaneWay.Forward, 0, 3f));
        Assert.True(road.Insert(LaneWay.Forward, 1, 3f));
        road.ApplyTravelWidths(fast.WidthMeters, fast.OuterMeters);

        Assert.Equal(RoadLane.Shoulder, road.Lanes[0]);
        Assert.Equal(3.5f, road.Lanes[1].WidthMeters);
        Assert.Equal(3.25f, road.Lanes[2].WidthMeters);
        Assert.Equal(3.25f, road.Lanes[3].WidthMeters);
        Assert.Equal(3.5f, road.Lanes[4].WidthMeters);
    }

    [Fact]
    public void A_new_shoulder_lands_on_the_outer_edge()
    {
        var road = new RoadCrossSection();
        Assert.True(road.Insert(LaneWay.Toward, 0, 3f));
        Assert.True(road.Insert(LaneWay.Forward, 0, 3f));
        Assert.Equal(0, road.FarthestSlot(LaneWay.Toward));
        Assert.Equal(1, road.FarthestSlot(LaneWay.Forward));

        Assert.True(road.Insert(LaneWay.Toward, road.FarthestSlot(LaneWay.Toward), RoadLane.Shoulder));
        Assert.Equal(LaneKind.Shoulder, road.Lanes[0].Kind);
        Assert.True(road.Insert(LaneWay.Forward, road.FarthestSlot(LaneWay.Forward), RoadLane.Shoulder));
        Assert.Equal(LaneKind.Shoulder, road.Lanes[^1].Kind);
        Assert.Equal(LaneKind.Travel, road.Lanes[1].Kind);
        Assert.Equal(LaneKind.Travel, road.Lanes[2].Kind);
    }

    [Fact]
    public void A_lane_can_be_reordered_or_moved_across_the_divider()
    {
        var road = new RoadCrossSection();
        Assert.True(road.Insert(LaneWay.Toward, 0, 3f));
        Assert.True(road.Insert(LaneWay.Toward, 1, 3.5f));
        Assert.True(road.Move(1, LaneWay.Toward, 0));
        Assert.Equal(3.5f, road.Lanes[0].WidthMeters);
        Assert.Equal(3f, road.Lanes[1].WidthMeters);
        Assert.Equal(LaneWay.Toward, road.Way(0));

        Assert.True(road.Insert(LaneWay.Toward, 0, RoadLane.Shoulder));
        Assert.Equal(LaneKind.Shoulder, road.Lanes[0].Kind);
        Assert.True(road.Move(0, LaneWay.Forward, 1));
        Assert.Equal(2, road.Divider);
        Assert.Equal(LaneKind.Shoulder, road.Lanes[^1].Kind);
        Assert.Equal(LaneWay.Forward, road.Way(road.Count - 1));
        Assert.False(road.Move(road.Count - 1, LaneWay.Forward, 1));
    }

    [Fact]
    public void Railroad_walkway_bike_and_transit_lanes_have_their_own_widths()
    {
        Assert.Equal(4f, RoadLane.Railroad.WidthMeters);
        Assert.Equal(2.5f, RoadLane.Walkway.WidthMeters);
        Assert.Equal(1.5f, RoadLane.Sidewalk.WidthMeters);
        Assert.Equal(1.75f, RoadLane.Bike.WidthMeters);
        Assert.Equal(3.5f, RoadLane.Transit.WidthMeters);
        Assert.Equal(LaneKind.Rail, RoadLane.Railroad.Kind);
        Assert.Equal(LaneKind.Walk, RoadLane.Walkway.Kind);
        Assert.Equal(LaneKind.Sidewalk, RoadLane.Sidewalk.Kind);
        Assert.Equal(LaneKind.Bike, RoadLane.Bike.Kind);
        Assert.Equal(LaneKind.Transit, RoadLane.Transit.Kind);
        Assert.Equal(2.5f, RoadLane.Parking.WidthMeters);
        Assert.Equal(LaneKind.Parking, RoadLane.Parking.Kind);
    }

    [Fact]
    public void Dirt_and_gravel_roads_sit_with_the_lanes_and_keep_their_width()
    {
        Assert.Equal(4f, RoadLane.Dirt.WidthMeters);
        Assert.Equal(3.5f, RoadLane.Gravel.WidthMeters);

        var road = new RoadCrossSection();
        Assert.True(road.Insert(LaneWay.Toward, 0, 3f));
        Assert.True(road.Insert(LaneWay.Toward, 0, RoadLane.Dirt));
        Assert.True(road.Insert(LaneWay.Forward, 0, RoadLane.Gravel));
        Assert.Equal(LaneKind.Dirt, road.Lanes[0].Kind);
        Assert.Equal(LaneKind.Travel, road.Lanes[1].Kind);
        Assert.Equal(LaneKind.Gravel, road.Lanes[2].Kind);
        Assert.Equal(LaneSection.TowardInner, road.SectionOf(0));
        Assert.Equal(LaneSection.ForwardInner, road.SectionOf(2));

        road.ApplyTravelWidths(2.5f, 2.5f);
        Assert.Equal(4f, road.Lanes[0].WidthMeters);
        Assert.Equal(2.5f, road.Lanes[1].WidthMeters);
        Assert.Equal(3.5f, road.Lanes[2].WidthMeters);
    }

    [Fact]
    public void A_grass_patch_sits_on_the_side_and_is_three_meters_deep()
    {
        Assert.Equal(0f, RoadLane.GrassPatch.PavedMeters);
        Assert.Equal(3f, RoadLane.GrassPatch.GrassMeters);
        Assert.Equal(3f, RoadLane.GrassPatch.WidthMeters);

        var road = new RoadCrossSection();
        Assert.True(road.Insert(LaneWay.Toward, 0, 3f));
        Assert.True(road.Insert(LaneWay.Toward, 0, RoadLane.GrassPatch));
        Assert.True(road.Insert(LaneWay.Forward, 0, RoadLane.GrassPatch));
        Assert.Equal(LaneKind.Grass, road.Lanes[0].Kind);
        Assert.Equal(LaneKind.Travel, road.Lanes[1].Kind);
        Assert.Equal(LaneKind.Grass, road.Lanes[^1].Kind);
        Assert.Equal(LaneSection.TowardOuter, road.SectionOf(0));
        Assert.Equal(LaneSection.ForwardOuter, road.SectionOf(road.Count - 1));

        road.ApplyTravelWidths(3.25f, 3.5f);
        Assert.Equal(3f, road.Lanes[0].WidthMeters);
        Assert.Equal(3f, road.Lanes[^1].WidthMeters);
    }

    [Fact]
    public void A_forested_grass_patch_keeps_its_trees_and_repeats_every_eight_meters()
    {
        var road = new RoadCrossSection();
        Assert.True(road.Insert(LaneWay.Toward, 0, 3f));
        Assert.True(road.Insert(LaneWay.Forward, 0, 3f));
        Assert.True(road.Insert(LaneWay.Toward, 0, RoadLane.GrassPatch));
        Assert.False(road.Lanes[0].Forested);
        Assert.Equal(6f, RoadPattern.TileMeters(road));

        Assert.True(road.SetForested(0, true));
        Assert.False(road.SetForested(1, true));
        Assert.True(road.Lanes[0].Forested);
        Assert.Equal(LaneKind.Travel, road.Lanes[1].Kind);
        Assert.Equal(24f, RoadPattern.TileMeters(road));

        Assert.True(road.SetForested(0, false));
        Assert.False(road.Lanes[0].Forested);
        Assert.Equal(6f, RoadPattern.TileMeters(road));
    }

    [Fact]
    public void A_sidewalk_width_steps_from_one_to_three_meters()
    {
        var road = new RoadCrossSection();
        Assert.True(road.Insert(LaneWay.Toward, 0, 3f));
        Assert.True(road.Insert(LaneWay.Toward, 0, RoadLane.Sidewalk));
        Assert.Equal(1.5f, road.Lanes[0].WidthMeters);

        Assert.True(road.SetSidewalkWidth(0, 2.2f));
        Assert.Equal(2f, road.Lanes[0].WidthMeters);
        Assert.True(road.SetSidewalkWidth(0, 0.2f));
        Assert.Equal(1f, road.Lanes[0].WidthMeters);
        Assert.True(road.SetSidewalkWidth(0, 3.4f));
        Assert.Equal(3f, road.Lanes[0].WidthMeters);
        Assert.False(road.SetSidewalkWidth(0, 3f));
        Assert.False(road.SetSidewalkWidth(1, 2f));

        road.ApplyTravelWidths(3.25f, 3.5f);
        Assert.Equal(3f, road.Lanes[0].WidthMeters);
        Assert.Equal(3.5f, road.Lanes[1].WidthMeters);
    }

    [Fact]
    public void A_noise_barrier_stays_on_the_outer_edge()
    {
        var road = new RoadCrossSection();
        Assert.True(road.Insert(LaneWay.Toward, 0, 3f));
        Assert.True(road.Insert(LaneWay.Toward, 1, RoadLane.Barrier));
        Assert.Equal(LaneKind.Barrier, road.Lanes[0].Kind);
        Assert.Equal(0.5f, road.Lanes[0].WidthMeters);

        Assert.True(road.Insert(LaneWay.Toward, 0, RoadLane.Shoulder));
        Assert.Equal(LaneKind.Barrier, road.Lanes[0].Kind);
        Assert.Equal(LaneKind.Shoulder, road.Lanes[1].Kind);
        Assert.False(road.Insert(LaneWay.Toward, 0, RoadLane.Barrier));

        Assert.True(road.Insert(LaneWay.Forward, 0, RoadLane.Barrier));
        Assert.Equal(LaneKind.Barrier, road.Lanes[^1].Kind);
        Assert.False(road.Move(0, LaneWay.Forward, road.FarthestSlot(LaneWay.Forward)));
        Assert.Equal(LaneKind.Barrier, road.Lanes[0].Kind);
    }

    [Fact]
    public void A_tramway_can_be_its_own_lane_or_share_a_road_or_transit_lane()
    {
        var road = new RoadCrossSection();
        Assert.True(road.Insert(LaneWay.Toward, 0, 3f));
        Assert.True(road.Insert(LaneWay.Forward, 0, RoadLane.Transit));
        Assert.True(road.Insert(LaneWay.Forward, 1, RoadLane.Shoulder));

        Assert.True(road.TryMixTram(0));
        Assert.Equal(LaneKind.Travel, road.Lanes[0].Kind);
        Assert.True(road.Lanes[0].Tram);
        Assert.Equal(3f, road.Lanes[0].WidthMeters);

        Assert.True(road.TryMixTram(1));
        Assert.Equal(LaneKind.Transit, road.Lanes[1].Kind);
        Assert.True(road.Lanes[1].Tram);
        Assert.Equal(3.5f, road.Lanes[1].WidthMeters);

        Assert.False(road.TryMixTram(2));
        Assert.False(road.Lanes[2].Tram);
        Assert.False(road.TryMixTram(0));

        Assert.True(road.Insert(LaneWay.Toward, 0, RoadLane.Tramway));
        Assert.Equal(LaneKind.Tram, road.Lanes[0].Kind);
        Assert.Equal(3.5f, road.Lanes[0].WidthMeters);

        road.ApplyTravelWidths(3.25f, 3.5f);
        Assert.True(road.Lanes[1].Tram);
        Assert.Equal(LaneKind.Travel, road.Lanes[1].Kind);
    }

    [Fact]
    public void A_road_picture_repeats_on_a_whole_number_of_markings()
    {
        var road = new RoadCrossSection();
        road.Insert(LaneWay.Toward, 0, 3f);
        road.Insert(LaneWay.Forward, 0, 3f);
        Assert.Equal(6f, RoadPattern.TileMeters(road));

        road.Insert(LaneWay.Toward, 0, RoadLane.Parking);
        Assert.Equal(30f, RoadPattern.TileMeters(road));

        var oneWay = new RoadCrossSection();
        oneWay.Insert(LaneWay.Forward, 0, 3f);
        Assert.Equal(60f, RoadPattern.TileMeters(oneWay));
    }

    [Fact]
    public void Joined_roads_keep_the_design_they_were_drawn_with()
    {
        var left = new RoadLine(0, 0, 4, 0, 8f, "abc");
        var right = new RoadLine(4, 0, 9, 0, 8f, "abc");
        var joined = RoadGeometry.Coalesce(new[] { left, right });
        var line = Assert.Single(joined);
        Assert.Equal("abc", line.DesignId);
        Assert.Equal(9, line.X1);

        var other = new RoadLine(4, 0, 9, 0, 8f, "def");
        var separate = RoadGeometry.Coalesce(new[] { left, other });
        Assert.Equal(2, separate.Length);
        Assert.Contains(separate, road => road.DesignId == "abc");
        Assert.Contains(separate, road => road.DesignId == "def");
    }
}
