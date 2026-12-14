using Godot;

namespace Megablock;

public partial class ZoneEditor : Control
{
    private readonly string _directory;
    private readonly List<SavedZone> _saved = new();
    private ZoneDesign _design = ZoneDesign.Residential();
    private ZonePreview _view = null!;
    private PopupPanel _prompt = null!;
    private OptionButton _newUse = null!;
    private LineEdit _newName = null!;
    private Label _newNote = null!;
    private Label _use = null!;
    private SpinBox _floors = null!;
    private Label _floorsLabel = null!;
    private SpinBox _coverage = null!;
    private SpinBox _dwellings = null!;
    private SpinBox _living = null!;
    private SpinBox _perJob = null!;
    private SpinBox _homeParking = null!;
    private SpinBox _jobParking = null!;
    private Control _jobParkingRow = null!;
    private SpinBox _commercialParking = null!;
    private Control _commercialParkingRow = null!;
    private readonly List<Control> _homeRows = [];
    private Control _perJobRow = null!;
    private const int MaxStories = 4;
    private LineEdit _name = null!;
    private GridContainer _grid = null!;
    private Label _readout = null!;
    private Label _footprint = null!;
    private Label _gross = null!;
    private Label _free = null!;
    private Label _lot = null!;
    private Label _density = null!;
    private Label _densityCaption = null!;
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

        _use = UiKit.Body(UseName(_design.Use));
        right.AddChild(Field("Use", _use, out _));

        _dwellings = Spin(1, 400, _design.Dwellings, 1, true);
        _living = Spin(0.1, 4000, _design.DwellingM2, 0.1, false);
        _living.Suffix = " m²";
        _floors = Spin(1, SimConstants.MaxBuildingFloors, _design.MaxFloors, 1, true);
        _coverage = Spin(5, 100, _design.Coverage * 100f, 5, true);
        _coverage.Suffix = " %";
        _coverage.TooltipText = "Share of the parcel the building covers. The parcel is drawn 48 m deep, and its width is the land that coverage requires.";
        _perJob = Spin(1, 500, _design.SquareMetersPerJob, 1, true);
        _perJob.Suffix = " m²";
        _perJob.TooltipText = "Floor area that one job occupies.";
        AddHome(right, "Dwellings", _dwellings);
        AddHome(right, "Living space per dwelling", _living);
        right.AddChild(Field("Max floors", _floors, out _floorsLabel));
        right.AddChild(Field("Parcel coverage", _coverage, out _));
        _perJobRow = Field("m² per job", _perJob, out _);
        right.AddChild(_perJobRow);
        _homeParking = Spin(0, 100, 1, .01, false);
        _jobParking = Spin(0, 100, 1, .01, false);
        AddHome(right, "Parking per dwelling", _homeParking);
        _jobParkingRow = Field("Parking per job", _jobParking, out _);
        right.AddChild(_jobParkingRow);
        _commercialParking = Spin(0,100000,50,1,true);
        _commercialParking.Suffix=" m²";
        _commercialParking.TooltipText="Gross commercial floor area per additional space. These spaces add to employee parking. Set to zero to disable.";
        _commercialParkingRow=Field("Floor area per space",_commercialParking,out _);
        right.AddChild(_commercialParkingRow);
        _homeParking.TooltipText = _jobParking.TooltipText =
            "Spaces supplied with built floor area, in addition to parking lanes. Fractional rates are averaged over the block.";
        _dwellings.TooltipText = "Number of separate homes in the building. Households form from the population.";
        _living.TooltipText = "Usable floor area of each home. Sets the size category and building footprint. Household size is calculated from residents.";
        _floors.TooltipText = "Residential buildings can use every story the game allows. Office, commercial, industrial, and services buildings stop at 4 stories.";

        _readout = UiKit.Body("", muted: true);
        right.AddChild(_readout);

        _dwellings.ValueChanged += _ => OnEdited();
        _living.ValueChanged += _ => OnEdited();
        _floors.ValueChanged += _ => OnEdited();
        _coverage.ValueChanged += _ => OnEdited();
        _perJob.ValueChanged += _ => OnEdited();
        _homeParking.ValueChanged += _ => OnEdited();
        _jobParking.ValueChanged += _ => OnEdited();
        _commercialParking.ValueChanged += _ => OnEdited();
        Refresh();
        ReloadSaved(null);
        OpenLast();
    }

    private Control BuildLibrary()
    {
        var box = new VBoxContainer();
        box.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        box.SizeFlagsVertical = SizeFlags.ExpandFill;
        box.AddThemeConstantOverride("separation", 6);
        box.AddChild(UiKit.Body("Custom zones"));

        var create = UiKit.MakeButton("New");
        create.CustomMinimumSize = new Vector2(120, 44);
        create.AddThemeFontSizeOverride("font_size", 18);
        create.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        box.AddChild(create);
        _prompt = BuildNewPrompt();
        AddChild(_prompt);
        create.Pressed += () =>
        {
            _newName.Text = "";
            _newNote.Text = "";
            _newUse.Select(0);
            var origin = create.GetScreenPosition() + new Vector2(0, create.Size.Y);
            _prompt.Position = new Vector2I((int)origin.X, (int)origin.Y);
            _prompt.ResetSize();
            _prompt.Popup();
            _newName.GrabFocus();
        };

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
            CustomMinimumSize = new Vector2(0, 280),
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
        _design = _design with { ParkingPerHousehold=_homeParking.Value, ParkingPerJob=_jobParking.Value,
            CommercialM2PerParkingSpace=_commercialParking.Value };
        if (IsWorkplace(_design.Use))
        {
            _design = _design with
            {
                MaxFloors = Math.Clamp((int)_floors.Value, 1, MaxStories),
                Coverage = (float)_coverage.Value / 100f,
                SquareMetersPerJob = MathF.Max(1f, (float)_perJob.Value),
            };
        }
        else
        {
            _design = _design with
            {
                MaxFloors = Math.Clamp((int)_floors.Value, 1, SimConstants.MaxBuildingFloors),
                Coverage = (float)_coverage.Value / 100f,
                Dwellings = (int)_dwellings.Value,
                DwellingM2 = (float)_living.Value,
            };
        }
        Refresh();
    }

    private void Refresh()
    {
        ShowFields(_design.Use);
        _view.Design = _design;
        _view.QueueRedraw();
        var house = _design.House();
        var building = _design.Building();
        var gross = building.HasBuilding ? house.Footprint * building.Floors : 0f;
        _footprint.Text = Area(house.Footprint);
        _gross.Text = Area(gross);
        _free.Text = Area(house.Free);
        _lot.Text = Area(_design.LotAreaM2);
        var workplace = IsWorkplace(_design.Use);
        _densityCaption.Text = workplace ? "Job density" : "Dwelling density";
        var density = workplace ? _design.JobDensityPerKm2 : _design.DwellingDensityPerKm2;
        _density.Text = _design.LotAreaM2 <= 0f ? "—" : $"{density:N0} /km²";
        _use.Text = UseName(_design.Use);
        if (!building.HasBuilding)
        {
            _readout.Text = "These values leave no room for a building.";
            return;
        }

        if (IsWorkplace(_design.Use))
        {
            var jobs = _design.SquareMetersPerJob > 0f ? gross / _design.SquareMetersPerJob : 0f;
            _readout.Text =
                $"Building {building.Width:0.0} m × {building.Depth:0.0} m, {building.Floors} stories, {building.Height:0.#} m tall, {jobs:N1} jobs at {_design.SquareMetersPerJob:0} m² each.";
            double employees=jobs*_design.ParkingPerJob;
            double floor=_design.FloorParking(gross);
            _readout.Text+=$"\nParking   ·   {employees+floor:N1} spaces per building";
            if (_design.Use==BuildingUse.Commercial)
                _readout.Text+=$"\n{employees:N1} from jobs  +  {floor:N1} from floor area";
            return;
        }

        _readout.Text =
            $"{_design.Dwellings} {(_design.Dwellings==1 ? "home" : "homes")}   ·   {_design.DwellingM2:N1} m² each   ·   {HomeMix.Size(_design.DwellingM2)}\n" +
            $"Building {building.Width:0.0} m × {building.Depth:0.0} m, {building.Floors} {(building.Floors==1 ? "floor" : "floors")}, {building.Height:0.#} m tall.";
    }

    private PopupPanel BuildNewPrompt()
    {
        var prompt = new PopupPanel();
        prompt.AddThemeStyleboxOverride("panel", UiKit.PanelStyle());
        var form = new VBoxContainer();
        form.CustomMinimumSize = new Vector2(280, 0);
        form.AddThemeConstantOverride("separation", 8);
        _newUse = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        foreach (var use in new[] { BuildingUse.Residential, BuildingUse.Office, BuildingUse.Commercial, BuildingUse.Industrial, BuildingUse.Services })
            _newUse.AddItem(UseName(use), (int)use);
        _newName = new LineEdit
        {
            PlaceholderText = "Zone name",
            CustomMinimumSize = new Vector2(0, 44),
        };
        _newName.TextSubmitted += _ => ConfirmNew();
        _newNote = UiKit.Body("", muted: true);
        var confirm = UiKit.MakeButton("Create");
        confirm.CustomMinimumSize = new Vector2(0, 44);
        confirm.Pressed += ConfirmNew;
        form.AddChild(UiKit.Body("Type"));
        form.AddChild(_newUse);
        form.AddChild(UiKit.Body("Name"));
        form.AddChild(_newName);
        form.AddChild(confirm);
        form.AddChild(_newNote);
        prompt.AddChild(form);
        return prompt;
    }

    private void ConfirmNew()
    {
        var name = _newName.Text.Trim();
        if (name.Length == 0)
        {
            _newNote.Text = "Name the zone.";
            return;
        }

        if (_saved.Any(zone => string.Equals(zone.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            _newNote.Text = "A zone already has that name.";
            return;
        }

        _prompt.Hide();
        var use = (BuildingUse)_newUse.GetSelectedId();
        _design = ZoneDesign.For(use);
        if (IsWorkplace(use))
            _design = _design with { MaxFloors = MaxStories };
        _name.Text = name;
        ApplyDesign(_design);
        SelectSaved(-1);
        Refresh();
        SaveZone();
    }

    private void ApplyDesign(ZoneDesign design)
    {
        _loading = true;
        ShowFields(design.Use);
        _dwellings.Value = design.Dwellings;
        _living.Value = design.DwellingM2;
        _floors.Value = IsWorkplace(design.Use)
            ? Math.Clamp(design.MaxFloors, 1, MaxStories)
            : design.MaxFloors;
        _coverage.Value = design.Coverage * 100f;
        _perJob.Value = Math.Max(1f, design.SquareMetersPerJob);
        _homeParking.Value = design.ParkingPerHousehold;
        _jobParking.Value = design.ParkingPerJob;
        _commercialParking.Value=design.CommercialM2PerParkingSpace;
        _loading = false;
    }

    private void AddHome(VBoxContainer parent, string label, Control control)
    {
        var row = Field(label, control, out _);
        _homeRows.Add(row);
        parent.AddChild(row);
    }

    private void ShowFields(BuildingUse use)
    {
        var workplace = IsWorkplace(use);
        _perJobRow.Visible = workplace;
        _jobParkingRow.Visible = workplace || use==BuildingUse.Mixed;
        _commercialParkingRow.Visible = use==BuildingUse.Commercial;
        foreach (var row in _homeRows)
            row.Visible = !workplace;
        if (workplace)
        {
            _floorsLabel.Text = "Max height";
            _floors.MaxValue = MaxStories;
            _floors.Suffix = " stories";
            return;
        }

        _floorsLabel.Text = "Max floors";
        _floors.MaxValue = SimConstants.MaxBuildingFloors;
        _floors.Suffix = "";
    }

    private static bool IsWorkplace(BuildingUse use) =>
        use is BuildingUse.Office or BuildingUse.Commercial or BuildingUse.Industrial or BuildingUse.Services;

    private static string UseName(BuildingUse use) => use switch
    {
        BuildingUse.Office => "Office",
        BuildingUse.Commercial => "Commercial",
        BuildingUse.Industrial => "Industrial",
        BuildingUse.Services => "Services",
        BuildingUse.Mixed => "Mixed",
        _ => "Residential",
    };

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
        ZoneStore.Remember(_directory, id);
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

    private void LoadZone(int index, bool announce = true)
    {
        if (index < 0 || index >= _saved.Count)
            return;
        var saved = _saved[index];
        _design = IsWorkplace(saved.Design.Use)
            ? saved.Design with { MaxFloors = Math.Clamp(saved.Design.MaxFloors, 1, MaxStories) }
            : saved.Design;
        _name.Text = saved.Name;
        ApplyDesign(_design);
        SelectSaved(index);
        Refresh();
        ZoneStore.Remember(_directory, saved.Id);
        if (announce)
            _note.Text = "Loaded.";
    }

    private void OpenLast()
    {
        var id = ZoneStore.LastId(_directory) ?? NewestZoneId();
        if (id == null)
            return;
        var index = _saved.FindIndex(zone => zone.Id == id);
        if (index >= 0)
            LoadZone(index, announce: false);
    }

    private string? NewestZoneId()
    {
        string? id = null;
        var newest = DateTime.MinValue;
        foreach (var zone in _saved)
        {
            var path = Path.Combine(_directory, zone.Id + ".json");
            if (!File.Exists(path))
                continue;
            var written = File.GetLastWriteTimeUtc(path);
            if (written < newest)
                continue;
            newest = written;
            id = zone.Id;
        }

        return id;
    }

    private void DeleteZone()
    {
        if (_selected < 0 || _selected >= _saved.Count)
            return;
        var id = _saved[_selected].Id;
        ZoneStore.Delete(_directory, id);
        ZoneStore.Forget(_directory, id);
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
        var column = new VBoxContainer();
        column.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        column.SizeFlagsVertical = SizeFlags.ExpandFill;
        column.AddThemeConstantOverride("separation", 8);
        panel.AddChild(column);
        var house = new VBoxContainer();
        house.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        house.AddThemeConstantOverride("separation", 8);
        column.AddChild(house);
        house.AddChild(UiKit.Body("Building"));
        _footprint = MeasureRow(house, "Building footprint");
        _gross = MeasureRow(house, "Gross floor area");
        _free = MeasureRow(house, "Free space");
        _lot = MeasureRow(house, "Lot area");
        _density = MeasureRow(house, "Dwelling density", out _densityCaption);
        column.AddChild(new HSeparator());
        var library = BuildLibrary();
        library.SizeFlagsVertical = SizeFlags.ExpandFill;
        column.AddChild(library);
        return panel;
    }

    private static Label MeasureRow(VBoxContainer box, string caption) => MeasureRow(box, caption, out _);

    private static Label MeasureRow(VBoxContainer box, string caption, out Label name)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 8);
        name = new Label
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

    private static HBoxContainer Field(string label, Control control, out Label caption)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 8);
        caption = new Label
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
        DrawRect(parcel, ZoneColors.Yard(Design.Use));
        DrawBuilding(parcel, building, scale);
        DrawRect(parcel, new Color(1, 1, 1, 0.35f), false, 1.5f);
        DrawString(font, new Vector2(parcel.Position.X, area.End.Y - 8), $"{Design.LotWidthMeters:0.#} m wide", HorizontalAlignment.Left, parcel.Size.X, 14, UiKit.Muted);
    }

    private void DrawSide(Rect2 area)
    {
        var font = ThemeDB.FallbackFont;
        DrawString(font, area.Position + new Vector2(16, 26), "Side", HorizontalAlignment.Left, -1, 18, UiKit.Text);
        var plot = new Rect2(area.Position.X + 16, area.Position.Y + 40, Math.Max(8, area.Size.X - 32), Math.Max(8, area.Size.Y - 64));
        var drawing = new Rect2(plot.Position.X, plot.Position.Y + 36f, plot.Size.X, Math.Max(8f, plot.Size.Y - 36f));
        var building = Design.Building();
        var metersWide = RoadMeters + Design.DepthMeters;
        var roof = building.HasBuilding ? RoofRise(MathF.Min(building.Width, building.Depth)) : 0f;
        var metersHigh = Math.Max(building.HasBuilding ? building.Height + roof : ZoneDesign.FloorHeightMeters, 12f) + 4f;
        if (!TryFit(drawing, metersWide, metersHigh, out var origin, out var scale))
            return;

        var ground = origin.Y + metersHigh * scale;
        var road = new Rect2(origin.X, ground - 3f, RoadMeters * scale, 3f);
        DrawRect(new Rect2(origin.X + RoadMeters * scale, ground - 3f, Design.DepthMeters * scale, 3f), ZoneColors.Yard(Design.Use));
        DrawRect(road, RoadPaint);
        DrawLine(new Vector2(origin.X, ground), new Vector2(origin.X + metersWide * scale, ground), new Color(0.85f, 0.86f, 0.88f), 1.5f);
        if (building.HasBuilding)
        {
            var x = origin.X + (RoadMeters + building.Y) * scale;
            var height = building.Height * scale;
            var rect = new Rect2(x, ground - height, building.Depth * scale, height);
            DrawRect(rect, ZoneColors.Fill(Design.Use));
            DrawRect(rect, new Color(1, 1, 1, 0.55f), false, 1.5f);
            var line = new Color(1, 1, 1, 0.28f);
            for (var floor = 1; floor < building.Floors; floor++)
            {
                var y = ground - floor * ZoneDesign.FloorHeightMeters * scale;
                DrawLine(new Vector2(rect.Position.X, y), new Vector2(rect.End.X, y), line, 1f);
            }

            if (building.Depth <= building.Width)
                DrawGable(rect, roof * scale);
            else
                DrawEaves(rect, roof * scale);
        }

        DrawString(font, new Vector2(plot.Position.X, area.End.Y - 8), $"{Design.DepthMeters:0.#} m deep", HorizontalAlignment.Left, plot.Size.X, 14, UiKit.Muted);
    }

    /// <summary>
    /// The gable end, seen when the ridge runs across the width and the slope spans the depth.
    /// </summary>
    private Vector2 DrawGable(Rect2 walls, float rise)
    {
        var eaves = walls.Position.Y;
        var left = new Vector2(walls.Position.X, eaves);
        var right = new Vector2(walls.End.X, eaves);
        var peak = new Vector2(walls.Position.X + walls.Size.X * 0.5f, eaves - rise);
        var roof = ZoneColors.Roof(Design.Use);
        DrawPolygon(new[] { left, peak, right }, new[] { roof, roof, roof });
        DrawLine(left, peak, new Color(1, 1, 1, 0.55f), 1.5f);
        DrawLine(peak, right, new Color(1, 1, 1, 0.55f), 1.5f);
        return peak;
    }

    /// <summary>
    /// The eaves side, seen when the ridge runs along the depth and the slope spans the width.
    /// That rise is the lower one when the house is deeper than it is wide.
    /// </summary>
    private Vector2 DrawEaves(Rect2 walls, float rise)
    {
        var eaves = walls.Position.Y;
        var roof = new Rect2(walls.Position.X, eaves - rise, walls.Size.X, rise);
        DrawRect(roof, ZoneColors.Roof(Design.Use));
        var edge = new Color(1, 1, 1, 0.55f);
        DrawLine(new Vector2(roof.Position.X, roof.Position.Y), new Vector2(roof.End.X, roof.Position.Y), edge, 1.5f);
        DrawLine(new Vector2(roof.Position.X, eaves), new Vector2(roof.Position.X, roof.Position.Y), edge, 1.5f);
        DrawLine(new Vector2(roof.End.X, eaves), new Vector2(roof.End.X, roof.Position.Y), edge, 1.5f);
        return new Vector2(roof.Position.X + roof.Size.X * 0.5f, roof.Position.Y);
    }

    private static float RoofRise(float span) => span * 0.5f * MathF.Tan(30f * MathF.PI / 180f);

    private void DrawBuilding(Rect2 parcel, ZoneBuilding building, float scale)
    {
        if (!building.HasBuilding)
            return;
        var rect = new Rect2(
            parcel.Position.X + building.X * scale,
            parcel.End.Y - (building.Y + building.Depth) * scale,
            building.Width * scale,
            building.Depth * scale);
        DrawRect(rect, ZoneColors.Fill(Design.Use));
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

    private static readonly Color RoadPaint = new(90f / 255f, 98f / 255f, 112f / 255f);
}

internal static class ZoneColors
{
    public static Color Fill(BuildingUse use)
    {
        var rgba = CellPalette.For(Cell.Building(1, use));
        return new Color(rgba.R / 255f, rgba.G / 255f, rgba.B / 255f);
    }

    public static Color Yard(BuildingUse use) => Shade(Fill(use), 0.45f);

    public static Color Roof(BuildingUse use) => Shade(Fill(use), 0.28f);

    private static Color Shade(Color color, float value)
    {
        var max = MathF.Max(color.R, MathF.Max(color.G, color.B));
        if (max < 0.001f)
            return new Color(value, value, value);
        var scale = value / max;
        return new Color(color.R * scale, color.G * scale, color.B * scale);
    }
}
