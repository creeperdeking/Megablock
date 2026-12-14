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
        var opening = Assert.Single(asphalt, patch => !patch.Apron);
        AssertInside(roads[0], roads[1], opening);
        Assert.All(asphalt, patch => AssertInside(roads[0], roads[1], patch));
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
        var opening = Assert.Single(asphalt, patch => !patch.Apron);
        Assert.Equal(1, opening.Road);
        Assert.All(asphalt, patch => AssertInside(roads[0], roads[1], patch));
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
    public void A_diagonal_cross_stops_square_and_leaves_the_middle_open()
    {
        var roads = new[]
        {
            new RoadLine(0, 10, 20, 10, 6f, "a"),
            new RoadLine(0, 0, 20, 20, 6f, "a"),
        };

        IntersectionLayout.Plan(roads, null, out var slices, out var asphalt, out _);

        var horizontal = slices.Where(slice => slice.Road == 0).OrderBy(slice => slice.Along0).ToArray();
        Assert.Equal(2, horizontal.Length);
        Assert.Equal(horizontal[0].Neg1, horizontal[0].Pos1, 3);
        Assert.Equal(horizontal[1].Neg0, horizontal[1].Pos0, 3);
        Assert.InRange(horizontal[0].Pos1, 7.5f, 7.75f);
        Assert.InRange(horizontal[1].Pos0, 12.2f, 12.55f);
        Assert.Single(asphalt, patch => !patch.Apron);
        AssertInside(roads[0], roads[1], asphalt.Single(patch => !patch.Apron));
        Assert.Contains(asphalt, patch => RoadGeometry.ContainsPoint(patch.Polygon, 10f, 10f));
        Assert.DoesNotContain(slices, slice => InsideSlice(roads[slice.Road], slice, 10f, 10f));
        Assert.True(Covered(roads, slices, asphalt, 9f, 10.7f));
        Assert.False(Covered(roads, slices, asphalt, 13f, 11.4f));
        AssertEndsOnNeighbor(roads, slices);
    }

    [Fact]
    public void Every_straight_and_diagonal_meeting_stays_inside_both_roads()
    {
        var meetings = new[]
        {
            new[]
            {
                new RoadLine(0, 10, 20, 10, 6f, "a"),
                new RoadLine(0, 0, 20, 20, 6f, "a"),
            },
            new[]
            {
                new RoadLine(0, 10, 20, 10, 6f, "a"),
                new RoadLine(0, 20, 20, 0, 6f, "a"),
            },
            new[]
            {
                new RoadLine(10, 0, 10, 20, 6f, "a"),
                new RoadLine(0, 0, 20, 20, 6f, "a"),
            },
            new[]
            {
                new RoadLine(10, 0, 10, 20, 6f, "a"),
                new RoadLine(0, 20, 20, 0, 6f, "a"),
            },
            new[]
            {
                new RoadLine(0, 10, 20, 10, 6f, "a"),
                new RoadLine(10, 10, 20, 20, 6f, "a"),
            },
            new[]
            {
                new RoadLine(0, 10, 10, 10, 6f, "a"),
                new RoadLine(10, 10, 20, 0, 6f, "a"),
            },
            new[]
            {
                new RoadLine(10, 0, 10, 20, 6f, "a"),
                new RoadLine(10, 10, 20, 20, 6f, "a"),
            },
            new[]
            {
                new RoadLine(10, 20, 10, 10, 6f, "a"),
                new RoadLine(0, 0, 10, 10, 6f, "a"),
            },
            new[]
            {
                new RoadLine(0, 10, 20, 10, 6f, "a"),
                new RoadLine(0, 0, 20, 20, 3f, "a"),
            },
            new[]
            {
                new RoadLine(0, 10, 20, 10, 3f, "a"),
                new RoadLine(10, 10, 0, 0, 6f, "a"),
            },
        };

        for (var i = 0; i < meetings.Length; i++)
        {
            var roads = meetings[i];
            IntersectionLayout.Plan(roads, null, out var slices, out var asphalt, out _);
            foreach (var patch in asphalt)
            {
                if (patch.Apron)
                    AssertInOwnRoad(roads[patch.Road], patch, i);
                else
                    AssertInside(roads[0], roads[1], patch, i);
            }

            AssertEndsOnNeighbor(roads, slices, i);
            Assert.True(Covered(roads, slices, asphalt, roads[0].X1, roads[0].Y1) || Covered(roads, slices, asphalt, (roads[0].X1 + roads[1].X0) / 2f, (roads[0].Y1 + roads[1].Y0) / 2f), $"meeting {i} leaves a gap");
        }
    }

    [Fact]
    public void A_straight_to_diagonal_elbow_paves_past_both_square_ends()
    {
        var roads = new[]
        {
            new RoadLine(8, 0, 8, 8, 6f, "a"),
            new RoadLine(8, 8, 16, 16, 6f, "a"),
        };

        IntersectionLayout.Plan(roads, null, out var slices, out var asphalt, out _);
        foreach (var point in new (float X, float Y)[] { (8f, 9f), (8.5f, 8.7f), (7.4f, 8.5f) })
            Assert.True(Covered(roads, slices, asphalt, point.X, point.Y), Describe(roads, slices, asphalt, point.X, point.Y));
        Assert.False(Covered(roads, slices, asphalt, 6f, 10f), Describe(roads, slices, asphalt, 6f, 10f));
    }

    [Fact]
    public void An_elbow_between_a_straight_and_a_diagonal_stays_connected()
    {
        var roads = new[]
        {
            new RoadLine(0, 0, 30, 0, 6f, "a"),
            new RoadLine(10, 0, 10, 8, 6f, "a"),
            new RoadLine(10, 8, 2, 16, 6f, "a"),
        };

        IntersectionLayout.Plan(roads, null, out var slices, out var asphalt, out _);
        var probes = new (float X, float Y)[] { (10f, 7.2f), (10f, 6f), (9.3f, 8.6f), (8.6f, 9.4f), (10f, 8.5f) };
        foreach (var point in probes)
        {
            var covered = Covered(roads, slices, asphalt, point.X, point.Y);
            Assert.True(covered, Describe(roads, slices, asphalt, point.X, point.Y));
        }
    }

    private static bool Covered(RoadLine[] roads, List<RoadSlice> slices, List<RoadPatch> asphalt, float x, float y) =>
        asphalt.Any(patch => RoadGeometry.ContainsPoint(patch.Polygon, x, y))
        || slices.Any(slice => InsideSlice(roads[slice.Road], slice, x, y));

    private static string Describe(RoadLine[] roads, List<RoadSlice> slices, List<RoadPatch> asphalt, float x, float y)
    {
        var sliceText = string.Join(" / ", slices.Select(slice =>
            $"r{slice.Road} {slice.Pos0:0.00}/{slice.Neg0:0.00}->{slice.Pos1:0.00}/{slice.Neg1:0.00}"));
        var poly = string.Join(" | ", asphalt.Select(patch =>
            string.Join(" ", patch.Polygon.Select(p => $"{p.X:0.00},{p.Y:0.00}"))));
        return $"({x:0.00},{y:0.00}) uncovered. slices {sliceText}. openings {poly}";
    }

    [Fact]
    public void A_split_cross_covers_the_junction()
    {
        var roads = new[]
        {
            new RoadLine(1, 1, 8, 8, 6f, "a"),
            new RoadLine(8, 1, 8, 8, 6f, "a"),
            new RoadLine(8, 8, 8, 14, 6f, "a"),
            new RoadLine(8, 8, 14, 14, 6f, "a"),
        };

        IntersectionLayout.Plan(roads, null, out var slices, out var asphalt, out _);
        foreach (var point in new (float X, float Y)[] { (8f, 8f), (8f, 7.2f), (8f, 8.8f), (7.2f, 8f), (7.5f, 7.5f) })
        {
            var covered = asphalt.Any(patch => RoadGeometry.ContainsPoint(patch.Polygon, point.X, point.Y))
                || slices.Any(slice => InsideSlice(roads[slice.Road], slice, point.X, point.Y));
            Assert.True(covered, $"({point.X:0.0},{point.Y:0.0}) uncovered, openings {asphalt.Count}, slices {string.Join(" / ", slices.Select(slice => $"{slice.Road}:{slice.Pos0:0.00}/{slice.Neg0:0.00}-{slice.Pos1:0.00}/{slice.Neg1:0.00}"))} polys {string.Join(" | ", asphalt.Select(patch => string.Join(" ", patch.Polygon.Select(p => $"{p.X:0.00},{p.Y:0.00}"))))}");
        }
    }

    [Fact]
    public void A_diagonal_sidewalk_turns_the_corner_without_filling_the_wedge()
    {
        var roads = new[]
        {
            new RoadLine(0, 10, 20, 10, 6f, "a"),
            new RoadLine(0, 0, 20, 20, 6f, "a"),
        };
        var sidewalks = new[]
        {
            new SidewalkDepth(0.5f, 0.5f),
            new SidewalkDepth(0.5f, 0.5f),
        };

        IntersectionLayout.Plan(roads, sidewalks, out var slices, out var asphalt, out var corners);

        Assert.All(corners, corner =>
        {
            Assert.False(RoadGeometry.ContainsPoint(corner.Polygon, 10f, 10f));
            Assert.False(RoadGeometry.ContainsPoint(corner.Polygon, 13f, 11.4f));
            Assert.False(RoadGeometry.ContainsPoint(corner.Polygon, 7f, 8.6f));
            Assert.True(Area(corner.Polygon) < 1.5f);
        });
        Assert.All(slices, slice =>
        {
            Assert.Equal(slice.Pos0, slice.Neg0, 2);
            Assert.Equal(slice.Pos1, slice.Neg1, 2);
        });
        Assert.Contains(asphalt, patch => RoadGeometry.ContainsPoint(patch.Polygon, 10f, 10f));
        Assert.All(asphalt, patch => Assert.False(RoadGeometry.ContainsPoint(patch.Polygon, 13f, 11.4f)));

        var elbow = new[]
        {
            new RoadLine(0, 0, 10, 10, 6f, "a"),
            new RoadLine(10, 10, 10, 0, 6f, "a"),
        };
        IntersectionLayout.Plan(elbow, sidewalks, out var elbowSlices, out var elbowAsphalt, out var elbowCorners);
        Assert.True(Covered(elbow, elbowSlices, elbowAsphalt, 10f, 9.2f));
        Assert.True(Covered(elbow, elbowSlices, elbowAsphalt, 9.3f, 9.3f));
        Assert.True(Covered(elbow, elbowSlices, elbowAsphalt, 10.3f, 10.3f), Describe(elbow, elbowSlices, elbowAsphalt, 10.3f, 10.3f));
        Assert.All(elbowCorners, corner =>
        {
            Assert.False(RoadGeometry.ContainsPoint(corner.Polygon, 10f, 10f));
            Assert.True(Area(corner.Polygon) < 1.5f);
        });
        Assert.All(elbowAsphalt, patch => AssertInside(elbow[0], elbow[1], patch));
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

    private static bool InsideSlice(RoadLine road, RoadSlice slice, float x, float y)
    {
        var half = road.HalfWidthCells;
        var polygon = new[]
        {
            At(road, slice.Pos0, half),
            At(road, slice.Pos1, half),
            At(road, slice.Neg1, -half),
            At(road, slice.Neg0, -half),
        };
        return RoadGeometry.ContainsPoint(polygon, x, y);
    }

    [Fact]
    public void A_fork_of_a_straight_road_and_two_diagonals_stays_square_and_open()
    {
        var roads = new[]
        {
            new RoadLine(20, 20, 20, 40, 6f, "a"),
            new RoadLine(20, 20, 0, 0, 6f, "a"),
            new RoadLine(20, 20, 40, 0, 6f, "a"),
        };

        IntersectionLayout.Plan(roads, null, out var slices, out var asphalt, out var corners);

        Assert.DoesNotContain(slices, slice => slice.IsShoulder);
        var full = slices.Where(slice => !slice.IsShoulder).ToList();
        Assert.Equal(3, full.Count);
        foreach (var slice in full)
        {
            Assert.Equal(slice.Pos0, slice.Neg0, 2);
            Assert.Equal(slice.Pos1, slice.Neg1, 2);
            Assert.True(slice.Pos0 > 0.2f, Describe(roads, slices, asphalt, 20f, 20f));
            var approach = slice.Pos0 * 0.5f;
            var point = At(roads[slice.Road], approach, 0f);
            Assert.True(Covered(roads, slices, asphalt, point.X, point.Y), Describe(roads, slices, asphalt, point.X, point.Y));
            Assert.False(InsideSlice(roads[slice.Road], slice, point.X, point.Y), Describe(roads, slices, asphalt, point.X, point.Y));
        }

        Assert.Contains(asphalt, patch => patch.Cover && RoadGeometry.ContainsPoint(patch.Polygon, 20f, 20f));
        foreach (var slice in slices)
        {
            if (!slice.IsShoulder)
                continue;
            foreach (var point in new[]
            {
                At(roads[slice.Road], slice.Along0, slice.NearAcross),
                At(roads[slice.Road], slice.Along1, slice.NearAcross),
                At(roads[slice.Road], slice.Along1, slice.FarAcross),
            })
            {
                var offset = MathF.Abs(Offset(roads[slice.Road], point.X, point.Y));
                Assert.True(offset <= roads[slice.Road].HalfWidthCells + 0.08f, Describe(roads, slices, asphalt, point.X, point.Y));
            }
        }

        Assert.False(Covered(roads, slices, asphalt, 20f, 18f), Describe(roads, slices, asphalt, 20f, 18f));
        Assert.All(corners, corner => Assert.False(RoadGeometry.ContainsPoint(corner.Polygon, 20f, 18f)));
        foreach (var patch in asphalt)
        {
            if (patch.Apron)
                AssertInOwnRoad(roads[patch.Road], patch);
        }
    }

    private static void AssertInside(RoadLine a, RoadLine b, RoadPatch patch, int meeting = -1)
    {
        Assert.True(patch.Polygon.Length >= 3, $"meeting {meeting} opening is empty");
        foreach (var point in patch.Polygon)
        {
            var oa = MathF.Abs(Offset(a, point.X, point.Y));
            var ob = MathF.Abs(Offset(b, point.X, point.Y));
            Assert.True(oa <= a.HalfWidthCells + 0.08f, $"meeting {meeting} point {point.X:0.00},{point.Y:0.00} is {oa:0.00} from road A");
            Assert.True(ob <= b.HalfWidthCells + 0.08f, $"meeting {meeting} point {point.X:0.00},{point.Y:0.00} is {ob:0.00} from road B");
        }
    }

    private static void AssertInOwnRoad(RoadLine road, RoadPatch patch, int meeting = -1)
    {
        foreach (var point in patch.Polygon)
        {
            var offset = MathF.Abs(Offset(road, point.X, point.Y));
            Assert.True(offset <= road.HalfWidthCells + 0.08f, $"meeting {meeting} apron {point.X:0.00},{point.Y:0.00} is {offset:0.00} from its road");
        }
    }

    private static void AssertEndsOnNeighbor(RoadLine[] roads, List<RoadSlice> slices, int meeting = -1)
    {
        foreach (var slice in slices)
        {
            var road = roads[slice.Road];
            var other = roads[slice.Road == 0 ? 1 : 0];
            var length = Length(road);
            if (slice.Pos0 > 0.2f || slice.Neg0 > 0.2f)
                AssertEnd(road, other, slice.Pos0, slice.Neg0, meeting);
            if (slice.Pos1 < length - 0.2f || slice.Neg1 < length - 0.2f)
                AssertEnd(road, other, slice.Pos1, slice.Neg1, meeting);
        }
    }

    private static void AssertEnd(RoadLine road, RoadLine other, float pos, float neg, int meeting)
    {
        if (Math.Abs(pos - neg) >= 0.05f)
        {
            AssertOnCurb(road, other, pos, neg, meeting);
            return;
        }

        var half = road.HalfWidthCells;
        var offsets = new[] { (pos, half), (neg, -half) }
            .Select(end => MathF.Abs(Offset(other, At(road, end.Item1, end.Item2).X, At(road, end.Item1, end.Item2).Y)))
            .ToArray();
        Assert.True(offsets.Min() >= other.HalfWidthCells - 0.15f, $"meeting {meeting} square end enters the other road ({offsets.Min():0.00})");
        Assert.True(offsets.Min() <= other.HalfWidthCells + 0.2f, $"meeting {meeting} square end misses the other curb ({offsets.Min():0.00})");
    }

    private static void AssertOnCurb(RoadLine road, RoadLine other, float pos, float neg, int meeting = -1)
    {
        var half = road.HalfWidthCells;
        foreach (var (along, side) in new[] { (pos, half), (neg, -half) })
        {
            var point = At(road, along, side);
            var offset = MathF.Abs(Offset(other, point.X, point.Y));
            Assert.True(
                offset >= other.HalfWidthCells - 0.12f && offset <= other.HalfWidthCells + 0.05f,
                $"meeting {meeting} end {point.X:0.00},{point.Y:0.00} offset {offset:0.00}, curb {other.HalfWidthCells:0.00}, along {along:0.00}");
        }
    }

    private static float Area((float X, float Y)[] polygon)
    {
        var area = 0f;
        for (var i = 0; i < polygon.Length; i++)
        {
            var p = polygon[i];
            var q = polygon[(i + 1) % polygon.Length];
            area += p.X * q.Y - q.X * p.Y;
        }

        return MathF.Abs(area) * 0.5f;
    }

    private static float Length(RoadLine road)
    {
        var dx = road.X1 - road.X0;
        var dy = road.Y1 - road.Y0;
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    private static float Offset(RoadLine road, float x, float y)
    {
        var dx = road.X1 - road.X0;
        var dy = road.Y1 - road.Y0;
        var length = MathF.Sqrt(dx * dx + dy * dy);
        return (x - road.X0) * (-dy / length) + (y - road.Y0) * (dx / length);
    }

    private static (float X, float Y) At(RoadLine road, float along, float side)
    {
        var dx = road.X1 - road.X0;
        var dy = road.Y1 - road.Y0;
        var length = MathF.Sqrt(dx * dx + dy * dy);
        return (road.X0 + dx / length * along + -dy / length * side, road.Y0 + dy / length * along + dx / length * side);
    }

    private static void AssertSlice(List<RoadSlice> slices, int road, float along0, float along1)
    {
        Assert.Contains(slices, slice =>
            slice.Road == road
            && Math.Abs(slice.Along0 - along0) < 0.05f
            && Math.Abs(slice.Along1 - along1) < 0.05f);
    }
}
