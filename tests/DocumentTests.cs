using Xunit;

namespace Megablock.Tests;

public class DocumentTests
{
    [Fact]
    public void Residential_floor_area_becomes_population_capacity()
    {
        var library = new TemplateLibrary();
        var block = new BlockTemplate("house", "House", 2, 2);
        block.SetCell(0, 0, Cell.Building(4, BuildingUse.Residential));
        block.SetCell(1, 0, Cell.Road);
        block.SetCell(1, 1, Cell.Intersection);
        library.Add(block);
        TemplateMath.Recompute(block, library);

        Assert.Equal(400, block.Stats.FloorAreaM2, 3);
        Assert.Equal(400.0 / 30.0, block.Stats.PopulationCapacity, 3);
        Assert.Equal(0, block.Stats.Jobs, 3);
        Assert.Equal(800, block.Stats.RoadCapacityPerHour, 3);
    }

    [Fact]
    public void Workplace_and_mixed_uses_split_floor_area()
    {
        var library = new TemplateLibrary();
        var block = new BlockTemplate("uses", "Uses", 2, 1);
        block.SetCell(0, 0, Cell.Building(4, BuildingUse.Workplace));
        block.SetCell(1, 0, Cell.Building(4, BuildingUse.Mixed));
        library.Add(block);
        TemplateMath.Recompute(block, library);

        Assert.Equal(800, block.Stats.FloorAreaM2, 3);
        Assert.Equal(20, block.Stats.Jobs - (400.0 / 40.0), 3);
        Assert.Equal(400.0 / 60.0, block.Stats.PopulationCapacity, 3);
        Assert.Equal(20 + (400.0 / 40.0), block.Stats.Jobs, 3);
    }

    [Fact]
    public void Stamped_blocks_add_stats_without_copying_cells()
    {
        var session = new EditorSession(new CityDocument(32, 32));
        var child = session.CreateTemplate("Corner", 4, 4);
        session.SetTool(PaintTool.Building);
        session.BuildingFloors = 4;
        session.BuildingUse = BuildingUse.Residential;
        Assert.True(session.TryPaint(0, 0));
        session.EndStroke();

        var parent = session.CreateTemplate("Mega", 8, 8);
        parent.SetCell(0, 0, Cell.Building(4, BuildingUse.Residential));
        session.UseStamp(child.Id);
        session.TryEdit(parent.Id, out var error);
        Assert.Null(error);
        Assert.True(session.TryStamp(0, 0));
        Assert.Equal(CellKind.Empty, parent.Get(0, 0).Kind);
        Assert.False(session.TryStamp(2, 0));
        Assert.True(session.TryStamp(4, 0));
        Assert.Equal(child.Stats.PopulationCapacity * 2, parent.Stats.PopulationCapacity, 3);
        Assert.Single(parent.Cells, cell => cell.Kind == CellKind.Building);
    }

    [Fact]
    public void Stamping_a_block_into_itself_is_rejected()
    {
        var session = new EditorSession(new CityDocument(32, 32));
        var host = session.CreateTemplate("Host", 16, 16);
        var inner = session.CreateTemplate("Inner", 4, 4);
        session.UseStamp(inner.Id);
        session.TryEdit(host.Id, out _);
        Assert.True(session.TryStamp(0, 0));

        session.TryEdit(inner.Id, out _);
        session.UseStamp(host.Id);
        var wide = session.CreateTemplate("Wide", 32, 32);
        session.UseStamp(host.Id);
        session.TryEdit(wide.Id, out _);
        Assert.True(session.TryStamp(0, 0));

        session.TryEdit(host.Id, out _);
        session.UseStamp(wide.Id);
        Assert.False(session.TryStamp(0, 0));
        Assert.Contains("loop", session.Status, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Editing_a_child_updates_the_parent_on_stroke_end()
    {
        var session = new EditorSession(new CityDocument(32, 32));
        var child = session.CreateTemplate("Child", 4, 4);
        var parent = session.CreateTemplate("Parent", 8, 8);
        session.UseStamp(child.Id);
        session.TryEdit(parent.Id, out _);
        Assert.True(session.TryStamp(0, 0));
        var parentRevision = parent.Revision;

        session.TryEdit(child.Id, out _);
        session.SetTool(PaintTool.Road);
        Assert.True(session.TryPaint(1, 1));
        Assert.Equal(parentRevision, parent.Revision);

        session.EndStroke();
        Assert.True(parent.Revision > parentRevision);
        Assert.Equal(child.Stats.RoadCapacityPerHour, parent.Stats.RoadCapacityPerHour, 3);
    }

    [Fact]
    public void City_placements_sum_template_stats_and_leave_the_lattice_idle()
    {
        var session = new EditorSession(new CityDocument(8, 6));
        var block = session.CreateTemplate("Row", 2, 1);
        session.SetTool(PaintTool.Road);
        session.TryPaint(0, 0);
        session.EndStroke();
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
        var child = new BlockTemplate("child", "Child", 1, 1);
        child.SetCell(0, 0, Cell.Building(2, BuildingUse.Workplace));
        var parent = new BlockTemplate("parent", "Parent", 2, 1);
        parent.SetCell(0, 0, Cell.Road);
        library.Add(child);
        library.Add(parent);
        parent.AddChild(new Placement(child.Id, 1, 0));
        TemplateMath.RecomputeAll(library);

        var pixels = TemplateImage.Bake(parent, library, 1);
        Assert.Equal(CellPalette.Road, pixels[0]);
        Assert.Equal(CellPalette.Workplace, pixels[1]);

        var fine = TemplateImage.Bake(parent, library, 4);
        Assert.Equal(CellPalette.Road, fine[0]);
        Assert.Equal(8, 2 * 4);
        Assert.Equal(CellPalette.Workplace, fine[4]);
    }

    [Fact]
    public void Intersection_bake_keeps_a_node_in_the_middle_of_the_cell()
    {
        var library = new TemplateLibrary();
        var block = new BlockTemplate("cross", "Cross", 1, 1);
        block.SetCell(0, 0, Cell.Intersection);
        library.Add(block);
        var pixels = TemplateImage.Bake(block, library, 4);
        Assert.Equal(CellPalette.Road, pixels[0]);
        Assert.Equal(CellPalette.Intersection, pixels[1 * 4 + 1]);
    }

    [Fact]
    public void Save_and_load_roundtrip_cells_children_and_city()
    {
        var directory = Path.Combine(Path.GetTempPath(), "megablock-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var session = new EditorSession(new CityDocument(12, 10));
            var child = session.CreateTemplate("Leaf", 2, 2);
            session.SetTool(PaintTool.Intersection);
            session.TryPaint(0, 0);
            session.EndStroke();
            var parent = session.CreateTemplate("Parent", 6, 4);
            session.UseStamp(child.Id);
            session.TryEdit(parent.Id, out _);
            Assert.True(session.TryStamp(2, 1));
            session.SetMode(EditorMode.City);
            session.UseStamp(parent.Id);
            Assert.True(session.TryStamp(1, 1));
            ProjectStore.Save(session, directory);

            var loaded = ProjectStore.Load(directory);
            Assert.Empty(loaded.Warnings);
            Assert.Equal(2, loaded.Session.Library.Count);
            var loadedParent = loaded.Session.Library.All.Single(template => template.Name == "Parent");
            Assert.Equal(parent.Stats, loadedParent.Stats);
            Assert.Single(loadedParent.Children);
            Assert.Equal(2, loadedParent.Children[0].X);
            Assert.Equal(1, loadedParent.Children[0].Y);
            Assert.Equal(CellKind.Intersection, loaded.Session.Library.Find(loadedParent.Children[0].TemplateId)!.Get(0, 0).Kind);
            Assert.Single(loaded.Session.City.Placements);
            Assert.Equal(parent.Id, loaded.Session.City.Placements[0].TemplateId);
            Assert.Equal(12, loaded.Session.City.Width);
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
            Assert.Equal(16, block.Width);
            Assert.Equal(16, block.Height);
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
    public void Cell_pack_roundtrip()
    {
        var cell = Cell.Building(12, BuildingUse.Mixed);
        Assert.Equal(cell, Cell.Unpack(cell.Pack()));
        Assert.Equal(Cell.Road, Cell.Unpack(Cell.Road.Pack()));
        Assert.Equal(Cell.Intersection, Cell.Unpack(Cell.Intersection.Pack()));
        Assert.Equal(CellKind.Empty, Cell.Unpack(999).Kind);
    }
}
