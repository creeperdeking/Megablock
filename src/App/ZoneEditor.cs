using Godot;

namespace Megablock;

public partial class ZoneEditor : Control
{
    private readonly string _directory;
    private readonly List<SavedZone> _saved = new();
    private ZoneDesign _design = ZoneDesign.Residential();
    private ZonePreview _view = null!;
    private OptionButton _use = null!;
    private SpinBox _floors = null!;
    private SpinBox _lotWidth = null!;
    private SpinBox _lotDepth = null!;
    private SpinBox _coverage = null!;
    private SpinBox _front = null!;
    private SpinBox _back = null!;
    private SpinBox _side = null!;
    private SpinBox _households = null!;
    private SpinBox _people = null!;
    private SpinBox _living = null!;
    private SpinBox _parking = null!;
    private HSlider _wealth = null!;
    private HSlider _construction = null!;
    private HSlider _material = null!;
    private HSlider _land = null!;
    private HSlider _electricity = null!;
    private HSlider _transport = null!;
    private Label _wealthValue = null!;
    private Label _constructionValue = null!;
    private Label _materialValue = null!;
    private Label _landValue = null!;
    private Label _electricityValue = null!;
    private Label _transportValue = null!;
    private LineEdit _name = null!;
    private GridContainer _grid = null!;
    private Label _readout = null!;
    private Label _wall = null!;
    private Label _footprint = null!;
    private Label _floor = null!;
    private Label _free = null!;
    private Label _lot = null!;
    private Label _note = null!;
    private int _selected = -1;
    private bool _loading;

    public ZoneEditor(string dataDirectory)
    {
        _directory = Path.Combine(dataDirectory, "zones");
    }

    public override void _Ready()
    {
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        SizeFlagsVertical = SizeFlags.ExpandFill;

        var root = new HBoxContainer();
        root.SetAnchorsPreset(LayoutPreset.FullRect);
        root.AddThemeConstantOverride("separation", 10);
        AddChild(root);
        root.AddChild(BuildMeasures());

        var left = new VBoxContainer();
        left.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        left.SizeFlagsVertical = SizeFlags.ExpandFill;
        left.SizeFlagsStretchRatio = 1.4f;
        left.AddThemeConstantOverride("separation", 10);
        root.AddChild(left);

        var previewWrap = new PanelContainer();
        previewWrap.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        previewWrap.SizeFlagsVertical = SizeFlags.ExpandFill;
        previewWrap.SizeFlagsStretchRatio = 1.3f;
        previewWrap.AddThemeStyleboxOverride("panel", UiKit.PanelStyle());
        left.AddChild(previewWrap);

        _view = new ZonePreview { Design = _design };
        _view.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _view.SizeFlagsVertical = SizeFlags.ExpandFill;
        previewWrap.AddChild(_view);
        left.AddChild(BuildCosts());

        var rightWrap = new PanelContainer
        {
            CustomMinimumSize = new Vector2(420, 0),
        };
        rightWrap.SizeFlagsVertical = SizeFlags.ExpandFill;
        rightWrap.AddThemeStyleboxOverride("panel", UiKit.PanelStyle());
        root.AddChild(rightWrap);

        var right = new VBoxContainer();
        right.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        right.AddThemeConstantOverride("separation", 10);
        rightWrap.AddChild(right);
        right.AddChild(UiKit.Body("The lot sits beside the road."));

        _use = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _use.AddItem("Residential", (int)BuildingUse.Residential);
        _use.Select(0);
        right.AddChild(Field("Use", _use));

        _households = Spin(1, 400, _design.Households, 1, true);
        _people = Spin(0.1, 20, _design.PeoplePerHousehold, 0.1, false);
        _living = Spin(1, 200, _design.LivingSpacePerPersonM2, 1, true);
        _living.Suffix = " m²";
        _parking = Spin(0, 8, _design.ParkingPerHousehold, 0.1, false);
        _floors = Spin(1, SimConstants.MaxBuildingFloors, _design.MaxFloors, 1, true);
        _lotWidth = Spin(6, 120, _design.LotWidthMeters, 1, true);
        _lotWidth.Suffix = " m";
        _lotDepth = Spin(6, ZoneDesign.ParcelDepthMeters, _design.LotDepthMeters, 1, true);
        _lotDepth.Suffix = " m";
        _lotDepth.TooltipText = "How deep the lot is, up to 48 m.";
        _coverage = Spin(5, 100, _design.Coverage * 100f, 5, true);
        _coverage.Suffix = " %";
        _front = SetbackSpin(_design.FrontSetbackMeters);
        _back = SetbackSpin(_design.BackSetbackMeters);
        _side = SetbackSpin(_design.SideSetbackMeters);
        right.AddChild(Field("Households", _households));
        right.AddChild(Field("People per household", _people));
        right.AddChild(Field("Living space per person", _living));
        right.AddChild(Field("Parking per household", _parking));
        right.AddChild(Field("Max floors", _floors));
        right.AddChild(Field("Lot width", _lotWidth));
        right.AddChild(Field("Lot depth", _lotDepth));
        right.AddChild(Field("Parcel coverage", _coverage));
        right.AddChild(Field("Front setback", _front));
        right.AddChild(Field("Back setback", _back));
        right.AddChild(Field("Side setback", _side));
        _households.TooltipText = "How many households live in the building.";
        _people.TooltipText = "Average number of people in one household.";
        _living.TooltipText = "Square metres of floor for one person. The ground floor is sized so every person fits when the building has its maximum number of floors. Each floor is 2.8 m tall.";
        _parking.TooltipText = "Parking spaces required for each household.";
        _coverage.TooltipText = "The most of the lot the ground floor may cover.";
        _front.TooltipText = "How far the building stays from the road.";
        _back.TooltipText = "How far the building stays from the edge opposite the road.";
        _side.TooltipText = "How far the building stays from each side of the lot.";

        _readout = UiKit.Body("", muted: true);
        right.AddChild(_readout);

        _households.ValueChanged += _ => OnEdited();
        _people.ValueChanged += _ => OnEdited();
        _living.ValueChanged += _ => OnEdited();
        _parking.ValueChanged += _ => OnEdited();
        _floors.ValueChanged += _ => OnEdited();
        _lotWidth.ValueChanged += _ => OnEdited();
        _lotDepth.ValueChanged += _ => OnEdited();
        _coverage.ValueChanged += _ => OnEdited();
        _front.ValueChanged += _ => OnEdited();
        _back.ValueChanged += _ => OnEdited();
        _side.ValueChanged += _ => OnEdited();
        Refresh();
        ReloadSaved(null);
    }

    private Control BuildCosts()
    {
        var panel = new PanelContainer();
        panel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        panel.SizeFlagsVertical = SizeFlags.ExpandFill;
        panel.AddThemeStyleboxOverride("panel", UiKit.PanelStyle());
        var box = new VBoxContainer();
        box.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        box.AddThemeConstantOverride("separation", 10);
        panel.AddChild(box);
        box.AddChild(UiKit.Body("Costs"));
        _wealth = CostSlider(box, "Household wealth", 0, 500_000, 1_000, _design.HouseholdWealth, out _wealthValue);
        _construction = CostSlider(box, "Construction", 0, 200, 1, _design.ConstructionDollarsPerHour, out _constructionValue);
        _material = CostSlider(box, "Materials", 0, 1_000, 1, _design.MaterialDollarsPerCubicMeter, out _materialValue);
        _land = CostSlider(box, "Land", 0, 5_000, 5, _design.LandDollarsPerSquareMeter, out _landValue);
        _electricity = CostSlider(box, "Electricity", 0, 80, 0.5, _design.ElectricityCentsPerKwh, out _electricityValue);
        _transport = CostSlider(box, "Transportation", 0, 500, 1, _design.TransportDollarsPerTon, out _transportValue);
        _wealth.ValueChanged += _ => OnEdited();
        _construction.ValueChanged += _ => OnEdited();
        _material.ValueChanged += _ => OnEdited();
        _land.ValueChanged += _ => OnEdited();
        _electricity.ValueChanged += _ => OnEdited();
        _transport.ValueChanged += _ => OnEdited();
        return panel;
    }

    private static HSlider CostSlider(VBoxContainer box, string caption, double min, double max, double step, double value, out Label readout)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 8);
        var name = new Label
        {
            Text = caption,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            VerticalAlignment = VerticalAlignment.Center,
        };
        name.AddThemeColorOverride("font_color", UiKit.Text);
        readout = new Label
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        readout.AddThemeColorOverride("font_color", UiKit.Muted);
        row.AddChild(name);
        row.AddChild(readout);
        box.AddChild(row);
        var slider = new HSlider
        {
            MinValue = min,
            MaxValue = max,
            Step = step,
            Value = value,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 24),
        };
        box.AddChild(slider);
        return slider;
    }

    private Control BuildLibrary()
    {
        var box = new VBoxContainer();
        box.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        box.SizeFlagsVertical = SizeFlags.ExpandFill;
        box.AddThemeConstantOverride("separation", 6);
        box.AddChild(UiKit.Body("Custom zones"));

        var nameRow = new HBoxContainer();
        nameRow.AddThemeConstantOverride("separation", 8);
        _name = new LineEdit
        {
            PlaceholderText = "Zone name",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 44),
        };
        _name.TextSubmitted += _ => SaveZone();
        var save = UiKit.MakeButton("Save");
        save.CustomMinimumSize = new Vector2(120, 44);
        save.AddThemeFontSizeOverride("font_size", 18);
        save.Pressed += SaveZone;
        nameRow.AddChild(_name);
        nameRow.AddChild(save);
        box.AddChild(nameRow);

        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        _grid = new GridContainer
        {
            Columns = 2,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        _grid.AddThemeConstantOverride("h_separation", 8);
        _grid.AddThemeConstantOverride("v_separation", 8);
        scroll.AddChild(_grid);
        box.AddChild(scroll);

        var actions = new HBoxContainer();
        actions.AddThemeConstantOverride("separation", 8);
        var load = UiKit.MakeButton("Load");
        var delete = UiKit.MakeButton("Delete");
        load.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        delete.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        load.Pressed += () => LoadZone(_selected);
        delete.Pressed += DeleteZone;
        actions.AddChild(load);
        actions.AddChild(delete);
        box.AddChild(actions);

        _note = UiKit.Body("", muted: true);
        box.AddChild(_note);
        return box;
    }

    private void OnEdited()
    {
        if (_loading)
            return;
        _design = new ZoneDesign(
            BuildingUse.Residential,
            (int)_floors.Value,
            (float)_lotWidth.Value,
            (float)_coverage.Value / 100f,
            (float)_front.Value,
            (float)_back.Value,
            (float)_side.Value,
            (int)_households.Value,
            (float)_people.Value,
            (float)_living.Value,
            (float)_parking.Value,
            (float)_lotDepth.Value,
            (float)_wealth.Value,
            (float)_construction.Value,
            (float)_material.Value,
            (float)_land.Value,
            (float)_electricity.Value,
            (float)_transport.Value);
        Refresh();
    }

    private void Refresh()
    {
        _view.Design = _design;
        _view.QueueRedraw();
        var house = _design.House();
        _wall.Text = Area(house.Wall);
        _footprint.Text = Area(house.Footprint);
        _floor.Text = Area(house.Floor);
        _free.Text = Area(house.Free);
        _lot.Text = Area(_design.LotAreaM2);
        _wealthValue.Text = $"${_design.HouseholdWealth:#,0}";
        _constructionValue.Text = $"${_design.ConstructionDollarsPerHour:0}/h/worker";
        _materialValue.Text = $"${_design.MaterialDollarsPerCubicMeter:0}/m³";
        _landValue.Text = $"${_design.LandDollarsPerSquareMeter:0}/m²";
        _electricityValue.Text = $"{_design.ElectricityCentsPerKwh:0.#} c/kWh";
        _transportValue.Text = $"${_design.TransportDollarsPerTon:0}/ton";
        var building = _design.Building();
        if (!building.HasBuilding)
        {
            _readout.Text = "These values leave no room for a building inside the setback.";
            return;
        }

        var floor = house.Floor;
        var needed = _design.RequestedFloorAreaMeters;
        _readout.Text =
            $"Building {building.Width:0.0} m × {building.Depth:0.0} m, {building.Floors} floors, {building.Height:0.#} m tall, {floor:0} m² of floor. {_design.Households} households, {_design.PeoplePerHousehold:0.0} people each, {_design.ParkingPerHousehold:0.0} parking spaces each.";
        if (floor + 0.5f < needed)
            _readout.Text += $" The lot holds {floor:0} m². These households need {needed:0} m².";
    }

    private void SaveZone()
    {
        var name = _name.Text.Trim();
        if (name.Length == 0)
        {
            _note.Text = "Name the zone first.";
            return;
        }

        var existing = _saved.FirstOrDefault(zone => string.Equals(zone.Name, name, StringComparison.OrdinalIgnoreCase));
        var id = existing?.Id ?? Guid.NewGuid().ToString("N");
        ZoneStore.Write(_directory, new SavedZone(id, name, _design));
        _ = WritePreview(id, _design, reload: true);
        _note.Text = existing == null ? "Saved." : "Updated.";
    }

    private async Task WritePreview(string id, ZoneDesign design, bool reload)
    {
        var path = await ZonePictures.Write(this, _directory, id, design);
        if (reload)
            ReloadSaved(id);
        else if (path != null)
            ShowPreview(id, path);
    }

    private void ShowPreview(string id, string path)
    {
        foreach (var child in _grid.GetChildren())
        {
            if (child is SavedRoadCard card && card.RoadId == id)
                card.SetImage(path);
        }
    }

    private void LoadZone(int index)
    {
        if (index < 0 || index >= _saved.Count)
            return;
        var saved = _saved[index];
        _design = saved.Design;
        _name.Text = saved.Name;
        _loading = true;
        _households.Value = saved.Design.Households;
        _people.Value = saved.Design.PeoplePerHousehold;
        _living.Value = saved.Design.LivingSpacePerPersonM2;
        _parking.Value = saved.Design.ParkingPerHousehold;
        _floors.Value = saved.Design.MaxFloors;
        _lotWidth.Value = saved.Design.LotWidthMeters;
        _lotDepth.Value = saved.Design.LotDepthMeters;
        _coverage.Value = saved.Design.Coverage * 100f;
        _front.Value = saved.Design.FrontSetbackMeters;
        _back.Value = saved.Design.BackSetbackMeters;
        _side.Value = saved.Design.SideSetbackMeters;
        _wealth.Value = saved.Design.HouseholdWealth;
        _construction.Value = saved.Design.ConstructionDollarsPerHour;
        _material.Value = saved.Design.MaterialDollarsPerCubicMeter;
        _land.Value = saved.Design.LandDollarsPerSquareMeter;
        _electricity.Value = saved.Design.ElectricityCentsPerKwh;
        _transport.Value = saved.Design.TransportDollarsPerTon;
        _loading = false;
        SelectSaved(index);
        Refresh();
        _note.Text = "Loaded.";
    }

    private void DeleteZone()
    {
        if (_selected < 0 || _selected >= _saved.Count)
            return;
        ZoneStore.Delete(_directory, _saved[_selected].Id);
        ReloadSaved(null);
        _note.Text = "Deleted.";
    }

    private void SelectSaved(int index)
    {
        _selected = index >= 0 && index < _saved.Count ? index : -1;
        for (var i = 0; i < _grid.GetChildCount(); i++)
        {
            if (_grid.GetChild(i) is SavedRoadCard card)
                card.SetSelected(i == _selected);
        }
    }

    private void ReloadSaved(string? selectId)
    {
        _saved.Clear();
        _saved.AddRange(ZoneStore.ReadAll(_directory).OrderBy(zone => zone.Name, StringComparer.OrdinalIgnoreCase));
        foreach (var child in _grid.GetChildren())
            child.Free();
        var selected = -1;
        for (var i = 0; i < _saved.Count; i++)
        {
            var index = i;
            var zone = _saved[i];
            if (zone.Id == selectId)
                selected = i;
            var card = new SavedRoadCard(zone.Id, zone.Name, ZoneStore.PreviewPath(_directory, zone.Id));
            card.Activated += load =>
            {
                SelectSaved(index);
                if (load)
                    LoadZone(index);
            };
            _grid.AddChild(card);
            _ = WritePreview(zone.Id, zone.Design, reload: false);
        }

        SelectSaved(selected);
    }

    private Control BuildMeasures()
    {
        var panel = new PanelContainer
        {
            CustomMinimumSize = new Vector2(340, 0),
        };
        panel.SizeFlagsVertical = SizeFlags.ExpandFill;
        panel.AddThemeStyleboxOverride("panel", UiKit.PanelStyle());
        var box = new VBoxContainer();
        box.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        box.SizeFlagsVertical = SizeFlags.ExpandFill;
        box.AddThemeConstantOverride("separation", 8);
        panel.AddChild(box);
        box.AddChild(UiKit.Body("House"));
        _wall = MeasureRow(box, "Wall area");
        _footprint = MeasureRow(box, "Building footprint");
        _floor = MeasureRow(box, "Total floor area");
        _free = MeasureRow(box, "Free space");
        _lot = MeasureRow(box, "Lot area");
        box.AddChild(new HSeparator());
        box.AddChild(BuildLibrary());
        return panel;
    }

    private static Label MeasureRow(VBoxContainer box, string caption)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 8);
        var name = new Label
        {
            Text = caption,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            VerticalAlignment = VerticalAlignment.Center,
        };
        name.AddThemeColorOverride("font_color", UiKit.Muted);
        var value = new Label
        {
            Text = "—",
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        value.AddThemeColorOverride("font_color", UiKit.Text);
        row.AddChild(name);
        row.AddChild(value);
        box.AddChild(row);
        return value;
    }

    private static string Area(float meters) => $"{meters:0.#} m²";

    private static HBoxContainer Field(string label, Control control)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 8);
        var caption = new Label
        {
            Text = label,
            CustomMinimumSize = new Vector2(200, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        caption.AddThemeColorOverride("font_color", UiKit.Text);
        control.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(caption);
        row.AddChild(control);
        return row;
    }

    private static SpinBox SetbackSpin(double value)
    {
        var spin = Spin(0, 20, value, 0.5, false);
        spin.Suffix = " m";
        return spin;
    }

    private static SpinBox Spin(double min, double max, double value, double step, bool rounded)
    {
        return new SpinBox
        {
            MinValue = min,
            MaxValue = max,
            Step = step,
            Value = value,
            Rounded = rounded,
            AllowGreater = false,
            AllowLesser = false,
            CustomMinimumSize = new Vector2(0, 36),
        };
    }
}

public static class ZonePictures
{
    public static async Task<string?> Write(Node host, string directory, string id, ZoneDesign design)
    {
        var pixels = ZonePreview.SnapshotSize;
        var hi = new Vector2I(pixels.X * 2, pixels.Y * 2);
        var viewport = new SubViewport
        {
            Size = hi,
            TransparentBg = false,
            Disable3D = true,
            HandleInputLocally = false,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
        };
        var view = new ZonePreview
        {
            Design = design,
            Position = Vector2.Zero,
            Size = new Vector2(hi.X, hi.Y),
            CustomMinimumSize = new Vector2(hi.X, hi.Y),
        };
        viewport.AddChild(view);
        host.AddChild(viewport);
        await host.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var image = viewport.GetTexture().GetImage();
        viewport.QueueFree();
        var path = ZoneStore.PreviewPath(directory, id);
        if (image == null || image.GetWidth() <= 1)
            return null;
        image.Resize(pixels.X, pixels.Y, Image.Interpolation.Lanczos);
        image.SavePng(path);
        return path;
    }
}

public partial class ZonePreview : Control
{
    public static readonly Vector2I SnapshotSize = new(720, 320);
    private const float RoadMeters = 6f;

    public ZoneDesign Design { get; set; } = ZoneDesign.Residential();

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public override void _Draw()
    {
        DrawRect(new Rect2(Vector2.Zero, Size), new Color(0.11f, 0.12f, 0.14f));
        if (Size.X < 16f || Size.Y < 16f)
            return;
        var gap = 8f;
        var half = (Size.X - gap) * 0.5f;
        DrawTop(new Rect2(0, 0, half, Size.Y));
        DrawSide(new Rect2(half + gap, 0, half, Size.Y));
    }

    private void DrawTop(Rect2 area)
    {
        var font = ThemeDB.FallbackFont;
        DrawString(font, area.Position + new Vector2(16, 26), "Top down", HorizontalAlignment.Left, -1, 18, UiKit.Text);
        var plot = new Rect2(area.Position.X + 16, area.Position.Y + 40, Math.Max(8, area.Size.X - 32), Math.Max(8, area.Size.Y - 64));
        var building = Design.Building();
        var metersWide = Math.Max(Design.LotWidthMeters, 1f);
        var metersDeep = Design.DepthMeters + RoadMeters;
        if (!TryFit(plot, metersWide, metersDeep, out var origin, out var scale))
            return;

        var road = new Rect2(origin.X, origin.Y + Design.DepthMeters * scale, metersWide * scale, RoadMeters * scale);
        DrawRect(road, RoadPaint);
        var parcel = new Rect2(origin.X, origin.Y, metersWide * scale, Design.DepthMeters * scale);
        DrawRect(parcel, Yard);
        DrawBuildable(parcel, scale);
        DrawBuilding(parcel, building, scale);
        DrawRect(parcel, new Color(1, 1, 1, 0.35f), false, 1.5f);
        DrawString(font, new Vector2(parcel.Position.X, area.End.Y - 8), $"{Design.LotWidthMeters:0.#} m wide", HorizontalAlignment.Left, parcel.Size.X, 14, UiKit.Muted);
    }

    private void DrawSide(Rect2 area)
    {
        var font = ThemeDB.FallbackFont;
        DrawString(font, area.Position + new Vector2(16, 26), "Side", HorizontalAlignment.Left, -1, 18, UiKit.Text);
        var plot = new Rect2(area.Position.X + 16, area.Position.Y + 40, Math.Max(8, area.Size.X - 32), Math.Max(8, area.Size.Y - 64));
        var building = Design.Building();
        var metersWide = RoadMeters + Design.DepthMeters;
        var metersHigh = Math.Max(building.HasBuilding ? building.Height : ZoneDesign.FloorHeightMeters, 12f) + 4f;
        if (!TryFit(plot, metersWide, metersHigh, out var origin, out var scale))
            return;

        var ground = origin.Y + metersHigh * scale;
        var road = new Rect2(origin.X, ground - 3f, RoadMeters * scale, 3f);
        DrawRect(new Rect2(origin.X + RoadMeters * scale, ground - 3f, Design.DepthMeters * scale, 3f), Yard);
        DrawRect(road, RoadPaint);
        DrawLine(new Vector2(origin.X, ground), new Vector2(origin.X + metersWide * scale, ground), new Color(0.85f, 0.86f, 0.88f), 1.5f);
        if (building.HasBuilding)
        {
            var x = origin.X + (RoadMeters + building.Y) * scale;
            var height = building.Height * scale;
            var rect = new Rect2(x, ground - height, building.Depth * scale, height);
            DrawRect(rect, Fill);
            DrawRect(rect, new Color(1, 1, 1, 0.55f), false, 1.5f);
            var line = new Color(1, 1, 1, 0.28f);
            for (var floor = 1; floor < building.Floors; floor++)
            {
                var y = ground - floor * ZoneDesign.FloorHeightMeters * scale;
                DrawLine(new Vector2(rect.Position.X, y), new Vector2(rect.End.X, y), line, 1f);
            }
        }

        DrawString(font, new Vector2(plot.Position.X, area.End.Y - 8), $"{Design.DepthMeters:0.#} m deep", HorizontalAlignment.Left, plot.Size.X, 14, UiKit.Muted);
    }

    private void DrawBuildable(Rect2 parcel, float scale)
    {
        var side = Design.SideSetbackMeters * scale;
        var front = Design.FrontSetbackMeters * scale;
        var back = Design.BackSetbackMeters * scale;
        if ((side < 1f && front < 1f && back < 1f)
            || side * 2f >= parcel.Size.X - 1f
            || front + back >= parcel.Size.Y - 1f)
            return;
        var inner = new Rect2(
            parcel.Position.X + side,
            parcel.Position.Y + back,
            parcel.Size.X - side * 2f,
            parcel.Size.Y - front - back);
        DrawRect(inner, new Color(1, 1, 1, 0.28f), false, 1f);
    }

    private void DrawBuilding(Rect2 parcel, ZoneBuilding building, float scale)
    {
        if (!building.HasBuilding)
            return;
        var rect = new Rect2(
            parcel.Position.X + building.X * scale,
            parcel.End.Y - (building.Y + building.Depth) * scale,
            building.Width * scale,
            building.Depth * scale);
        DrawRect(rect, Fill);
        DrawRect(rect, new Color(1, 1, 1, 0.7f), false, 1.5f);
    }

    private static bool TryFit(Rect2 plot, float metersWide, float metersHigh, out Vector2 origin, out float scale)
    {
        scale = Math.Min(plot.Size.X / metersWide, plot.Size.Y / metersHigh);
        if (scale <= 0.01f)
        {
            origin = Vector2.Zero;
            return false;
        }

        var drawn = new Vector2(metersWide * scale, metersHigh * scale);
        origin = plot.Position + (plot.Size - drawn) * 0.5f;
        return true;
    }

    private static readonly Color Yard = new(0.23f, 0.32f, 0.22f);
    private static readonly Color RoadPaint = new(90f / 255f, 98f / 255f, 112f / 255f);
    private static readonly Color Fill = new(86f / 255f, 168f / 255f, 96f / 255f);
}
