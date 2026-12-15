using Xunit;

namespace Megablock.Tests;

public class DocumentTests
{
    private static List<RoadLine> Drawn(BlockTemplate block) =>
        block.Roads.Where(road => !RoadGeometry.IsBorder(road, block.Width, block.Height)).ToList();

    private static double JobsIn(TemplateStats stats, BuildingUse use) => use switch
    {
        BuildingUse.Office => stats.OfficeJobs,
        BuildingUse.Commercial => stats.CommercialJobs,
        BuildingUse.Industrial => stats.IndustrialJobs,
        BuildingUse.Services => stats.ServicesJobs,
        _ => 0,
    };

    private static double RingCapacity(int width, int height) =>
        2d * (width + height) * 2d * SimConstants.RoadVehiclesPerHourPerCell;

    [Fact]
    public void Map_cursor_counts_blocks_from_the_center_and_reads_altitude()
    {
        var block = SimConstants.BlockCells;
        var width = block * 4;
        var height = block * 4;
        Assert.True(MapCursor.TryBlock(width / 2, height / 2, width, height, out var centerX, out var centerY));
        Assert.Equal(0, centerX);
        Assert.Equal(0, centerY);
        Assert.True(MapCursor.TryBlock(0, 0, width, height, out var cornerX, out var cornerY));
        Assert.Equal(-2, cornerX);
        Assert.Equal(-2, cornerY);
        Assert.True(MapCursor.TryBlock(width - 1, height - 1, width, height, out var farX, out var farY));
        Assert.Equal(1, farX);
        Assert.Equal(1, farY);

        var grid = new HalfBlockAltitudes(block, 2, 2, [0f, 10f, 0f, 40f]);
        Assert.Equal("0 m · -2, -2", MapCursor.Describe(0, 0, width, height, grid));

        var map = SimConstants.DefaultCitySize;
        var blocks = SimConstants.MapBlocks;
        (float X, float Y)[] through = [(2.2f / blocks, 1.2f / blocks), (2.8f / blocks, 3.5f / blocks)];
        (float X, float Y)[] other = [(2.1f / blocks, 1.1f / blocks), (2.6f / blocks, 1.4f / blocks)];
        RiverCourse.Use(new RiverGraph(
            [
                new RiverNode(through[0].X, through[0].Y),
                new RiverNode(through[1].X, through[1].Y),
                new RiverNode(other[0].X, other[0].Y),
                new RiverNode(other[1].X, other[1].Y),
            ],
            [
                new RiverEdge(0, 1, 8500f, through),
                new RiverEdge(2, 3, 2500f, other),
            ]));
        var inside = 2 * SimConstants.BlockCells + 10;
        var down = SimConstants.BlockCells + 10;
        Assert.Equal("—", MapCursor.Describe(-1, down, map, map, null));
        Assert.Contains("River flow 8.5 m³/s", MapCursor.Describe(inside, SimConstants.BlockCells * 3 + 10, map, map, null));
        Assert.Contains("2 rivers, 11.0 m³/s", MapCursor.Describe(inside, down, map, map, null));
        Assert.DoesNotContain("m³/s", MapCursor.Describe(10, 10, map, map, null));
        RiverCourse.Use(RiverGraph.Empty);
        Assert.True(grid.TrySample(block * 0.5f, block * 0.5f, out var middle));
        Assert.Equal(12.5f, middle, 3);
    }

    [Fact]
    public void Shared_infrastructure_is_drawn_apart_and_returns_to_the_centerline()
    {
        const float pitch = 10f;
        var railway = new InfrastructureLink(InfrastructureKind.Railway, 0, 0, 0, 1000);
        var highway = new InfrastructureLink(InfrastructureKind.Highway, 0, 0, 0, 1000);
        var links = new[] { railway, highway };
        var rail = InfrastructureOffset.Stroke(railway, links, pitch, 20f);
        var road = InfrastructureOffset.Stroke(highway, links, pitch, 20f);

        Assert.Equal(0f, rail[0].X, 2);
        Assert.Equal(0f, rail[0].Y, 2);
        Assert.Equal(0f, rail[^1].X, 2);
        Assert.Equal(1000f, rail[^1].Y, 2);
        Assert.Equal(0f, road[0].X, 2);
        Assert.Equal(0f, road[^1].X, 2);

        var railSide = Side(rail, 500f);
        var roadSide = Side(road, 500f);
        Assert.Equal(pitch * 0.5f, Math.Abs(railSide), 2);
        Assert.Equal(pitch * 0.5f, Math.Abs(roadSide), 2);
        Assert.True(railSide * roadSide < 0f);

        // Doubling zoom halves both the world-space separation and the return distance.
        var layout = InfrastructureOffset.Prepare(railway, links);
        var closer = InfrastructureOffset.Stroke(layout, pitch / 2, 10f);
        Assert.Equal(Math.Abs(railSide) / 2, Math.Abs(Side(closer, 500f)), 2);
        Assert.Contains(closer, point => point.Y == 10f && Math.Abs(point.X) == pitch / 4);
        Assert.Equal(rail, InfrastructureOffset.Stroke(layout, pitch, 20f));

        var water = new InfrastructureLink(InfrastructureKind.Aqueduct, 0, 0, 400, 0);
        var alone = InfrastructureOffset.Stroke(water, [water, railway], pitch, 20f);
        Assert.All(alone, point => Assert.Equal(0f, point.Y, 2));

        var longer = new InfrastructureLink(InfrastructureKind.Railway, 0, 0, 0, 1000);
        var upper = new InfrastructureLink(InfrastructureKind.Highway, 0, 400, 0, 1000);
        var paired = new[] { longer, upper };
        var through = InfrastructureOffset.Stroke(longer, paired, pitch, 20f);
        Assert.Equal(0f, Side(through, 200f), 2);
        Assert.Equal(pitch * 0.5f, Math.Abs(Side(through, 700f)), 2);
        Assert.Equal(0f, through[^1].X, 2);

        var first = new InfrastructureLink(InfrastructureKind.Railway, 0, 0, 0, 500);
        var second = new InfrastructureLink(InfrastructureKind.Railway, 0, 500, 0, 1000);
        var across = new InfrastructureLink(InfrastructureKind.Highway, 0, 0, 0, 1000);
        var split = new[] { first, second, across };
        var kept = InfrastructureOffset.Stroke(first, split, pitch, 20f);
        Assert.Equal(pitch * 0.5f, Math.Abs(kept[^1].X), 2);

        var bend = new InfrastructureLink(InfrastructureKind.Highway, 0, 1000, 1000, 1000);
        var rejoined = InfrastructureOffset.Stroke(highway, [railway, highway, bend], pitch, 20f);
        Assert.Equal(0f, rejoined[^1].X, 2);
        Assert.Equal(1000f, rejoined[^1].Y, 2);
    }

    private static float Side(IReadOnlyList<OffsetVertex> stroke, float y)
    {
        var best = stroke[0];
        var bestDistance = Math.Abs(best.Y - y);
        foreach (var point in stroke)
        {
            var distance = Math.Abs(point.Y - y);
            if (distance >= bestDistance)
                continue;
            best = point;
            bestDistance = distance;
        }

        return best.X;
    }

    [Fact]
    public void Choosing_a_saved_zone_arms_it_on_the_block()
    {
        var session = new EditorSession(new CityDocument(SimConstants.BlockCells, SimConstants.BlockCells));
        var design = ZoneDesign.Residential() with { MaxFloors = 3 };
        session.UseBlockZone(new SavedZone("houses", "Houses", design));

        Assert.Equal(PaintTool.Building, session.Tool);
        Assert.Equal("houses", session.PlacingBlockZoneId);
        Assert.Equal(3, session.BuildingFloors);
        Assert.Equal(design.Use, session.BuildingUse);
        Assert.Contains("Houses", session.Status);
    }

    [Fact]
    public void Holding_a_block_on_the_map_does_not_follow_into_the_block_editor()
    {
        var session = new EditorSession(new CityDocument(SimConstants.BlockCells, SimConstants.BlockCells));
        var block = session.CreateTemplate("House", SimConstants.BlockCells);
        session.SetTool(PaintTool.Road);
        session.SetMode(EditorMode.City);
        session.UseStamp(block.Id);
        Assert.Equal(PaintTool.Stamp, session.Tool);

        session.SetMode(EditorMode.Block);
        Assert.Equal(PaintTool.Road, session.Tool);

        session.SetMode(EditorMode.City);
        Assert.Equal(PaintTool.Stamp, session.Tool);
        Assert.Equal(block.Id, session.StampTemplateId);
    }

    [Fact]
    public void New_cities_start_in_1950_and_legacy_saves_keep_their_year()
    {
        var directory = Path.Combine(Path.GetTempPath(), "megablock-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var session = new EditorSession(new CityDocument(8, 8));
            Assert.Equal(1950, session.City.Year);
            session.City.Year += 2;
            ProjectStore.Save(session, directory);
            Assert.Equal(1952, ProjectStore.Load(directory).Session.City.Year);

            File.WriteAllText(Path.Combine(directory, "city.json"), """{"version":1,"width":8,"height":8,"placements":[]}""");
            Assert.Equal(1866, ProjectStore.Load(directory).Session.City.Year);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData(64, false)]
    [InlineData(128, true)]
    [InlineData(192, false)]
    [InlineData(256, true)]
    [InlineData(512, true)]
    [InlineData(1024, false)]
    public void New_blocks_require_a_supported_square_size(int size, bool valid)
    {
        var session = new EditorSession(new CityDocument(8, 8));
        if (!valid)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => session.CreateTemplate("Block", size));
            Assert.Equal(0, session.Library.Count);
            return;
        }

        var block = session.CreateTemplate("Block", size);
        Assert.Equal(size, block.Width);
        Assert.Equal(size, block.Height);
    }

    [Fact]
    public void Residential_floor_area_becomes_population_capacity()
    {
        var library = new TemplateLibrary();
        var block = new BlockTemplate("house", "House", 2, 2);
        block.SetCell(0, 0, Cell.Building(4, BuildingUse.Residential));
        library.Add(block);
        TemplateMath.Recompute(block, library);

        Assert.Equal(36, block.Stats.FloorAreaM2, 3);
        Assert.Equal(36.0 / 30.0, block.Stats.PopulationCapacity, 3);
        Assert.Equal(0, block.Stats.Jobs, 3);
        Assert.Equal(CellKind.Empty, block.Get(1, 0).Kind);
        Assert.Equal(RingCapacity(2, 2), block.Stats.RoadCapacityPerHour, 3);
    }

    [Theory]
    [InlineData(BuildingUse.Office)]
    [InlineData(BuildingUse.Commercial)]
    [InlineData(BuildingUse.Industrial)]
    [InlineData(BuildingUse.Services)]
    public void Employment_and_mixed_uses_split_floor_area(BuildingUse employment)
    {
        var library = new TemplateLibrary();
        var block = new BlockTemplate("uses", "Uses", 2, 1);
        var employmentCell = Cell.Building(4, employment);
        block.SetCell(0, 0, Cell.Unpack(employmentCell.Pack()));
        Assert.Equal(employmentCell, block.Get(0, 0));
        block.SetCell(1, 0, Cell.Building(4, BuildingUse.Mixed));
        library.Add(block);
        TemplateMath.Recompute(block, library);

        Assert.Equal(72, block.Stats.FloorAreaM2, 3);
        Assert.Equal(36.0 / 20.0, block.Stats.Jobs - (36.0 / 40.0), 3);
        Assert.Equal(36.0 / 60.0, block.Stats.PopulationCapacity, 3);
        Assert.Equal(36.0 / 20.0 + 36.0 / 40.0, block.Stats.Jobs, 3);
        Assert.Equal(36.0 / 20.0, JobsIn(block.Stats, employment), 3);
    }

    [Fact]
    public void Stamped_blocks_add_stats_without_copying_cells()
    {
        var session = new EditorSession(new CityDocument(32, 32));
        var child = session.CreateTemplate("Corner", 128);
        session.SetTool(PaintTool.RoadOne);
        Assert.True(session.TryRoadClick(0, 20));
        Assert.True(session.TryRoadClick(8, 20));
        session.SetTool(PaintTool.Building);
        session.BuildingFloors = 4;
        session.BuildingUse = BuildingUse.Residential;
        Assert.True(session.TryFillZone(4f, 22f));
        session.EndStroke();
        Assert.True(child.Stats.PopulationCapacity > 0);

        var parent = session.CreateTemplate("Mega", 512);
        session.UseStamp(child.Id);
        session.TryEdit(parent.Id, out var error);
        Assert.Null(error);
        Assert.True(session.TryStamp(0, 128));
        Assert.Equal(CellKind.Empty, parent.Get(0, 128).Kind);
        Assert.False(session.TryStamp(0, 128));
        Assert.True(parent.Children.Count > 1);
        Assert.Equal(child.Stats.PopulationCapacity * parent.Children.Count, parent.Stats.PopulationCapacity, 3);
        Assert.DoesNotContain(parent.Cells, cell => cell.Kind == CellKind.Building);
    }

    [Fact]
    public void A_zone_fill_covers_one_side_of_a_road()
    {
        var session = new EditorSession(new CityDocument(128, 128));
        var block = new BlockTemplate("zoning", "Zoning", 80, 60);
        session.AdoptLoaded(block, select: true);
        session.SetTool(PaintTool.Building);
        Assert.False(session.TryFillZone(40, 30));

        Assert.True(block.AddRoad(new RoadLine(0, 40, 80, 40, SimConstants.LaneThicknessMeters)));
        session.SetTool(PaintTool.Building);
        Assert.True(session.TryFillZone(24, 30));
        Assert.True(block.ZoneCovers(24, 30));
        Assert.False(block.ZoneCovers(24, 50));
        Assert.True(block.ZoneCovers(24, 10));
        Assert.Equal(CellKind.Empty, block.Get(22, 30).Kind);

        Assert.True(session.TryClearZone(24, 30));
        Assert.False(block.ZoneCovers(24, 30));
        session.SetTool(PaintTool.Empty);
        Assert.True(session.TryErasePoint(24, 40));
        Assert.Empty(Drawn(block));
    }

    [Fact]
    public void A_cell_on_a_road_is_not_zoneable_from_another_road()
    {
        var block = new BlockTemplate("pair", "Pair", 40, 40);
        Assert.True(block.AddRoad(new RoadLine(0, 10, 30, 10, SimConstants.LaneThicknessMeters)));
        Assert.True(block.AddRoad(new RoadLine(0, 18, 30, 18, SimConstants.LaneThicknessMeters)));

        Assert.False(block.IsZoneable(12, 18));
        Assert.False(block.IsZoneable(12, 17));
        Assert.True(block.IsZoneable(12, 16));
        Assert.True(block.IsZoneable(12, 14));
    }

    [Fact]
    public void A_zone_can_start_on_the_road()
    {
        var session = new EditorSession(new CityDocument(128, 128));
        var block = new BlockTemplate("from-road", "From road", 80, 60);
        session.AdoptLoaded(block, select: true);
        Assert.True(block.AddRoad(new RoadLine(0, 20, 80, 20, SimConstants.LaneThicknessMeters)));
        session.SetTool(PaintTool.Building);
        Assert.False(block.IsZoneable(16, 20));
        Assert.True(session.TryFillZone(16, 20));
        Assert.True(block.ZoneCovers(16, 10) ^ block.ZoneCovers(16, 30));
        Assert.Equal(CellKind.Empty, block.Get(16, 18).Kind);

        Assert.True(block.AddRoad(new RoadLine(0, 50, 80, 50, SimConstants.TwoLaneThicknessMeters)));
        session.SetTool(PaintTool.Building);
        Assert.True(session.TryFillZone(16, 40));
        Assert.True(block.ZoneCovers(16, 40));
        Assert.False(block.ZoneCovers(16, 60));
        Assert.Equal(CellKind.Empty, block.Get(16, 48).Kind);
    }

    [Fact]
    public void Erase_clears_a_zone_or_removes_a_whole_road()
    {
        var session = new EditorSession(new CityDocument(128, 128));
        var block = new BlockTemplate("erase", "Erase", 80, 60);
        session.AdoptLoaded(block, select: true);
        Assert.True(block.AddRoad(new RoadLine(0, 30, 40, 30, SimConstants.LaneThicknessMeters)));
        session.SetTool(PaintTool.Building);
        Assert.True(session.TryFillZone(20, 20));
        Assert.True(block.ZoneCovers(20, 20));

        session.SetTool(PaintTool.Empty);
        Assert.True(session.TryErasePoint(20, 20));
        Assert.False(block.ZoneCovers(20, 20));
        Assert.Single(Drawn(block));

        session.SetTool(PaintTool.RoadOne);
        Assert.True(session.TryRoadClick(28, 30));
        Assert.True(session.TryRoadClick(28, 50));
        session.SetTool(PaintTool.Empty);
        Assert.True(session.TryErasePoint(28, 40));
        Assert.DoesNotContain(block.Roads, road => road.X0 == 28 && road.X1 == 28);
        Assert.Contains(block.Roads, road => road.Y0 == 30 && road.Y1 == 30);
    }

    [Fact]
    public void A_zone_cuts_only_the_road_inside_it()
    {
        var road = new RoadLine(0, 0, 10, 0, SimConstants.LaneThicknessMeters);
        var zone = new (float X, float Y)[] { (3f, -2f), (7f, -2f), (7f, 2f), (3f, 2f) };
        var clip = RoadGeometry.Clip(road, zone);

        Assert.DoesNotContain(clip.Kept, piece => piece.X0 == 0 && piece.X1 == 10);
        Assert.Contains(clip.Kept, piece => piece.X0 == 0 && piece.X1 <= 3);
        Assert.Contains(clip.Kept, piece => piece.X1 == 10 && piece.X0 >= 7);
        Assert.NotEmpty(clip.Removed);
        Assert.All(clip.Removed, piece =>
        {
            Assert.True(piece.X0 >= 2);
            Assert.True(piece.X1 <= 8);
        });
    }

    [Fact]
    public void Double_click_removes_a_contiguous_zone_or_a_road_stretch()
    {
        var session = new EditorSession(new CityDocument(128, 128));
        var block = new BlockTemplate("pick", "Pick", 80, 60);
        session.AdoptLoaded(block, select: true);
        Assert.True(block.AddRoad(new RoadLine(0, 30, 80, 30, SimConstants.LaneThicknessMeters)));
        session.SetTool(PaintTool.Building);
        session.BuildingUse = BuildingUse.Residential;
        Assert.True(session.TryFillZone(20, 20));
        Assert.True(block.AddRoad(new RoadLine(0, 8, 80, 8, SimConstants.LaneThicknessMeters)));
        BlockSymmetry.Reflect(block);
        session.SetTool(PaintTool.Building);
        session.BuildingUse = BuildingUse.Office;
        Assert.True(session.TryFillZone(20, 4));

        Assert.True(session.TryRemoveAt(20, 20));
        Assert.False(block.ZoneCovers(20, 20));
        Assert.Equal(BuildingUse.Office, block.FilledZones().Single(zone => zone.Face.Contains(20, 4)).Use);
        Assert.Equal(2, Drawn(block).Count);

        session.SetTool(PaintTool.RoadOne);
        Assert.True(session.TryRoadClick(24, 30));
        Assert.True(session.TryRoadClick(24, 50));
        Assert.True(session.TryRemoveAt(16, 30));
        Assert.DoesNotContain(block.Roads, road => road.Y0 == 30 && road.Y1 == 30 && road.X0 < 24);
        Assert.Contains(block.Roads, road => road.X0 == 24 && road.Y0 == 30 && road.X1 == 80 && road.Y1 == 30);
        Assert.Contains(block.Roads, road => road.X0 == 24 && road.X1 == 24);
    }

    [Fact]
    public void A_road_is_a_line_between_corners_and_its_zone_edge_is_parallel()
    {
        var block = new BlockTemplate("edge", "Edge", 16, 16);
        var road = new RoadLine(2, 2, 12, 12, SimConstants.LaneThicknessMeters);
        Assert.True(block.AddRoad(road));
        Assert.False(block.AddRoad(road));

        var corners = RoadGeometry.Corners(road);
        Assert.Equal(4, corners.Length);
        var width = MathF.Sqrt(MathF.Pow(corners[3].X - corners[0].X, 2) + MathF.Pow(corners[3].Y - corners[0].Y, 2));
        Assert.Equal(road.HalfWidthCells * 2f, width, 3);
        Assert.Equal(SimConstants.LaneThicknessMeters / SimConstants.CellSizeMeters, width, 3);

        Assert.True(RoadGeometry.TryDragBand(block.Roads, 8.5f, 6.5f, 10.5f, 8.5f, out var band));
        var zone = band.Corners();
        var edgeX = zone[1].X - zone[0].X;
        var edgeY = zone[1].Y - zone[0].Y;
        var sideX = zone[3].X - zone[0].X;
        var sideY = zone[3].Y - zone[0].Y;
        var edge = MathF.Sqrt(edgeX * edgeX + edgeY * edgeY);
        var side = MathF.Sqrt(sideX * sideX + sideY * sideY);
        var parallel = MathF.Abs(edgeX + edgeY) / (MathF.Sqrt(2f) * edge);
        var square = MathF.Abs(edgeX * sideX + edgeY * sideY) / (edge * side);
        Assert.True(parallel > 0.99f);
        Assert.True(square < 0.02f);
    }


    [Fact]
    public void Zone_beside_a_straight_road_stays_a_square()
    {
        var block = new BlockTemplate("square", "Square", 12, 8);
        Assert.True(block.AddRoad(new RoadLine(1, 4, 9, 4, SimConstants.LaneThicknessMeters)));
        for (var x = 1; x <= 8; x++)
            block.SetCell(x, 3, Cell.Building(1, BuildingUse.Residential));

        const int ppc = 4;
        var library = new TemplateLibrary();
        library.Add(block);
        var pixels = TemplateImage.Bake(block, library, ppc);
        var imageWidth = 12 * ppc;
        Assert.Equal(CellPalette.Residential, pixels[(3 * ppc) * imageWidth + (3 * ppc)]);
        Assert.Equal(CellPalette.Road, pixels[(4 * ppc - 1) * imageWidth + (4 * ppc - 1)]);
        Assert.Equal(CellPalette.Empty, pixels[(2 * ppc) * imageWidth + (3 * ppc)]);
        Assert.Equal(CellPalette.Road, pixels[(4 * ppc) * imageWidth + (3 * ppc)]);
    }

    [Fact]
    public void Zone_meets_a_diagonal_road_on_a_straight_edge()
    {
        var library = new TemplateLibrary();
        var block = new BlockTemplate("edge", "Edge", 6, 6);
        Assert.True(block.AddRoad(new RoadLine(1, 1, 5, 5, SimConstants.LaneThicknessMeters)));
        for (var i = 2; i <= 4; i++)
            block.SetCell(i, i - 1, Cell.Building(1, BuildingUse.Residential));

        library.Add(block);
        const int ppc = 8;
        var pixels = TemplateImage.Bake(block, library, ppc);
        var width = 6 * ppc;
        Assert.Equal(CellPalette.Road, pixels[(2 * ppc + ppc / 2) * width + (2 * ppc + ppc / 2)]);
        Assert.Equal(CellPalette.Residential, pixels[(2 * ppc) * width + (3 * ppc - 1)]);
        Assert.Equal(CellPalette.Empty, pixels[(3 * ppc - 1) * width + (2 * ppc)]);
    }


    [Fact]
    public void Zone_beside_a_diagonal_road_follows_the_road()
    {
        var session = new EditorSession(new CityDocument(128, 128));
        var block = new BlockTemplate("diagonal", "Diagonal zone", 80, 70);
        session.AdoptLoaded(block, select: true);
        Assert.True(block.AddRoad(new RoadLine(0, 0, 70, 70, SimConstants.LaneThicknessMeters)));
        session.SetTool(PaintTool.Building);
        Assert.True(session.TryFillZone(26.5f, 33.5f));

        Assert.Equal(CellKind.Empty, block.Get(20, 30).Kind);
        Assert.Single(Drawn(block));
        Assert.True(block.ZoneCovers(26.5f, 33.5f));
        Assert.False(block.ZoneCovers(33.5f, 26.5f));
        Assert.False(block.ZoneCovers(60f, 20f));
    }

    [Fact]
    public void Repainting_clears_zones_without_a_straight_path_to_a_road()
    {
        var session = new EditorSession(new CityDocument(128, 128));
        var block = new BlockTemplate("cut", "Cut", 90, 70);
        session.AdoptLoaded(block, select: true);
        session.SetTool(PaintTool.RoadOne);
        Assert.True(session.TryRoadClick(0, 50));
        Assert.True(session.TryRoadClick(20, 50));
        block.SetCell(40, 40, Cell.Building(1, BuildingUse.Residential));
        block.SetCell(45, 35, Cell.Building(1, BuildingUse.Office));
        session.SetTool(PaintTool.Building);
        session.BuildingUse = BuildingUse.Office;
        Assert.True(session.TryFillZone(14, 40));

        Assert.Equal(CellKind.Empty, block.Get(40, 40).Kind);
        Assert.Equal(CellKind.Empty, block.Get(45, 35).Kind);
        Assert.Equal(BuildingUse.Office, block.FilledZones().Single().Use);
        Assert.True(block.ZoneCovers(14, 40));
    }

    [Fact]
    public void Stamping_a_block_into_itself_is_rejected()
    {
        var session = new EditorSession(new CityDocument(32, 32));
        var host = session.CreateTemplate("Host", 512);
        var inner = session.CreateTemplate("Inner", 128);
        session.UseStamp(inner.Id);
        session.TryEdit(host.Id, out _);
        Assert.True(session.TryStamp(0, 128));

        session.TryEdit(inner.Id, out _);
        session.UseStamp(host.Id);
        Assert.False(session.TryStamp(0, 0));
        Assert.Contains("loop", session.Status, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Editing_a_child_updates_the_parent_on_stroke_end()
    {
        var session = new EditorSession(new CityDocument(32, 32));
        var child = session.CreateTemplate("Child", 128);
        var parent = session.CreateTemplate("Parent", 512);
        session.UseStamp(child.Id);
        session.TryEdit(parent.Id, out _);
        Assert.True(session.TryStamp(0, 128));
        var parentRevision = parent.Revision;

        session.TryEdit(child.Id, out _);
        session.SetTool(PaintTool.RoadOne);
        Assert.True(session.TryRoadClick(0, 32));
        Assert.True(session.TryRoadClick(8, 32));
        Assert.Equal(parentRevision, parent.Revision);

        session.EndStroke();
        Assert.True(parent.Revision > parentRevision);
        Assert.Equal(
            child.Stats.RoadCapacityPerHour * parent.Children.Count + RingCapacity(parent.Width, parent.Height),
            parent.Stats.RoadCapacityPerHour,
            3);
    }

    [Fact]
    public void City_placements_sum_template_stats_and_leave_the_lattice_idle()
    {
        var session = new EditorSession(new CityDocument(8, 6));
        var block = new BlockTemplate("row", "Row", 2, 1);
        session.AdoptLoaded(block, select: true);
        TemplateMath.Recompute(block, session.Library);
        session.SetMode(EditorMode.City);
        session.UseStamp(block.Id);
        Assert.True(session.TryStamp(0, 0));
        Assert.True(session.TryStamp(2, 0));

        Assert.Equal(block.Stats.RoadCapacityPerHour * 2, session.City.SumPlacements(session.Library).RoadCapacityPerHour, 3);
        Assert.Equal(9 * 7, session.City.Lattice.Density.Length);
        Assert.Equal(8 * 7, session.City.Lattice.FlowX.Length);
        Assert.Equal(9 * 6, session.City.Lattice.FlowY.Length);
        Assert.All(session.City.Lattice.Density, value => Assert.Equal(0f, value));
        Assert.All(session.City.Lattice.FlowX, value => Assert.Equal(0f, value));
        Assert.All(session.City.Lattice.Production, value => Assert.Equal(0f, value));
        Assert.Equal(0, session.City.Lattice.Density[session.City.Lattice.DensityIndex(8, 6)]);
        Assert.Equal(0, session.City.Lattice.FlowX[session.City.Lattice.FlowXIndex(7, 6)]);
        Assert.Equal(0, session.City.Lattice.FlowY[session.City.Lattice.FlowYIndex(8, 5)]);
    }

    [Fact]
    public void Bake_colors_cells_and_stamped_children()
    {
        var library = new TemplateLibrary();
        var child = new BlockTemplate("child", "Child", 8, 8);
        child.SetCell(4, 4, Cell.Building(2, BuildingUse.Office));
        var parent = new BlockTemplate("parent", "Parent", 16, 16);
        library.Add(child);
        library.Add(parent);
        parent.AddChild(new Placement(child.Id, 4, 4));
        TemplateMath.RecomputeAll(library);

        var pixels = TemplateImage.Bake(parent, library, 1);
        Assert.Equal(CellPalette.Road, pixels[0]);
        Assert.Equal(CellPalette.Office, pixels[8 * 16 + 8]);

        var fine = TemplateImage.Bake(parent, library, 4);
        Assert.Equal(CellPalette.Road, fine[1 * (16 * 4) + 32]);
        Assert.Equal(CellPalette.Office, fine[(8 * 4 + 2) * (16 * 4) + (8 * 4 + 2)]);
    }





    [Fact]
    public void Diagonal_bake_cuts_the_square_corners()
    {
        var library = new TemplateLibrary();
        var block = new BlockTemplate("diag", "Diag", 4, 4);
        Assert.True(block.AddRoad(new RoadLine(0, 0, 3, 3, SimConstants.LaneThicknessMeters)));
        library.Add(block);
        const int ppc = 8;
        var pixels = TemplateImage.Bake(block, library, ppc);
        var width = 4 * ppc;
        Assert.Equal(CellPalette.Road, pixels[4 * width + 4]);
        Assert.Equal(CellPalette.Empty, pixels[20 * width + 10]);
        Assert.Equal(CellPalette.Empty, pixels[10 * width + 20]);
    }


    [Fact]
    public void Save_and_load_roundtrip_cells_children_and_city()
    {
        var directory = Path.Combine(Path.GetTempPath(), "megablock-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var session = new EditorSession(new CityDocument(640, 600));
            var child = session.CreateTemplate("Leaf", 128);
            session.SetTool(PaintTool.RoadOne);
            Assert.True(session.TryRoadClick(0, 32));
            Assert.True(session.TryRoadClick(8, 32));
            Assert.True(session.TryRoadClick(4, 32));
            Assert.True(session.TryRoadClick(4, 48));
            session.EndStroke();
            var parent = session.CreateTemplate("Parent", 512);
            session.UseStamp(child.Id);
            session.TryEdit(parent.Id, out _);
            Assert.True(session.TryStamp(0, 128));
            session.SetMode(EditorMode.City);
            session.UseStamp(parent.Id);
            Assert.True(session.TryStamp(1, 1));
            ProjectStore.Save(session, directory);

            var file = Path.Combine(directory, "templates", child.Id + ".json");
            var lines = File.ReadAllLines(file);
            var cells = Assert.Single(lines, line => line.Contains("\"cells\":"));
            Assert.StartsWith("  \"cells\": [", cells);
            Assert.EndsWith("],", cells);
            Assert.Contains(lines, line => line.StartsWith("  \"name\":"));
            var compact = ProjectStore.Load(directory);
            Assert.Empty(compact.Warnings);
            Assert.Equal(child.Cells.ToArray(), compact.Session.Library.Find(child.Id)!.Cells.ToArray());

            // Legacy indented arrays must still load through the same reader.
            File.WriteAllText(file, File.ReadAllText(file).Replace(cells, cells.Replace(",", ",\n    ")));
            var loaded = ProjectStore.Load(directory);
            Assert.Empty(loaded.Warnings);
            Assert.Equal(2, loaded.Session.Library.Count);
            var loadedParent = loaded.Session.Library.All.Single(template => template.Name == "Parent");
            Assert.Equal(parent.Stats, loadedParent.Stats);
            Assert.Contains(loadedParent.Children, child => child.X == 0 && child.Y == 128);
            var loadedChild = loaded.Session.Library.Find(loadedParent.Children[0].TemplateId)!;
            Assert.Equal(child.Roads.Count, loadedChild.Roads.Count);
            Assert.Contains(loadedChild.Roads, road => road.X0 == 0 && road.Y0 == 32 && road.X1 == 4 && road.Y1 == 32);
            Assert.Contains(loadedChild.Roads, road => road.X0 == 4 && road.Y0 == 32 && road.X1 == 8 && road.Y1 == 32);
            Assert.Contains(loadedChild.Entries, entry => entry.X == 0 && entry.Y == 32);
            Assert.Contains(RoadGeometry.Junctions(loadedChild.Roads), point => point.X == 4 && point.Y == 32);
            Assert.Equal(CellKind.Empty, loadedChild.Get(4, 32).Kind);
            Assert.Single(loaded.Session.City.Placements);
            Assert.Equal(parent.Id, loaded.Session.City.Placements[0].TemplateId);
            Assert.Equal(640, loaded.Session.City.Width);
            Assert.All(loaded.Session.City.Lattice.Attraction, value => Assert.Equal(0f, value));
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void View_remembers_the_tab_and_the_map_camera()
    {
        var directory = Path.Combine(Path.GetTempPath(), "megablock-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var session = new EditorSession(new CityDocument(64, 64));
            ProjectStore.Save(session, directory);
            ProjectStore.SaveView(directory, new EditorView(0, 1200f, -40f, 0.25f));

            var map = ProjectStore.Load(directory);
            Assert.Equal(0, map.View.Tab);
            Assert.True(map.View.HasMapCamera);
            Assert.Equal(1200f, map.View.MapX);
            Assert.Equal(-40f, map.View.MapY);
            Assert.Equal(0.25f, map.View.MapZoom);
            Assert.Equal(MapLayers.All, map.View.ShownLayers);

            var hidden = new MapLayers(true, false, true, false, true, true);
            ProjectStore.SaveView(directory, new EditorView(0, 1200f, -40f, 0.25f, hidden.ToMask()));
            var layers = ProjectStore.Load(directory);
            Assert.Equal(hidden, layers.View.ShownLayers);

            File.WriteAllText(Path.Combine(directory, "view.json"), """{"tab":0,"mapX":1200,"mapY":-40,"mapZoom":0.25}""");
            Assert.Equal(MapLayers.All, ProjectStore.Load(directory).View.ShownLayers);

            // City simulation keeps its original save ID even though it is now the second tab.
            ProjectStore.SaveView(directory, new EditorView(EditorTab.CitySimulation, 3600f, 720f, 0.5f));
            var simulation = ProjectStore.Load(directory).View;
            Assert.Equal(4, simulation.Tab);
            Assert.True(simulation.HasMapCamera);
            Assert.Equal(3600f, simulation.MapX);
            Assert.Equal(720f, simulation.MapY);
            Assert.Equal(0.5f, simulation.MapZoom);

            ProjectStore.SaveView(directory, new EditorView(1, 1200f, -40f, 0.25f));
            var block = ProjectStore.Load(directory);
            Assert.Equal(1, block.View.Tab);
            Assert.False(block.View.HasMapCamera);

            Assert.Equal(0, ProjectStore.Load(Path.Combine(directory, "missing")).View.Tab);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Half_block_altitudes_roundtrip_with_the_city()
    {
        var directory = Path.Combine(Path.GetTempPath(), "megablock-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var block = SimConstants.BlockCells;
            short[] samples = [10, 30, 50, 70];
            var grid = TerrainElevation.BuildGrid(block * 2, block * 2, 2, 2, samples);
            Assert.NotNull(grid);
            Assert.Equal(5, grid!.Columns);
            Assert.Equal(10f, grid.Meters[0]);
            Assert.True(grid.TryAt(1, 1, out var center));
            Assert.Equal(10f, center);
            Assert.True(grid.TryAt(2, 1, out var edge));
            Assert.Equal(20f, edge);
            Assert.True(grid.TryAt(2, 2, out var corner));
            Assert.Equal(40f, corner);
            Assert.True(grid.TryAt(4, 4, out var far));
            Assert.Equal(70f, far);

            var session = new EditorSession(new CityDocument(block * 2, block * 2));
            session.City.HalfBlockAltitudes = grid;
            ProjectStore.Save(session, directory);
            var loaded = ProjectStore.Load(directory);
            var stored = loaded.Session.City.HalfBlockAltitudes;
            Assert.NotNull(stored);
            Assert.Equal(grid.Meters, stored!.Meters);

            File.WriteAllText(Path.Combine(directory, "city.json"), """{"version":1,"width":512,"height":512,"placements":[]}""");
            Directory.CreateDirectory(Path.Combine(directory, "terrain"));
            var bytes = new byte[samples.Length * sizeof(short)];
            Buffer.BlockCopy(samples, 0, bytes, 0, bytes.Length);
            File.WriteAllBytes(Path.Combine(directory, "terrain", "elevation.bin"), bytes);
            Assert.True(ProjectStore.StoreHalfBlockAltitudes(directory));
            var rebuilt = ProjectStore.Load(directory).Session.City.HalfBlockAltitudes;
            Assert.NotNull(rebuilt);
            Assert.Equal(grid.Meters, rebuilt!.Meters);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Sampled_half_block_file_replaces_averaged_altitudes()
    {
        var directory = Path.Combine(Path.GetTempPath(), "megablock-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var block = SimConstants.BlockCells;
            var step = SimConstants.InfrastructureCells;
            short[] coarse = [10, 30, 50, 70];
            var averaged = TerrainElevation.BuildGrid(block * 2, block * 2, 2, 2, coarse);
            Assert.NotNull(averaged);

            var across = block * 2 / step + 1;
            var samples = new short[across * across];
            for (var index = 0; index < samples.Length; index++)
                samples[index] = (short)(100 + index);
            Directory.CreateDirectory(Path.Combine(directory, "terrain"));
            var bytes = new byte[samples.Length * sizeof(short)];
            Buffer.BlockCopy(samples, 0, bytes, 0, bytes.Length);
            File.WriteAllBytes(Path.Combine(directory, "terrain", "elevation-half.bin"), bytes);
            var coarseBytes = new byte[coarse.Length * sizeof(short)];
            Buffer.BlockCopy(coarse, 0, coarseBytes, 0, coarseBytes.Length);
            File.WriteAllBytes(Path.Combine(directory, "terrain", "elevation.bin"), coarseBytes);

            var session = new EditorSession(new CityDocument(block * 2, block * 2));
            session.City.HalfBlockAltitudes = averaged;
            ProjectStore.Save(session, directory);
            var loaded = ProjectStore.Load(directory).Session.City.HalfBlockAltitudes;
            Assert.NotNull(loaded);
            Assert.Equal(100f, loaded!.Meters[0]);
            Assert.Equal(100f + samples.Length - 1, loaded.Meters[^1]);
            Assert.NotEqual(averaged!.Meters[0], loaded.Meters[0]);

            var half = step;
            Assert.True(TerrainElevation.TryAlongGrid(loaded, half, half, block + half, half, out var change));
            Assert.Equal(2f, change.Total);
            Assert.Equal(2f, change.Net);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Contours_cross_a_cell_every_ten_meters()
    {
        var step = SimConstants.InfrastructureCells;
        var grid = new HalfBlockAltitudes(step, 2, 2, [0f, 0f, 0f, 40f]);
        var lines = ContourLines.Build(grid);
        Assert.Equal(3, lines.Count);
        Assert.Contains(lines, line => Near(line, step, step * 0.25f, step * 0.25f, step));
        Assert.Contains(lines, line => Near(line, step, step * 0.5f, step * 0.5f, step));
        Assert.Contains(lines, line => Near(line, step, step * 0.75f, step * 0.75f, step));
        Assert.DoesNotContain(lines, line => line.Index);
        Assert.DoesNotContain(lines, line => line.SeaLevel);
    }

    [Fact]
    public void Sea_level_contour_is_marked_apart_from_the_index_lines()
    {
        var step = SimConstants.InfrastructureCells;
        var grid = new HalfBlockAltitudes(step, 2, 2, [-20f, -20f, -20f, 20f]);
        var lines = ContourLines.Build(grid);
        Assert.Contains(lines, line => line.SeaLevel);
        Assert.DoesNotContain(lines, line => line.SeaLevel && line.Index);
    }

    [Fact]
    public void Every_hundred_meters_is_written_on_the_contour()
    {
        var step = SimConstants.InfrastructureCells;
        var grid = new HalfBlockAltitudes(step, 6, 2,
        [
            0f, 0f, 0f, 0f, 0f, 0f,
            200f, 200f, 200f, 200f, 200f, 200f,
        ]);
        var lines = ContourLines.Build(grid);
        Assert.Contains(lines, line => line.Level == 100 && line.Index);
        Assert.Contains(lines, line => line.Level == 50 && line.Index);
        Assert.Contains(lines, line => line.Level == 10 && !line.Index);

        var labels = ContourLines.Labels(lines, spacingCells: 300f, grid);
        Assert.Contains(labels, label => label.Meters == 100);
        Assert.Contains(labels, label => label.Meters == 200);
        Assert.DoesNotContain(labels, label => label.Meters == 50 || label.Meters == 10);
        Assert.Equal(2, labels.Count(label => label.Meters == 100));
        foreach (var label in labels)
            Assert.True(-label.DirectionX > 0.5f, "the top of the number points toward the higher row");
    }

    [Fact]
    public void Contour_numbers_face_the_higher_ground()
    {
        var step = SimConstants.InfrastructureCells;
        var hill = new HalfBlockAltitudes(step, 3, 3,
        [
            0f, 0f, 0f,
            0f, 400f, 0f,
            0f, 0f, 0f,
        ]);
        var labels = ContourLines.Labels(ContourLines.Build(hill), spacingCells: 40f, hill);
        Assert.Contains(labels, label => label.Meters == 100);
        Assert.Contains(labels, label => label.Meters == 200);
        var center = step;
        foreach (var label in labels)
        {
            var towardPeak = label.DirectionY * (center - label.X) + -label.DirectionX * (center - label.Y);
            Assert.True(towardPeak > 0f);
        }

        var bowl = new HalfBlockAltitudes(step, 3, 3,
        [
            400f, 400f, 400f,
            400f, 0f, 400f,
            400f, 400f, 400f,
        ]);
        var bowlLabels = ContourLines.Labels(ContourLines.Build(bowl), spacingCells: 40f, bowl);
        Assert.NotEmpty(bowlLabels);
        foreach (var label in bowlLabels)
        {
            var towardHole = label.DirectionY * (center - label.X) + -label.DirectionX * (center - label.Y);
            Assert.True(towardHole < 0f);
        }
    }

    private static bool Near(ContourSegment line, float x0, float y0, float x1, float y1) =>
        (Close(line.X0, x0) && Close(line.Y0, y0) && Close(line.X1, x1) && Close(line.Y1, y1))
        || (Close(line.X0, x1) && Close(line.Y0, y1) && Close(line.X1, x0) && Close(line.Y1, y0));

    private static bool Close(float left, float right) => MathF.Abs(left - right) < 0.05f;

    [Fact]
    public void Infrastructure_elevation_averages_blocks_that_meet()
    {
        var block = SimConstants.BlockCells;
        var half = SimConstants.InfrastructureCells;
        short[] samples =
        [
            10, 30,
            50, 70,
        ];

        Assert.True(TerrainElevation.TryAltitude(half, half, 2, 2, samples, out var center));
        Assert.Equal(10f, center);
        Assert.True(TerrainElevation.TryAltitude(block, half, 2, 2, samples, out var edge));
        Assert.Equal(20f, edge);
        Assert.True(TerrainElevation.TryAltitude(block, block, 2, 2, samples, out var corner));
        Assert.Equal(40f, corner);
        Assert.True(TerrainElevation.TryAltitude(0, 0, 2, 2, samples, out var origin));
        Assert.Equal(10f, origin);

        Assert.True(TerrainElevation.TryDifference(half, half, block + half, half, 2, 2, samples, out var across));
        Assert.Equal(20f, across.Total);
        Assert.Equal(20f, across.Net);
        Assert.Equal("Total 20 m", across.TotalText);
        Assert.Equal("Net +20 m", across.NetText);
        Assert.True(TerrainElevation.TryDifference(half, half, block, block, 2, 2, samples, out var diagonal));
        Assert.Equal(30f, diagonal.Total);
        Assert.Equal(30f, diagonal.Net);

        short[] ridge = [10, 40, 15];
        Assert.True(TerrainElevation.TryDifference(half, half, block * 2 + half, half, 3, 1, ridge, out var climbed));
        Assert.Equal(55f, climbed.Total);
        Assert.Equal(5f, climbed.Net);
        Assert.Equal("Total 1.5 m", new ElevationChange(1.5f, -2.5f).TotalText);
        Assert.Equal("Net -2.5 m", new ElevationChange(1.5f, -2.5f).NetText);
    }

    [Fact]
    public void Infrastructure_snaps_to_the_half_block_grid()
    {
        var half = SimConstants.InfrastructureCells;
        var session = new EditorSession(new CityDocument(SimConstants.BlockCells, SimConstants.BlockCells));
        session.SetMode(EditorMode.City);
        session.UseInfrastructure(InfrastructureKind.Railway);
        Assert.True(session.TryTraceInfrastructure(half - 20, 10));
        Assert.Equal(half, session.TraceOriginX);
        Assert.Equal(0, session.TraceOriginY);
        Assert.True(session.TryTraceInfrastructure(SimConstants.BlockCells - 10, half + 15));
        Assert.True(session.FinishTrace());
        var link = Assert.Single(session.City.Infrastructure.Links());
        Assert.Equal(half, Math.Min(link.X0, link.X1));
        Assert.Equal(SimConstants.BlockCells, Math.Max(link.X0, link.X1));
        Assert.Equal(0, Math.Min(link.Y0, link.Y1));
        Assert.Equal(half, Math.Max(link.Y0, link.Y1));
    }

    [Fact]
    public void A_dam_spans_the_nearest_return_to_the_same_altitude()
    {
        var valley = Band(10, [100f, 100f, 70f, 40f, 70f, 100f, 140f, 100f, 100f]);
        Assert.True(DamSite.TryFind(valley, 0, 0, 200, 0, out var endX, out var endY));
        Assert.Equal(50f, endX, 2);
        Assert.Equal(0f, endY, 2);
        Assert.False(DamSite.TryFind(valley, 0, 0, 0, 0, out _, out _));

        var diagonal = Sheet(10, [100f, 100f, 70f, 40f, 70f, 100f, 140f, 100f, 100f]);
        Assert.True(DamSite.TryFind(diagonal, 0, 0, 80, 80, out var diagX, out var diagY));
        Assert.Equal(50f, diagX, 2);
        Assert.Equal(50f, diagY, 2);

        Assert.False(DamSite.TryFind(Band(10, [100f, 100f, 100f, 100f, 100f, 100f, 100f, 100f]), 0, 0, 70, 0, out _, out _));
        Assert.False(DamSite.TryFind(Band(10, [0f, 20f, 40f, 60f, 80f, 100f, 120f, 140f]), 0, 0, 70, 0, out _, out _));
        Assert.False(DamSite.TryFind(Band(200, [100f, 40f, 40f, 40f, 40f, 40f, 40f, 100f, 100f]), 0, 0, 2000, 0, out _, out _));
        Assert.True(DamSite.TryFind(Band(100, [100f, 40f, 40f, 40f, 40f, 40f, 40f, 40f, 100f, 100f, 100f]), 0, 0, 2000, 0, out var nearX, out var nearY));
        Assert.Equal(800f, nearX, 2);
        Assert.Equal(0f, nearY, 2);

        var city = new CityDocument(128, 64);
        city.HalfBlockAltitudes = valley;
        var session = new EditorSession(city);
        session.SetMode(EditorMode.City);
        session.UseInfrastructure(InfrastructureKind.Dam);
        Assert.Equal("Dam", CityPlan.Label(InfrastructureKind.Dam));
        Assert.False(session.TryTraceInfrastructure(15, 7));
        Assert.Null(session.DamOriginX);
        Assert.True(session.TryPlaceDam(15.4f, 7.25f));
        Assert.Equal(15.4f, session.DamOriginX);
        Assert.Equal(7.25f, session.DamOriginY);
        Assert.True(session.TryPlaceDam(80f, 7.25f));
        var stroke = Assert.Single(session.City.Infrastructure.Strokes(InfrastructureKind.Dam));
        Assert.Equal(15.4f, Math.Min(stroke.X0, stroke.X1), 3);
        Assert.Equal(7.25f, stroke.Y0, 3);
        Assert.Equal(7.25f, stroke.Y1, 3);
        Assert.NotEqual(MathF.Round(Math.Max(stroke.X0, stroke.X1)), Math.Max(stroke.X0, stroke.X1));
        Assert.False(session.HasDamOrigin);
        Assert.True(session.TryUndo());
        Assert.Empty(session.City.Infrastructure.Links());
    }

    [Fact]
    public void A_line_across_a_river_reports_that_rivers_flow_once()
    {
        (float X, float Y)[] main = [(0.1f, 0.2f), (0.5f, 0.2f)];
        (float X, float Y)[] downstream = [(0.5f, 0.2f), (0.8f, 0.5f)];
        (float X, float Y)[] other = [(0.2f, 0.7f), (0.6f, 0.7f)];
        RiverCourse.Use(new RiverGraph(
            [
                new RiverNode(0.1f, 0.2f),
                new RiverNode(0.5f, 0.2f),
                new RiverNode(0.8f, 0.5f),
                new RiverNode(0.2f, 0.7f),
                new RiverNode(0.6f, 0.7f),
            ],
            [
                new RiverEdge(0, 1, 1000f, main),
                new RiverEdge(1, 2, 4000f, downstream),
                new RiverEdge(3, 4, 2500f, other),
            ]));

        Assert.False(RiverCourse.TryFlowAcross(0.2f, 0.4f, 0.4f, 0.4f, out _, out _));

        Assert.True(RiverCourse.TryFlowAcross(0.3f, 0f, 0.3f, 1f, out var both, out var rivers));
        Assert.Equal(2, rivers);
        Assert.Equal(3500f, both);

        Assert.True(RiverCourse.TryFlowAcross(0.3f, 0.1f, 0.7f, 0.4f, out var same, out var one));
        Assert.Equal(1, one);
        Assert.Equal(4000f, same);
        Assert.Equal("River flow 4.0 m³/s", EditorSession.FormatRiverFlow(one, same));
        Assert.Equal("2 rivers, 3.5 m³/s", EditorSession.FormatRiverFlow(rivers, both));

        RiverCourse.Use(RiverGraph.Empty);
    }

    [Fact]
    public void A_dam_on_the_map_can_miss_a_river_and_still_records_the_flow()
    {
        var valley = Band(10, [100f, 100f, 70f, 40f, 70f, 100f, 140f, 100f, 100f]);
        var city = new CityDocument(SimConstants.DefaultCitySize, SimConstants.DefaultCitySize);
        city.HalfBlockAltitudes = valley;
        var session = new EditorSession(city);
        session.SetMode(EditorMode.City);
        session.UseInfrastructure(InfrastructureKind.Dam);
        RiverCourse.Use(RiverGraph.Empty);

        Assert.Equal("crosses no river", session.DamRiverNote(15.4f, 7.25f, 80f, 7.25f));
        Assert.True(session.TryPlaceDam(15.4f, 7.25f));
        Assert.True(session.TryPlaceDam(80f, 7.25f));
        var dry = Assert.Single(session.City.Infrastructure.Strokes(InfrastructureKind.Dam));
        Assert.True(session.TryInspectStroke(dry, out _, out var dryLines, out _, out _, out _));
        Assert.Contains("River flow —", dryLines);
        Assert.True(session.TryUndo());

        var y = 7.25f / SimConstants.DefaultCitySize;
        RiverCourse.Use(new RiverGraph(
            [new RiverNode(0f, y), new RiverNode(1f, y)],
            [new RiverEdge(0, 1, 8500f, [(0f, y), (1f, y)])]));

        Assert.Equal("River flow 8.5 m³/s", session.DamRiverNote(15.4f, 7.25f, 80f, 7.25f));
        Assert.True(session.TryPlaceDam(15.4f, 7.25f));
        Assert.True(session.TryPlaceDam(80f, 7.25f));
        var stroke = Assert.Single(session.City.Infrastructure.Strokes(InfrastructureKind.Dam));
        Assert.True(session.TryInspectStroke(stroke, out _, out var lines, out _, out _, out _));
        Assert.Contains("River flow 8.5 m³/s", lines);
        RiverCourse.Use(RiverGraph.Empty);
    }

    [Fact]
    public void A_dam_fills_the_uphill_basin_up_to_the_lowest_outlet()
    {
        float[] closed =
        [
            90, 90, 90, 90, 90,
            90, 30, 25, 48, 90,
            90, 30, 20, 30, 90,
            90, 55, 12, 55, 90,
            90, 40, 8, 40, 90,
            90, 20, 5, 20, 90,
            0, 0, 0, 0, 0,
            0, 0, 0, 0, 0,
        ];
        var basin = new HalfBlockAltitudes(10, 5, 8, closed);
        var dam = new InfrastructureStroke(InfrastructureKind.Dam, 10f, 30f, 30f, 30f);
        var held = Reservoir.Fill(basin, [dam]);
        Assert.True(Reservoir.Covers(held, 20, 20));
        Assert.True(Reservoir.Covers(held, 30, 10));
        Assert.False(Reservoir.Covers(held, 20, 40));
        Assert.False(Reservoir.Covers(held, 20, 60));
        Assert.True(Reservoir.TryOwner([new DamWater(dam, held)], 20, 20, out var owner));
        Assert.Equal(dam.X0, owner.X0);
        Assert.Equal(dam.Y0, owner.Y0);
        Assert.False(Reservoir.TryOwner([new DamWater(dam, held)], 20, 60, out _));
        var facts = Reservoir.Facts(basin, dam);
        Assert.Equal(43f, facts.HeightMeters, 0);
        Assert.Equal(43f, Reservoir.MaximumHeight(basin, dam.X0, dam.Y0, dam.X1, dam.Y1), 0);
        Assert.True(Reservoir.TryElevations(basin, dam.X0, dam.Y0, dam.X1, dam.Y1, out var crest, out var thalweg));
        Assert.Equal(55f, crest, 0);
        Assert.Equal(12f, thalweg, 0);
        var side = DamArch.TowardWater(basin, dam, held);
        var faces = DamFace.Polygons(basin, dam.X0, dam.Y0, dam.X1, dam.Y1, side.X, side.Y);
        Assert.NotEmpty(faces);
        var highest = float.MinValue;
        foreach (var face in faces)
        {
            Assert.Equal(3, face.Length);
            var area = (face[1].X - face[0].X) * (face[2].Y - face[0].Y) - (face[1].Y - face[0].Y) * (face[2].X - face[0].X);
            Assert.True(MathF.Abs(area) > 1e-4f);
            foreach (var vertex in face)
            {
                Assert.True(float.IsFinite(vertex.X) && float.IsFinite(vertex.Y) && float.IsFinite(vertex.Altitude));
                Assert.True(basin.TrySample(vertex.X, vertex.Y, out var ground));
                Assert.True(vertex.Altitude >= ground - 0.5f);
                highest = MathF.Max(highest, vertex.Altitude);
            }
        }

        Assert.True(highest > crest);
        var cap = DamFace.CrestWidthMeters / SimConstants.CellSizeMeters;
        var foundCap = false;
        foreach (var face in faces)
        {
            for (var a = 0; a < 3; a++)
            {
                for (var b = a + 1; b < 3; b++)
                {
                    if (face[a].Altitude < crest || face[b].Altitude < crest)
                        continue;
                    var along = (face[b].X - face[a].X) * side.X + (face[b].Y - face[a].Y) * side.Y;
                    if (MathF.Abs(MathF.Abs(along) - cap) < 0.05f)
                        foundCap = true;
                }
            }
        }

        Assert.True(foundCap);
        Assert.True(facts.VolumeCubicMeters > 0f);
        var slices = Reservoir.Slices(basin, dam);
        Assert.Equal(crest - Reservoir.FreeboardMeters, slices[0].LevelMeters, 0);
        Assert.Equal(12f, slices[^1].LevelMeters, 0);
        Assert.Empty(slices[^1].Lakes);
        for (var index = 0; index < slices.Length - 2; index++)
            Assert.Equal(Reservoir.DropMeters, slices[index].LevelMeters - slices[index + 1].LevelMeters, 0.01f);
        Assert.Equal(facts.VolumeCubicMeters, Reservoir.VolumeBelow(slices, 0), 0.01f);
        Assert.Equal(0f, Reservoir.VolumeBelow(slices, slices.Length - 1), 0);
        Assert.Contains(slices, slice => Reservoir.Covers(slice.Lakes, 20, 20));
        var risen = 0f;
        for (var index = slices.Length - 2; index >= 0; index--)
        {
            Assert.True(slices[index].AreaSquareMeters + 0.01f >= risen);
            risen = slices[index].AreaSquareMeters;
        }
        Assert.True(side.Y < 0f);
        var arch = DamArch.Curve(dam.X0, dam.Y0, dam.X1, dam.Y1, side.X, side.Y);
        Assert.Equal(dam.X0, arch[0].X, 0.01f);
        Assert.Equal(dam.Y1, arch[^1].Y, 0.01f);
        Assert.True(arch[arch.Count / 2].Y < dam.Y0);

        float[] outlet =
        [
            35, 90, 90, 90, 90,
            35, 30, 25, 48, 90,
            35, 30, 20, 30, 90,
            35, 55, 12, 55, 90,
            35, 40, 8, 40, 90,
            35, 20, 5, 20, 90,
            0, 0, 0, 0, 0,
            0, 0, 0, 0, 0,
        ];
        var spilled = Reservoir.Fill(new HalfBlockAltitudes(10, 5, 8, outlet), [dam]);
        Assert.True(Reservoir.Covers(spilled, 20, 20));
        Assert.False(Reservoir.Covers(spilled, 30, 10));
        Assert.False(Reservoir.Covers(spilled, 20, 40));
        Assert.False(Reservoir.Covers(spilled, 0, 60));
    }

    [Fact]
    public void A_high_dam_keeps_the_closed_pool_and_drops_the_long_contour()
    {
        var grid = LoadElevation();

        var dam4 = new InfrastructureStroke(InfrastructureKind.Dam, 41083.42f, 40647.75f, 40794.29f, 40980.08f);
        var lakes = Reservoir.Water(grid, dam4);
        var lake = Assert.Single(lakes);
        Assert.True(Span(lake) < 2500f);

        var castaic = new InfrastructureStroke(InfrastructureKind.Dam, 31674.95f, 12612.12f, 31827.24f, 13002.59f);
        var held = Reservoir.Water(grid, castaic);
        Assert.NotEmpty(held);
        Assert.All(held, pool => Assert.True(Span(pool) < 8000f));
    }

    [Fact]
    public void A_small_pool_does_not_store_more_than_the_larger_dam()
    {
        var grid = LoadElevation();
        var dam1 = new InfrastructureStroke(InfrastructureKind.Dam, 32587.334f, 26629.492f, 33369.164f, 26490.906f);
        var dam5 = new InfrastructureStroke(InfrastructureKind.Dam, 34717.328f, 25636.336f, 35473.668f, 25336.305f);
        var pool1 = Reservoir.Water(grid, dam1);
        var pool5 = Reservoir.Water(grid, dam5);
        Assert.NotEmpty(pool1);
        Assert.NotEmpty(pool5);
        var span1 = 0f;
        var span5 = 0f;
        foreach (var lake in pool1)
            span1 = MathF.Max(span1, Span(lake));
        foreach (var lake in pool5)
            span5 = MathF.Max(span5, Span(lake));
        Assert.True(span5 < span1);

        var slices = Reservoir.Slices(grid, dam5);
        var widest = 0f;
        foreach (var slice in slices)
        {
            if (slice.AreaSquareMeters > widest)
                widest = slice.AreaSquareMeters;
            foreach (var lake in slice.Lakes)
                Assert.True(Span(lake) < span5 + 512f);
        }

        var drawn = 0f;
        foreach (var slice in slices)
        {
            if (slice.Lakes.Length > 0 && slice.AreaSquareMeters > drawn)
            {
                drawn = slice.AreaSquareMeters;
                break;
            }
        }

        Assert.True(widest <= drawn * 1.05f + 1f);
        var volume5 = Reservoir.VolumeBelow(slices, 0);
        var volume1 = Reservoir.Facts(grid, dam1).VolumeCubicMeters;
        Assert.True(volume5 > 0f);
        Assert.True(volume5 < volume1, $"Dam 5 {volume5:0} m³ against Dam 1 {volume1:0} m³");
    }

    private static float Span((float X, float Y)[] lake)
    {
        var minX = float.MaxValue;
        var minY = float.MaxValue;
        var maxX = float.MinValue;
        var maxY = float.MinValue;
        foreach (var point in lake)
        {
            minX = MathF.Min(minX, point.X);
            minY = MathF.Min(minY, point.Y);
            maxX = MathF.Max(maxX, point.X);
            maxY = MathF.Max(maxY, point.Y);
        }

        return MathF.Max(maxX - minX, maxY - minY);
    }

    private static HalfBlockAltitudes LoadElevation()
    {
        var path = FindTerrain("elevation-half.bin");
        Assert.NotNull(path);
        var bytes = File.ReadAllBytes(path!);
        const int across = 513;
        var meters = new float[across * across];
        for (var index = 0; index < meters.Length; index++)
            meters[index] = BitConverter.ToInt16(bytes, index * sizeof(short));
        return new HalfBlockAltitudes(128, across, across, meters);
    }

    private static string? FindTerrain(string fileName)
    {
        var dir = AppContext.BaseDirectory;
        for (var hop = 0; hop < 8 && dir != null; hop++)
        {
            var candidate = Path.Combine(dir, "data", "terrain", fileName);
            if (File.Exists(candidate))
                return candidate;
            dir = Path.GetDirectoryName(dir);
        }

        return null;
    }

    [Fact]
    public void A_high_dam_does_not_flood_the_open_slope_beside_it()
    {
        float[] slope =
        [
            200, 200, 200, 200, 200, 200, 200, 200,
            200, 200, 60, 50, 200, 200, 200, 200,
            200, 200, 180, 40, 180, 200, 200, 200,
            80, 80, 70, 60, 70, 80, 80, 80,
            50, 50, 40, 40, 40, 50, 50, 50,
            30, 30, 30, 30, 30, 30, 30, 30,
        ];
        var grid = new HalfBlockAltitudes(10, 8, 6, slope);
        var dam = new InfrastructureStroke(InfrastructureKind.Dam, 20f, 20f, 40f, 20f);
        var held = Reservoir.Fill(grid, [dam]);
        Assert.True(Reservoir.Covers(held, 30f, 12f));
        Assert.False(Reservoir.Covers(held, 30f, 50f));
        Assert.False(Reservoir.Covers(held, 70f, 40f));
    }

    [Fact]
    public void A_ring_around_a_peak_does_not_hold_water()
    {
        float[] peak =
        [
            20, 20, 20, 20, 20,
            20, 60, 80, 60, 20,
            20, 80, 120, 80, 20,
            20, 60, 80, 60, 20,
            20, 20, 20, 20, 20,
        ];
        var grid = new HalfBlockAltitudes(10, 5, 5, peak);
        var dam = new InfrastructureStroke(InfrastructureKind.Dam, 0f, 20f, 40f, 20f);
        Assert.Empty(Reservoir.Fill(grid, [dam]));
    }

    [Fact]
    public void A_dam_cannot_start_underwater()
    {
        var sea = Band(10, [-40f, -30f, -20f, -10f, -20f, -30f, -40f, -40f]);
        Assert.False(DamSite.TryFind(sea, 0, 0, 70, 0, out _, out _));

        var city = new CityDocument(128, 64);
        city.HalfBlockAltitudes = sea;
        var session = new EditorSession(city);
        session.SetMode(EditorMode.City);
        session.UseInfrastructure(InfrastructureKind.Dam);
        Assert.False(session.TryPlaceDam(0f, 0f));
        Assert.Null(session.DamOriginX);
        Assert.Contains("underwater", session.Status, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_dam_keeps_the_name_it_is_given()
    {
        var network = new InfrastructureNetwork();
        Assert.True(network.TryConnectPrecise(InfrastructureKind.Dam, 10f, 20f, 40f, 20f));
        var edge = Assert.Single(network.Edges);
        Assert.True(network.RenameDam(edge.From, edge.To, "North fork"));
        Assert.Equal("North fork", network.DamName(10f, 20f, 40f, 20f));
        Assert.True(network.RenameDam(edge.To, edge.From, null));
        Assert.Null(network.DamName(40f, 20f, 10f, 20f));
    }

    [Fact]
    public void Double_click_delete_removes_the_dam_and_leaves_the_other()
    {
        var session = new EditorSession(new CityDocument(256, 256));
        session.SetMode(EditorMode.City);
        Assert.True(session.City.Infrastructure.TryConnectPrecise(InfrastructureKind.Dam, 10f, 30f, 40f, 30f, 20f, 1000f, "North"));
        Assert.True(session.City.Infrastructure.TryConnectPrecise(InfrastructureKind.Dam, 10f, 80f, 40f, 80f, 12f, 500f, "South"));
        session.UseAreaDelete();
        Assert.True(session.TryDeleteArea(0, 0));
        var north = Assert.Single(session.City.Infrastructure.Strokes(InfrastructureKind.Dam), stroke => stroke.Y0 == 30f);
        Assert.True(session.TryDeleteDam(north));
        Assert.Null(session.AreaOriginX);
        var left = Assert.Single(session.City.Infrastructure.Strokes(InfrastructureKind.Dam));
        Assert.Equal(80f, left.Y0);
        Assert.Equal("South", session.City.Infrastructure.DamName(left.X0, left.Y0, left.X1, left.Y1));
        Assert.False(session.TryDeleteDam(north));
        Assert.True(session.TryUndo());
        Assert.Equal(2, session.City.Infrastructure.Strokes(InfrastructureKind.Dam).Length);
    }

    [Fact]
    public void A_click_on_the_dam_wall_or_its_crest_hits_that_dam()
    {
        float[] closed =
        [
            90, 90, 90, 90, 90,
            90, 30, 25, 48, 90,
            90, 30, 20, 30, 90,
            90, 55, 12, 55, 90,
            90, 40, 8, 40, 90,
            90, 20, 5, 20, 90,
            0, 0, 0, 0, 0,
            0, 0, 0, 0, 0,
        ];
        var basin = new HalfBlockAltitudes(10, 5, 8, closed);
        var dam = new InfrastructureStroke(InfrastructureKind.Dam, 10f, 30f, 30f, 30f);
        var held = Reservoir.Fill(basin, [dam]);
        var side = DamArch.TowardWater(basin, dam, held);
        Assert.True(DamFace.TryHit(basin, dam.X0, dam.Y0, dam.X1, dam.Y1, side.X, side.Y, 20f, 30f, 0.2f, out _));
        Assert.False(DamFace.TryHit(basin, dam.X0, dam.Y0, dam.X1, dam.Y1, side.X, side.Y, 20f, 20f, 1f, out _));
        var faces = DamFace.Polygons(basin, dam.X0, dam.Y0, dam.X1, dam.Y1, side.X, side.Y);
        Assert.NotEmpty(faces);
        var face = faces[0];
        var centerX = (face[0].X + face[1].X + face[2].X) / 3f;
        var centerY = (face[0].Y + face[1].Y + face[2].Y) / 3f;
        Assert.True(DamFace.TryHit(basin, dam.X0, dam.Y0, dam.X1, dam.Y1, side.X, side.Y, centerX, centerY, 0f, out var distance));
        Assert.Equal(0f, distance);
        Assert.True(Reservoir.TryOwner([new DamWater(dam, held)], 20f, 20f, out var owner));
        Assert.Equal(dam.X0, owner.X0);
    }

    [Fact]
    public void A_hydro_plant_sits_on_the_half_block_grid_and_its_conduit_ends_on_a_dam()
    {
        var session = new EditorSession(new CityDocument(512, 512));
        session.SetMode(EditorMode.City);
        session.UseInfrastructure(InfrastructureKind.Conduit);
        Assert.True(session.TryHydroClick(20f, 30f));
        var plant = Assert.Single(session.City.HydroPlants);
        Assert.Equal(0, plant.X);
        Assert.Equal(0, plant.Y);
        Assert.Equal(SimConstants.InfrastructureCells, plant.Size);

        Assert.True(session.TryHydroClick(40f, 40f));
        Assert.True(session.HasHydroOrigin);
        Assert.True(session.TryHydroClick(100f, 200f));
        Assert.True(session.FinishTrace());
        Assert.Equal(2, session.City.HydroConduits.Count);
        Assert.Equal(128f, session.City.HydroConduits[^1].X, 0.1f);
        Assert.Equal(256f, session.City.HydroConduits[^1].Y, 0.1f);

        session.CancelTrace();
        Assert.True(session.TryHydroClick(40f, 40f));
        session.City.Infrastructure.TryConnectPrecise(InfrastructureKind.Dam, 200f, 0f, 200f, 400f, 60f, null);
        Assert.True(session.TryHydroClick(300f, 140f));
        Assert.Equal(2, session.City.HydroConduits.Count);
        Assert.Equal(200f, session.City.HydroConduits[^1].X, 0.1f);
        Assert.Equal(128f, session.City.HydroConduits[^1].Y, 0.1f);

        var meters = new float[9 * 9];
        Array.Fill(meters, 100f);
        meters[1 * 9 + 1] = 20f;
        session.City.HalfBlockAltitudes = new HalfBlockAltitudes(64, 9, 9, meters);
        session.SetHydroPower(0, 0, 10f);
        var report = session.HydroReport(session.City.HydroPlants[0]);
        Assert.Equal(60f, report.DifferenceMeters!.Value, 0.1f);
        Assert.Equal(10_000_000f / (0.9f * 1000f * 9.81f * 60f), report.FlowCubicMetersPerSecond!.Value, 0.01f);
        Assert.Equal(80f, HydroPower.IntakeAltitude(100f, 60f), 0);

        Assert.True(session.TryHydroClick(300f, 300f));
        Assert.True(session.TryHydroClick(260f, 260f));
        Assert.True(session.TryHydroClick(64f, 256f));
        var shared = session.HydroReport(session.City.HydroPlants[0]);
        var other = session.HydroReport(session.City.HydroPlants[1]);
        Assert.Null(shared.DifferenceMeters);
        Assert.Null(shared.FlowCubicMetersPerSecond);
        Assert.Null(other.DifferenceMeters);
        Assert.Equal("Dam already used", shared.Note);

        session.UseAreaDelete();
        Assert.True(session.TryDeleteArea(256, 128));
        Assert.True(session.TryDeleteArea(512, 512));
        Assert.Single(session.City.HydroPlants);
        var alone = session.HydroReport(session.City.HydroPlants[0]);
        Assert.Equal(60f, alone.DifferenceMeters!.Value, 0.1f);
        Assert.NotNull(alone.FlowCubicMetersPerSecond);
    }

    [Fact]
    public void Clicking_a_conduit_extends_it_instead_of_placing_a_plant()
    {
        var session = new EditorSession(new CityDocument(1024, 1024));
        session.SetMode(EditorMode.City);
        session.UseInfrastructure(InfrastructureKind.Conduit);
        Assert.True(session.TryHydroClick(20f, 30f));
        Assert.True(session.TryHydroClick(40f, 40f));
        Assert.True(session.TryHydroClick(100f, 200f));
        Assert.True(session.FinishTrace());
        Assert.Single(session.City.HydroPlants);
        var start = session.City.HydroConduits[0];
        var end = session.City.HydroConduits[^1];
        var midX = (start.X + end.X) / 2f;
        var midY = (start.Y + end.Y) / 2f;

        Assert.True(session.TryHydroClick(midX, midY, 8f));
        Assert.Single(session.City.HydroPlants);
        Assert.True(session.HasTraceOrigin);
        Assert.Equal((int)end.X, session.TraceOriginX);
        Assert.Equal((int)end.Y, session.TraceOriginY);

        Assert.True(session.TryHydroClick(end.X + SimConstants.InfrastructureCells, end.Y));
        Assert.True(session.FinishTrace());
        Assert.Single(session.City.HydroPlants);
        Assert.Equal(3, session.City.HydroConduits.Count);
        Assert.Equal(end.X + SimConstants.InfrastructureCells, session.City.HydroConduits[^1].X, 0.1f);
        Assert.Equal(end.Y, session.City.HydroConduits[^1].Y, 0.1f);
        Assert.Equal(start.X, session.City.HydroConduits[0].X, 0.1f);

        Assert.True(session.TryHydroClick(start.X, start.Y + 12f, 8f));
        Assert.Equal((int)start.X, session.TraceOriginX);
        Assert.Equal((int)start.Y, session.TraceOriginY);
        Assert.True(session.TryHydroClick(start.X, start.Y - SimConstants.InfrastructureCells));
        Assert.True(session.FinishTrace());
        Assert.Equal(start.X, session.City.HydroConduits[^1].X, 0.1f);
        Assert.Equal(start.Y - SimConstants.InfrastructureCells, session.City.HydroConduits[^1].Y, 0.1f);
        Assert.Equal(end.X + SimConstants.InfrastructureCells, session.City.HydroConduits[0].X, 0.1f);
    }

    [Fact]
    public void A_hydro_plant_on_the_regional_map_requires_a_river_block()
    {
        var blocks = 8;
        (float X, float Y)[] through =
        [
            (2.2f / blocks, 1.2f / blocks),
            (2.8f / blocks, 1.8f / blocks),
        ];
        Assert.True(RiverCourse.CrossesBlock([through], 2, 1, blocks));
        Assert.False(RiverCourse.CrossesBlock([through], 0, 0, blocks));
        Assert.False(RiverCourse.CrossesBlock([through], 2, 0, blocks));

        (float X, float Y)[] vertical =
        [
            (1.4f / blocks, 0.2f / blocks),
            (1.4f / blocks, 3.6f / blocks),
        ];
        Assert.True(RiverCourse.CrossesBlock([vertical], 1, 0, blocks));
        Assert.True(RiverCourse.CrossesBlock([vertical], 1, 3, blocks));
        Assert.False(RiverCourse.CrossesBlock([vertical], 2, 1, blocks));

        (float X, float Y)[] regional =
        [
            (2.2f / SimConstants.MapBlocks, 1.2f / SimConstants.MapBlocks),
            (2.8f / SimConstants.MapBlocks, 1.8f / SimConstants.MapBlocks),
        ];
        RiverCourse.Use(new RiverGraph(
            [new RiverNode(regional[0].X, regional[0].Y), new RiverNode(regional[1].X, regional[1].Y)],
            [new RiverEdge(0, 1, 300f, regional)]));
        var session = new EditorSession(new CityDocument(SimConstants.DefaultCitySize, SimConstants.DefaultCitySize));
        session.SetMode(EditorMode.City);
        session.UseInfrastructure(InfrastructureKind.Conduit);
        Assert.False(session.TryHydroClick(20f, 30f));
        Assert.Empty(session.City.HydroPlants);
        Assert.Contains("river", session.Status, StringComparison.OrdinalIgnoreCase);

        var placed = session.TryHydroClick(2 * SimConstants.BlockCells + 20f, SimConstants.BlockCells + 20f);
        Assert.True(placed);
        var plant = Assert.Single(session.City.HydroPlants);
        Assert.Equal(2 * SimConstants.BlockCells, plant.X);
        Assert.Equal(SimConstants.BlockCells, plant.Y);
        RiverCourse.Use(RiverGraph.Empty);
    }

    [Fact]
    public void A_river_edge_keeps_its_discharge_and_marks_the_blocks_it_crosses()
    {
        (float X, float Y)[] course = [(0.1f, 0.2f), (0.4f, 0.2f)];
        RiverCourse.Use(new RiverGraph(
            [new RiverNode(course[0].X, course[0].Y), new RiverNode(course[1].X, course[1].Y)],
            [new RiverEdge(0, 1, 850f, course)]));

        var edge = Assert.Single(RiverCourse.Graph.Edges);
        Assert.Equal(0, edge.From);
        Assert.Equal(1, edge.To);
        Assert.Equal(850f, edge.LitersPerSecond);
        Assert.Equal(2, RiverCourse.Graph.Nodes.Count);
        Assert.True(RiverCourse.CrossesBlock(1, 2, 10));
        Assert.True(RiverCourse.CrossesBlock(3, 2, 10));
        Assert.False(RiverCourse.CrossesBlock(1, 0, 10));
        RiverCourse.Use(RiverGraph.Empty);
    }

    [Fact]
    public void Area_delete_removes_a_hydro_plant_and_leaves_a_cut_conduit()
    {
        var session = new EditorSession(new CityDocument(1024, 1024));
        session.SetMode(EditorMode.City);
        session.UseInfrastructure(InfrastructureKind.Conduit);
        Assert.True(session.TryHydroClick(20f, 30f));
        Assert.True(session.TryHydroClick(10f, 10f));
        Assert.True(session.TryHydroClick(640f, 128f));
        Assert.True(session.FinishTrace());
        Assert.Equal((128f, 128f), (session.City.HydroConduits[0].X, session.City.HydroConduits[0].Y));
        Assert.Equal((640f, 128f), (session.City.HydroConduits[1].X, session.City.HydroConduits[1].Y));

        session.UseAreaDelete();
        Assert.True(session.TryDeleteArea(256, 0));
        Assert.True(session.TryDeleteArea(512, 256));
        Assert.Single(session.City.HydroPlants);
        var chains = HydroCut.Chains(session.City.HydroConduits);
        Assert.Equal(2, chains.Length);
        Assert.Equal(256f, chains[0][^1].X, 0.1f);
        Assert.Equal(512f, chains[1][0].X, 0.1f);

        Assert.True(session.TryDeleteArea(0, 0));
        Assert.True(session.TryDeleteArea(128, 128));
        Assert.Empty(session.City.HydroPlants);
        Assert.Equal(2, HydroCut.Chains(session.City.HydroConduits).Length);

        Assert.True(session.TryUndo());
        Assert.Single(session.City.HydroPlants);

        Assert.True(session.TryDeleteArea(192, 128));
        Assert.Equal(2, HydroCut.Chains(session.City.HydroConduits).Length);
        Assert.True(session.TryDeleteRun(192, 128));
        Assert.Single(HydroCut.Chains(session.City.HydroConduits));
        Assert.Equal(512f, session.City.HydroConduits[0].X, 0.1f);
    }

    [Fact]
    public void Double_click_delete_removes_the_hydro_plant_and_its_conduit()
    {
        var session = new EditorSession(new CityDocument(1024, 1024));
        session.SetMode(EditorMode.City);
        session.UseInfrastructure(InfrastructureKind.Conduit);
        Assert.True(session.TryHydroClick(20f, 30f));
        Assert.True(session.TryHydroClick(10f, 10f));
        Assert.True(session.TryHydroClick(640f, 128f));
        Assert.True(session.FinishTrace());
        Assert.True(session.TryHydroClick(700f, 700f));

        session.UseAreaDelete();
        Assert.True(session.TryDeleteArea(0, 0));
        Assert.False(session.TryDeleteHydro(200f, 200f));
        Assert.Equal(2, session.City.HydroPlants.Count);
        Assert.NotNull(session.AreaOriginX);
        Assert.True(session.TryDeleteHydro(64f, 64f));
        Assert.Single(session.City.HydroPlants);
        Assert.Equal(640, session.City.HydroPlants[0].X);
        Assert.Empty(session.City.HydroConduits);
        Assert.Null(session.AreaOriginX);

        Assert.True(session.TryUndo());
        Assert.Equal(2, session.City.HydroPlants.Count);
        Assert.NotEmpty(session.City.HydroConduits);
    }

    private static HalfBlockAltitudes Band(int step, float[] profile)
    {
        var meters = new float[profile.Length * 2];
        profile.CopyTo(meters, 0);
        profile.CopyTo(meters, profile.Length);
        return new HalfBlockAltitudes(step, profile.Length, 2, meters);
    }

    private static HalfBlockAltitudes Sheet(int step, float[] profile)
    {
        var meters = new float[profile.Length * profile.Length];
        for (var row = 0; row < profile.Length; row++)
            profile.CopyTo(meters, row * profile.Length);
        return new HalfBlockAltitudes(step, profile.Length, profile.Length, meters);
    }

    [Fact]
    public void A_highway_traces_beside_a_railway_and_roundtrips()
    {
        var directory = Path.Combine(Path.GetTempPath(), "megablock-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var block = SimConstants.BlockCells;
            var session = new EditorSession(new CityDocument(block * 2, block * 2));
            session.SetMode(EditorMode.City);
            session.UseInfrastructure(InfrastructureKind.Highway);
            Assert.Equal("Highway", CityPlan.Label(InfrastructureKind.Highway));
            Assert.True(session.TryTraceInfrastructure(0, 0));
            Assert.True(session.TryTraceInfrastructure(block, block));
            Assert.True(session.FinishTrace());
            session.UseInfrastructure(InfrastructureKind.Railway);
            Assert.True(session.TryTraceInfrastructure(0, 0));
            Assert.True(session.TryTraceInfrastructure(block, 0));
            Assert.True(session.FinishTrace());

            Assert.Equal(2, session.City.Infrastructure.Edges.Count);
            Assert.Contains(session.City.Infrastructure.Links(), link => link.Kind == InfrastructureKind.Highway && link.X1 == block && link.Y1 == block);
            Assert.Equal(3, session.City.Infrastructure.Nodes.Count);

            ProjectStore.Save(session, directory);
            var loaded = ProjectStore.Load(directory).Session.City.Infrastructure.Links();
            Assert.Contains(loaded, link => link.Kind == InfrastructureKind.Highway);
            Assert.Contains(loaded, link => link.Kind == InfrastructureKind.Railway);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Power_grid_traces_and_water_lines_keep_their_saved_name()
    {
        var directory = Path.Combine(Path.GetTempPath(), "megablock-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var block = SimConstants.BlockCells;
            var session = new EditorSession(new CityDocument(block * 2, block * 2));
            session.SetMode(EditorMode.City);
            Assert.Equal("Aqueduct", CityPlan.Label(InfrastructureKind.Aqueduct));
            Assert.Equal("Power grid", CityPlan.Label(InfrastructureKind.PowerGrid));
            session.UseInfrastructure(InfrastructureKind.PowerGrid);
            Assert.True(session.TryTraceInfrastructure(0, 0));
            Assert.True(session.TryTraceInfrastructure(block, 0));
            Assert.True(session.FinishTrace());
            session.UseInfrastructure(InfrastructureKind.Aqueduct);
            Assert.True(session.TryTraceInfrastructure(0, 0));
            Assert.True(session.TryTraceInfrastructure(0, block));
            Assert.True(session.FinishTrace());

            ProjectStore.Save(session, directory);
            var json = File.ReadAllText(Path.Combine(directory, "city.json"));
            Assert.Contains("\"kind\": \"PowerGrid\"", json);
            Assert.Contains("\"kind\": \"Aqueduct\"", json);
            var loaded = ProjectStore.Load(directory).Session.City.Infrastructure.Links();
            Assert.Contains(loaded, link => link.Kind == InfrastructureKind.PowerGrid);
            Assert.Contains(loaded, link => link.Kind == InfrastructureKind.Aqueduct);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void An_aqueduct_can_start_and_end_on_a_dam()
    {
        Assert.True(DamFace.TryAttach(null, 20f, 40f, 80f, 40f, 0f, 1f, 50f, 40f, 4f, out var attachX, out var attachY, out _));
        Assert.Equal(50f, attachX, 3);
        Assert.Equal(40f, attachY, 3);
        Assert.False(DamFace.TryAttach(null, 20f, 40f, 80f, 40f, 0f, 1f, 50f, 80f, 4f, out _, out _, out _));

        var block = SimConstants.BlockCells;
        var session = new EditorSession(new CityDocument(block * 4, block * 4));
        session.SetMode(EditorMode.City);
        Assert.True(session.City.Infrastructure.TryConnectPrecise(InfrastructureKind.Dam, 20f, 40f, 80f, 40f));
        Assert.True(session.City.Infrastructure.TryConnectPrecise(InfrastructureKind.Dam, 20f, 300f, 80f, 300f));
        session.UseInfrastructure(InfrastructureKind.Aqueduct);
        Assert.True(session.TryTraceAqueduct(50f, 40f, true));
        Assert.True(session.HasOpenAqueduct);
        Assert.True(session.TryTraceAqueduct(50f, 300f, true));
        Assert.False(session.HasOpenAqueduct);
        var joined = Assert.Single(session.City.Infrastructure.Strokes(InfrastructureKind.Aqueduct));
        Assert.Equal(50f, joined.X0, 3);
        Assert.Equal(40f, joined.Y0, 3);
        Assert.Equal(50f, joined.X1, 3);
        Assert.Equal(300f, joined.Y1, 3);

        var directory = Path.Combine(Path.GetTempPath(), "megablock-tests", Guid.NewGuid().ToString("N"));
        try
        {
            ProjectStore.Save(session, directory);
            var loaded = Assert.Single(ProjectStore.Load(directory).Session.City.Infrastructure.Strokes(InfrastructureKind.Aqueduct));
            Assert.Equal(50f, loaded.X0, 3);
            Assert.Equal(300f, loaded.Y1, 3);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }

        session.UseInfrastructure(InfrastructureKind.Aqueduct);
        Assert.True(session.TryTraceAqueduct(50f, 40f, true));
        Assert.True(session.TryTraceAqueduct(300f, 40f, false));
        Assert.True(session.HasOpenAqueduct);
        Assert.True(session.TryTraceAqueduct(50f, 300f, true));
        var strokes = session.City.Infrastructure.Strokes(InfrastructureKind.Aqueduct);
        Assert.Equal(3, strokes.Length);
        Assert.Contains(strokes, stroke =>
            (Near(stroke.X0, 50f) && Near(stroke.Y0, 40f) && stroke.X1 == block && stroke.Y1 == 0f)
            || (Near(stroke.X1, 50f) && Near(stroke.Y1, 40f) && stroke.X0 == block && stroke.Y0 == 0f));
        Assert.Contains(strokes, stroke =>
            (stroke.X0 == block && stroke.Y0 == 0f && Near(stroke.X1, 50f) && Near(stroke.Y1, 300f))
            || (stroke.X1 == block && stroke.Y1 == 0f && Near(stroke.X0, 50f) && Near(stroke.Y0, 300f)));

        static bool Near(float left, float right) => MathF.Abs(left - right) < 0.001f;
    }

    [Fact]
    public void A_lower_dry_dam_fed_by_an_aqueduct_is_no_longer_checkered()
    {
        var low = new InfrastructureStroke(InfrastructureKind.Dam, 0f, 0f, 128f, 0f);
        var high = new InfrastructureStroke(InfrastructureKind.Dam, 0f, 256f, 128f, 256f);
        InfrastructureStroke[] dams = [low, high];
        var link = new InfrastructureStroke(InfrastructureKind.Aqueduct, 64f, 0f, 64f, 256f);
        var drain = new InfrastructureStroke(InfrastructureKind.Aqueduct, 64f, 0f, 384f, 0f);
        (float X, float Y)[][] outlet = [[(384f, 0f), (384f, 128f)]];
        Assert.True(Reservoir.FedFromHigherDam(Shelf(10f, 30f), low, dams, [link, drain], outlet));
        Assert.True(Reservoir.FedFromHigherDam(Shelf(10f, 15f), low, dams, [link, drain], outlet));
        Assert.False(Reservoir.FedFromHigherDam(Shelf(10f, 14f), low, dams, [link, drain], outlet));
        Assert.False(Reservoir.FedFromHigherDam(Shelf(10f, 30f), high, dams, [link, drain], outlet));
        Assert.False(Reservoir.FedFromHigherDam(Shelf(10f, 30f), low, dams, [], outlet));
        Assert.False(Reservoir.FedFromHigherDam(Shelf(10f, 30f), low, dams, [link, drain], []));
        Assert.False(Reservoir.FedFromHigherDam(Shelf(10f, 30f), low, dams, [new InfrastructureStroke(InfrastructureKind.Aqueduct, 64f, 0f, 64f, 100f), drain], outlet));
        var level = new InfrastructureStroke(InfrastructureKind.Aqueduct, 64f, 0f, 256f, 0f);
        (float X, float Y)[][] sameHeight = [[(256f, 0f), (256f, 64f)]];
        Assert.False(Reservoir.FedFromHigherDam(Shelf(10f, 30f), low, dams, [link, level], sameHeight));
        (float X, float Y)[][] above = [[(256f, 128f), (320f, 128f)]];
        Assert.False(Reservoir.FedFromHigherDam(Shelf(10f, 30f), low, dams, [link, new InfrastructureStroke(InfrastructureKind.Aqueduct, 64f, 0f, 256f, 128f)], above));
        InfrastructureStroke[] around =
        [
            new(InfrastructureKind.Aqueduct, 64f, 0f, 64f, 128f),
            new(InfrastructureKind.Aqueduct, 64f, 128f, 200f, 128f),
            new(InfrastructureKind.Aqueduct, 200f, 128f, 64f, 256f),
            drain,
        ];
        Assert.True(Reservoir.FedFromHigherDam(Shelf(10f, 30f), low, dams, around, outlet));

        float[] slope =
        [
            200, 200, 200, 200, 200, 200, 200, 200,
            200, 200, 60, 50, 200, 200, 200, 200,
            200, 200, 180, 40, 180, 200, 200, 200,
            80, 80, 70, 60, 70, 80, 80, 80,
            50, 50, 40, 40, 40, 50, 50, 50,
            30, 30, 30, 30, 30, 30, 30, 30,
        ];
        var valley = new HalfBlockAltitudes(10, 8, 6, slope);
        var bowl = new InfrastructureStroke(InfrastructureKind.Dam, 20f, 20f, 40f, 20f);
        var ridge = new InfrastructureStroke(InfrastructureKind.Dam, 0f, 0f, 70f, 0f);
        Assert.True(Reservoir.Covers(Reservoir.Water(valley, bowl), 30f, 12f));
        Assert.False(DamFace.Holds(bowl.X0, bowl.Y0, bowl.X1, bowl.Y1, 30f, 12f, 1f));
        (float X, float Y)[][] lowRiver = [[(0f, 50f), (70f, 50f)]];
        var intoLake = new InfrastructureStroke(InfrastructureKind.Aqueduct, 30f, 12f, 30f, 0f);
        var outOfLake = new InfrastructureStroke(InfrastructureKind.Aqueduct, 30f, 12f, 10f, 12f);
        var downToRiver = new InfrastructureStroke(InfrastructureKind.Aqueduct, 10f, 12f, 10f, 50f);
        Assert.False(Reservoir.FedFromHigherDam(valley, bowl, [bowl, ridge], [intoLake], lowRiver));
        Assert.True(Reservoir.FedFromHigherDam(valley, bowl, [bowl, ridge], [intoLake, outOfLake, downToRiver], lowRiver));
        InfrastructureStroke[] acrossLake =
        [
            new(InfrastructureKind.Aqueduct, 0f, 12f, 70f, 12f),
            new(InfrastructureKind.Aqueduct, 70f, 12f, 35f, 0f),
            new(InfrastructureKind.Aqueduct, 70f, 12f, 70f, 50f),
        ];
        Assert.True(Reservoir.FedFromHigherDam(valley, bowl, [bowl, ridge], acrossLake, lowRiver));

        var stacked = new float[8 * 12];
        for (var row = 0; row < 6; row++)
        {
            for (var column = 0; column < 8; column++)
            {
                stacked[row * 8 + column] = slope[row * 8 + column] + 200f;
                stacked[(row + 6) * 8 + column] = slope[row * 8 + column];
            }
        }

        var both = new HalfBlockAltitudes(10, 8, 12, stacked);
        var upper = new InfrastructureStroke(InfrastructureKind.Dam, 20f, 20f, 40f, 20f);
        var lower = new InfrastructureStroke(InfrastructureKind.Dam, 20f, 80f, 40f, 80f);
        Assert.True(Reservoir.Covers(Reservoir.Water(both, upper), 30f, 12f));
        Assert.True(Reservoir.Covers(Reservoir.Water(both, lower), 30f, 72f));
        Assert.False(DamFace.Holds(upper.X0, upper.Y0, upper.X1, upper.Y1, 30f, 12f, 1f));
        Assert.False(DamFace.Holds(lower.X0, lower.Y0, lower.X1, lower.Y1, 30f, 72f, 1f));
        var betweenLakes = new InfrastructureStroke(InfrastructureKind.Aqueduct, 30f, 12f, 30f, 72f);
        var release = new InfrastructureStroke(InfrastructureKind.Aqueduct, 30f, 72f, 30f, 110f);
        (float X, float Y)[][] bottom = [[(0f, 110f), (70f, 110f)]];
        Assert.False(Reservoir.FedFromHigherDam(both, lower, [upper, lower], [betweenLakes], bottom));
        Assert.True(Reservoir.FedFromHigherDam(both, lower, [upper, lower], [betweenLakes, release], bottom));

        static HalfBlockAltitudes Shelf(float lower, float upper)
        {
            var mid = (lower + upper) * 0.5f;
            return new HalfBlockAltitudes(128, 4, 3,
            [
                lower, lower, lower, 0f,
                mid, mid, mid, 0f,
                upper, upper, upper, 0f,
            ]);
        }
    }

    [Fact]
    public void Highway_junctions_follow_how_the_roads_meet()
    {
        var block = SimConstants.BlockCells;
        var cross = new InfrastructureNetwork();
        Assert.True(cross.TryConnect(InfrastructureKind.Highway, 0, block, block, block));
        Assert.True(cross.TryConnect(InfrastructureKind.Highway, block, block, block * 2, block));
        Assert.True(cross.TryConnect(InfrastructureKind.Highway, block, 0, block, block));
        Assert.True(cross.TryConnect(InfrastructureKind.Highway, block, block, block, block * 2));
        Assert.Equal(4, HighwayJunctions.Legs(cross, block, block));
        Assert.Equal(
            [HighwayJunctionKind.GradeSeparated, HighwayJunctionKind.Connected],
            HighwayJunctions.Choices());
        Assert.Equal(1, HighwayJunctions.Legs(cross, 0, block));

        var tee = new InfrastructureNetwork();
        Assert.True(tee.TryConnect(InfrastructureKind.Highway, 0, block, block * 4, block));
        Assert.True(tee.TryConnect(InfrastructureKind.Highway, block * 2, 0, block * 2, block));
        Assert.Equal(3, HighwayJunctions.Legs(tee, block * 2, block));
        Assert.Equal("Separated", HighwayJunctions.Label(HighwayJunctionKind.GradeSeparated));
        Assert.Equal("Connected", HighwayJunctions.Label(HighwayJunctionKind.Connected));
        Assert.True(HighwayJunctions.TryParse("Cloverleaf", out var legacy));
        Assert.Equal(HighwayJunctionKind.Connected, legacy);
        Assert.True(HighwayJunctions.TryParse("Stack", out legacy));
        Assert.Equal(HighwayJunctionKind.Connected, legacy);
        Assert.True(HighwayJunctions.TryParse("Trumpet", out legacy));
        Assert.Equal(HighwayJunctionKind.Connected, legacy);

        Assert.Equal(192, HighwayJunctions.FootprintMeters(HighwayJunctionKind.GradeSeparated));
        Assert.Equal(768, HighwayJunctions.FootprintMeters(HighwayJunctionKind.Connected));
        Assert.True(HighwayJunctions.FootprintCells(HighwayJunctionKind.GradeSeparated) < HighwayJunctions.FootprintCells(HighwayJunctionKind.Connected));

        var directory = Path.Combine(Path.GetTempPath(), "megablock-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var session = new EditorSession(new CityDocument(block * 4, block * 4));
            session.SetMode(EditorMode.City);
            session.UseInfrastructure(InfrastructureKind.Highway);
            Assert.True(session.TryTraceInfrastructure(0, block));
            Assert.True(session.TryTraceInfrastructure(block * 4, block));
            Assert.True(session.FinishTrace());
            Assert.True(session.TryTraceInfrastructure(block * 2, 0));
            Assert.True(session.TryTraceInfrastructure(block * 2, block));
            Assert.True(session.FinishTrace());
            Assert.False(session.TryJunction(block * 2, block, out _));
            Assert.True(session.SetHighwayJunction(block * 2, block, HighwayJunctionKind.Connected));
            Assert.False(session.SetHighwayJunction(0, block, HighwayJunctionKind.Connected));
            Assert.True(session.TryUndo());
            Assert.False(session.TryJunction(block * 2, block, out _));
            Assert.True(session.SetHighwayJunction(block * 2, block, HighwayJunctionKind.Connected));

            ProjectStore.Save(session, directory);
            var json = File.ReadAllText(Path.Combine(directory, "city.json"));
            Assert.Contains("\"kind\": \"Connected\"", json);
            var loaded = ProjectStore.Load(directory).Session;
            Assert.True(loaded.TryJunction(block * 2, block, out var kind));
            Assert.Equal(HighwayJunctionKind.Connected, kind);
            File.WriteAllText(Path.Combine(directory, "city.json"), json.Replace("\"kind\": \"Connected\"", "\"kind\": \"Cloverleaf\"", StringComparison.Ordinal));
            var migrated = ProjectStore.Load(directory).Session;
            Assert.True(migrated.TryJunction(block * 2, block, out var oldKind));
            Assert.Equal(HighwayJunctionKind.Connected, oldKind);
            Assert.Equal(3, HighwayJunctions.Legs(loaded.City.Infrastructure, block * 2, block));
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Straight_strokes_merge_and_a_junction_keeps_its_node()
    {
        var block = SimConstants.BlockCells;
        var network = new InfrastructureNetwork();
        Assert.True(network.TryConnect(InfrastructureKind.Highway, 0, 0, block, 0));
        Assert.True(network.TryConnect(InfrastructureKind.Highway, block, 0, block * 2, 0));
        Assert.True(network.TryConnect(InfrastructureKind.Highway, block * 2, 0, block * 3, 0));
        Assert.Single(network.Edges);
        Assert.Equal(2, network.Nodes.Count);
        Assert.Contains(network.Links(), link => Math.Min(link.X0, link.X1) == 0 && Math.Max(link.X0, link.X1) == block * 3);

        Assert.True(network.TryConnect(InfrastructureKind.Highway, block * 3, 0, block * 3, block));
        Assert.Equal(2, network.Edges.Count);
        Assert.Equal(3, network.Nodes.Count);

        var branched = new InfrastructureNetwork();
        Assert.True(branched.TryConnect(InfrastructureKind.Railway, 0, block, block, block));
        Assert.True(branched.TryConnect(InfrastructureKind.Railway, block, block, block * 2, block));
        Assert.True(branched.TryConnect(InfrastructureKind.Railway, block * 2, block, block * 3, block));
        Assert.True(branched.TryConnect(InfrastructureKind.Aqueduct, block * 2, 0, block * 2, block));
        Assert.Equal(2, branched.Edges.Count);
        Assert.Contains(branched.Links(), link => link.Kind == InfrastructureKind.Railway && Math.Min(link.X0, link.X1) == 0 && Math.Max(link.X0, link.X1) == block * 3);
        Assert.Contains(branched.Nodes, node => node.X == block * 2 && node.Y == block);
        Assert.DoesNotContain(branched.Nodes, node => node.X == block && node.Y == block);

        var raw = new InfrastructureNetwork();
        raw.Restore(
            [
                new InfrastructureNode(1, 0, 0),
                new InfrastructureNode(2, block, 0),
                new InfrastructureNode(3, block * 2, 0),
            ],
            [
                new InfrastructureEdge(1, 2, InfrastructureKind.Highway),
                new InfrastructureEdge(2, 3, InfrastructureKind.Highway),
            ]);
        raw.MergeStraightRuns();
        Assert.Single(raw.Edges);
        Assert.Equal(2, raw.Nodes.Count);

        var directory = Path.Combine(Path.GetTempPath(), "megablock-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var session = new EditorSession(new CityDocument(block * 4, block * 4));
            session.SetMode(EditorMode.City);
            session.UseInfrastructure(InfrastructureKind.Highway);
            Assert.True(session.TryTraceInfrastructure(0, 0));
            Assert.True(session.TryTraceInfrastructure(block, 0));
            Assert.True(session.TryTraceInfrastructure(block * 2, 0));
            Assert.True(session.TryTraceInfrastructure(block * 3, 0));
            Assert.True(session.FinishTrace());
            Assert.Single(session.City.Infrastructure.Edges);
            Assert.True(session.TryTraceInfrastructure(block * 3, 0));
            Assert.True(session.TryTraceInfrastructure(block * 4, 0));
            Assert.True(session.FinishTrace());
            Assert.Single(session.City.Infrastructure.Edges);
            Assert.Equal(2, session.City.Infrastructure.Nodes.Count);
            ProjectStore.Save(session, directory);
            var loaded = ProjectStore.Load(directory).Session.City.Infrastructure;
            Assert.Single(loaded.Edges);
            Assert.Contains(loaded.Links(), link => Math.Max(link.X0, link.X1) == block * 4);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Only_a_highway_crossing_a_highway_is_cut_at_a_shared_node()
    {
        var block = SimConstants.BlockCells;
        var half = SimConstants.InfrastructureCells;
        var network = new InfrastructureNetwork();
        Assert.True(network.TryConnect(InfrastructureKind.Railway, 0, half, block * 2, half));
        Assert.True(network.TryConnect(InfrastructureKind.Aqueduct, block, 0, block, block * 2));
        Assert.Equal(2, network.Edges.Count);
        Assert.DoesNotContain(network.Nodes, node => node.X == block && node.Y == half);
        Assert.False(network.TryConnect(InfrastructureKind.Railway, 0, half, block * 2, half));

        var diagonals = new InfrastructureNetwork();
        Assert.True(diagonals.TryConnect(InfrastructureKind.Highway, 0, 0, block, block));
        Assert.True(diagonals.TryConnect(InfrastructureKind.PowerGrid, 0, half, half, 0));
        Assert.DoesNotContain(diagonals.Nodes, node => node.X == half / 2 && node.Y == half / 2);
        Assert.Equal(2, diagonals.Edges.Count);

        var highways = new InfrastructureNetwork();
        Assert.True(highways.TryConnect(InfrastructureKind.Highway, 0, half, block * 2, half));
        Assert.True(highways.TryConnect(InfrastructureKind.Highway, block, 0, block, block * 2));
        Assert.Equal(4, highways.Edges.Count);
        Assert.Contains(highways.Nodes, node => node.X == block && node.Y == half);

        var raw = new InfrastructureNetwork();
        raw.Restore(
            [
                new InfrastructureNode(1, 0, half),
                new InfrastructureNode(2, block, half),
                new InfrastructureNode(3, block * 2, half),
                new InfrastructureNode(4, block, 0),
                new InfrastructureNode(5, block, block * 2),
            ],
            [
                new InfrastructureEdge(1, 2, InfrastructureKind.Railway),
                new InfrastructureEdge(2, 3, InfrastructureKind.Railway),
                new InfrastructureEdge(4, 2, InfrastructureKind.Highway),
                new InfrastructureEdge(2, 5, InfrastructureKind.Highway),
            ]);
        raw.MergeStraightRuns();
        Assert.Equal(2, raw.Edges.Count);
        Assert.DoesNotContain(raw.Nodes, node => node.X == block && node.Y == half);

        var directory = Path.Combine(Path.GetTempPath(), "megablock-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var session = new EditorSession(new CityDocument(block * 2, block * 2));
            session.SetMode(EditorMode.City);
            session.UseInfrastructure(InfrastructureKind.Railway);
            Assert.True(session.TryTraceInfrastructure(0, half));
            Assert.True(session.TryTraceInfrastructure(block * 2, half));
            Assert.True(session.FinishTrace());
            session.UseInfrastructure(InfrastructureKind.Highway);
            Assert.True(session.TryTraceInfrastructure(block, 0));
            Assert.True(session.TryTraceInfrastructure(block, block * 2));
            Assert.True(session.FinishTrace());
            ProjectStore.Save(session, directory);

            var loaded = ProjectStore.Load(directory).Session.City.Infrastructure;
            Assert.Equal(2, loaded.Edges.Count);
            Assert.DoesNotContain(loaded.Nodes, node => node.X == block && node.Y == half);
            Assert.Single(loaded.Links(), link => link.Kind == InfrastructureKind.Railway);
            Assert.Single(loaded.Links(), link => link.Kind == InfrastructureKind.Highway);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void City_zones_and_infrastructure_roundtrip_and_undo()
    {
        var directory = Path.Combine(Path.GetTempPath(), "megablock-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var session = new EditorSession(new CityDocument(256, 256));
            session.SetMode(EditorMode.City);
            session.UseZone(new SavedZone("zone-1", "Houses", ZoneDesign.Residential()));
            Assert.True(session.TryPlaceZone(10, 20));
            Assert.False(session.TryPlaceZone(10, 20));
            session.UseInfrastructure(InfrastructureKind.Railway);
            Assert.True(session.TryTraceInfrastructure(0, 0));
            Assert.True(session.TryTraceInfrastructure(SimConstants.BlockCells, 0));
            Assert.True(session.TryTraceInfrastructure(SimConstants.BlockCells, SimConstants.BlockCells));
            session.UndoTraceNode();
            Assert.Single(session.OpenTrace);
            Assert.Equal(SimConstants.BlockCells, session.TraceOriginX);
            Assert.Equal(0, session.TraceOriginY);
            session.UndoTraceNode();
            Assert.Empty(session.OpenTrace);
            Assert.Equal(0, session.TraceOriginX);
            session.UndoTraceNode();
            Assert.Empty(session.City.Infrastructure.Edges);
            Assert.False(session.HasTraceOrigin);
            Assert.True(session.TryTraceInfrastructure(0, 0));
            Assert.True(session.TryTraceInfrastructure(SimConstants.BlockCells, 0));
            Assert.True(session.FinishTrace());
            session.UseInfrastructure(InfrastructureKind.Aqueduct);
            Assert.True(session.TryTraceInfrastructure(0, 0));
            Assert.True(session.TryTraceInfrastructure(0, SimConstants.BlockCells));
            Assert.True(session.FinishTrace());
            ProjectStore.Save(session, directory);

            var loaded = ProjectStore.Load(directory);
            Assert.Single(loaded.Session.City.Zones);
            Assert.Equal("zone-1", loaded.Session.City.Zones[0].ZoneId);
            Assert.Equal(10, loaded.Session.City.Zones[0].X);
            Assert.Equal(3, loaded.Session.City.Infrastructure.Nodes.Count);
            Assert.Equal(2, loaded.Session.City.Infrastructure.Edges.Count);
            Assert.Contains(loaded.Session.City.Infrastructure.Links(), link => link.Kind == InfrastructureKind.Railway && link.X1 == SimConstants.BlockCells);
            Assert.Contains(loaded.Session.City.Infrastructure.Links(), link => link.Kind == InfrastructureKind.Aqueduct && link.Y1 == SimConstants.BlockCells);

            Assert.True(session.TryUndo());
            Assert.Single(session.City.Infrastructure.Edges);
            Assert.True(session.TryUndo());
            Assert.Empty(session.City.Infrastructure.Edges);
            Assert.True(session.TryUndo());
            Assert.Empty(session.City.Zones);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Map_placement_snaps_a_block_onto_the_city_grid()
    {
        var step = SimConstants.BlockCells;
        var session = new EditorSession(new CityDocument(step * 2, step * 2));
        var block = session.CreateTemplate("House", step);
        var shop = session.CreateTemplate("Shop", step);
        session.SetMode(EditorMode.City);
        session.UseStamp(block.Id);
        Assert.Equal(PaintTool.Stamp, session.Tool);
        Assert.True(session.TryStamp(step + 10, 20));
        Assert.True(session.TryStamp(10, 20));
        Assert.Equal(2, session.City.Placements.Count);
        Assert.Contains(session.City.Placements, placement => placement.X == step && placement.Y == 0);
        Assert.Contains(session.City.Placements, placement => placement.X == 0 && placement.Y == 0);
        Assert.True(session.TryStamp(step + 10, 20));
        Assert.Equal(2, session.City.Placements.Count);
        session.UseStamp(shop.Id);
        Assert.True(session.TryStamp(step + 4, 8));
        Assert.Equal(2, session.City.Placements.Count);
        Assert.Contains(session.City.Placements, placement => placement.TemplateId == shop.Id && placement.X == step);
        Assert.Contains(session.City.Placements, placement => placement.TemplateId == block.Id && placement.X == 0);
        Assert.True(session.TryUndo());
        Assert.DoesNotContain(session.City.Placements, placement => placement.TemplateId == shop.Id);
        Assert.True(session.TryRemoveCityBlock(step + 3, 4));
        Assert.Single(session.City.Placements);
        Assert.Equal(0, session.City.Placements[0].X);
        Assert.True(session.TryUndo());
        Assert.Equal(2, session.City.Placements.Count);
    }

    [Fact]
    public void Map_brush_places_every_block_inside_its_radius()
    {
        var step = SimConstants.BlockCells;
        Assert.Equal(1, BrushCount(StampBrushShape.Square, 1));
        Assert.Equal(1, BrushCount(StampBrushShape.Circle, 1));
        Assert.Equal(4, BrushCount(StampBrushShape.Square, 2));
        Assert.Equal(4, BrushCount(StampBrushShape.Circle, 2));
        Assert.Equal(9, BrushCount(StampBrushShape.Square, 3));
        Assert.Equal(9, BrushCount(StampBrushShape.Circle, 3));
        Assert.Equal(25, BrushCount(StampBrushShape.Square, 5));
        Assert.Equal(21, BrushCount(StampBrushShape.Circle, 5));

        var edge = new List<(int X, int Y)>();
        StampBrush.Collect(0, 0, step * 2, step * 2, StampBrushShape.Square, 3, edge);
        Assert.Equal(4, edge.Count);

        var session = new EditorSession(new CityDocument(step * 5, step * 5));
        var house = session.CreateTemplate("House", step);
        var shop = session.CreateTemplate("Shop", step);
        session.SetMode(EditorMode.City);
        session.SetBrush(StampBrushShape.Square, 3);
        session.UseStamp(house.Id);
        Assert.True(session.TryStamp(step * 2 + 4, step * 2 + 8));
        Assert.Equal(9, session.City.Placements.Count);
        Assert.Contains(session.City.Placements, placement => placement.X == step && placement.Y == step);
        Assert.Contains(session.City.Placements, placement => placement.X == step * 3 && placement.Y == step * 3);
        Assert.DoesNotContain(session.City.Placements, placement => placement.X == 0);

        session.SetBrush(StampBrushShape.Circle, 5);
        session.UseStamp(shop.Id);
        Assert.True(session.TryStamp(step * 2, step * 2));
        Assert.Equal(21, session.City.Placements.Count);
        Assert.Contains(session.City.Placements, placement => placement.TemplateId == shop.Id && placement.X == step * 4 && placement.Y == step * 3);
        Assert.DoesNotContain(session.City.Placements, placement => placement.X == step * 4 && placement.Y == step * 4);
        Assert.True(session.TryUndo());
        Assert.Equal(9, session.City.Placements.Count);
        Assert.All(session.City.Placements, placement => Assert.Equal(house.Id, placement.TemplateId));

        Assert.True(session.TryRemoveCityBlock(step * 2 + 1, step * 2 + 1));
        Assert.Empty(session.City.Placements);
        Assert.True(session.TryUndo());
        Assert.Equal(9, session.City.Placements.Count);
    }

    private static int BrushCount(StampBrushShape shape, int size)
    {
        var step = SimConstants.BlockCells;
        var cells = new List<(int X, int Y)>();
        StampBrush.Collect(step * 10, step * 10, step * 40, step * 40, shape, size, cells);
        return cells.Count;
    }

    [Fact]
    public void Area_delete_clips_the_part_inside_the_rectangle()
    {
        var block = SimConstants.BlockCells;
        var session = new EditorSession(new CityDocument(block * 4, block * 4));
        session.SetMode(EditorMode.City);
        session.UseInfrastructure(InfrastructureKind.Railway);
        Assert.True(session.TryTraceInfrastructure(0, 0));
        Assert.True(session.TryTraceInfrastructure(block * 4, 0));
        Assert.True(session.FinishTrace());
        session.UseInfrastructure(InfrastructureKind.Aqueduct);
        Assert.True(session.TryTraceInfrastructure(block, block));
        Assert.True(session.TryTraceInfrastructure(block * 2, block));
        Assert.True(session.FinishTrace());
        session.UseInfrastructure(InfrastructureKind.Railway);
        Assert.True(session.TryTraceInfrastructure(0, block * 3));
        Assert.True(session.TryTraceInfrastructure(block * 4, block * 3));
        Assert.True(session.FinishTrace());

        session.UseAreaDelete();
        Assert.True(session.TryDeleteArea(block, block * 2));
        Assert.False(session.TryDeleteArea(block * 3, block * 2));
        Assert.True(session.HasAreaOrigin);
        Assert.Equal(3, session.City.Infrastructure.Edges.Count);
        Assert.True(session.TryDeleteArea(block * 3, 0));

        var links = session.City.Infrastructure.Links();
        Assert.Equal(2, links.Length);
        Assert.Contains(links, link => link.Kind == InfrastructureKind.Railway && link.Y0 == 0 && link.Y1 == 0 && Math.Min(link.X0, link.X1) == 0 && Math.Max(link.X0, link.X1) == block * 4);
        Assert.Contains(links, link => link.Kind == InfrastructureKind.Railway && link.Y0 == block * 3 && link.Y1 == block * 3);
        Assert.DoesNotContain(links, link => link.Kind == InfrastructureKind.Aqueduct);
        Assert.Equal(4, session.City.Infrastructure.Nodes.Count);

        Assert.True(session.TryUndo());
        Assert.Equal(3, session.City.Infrastructure.Edges.Count);
        Assert.Contains(session.City.Infrastructure.Links(), link => link.Kind == InfrastructureKind.Aqueduct);

        var diagonal = new InfrastructureNetwork();
        Assert.True(diagonal.TryConnect(InfrastructureKind.Railway, 0, 0, block * 4, block * 4));
        Assert.True(diagonal.CutRectangle(block, block, block * 3, block * 3));
        var pieces = diagonal.Links();
        Assert.Equal(2, pieces.Length);
        Assert.Contains(pieces, link => Math.Min(link.X0, link.X1) == 0 && Math.Max(link.X0, link.X1) == block);
        Assert.Contains(pieces, link => Math.Min(link.X0, link.X1) == block * 3 && Math.Max(link.X0, link.X1) == block * 4);

        var grazing = new InfrastructureNetwork();
        Assert.True(grazing.TryConnect(InfrastructureKind.Railway, 0, 0, block * 4, 0));
        Assert.True(grazing.TryConnect(InfrastructureKind.Aqueduct, 0, block, block * 4, block));
        Assert.True(grazing.CutRectangle(block, 0, block * 3, block * 2));
        Assert.Contains(grazing.Links(), link => link.Kind == InfrastructureKind.Railway && link.Y0 == 0 && Math.Min(link.X0, link.X1) == 0 && Math.Max(link.X0, link.X1) == block * 4);
        Assert.Contains(grazing.Links(), link => link.Kind == InfrastructureKind.Aqueduct && Math.Min(link.X0, link.X1) == 0 && Math.Max(link.X0, link.X1) == block);
        Assert.Contains(grazing.Links(), link => link.Kind == InfrastructureKind.Aqueduct && Math.Min(link.X0, link.X1) == block * 3 && Math.Max(link.X0, link.X1) == block * 4);
        Assert.Equal(3, grazing.Edges.Count);
    }

    [Fact]
    public void Area_delete_removes_a_clicked_line_up_to_the_next_bend()
    {
        var block = SimConstants.BlockCells;
        var half = SimConstants.InfrastructureCells;
        var session = new EditorSession(new CityDocument(block * 4, block * 4));
        session.SetMode(EditorMode.City);
        session.UseInfrastructure(InfrastructureKind.Railway);
        Assert.True(session.TryTraceInfrastructure(0, half));
        Assert.True(session.TryTraceInfrastructure(block, half));
        Assert.True(session.TryTraceInfrastructure(block * 2, half));
        Assert.True(session.TryTraceInfrastructure(block * 2, half + block));
        Assert.True(session.FinishTrace());
        session.UseInfrastructure(InfrastructureKind.Aqueduct);
        Assert.True(session.TryTraceInfrastructure(0, half + block));
        Assert.True(session.TryTraceInfrastructure(block, half + block));
        Assert.True(session.FinishTrace());

        session.UseAreaDelete();
        Assert.True(session.TryDeleteArea(half, half));
        Assert.True(session.HasAreaOrigin);
        Assert.Equal(3, session.City.Infrastructure.Edges.Count);
        Assert.True(session.TryDeleteRun(half, half));
        Assert.False(session.HasAreaOrigin);
        var links = session.City.Infrastructure.Links();
        Assert.DoesNotContain(links, link => link.Kind == InfrastructureKind.Railway && link.Y0 == half && link.Y1 == half);
        Assert.Contains(links, link => link.Kind == InfrastructureKind.Railway && link.X0 == block * 2 && link.X1 == block * 2);
        Assert.Contains(links, link => link.Kind == InfrastructureKind.Aqueduct);

        Assert.True(session.TryUndo());
        Assert.Equal(3, session.City.Infrastructure.Edges.Count);

        Assert.True(session.TryDeleteArea(block * 2, half));
        Assert.True(session.HasAreaOrigin);
        Assert.Equal(3, session.City.Infrastructure.Edges.Count);
        Assert.False(session.TryCancelAreaAt(0, half));
        Assert.True(session.HasAreaOrigin);
        Assert.True(session.TryCancelAreaAt(block * 2, half));
        Assert.False(session.HasAreaOrigin);
        Assert.Equal(3, session.City.Infrastructure.Edges.Count);
    }

    [Fact]
    public void Empty_directory_starts_a_block_and_an_idle_city()
    {
        var directory = Path.Combine(Path.GetTempPath(), "megablock-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var loaded = ProjectStore.Load(directory);
            Assert.True(loaded.CreatedDefault);
            Assert.Single(loaded.Session.Library.All);
            var block = loaded.Session.Library.All.Single();
            Assert.Equal(SimConstants.DefaultTemplateSize, block.Width);
            Assert.Equal(SimConstants.DefaultTemplateSize, block.Height);
            Assert.Equal(SimConstants.DefaultCitySize, loaded.Session.City.Width);
            Assert.Equal(SimConstants.MapBlocks, loaded.Session.City.Width / SimConstants.BlockCells);
            Assert.Empty(loaded.Session.City.Lattice.Density);
            Assert.Empty(loaded.Session.City.Lattice.FlowY);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Newer_file_version_is_rejected()
    {
        var directory = Path.Combine(Path.GetTempPath(), "megablock-tests", Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(directory, "templates"));
            File.WriteAllText(Path.Combine(directory, "templates", "future.json"), """
                { "version": 99, "id": "future", "name": "Future", "width": 1, "height": 1, "cells": [0] }
                """);
            var loaded = ProjectStore.Load(directory);
            Assert.DoesNotContain(loaded.Session.Library.All, template => template.Id == "future");
            Assert.Contains(loaded.Warnings, warning => warning.Contains("future.json", StringComparison.Ordinal));
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }



    [Fact]
    public void Undo_and_redo_step_through_committed_edits()
    {
        var session = new EditorSession(new CityDocument(128, 128));
        var block = session.CreateTemplate("History", 128);
        session.SetTool(PaintTool.RoadOne);
        Assert.True(session.TryRoadClick(0, 32));
        Assert.True(session.TryRoadClick(6, 32));
        session.EndStroke();
        Assert.Contains(block.Roads, road => road.X0 == 0 && road.Y0 == 32 && road.X1 == 6 && road.Y1 == 32);

        session.TryErase(2, 32);
        session.EndStroke();
        Assert.DoesNotContain(block.Roads, road => road.Y0 == 32 && road.Y1 == 32 && road.X0 == 0 && road.X1 == 6);

        Assert.True(session.TryUndo());
        Assert.Contains(block.Roads, road => road.X0 == 0 && road.Y0 == 32 && road.X1 == 6 && road.Y1 == 32);

        Assert.True(session.TryUndo());
        Assert.DoesNotContain(block.Roads, road => road.X0 == 0 && road.Y0 == 32 && road.X1 == 6);

        Assert.True(session.TryRedo());
        Assert.Contains(block.Roads, road => road.X0 == 0 && road.Y0 == 32 && road.X1 == 6 && road.Y1 == 32);

        Assert.True(session.TryRoadClick(0, 64));
        Assert.True(session.TryRoadClick(4, 64));
        session.EndStroke();
        Assert.False(session.TryRedo());
        Assert.Contains(block.Roads, road => road.X0 == 0 && road.Y0 == 64 && road.X1 == 4 && road.Y1 == 64);
        Assert.Contains(block.Roads, road => road.X0 == 0 && road.Y0 == 32 && road.X1 == 6 && road.Y1 == 32);

        session.RenameEditing("Renamed");
        Assert.True(session.TryUndo());
        Assert.Equal("History", block.Name);

        var extra = session.CreateTemplate("Other", 128);
        Assert.Contains(session.Library.All, template => template.Id == extra.Id);
        Assert.True(session.TryUndo());
        Assert.DoesNotContain(session.Library.All, template => template.Id == extra.Id);
        Assert.Equal(block.Id, session.Editing?.Id);
    }

    [Fact]
    public void Diagonal_road_can_leave_through_a_corner_and_cross_a_straight_road()
    {
        var session = new EditorSession(new CityDocument(128, 128));
        var block = session.CreateTemplate("Diagonal", 128);
        session.SetTool(PaintTool.RoadOne);
        Assert.True(session.TryRoadClick(0, 32));
        Assert.True(session.TryRoadClick(12, 32));
        Assert.True(session.TryRoadClick(4, 32));
        Assert.True(session.TryRoadClick(8, 36));
        Assert.Contains(RoadGeometry.Junctions(block.Roads), point => point.X == 4 && point.Y == 32);
        Assert.Equal(CellKind.Empty, block.Get(4, 32).Kind);
        Assert.Equal(CellKind.Empty, block.Get(6, 34).Kind);

        Assert.True(session.TryRoadClick(0, 0));
        Assert.True(session.TryRoadClick(4, 4));
        Assert.Contains(block.Roads, road => road.X0 == 0 && road.Y0 == 0 && road.X1 == 4 && road.Y1 == 4);
        Assert.True(session.TryRoadClick(2, 2));
        Assert.Contains(session.PreviewRoad(-1, -1), road => road.X0 == 0 && road.Y0 == 0 && road.X1 == 2 && road.Y1 == 2);
        Assert.False(session.TryRoadClick(-1, -1));
        Assert.Equal("That road is already there.", session.Status);
        Assert.Contains(block.Entries, entry => entry.X == 0 && entry.Y == 0);
        Assert.Contains(RoadGeometry.BorderConnections(block.Roads, block.Width, block.Height), point => point.X == 0 && point.Y == 0);
        Assert.Equal(CellKind.Empty, block.Get(0, 0).Kind);
    }


    [Fact]
    public void A_road_that_meets_another_road_has_no_round_end()
    {
        var roads = new[]
        {
            new RoadLine(0, 0, 10, 0, 6f),
            new RoadLine(4, 0, 4, 6, 6f),
        };
        var caps = RoadGeometry.Joints(roads);

        Assert.Contains(caps, joint => joint.X == 0 && joint.Y == 0);
        Assert.Contains(caps, joint => joint.X == 10 && joint.Y == 0);
        Assert.Contains(caps, joint => joint.X == 4 && joint.Y == 6);
        Assert.DoesNotContain(caps, joint => joint.X == 4 && joint.Y == 0);
    }

    [Fact]
    public void A_road_that_meets_the_border_is_marked_and_the_ring_corners_are_not()
    {
        var block = new BlockTemplate("edge", "Edge", 32, 32);
        Assert.True(block.AddRoad(new RoadLine(0, 10, 8, 10, SimConstants.LaneThicknessMeters)));

        var links = RoadGeometry.BorderConnections(block.Roads, block.Width, block.Height);
        Assert.Contains(links, point => point.X == 0 && point.Y == 10);
        Assert.DoesNotContain(links, point => point.X == 0 && point.Y == 0);
    }

    [Fact]
    public void Outside_connections_sit_every_96_metres_and_roads_may_meet_only_there()
    {
        Assert.Equal(32, RoadGeometry.ExternalConnectionCells);
        Assert.Equal(96, SimConstants.ExternalConnectionMeters);

        var wide = RoadGeometry.ExternalConnections(256, 128);
        Assert.Equal(24, wide.Count);
        Assert.Contains(wide, point => point.X == 0 && point.Y == 0);
        Assert.Contains(wide, point => point.X == 96 / 3 && point.Y == 0);
        Assert.Contains(wide, point => point.X == 256 && point.Y == 64);
        Assert.DoesNotContain(wide, point => point.X == 16 && point.Y == 0);
        Assert.DoesNotContain(wide, point => point.X == 40 && point.Y == 40);
        foreach (var point in wide)
            Assert.True(RoadGeometry.IsExternalConnection(point.X, point.Y, 256, 128));

        var odd = RoadGeometry.ExternalConnections(80, 60);
        Assert.Contains(odd, point => point.X == 80 && point.Y == 0);
        Assert.Contains(odd, point => point.X == 0 && point.Y == 32);
        Assert.DoesNotContain(odd, point => point.X == 80 && point.Y == 60);
        Assert.DoesNotContain(odd, point => point.X == 0 && point.Y == 16);

        Assert.True(RoadGeometry.TrySnapExternalConnection(-3f, 20f, 128, 96, out var snapX, out var snapY));
        Assert.Equal(0, snapX);
        Assert.Equal(32, snapY);
        Assert.True(RoadGeometry.TrySnapExternalConnection(47f, 0.4f, 128, 96, out snapX, out snapY));
        Assert.Equal(32, snapX);
        Assert.Equal(0, snapY);
        Assert.False(RoadGeometry.TrySnapExternalConnection(40f, 40f, 128, 96, out _, out _));

        var session = new EditorSession(new CityDocument(32, 32));
        var block = new BlockTemplate("gates", "Gates", 128, 96);
        session.AdoptLoaded(block, select: true);
        session.SetTool(PaintTool.RoadOne);

        Assert.True(session.TryRoadClick(0, 20));
        Assert.Equal(0, session.RoadOriginX);
        Assert.Equal(32, session.RoadOriginY);
        Assert.Contains(session.PreviewRoad(24, 32), road => road.X0 == 0 && road.Y0 == 32 && road.X1 == 24 && road.Y1 == 32);
        Assert.True(session.TryRoadClick(24, 32));
        Assert.Contains(block.Roads, road => road.X0 == 0 && road.Y0 == 32 && road.X1 == 24 && road.Y1 == 32);

        Assert.True(block.AddRoad(new RoadLine(20, 40, 70, 40, SimConstants.LaneThicknessMeters)));
        Assert.True(session.TryRoadClick(40, 40));
        Assert.Equal(40, session.RoadOriginX);
        Assert.Equal(40, session.RoadOriginY);
        Assert.Empty(session.PreviewRoad(-4, 40));
        Assert.False(session.TryRoadClick(-4, 40));
        Assert.Equal("Roads meet the outside only at a connection point.", session.Status);
        Assert.DoesNotContain(block.Roads, road => road.Y0 == 40 && road.X0 == 0);

        Assert.True(session.TryRoadClick(40, 40));
        Assert.True(session.TryRoadClick(40, 70));
        Assert.Contains(block.Roads, road => road.X0 == 40 && road.X1 == 40 && road.Y0 == 40 && road.Y1 == 70);
    }

    [Fact]
    public void A_road_cannot_make_an_intersection_with_more_than_four_ways()
    {
        var session = new EditorSession(new CityDocument(32, 32));
        var block = new BlockTemplate("cross", "Cross", 80, 60);
        session.AdoptLoaded(block, select: true);
        session.SetTool(PaintTool.RoadOne);

        Assert.True(session.TryRoadClick(0, 32));
        Assert.True(session.TryRoadClick(80, 32));
        Assert.True(session.TryRoadClick(32, 0));
        Assert.True(session.TryRoadClick(32, 60));
        Assert.Equal(4, RoadGeometry.Approaches(block.Roads, 32, 32));

        Assert.True(session.TryRoadClick(32, 32));
        Assert.Empty(session.PreviewRoad(48, 48));
        Assert.False(session.TryRoadClick(48, 48));
        Assert.Equal("An intersection can have at most four ways.", session.Status);
        Assert.Equal(4, RoadGeometry.Approaches(block.Roads, 32, 32));

        Assert.True(session.TryRoadClick(16, 32));
        Assert.True(session.TryRoadClick(16, 48));
        Assert.Equal(3, RoadGeometry.Approaches(block.Roads, 16, 32));

        Assert.True(session.TryRoadClick(0, 32));
        Assert.True(session.TryRoadClick(16, 48));
        Assert.Equal(4, RoadGeometry.Approaches(block.Roads, 0, 32));
        Assert.True(session.TryRoadClick(0, 32));
        Assert.Empty(session.PreviewRoad(16, 16));
        Assert.False(session.TryRoadClick(16, 16));
        Assert.Equal("An intersection can have at most four ways.", session.Status);
    }

    [Fact]
    public void A_diagonal_can_leave_the_middle_connection_beside_a_straight_road()
    {
        var session = new EditorSession(new CityDocument(128, 128));
        var block = session.CreateTemplate("Middle", 128);
        session.SetTool(PaintTool.RoadOne);

        Assert.True(session.TryRoadClick(0, 64));
        Assert.True(session.TryRoadClick(24, 64));
        Assert.Contains(block.Roads, road => road.X0 == 0 && road.Y0 == 64 && road.X1 == 24 && road.Y1 == 64);

        Assert.True(session.TryRoadClick(0, 64));
        Assert.Contains(session.PreviewRoad(16, 80), road => road.X0 == 0 && road.Y0 == 64 && road.X1 == 16 && road.Y1 == 80);
        Assert.True(session.TryRoadClick(16, 80));
        Assert.Contains(block.Roads, road => road.X0 == 0 && road.Y0 == 64 && road.X1 == 16 && road.Y1 == 48);
        Assert.Contains(block.Roads, road => road.X0 == 0 && road.Y0 == 64 && road.X1 == 16 && road.Y1 == 80);
        Assert.Equal(5, RoadGeometry.Approaches(block.Roads, 0, 64));

        Assert.True(session.TryRoadClick(0, 32));
        Assert.True(session.TryRoadClick(16, 32));
        Assert.True(session.TryRoadClick(0, 32));
        Assert.True(session.TryRoadClick(16, 48));
        Assert.Equal(4, RoadGeometry.Approaches(block.Roads, 0, 32));
        Assert.True(session.TryRoadClick(0, 32));
        Assert.Empty(session.PreviewRoad(16, 16));
        Assert.False(session.TryRoadClick(16, 16));
        Assert.Equal("An intersection can have at most four ways.", session.Status);
    }

    [Fact]
    public void The_road_network_is_saved_as_nodes_and_typed_edges()
    {
        var directory = Path.Combine(Path.GetTempPath(), "megablock-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var session = new EditorSession(new CityDocument(32, 32));
            var block = new BlockTemplate(Guid.NewGuid().ToString("N"), "Graph", 32, 32);
            session.AdoptLoaded(block, select: true);
            Assert.True(block.AddRoad(new RoadLine(0, 8, 16, 8, 9f, "arterial")));
            Assert.True(block.AddRoad(new RoadLine(8, 8, 8, 18, 6f, "lane")));

            var gate = Assert.Single(block.Network.Nodes, node => node.X == 0 && node.Y == 8);
            var crossing = Assert.Single(block.Network.Nodes, node => node.X == 8 && node.Y == 8);
            Assert.True(gate.Outside);
            Assert.False(crossing.Outside);
            Assert.Contains(block.Network.Edges, edge => edge.Type == "arterial" && edge.ThicknessMeters == 9f && (edge.From == gate.Id || edge.To == gate.Id));
            Assert.Contains(block.Network.Edges, edge => edge.Type == "lane" && (edge.From == crossing.Id || edge.To == crossing.Id));
            Assert.DoesNotContain(block.Network.Nodes, node => node.X == 0 && node.Y == 0 && !node.Outside);

            ProjectStore.Save(session, directory);
            var saved = File.ReadAllText(Path.Combine(directory, "templates", block.Id + ".json"));
            Assert.Contains("\"network\"", saved);
            Assert.Contains("\"outside\": true", saved);
            Assert.Contains("\"type\": \"arterial\"", saved);
            Assert.DoesNotContain("\"roads\"", saved);

            var loaded = ProjectStore.Load(directory).Session.Library.Find(block.Id)!;
            Assert.Equal(block.Network.Nodes.Count, loaded.Network.Nodes.Count);
            Assert.Equal(block.Network.Edges.Count, loaded.Network.Edges.Count);
            Assert.Contains(loaded.Network.Nodes, node => node.X == 0 && node.Y == 8 && node.Outside);
            Assert.Contains(loaded.Network.Edges, edge => edge.Type == "arterial");

            File.WriteAllText(Path.Combine(directory, "templates", "legacy.json"), """
                {
                  "version": 1,
                  "id": "legacy",
                  "name": "Legacy",
                  "width": 4,
                  "height": 4,
                  "cells": [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0],
                  "roads": [{ "x0": 0, "y0": 2, "x1": 4, "y1": 2, "thickness": 6, "design": "lane" }]
                }
                """);
            var legacy = ProjectStore.Load(directory).Session.Library.Find("legacy")!;
            Assert.Contains(legacy.Network.Nodes, node => node.X == 0 && node.Y == 2 && node.Outside);
            Assert.Contains(legacy.Network.Nodes, node => node.X == 4 && node.Y == 2 && node.Outside);
            Assert.Contains(legacy.Network.Edges, edge => edge.Type == "lane" && edge.ThicknessMeters == 6f);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Road_clicks_commit_a_straight_run()
    {
        var session = new EditorSession(new CityDocument(16, 16));
        var block = session.CreateTemplate("Street", 128);
        session.SetTool(PaintTool.RoadOne);
        Assert.True(session.TryRoadClick(0, 32));
        Assert.True(session.HasRoadOrigin);
        Assert.Empty(Drawn(block));

        Assert.True(session.TryRoadClick(6, 32));
        Assert.False(session.HasRoadOrigin);
        var line = Assert.Single(block.Roads, road => road.X0 == 0 && road.Y0 == 32 && road.X1 == 6 && road.Y1 == 32);
        Assert.Equal(SimConstants.LaneThicknessMeters, line.ThicknessMeters);
        Assert.Equal(RoadGeometry.Mirrors(line, block.Width, block.Mirror).Count(), Drawn(block).Count);
        Assert.All(block.Cells, cell => Assert.Equal(CellKind.Empty, cell.Kind));
        session.EndStroke();
        Assert.Equal(RoadGeometry.Capacity(block.Roads), block.Stats.RoadCapacityPerHour, 3);

        session.SetTool(PaintTool.RoadTwo);
        Assert.True(session.TryRoadClick(4, 32));
        Assert.Contains(session.PreviewRoad(12, 32), road => road.ThicknessMeters == SimConstants.TwoLaneThicknessMeters && road.Y0 == 32 && road.Y1 == 32);
        Assert.True(session.TryRoadClick(12, 32));
        Assert.Contains(block.Roads, road => road.ThicknessMeters == SimConstants.TwoLaneThicknessMeters && road.X0 == 4 && road.Y0 == 32 && road.X1 == 12);
    }

    [Fact]
    public void Crossing_two_lane_roads_updates_the_overlap_and_keeps_road_capacity()
    {
        var session = new EditorSession(new CityDocument(8, 8));
        var block = new BlockTemplate("crossing", "Crossing", 80, 70);
        session.AdoptLoaded(block, select: true);
        Assert.True(block.AddRoad(new RoadLine(0, 40, 30, 40, SimConstants.TwoLaneThicknessMeters)));
        TemplateMath.Recompute(block, session.Library);
        Assert.DoesNotContain(RoadGeometry.Junctions(block.Roads), point => point.X == 20 && point.Y == 40);
        Assert.Equal(RingCapacity(80, 70) + 30 * 2 * SimConstants.RoadVehiclesPerHourPerCell, block.Stats.RoadCapacityPerHour, 3);

        Assert.True(block.AddRoad(new RoadLine(20, 10, 20, 40, SimConstants.TwoLaneThicknessMeters)));
        TemplateMath.Recompute(block, session.Library);
        Assert.Contains(RoadGeometry.Junctions(block.Roads), point => point.X == 20 && point.Y == 40);
        Assert.Equal(RingCapacity(80, 70) + 60 * 2 * SimConstants.RoadVehiclesPerHourPerCell, block.Stats.RoadCapacityPerHour, 3);
        Assert.All(block.Cells, cell => Assert.NotEqual(CellKind.Intersection, cell.Kind));

        Assert.True(session.TryErase(15, 40));
        Assert.Contains(Drawn(block), road => road.X0 == 20 && road.Y0 == 40 && road.X1 == 30 && road.Y1 == 40);
        Assert.Contains(Drawn(block), road => road.X0 == 20 && road.X1 == 20 && road.Y0 == 10 && road.Y1 == 40);
        Assert.Contains(RoadGeometry.Junctions(block.Roads), point => point.X == 20 && point.Y == 40);

        Assert.True(session.TryErase(25, 40));
        Assert.Single(Drawn(block));
        Assert.DoesNotContain(RoadGeometry.Junctions(block.Roads), point => point.X == 20 && point.Y == 40);
    }



    [Fact]
    public void A_road_click_outside_the_block_starts_on_the_nearest_border()
    {
        var session = new EditorSession(new CityDocument(32, 32));
        var block = new BlockTemplate("edge", "Edge", 80, 60);
        session.AdoptLoaded(block, select: true);
        session.SetTool(PaintTool.RoadOne);

        Assert.True(session.TryRoadClick(-6, 20));
        Assert.Equal(0, session.RoadOriginX);
        Assert.Equal(32, session.RoadOriginY);
        Assert.Contains(session.PreviewRoad(12, 32), road => road.X0 == 0 && road.Y0 == 32 && road.X1 == 12 && road.Y1 == 32);
        session.CancelRoad();

        Assert.True(session.TryRoadClick(40, -9));
        Assert.Equal(32, session.RoadOriginX);
        Assert.Equal(0, session.RoadOriginY);
        Assert.Contains(session.PreviewRoad(32, 16), road => road.X0 == 32 && road.Y0 == 0 && road.X1 == 32 && road.Y1 == 16);
        session.CancelRoad();

        Assert.True(session.TryRoadClick(200, 33));
        Assert.Equal(80, session.RoadOriginX);
        Assert.Equal(32, session.RoadOriginY);
        Assert.Contains(session.PreviewRoad(60, 32), road => road.X0 == 60 && road.Y0 == 32 && road.X1 == 80 && road.Y1 == 32);
        session.CancelRoad();

        Assert.True(session.TryRoadClick(-4, 70));
        Assert.Equal(0, session.RoadOriginX);
        Assert.Equal(60, session.RoadOriginY);
        Assert.Contains(session.PreviewRoad(20, 40), road => road.X0 == 0 && road.Y0 == 60 && road.X1 == 20 && road.Y1 == 40);
        session.CancelRoad();

        Assert.False(RoadGeometry.TryNearestBorder(10, 20, 80, 60, out _, out _));
        Assert.True(RoadGeometry.TryNearestBorder(-0.6f, 10.6f, 80, 60, out var x, out var y));
        Assert.Equal(0, x);
        Assert.Equal(11, y);
        Assert.False(session.TryRoadClick(10, 20));
    }

    [Fact]
    public void A_road_can_start_anywhere_on_an_existing_road()
    {
        var session = new EditorSession(new CityDocument(32, 32));
        var block = new BlockTemplate("wide", "Wide", 80, 60);
        session.AdoptLoaded(block, select: true);
        session.SetTool(PaintTool.RoadOne);

        Assert.True(session.TryRoadClick(24, 1));
        Assert.Equal(32, session.RoadOriginX);
        Assert.Equal(0, session.RoadOriginY);
        session.CancelRoad();

        Assert.True(session.TryRoadClick(24, -1));
        Assert.Equal(32, session.RoadOriginX);
        Assert.Equal(0, session.RoadOriginY);
        session.CancelRoad();
        Assert.False(session.TryRoadClick(24, 3));

        session.SetTool(PaintTool.RoadTwo);
        Assert.True(session.TryRoadClick(0, 32));
        Assert.True(session.TryRoadClick(40, 32));
        Assert.True(session.TryRoadClick(18, 31));
        Assert.Equal(18, session.RoadOriginX);
        Assert.Equal(32, session.RoadOriginY);
        session.CancelRoad();
        Assert.True(session.TryRoadClick(41, 32));
        Assert.Equal(40, session.RoadOriginX);
        Assert.Equal(32, session.RoadOriginY);
        session.CancelRoad();
        Assert.False(session.TryRoadClick(18, 34));

        Assert.True(block.AddRoad(new RoadLine(10, 20, 50, 20, SimConstants.LaneThicknessMeters)));
        session.SetTool(PaintTool.RoadOne);
        Assert.False(session.TryRoadClick(18, 21));
        Assert.False(session.HasRoadOrigin);
    }

    [Fact]
    public void A_road_end_snaps_to_the_centerline_of_the_road_it_lands_on()
    {
        var session = new EditorSession(new CityDocument(32, 32));
        var block = new BlockTemplate("join", "Join", 80, 60);
        session.AdoptLoaded(block, select: true);
        session.SetTool(PaintTool.RoadTwo);
        Assert.True(session.TryRoadClick(32, 0));
        Assert.True(session.TryRoadClick(32, 60));

        session.SetTool(PaintTool.RoadOne);
        Assert.True(session.TryRoadClick(0, 32));
        Assert.Contains(session.PreviewRoad(33, 32), road => road.X0 == 0 && road.Y0 == 32 && road.X1 == 32 && road.Y1 == 32);
        Assert.True(session.TryRoadClick(33, 32));
        Assert.Contains(block.Roads, road => road.X0 == 0 && road.Y0 == 32 && road.X1 == 32 && road.Y1 == 32 && road.ThicknessMeters == SimConstants.LaneThicknessMeters);

        Assert.True(session.TryRoadClick(8, 32));
        Assert.Contains(session.PreviewRoad(48, 32), road => road.X1 == 48 && road.Y0 == 32 && road.Y1 == 32);
        Assert.True(session.TryRoadClick(48, 32));
        Assert.Contains(block.Roads, road => road.X0 == 0 && road.Y0 == 32 && road.X1 == 32 && road.Y1 == 32);
        Assert.Contains(block.Roads, road => road.X0 == 32 && road.Y0 == 32 && road.X1 == 48 && road.Y1 == 32);
    }

    [Fact]
    public void A_road_stops_at_the_block_border()
    {
        var session = new EditorSession(new CityDocument(8, 8));
        var block = new BlockTemplate("edge", "Edge", 80, 70);
        session.AdoptLoaded(block, select: true);
        session.SetTool(PaintTool.RoadOne);

        Assert.True(session.TryRoadClick(0, 32));
        Assert.Contains(session.PreviewRoad(200, 36), road => road.X0 == 0 && road.Y0 == 32 && road.X1 == 80 && road.Y1 == 32);
        Assert.True(session.TryRoadClick(200, 36));
        Assert.Contains(block.Roads, road => road.X0 == 0 && road.Y0 == 32 && road.X1 == 80 && road.Y1 == 32);

        Assert.True(session.TryRoadClick(32, 32));
        Assert.Contains(session.PreviewRoad(28, -30), road => road.X0 == 32 && road.Y0 == 0 && road.X1 == 32 && road.Y1 == 32);
        Assert.True(session.TryRoadClick(28, -30));
        Assert.Contains(block.Roads, road => road.X0 == 32 && road.Y0 == 0 && road.X1 == 32 && road.Y1 == 32);

        Assert.True(session.TryRoadClick(16, 32));
        Assert.Empty(session.PreviewRoad(16, -8));
        Assert.False(session.TryRoadClick(16, -8));
        Assert.Equal("Roads meet the outside only at a connection point.", session.Status);
    }

    [Fact]
    public void Diagonal_zoneable_reach_is_measured_square_to_the_road()
    {
        var block = new BlockTemplate("gap", "Gap", 140, 140);
        Assert.True(block.AddRoad(new RoadLine(40, 40, 90, 90, SimConstants.LaneThicknessMeters)));

        Assert.True(block.IsZoneable(49, 71));
        Assert.True(block.IsZoneable(48, 72));
        Assert.False(block.IsZoneable(46, 74));

        var straight = new BlockTemplate("flat", "Flat", 80, 80);
        Assert.True(straight.AddRoad(new RoadLine(20, 40, 60, 40, SimConstants.LaneThicknessMeters)));
        Assert.True(straight.IsZoneable(40, 23));
        Assert.False(straight.IsZoneable(40, 22));

        var wide = new BlockTemplate("wide", "Wide", 80, 80);
        Assert.True(wide.AddRoad(new RoadLine(20, 20, 30, 30, SimConstants.TwoLaneThicknessMeters)));
        Assert.False(wide.IsZoneable(21, 20));
        Assert.True(wide.IsZoneable(22, 20));
    }

    [Fact]
    public void A_zone_beside_a_diagonal_road_fills_past_the_orthogonal_rays()
    {
        var session = new EditorSession(new CityDocument(128, 128));
        var block = session.CreateTemplate("Gap", 128);
        Assert.True(block.AddRoad(new RoadLine(34, 50, 70, 86, SimConstants.LaneThicknessMeters)));
        Assert.True(block.IsZoneable(39, 77));
        Assert.False(block.IsZoneable(32, 84));

        session.SetTool(PaintTool.Building);
        Assert.True(session.TryFillZone(39.5f, 77.5f));
        Assert.True(block.ZoneCovers(39.5f, 77.5f));
        Assert.True(block.ZoneCovers(42.5f, 74.5f));
        Assert.False(block.ZoneCovers(32.5f, 84.5f));
    }

    [Theory]
    [InlineData(3f, 23, true)]
    [InlineData(3f, 22, false)]
    [InlineData(6f, 23, true)]
    [InlineData(6f, 22, false)]
    [InlineData(9f, 22, true)]
    [InlineData(9f, 21, false)]
    [InlineData(12f, 22, true)]
    [InlineData(12f, 21, false)]
    public void Zoneable_depth_rounds_the_road_half_width_up(float thickness, int cellY, bool zoneable)
    {
        var block = new BlockTemplate("reach", "Reach", 80, 80);
        Assert.True(block.AddRoad(new RoadLine(0, 40, 80, 40, thickness)));
        Assert.Equal(zoneable, block.IsZoneable(40, cellY));
    }

    [Fact]
    public void Thickness_changes_which_cells_are_zoned_without_counting_cells()
    {
        var thin = new BlockTemplate("thin", "Thin", 80, 80);
        Assert.True(thin.AddRoad(new RoadLine(20, 40, 28, 40, SimConstants.LaneThicknessMeters)));
        Assert.False(thin.IsZoneable(23, 40));
        Assert.False(thin.IsZoneable(23, 39));
        Assert.True(thin.IsZoneable(23, 41));
        Assert.True(thin.IsZoneable(23, 38));
        var diagonal = new BlockTemplate("diag", "Diag", 80, 80);
        Assert.True(diagonal.AddRoad(new RoadLine(20, 20, 60, 60, SimConstants.LaneThicknessMeters)));
        Assert.True(diagonal.IsZoneable(21, 20));

        var thick = new BlockTemplate("thick", "Thick", 80, 80);
        Assert.True(thick.AddRoad(new RoadLine(20, 40, 28, 40, SimConstants.TwoLaneThicknessMeters)));
        Assert.False(thick.IsZoneable(23, 40));
        Assert.False(thick.IsZoneable(23, 39));
        Assert.True(thick.IsZoneable(23, 41));
        Assert.True(thick.IsZoneable(23, 38));
        var ring = RingCapacity(80, 80);
        Assert.Equal(ring + 8 * 2 * SimConstants.RoadVehiclesPerHourPerCell, RoadGeometry.Capacity(thick.Roads), 3);
        Assert.Equal((RoadGeometry.Capacity(thin.Roads) - ring) * 2, RoadGeometry.Capacity(thick.Roads) - ring, 3);
    }

    [Fact]
    public void A_road_snaps_to_an_edge_or_a_diagonal_between_corners()
    {
        Assert.Equal((10, 0), RoadStroke.Project(0, 0, 10, 2));
        Assert.Equal((0, 10), RoadStroke.Project(0, 0, 2, 10));
        Assert.Equal((10, 10), RoadStroke.Project(0, 0, 10, 10));

        var block = new BlockTemplate("snap", "Snap", 16, 12);
        Assert.True(RoadGeometry.TryLine(1, 2, 9, 3, block.Width, block.Height, SimConstants.LaneThicknessMeters, out var flat));
        Assert.Equal(new RoadLine(1, 2, 9, 2, SimConstants.LaneThicknessMeters), flat);
        Assert.False(RoadGeometry.TryLine(1, 2, 1, 2, block.Width, block.Height, SimConstants.LaneThicknessMeters, out _));
        Assert.False(RoadGeometry.TryLine(-1, 2, 4, 2, block.Width, block.Height, SimConstants.LaneThicknessMeters, out _));
    }

    [Fact]
    public void Collinear_roads_merge_and_a_narrower_road_stops_at_a_wider_one()
    {
        var block = new BlockTemplate("join", "Join", 80, 60);
        Assert.True(block.AddRoad(new RoadLine(0, 10, 6, 10, SimConstants.LaneThicknessMeters)));
        Assert.True(block.AddRoad(new RoadLine(6, 10, 12, 10, SimConstants.LaneThicknessMeters)));
        Assert.Equal(new RoadLine(0, 10, 12, 10, SimConstants.LaneThicknessMeters), Assert.Single(Drawn(block)));

        Assert.True(block.AddRoad(new RoadLine(14, 10, 18, 10, SimConstants.LaneThicknessMeters)));
        Assert.Equal(2, Drawn(block).Count);

        Assert.True(block.AddRoad(new RoadLine(0, 0, 4, 4, SimConstants.LaneThicknessMeters)));
        Assert.True(block.AddRoad(new RoadLine(4, 4, 8, 8, SimConstants.LaneThicknessMeters)));
        Assert.Contains(block.Roads, road => road.X0 == 0 && road.Y0 == 0 && road.X1 == 8 && road.Y1 == 8);
        Assert.True(block.AddRoad(new RoadLine(0, 8, 4, 4, SimConstants.LaneThicknessMeters)));
        Assert.True(block.AddRoad(new RoadLine(4, 4, 8, 0, SimConstants.LaneThicknessMeters)));
        Assert.Contains(block.Roads, road => road.X0 == 0 && road.Y0 == 8 && road.X1 == 4 && road.Y1 == 4);
        Assert.Contains(block.Roads, road => road.X0 == 4 && road.Y0 == 4 && road.X1 == 8 && road.Y1 == 0);

        Assert.True(block.AddRoad(new RoadLine(0, 20, 10, 20, SimConstants.TwoLaneThicknessMeters)));
        Assert.False(block.AddRoad(new RoadLine(2, 20, 6, 20, SimConstants.LaneThicknessMeters)));
        Assert.True(block.AddRoad(new RoadLine(4, 20, 16, 20, SimConstants.LaneThicknessMeters)));
        Assert.Contains(block.Roads, road => road.ThicknessMeters == SimConstants.TwoLaneThicknessMeters && road.X0 == 0 && road.X1 == 10 && road.Y0 == 20);
        Assert.Contains(block.Roads, road => road.ThicknessMeters == SimConstants.LaneThicknessMeters && road.X0 == 10 && road.X1 == 16 && road.Y0 == 20);
        Assert.DoesNotContain(block.Roads, road => road.ThicknessMeters == SimConstants.LaneThicknessMeters && road.Y0 == 20 && road.X0 < 10);

        Assert.True(block.AddRoad(new RoadLine(0, 30, 16, 30, SimConstants.LaneThicknessMeters)));
        Assert.True(block.AddRoad(new RoadLine(6, 30, 10, 30, SimConstants.TwoLaneThicknessMeters)));
        Assert.Contains(block.Roads, road => road.ThicknessMeters == SimConstants.LaneThicknessMeters && road.X0 == 0 && road.X1 == 6 && road.Y0 == 30);
        Assert.Contains(block.Roads, road => road.ThicknessMeters == SimConstants.LaneThicknessMeters && road.X0 == 10 && road.X1 == 16 && road.Y0 == 30);
        Assert.Contains(block.Roads, road => road.ThicknessMeters == SimConstants.TwoLaneThicknessMeters && road.X0 == 6 && road.X1 == 10 && road.Y0 == 30);

        Assert.True(block.AddRoad(new RoadLine(8, 0, 8, 12, SimConstants.LaneThicknessMeters)));
        Assert.Contains(block.Roads, road => road.X0 == 8 && road.X1 == 8 && road.Y0 == 0);
        Assert.Contains(block.Roads, road => road.X0 == 8 && road.X1 == 8 && road.Y1 == 12);

        var session = new EditorSession(new CityDocument(128, 128));
        var square = session.CreateTemplate("Joined", 128);
        session.SetTool(PaintTool.RoadOne);
        Assert.True(session.TryRoadClick(0, 32));
        Assert.True(session.TryRoadClick(16, 32));
        Assert.True(session.TryRoadClick(16, 32));
        Assert.True(session.TryRoadClick(32, 32));
        var joined = new RoadLine(0, 32, 32, 32, SimConstants.LaneThicknessMeters);
        Assert.Equal(RoadGeometry.Mirrors(joined, square.Width, square.Mirror).Count(), Drawn(square).Count);
        Assert.Contains(square.Roads, road => road == joined);

        session.SetTool(PaintTool.RoadTwo);
        Assert.True(session.TryRoadClick(0, 64));
        Assert.True(session.TryRoadClick(30, 64));
        session.SetTool(PaintTool.RoadOne);
        Assert.True(session.TryRoadClick(24, 64));
        Assert.Contains(session.PreviewRoad(36, 64), road => road.X0 == 30 && road.X1 == 36 && road.Y0 == 64 && road.Y1 == 64);
        Assert.DoesNotContain(session.PreviewRoad(36, 64), road => road.Y0 == 64 && road.Y1 == 64 && road.X0 < 30);
        Assert.True(session.TryRoadClick(36, 64));
        Assert.Contains(square.Roads, road => road.ThicknessMeters == SimConstants.LaneThicknessMeters && road.X0 == 30 && road.X1 == 36 && road.Y0 == 64);
        Assert.DoesNotContain(square.Roads, road => road.ThicknessMeters == SimConstants.LaneThicknessMeters && road.Y0 == 64 && road.X0 < 30);
    }

    [Fact]
    public void A_deeper_zone_keeps_the_shallower_stretch_beside_it()
    {
        var block = new BlockTemplate("depth", "Depth", 80, 80);
        Assert.True(block.AddRoad(new RoadLine(20, 20, 20, 70, SimConstants.TwoLaneThicknessMeters)));
        for (var y = 24; y <= 40; y++)
        {
            for (var x = 21; x <= 32; x++)
                block.SetCell(x, y, Cell.Building(1, BuildingUse.Residential));
        }

        for (var y = 42; y <= 50; y++)
        {
            for (var x = 21; x <= 36; x++)
                block.SetCell(x, y, Cell.Building(1, BuildingUse.Residential));
        }

        var edges = RoadGeometry.Pieces(block)
            .Select(piece => piece.Polygon.Max(point => point.X))
            .OrderBy(edge => edge)
            .ToArray();
        Assert.Equal(new[] { 33f, 37f }, edges);

        for (var y = 42; y <= 50; y++)
        {
            for (var x = 21; x <= 36; x++)
                block.SetCell(x, y, Cell.Empty);
        }

        Assert.Equal(33f, Assert.Single(RoadGeometry.Pieces(block)).Polygon.Max(point => point.X));
    }

    [Fact]
    public void Measure_reports_straight_and_diagonal_lengths_without_editing()
    {
        var session = new EditorSession(new CityDocument(128, 128));
        var block = session.CreateTemplate("Tape", 128);
        Assert.Equal(PaintTool.Measure, session.Tool);

        Assert.True(session.TryMeasureClick(2, 4));
        Assert.True(session.TryPreviewMeasure(10, 5, out var preview));
        Assert.Equal(new MeasureSegment(2, 4, 10, 4), preview);
        Assert.Equal("24 m", preview.Label);

        Assert.True(session.TryMeasureClick(6, 8));
        var diagonal = session.MeasureLine!.Value;
        Assert.Equal(new MeasureSegment(2, 4, 6, 8), diagonal);
        Assert.Equal(4 * SimConstants.CellSizeMeters * MathF.Sqrt(2), diagonal.Meters, 3);
        Assert.Equal("17.0 m", diagonal.Label);
        Assert.Empty(Drawn(block));

        Assert.True(session.TryMeasureClick(2, 4));
        Assert.True(session.TryMeasureClick(100, 20));
        Assert.Equal(new MeasureSegment(2, 4, 100, 4), session.MeasureLine);
        Assert.Equal("294 m", session.MeasureLine.Value.Label);

        session.SetTool(PaintTool.Empty);
        session.UseMeasure();
        Assert.Equal(PaintTool.Measure, session.Tool);
        Assert.Null(session.MeasureLine);
        Assert.Empty(Drawn(block));

        var map = new EditorSession(new CityDocument(512, 512));
        map.SetMode(EditorMode.City);
        map.UseMeasure();
        Assert.True(map.TryMeasureClick(10, 20));
        Assert.Equal(0, map.MeasureOriginX);
        Assert.Equal(0, map.MeasureOriginY);
        Assert.True(map.TryPreviewMeasure(200, 90, out var mapPreview));
        Assert.Equal(new MeasureSegment(0, 0, 256, 128), mapPreview);
        Assert.True(map.TryMeasureClick(200, 90));
        Assert.Equal(mapPreview, map.MeasureLine);
        var span = MathF.Sqrt(256f * 256f + 128f * 128f) * SimConstants.CellSizeMeters;
        Assert.Equal(span, map.MeasureLine!.Value.Meters, 3);
    }

    [Fact]
    public void Cell_pack_roundtrip()
    {
        var cell = Cell.Building(12, BuildingUse.Mixed);
        Assert.Equal(cell, Cell.Unpack(cell.Pack()));
        Assert.Equal(Cell.Road, Cell.Unpack(Cell.Road.Pack()));
        Assert.Equal(Cell.Intersection, Cell.Unpack(Cell.Intersection.Pack()));
        Assert.Equal(CellKind.Empty, Cell.Unpack(999).Kind);
    }

    [Fact]
    public void Switching_mirror_mode_does_not_rewrite_roads_already_drawn()
    {
        var session = new EditorSession(new CityDocument(128, 128));
        var block = session.CreateTemplate("Quad", 128);
        session.SetMirror(MirrorMode.Four);
        session.SetTool(PaintTool.RoadOne);

        Assert.True(session.TryRoadClick(0, 32));
        Assert.Contains(session.PreviewRoad(20, 32), road => road.X0 == 0 && road.Y0 == 32 && road.X1 == 20 && road.Y1 == 32);
        Assert.Equal(4, session.PreviewRoad(20, 32).Count);
        Assert.True(session.TryRoadClick(20, 32));
        Assert.Equal(4, Drawn(block).Count);
        Assert.Contains(block.Roads, road => road.X0 == 0 && road.Y0 == 32 && road.X1 == 20 && road.Y1 == 32);
        Assert.Contains(block.Roads, road => road.X0 == 108 && road.Y0 == 32 && road.X1 == 128 && road.Y1 == 32);
        Assert.DoesNotContain(block.Roads, road => road.Y0 == 10 && road.Y1 == 20);

        Assert.True(session.TryRoadClick(0, 64));
        Assert.Contains(session.PreviewRoad(80, 64), road => road.X0 == 0 && road.Y0 == 64 && road.X1 == 64 && road.Y1 == 64);
        Assert.True(session.TryRoadClick(80, 64));
        Assert.Contains(block.Roads, road => road.Y0 == 64 && road.Y1 == 64 && road.X0 == 0 && road.X1 == 64);
        Assert.Contains(block.Roads, road => road.Y0 == 64 && road.Y1 == 64 && road.X0 == 64 && road.X1 == 128);
        Assert.DoesNotContain(block.Roads, road => road.X0 == 40 && road.X1 == 40 && road.Y0 == 10 && road.Y1 == 64);

        Assert.Equal(MirrorMode.Four, block.Mirror);
        session.SetMirror(MirrorMode.Eight);
        Assert.Equal(MirrorMode.Four, session.Mirror);
        Assert.Equal(MirrorMode.Four, block.Mirror);

        Assert.True(session.TryRoadClick(4, 32));
        Assert.True(session.TryRoadClick(4, 16));
        Assert.Contains(block.Roads, road => road.X0 == 4 && road.Y0 == 16 && road.X1 == 4 && road.Y1 == 32);
        Assert.Contains(block.Roads, road => road.X0 == 124 && road.Y0 == 16 && road.X1 == 124 && road.Y1 == 32);
        Assert.DoesNotContain(block.Roads, road => road.X0 == 16 && road.Y0 == 4 && road.X1 == 32 && road.Y1 == 4);
        Assert.Contains(block.Roads, road => road.Y0 == 64 && road.Y1 == 64 && road.X0 == 0);
        Assert.Contains(block.Roads, road => road.Y0 == 64 && road.Y1 == 64 && road.X1 == 128);
    }

    [Fact]
    public void A_zone_face_is_the_reach_on_one_side_of_a_road()
    {
        var layout = ZoneGeometry.Build(80, 70, new[] { new RoadLine(10, 40, 50, 40, SimConstants.LaneThicknessMeters) });
        var above = layout.Hit(30, 48);
        var below = layout.Hit(30, 32);
        Assert.NotNull(above);
        Assert.NotNull(below);
        Assert.NotSame(above, below);
        Assert.Equal(40 * 17, above!.Area, 1);
        Assert.Equal(40 * 17, below!.Area, 1);
        Assert.Null(layout.Hit(30, 60));
        Assert.Null(layout.Hit(5, 48));
        Assert.False(above.HasHoles);
        Assert.NotEmpty(above.Triangles);
    }

    [Fact]
    public void A_loop_of_roads_leaves_a_hole_in_the_zoneable_ring()
    {
        var roads = new[]
        {
            new RoadLine(20, 20, 100, 20, SimConstants.LaneThicknessMeters),
            new RoadLine(100, 20, 100, 100, SimConstants.LaneThicknessMeters),
            new RoadLine(100, 100, 20, 100, SimConstants.LaneThicknessMeters),
            new RoadLine(20, 100, 20, 20, SimConstants.LaneThicknessMeters),
        };
        var layout = ZoneGeometry.Build(120, 120, roads);
        Assert.Null(layout.Hit(60, 60));
        var inner = layout.Hit(60, 25);
        var below = layout.Hit(60, 10);
        var left = layout.Hit(10, 60);
        Assert.NotNull(inner);
        Assert.NotNull(below);
        Assert.NotNull(left);
        Assert.NotSame(inner, below);
        Assert.NotSame(below, left);
        Assert.True(inner!.HasHoles);
        Assert.False(below!.HasHoles);
        Assert.False(inner.Contains(60, 60));
        Assert.True(inner.Contains(60, 25));
        Assert.Equal(80 * 80 - 46 * 46, inner.Area, 2);
        double triangleArea = 0;
        foreach (var triangle in inner.Triangles)
        {
            var (a, b, c) = (triangle[0], triangle[1], triangle[2]);
            triangleArea += Math.Abs((b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X)) * 0.5;
        }

        Assert.Equal(inner.Area, triangleArea, 2);
    }

    [Fact]
    public void A_surveyor_line_stops_at_the_next_road_and_splits_the_zone()
    {
        var session = new EditorSession(new CityDocument(128, 128));
        var block = new BlockTemplate("split", "Split", 80, 60);
        session.AdoptLoaded(block, select: true);
        Assert.True(block.AddRoad(new RoadLine(0, 40, 50, 40, SimConstants.LaneThicknessMeters)));
        Assert.True(block.AddRoad(new RoadLine(0, 20, 50, 20, SimConstants.LaneThicknessMeters)));
        Assert.Equal(block.ZoneLayout.HitIndex(25, 30), block.ZoneLayout.HitIndex(35, 30));

        session.SetTool(PaintTool.Survey);
        Assert.False(session.TrySurveyClick(30, 30));
        Assert.False(session.HasSurveyOrigin);
        Assert.True(session.TrySurveyClick(30, 40));
        var approaching = session.PreviewSurvey(30, 30);
        Assert.Contains(approaching, line => line.X0 == 30 && line.X1 == 30 && Math.Min(line.Y0, line.Y1) == 30 && Math.Max(line.Y0, line.Y1) == 40);
        Assert.False(session.TrySurveyClick(30, 30));
        Assert.Empty(block.Surveys);
        Assert.True(session.HasSurveyOrigin);
        var preview = session.PreviewSurvey(30, 5);
        Assert.Contains(preview, line => Math.Min(line.Y0, line.Y1) == 5 && Math.Max(line.Y0, line.Y1) == 40 && line.X0 == 30 && line.X1 == 30);
        Assert.False(session.TrySurveyClick(30, 5));
        Assert.Empty(block.Surveys);
        Assert.True(session.HasSurveyOrigin);
        Assert.True(session.TrySurveyClick(30, 20));
        Assert.Single(block.Surveys);
        Assert.Contains(block.Surveys, line => line.X0 == 30 && line.X1 == 30 && line.Y0 == 20 && line.Y1 == 40);
        Assert.NotEqual(block.ZoneLayout.HitIndex(25, 30), block.ZoneLayout.HitIndex(35, 30));

        session.SetTool(PaintTool.Building);
        session.BuildingUse = BuildingUse.Residential;
        Assert.True(session.TryFillZone(25, 30));
        session.BuildingUse = BuildingUse.Office;
        Assert.True(session.TryFillZone(35, 30));
        Assert.Equal(BuildingUse.Residential, block.FilledZones().Single(zone => zone.Face.Contains(25, 30)).Use);
        Assert.Equal(BuildingUse.Office, block.FilledZones().Single(zone => zone.Face.Contains(35, 30)).Use);
        Assert.False(block.FilledZones().Single(zone => zone.Face.Contains(25, 30)).Face.Contains(35, 30));

        session.SetTool(PaintTool.Empty);
        Assert.True(session.TryErasePoint(30, 30));
        Assert.Empty(block.Surveys);
        Assert.Equal(block.ZoneLayout.HitIndex(25, 30), block.ZoneLayout.HitIndex(35, 30));
        Assert.False(block.ZoneCovers(25, 30));
        Assert.False(block.ZoneCovers(35, 30));
    }

    [Fact]
    public void Removing_a_surveyor_line_between_the_same_zone_fuses_the_two_sides()
    {
        var session = new EditorSession(new CityDocument(128, 128));
        var block = new BlockTemplate("join", "Join", 80, 60);
        session.AdoptLoaded(block, select: true);
        Assert.True(block.AddRoad(new RoadLine(0, 40, 50, 40, SimConstants.LaneThicknessMeters)));
        Assert.True(block.AddRoad(new RoadLine(0, 20, 50, 20, SimConstants.LaneThicknessMeters)));

        session.SetTool(PaintTool.Survey);
        Assert.True(session.TrySurveyClick(30, 40));
        Assert.True(session.TrySurveyClick(30, 20));
        var design = new ZoneDesign(BuildingUse.Residential, 3, 0.6f, 4, 60f);
        session.UseBlockZone(new SavedZone("houses", "Houses", design));
        Assert.True(session.TryFillZone(25, 30));
        Assert.True(session.TryFillZone(35, 30));
        Assert.Equal(2, block.FilledZones().Count);

        session.SetTool(PaintTool.Empty);
        Assert.True(session.TryErasePoint(30, 30));
        Assert.Empty(block.Surveys);

        Assert.True(block.ZoneCovers(25, 30));
        Assert.True(block.ZoneCovers(35, 30));
        var fused = Assert.Single(block.FilledZones());
        Assert.Equal(BuildingUse.Residential, fused.Use);
        Assert.Equal("houses", fused.ZoneId);
        Assert.Equal(design.PeoplePerSquareMeter, fused.PeoplePerSquareMeter);
        Assert.True(fused.Face.Contains(25, 30));
        Assert.True(fused.Face.Contains(35, 30));
    }

    [Fact]
    public void A_surveyor_line_follows_the_current_mirror_and_does_not_rewrite_old_lines()
    {
        var session = new EditorSession(new CityDocument(128, 128));
        var block = session.CreateTemplate("Survey", 128);
        session.SetMirror(MirrorMode.Four);
        foreach (var copy in RoadGeometry.Mirrors(new RoadLine(0, 40, 20, 40, SimConstants.LaneThicknessMeters), block.Width, MirrorMode.Four))
            Assert.True(block.AddRoad(copy));
        foreach (var copy in RoadGeometry.Mirrors(new RoadLine(0, 20, 20, 20, SimConstants.LaneThicknessMeters), block.Width, MirrorMode.Four))
            Assert.True(block.AddRoad(copy));

        session.SetTool(PaintTool.Survey);
        Assert.True(session.TrySurveyClick(15, 40));
        Assert.True(session.TrySurveyClick(15, 20));
        Assert.Equal(4, block.Surveys.Count);
        Assert.Contains(block.Surveys, line => line.X0 == 15 && line.X1 == 15 && line.Y0 == 20 && line.Y1 == 40);
        Assert.DoesNotContain(block.Surveys, line => line.Y0 == 15 && line.Y1 == 15);
        Assert.Equal(MirrorMode.Four, block.Mirror);
    }

    [Fact]
    public void A_new_road_splits_a_zone_instead_of_erasing_one_side()
    {
        var session = new EditorSession(new CityDocument(128, 128));
        var block = new BlockTemplate("kept", "Kept", 80, 60);
        session.AdoptLoaded(block, select: true);
        Assert.True(block.AddRoad(new RoadLine(0, 10, 80, 10, SimConstants.LaneThicknessMeters)));
        Assert.True(block.AddRoad(new RoadLine(0, 40, 80, 40, SimConstants.LaneThicknessMeters)));
        session.SetTool(PaintTool.Building);
        session.BuildingUse = BuildingUse.Residential;
        Assert.True(session.TryFillZone(40, 25));
        Assert.True(block.ZoneCovers(20, 25));
        Assert.True(block.ZoneCovers(50, 25));
        Assert.False(block.ZoneCovers(20, 5));

        Assert.True(block.AddRoad(new RoadLine(30, 0, 30, 60, SimConstants.LaneThicknessMeters)));
        BlockSymmetry.Reflect(block);
        Assert.NotEqual(block.ZoneLayout.HitIndex(20, 25), block.ZoneLayout.HitIndex(50, 25));
        Assert.Equal(BuildingUse.Residential, block.FilledZones().Single(zone => zone.Face.Contains(20, 25)).Use);
        Assert.Equal(BuildingUse.Residential, block.FilledZones().Single(zone => zone.Face.Contains(50, 25)).Use);
        Assert.False(block.ZoneCovers(20, 5));
    }

    [Fact]
    public void A_surveyor_line_is_drawn_up_to_the_road_edge()
    {
        var roads = new[]
        {
            new RoadLine(0, 20, 40, 20, SimConstants.LaneThicknessMeters),
            new RoadLine(0, 40, 40, 40, SimConstants.LaneThicknessMeters),
        };
        var line = new SurveyLine(10, 20, 10, 40);
        Assert.True(SurveyGeometry.TryVisible(line, roads, out var x0, out var y0, out var x1, out var y1));
        Assert.Equal(10f, x0, 2);
        Assert.Equal(10f, x1, 2);
        Assert.Equal(20.5f, MathF.Min(y0, y1), 2);
        Assert.Equal(39.5f, MathF.Max(y0, y1), 2);
        Assert.False(RoadGeometry.Covers(roads, x0, y0));
        Assert.False(RoadGeometry.Covers(roads, x1, y1));
    }

    [Fact]
    public void A_road_that_crosses_a_surveyor_line_splits_it_and_keeps_both_sides()
    {
        var session = new EditorSession(new CityDocument(128, 128));
        var block = new BlockTemplate("cut-survey", "Cut survey", 80, 60);
        session.AdoptLoaded(block, select: true);
        Assert.True(block.AddRoad(new RoadLine(0, 20, 80, 20, SimConstants.LaneThicknessMeters)));
        Assert.True(block.AddRoad(new RoadLine(0, 40, 80, 40, SimConstants.LaneThicknessMeters)));
        Assert.True(block.AddRoad(new RoadLine(10, 0, 10, 60, SimConstants.LaneThicknessMeters)));
        Assert.True(block.AddRoad(new RoadLine(70, 0, 70, 60, SimConstants.LaneThicknessMeters)));
        session.SetTool(PaintTool.Survey);
        Assert.True(session.TrySurveyClick(10, 30));
        Assert.True(session.TrySurveyClick(70, 30));
        Assert.Contains(block.Surveys, line => line.X0 == 10 && line.X1 == 70 && line.Y0 == 30 && line.Y1 == 30);

        session.SetTool(PaintTool.Building);
        session.BuildingUse = BuildingUse.Office;
        Assert.True(session.TryFillZone(40, 25));
        session.BuildingUse = BuildingUse.Commercial;
        Assert.True(session.TryFillZone(40, 35));

        Assert.True(block.AddRoad(new RoadLine(40, 0, 40, 60, SimConstants.LaneThicknessMeters)));
        block.PruneSurveys();
        BlockSymmetry.Reflect(block);
        Assert.Equal(2, block.Surveys.Count);
        Assert.Contains(block.Surveys, line => line.X0 == 10 && line.X1 == 40 && line.Y0 == 30 && line.Y1 == 30);
        Assert.Contains(block.Surveys, line => line.X0 == 40 && line.X1 == 70 && line.Y0 == 30 && line.Y1 == 30);
        Assert.Equal(BuildingUse.Office, block.FilledZones().Single(zone => zone.Face.Contains(25, 25)).Use);
        Assert.Equal(BuildingUse.Office, block.FilledZones().Single(zone => zone.Face.Contains(55, 25)).Use);
        Assert.Equal(BuildingUse.Commercial, block.FilledZones().Single(zone => zone.Face.Contains(25, 35)).Use);
        Assert.Equal(BuildingUse.Commercial, block.FilledZones().Single(zone => zone.Face.Contains(55, 35)).Use);

        session.SetTool(PaintTool.Empty);
        Assert.True(session.TryErasePoint(40, 30));
        Assert.Contains(block.Surveys, line => line.X0 == 10 && line.X1 == 70 && line.Y0 == 30 && line.Y1 == 30);
    }

    [Fact]
    public void A_surveyor_line_can_end_on_a_road_or_another_surveyor_line()
    {
        var session = new EditorSession(new CityDocument(128, 128));
        var block = new BlockTemplate("branch", "Branch", 80, 60);
        session.AdoptLoaded(block, select: true);
        Assert.True(block.AddRoad(new RoadLine(0, 20, 80, 20, SimConstants.LaneThicknessMeters)));
        Assert.True(block.AddRoad(new RoadLine(0, 50, 80, 50, SimConstants.LaneThicknessMeters)));
        session.SetTool(PaintTool.Survey);
        Assert.True(session.TrySurveyClick(20, 20));
        Assert.True(session.TrySurveyClick(20, 50));
        Assert.True(session.TrySurveyClick(60, 20));
        Assert.True(session.TrySurveyClick(60, 50));

        Assert.True(session.TrySurveyClick(20, 35));
        var preview = session.PreviewSurvey(80, 35);
        Assert.Contains(preview, line => line.X0 == 20 && line.X1 == 80 && line.Y0 == 35 && line.Y1 == 35);
        Assert.True(session.TrySurveyClick(80, 35));
        Assert.Contains(block.Surveys, line => line.X0 == 20 && line.X1 == 80 && line.Y0 == 35 && line.Y1 == 35);

        Assert.True(block.AddRoad(new RoadLine(70, 0, 70, 60, SimConstants.LaneThicknessMeters)));
        block.PruneSurveys();
        session.SetTool(PaintTool.Survey);
        Assert.True(session.TrySurveyClick(60, 35));
        Assert.Contains(session.PreviewSurvey(90, 35), line => line.X0 == 60 && line.X1 == 80 && line.Y0 == 35 && line.Y1 == 35);
        Assert.True(session.TrySurveyClick(90, 35));
        Assert.Contains(block.Surveys, line => line.X0 == 20 && line.X1 == 70 && line.Y0 == 35 && line.Y1 == 35);
        Assert.Contains(block.Surveys, line => line.X0 == 70 && line.X1 == 80 && line.Y0 == 35 && line.Y1 == 35);
    }

    [Fact]
    public void A_surveyor_line_can_cross_a_road_and_end_on_a_quadrant_border()
    {
        var session = new EditorSession(new CityDocument(128, 128));
        var block = session.CreateTemplate("Cross", 128);
        session.SetMirror(MirrorMode.Four);
        foreach (var copy in RoadGeometry.Mirrors(new RoadLine(0, 40, 40, 40, SimConstants.LaneThicknessMeters), block.Width, MirrorMode.Four))
            Assert.True(block.AddRoad(copy));

        session.SetTool(PaintTool.Survey);
        Assert.True(session.TrySurveyClick(0, 50));
        Assert.False(session.TrySurveyClick(30, 50));
        Assert.True(session.HasSurveyOrigin);
        Assert.True(session.TrySurveyClick(64, 50));
        Assert.Contains(block.Surveys, line => line.X0 == 0 && line.X1 == 128 && line.Y0 == 50 && line.Y1 == 50);
        Assert.Contains(block.Surveys, line => line.X0 == 0 && line.X1 == 128 && line.Y0 == 78 && line.Y1 == 78);

        Assert.True(session.TrySurveyClick(20, 0));
        Assert.True(session.TrySurveyClick(20, 64));
        Assert.Contains(block.Surveys, line => line.X0 == 20 && line.X1 == 20 && line.Y0 == 0 && line.Y1 == 40);
        Assert.Contains(block.Surveys, line => line.X0 == 20 && line.X1 == 20 && line.Y0 == 40 && line.Y1 == 88);
        Assert.Contains(block.Surveys, line => line.X0 == 20 && line.X1 == 20 && line.Y0 == 88 && line.Y1 == 128);
    }

    [Fact]
    public void A_block_keeps_four_way_mirroring()
    {
        var directory = Path.Combine(Path.GetTempPath(), "megablock-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var session = new EditorSession(new CityDocument(256, 256));
            var four = session.CreateTemplate("Alpha", 128);
            Assert.Equal(MirrorMode.Four, session.Mirror);
            Assert.Equal(MirrorMode.Four, four.Mirror);
            session.SetMirror(MirrorMode.Eight);
            Assert.Equal(MirrorMode.Four, session.Mirror);
            Assert.Equal(MirrorMode.Four, four.Mirror);

            session.SetTool(PaintTool.RoadOne);
            Assert.True(session.TryRoadClick(0, 20));
            Assert.Equal(4, session.PreviewRoad(16, 20).Count);
            Assert.True(session.TryRoadClick(16, 20));
            Assert.Equal(4, Drawn(four).Count);
            ProjectStore.Save(session, directory);

            var loaded = ProjectStore.Load(directory);
            Assert.Empty(loaded.Warnings);
            Assert.Equal(MirrorMode.Four, loaded.Session.Mirror);
            Assert.Equal(MirrorMode.Four, loaded.Session.Editing!.Mirror);
            Assert.Equal(4, Drawn(loaded.Session.Editing!).Count);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void A_block_remembers_its_ruler()
    {
        var directory = Path.Combine(Path.GetTempPath(), "megablock-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var session = new EditorSession(new CityDocument(256, 256));
            var alpha = session.CreateTemplate("Alpha", 128);
            session.SetRuler(4, 7, 1, 2);
            var beta = session.CreateTemplate("Beta", 128);
            Assert.Equal(BlockTemplate.DefaultRulerSpacing, beta.RulerSpacing);
            Assert.Equal(BlockTemplate.DefaultRulerSpacing, beta.RulerSpacingY);
            Assert.Equal(0, beta.RulerOriginX);
            Assert.Equal(0, beta.RulerOriginY);

            Assert.True(session.TryEdit(alpha.Id, out _));
            Assert.Equal(4, alpha.RulerSpacing);
            Assert.Equal(7, alpha.RulerSpacingY);
            Assert.Equal(1, alpha.RulerOriginX);
            Assert.Equal(2, alpha.RulerOriginY);
            session.SetRuler(6, 7, 0, 2);
            Assert.Equal(6, alpha.RulerSpacing);
            Assert.Equal(7, alpha.RulerSpacingY);
            Assert.True(session.TryUndo());
            Assert.Equal(4, alpha.RulerSpacing);
            Assert.Equal(7, alpha.RulerSpacingY);
            Assert.Equal(1, alpha.RulerOriginX);
            Assert.Equal(2, alpha.RulerOriginY);

            ProjectStore.Save(session, directory);
            var loaded = ProjectStore.Load(directory);
            Assert.Empty(loaded.Warnings);
            var loadedAlpha = loaded.Session.Library.All.Single(template => template.Name == "Alpha");
            var loadedBeta = loaded.Session.Library.All.Single(template => template.Name == "Beta");
            Assert.Equal(4, loadedAlpha.RulerSpacing);
            Assert.Equal(7, loadedAlpha.RulerSpacingY);
            Assert.Equal(1, loadedAlpha.RulerOriginX);
            Assert.Equal(2, loadedAlpha.RulerOriginY);
            Assert.Equal(BlockTemplate.DefaultRulerSpacing, loadedBeta.RulerSpacing);
            Assert.Equal(BlockTemplate.DefaultRulerSpacing, loadedBeta.RulerSpacingY);
            Assert.Equal(0, loadedBeta.RulerOriginX);
            Assert.Equal(0, loadedBeta.RulerOriginY);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void A_block_keeps_a_two_lane_ring_and_a_road_starts_on_a_road()
    {
        var session = new EditorSession(new CityDocument(32, 32));
        var block = session.CreateTemplate("Ring", 128);
        Assert.Contains(block.Roads, road => road.X0 == 0 && road.Y0 == 0 && road.X1 == 128 && road.Y1 == 0 && road.ThicknessMeters == SimConstants.TwoLaneThicknessMeters);
        Assert.Contains(block.Roads, road => road.X0 == 0 && road.Y0 == 0 && road.X1 == 0 && road.Y1 == 128 && road.ThicknessMeters == SimConstants.TwoLaneThicknessMeters);
        Assert.Contains(block.Roads, road => road.X0 == 128 && road.Y0 == 0 && road.X1 == 128 && road.Y1 == 128 && road.ThicknessMeters == SimConstants.TwoLaneThicknessMeters);
        Assert.Contains(block.Roads, road => road.X0 == 0 && road.Y0 == 128 && road.X1 == 128 && road.Y1 == 128 && road.ThicknessMeters == SimConstants.TwoLaneThicknessMeters);
        Assert.Equal(4, block.Roads.Count);

        session.SetTool(PaintTool.Empty);
        Assert.True(session.TryErase(0, 10));
        Assert.Equal(4, block.Roads.Count);
        Assert.Equal("The road around the block stays.", session.Status);

        session.SetTool(PaintTool.RoadOne);
        Assert.False(session.TryRoadClick(10, 20));
        Assert.False(session.HasRoadOrigin);
        Assert.Equal(4, block.Roads.Count);

        Assert.True(session.TryRoadClick(0, 32));
        Assert.True(session.TryRoadClick(12, 32));
        Assert.Contains(block.Roads, road => road.X0 == 0 && road.Y0 == 32 && road.X1 == 12 && road.Y1 == 32 && road.ThicknessMeters == SimConstants.LaneThicknessMeters);

        Assert.True(session.TryRoadClick(0, 40));
        Assert.False(session.TryRoadClick(0, 55));
        Assert.DoesNotContain(block.Roads, road => road.ThicknessMeters == SimConstants.LaneThicknessMeters && road.X0 == 0 && road.X1 == 0);
    }

    [Fact]
    public void Erasing_a_dead_end_road_keeps_the_zone_around_it()
    {
        var session = new EditorSession(new CityDocument(128, 128));
        var block = new BlockTemplate("stub", "Stub", 64, 32);
        session.AdoptLoaded(block, select: true);
        session.SetTool(PaintTool.RoadTwo);
        Assert.True(session.TryRoadClick(40, 32));
        Assert.True(session.TryRoadClick(40, 20));
        session.SetTool(PaintTool.Building);
        session.BuildingUse = BuildingUse.Residential;
        Assert.True(session.TryFillZone(16, 16), session.Status);

        session.SetTool(PaintTool.Empty);
        Assert.True(block.ZoneCovers(16, 16));
        Assert.True(block.ZoneCovers(38, 26));
        var hit = RoadGeometry.Hit(block.Roads, 40f, 26f);
        Assert.True(hit >= 0, $"hit {hit} covers {block.ZoneCovers(40, 26)}");
        Assert.False(RoadGeometry.IsBorder(block.Roads[hit], block.Width, block.Height));
        Assert.True(session.TryErasePoint(40f, 26f), session.Status);
        Assert.Equal("Removed road.", session.Status);
        Assert.DoesNotContain(Drawn(block), road => road.X0 == 40 && road.X1 == 40);
        Assert.True(block.ZoneCovers(16, 16));
        Assert.True(block.ZoneCovers(40, 26));
    }

    [Fact]
    public void Removing_the_road_between_a_zone_and_empty_land_does_not_leave_a_fragment()
    {
        var session = new EditorSession(new CityDocument(128, 128));
        var block = new BlockTemplate("gap", "Gap", 80, 60);
        session.AdoptLoaded(block, select: true);
        session.SetTool(PaintTool.RoadOne);
        Assert.True(session.TryRoadClick(0, 30));
        Assert.True(session.TryRoadClick(80, 30));
        session.SetTool(PaintTool.Building);
        session.BuildingUse = BuildingUse.Residential;
        Assert.True(session.TryFillZone(40, 20));
        Assert.True(block.ZoneCovers(40, 20));
        Assert.False(block.ZoneCovers(40, 40));

        session.SetTool(PaintTool.Empty);
        Assert.True(session.TryErasePoint(40, 30));
        Assert.False(block.ZoneCovers(40, 20));
        Assert.False(block.ZoneCovers(40, 40));
        Assert.DoesNotContain(block.FilledZones(), zone => zone.Use == BuildingUse.Residential);
    }

    [Fact]
    public void Erasing_a_road_removes_only_the_stretch_between_intersections()
    {
        var session = new EditorSession(new CityDocument(128, 128));
        var block = new BlockTemplate("cross", "Cross", 80, 60);
        session.AdoptLoaded(block, select: true);
        Assert.True(block.AddRoad(new RoadLine(0, 30, 80, 30, SimConstants.LaneThicknessMeters)));
        Assert.True(block.AddRoad(new RoadLine(40, 0, 40, 60, SimConstants.LaneThicknessMeters)));

        session.SetTool(PaintTool.Empty);
        Assert.True(session.TryErasePoint(20, 30));
        Assert.Contains(block.Roads, road => road.X0 == 40 && road.Y0 == 30 && road.X1 == 80 && road.Y1 == 30);
        Assert.DoesNotContain(Drawn(block), road => road.Y0 == 30 && road.Y1 == 30 && road.X0 < 40);
        Assert.Contains(block.Roads, road => road.X0 == 40 && road.X1 == 40 && road.Y0 == 0 && road.Y1 == 30);
        Assert.Contains(block.Roads, road => road.X0 == 40 && road.X1 == 40 && road.Y0 == 30 && road.Y1 == 60);

        Assert.True(session.TryErasePoint(40, 15));
        Assert.Contains(block.Roads, road => road.X0 == 40 && road.X1 == 40 && road.Y0 == 30 && road.Y1 == 60);
        Assert.DoesNotContain(Drawn(block), road => road.X0 == 40 && road.X1 == 40 && road.Y0 < 30);
        Assert.Contains(block.Roads, road => road.X0 == 40 && road.Y0 == 30 && road.X1 == 80 && road.Y1 == 30);
    }

    [Fact]
    public void Erasing_one_stretch_also_removes_its_mirror()
    {
        var session = new EditorSession(new CityDocument(128, 128));
        var block = session.CreateTemplate("Mirrored cross", 128);
        session.SetMirror(MirrorMode.Four);
        session.SetTool(PaintTool.RoadOne);
        Assert.True(session.TryRoadClick(0, 32));
        Assert.True(session.TryRoadClick(64, 32));
        Assert.True(session.TryRoadClick(32, 0));
        Assert.True(session.TryRoadClick(32, 64));

        session.SetTool(PaintTool.Empty);
        Assert.True(session.TryErasePoint(16, 32));
        Assert.Contains(block.Roads, road => road.Y0 == 32 && road.Y1 == 32 && road.X0 == 32 && road.X1 == 96);
        Assert.Contains(block.Roads, road => road.Y0 == 96 && road.Y1 == 96 && road.X0 == 32 && road.X1 == 96);
        Assert.DoesNotContain(Drawn(block), road => road.Y0 == 32 && road.X0 < 32);
        Assert.DoesNotContain(Drawn(block), road => road.Y0 == 32 && road.X1 > 96);
        Assert.Contains(block.Roads, road => road.X0 == 32 && road.X1 == 32 && road.Y0 == 0);
        Assert.Contains(block.Roads, road => road.X0 == 32 && road.X1 == 32 && road.Y1 == 128);
        Assert.Contains(block.Roads, road => road.X0 == 96 && road.X1 == 96 && road.Y0 == 0);
        Assert.Contains(block.Roads, road => road.X0 == 96 && road.X1 == 96 && road.Y1 == 128);
    }

    [Fact]
    public void Erase_preview_highlights_only_land_that_is_zoned()
    {
        var session = new EditorSession(new CityDocument(128, 128));
        var block = new BlockTemplate("preview", "Preview", 80, 60);
        session.AdoptLoaded(block, select: true);
        Assert.True(block.AddRoad(new RoadLine(0, 30, 80, 30, SimConstants.LaneThicknessMeters)));
        session.SetTool(PaintTool.Building);
        session.BuildingUse = BuildingUse.Residential;
        Assert.NotNull(session.PreviewZone(40, 20));
        Assert.True(session.TryFillZone(40, 20));

        session.SetTool(PaintTool.Empty);
        Assert.NotNull(session.PreviewZone(40, 20));
        Assert.Null(session.PreviewZone(40, 40));

        Assert.Null(session.PreviewZone(40f, 29.3f));
        var marked = Assert.Single(session.PreviewEraseRoad(40f, 29.3f));
        Assert.Equal(0, marked.X0);
        Assert.Equal(80, marked.X1);
        Assert.Equal(30, marked.Y0);
        Assert.Equal(30, marked.Y1);
        Assert.Empty(session.PreviewEraseRoad(40, 20));
        Assert.Empty(session.PreviewEraseRoad(40f, 0.4f));
        Assert.Null(session.PreviewZone(40f, 0.4f));
    }

    [Fact]
    public void A_surveyor_line_can_end_on_a_zone_boundary()
    {
        var session = new EditorSession(new CityDocument(32, 32));
        var block = new BlockTemplate("limit", "Limit", 160, 80);
        session.AdoptLoaded(block, select: true);
        Assert.True(block.AddRoad(new RoadLine(0, 40, 80, 40, SimConstants.LaneThicknessMeters)));

        session.SetTool(PaintTool.Survey);
        Assert.True(session.TrySurveyClick(60, 40));
        Assert.False(session.TrySurveyClick(60, 56));
        Assert.True(session.HasSurveyOrigin);
        Assert.Equal("End the surveyor line on a road, a surveyor line, a zone boundary, or a quadrant border.", session.Status);
        Assert.True(session.TrySurveyClick(60, 57));
        Assert.Contains(block.Surveys, line => line.X0 == 60 && line.X1 == 60 && line.Y0 == 40 && line.Y1 == 57);

        var diagonal = ZoneGeometry.Build(80, 80, new[] { new RoadLine(20, 10, 40, 30, SimConstants.LaneThicknessMeters) });
        Assert.True(SurveyGeometry.OnZoneBoundary(diagonal, 8, 22));
        Assert.False(SurveyGeometry.OnZoneBoundary(diagonal, 8, 23));
    }

    [Fact]
    public void A_diagonal_surveyor_meets_another_diagonal_between_corners()
    {
        var session = new EditorSession(new CityDocument(32, 32));
        var block = new BlockTemplate("cross", "Cross", 80, 60);
        session.AdoptLoaded(block, select: true);
        Assert.True(block.AddRoad(new RoadLine(0, 41, 41, 0, SimConstants.LaneThicknessMeters)));

        session.SetTool(PaintTool.Survey);
        Assert.True(session.TrySurveyClick(0, 20));
        Assert.True(session.TrySurveyClick(11, 31));
        Assert.Contains(block.Surveys, line => line.X0 == 0 && line.Y0 == 20 && line.X1 == 10.5f && line.Y1 == 30.5f);

        Assert.True(session.TrySurveyClick(0, 10));
        Assert.True(session.TrySurveyClick(15, 25));
        Assert.Contains(block.Surveys, line => line.X0 == 0 && line.Y0 == 10 && line.X1 == 15.5f && line.Y1 == 25.5f);

        Assert.True(block.AddRoad(new RoadLine(0, 40, 40, 0, SimConstants.LaneThicknessMeters)));
        session.SetTool(PaintTool.Survey);
        Assert.True(session.TrySurveyClick(0, 24));
        Assert.True(session.TrySurveyClick(8, 32));
        Assert.Contains(block.Surveys, line => line.X0 == 0 && line.Y0 == 24 && line.X1 == 8 && line.Y1 == 32);
    }

    [Fact]
    public void A_surveyor_line_snaps_to_the_road_it_is_clicked_on()
    {
        var session = new EditorSession(new CityDocument(32, 32));
        var block = new BlockTemplate("snap", "Snap", 80, 60);
        session.AdoptLoaded(block, select: true);
        Assert.True(block.AddRoad(new RoadLine(40, 0, 40, 60, SimConstants.TwoLaneThicknessMeters)));

        session.SetTool(PaintTool.Survey);
        Assert.True(session.TrySurveyClick(41, 20));
        Assert.Equal(40, session.SurveyOriginX);
        Assert.Equal(20, session.SurveyOriginY);
        Assert.Contains(session.PreviewSurvey(1, 20), line => line.X0 == 0 && line.Y0 == 20 && line.X1 == 40 && line.Y1 == 20);
        Assert.True(session.TrySurveyClick(1, 20));
        Assert.Contains(block.Surveys, line => line.X0 == 0 && line.Y0 == 20 && line.X1 == 40 && line.Y1 == 20);
        Assert.False(session.TrySurveyClick(42, 12));
        Assert.False(session.HasSurveyOrigin);
    }

    [Fact]
    public void A_surveyor_line_snaps_to_a_nearby_surveyor_line()
    {
        var session = new EditorSession(new CityDocument(128, 128));
        var block = new BlockTemplate("near", "Near", 80, 60);
        session.AdoptLoaded(block, select: true);
        Assert.True(block.AddRoad(new RoadLine(0, 20, 80, 20, SimConstants.LaneThicknessMeters)));
        Assert.True(block.AddRoad(new RoadLine(0, 40, 80, 40, SimConstants.LaneThicknessMeters)));

        session.SetTool(PaintTool.Survey);
        Assert.True(session.TrySurveyClick(10, 20));
        Assert.True(session.TrySurveyClick(10, 40));
        Assert.True(session.TrySurveyClick(20, 20));
        Assert.True(session.TrySurveyClick(40, 40));

        Assert.True(session.TrySurveyClick(11, 30));
        Assert.Equal(10, session.SurveyOriginX);
        Assert.Equal(30, session.SurveyOriginY);
        session.CancelRoad();

        Assert.False(session.TrySurveyClick(12, 30));
        Assert.False(session.HasSurveyOrigin);
        Assert.True(session.TrySurveyClick(11, 31));
        Assert.Equal(10, session.SurveyOriginX);
        Assert.Equal(31, session.SurveyOriginY);
        session.CancelRoad();
        Assert.False(session.TrySurveyClick(12, 31));
        Assert.False(session.HasSurveyOrigin);

        Assert.True(SurveyGeometry.TrySnapToLine(block.Surveys, 30f, 29f, out var diagonalX, out var diagonalY));
        Assert.Equal(diagonalX, diagonalY);
        Assert.InRange(diagonalX, 29, 30);
        Assert.False(SurveyGeometry.TrySnapToLine(block.Surveys, 31f, 29f, out _, out _));
        Assert.True(SurveyGeometry.TrySnapToLine(block.Surveys, 10.6f, 30.4f, out var alongX, out var alongY));
        Assert.Equal(10, alongX);
        Assert.Equal(30, alongY);
        Assert.False(SurveyGeometry.TrySnapToLine(block.Surveys, 11.2f, 30.4f, out _, out _));
    }

    [Fact]
    public void Erasing_a_surveyor_removes_only_the_stretch_between_intersections()
    {
        var session = new EditorSession(new CityDocument(128, 128));
        var block = new BlockTemplate("cut", "Cut", 80, 60);
        session.AdoptLoaded(block, select: true);
        Assert.True(block.AddRoad(new RoadLine(10, 0, 10, 60, SimConstants.LaneThicknessMeters)));
        Assert.True(block.AddRoad(new RoadLine(70, 0, 70, 60, SimConstants.LaneThicknessMeters)));
        Assert.True(block.AddRoad(new RoadLine(0, 20, 80, 20, SimConstants.LaneThicknessMeters)));
        Assert.True(block.AddRoad(new RoadLine(0, 50, 80, 50, SimConstants.LaneThicknessMeters)));

        session.SetTool(PaintTool.Survey);
        Assert.True(session.TrySurveyClick(10, 30));
        Assert.True(session.TrySurveyClick(70, 30));
        Assert.True(session.TrySurveyClick(40, 20));
        Assert.True(session.TrySurveyClick(40, 50));

        session.SetTool(PaintTool.Empty);
        Assert.True(session.TryErasePoint(25, 30));
        Assert.Contains(block.Surveys, line => line.X0 == 40 && line.Y0 == 30 && line.X1 == 70 && line.Y1 == 30);
        Assert.DoesNotContain(block.Surveys, line => line.Y0 == 30 && line.Y1 == 30 && line.X0 < 40);
        Assert.Contains(block.Surveys, line => line.X0 == 40 && line.X1 == 40 && line.Y0 == 20 && line.Y1 == 50);

        Assert.True(session.TryErasePoint(40, 40));
        Assert.Contains(block.Surveys, line => line.X0 == 40 && line.X1 == 40 && line.Y0 == 20 && line.Y1 == 30);
        Assert.DoesNotContain(block.Surveys, line => line.X0 == 40 && line.X1 == 40 && line.Y1 > 30);
    }

    [Fact]
    public void A_closed_surveyor_surface_away_from_roads_is_not_zoneable()
    {
        var roads = new List<RoadLine> { new(0, 30, 80, 30, SimConstants.LaneThicknessMeters) };
        var closed = new List<SurveyLine>
        {
            new(30, 36, 50, 36),
            new(50, 36, 40, 46),
            new(40, 46, 30, 36),
        };
        var layout = ZoneGeometry.Build(80, 60, roads, closed);
        Assert.Null(layout.Hit(40, 39));
        Assert.NotNull(layout.Hit(40, 33));

        var touching = new List<SurveyLine>
        {
            new(30, 30, 50, 30),
            new(50, 30, 40, 40),
            new(40, 40, 30, 30),
        };
        var grounded = ZoneGeometry.Build(80, 60, roads, touching);
        Assert.NotNull(grounded.Hit(40, 34));
    }
}
