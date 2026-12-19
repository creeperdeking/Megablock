using Xunit;

namespace Megablock.Tests;

public class DocumentTests
{
    [Fact]
    public void Map_cursor_counts_blocks_from_the_center_and_reads_altitude()
    {
        var block = EditorConstants.BlockCells;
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

        var map = EditorConstants.DefaultCitySize;
        var blocks = EditorConstants.MapBlocks;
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
        var inside = 2 * EditorConstants.BlockCells + 10;
        var down = EditorConstants.BlockCells + 10;
        Assert.Equal("—", MapCursor.Describe(-1, down, map, map, null));
        Assert.Contains("River flow 8.5 m³/s", MapCursor.Describe(inside, EditorConstants.BlockCells * 3 + 10, map, map, null));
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
    public void New_cities_start_in_1860_and_explicit_years_round_trip()
    {
        var directory = Path.Combine(Path.GetTempPath(), "megablock-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var session = new EditorSession(new CityDocument(8, 8));
            Assert.Equal(1860, session.City.Year);
            session.City.Year += 2;
            ProjectStore.Save(session, directory);
            Assert.Equal(1862, ProjectStore.Load(directory).Session.City.Year);

            Assert.Throws<InvalidDataException>(() =>
                ProjectStore.ParseCity("""{"version":1,"width":8,"height":8,"placements":[]}""", []));
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void City_placements_without_imports_have_zero_source_totals()
    {
        var session = new EditorSession(new CityDocument(512, 256));
        session.UseStamp();
        Assert.True(session.TryStamp(0, 0));
        Assert.True(session.TryStamp(256, 0));

        Assert.Equal((0d, 0d, 0d), session.City.SourceTotals());
    }

    [Fact]
    public void Save_and_load_roundtrip_city_blocks()
    {
        var directory = Path.Combine(Path.GetTempPath(), "megablock-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var session = new EditorSession(new CityDocument(640, 600));
            session.UseStamp();
            Assert.True(session.TryStamp(1, 1));
            ProjectStore.Save(session, directory);

            var loaded = ProjectStore.Load(directory);
            Assert.Empty(loaded.Warnings);
            Assert.Single(loaded.Session.City.Placements);
            Assert.Equal(640, loaded.Session.City.Width);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void View_remembers_map_camera_and_layers()
    {
        var directory = Path.Combine(Path.GetTempPath(), "megablock-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var session = new EditorSession(new CityDocument(64, 64));
            ProjectStore.Save(session, directory);
            ProjectStore.SaveView(directory, new EditorView(1200f, -40f, 0.25f));

            var map = ProjectStore.Load(directory);
            Assert.True(map.View.HasMapCamera);
            Assert.Equal(1200f, map.View.MapX);
            Assert.Equal(-40f, map.View.MapY);
            Assert.Equal(0.25f, map.View.MapZoom);
            Assert.Equal(MapLayers.All, map.View.ShownLayers);

            Assert.Equal(0f, map.View.UiScale);
            Assert.DoesNotContain("uiScale", File.ReadAllText(Path.Combine(directory, "view.json")));
            var hidden = MapLayers.All with { Rivers = false, Elevations = false, Zoning = true, Reference = true };
            ProjectStore.SaveView(directory, new EditorView(1200f, -40f, 0.25f, hidden.ToMask(), 1.75f));
            var layers = ProjectStore.Load(directory);
            Assert.Equal(hidden, layers.View.ShownLayers);
            Assert.Equal(1.75f, layers.View.UiScale);

            File.WriteAllText(Path.Combine(directory, "view.json"), """{"tab":0,"mapX":1200,"mapY":-40,"mapZoom":0.25}""");
            Assert.Equal(MapLayers.All, ProjectStore.Load(directory).View.ShownLayers);

            // The former block, road and zone editors shared the map's layer preferences.
            foreach (int tab in new[] { 1, 2, 3 })
            {
                string legacy = $$"""{"tab":{{tab}},"mapX":12,"mapY":15,"mapZoom":0.2,"layers":{{hidden.ToMask()}}}""";
                File.WriteAllText(Path.Combine(directory, "view.json"), legacy);
                var reopened = ProjectStore.Load(directory);
                Assert.False(reopened.View.HasMapCamera);
                Assert.Equal(hidden, reopened.View.ShownLayers);
                Assert.Equal(legacy, File.ReadAllText(Path.Combine(directory, "view.json")));
            }

            Assert.Equal(EditorView.Default, ProjectStore.Load(Path.Combine(directory, "missing")).View);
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
            var block = EditorConstants.BlockCells;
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

            File.WriteAllText(Path.Combine(directory, "city.json"), """{"version":3,"width":512,"height":512,"placements":[]}""");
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
            var block = EditorConstants.BlockCells;
            var step = EditorConstants.InfrastructureCells;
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
        var step = EditorConstants.InfrastructureCells;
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
        var step = EditorConstants.InfrastructureCells;
        var grid = new HalfBlockAltitudes(step, 2, 2, [-20f, -20f, -20f, 20f]);
        var lines = ContourLines.Build(grid);
        Assert.Contains(lines, line => line.SeaLevel);
        Assert.DoesNotContain(lines, line => line.SeaLevel && line.Index);
    }

    [Fact]
    public void Every_hundred_meters_is_written_on_the_contour()
    {
        var step = EditorConstants.InfrastructureCells;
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
        var step = EditorConstants.InfrastructureCells;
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
        var block = EditorConstants.BlockCells;
        var half = EditorConstants.InfrastructureCells;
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
        var half = EditorConstants.InfrastructureCells;
        var session = new EditorSession(new CityDocument(EditorConstants.BlockCells, EditorConstants.BlockCells));
        session.UseInfrastructure(InfrastructureKind.Railway);
        Assert.True(session.TryTraceInfrastructure(half - 20, 10));
        Assert.Equal(half, session.TraceOriginX);
        Assert.Equal(0, session.TraceOriginY);
        Assert.True(session.TryTraceInfrastructure(EditorConstants.BlockCells - 10, half + 15));
        Assert.True(session.FinishTrace());
        var link = Assert.Single(session.City.Infrastructure.Links());
        Assert.Equal(half, Math.Min(link.X0, link.X1));
        Assert.Equal(EditorConstants.BlockCells, Math.Max(link.X0, link.X1));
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
        var city = new CityDocument(EditorConstants.DefaultCitySize, EditorConstants.DefaultCitySize);
        city.HalfBlockAltitudes = valley;
        var session = new EditorSession(city);
        session.UseInfrastructure(InfrastructureKind.Dam);
        RiverCourse.Use(RiverGraph.Empty);

        Assert.Equal("crosses no river", session.DamRiverNote(15.4f, 7.25f, 80f, 7.25f));
        Assert.True(session.TryPlaceDam(15.4f, 7.25f));
        Assert.True(session.TryPlaceDam(80f, 7.25f));
        var dry = Assert.Single(session.City.Infrastructure.Strokes(InfrastructureKind.Dam));
        Assert.True(session.TryInspectStroke(dry, out _, out var dryLines, out _, out _, out _));
        Assert.Contains("River flow —", dryLines);
        Assert.True(session.TryUndo());

        var y = 7.25f / EditorConstants.DefaultCitySize;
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
        var cap = DamFace.CrestWidthMeters / EditorConstants.CellSizeMeters;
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
        session.UseInfrastructure(InfrastructureKind.Conduit);
        Assert.True(session.TryHydroClick(20f, 30f));
        var plant = Assert.Single(session.City.HydroPlants);
        Assert.Equal(0, plant.X);
        Assert.Equal(0, plant.Y);
        Assert.Equal(EditorConstants.InfrastructureCells, plant.Size);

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

        Assert.True(session.TryHydroClick(end.X + EditorConstants.InfrastructureCells, end.Y));
        Assert.True(session.FinishTrace());
        Assert.Single(session.City.HydroPlants);
        Assert.Equal(3, session.City.HydroConduits.Count);
        Assert.Equal(end.X + EditorConstants.InfrastructureCells, session.City.HydroConduits[^1].X, 0.1f);
        Assert.Equal(end.Y, session.City.HydroConduits[^1].Y, 0.1f);
        Assert.Equal(start.X, session.City.HydroConduits[0].X, 0.1f);

        Assert.True(session.TryHydroClick(start.X, start.Y + 12f, 8f));
        Assert.Equal((int)start.X, session.TraceOriginX);
        Assert.Equal((int)start.Y, session.TraceOriginY);
        Assert.True(session.TryHydroClick(start.X, start.Y - EditorConstants.InfrastructureCells));
        Assert.True(session.FinishTrace());
        Assert.Equal(start.X, session.City.HydroConduits[^1].X, 0.1f);
        Assert.Equal(start.Y - EditorConstants.InfrastructureCells, session.City.HydroConduits[^1].Y, 0.1f);
        Assert.Equal(end.X + EditorConstants.InfrastructureCells, session.City.HydroConduits[0].X, 0.1f);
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
            (2.2f / EditorConstants.MapBlocks, 1.2f / EditorConstants.MapBlocks),
            (2.8f / EditorConstants.MapBlocks, 1.8f / EditorConstants.MapBlocks),
        ];
        RiverCourse.Use(new RiverGraph(
            [new RiverNode(regional[0].X, regional[0].Y), new RiverNode(regional[1].X, regional[1].Y)],
            [new RiverEdge(0, 1, 300f, regional)]));
        var session = new EditorSession(new CityDocument(EditorConstants.DefaultCitySize, EditorConstants.DefaultCitySize));
        session.UseInfrastructure(InfrastructureKind.Conduit);
        Assert.False(session.TryHydroClick(20f, 30f));
        Assert.Empty(session.City.HydroPlants);
        Assert.Contains("river", session.Status, StringComparison.OrdinalIgnoreCase);

        var placed = session.TryHydroClick(2 * EditorConstants.BlockCells + 20f, EditorConstants.BlockCells + 20f);
        Assert.True(placed);
        var plant = Assert.Single(session.City.HydroPlants);
        Assert.Equal(2 * EditorConstants.BlockCells, plant.X);
        Assert.Equal(EditorConstants.BlockCells, plant.Y);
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
            var block = EditorConstants.BlockCells;
            var session = new EditorSession(new CityDocument(block * 2, block * 2));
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
            var block = EditorConstants.BlockCells;
            var session = new EditorSession(new CityDocument(block * 2, block * 2));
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

        var block = EditorConstants.BlockCells;
        var session = new EditorSession(new CityDocument(block * 4, block * 4));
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
        var block = EditorConstants.BlockCells;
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
        Assert.Equal(192, HighwayJunctions.FootprintMeters(HighwayJunctionKind.GradeSeparated));
        Assert.Equal(768, HighwayJunctions.FootprintMeters(HighwayJunctionKind.Connected));
        Assert.True(HighwayJunctions.FootprintCells(HighwayJunctionKind.GradeSeparated) < HighwayJunctions.FootprintCells(HighwayJunctionKind.Connected));

        var directory = Path.Combine(Path.GetTempPath(), "megablock-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var session = new EditorSession(new CityDocument(block * 4, block * 4));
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
        var block = EditorConstants.BlockCells;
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
        var block = EditorConstants.BlockCells;
        var half = EditorConstants.InfrastructureCells;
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
    public void City_infrastructure_roundtrip_and_undo()
    {
        var directory = Path.Combine(Path.GetTempPath(), "megablock-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var session = new EditorSession(new CityDocument(256, 256));
            session.UseInfrastructure(InfrastructureKind.Railway);
            Assert.True(session.TryTraceInfrastructure(0, 0));
            Assert.True(session.TryTraceInfrastructure(EditorConstants.BlockCells, 0));
            Assert.True(session.TryTraceInfrastructure(EditorConstants.BlockCells, EditorConstants.BlockCells));
            session.UndoTraceNode();
            Assert.Single(session.OpenTrace);
            Assert.Equal(EditorConstants.BlockCells, session.TraceOriginX);
            Assert.Equal(0, session.TraceOriginY);
            session.UndoTraceNode();
            Assert.Empty(session.OpenTrace);
            Assert.Equal(0, session.TraceOriginX);
            session.UndoTraceNode();
            Assert.Empty(session.City.Infrastructure.Edges);
            Assert.False(session.HasTraceOrigin);
            Assert.True(session.TryTraceInfrastructure(0, 0));
            Assert.True(session.TryTraceInfrastructure(EditorConstants.BlockCells, 0));
            Assert.True(session.FinishTrace());
            session.UseInfrastructure(InfrastructureKind.Aqueduct);
            Assert.True(session.TryTraceInfrastructure(0, 0));
            Assert.True(session.TryTraceInfrastructure(0, EditorConstants.BlockCells));
            Assert.True(session.FinishTrace());
            ProjectStore.Save(session, directory);

            var loaded = ProjectStore.Load(directory);
            Assert.Equal(3, loaded.Session.City.Infrastructure.Nodes.Count);
            Assert.Equal(2, loaded.Session.City.Infrastructure.Edges.Count);
            Assert.Contains(loaded.Session.City.Infrastructure.Links(), link => link.Kind == InfrastructureKind.Railway && link.X1 == EditorConstants.BlockCells);
            Assert.Contains(loaded.Session.City.Infrastructure.Links(), link => link.Kind == InfrastructureKind.Aqueduct && link.Y1 == EditorConstants.BlockCells);

            Assert.True(session.TryUndo());
            Assert.Single(session.City.Infrastructure.Edges);
            Assert.True(session.TryUndo());
            Assert.Empty(session.City.Infrastructure.Edges);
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
        var step = EditorConstants.BlockCells;
        var session = new EditorSession(new CityDocument(step * 2, step * 2));
        session.UseStamp();
        Assert.Equal(PaintTool.Stamp, session.Tool);
        Assert.True(session.TryStamp(step + 10, 20));
        Assert.True(session.TryStamp(10, 20));
        Assert.Equal(2, session.City.Placements.Count);
        Assert.Contains(session.City.Placements, placement => placement.X == step && placement.Y == 0);
        Assert.Contains(session.City.Placements, placement => placement.X == 0 && placement.Y == 0);
        Assert.True(session.TryStamp(step + 10, 20));
        Assert.Equal(2, session.City.Placements.Count);
        Assert.True(session.TryRemoveCityBlock(step + 3, 4));
        Assert.Single(session.City.Placements);
        Assert.Equal(0, session.City.Placements[0].X);
        Assert.True(session.TryUndo());
        Assert.Equal(2, session.City.Placements.Count);
    }

    [Fact]
    public void Map_brush_places_every_block_inside_its_radius()
    {
        var step = EditorConstants.BlockCells;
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
        session.SetBrush(StampBrushShape.Square, 3);
        session.UseStamp();
        Assert.True(session.TryStamp(step * 2 + 4, step * 2 + 8));
        Assert.Equal(9, session.City.Placements.Count);
        Assert.Contains(session.City.Placements, placement => placement.X == step && placement.Y == step);
        Assert.Contains(session.City.Placements, placement => placement.X == step * 3 && placement.Y == step * 3);
        Assert.DoesNotContain(session.City.Placements, placement => placement.X == 0);

        session.SetBrush(StampBrushShape.Circle, 5);
        Assert.True(session.TryStamp(step * 2, step * 2));
        Assert.Equal(21, session.City.Placements.Count);
        Assert.Contains(session.City.Placements, placement => placement.X == step * 4 && placement.Y == step * 3);
        Assert.DoesNotContain(session.City.Placements, placement => placement.X == step * 4 && placement.Y == step * 4);
        Assert.True(session.TryUndo());
        Assert.Equal(9, session.City.Placements.Count);

        Assert.True(session.TryRemoveCityBlock(step * 2 + 1, step * 2 + 1));
        Assert.Empty(session.City.Placements);
        Assert.True(session.TryUndo());
        Assert.Equal(9, session.City.Placements.Count);
    }

    private static int BrushCount(StampBrushShape shape, int size)
    {
        var step = EditorConstants.BlockCells;
        var cells = new List<(int X, int Y)>();
        StampBrush.Collect(step * 10, step * 10, step * 40, step * 40, shape, size, cells);
        return cells.Count;
    }

    [Fact]
    public void Area_delete_clips_the_part_inside_the_rectangle()
    {
        var block = EditorConstants.BlockCells;
        var session = new EditorSession(new CityDocument(block * 4, block * 4));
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
        var block = EditorConstants.BlockCells;
        var half = EditorConstants.InfrastructureCells;
        var session = new EditorSession(new CityDocument(block * 4, block * 4));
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
    public void Empty_directory_starts_an_idle_city()
    {
        var directory = Path.Combine(Path.GetTempPath(), "megablock-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var loaded = ProjectStore.Load(directory);
            Assert.True(loaded.CreatedDefault);
            Assert.Empty(loaded.Session.City.Placements);
            Assert.Empty(Directory.GetFileSystemEntries(directory));
            Assert.Equal(EditorConstants.DefaultCitySize, loaded.Session.City.Width);
            Assert.Equal(EditorConstants.MapBlocks, loaded.Session.City.Width / EditorConstants.BlockCells);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Measure_reports_straight_and_diagonal_lengths_without_editing()
    {
        var map = new EditorSession(new CityDocument(512, 512));
        map.UseMeasure();
        Assert.True(map.TryMeasureClick(10, 20));
        Assert.Equal(0, map.MeasureOriginX);
        Assert.Equal(0, map.MeasureOriginY);
        Assert.True(map.TryPreviewMeasure(200, 90, out var mapPreview));
        Assert.Equal(new MeasureSegment(0, 0, 256, 128), mapPreview);
        Assert.True(map.TryMeasureClick(200, 90));
        Assert.Equal(mapPreview, map.MeasureLine);
        var span = MathF.Sqrt(256f * 256f + 128f * 128f) * EditorConstants.CellSizeMeters;
        Assert.Equal(span, map.MeasureLine!.Value.Meters, 3);
        Assert.True(map.TryMeasureClick(0, 0));
        Assert.True(map.TryMeasureClick(128, 0));
        Assert.Equal("384 m", map.MeasureLine!.Value.Label);
        map.UseSelect();
        Assert.Null(map.MeasureLine);
        Assert.False(map.TryUndo());
    }

    [Fact]
    public void Newer_city_version_is_rejected()
    {
        Assert.Throws<InvalidDataException>(() =>
            ProjectStore.ParseCity("""{"version":99,"width":512,"height":512}""", []));
    }

    [Fact]
    public void Undo_and_redo_step_through_committed_edits()
    {
        var session = new EditorSession(new CityDocument(512, 512));
        session.UseStamp();
        Assert.True(session.TryStamp(0, 0));
        Assert.True(session.TryStamp(256, 0));
        Assert.True(session.TryUndo());
        Assert.Equal(new Placement(0, 0), Assert.Single(session.City.Placements));
        Assert.True(session.TryRedo());
        Assert.Equal(2, session.City.Placements.Count);
        Assert.True(session.TryUndo());
        Assert.True(session.TryStamp(0, 256));
        Assert.False(session.TryRedo());
        session.AdoptCity(new CityDocument(512, 512));
        Assert.False(session.TryUndo());
        Assert.Empty(session.City.Placements);
    }
}
