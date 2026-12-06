using Xunit;

namespace Megablock.Tests;

public class DocumentTests
{
    private static List<RoadLine> Drawn(BlockTemplate block) =>
        block.Roads.Where(road => !RoadGeometry.IsBorder(road, block.Width, block.Height)).ToList();

    private static double RingCapacity(int width, int height) =>
        2d * (width + height) * 2d * SimConstants.RoadVehiclesPerHourPerCell;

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

        session.SetTool(PaintTool.RoadOne);
        Assert.True(session.TryRoadClick(0, 40));
        Assert.True(session.TryRoadClick(80, 40));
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
        session.SetTool(PaintTool.RoadOne);
        Assert.True(session.TryRoadClick(0, 20));
        Assert.True(session.TryRoadClick(80, 20));
        session.SetTool(PaintTool.Building);
        Assert.False(block.IsZoneable(16, 20));
        Assert.True(session.TryFillZone(16, 20));
        Assert.True(block.ZoneCovers(16, 10) ^ block.ZoneCovers(16, 30));
        Assert.Equal(CellKind.Empty, block.Get(16, 18).Kind);

        session.SetTool(PaintTool.RoadTwo);
        Assert.True(session.TryRoadClick(0, 50));
        Assert.True(session.TryRoadClick(80, 50));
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
        session.SetTool(PaintTool.RoadOne);
        Assert.True(session.TryRoadClick(0, 30));
        Assert.True(session.TryRoadClick(40, 30));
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
        session.SetTool(PaintTool.RoadOne);
        Assert.True(session.TryRoadClick(0, 30));
        Assert.True(session.TryRoadClick(80, 30));
        session.SetTool(PaintTool.Building);
        session.BuildingUse = BuildingUse.Residential;
        Assert.True(session.TryFillZone(20, 20));
        session.SetTool(PaintTool.RoadOne);
        Assert.True(session.TryRoadClick(0, 8));
        Assert.True(session.TryRoadClick(80, 8));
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
        session.SetTool(PaintTool.RoadOne);
        Assert.True(session.TryRoadClick(0, 0));
        Assert.True(session.TryRoadClick(70, 70));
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
        Assert.True(session.TryRoadClick(0, 20));
        Assert.True(session.TryRoadClick(8, 20));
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
            Assert.True(session.TryRoadClick(0, 20));
            Assert.True(session.TryRoadClick(8, 20));
            Assert.True(session.TryRoadClick(4, 20));
            Assert.True(session.TryRoadClick(4, 30));
            session.EndStroke();
            var parent = session.CreateTemplate("Parent", 512);
            session.UseStamp(child.Id);
            session.TryEdit(parent.Id, out _);
            Assert.True(session.TryStamp(0, 128));
            session.SetMode(EditorMode.City);
            session.UseStamp(parent.Id);
            Assert.True(session.TryStamp(1, 1));
            ProjectStore.Save(session, directory);

            var loaded = ProjectStore.Load(directory);
            Assert.Empty(loaded.Warnings);
            Assert.Equal(2, loaded.Session.Library.Count);
            var loadedParent = loaded.Session.Library.All.Single(template => template.Name == "Parent");
            Assert.Equal(parent.Stats, loadedParent.Stats);
            Assert.Contains(loadedParent.Children, child => child.X == 0 && child.Y == 128);
            var loadedChild = loaded.Session.Library.Find(loadedParent.Children[0].TemplateId)!;
            Assert.Equal(child.Roads.Count, loadedChild.Roads.Count);
            Assert.Contains(loadedChild.Roads, road => road.X0 == 0 && road.Y0 == 20 && road.X1 == 4 && road.Y1 == 20);
            Assert.Contains(loadedChild.Roads, road => road.X0 == 4 && road.Y0 == 20 && road.X1 == 8 && road.Y1 == 20);
            Assert.Contains(loadedChild.Entries, entry => entry.X == 0 && entry.Y == 20);
            Assert.Contains(RoadGeometry.Junctions(loadedChild.Roads), point => point.X == 4 && point.Y == 20);
            Assert.Equal(CellKind.Empty, loadedChild.Get(4, 20).Kind);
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
            Assert.Equal((SimConstants.DefaultCitySize + 1) * (SimConstants.DefaultCitySize + 1), loaded.Session.City.Lattice.Density.Length);
            Assert.All(loaded.Session.City.Lattice.FlowY, value => Assert.Equal(0f, value));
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
        Assert.True(session.TryRoadClick(0, 30));
        Assert.True(session.TryRoadClick(6, 30));
        session.EndStroke();
        Assert.Contains(block.Roads, road => road.X0 == 0 && road.Y0 == 30 && road.X1 == 6 && road.Y1 == 30);

        session.TryErase(2, 30);
        session.EndStroke();
        Assert.DoesNotContain(block.Roads, road => road.Y0 == 30 && road.Y1 == 30 && road.X0 == 0 && road.X1 == 6);

        Assert.True(session.TryUndo());
        Assert.Contains(block.Roads, road => road.X0 == 0 && road.Y0 == 30 && road.X1 == 6 && road.Y1 == 30);

        Assert.True(session.TryUndo());
        Assert.DoesNotContain(block.Roads, road => road.X0 == 0 && road.Y0 == 30 && road.X1 == 6);

        Assert.True(session.TryRedo());
        Assert.Contains(block.Roads, road => road.X0 == 0 && road.Y0 == 30 && road.X1 == 6 && road.Y1 == 30);

        Assert.True(session.TryRoadClick(0, 50));
        Assert.True(session.TryRoadClick(4, 50));
        session.EndStroke();
        Assert.False(session.TryRedo());
        Assert.Contains(block.Roads, road => road.X0 == 0 && road.Y0 == 50 && road.X1 == 4 && road.Y1 == 50);
        Assert.Contains(block.Roads, road => road.X0 == 0 && road.Y0 == 30 && road.X1 == 6 && road.Y1 == 30);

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
        Assert.True(session.TryRoadClick(0, 20));
        Assert.True(session.TryRoadClick(12, 20));
        Assert.True(session.TryRoadClick(4, 20));
        Assert.True(session.TryRoadClick(8, 24));
        Assert.Contains(RoadGeometry.Junctions(block.Roads), point => point.X == 4 && point.Y == 20);
        Assert.Equal(CellKind.Empty, block.Get(4, 20).Kind);
        Assert.Equal(CellKind.Empty, block.Get(6, 22).Kind);

        Assert.True(session.TryRoadClick(0, 2));
        Assert.True(session.TryRoadClick(2, 2));
        Assert.True(session.TryRoadClick(2, 2));
        Assert.Contains(session.PreviewRoad(-1, -1), road => road.X0 == 0 && road.Y0 == 0 && road.X1 == 2 && road.Y1 == 2);
        Assert.True(session.TryRoadClick(-1, -1));
        Assert.Contains(block.Roads, road => road.X0 == 0 && road.Y0 == 0 && road.X1 == 2 && road.Y1 == 2);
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
        Assert.True(session.TryRoadClick(0, 20));
        Assert.True(session.HasRoadOrigin);
        Assert.Empty(Drawn(block));

        Assert.True(session.TryRoadClick(6, 20));
        Assert.False(session.HasRoadOrigin);
        var line = Assert.Single(block.Roads, road => road.X0 == 0 && road.Y0 == 20 && road.X1 == 6 && road.Y1 == 20);
        Assert.Equal(SimConstants.LaneThicknessMeters, line.ThicknessMeters);
        Assert.Equal(RoadGeometry.Mirrors(line, block.Width).Count(), Drawn(block).Count);
        Assert.All(block.Cells, cell => Assert.Equal(CellKind.Empty, cell.Kind));
        session.EndStroke();
        Assert.Equal(RoadGeometry.Capacity(block.Roads), block.Stats.RoadCapacityPerHour, 3);

        session.SetTool(PaintTool.RoadTwo);
        Assert.True(session.TryRoadClick(1, 20));
        Assert.Contains(session.PreviewRoad(8, 20), road => road.ThicknessMeters == SimConstants.TwoLaneThicknessMeters && road.Y0 == 20 && road.Y1 == 20);
        Assert.True(session.TryRoadClick(4, 20));
        Assert.Contains(block.Roads, road => road.ThicknessMeters == SimConstants.TwoLaneThicknessMeters && road.X0 == 1 && road.Y0 == 20 && road.X1 == 4);
    }

    [Fact]
    public void Crossing_two_lane_roads_updates_the_overlap_and_keeps_road_capacity()
    {
        var session = new EditorSession(new CityDocument(8, 8));
        var block = new BlockTemplate("crossing", "Crossing", 80, 70);
        session.AdoptLoaded(block, select: true);
        session.SetTool(PaintTool.RoadTwo);

        Assert.True(session.TryRoadClick(0, 40));
        Assert.True(session.TryRoadClick(30, 40));
        Assert.DoesNotContain(RoadGeometry.Junctions(block.Roads), point => point.X == 20 && point.Y == 40);
        Assert.Equal(RingCapacity(80, 70) + 30 * 2 * SimConstants.RoadVehiclesPerHourPerCell, block.Stats.RoadCapacityPerHour, 3);

        Assert.True(session.TryRoadClick(20, 40));
        Assert.True(session.TryRoadClick(20, 10));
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
    public void Edits_in_the_wedge_are_mirrored_to_the_other_seven()
    {
        var session = new EditorSession(new CityDocument(128, 128));
        var block = session.CreateTemplate("Octant", 128);
        Assert.True(BlockSymmetry.IsEditable(0, 40, 128));
        Assert.False(BlockSymmetry.IsEditable(40, 10, 128));

        session.SetTool(PaintTool.RoadOne);
        Assert.True(block.AddRoad(new RoadLine(0, 10, 40, 10, SimConstants.LaneThicknessMeters)));
        Assert.True(session.TryRoadClick(40, 10));
        Assert.True(session.TryRoadClick(40, 30));
        Assert.Contains(block.Roads, road => road.X0 == 40 && road.Y0 == 10 && road.X1 == 40 && road.Y1 == 30);
        Assert.Contains(block.Roads, road => road.X0 == 10 && road.Y0 == 40 && road.X1 == 30 && road.Y1 == 40);

        Assert.True(session.TryRoadClick(40, 10));
        Assert.Contains(session.PreviewRoad(0, 48), road => road.X0 == 25 && road.Y0 == 25 && road.X1 == 40 && road.Y1 == 10);
        Assert.True(session.TryRoadClick(0, 48));
        Assert.Contains(block.Roads, road => road.X0 == 10 && road.Y0 == 40 && road.X1 == 25 && road.Y1 == 25);
        Assert.Contains(block.Roads, road => road.X0 == 25 && road.Y0 == 25 && road.X1 == 40 && road.Y1 == 10);

        Assert.True(session.TryRoadClick(10, 40));
        Assert.Contains(session.PreviewRoad(80, 40), road => road.X0 == 10 && road.Y0 == 40 && road.X1 == 40 && road.Y1 == 40);
        Assert.True(session.TryRoadClick(80, 40));
        Assert.Contains(block.Roads, road => road.X0 == 10 && road.Y0 == 40 && road.X1 == 40 && road.Y1 == 40);

        Assert.True(session.TryRoadClick(0, 40));
        Assert.True(session.TryRoadClick(8, 40));
        Assert.Contains(block.Roads, road => road.X0 == 0 && road.Y0 == 40 && road.X1 == 8 && road.Y1 == 40);
        Assert.True(block.Roads.Count >= 4);
        Assert.Equal(CellKind.Empty, block.Get(0, 40).Kind);
        Assert.Equal(CellKind.Empty, block.Get(40, 10).Kind);
        Assert.Contains(block.Entries, entry => entry.X == 0 && entry.Y == 40);
        Assert.Contains(block.Entries, entry => entry.X == 128 || entry.Y == 0 || entry.Y == 128);
        Assert.True(session.TryRoadClick(-1, 40));
        Assert.Contains(session.PreviewRoad(8, 40), road => road.X0 == 0 && road.Y0 == 40 && road.X1 == 8 && road.Y1 == 40);
        session.CancelRoad();

        Assert.True(session.TryRoadClick(40, 10));
        Assert.Contains(session.PreviewRoad(40, -20), road => road.X0 == 40 && road.Y0 == 0 && road.X1 == 40 && road.Y1 == 10);
        Assert.True(session.TryRoadClick(40, -20));
        Assert.Contains(block.Roads, road => road.Y0 == 40 && road.Y1 == 40 && road.X0 == 0 && road.X1 >= 10);
        Assert.Contains(block.Roads, road => road.X0 == 40 && road.X1 == 40 && road.Y0 == 0 && road.Y1 >= 10);
    }

    [Fact]
    public void A_road_click_outside_the_block_starts_on_the_nearest_border()
    {
        var session = new EditorSession(new CityDocument(32, 32));
        var block = new BlockTemplate("edge", "Edge", 80, 60);
        session.AdoptLoaded(block, select: true);
        session.SetTool(PaintTool.RoadOne);

        Assert.True(session.TryRoadClick(-6, 20));
        Assert.Contains(session.PreviewRoad(12, 20), road => road.X0 == 0 && road.Y0 == 20 && road.X1 == 12 && road.Y1 == 20);
        session.CancelRoad();

        Assert.True(session.TryRoadClick(40, -9));
        Assert.Contains(session.PreviewRoad(40, 16), road => road.X0 == 40 && road.Y0 == 0 && road.X1 == 40 && road.Y1 == 16);
        session.CancelRoad();

        Assert.True(session.TryRoadClick(200, 33));
        Assert.Contains(session.PreviewRoad(60, 33), road => road.X0 == 60 && road.Y0 == 33 && road.X1 == 80 && road.Y1 == 33);
        session.CancelRoad();

        Assert.True(session.TryRoadClick(-4, 70));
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
        Assert.Equal(24, session.RoadOriginX);
        Assert.Equal(0, session.RoadOriginY);
        session.CancelRoad();

        Assert.True(session.TryRoadClick(24, -1));
        Assert.Equal(24, session.RoadOriginX);
        Assert.Equal(0, session.RoadOriginY);
        session.CancelRoad();
        Assert.False(session.TryRoadClick(24, 3));

        session.SetTool(PaintTool.RoadTwo);
        Assert.True(session.TryRoadClick(0, 30));
        Assert.True(session.TryRoadClick(40, 30));
        Assert.True(session.TryRoadClick(18, 31));
        Assert.Equal(18, session.RoadOriginX);
        Assert.Equal(30, session.RoadOriginY);
        session.CancelRoad();
        Assert.True(session.TryRoadClick(41, 30));
        Assert.Equal(40, session.RoadOriginX);
        Assert.Equal(30, session.RoadOriginY);
        session.CancelRoad();
        Assert.False(session.TryRoadClick(18, 32));

        session.SetTool(PaintTool.RoadOne);
        Assert.True(session.TryRoadClick(0, 20));
        Assert.True(session.TryRoadClick(40, 20));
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
        Assert.True(session.TryRoadClick(40, 0));
        Assert.True(session.TryRoadClick(40, 60));

        session.SetTool(PaintTool.RoadOne);
        Assert.True(session.TryRoadClick(0, 20));
        Assert.Contains(session.PreviewRoad(41, 20), road => road.X0 == 0 && road.Y0 == 20 && road.X1 == 40 && road.Y1 == 20);
        Assert.True(session.TryRoadClick(41, 20));
        Assert.Contains(block.Roads, road => road.X0 == 0 && road.Y0 == 20 && road.X1 == 40 && road.Y1 == 20 && road.ThicknessMeters == SimConstants.LaneThicknessMeters);

        Assert.True(session.TryRoadClick(0, 12));
        Assert.Contains(session.PreviewRoad(42, 12), road => road.X1 == 42 && road.Y0 == 12 && road.Y1 == 12);
        Assert.True(session.TryRoadClick(42, 12));
        Assert.Contains(block.Roads, road => road.X0 == 0 && road.Y0 == 12 && road.X1 == 40 && road.Y1 == 12);
        Assert.Contains(block.Roads, road => road.X0 == 40 && road.Y0 == 12 && road.X1 == 42 && road.Y1 == 12);
    }

    [Fact]
    public void A_road_stops_at_the_block_border()
    {
        var session = new EditorSession(new CityDocument(8, 8));
        var block = new BlockTemplate("edge", "Edge", 80, 70);
        session.AdoptLoaded(block, select: true);
        session.SetTool(PaintTool.RoadOne);

        Assert.True(session.TryRoadClick(0, 20));
        Assert.Contains(session.PreviewRoad(200, 24), road => road.X0 == 0 && road.Y0 == 20 && road.X1 == 80 && road.Y1 == 20);
        Assert.True(session.TryRoadClick(200, 24));
        Assert.Contains(block.Roads, road => road.X0 == 0 && road.Y0 == 20 && road.X1 == 80 && road.Y1 == 20);

        Assert.True(session.TryRoadClick(10, 20));
        Assert.Contains(session.PreviewRoad(4, -30), road => road.X0 == 10 && road.Y0 == 0 && road.X1 == 10 && road.Y1 == 20);
        Assert.True(session.TryRoadClick(4, -30));
        Assert.Contains(block.Roads, road => road.X0 == 10 && road.Y0 == 0 && road.X1 == 10 && road.Y1 == 20);

        Assert.True(session.TryRoadClick(10, 20));
        Assert.False(session.TryRoadClick(10, 20));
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
        Assert.True(session.TryRoadClick(0, 50));
        Assert.True(session.TryRoadClick(20, 50));
        Assert.True(session.TryRoadClick(20, 50));
        Assert.True(session.TryRoadClick(40, 50));
        var joined = new RoadLine(0, 50, 40, 50, SimConstants.LaneThicknessMeters);
        Assert.Equal(RoadGeometry.Mirrors(joined, square.Width).Count(), Drawn(square).Count);
        Assert.Contains(square.Roads, road => road == joined);

        session.SetTool(PaintTool.RoadTwo);
        Assert.True(session.TryRoadClick(0, 40));
        Assert.True(session.TryRoadClick(30, 40));
        session.SetTool(PaintTool.RoadOne);
        Assert.True(session.TryRoadClick(24, 40));
        Assert.Contains(session.PreviewRoad(36, 40), road => road.X0 == 30 && road.X1 == 36 && road.Y0 == 40 && road.Y1 == 40);
        Assert.DoesNotContain(session.PreviewRoad(36, 40), road => road.Y0 == 40 && road.Y1 == 40 && road.X0 < 30);
        Assert.True(session.TryRoadClick(36, 40));
        Assert.Contains(square.Roads, road => road.ThicknessMeters == SimConstants.LaneThicknessMeters && road.X0 == 30 && road.X1 == 36 && road.Y0 == 40);
        Assert.DoesNotContain(square.Roads, road => road.ThicknessMeters == SimConstants.LaneThicknessMeters && road.Y0 == 40 && road.X0 < 30);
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

        session.SetMode(EditorMode.City);
        Assert.True(session.TryMeasureClick(0, 0));
        Assert.True(session.TryMeasureClick(10, 0));
        Assert.Equal("30 m", session.MeasureLine!.Value.Label);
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

        Assert.True(session.TryRoadClick(0, 50));
        Assert.Contains(session.PreviewRoad(20, 50), road => road.X0 == 0 && road.Y0 == 50 && road.X1 == 20 && road.Y1 == 50);
        Assert.Equal(4, session.PreviewRoad(20, 50).Count);
        Assert.True(session.TryRoadClick(20, 50));
        Assert.Equal(4, Drawn(block).Count);
        Assert.Contains(block.Roads, road => road.X0 == 0 && road.Y0 == 50 && road.X1 == 20 && road.Y1 == 50);
        Assert.Contains(block.Roads, road => road.X0 == 108 && road.Y0 == 50 && road.X1 == 128 && road.Y1 == 50);
        Assert.DoesNotContain(block.Roads, road => road.Y0 == 10 && road.Y1 == 20);

        Assert.True(session.TryRoadClick(0, 40));
        Assert.Contains(session.PreviewRoad(80, 40), road => road.X0 == 0 && road.Y0 == 40 && road.X1 == 64 && road.Y1 == 40);
        Assert.True(session.TryRoadClick(80, 40));
        Assert.Contains(block.Roads, road => road.Y0 == 40 && road.Y1 == 40 && road.X0 == 0 && road.X1 == 128);
        Assert.DoesNotContain(block.Roads, road => road.X0 == 40 && road.X1 == 40 && road.Y0 == 10 && road.Y1 == 64);

        var kept = block.Roads.Select(RoadGeometry.Key).ToHashSet();
        session.SetMirror(MirrorMode.Eight);
        Assert.Equal(kept, block.Roads.Select(RoadGeometry.Key).ToHashSet());

        Assert.True(session.TryRoadClick(4, 40));
        Assert.True(session.TryRoadClick(4, 20));
        Assert.Contains(block.Roads, road => road.X0 == 4 && road.Y0 == 20 && road.X1 == 4 && road.Y1 == 40);
        Assert.Contains(block.Roads, road => road.X0 == 20 && road.Y0 == 4 && road.X1 == 40 && road.Y1 == 4);
        Assert.DoesNotContain(block.Roads, road => road.X0 == 40 && road.X1 == 40 && road.Y0 == 10 && road.Y1 == 64);
        Assert.Contains(block.Roads, road => road.Y0 == 40 && road.Y1 == 40 && road.X0 == 0);
        Assert.Contains(block.Roads, road => road.Y0 == 40 && road.Y1 == 40 && road.X1 == 128);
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
        session.SetTool(PaintTool.RoadOne);
        Assert.True(session.TryRoadClick(0, 40));
        Assert.True(session.TryRoadClick(50, 40));
        Assert.True(session.TryRoadClick(0, 20));
        Assert.True(session.TryRoadClick(50, 20));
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
    }

    [Fact]
    public void A_surveyor_line_follows_the_current_mirror_and_does_not_rewrite_old_lines()
    {
        var session = new EditorSession(new CityDocument(128, 128));
        var block = session.CreateTemplate("Survey", 128);
        session.SetMirror(MirrorMode.Four);
        session.SetTool(PaintTool.RoadOne);
        Assert.True(session.TryRoadClick(0, 40));
        Assert.True(session.TryRoadClick(20, 40));
        Assert.True(session.TryRoadClick(0, 20));
        Assert.True(session.TryRoadClick(20, 20));

        session.SetTool(PaintTool.Survey);
        Assert.True(session.TrySurveyClick(15, 40));
        Assert.True(session.TrySurveyClick(15, 20));
        Assert.Equal(4, block.Surveys.Count);
        Assert.Contains(block.Surveys, line => line.X0 == 15 && line.X1 == 15 && line.Y0 == 20 && line.Y1 == 40);
        Assert.DoesNotContain(block.Surveys, line => line.Y0 == 15 && line.Y1 == 15);

        var kept = block.Surveys.Select(line => line.Key).ToHashSet();
        session.SetMirror(MirrorMode.Eight);
        Assert.Equal(kept, block.Surveys.Select(line => line.Key).ToHashSet());
    }

    [Fact]
    public void A_new_road_splits_a_zone_instead_of_erasing_one_side()
    {
        var session = new EditorSession(new CityDocument(128, 128));
        var block = new BlockTemplate("kept", "Kept", 80, 60);
        session.AdoptLoaded(block, select: true);
        session.SetTool(PaintTool.RoadOne);
        Assert.True(session.TryRoadClick(0, 10));
        Assert.True(session.TryRoadClick(80, 10));
        Assert.True(session.TryRoadClick(0, 40));
        Assert.True(session.TryRoadClick(80, 40));
        session.SetTool(PaintTool.Building);
        session.BuildingUse = BuildingUse.Residential;
        Assert.True(session.TryFillZone(40, 25));
        Assert.True(block.ZoneCovers(20, 25));
        Assert.True(block.ZoneCovers(50, 25));
        Assert.False(block.ZoneCovers(20, 5));

        session.SetTool(PaintTool.RoadOne);
        Assert.True(session.TryRoadClick(30, 0));
        Assert.True(session.TryRoadClick(30, 60));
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
        session.SetTool(PaintTool.RoadOne);
        Assert.True(session.TryRoadClick(0, 20));
        Assert.True(session.TryRoadClick(80, 20));
        Assert.True(session.TryRoadClick(0, 40));
        Assert.True(session.TryRoadClick(80, 40));
        Assert.True(session.TryRoadClick(10, 0));
        Assert.True(session.TryRoadClick(10, 60));
        Assert.True(session.TryRoadClick(70, 0));
        Assert.True(session.TryRoadClick(70, 60));
        session.SetTool(PaintTool.Survey);
        Assert.True(session.TrySurveyClick(10, 30));
        Assert.True(session.TrySurveyClick(70, 30));
        Assert.Contains(block.Surveys, line => line.X0 == 10 && line.X1 == 70 && line.Y0 == 30 && line.Y1 == 30);

        session.SetTool(PaintTool.Building);
        session.BuildingUse = BuildingUse.Office;
        Assert.True(session.TryFillZone(40, 25));
        session.BuildingUse = BuildingUse.Commercial;
        Assert.True(session.TryFillZone(40, 35));

        session.SetTool(PaintTool.RoadOne);
        Assert.True(session.TryRoadClick(40, 0));
        Assert.True(session.TryRoadClick(40, 60));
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
        session.SetTool(PaintTool.RoadOne);
        Assert.True(session.TryRoadClick(0, 20));
        Assert.True(session.TryRoadClick(80, 20));
        Assert.True(session.TryRoadClick(0, 50));
        Assert.True(session.TryRoadClick(80, 50));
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

        session.SetTool(PaintTool.RoadOne);
        Assert.True(session.TryRoadClick(70, 0));
        Assert.True(session.TryRoadClick(70, 60));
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
        session.SetTool(PaintTool.RoadOne);
        Assert.True(session.TryRoadClick(0, 40));
        Assert.True(session.TryRoadClick(40, 40));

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
    public void A_block_remembers_whether_it_was_edited_in_four_way_or_eight_way()
    {
        var directory = Path.Combine(Path.GetTempPath(), "megablock-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var session = new EditorSession(new CityDocument(256, 256));
            var four = session.CreateTemplate("Alpha", 128);
            session.SetMirror(MirrorMode.Four);
            var eight = session.CreateTemplate("Beta", 128);
            Assert.Equal(MirrorMode.Eight, session.Mirror);
            Assert.Equal(MirrorMode.Eight, eight.Mirror);
            Assert.True(session.TryEdit(four.Id, out _));
            Assert.Equal(MirrorMode.Four, session.Mirror);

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
            var loadedEight = loaded.Session.Library.All.Single(template => template.Name == "Beta");
            Assert.True(loaded.Session.TryEdit(loadedEight.Id, out _));
            Assert.Equal(MirrorMode.Eight, loaded.Session.Mirror);
            Assert.True(loaded.Session.TryEdit(four.Id, out _));
            Assert.Equal(MirrorMode.Four, loaded.Session.Mirror);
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
            Assert.Equal(10, beta.RulerSpacing);
            Assert.Equal(10, beta.RulerSpacingY);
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
            Assert.Equal(10, loadedBeta.RulerSpacing);
            Assert.Equal(10, loadedBeta.RulerSpacingY);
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

        Assert.True(session.TryRoadClick(0, 20));
        Assert.True(session.TryRoadClick(12, 20));
        Assert.Contains(block.Roads, road => road.X0 == 0 && road.Y0 == 20 && road.X1 == 12 && road.Y1 == 20 && road.ThicknessMeters == SimConstants.LaneThicknessMeters);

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
        session.SetTool(PaintTool.RoadOne);
        Assert.True(session.TryRoadClick(0, 30));
        Assert.True(session.TryRoadClick(80, 30));
        Assert.True(session.TryRoadClick(40, 0));
        Assert.True(session.TryRoadClick(40, 60));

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
        Assert.True(session.TryRoadClick(0, 20));
        Assert.True(session.TryRoadClick(64, 20));
        Assert.True(session.TryRoadClick(40, 0));
        Assert.True(session.TryRoadClick(40, 64));

        session.SetTool(PaintTool.Empty);
        Assert.True(session.TryErasePoint(20, 20));
        Assert.Contains(block.Roads, road => road.Y0 == 20 && road.Y1 == 20 && road.X0 == 40 && road.X1 == 88);
        Assert.Contains(block.Roads, road => road.Y0 == 108 && road.Y1 == 108 && road.X0 == 40 && road.X1 == 88);
        Assert.DoesNotContain(Drawn(block), road => road.Y0 == 20 && road.X0 < 40);
        Assert.DoesNotContain(Drawn(block), road => road.Y0 == 20 && road.X1 > 88);
        Assert.Contains(block.Roads, road => road.X0 == 40 && road.X1 == 40 && road.Y0 == 0);
        Assert.Contains(block.Roads, road => road.X0 == 40 && road.X1 == 40 && road.Y1 == 128);
        Assert.Contains(block.Roads, road => road.X0 == 88 && road.X1 == 88 && road.Y0 == 0);
        Assert.Contains(block.Roads, road => road.X0 == 88 && road.X1 == 88 && road.Y1 == 128);
    }

    [Fact]
    public void Erase_preview_highlights_only_land_that_is_zoned()
    {
        var session = new EditorSession(new CityDocument(128, 128));
        var block = new BlockTemplate("preview", "Preview", 80, 60);
        session.AdoptLoaded(block, select: true);
        session.SetTool(PaintTool.RoadOne);
        Assert.True(session.TryRoadClick(0, 30));
        Assert.True(session.TryRoadClick(80, 30));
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
        session.SetTool(PaintTool.RoadOne);
        Assert.True(session.TryRoadClick(0, 40));
        Assert.True(session.TryRoadClick(80, 40));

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
        session.SetTool(PaintTool.RoadOne);
        Assert.True(session.TryRoadClick(0, 41));
        Assert.True(session.TryRoadClick(41, 0));

        session.SetTool(PaintTool.Survey);
        Assert.True(session.TrySurveyClick(0, 20));
        Assert.True(session.TrySurveyClick(11, 31));
        Assert.Contains(block.Surveys, line => line.X0 == 0 && line.Y0 == 20 && line.X1 == 10.5f && line.Y1 == 30.5f);

        Assert.True(session.TrySurveyClick(0, 10));
        Assert.True(session.TrySurveyClick(15, 25));
        Assert.Contains(block.Surveys, line => line.X0 == 0 && line.Y0 == 10 && line.X1 == 15.5f && line.Y1 == 25.5f);

        session.SetTool(PaintTool.RoadOne);
        Assert.True(session.TryRoadClick(0, 40));
        Assert.True(session.TryRoadClick(40, 0));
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
        session.SetTool(PaintTool.RoadTwo);
        Assert.True(session.TryRoadClick(40, 0));
        Assert.True(session.TryRoadClick(40, 60));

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
        session.SetTool(PaintTool.RoadOne);
        Assert.True(session.TryRoadClick(0, 20));
        Assert.True(session.TryRoadClick(80, 20));
        Assert.True(session.TryRoadClick(0, 40));
        Assert.True(session.TryRoadClick(80, 40));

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
        session.SetTool(PaintTool.RoadOne);
        Assert.True(session.TryRoadClick(10, 0));
        Assert.True(session.TryRoadClick(10, 60));
        Assert.True(session.TryRoadClick(70, 0));
        Assert.True(session.TryRoadClick(70, 60));
        Assert.True(session.TryRoadClick(0, 20));
        Assert.True(session.TryRoadClick(80, 20));
        Assert.True(session.TryRoadClick(0, 50));
        Assert.True(session.TryRoadClick(80, 50));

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
