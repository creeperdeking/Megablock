using Godot;

namespace Megablock;

public partial class RoadEditor : Control
{
    private readonly RoadCrossSection _road = RoadCrossSection.TwoWay();
    private readonly string _roadsDirectory;
    private readonly List<SavedRoad> _saved = new();
    private RoadTopView _view = null!;
    private LaneDropSide _towardOuter = null!;
    private LaneDropSide _towardInner = null!;
    private LaneDropSide _median = null!;
    private LaneDropSide _forwardInner = null!;
    private LaneDropSide _forwardOuter = null!;
    private LaneTypeButton _laneType = null!;
    private OptionButton _speed = null!;
    private LineEdit _roadName = null!;
    private GridContainer _savedGrid = null!;
    private int _selectedRoad = -1;
    private Label _width = null!;
    private Label _roadNote = null!;
    private int _speedIndex = LaneSpeed.DefaultIndex;

    public RoadEditor(string dataDirectory)
    {
        _roadsDirectory = Path.Combine(dataDirectory, "roads");
    }

    public override void _Ready()
    {
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        SizeFlagsVertical = SizeFlags.ExpandFill;

        var root = new HBoxContainer();
        root.SetAnchorsPreset(LayoutPreset.FullRect);
        root.AddThemeConstantOverride("separation", 10);
        AddChild(root);

        var left = new VBoxContainer();
        left.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        left.SizeFlagsVertical = SizeFlags.ExpandFill;
        left.SizeFlagsStretchRatio = 1.2f;
        left.AddThemeConstantOverride("separation", 10);
        root.AddChild(left);

        var leftWrap = new PanelContainer();
        leftWrap.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        leftWrap.SizeFlagsVertical = SizeFlags.ExpandFill;
        leftWrap.AddThemeStyleboxOverride("panel", UiKit.PanelStyle());
        left.AddChild(leftWrap);

        _view = new RoadTopView { Road = _road };
        _view.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _view.SizeFlagsVertical = SizeFlags.ExpandFill;
        leftWrap.AddChild(_view);
        left.AddChild(BuildLibrary());

        var right = new VBoxContainer();
        right.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        right.SizeFlagsVertical = SizeFlags.ExpandFill;
        right.AddThemeConstantOverride("separation", 8);
        root.AddChild(right);

        right.AddChild(UiKit.Body("Road lanes go on the inside. Other types go on the outside. The median sits in the center.", muted: true));

        var lanePanel = new PanelContainer();
        lanePanel.SizeFlagsVertical = SizeFlags.ExpandFill;
        lanePanel.AddThemeStyleboxOverride("panel", UiKit.PanelStyle());
        right.AddChild(lanePanel);

        var laneColumn = new VBoxContainer();
        laneColumn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        laneColumn.SizeFlagsVertical = SizeFlags.ExpandFill;
        laneColumn.AddThemeConstantOverride("separation", 6);
        lanePanel.AddChild(laneColumn);
        laneColumn.AddChild(UiKit.Body("Lanes"));

        var sides = new HBoxContainer();
        sides.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        sides.SizeFlagsVertical = SizeFlags.ExpandFill;
        sides.AddThemeConstantOverride("separation", 0);
        laneColumn.AddChild(sides);

        _towardOuter = new LaneDropSide(LaneSection.TowardOuter, "Outer");
        _towardInner = new LaneDropSide(LaneSection.TowardInner, "Lanes");
        _median = new LaneDropSide(LaneSection.Median, "Median");
        _forwardInner = new LaneDropSide(LaneSection.ForwardInner, "Lanes");
        _forwardOuter = new LaneDropSide(LaneSection.ForwardOuter, "Outer");
        sides.AddChild(SideGroup("Toward you", _towardOuter, _towardInner));
        sides.AddChild(_median);
        sides.AddChild(SideGroup("Forward", _forwardInner, _forwardOuter));
        foreach (var side in new[] { _towardOuter, _towardInner, _median, _forwardInner, _forwardOuter })
        {
            side.Dropped += OnDrop;
            side.Removed += OnRemove;
            side.ForestedChanged += OnForested;
            side.WidthChanged += OnWidth;
        }

        var speedRow = new HBoxContainer();
        speedRow.AddThemeConstantOverride("separation", 8);
        var speedLabel = new Label { Text = "Max speed" };
        speedLabel.AddThemeColorOverride("font_color", UiKit.Text);
        speedRow.AddChild(speedLabel);
        _speed = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        foreach (var choice in LaneSpeed.Choices)
            _speed.AddItem(choice.Label);
        _speed.Select(LaneSpeed.DefaultIndex);
        _speed.TooltipText = "Sets the width of every travel lane. At 90+ km/h the outer lane is 3.50 m and the others are 3.25 m.";
        speedRow.AddChild(_speed);
        right.AddChild(speedRow);

        var inventory = new PanelContainer();
        inventory.CustomMinimumSize = new Vector2(0, 168);
        inventory.AddThemeStyleboxOverride("panel", UiKit.PanelStyle());
        right.AddChild(inventory);

        var inventoryBox = new VBoxContainer();
        inventoryBox.AddThemeConstantOverride("separation", 6);
        inventory.AddChild(inventoryBox);
        inventoryBox.AddChild(UiKit.Body("Lane types"));
        var types = new GridContainer { Columns = 4 };
        types.AddThemeConstantOverride("h_separation", 8);
        types.AddThemeConstantOverride("v_separation", 8);
        _laneType = new LaneTypeButton(RoadLane.Travel(LaneSpeed.Choices[LaneSpeed.DefaultIndex].WidthMeters));
        types.AddChild(_laneType);
        types.AddChild(new LaneTypeButton(RoadLane.Dirt));
        types.AddChild(new LaneTypeButton(RoadLane.Gravel));
        types.AddChild(new LaneTypeButton(RoadLane.Shoulder));
        types.AddChild(new LaneTypeButton(RoadLane.GrassPatch));
        types.AddChild(new LaneTypeButton(RoadLane.Median));
        types.AddChild(new LaneTypeButton(RoadLane.Railroad));
        types.AddChild(new LaneTypeButton(RoadLane.Walkway));
        types.AddChild(new LaneTypeButton(RoadLane.Sidewalk));
        types.AddChild(new LaneTypeButton(RoadLane.Bike));
        types.AddChild(new LaneTypeButton(RoadLane.Transit));
        types.AddChild(new LaneTypeButton(RoadLane.Tramway));
        types.AddChild(new LaneTypeButton(RoadLane.Parking));
        types.AddChild(new LaneTypeButton(RoadLane.Barrier));
        inventoryBox.AddChild(types);
        _speed.ItemSelected += index =>
        {
            _speedIndex = (int)index;
            ApplySpeed();
        };

        _width = UiKit.Body("", muted: true);
        right.AddChild(_width);
        Refresh();
        ReloadSaved(null);
    }

    private Control BuildLibrary()
    {
        var panel = new PanelContainer();
        panel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        panel.SizeFlagsVertical = SizeFlags.ExpandFill;
        panel.AddThemeStyleboxOverride("panel", UiKit.PanelStyle());

        var box = new VBoxContainer();
        box.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        box.SizeFlagsVertical = SizeFlags.ExpandFill;
        box.AddThemeConstantOverride("separation", 6);
        panel.AddChild(box);
        box.AddChild(UiKit.Body("Custom roads"));

        var nameRow = new HBoxContainer();
        nameRow.AddThemeConstantOverride("separation", 8);
        _roadName = new LineEdit
        {
            PlaceholderText = "Road name",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 44),
        };
        _roadName.TextSubmitted += _ => SaveRoad();
        var save = UiKit.MakeButton("Save");
        save.CustomMinimumSize = new Vector2(120, 44);
        save.AddThemeFontSizeOverride("font_size", 18);
        save.Pressed += SaveRoad;
        nameRow.AddChild(_roadName);
        nameRow.AddChild(save);
        box.AddChild(nameRow);

        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        _savedGrid = new GridContainer
        {
            Columns = 2,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        _savedGrid.AddThemeConstantOverride("h_separation", 8);
        _savedGrid.AddThemeConstantOverride("v_separation", 8);
        scroll.AddChild(_savedGrid);
        box.AddChild(scroll);

        var actions = new HBoxContainer();
        actions.AddThemeConstantOverride("separation", 8);
        var load = UiKit.MakeButton("Load");
        var delete = UiKit.MakeButton("Delete");
        load.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        delete.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        load.Pressed += () => LoadRoad(SelectedRoad());
        delete.Pressed += DeleteRoad;
        actions.AddChild(load);
        actions.AddChild(delete);
        box.AddChild(actions);

        _roadNote = UiKit.Body("", muted: true);
        box.AddChild(_roadNote);
        return panel;
    }

    private void SaveRoad()
    {
        var name = _roadName.Text.Trim();
        if (name.Length == 0)
        {
            _roadNote.Text = "Name the road first.";
            return;
        }

        var existing = _saved.FirstOrDefault(road => string.Equals(road.Name, name, StringComparison.OrdinalIgnoreCase));
        var id = existing?.Id ?? Guid.NewGuid().ToString("N");
        var saved = new SavedRoad(id, name, _speedIndex, _road.Divider, _road.Lanes.ToArray());
        RoadStore.Write(_roadsDirectory, saved);
        _ = WritePreview(id, _road, reload: true);
        _roadNote.Text = existing == null ? "Saved." : "Updated.";
    }

    private async Task WritePreview(string id, RoadCrossSection road, bool reload)
    {
        var path = await RoadPictures.Write(this, _roadsDirectory, id, road);
        if (reload)
            ReloadSaved(id);
        else if (path != null)
            ShowPreview(id, path);
    }

    private void ShowPreview(string id, string path)
    {
        foreach (var child in _savedGrid.GetChildren())
        {
            if (child is SavedRoadCard card && card.RoadId == id)
                card.SetImage(path);
        }
    }

    private void LoadRoad(int index)
    {
        if (index < 0 || index >= _saved.Count)
            return;
        var saved = _saved[index];
        _road.Replace(saved.Divider, saved.Lanes);
        _roadName.Text = saved.Name;
        _speedIndex = Math.Clamp(saved.SpeedIndex, 0, LaneSpeed.Choices.Length - 1);
        _speed.Select(_speedIndex);
        ApplySpeed();
        SelectSaved(index);
        _roadNote.Text = "Loaded.";
    }

    private void DeleteRoad()
    {
        var index = SelectedRoad();
        if (index < 0)
            return;
        RoadStore.Delete(_roadsDirectory, _saved[index].Id);
        ReloadSaved(null);
        _roadNote.Text = "Deleted.";
    }

    private int SelectedRoad() => _selectedRoad;

    private void SelectSaved(int index)
    {
        _selectedRoad = index >= 0 && index < _saved.Count ? index : -1;
        for (var i = 0; i < _savedGrid.GetChildCount(); i++)
        {
            if (_savedGrid.GetChild(i) is SavedRoadCard card)
                card.SetSelected(i == _selectedRoad);
        }
    }

    private void ReloadSaved(string? selectId)
    {
        _saved.Clear();
        _saved.AddRange(RoadStore.ReadAll(_roadsDirectory).OrderBy(road => road.Name, StringComparer.OrdinalIgnoreCase));
        foreach (var child in _savedGrid.GetChildren())
            child.Free();
        var selected = -1;
        for (var i = 0; i < _saved.Count; i++)
        {
            var index = i;
            var road = _saved[i];
            if (road.Id == selectId)
                selected = i;
            var preview = RoadStore.PreviewPath(_roadsDirectory, road.Id);
            var card = new SavedRoadCard(road.Id, road.Name, preview);
            card.Activated += load =>
            {
                SelectSaved(index);
                if (load)
                    LoadRoad(index);
            };
            _savedGrid.AddChild(card);
            var section = new RoadCrossSection();
            section.Replace(road.Divider, road.Lanes.ToArray());
            _ = WritePreview(road.Id, section, reload: false);
        }

        SelectSaved(selected);
    }

    private static Control SideGroup(string title, LaneDropSide first, LaneDropSide second)
    {
        var group = new VBoxContainer();
        group.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        group.SizeFlagsVertical = SizeFlags.ExpandFill;
        group.AddThemeConstantOverride("separation", 4);
        var heading = new Label { Text = title };
        heading.AddThemeColorOverride("font_color", title == "Forward" ? UiKit.Accent : UiKit.Muted);
        group.AddChild(heading);
        var row = new HBoxContainer();
        row.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.SizeFlagsVertical = SizeFlags.ExpandFill;
        row.AddThemeConstantOverride("separation", 6);
        row.AddChild(first);
        row.AddChild(second);
        group.AddChild(row);
        return group;
    }

    private void OnDrop(LaneSection section, int indexInSection, RoadLane lane, int fromIndex, int hoveredOnSide)
    {
        if (fromIndex < 0 && lane.Kind == LaneKind.Tram && hoveredOnSide >= 0 && section != LaneSection.Median)
        {
            var target = _road.Band(section).Start + hoveredOnSide;
            var host = target >= 0 && target < _road.Count ? _road.Lanes[target] : default;
            if (host.Kind is LaneKind.Travel or LaneKind.Transit)
            {
                if (_road.TryMixTram(target))
                    ApplySpeed();
                return;
            }
        }

        var destination = lane.Kind switch
        {
            LaneKind.Median => LaneSection.Median,
            LaneKind.Travel or LaneKind.Dirt or LaneKind.Gravel when section is LaneSection.TowardOuter or LaneSection.TowardInner => LaneSection.TowardInner,
            LaneKind.Travel or LaneKind.Dirt or LaneKind.Gravel when section is LaneSection.ForwardOuter or LaneSection.ForwardInner => LaneSection.ForwardInner,
            LaneKind.Travel or LaneKind.Dirt or LaneKind.Gravel => null,
            _ when section is LaneSection.TowardOuter or LaneSection.TowardInner => LaneSection.TowardOuter,
            _ when section is LaneSection.ForwardOuter or LaneSection.ForwardInner => LaneSection.ForwardOuter,
            _ => (LaneSection?)null,
        };
        if (destination == null)
            return;
        if (destination != section)
            indexInSection = int.MaxValue;
        if (fromIndex < 0 && lane.Kind == LaneKind.Shoulder)
            indexInSection = destination == LaneSection.TowardOuter ? 0 : int.MaxValue;
        var changed = fromIndex >= 0
            ? _road.MoveTo(fromIndex, destination.Value, indexInSection)
            : _road.InsertIn(destination.Value, indexInSection, lane);
        if (changed)
            ApplySpeed();
    }

    private void OnRemove(int index)
    {
        if (_road.Remove(index))
            ApplySpeed();
    }

    private void OnForested(int index, bool forested)
    {
        if (_road.SetForested(index, forested))
            _view.QueueRedraw();
    }

    private void OnWidth(int index, float meters)
    {
        if (!_road.SetSidewalkWidth(index, meters))
            return;
        _width.Text = LaneSpeed.Format(_road.TotalMeters) + " across.";
        _view.QueueRedraw();
    }

    private void ApplySpeed()
    {
        var choice = LaneSpeed.Choices[_speedIndex];
        _laneType.SetWidths(choice.WidthMeters, choice.OuterMeters);
        _road.ApplyTravelWidths(choice.WidthMeters, choice.OuterMeters);
        Refresh();
    }

    private void Refresh()
    {
        _towardOuter.Fill(_road);
        _towardInner.Fill(_road);
        _median.Fill(_road);
        _forwardInner.Fill(_road);
        _forwardOuter.Fill(_road);
        _width.Text = _road.Count == 0 ? "No lanes yet." : LaneSpeed.Format(_road.TotalMeters) + " across.";
        _view.QueueRedraw();
    }
}

public static class RoadPictures
{
    /// <summary>
    /// Renders three repeats, then keeps the middle one. The resize filter then sees the
    /// same pattern on both sides of the cut, so the saved picture tiles without a seam.
    /// </summary>
    public static async Task<string?> Write(Node host, string directory, string id, RoadCrossSection road)
    {
        var copy = new RoadCrossSection();
        copy.Replace(road.Divider, road.Lanes.ToArray());
        var pixels = RoadTopView.SnapshotSize(copy);
        const int periods = 3;
        var oversample = pixels.X * 2 <= 4096 && pixels.Y * periods * 2 <= 4096 ? 2 : 1;
        var hi = new Vector2I(pixels.X * oversample, pixels.Y * oversample * periods);
        var viewport = new SubViewport
        {
            Size = hi,
            TransparentBg = false,
            Disable3D = true,
            HandleInputLocally = false,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
        };
        var view = new RoadTopView
        {
            Road = copy,
            Plain = true,
            Position = Vector2.Zero,
            Size = new Vector2(hi.X, hi.Y),
            CustomMinimumSize = new Vector2(hi.X, hi.Y),
        };
        viewport.AddChild(view);
        host.AddChild(viewport);
        await host.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var image = viewport.GetTexture().GetImage();
        viewport.QueueFree();
        var path = RoadStore.PreviewPath(directory, id);
        if (image == null || image.GetWidth() <= 1)
            return null;
        image.Resize(pixels.X, pixels.Y * periods, Image.Interpolation.Lanczos);
        var tile = image.GetRegion(new Rect2I(0, pixels.Y, pixels.X, pixels.Y));
        tile.SavePng(path);
        return path;
    }
}

public partial class RoadTopView : Control
{
    public RoadCrossSection Road { get; set; } = new();

    /// <summary>Draws only the road, for the saved-road picture.</summary>
    public bool Plain { get; set; }

    /// <summary>Pixel size of a picture that is exactly the road, with no empty border.</summary>
    public static Vector2I SnapshotSize(RoadCrossSection road)
    {
        var meters = Math.Max(road.TotalMeters, 0.01f);
        return new Vector2I(RoadPattern.TilePixels(meters), RoadPattern.TilePixels(RoadPattern.TileMeters(road)));
    }

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public override void _Draw()
    {
        var font = ThemeDB.FallbackFont;
        DrawRect(new Rect2(Vector2.Zero, Size), new Color(0.11f, 0.12f, 0.14f));
        if (!Plain)
            DrawString(font, new Vector2(16, 28), "Top down", HorizontalAlignment.Left, -1, 18, UiKit.Text);

        var marginX = Plain ? 0f : 36f;
        var top = Plain ? 0f : 56f;
        var bottom = Plain ? Size.Y : Size.Y - 64f;
        if (!Plain && bottom < top + 80f)
            bottom = top + 80f;
        var available = Math.Max(80f, Size.X - marginX * 2f);
        var meters = Road.TotalMeters;
        var span = Math.Max(meters, EditorConstants.LaneThicknessMeters * 2f);
        var px = Plain
            ? Size.X / Math.Max(meters, 0.01f)
            : Math.Min(52f, available / span);
        var roadWidth = Plain ? Size.X : Math.Max(meters, 0.01f) * px;
        if (!Plain && meters <= 0f)
            roadWidth = span * px * 0.55f;
        var left = Plain ? 0f : (Size.X - roadWidth) * 0.5f;

        if (!Plain)
            DrawRect(new Rect2(left - 16f, top, roadWidth + 32f, bottom - top), new Color(0.18f, 0.20f, 0.17f));
        var asphalt = new Color(90f / 255f, 98f / 255f, 112f / 255f);
        if (meters <= 0f)
        {
            DrawRect(new Rect2(left, top, roadWidth, bottom - top), new Color(asphalt.R, asphalt.G, asphalt.B, 0.35f));
            DrawString(font, new Vector2(left, bottom + 22f), "Drop a lane on either side", HorizontalAlignment.Center, roadWidth, 15, UiKit.Muted);
            return;
        }

        DrawRect(new Rect2(left, top, roadWidth, bottom - top), asphalt);
        var edge = new Color(0.93f, 0.94f, 0.95f, 0.9f);
        var lineW = RoadMark.Paint * px;
        RoadInk.Stroke(this, new Vector2(left + lineW * 0.5f, top), new Vector2(left + lineW * 0.5f, bottom), edge, lineW);
        RoadInk.Stroke(this, new Vector2(left + roadWidth - lineW * 0.5f, top), new Vector2(left + roadWidth - lineW * 0.5f, bottom), edge, lineW);

        var x = left;
        float towardLeft = left;
        float towardRight = left;
        float forwardLeft = left + roadWidth;
        float forwardRight = left + roadWidth;
        var sawToward = false;
        var sawForward = false;
        for (var i = 0; i < Road.Count; i++)
        {
            var width = Road.Widths[i] * px;
            var toward = i < Road.MedianStart;
            var forward = i >= Road.Divider;
            if (toward)
            {
                if (!sawToward)
                    towardLeft = x;
                towardRight = x + width;
                sawToward = true;
            }
            else if (forward)
            {
                if (!sawForward)
                    forwardLeft = x;
                forwardRight = x + width;
                sawForward = true;
            }

            LaneArt.Draw(this, new Rect2(x, top, width, bottom - top), Road.Lanes[i], forward, px, Plain);
            if (Road.IsOneWay && Road.Lanes[i].Kind == LaneKind.Travel)
                DrawLaneArrows(new Rect2(x, top, width, bottom - top), forward, px, Plain);

            x += width;
            if (i + 1 >= Road.Count)
                continue;
            var here = i < Road.MedianStart ? 0 : i < Road.Divider ? 1 : 2;
            var next = i + 1 < Road.MedianStart ? 0 : i + 1 < Road.Divider ? 1 : 2;
            var split = here != next;
            if (split)
            {
                var yellow = new Color(0.93f, 0.78f, 0.28f);
                var gap = RoadMark.PairGap * px;
                var leftLine = x - gap * 0.5f - lineW * 0.5f;
                var rightLine = x + gap * 0.5f + lineW * 0.5f;
                RoadInk.Stroke(this, new Vector2(leftLine, top), new Vector2(leftLine, bottom), yellow, lineW);
                RoadInk.Stroke(this, new Vector2(rightLine, top), new Vector2(rightLine, bottom), yellow, lineW);
            }
            else
            {
                var dash = RoadMark.Dash * px;
                var gap = RoadMark.Gap * px;
                if (Plain)
                {
                    var slots = RoadInk.Slots(bottom - top, dash + gap);
                    var step = (bottom - top) / slots;
                    var mark = step * dash / (dash + gap);
                    var pad = (step - mark) * 0.5f;
                    for (var slot = 0; slot < slots; slot++)
                    {
                        var y = top + slot * step + pad;
                        RoadInk.Stroke(this, new Vector2(x, y), new Vector2(x, y + mark), edge, lineW);
                    }
                }
                else
                {
                    for (var y = top; y < bottom; y += dash + gap)
                    {
                        var end = Math.Min(y + dash, bottom);
                        RoadInk.Stroke(this, new Vector2(x, y), new Vector2(x, end), edge, lineW);
                    }
                }
            }
        }

        var treeX = left;
        for (var i = 0; i < Road.Count; i++)
        {
            var width = Road.Widths[i] * px;
            if (Road.Lanes[i].Forested)
                LaneArt.DrawTrees(this, new Rect2(treeX, top, width, bottom - top), px, Plain);
            treeX += width;
        }

        if (!Plain)
        {
            var labelX = left;
            for (var i = 0; i < Road.Count; i++)
            {
                var width = Road.Widths[i] * px;
                if (width >= 28f)
                {
                    DrawString(
                        font,
                        new Vector2(labelX, bottom - 22f),
                        LaneSpeed.Format(Road.Widths[i]),
                        HorizontalAlignment.Center,
                        width,
                        14,
                        new Color(0.93f, 0.94f, 0.95f, 0.8f));
                }

                labelX += width;
            }
        }

        if (!Plain && sawToward)
            DrawString(font, new Vector2(towardLeft, bottom + 22f), "toward you", HorizontalAlignment.Center, towardRight - towardLeft, 15, UiKit.Muted);
        if (!Plain && sawForward)
            DrawString(font, new Vector2(forwardLeft, bottom + 22f), "forward", HorizontalAlignment.Center, forwardRight - forwardLeft, 15, UiKit.Accent);
    }

    private void DrawLaneArrows(Rect2 lane, bool forward, float pixelsPerMeter, bool periodic)
    {
        var length = RoadMark.Arrow * pixelsPerMeter;
        var step = RoadMark.ArrowEvery * pixelsPerMeter;
        var width = RoadMark.ArrowWidth * pixelsPerMeter;
        if (!periodic && length > lane.Size.Y * 0.8f)
        {
            LaneMarks.Arrow(this, lane.GetCenter(), forward, lane.Size.Y * 0.55f, Math.Min(width, lane.Size.X * 0.35f));
            return;
        }

        if (periodic)
        {
            var slots = RoadInk.Slots(lane.Size.Y, step);
            var gap = lane.Size.Y / slots;
            var mark = Math.Min(length, gap * 0.7f);
            for (var i = 0; i < slots; i++)
                LaneMarks.Arrow(this, new Vector2(lane.GetCenter().X, lane.Position.Y + (i + 0.5f) * gap), forward, mark, width);
            return;
        }

        var y = lane.Position.Y + step * 0.5f;
        while (y + length * 0.5f < lane.End.Y)
        {
            LaneMarks.Arrow(this, new Vector2(lane.GetCenter().X, y), forward, length, width);
            y += step;
        }
    }
}

public partial class SavedRoadCard : PanelContainer
{
    /// <summary>Square crop shown on the card. The saved picture stays long enough to tile.</summary>
    private const float Thumb = 136f;

    private readonly StyleBoxFlat _style;
    private readonly Control _pictureFrame;
    private readonly TextureRect _picture;
    private readonly Label _caption;
    private readonly LineEdit _rename;
    private bool _renaming;
    public event Action<bool>? Activated;
    public event Action<string>? RenameCommitted;
    public event Action? BinPressed;
    public string RoadId { get; }

    public SavedRoadCard(string id, string name, string imagePath)
    {
        RoadId = id;
        SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        SizeFlagsVertical = SizeFlags.ShrinkBegin;
        MouseDefaultCursorShape = CursorShape.PointingHand;
        TooltipText = name;
        CustomMinimumSize = new Vector2(Thumb + 16f, 0);
        _style = new StyleBoxFlat
        {
            BgColor = new Color(0.20f, 0.22f, 0.26f),
            BorderColor = UiKit.PanelEdge,
        };
        _style.SetBorderWidthAll(1);
        _style.SetCornerRadiusAll(6);
        _style.ContentMarginLeft = 8;
        _style.ContentMarginRight = 8;
        _style.ContentMarginTop = 8;
        _style.ContentMarginBottom = 8;
        AddThemeStyleboxOverride("panel", _style);

        var box = new VBoxContainer
        {
            MouseFilter = MouseFilterEnum.Stop,
            SizeFlagsHorizontal = SizeFlags.ShrinkCenter,
        };
        box.AddThemeConstantOverride("separation", 6);
        box.GuiInput += OnPictureInput;
        AddChild(box);

        _pictureFrame = new Control
        {
            CustomMinimumSize = new Vector2(Thumb, Thumb),
            MouseFilter = MouseFilterEnum.Stop,
            MouseDefaultCursorShape = CursorShape.PointingHand,
        };
        _pictureFrame.GuiInput += OnPictureInput;
        _picture = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = TextureFilterEnum.Linear,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _picture.SetAnchorsPreset(LayoutPreset.FullRect);
        _pictureFrame.AddChild(_picture);
        var nameSlot = new Control
        {
            CustomMinimumSize = new Vector2(Thumb, 28),
            MouseFilter = MouseFilterEnum.Stop,
            MouseDefaultCursorShape = CursorShape.PointingHand,
            ClipContents = true,
        };
        nameSlot.GuiInput += OnPictureInput;
        _caption = new Label
        {
            Text = name,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            AutowrapMode = TextServer.AutowrapMode.Off,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _caption.SetAnchorsPreset(LayoutPreset.FullRect);
        _caption.AddThemeFontSizeOverride("font_size", 16);
        _rename = new LineEdit
        {
            Visible = false,
            Alignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Stop,
        };
        _rename.SetAnchorsPreset(LayoutPreset.FullRect);
        _rename.AddThemeFontSizeOverride("font_size", 16);
        _rename.TextSubmitted += _ => CommitRename();
        _rename.FocusExited += CommitRename;
        _rename.GuiInput += OnRenameInput;
        nameSlot.AddChild(_caption);
        nameSlot.AddChild(_rename);
        SetImage(imagePath);
        box.AddChild(_pictureFrame);
        box.AddChild(nameSlot);
    }

    public void EnableBin()
    {
        var bin = new BinButton
        {
            TooltipText = "Delete this block.",
            ZIndex = 2,
        };
        bin.SetAnchorsPreset(LayoutPreset.BottomRight);
        bin.OffsetLeft = -32;
        bin.OffsetTop = -32;
        bin.OffsetRight = -4;
        bin.OffsetBottom = -4;
        bin.Pressed += () => BinPressed?.Invoke();
        _pictureFrame.AddChild(bin);
    }

    public void SetCaption(string name)
    {
        if (_renaming)
            return;
        _caption.Text = name;
        TooltipText = name;
    }

    public void BeginRename()
    {
        _renaming = true;
        _rename.Text = _caption.Text;
        _caption.Visible = false;
        _rename.Visible = true;
        _rename.GrabFocus();
        _rename.CallDeferred(LineEdit.MethodName.SelectAll);
    }

    public bool CancelRename()
    {
        if (!_renaming)
            return false;
        _renaming = false;
        _rename.Visible = false;
        _caption.Visible = true;
        return true;
    }

    private void CommitRename()
    {
        if (!_renaming)
            return;
        var text = _rename.Text.Trim();
        _renaming = false;
        _rename.Visible = false;
        _caption.Visible = true;
        if (text.Length == 0 || text == _caption.Text)
            return;
        RenameCommitted?.Invoke(text);
    }

    private void OnRenameInput(InputEvent @event)
    {
        if (@event is not InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape })
            return;
        CancelRename();
        _rename.AcceptEvent();
    }

    private void OnPictureInput(InputEvent @event)
    {
        if (@event is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } button)
            return;
        Activated?.Invoke(button.DoubleClick);
        _pictureFrame.AcceptEvent();
    }

    public void SetTexture(Texture2D texture)
    {
        if (texture == null)
            return;
        _picture.Texture = texture;
        _picture.CustomMinimumSize = new Vector2(Thumb, Thumb);
    }

    public void SetImage(string imagePath)
    {
        if (!File.Exists(imagePath))
            return;
        var image = Image.LoadFromFile(imagePath);
        if (image == null || image.GetWidth() == 0 || image.GetHeight() == 0)
            return;
        var side = image.GetWidth();
        if (image.GetHeight() > side)
        {
            var y = (image.GetHeight() - side) / 2;
            image = image.GetRegion(new Rect2I(0, y, side, side));
        }
        _picture.Texture = ImageTexture.CreateFromImage(image);
        _picture.CustomMinimumSize = new Vector2(Thumb, Thumb);
    }

    public void SetSelected(bool selected)
    {
        _style.BorderColor = selected ? UiKit.Accent : UiKit.PanelEdge;
        AddThemeStyleboxOverride("panel", _style);
    }

    public override void _GuiInput(InputEvent @event)
    {
        if (@event is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } button)
            return;
        Activated?.Invoke(button.DoubleClick);
        AcceptEvent();
    }
}

public partial class BinButton : Button
{
    public override void _Ready()
    {
        FocusMode = FocusModeEnum.None;
        MouseDefaultCursorShape = CursorShape.PointingHand;
        CustomMinimumSize = new Vector2(28, 28);
        AddThemeStyleboxOverride("normal", Chip(new Color(0.10f, 0.11f, 0.13f, 0.90f)));
        AddThemeStyleboxOverride("hover", Chip(new Color(0.28f, 0.18f, 0.18f, 0.96f)));
        AddThemeStyleboxOverride("pressed", Chip(new Color(0.40f, 0.18f, 0.18f, 1f)));
        AddThemeStyleboxOverride("focus", Chip(new Color(0.10f, 0.11f, 0.13f, 0.90f)));
    }

    public override void _Draw()
    {
        var ink = new Color(0.96f, 0.94f, 0.90f);
        var left = 7f;
        var right = Size.X - 7f;
        var top = 6f;
        var bottom = Size.Y - 6f;
        DrawLine(new Vector2(left + 4f, top), new Vector2(right - 4f, top), ink, 1.5f, true);
        DrawLine(new Vector2(left, top + 3.5f), new Vector2(right, top + 3.5f), ink, 1.6f, true);
        DrawLine(new Vector2(left + 1.5f, top + 6f), new Vector2(left + 3.5f, bottom), ink, 1.5f, true);
        DrawLine(new Vector2(right - 1.5f, top + 6f), new Vector2(right - 3.5f, bottom), ink, 1.5f, true);
        DrawLine(new Vector2(left + 3.5f, bottom), new Vector2(right - 3.5f, bottom), ink, 1.5f, true);
        var mid = (left + right) * 0.5f;
        DrawLine(new Vector2(mid, top + 7f), new Vector2(mid, bottom - 2f), ink, 1.2f, true);
    }

    private static StyleBoxFlat Chip(Color color)
    {
        var style = new StyleBoxFlat
        {
            BgColor = color,
            BorderColor = new Color(1f, 1f, 1f, 0.18f),
        };
        style.SetBorderWidthAll(1);
        style.SetCornerRadiusAll(5);
        style.ContentMarginLeft = 0;
        style.ContentMarginRight = 0;
        style.ContentMarginTop = 0;
        style.ContentMarginBottom = 0;
        return style;
    }
}

public partial class LaneDropSide : PanelContainer
{
    private readonly LaneSection _section;
    private readonly string _title;
    private HBoxContainer _row = null!;

    public event Action<LaneSection, int, RoadLane, int, int>? Dropped;
    public event Action<int>? Removed;
    public event Action<int, bool>? ForestedChanged;
    public event Action<int, float>? WidthChanged;

    public LaneDropSide(LaneSection section, string title)
    {
        _section = section;
        _title = title;
    }

    public override void _Ready()
    {
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        SizeFlagsVertical = SizeFlags.ExpandFill;
        if (_section == LaneSection.Median)
            CustomMinimumSize = new Vector2(132, 0);
        MouseFilter = MouseFilterEnum.Stop;
        var style = new StyleBoxFlat
        {
            BgColor = new Color(0.12f, 0.13f, 0.16f),
            BorderColor = new Color(0, 0, 0, 0),
        };
        style.ContentMarginLeft = 8;
        style.ContentMarginRight = 8;
        style.ContentMarginTop = 8;
        style.ContentMarginBottom = 8;
        AddThemeStyleboxOverride("panel", style);

        var column = new VBoxContainer();
        column.MouseFilter = MouseFilterEnum.Ignore;
        column.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        column.SizeFlagsVertical = SizeFlags.ExpandFill;
        column.AddThemeConstantOverride("separation", 6);
        AddChild(column);

        var heading = new Label { Text = _title, MouseFilter = MouseFilterEnum.Ignore };
        heading.AddThemeColorOverride("font_color", _section == LaneSection.Median ? UiKit.Accent : UiKit.Muted);
        column.AddChild(heading);

        _row = new HBoxContainer();
        _row.MouseFilter = MouseFilterEnum.Ignore;
        _row.AddThemeConstantOverride("separation", 8);
        column.AddChild(_row);
    }

    public void Fill(RoadCrossSection road)
    {
        if (_row == null)
            return;
        foreach (var child in _row.GetChildren())
            child.Free();
        var (start, count) = road.Band(_section);
        for (var n = 0; n < count; n++)
        {
            var index = start + n;
            var local = n;
            var forward = index >= road.Divider;
            _row.AddChild(LaneCard.Create(
                road.Lanes[index],
                forward ? LaneWay.Forward : LaneWay.Toward,
                index,
                () => Removed?.Invoke(index),
                (lane, from) => Dropped?.Invoke(_section, local, lane, from, local),
                forested => ForestedChanged?.Invoke(index, forested),
                meters => WidthChanged?.Invoke(index, meters)));
        }
    }

    public override void _Notification(int what)
    {
        if (what == NotificationDragEnd)
            Modulate = Colors.White;
    }

    public override bool _CanDropData(Vector2 atPosition, Variant data)
    {
        if (!LaneDrag.TryRead(data, out var lane))
        {
            Modulate = Colors.White;
            return false;
        }

        var ok = lane.Kind switch
        {
            LaneKind.Median => _section == LaneSection.Median,
            LaneKind.Travel or LaneKind.Dirt or LaneKind.Gravel => _section is LaneSection.TowardInner or LaneSection.ForwardInner,
            LaneKind.Tram => _section != LaneSection.Median,
            _ => _section is LaneSection.TowardOuter or LaneSection.ForwardOuter,
        };
        Modulate = ok ? new Color(1.2f, 1.16f, 1.02f) : Colors.White;
        return ok;
    }

    public override void _DropData(Vector2 atPosition, Variant data)
    {
        Modulate = Colors.White;
        if (!LaneDrag.TryRead(data, out var lane, out var fromIndex) || _row == null)
            return;
        var index = 0;
        var hovered = -1;
        var mouse = GetGlobalTransformWithCanvas() * atPosition;
        foreach (var child in _row.GetChildren())
        {
            if (child is not Control card || !IsInstanceValid(card))
                continue;
            var rect = card.GetGlobalRect();
            if (rect.HasPoint(mouse))
                hovered = index;
            if (mouse.X < rect.Position.X + rect.Size.X * 0.5f)
                break;
            index++;
        }

        Dropped?.Invoke(_section, index, lane, fromIndex, hovered);
    }
}

public partial class LaneCard : PanelContainer
{
    private RoadLane _lane;
    private int _index;
    private LaneSwatch _swatch = null!;

    private Action<RoadLane, int> _droppedOn = null!;

    public static LaneCard Create(RoadLane lane, LaneWay way, int index, Action remove, Action<RoadLane, int> droppedOn, Action<bool> forested, Action<float> width)
    {
        var card = new LaneCard
        {
            _lane = lane,
            _index = index,
            _droppedOn = droppedOn,
            CustomMinimumSize = new Vector2(lane.Kind == LaneKind.Sidewalk ? 124 : 104, lane.Kind is LaneKind.Grass or LaneKind.Sidewalk ? 188 : 148),
            MouseDefaultCursorShape = CursorShape.Drag,
            TooltipText = "Drag within this section, or to the matching section on the other side.",
        };
        var style = new StyleBoxFlat
        {
            BgColor = new Color(0.20f, 0.22f, 0.26f),
            BorderColor = UiKit.PanelEdge,
        };
        style.SetBorderWidthAll(1);
        style.SetCornerRadiusAll(6);
        style.ContentMarginLeft = 8;
        style.ContentMarginRight = 8;
        style.ContentMarginTop = 8;
        style.ContentMarginBottom = 8;
        card.AddThemeStyleboxOverride("panel", style);

        var box = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        box.AddThemeConstantOverride("separation", 4);
        card.AddChild(box);

        card._swatch = new LaneSwatch
        {
            Lane = lane,
            Forward = way == LaneWay.Forward,
            CustomMinimumSize = LaneSwatch.IconSize,
            SizeFlagsHorizontal = SizeFlags.ShrinkCenter,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        box.AddChild(card._swatch);
        var label = new Label
        {
            Text = LaneCaption.Of(lane),
            HorizontalAlignment = HorizontalAlignment.Center,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        box.AddChild(label);
        if (lane.Kind == LaneKind.Grass)
        {
            var check = new CheckBox
            {
                Text = "Forested",
                ButtonPressed = lane.Forested,
                FocusMode = FocusModeEnum.None,
            };
            check.AddThemeFontSizeOverride("font_size", 15);
            check.AddThemeColorOverride("font_color", UiKit.Text);
            check.TooltipText = "Trees every 8 m.";
            check.Toggled += pressed =>
            {
                forested(pressed);
                card._lane = card._lane with { Forested = pressed };
                card._swatch.Lane = card._lane;
                card._swatch.QueueRedraw();
            };
            box.AddChild(check);
        }

        if (lane.Kind == LaneKind.Sidewalk)
        {
            var spin = new SpinBox
            {
                MinValue = 1,
                MaxValue = 3,
                Step = 0.5,
                Value = lane.PavedMeters,
                Rounded = false,
                Suffix = " m",
                FocusMode = FocusModeEnum.Click,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
            };
            spin.TooltipText = "Path width, from 1 m to 3 m.";
            spin.ValueChanged += value =>
            {
                var meters = (float)value;
                width(meters);
                var snapped = Math.Clamp(MathF.Round(meters * 2f) / 2f, 1f, 3f);
                card._lane = card._lane with { PavedMeters = snapped, GrassMeters = 0f };
                card._swatch.Lane = card._lane;
                card._swatch.QueueRedraw();
            };
            box.AddChild(spin);
        }

        var removeButton = UiKit.MakeButton("Remove");
        removeButton.FocusMode = FocusModeEnum.None;
        removeButton.Pressed += remove;
        box.AddChild(removeButton);
        return card;
    }

    public override Variant _GetDragData(Vector2 atPosition)
    {
        var preview = new Label { Text = LaneCaption.Of(_lane) };
        SetDragPreview(preview);
        return LaneDrag.Pack(_lane, _index);
    }

    public override bool _CanDropData(Vector2 atPosition, Variant data)
    {
        if (!LaneDrag.TryRead(data, out var lane, out var fromIndex))
            return false;
        return fromIndex < 0
            && lane.Kind == LaneKind.Tram
            && _lane.Kind is LaneKind.Travel or LaneKind.Transit
            && !_lane.Tram;
    }

    public override void _DropData(Vector2 atPosition, Variant data)
    {
        if (!LaneDrag.TryRead(data, out var lane, out var fromIndex))
            return;
        _droppedOn(lane, fromIndex);
    }
}

public partial class LaneSwatch : Control
{
    /// <summary>A square crop, in metres, at the same scale across and along the lane.</summary>
    public const float WindowMeters = 6f;
    public static readonly Vector2 IconSize = new(80, 80);

    public RoadLane Lane { get; set; }
    public bool Forward { get; set; }

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public override void _Draw()
    {
        var side = Math.Min(Size.X, Size.Y);
        if (side < 4f || Lane.WidthMeters <= 0f)
            return;
        var window = Math.Max(WindowMeters, Lane.WidthMeters);
        var pixelsPerMeter = side / window;
        var origin = new Vector2((Size.X - side) * 0.5f, (Size.Y - side) * 0.5f);
        var laneWidth = Lane.WidthMeters * pixelsPerMeter;
        var rect = new Rect2(origin.X + (side - laneWidth) * 0.5f, origin.Y, laneWidth, side);
        LaneArt.Draw(this, rect, Lane, Forward, pixelsPerMeter);
        if (Lane.Kind == LaneKind.Grass && Lane.Forested)
            LaneArt.DrawTrees(this, rect, pixelsPerMeter, periodic: false);
        if (Lane.Kind != LaneKind.Travel)
            return;
        LaneMarks.Arrow(
            this,
            rect.GetCenter(),
            Forward,
            RoadMark.Arrow * pixelsPerMeter,
            RoadMark.ArrowWidth * pixelsPerMeter);
    }
}

public partial class LaneTypeButton : PanelContainer
{
    private RoadLane _lane;
    private Label _title = null!;
    private LaneSwatch _swatch = null!;

    public LaneTypeButton(RoadLane lane) => _lane = lane;

    public void SetWidths(float innerMeters, float outerMeters)
    {
        if (_lane.Kind != LaneKind.Travel)
            return;
        _lane = RoadLane.Travel(outerMeters);
        if (_swatch != null)
        {
            _swatch.Lane = _lane;
            _swatch.QueueRedraw();
        }
        if (_title == null)
            return;
        _title.Text = Math.Abs(innerMeters - outerMeters) < 0.001f
            ? LaneSpeed.Format(innerMeters)
            : LaneSpeed.Format(outerMeters) + " / " + LaneSpeed.Format(innerMeters);
    }

    public override void _Ready()
    {
        CustomMinimumSize = new Vector2(_lane.Kind == LaneKind.Median ? 168 : 148, 0);
        MouseDefaultCursorShape = CursorShape.PointingHand;
        TooltipText = _lane.Kind switch
        {
            LaneKind.Dirt => "Drag onto a lane section. An earth road, 4 m wide, with wheel ruts.",
            LaneKind.Gravel => "Drag onto a lane section. A stone road, 3.50 m wide.",
            LaneKind.Grass => "Drag onto an outer section. A grass strip, 3 m deep.",
            LaneKind.Sidewalk => "Drag onto an outer section. Set its width from 1 m to 3 m.",
            LaneKind.Median => "Drop it in the center, between the two directions.",
            LaneKind.Shoulder => "Drag onto an outer section. It lands on the outer edge.",
            LaneKind.Barrier => "It always sits on the outer edge of the side you drop it on.",
            LaneKind.Tram => "Drop on a side for a tramway lane. Drop on a road or public transport lane to share it.",
            _ => "Drag onto a side of the divider.",
        };
        var style = new StyleBoxFlat
        {
            BgColor = UiKit.Button,
            BorderColor = UiKit.PanelEdge,
        };
        style.SetBorderWidthAll(1);
        style.SetCornerRadiusAll(6);
        style.ContentMarginLeft = 10;
        style.ContentMarginRight = 10;
        style.ContentMarginTop = 8;
        style.ContentMarginBottom = 8;
        AddThemeStyleboxOverride("panel", style);

        var box = new VBoxContainer();
        box.MouseFilter = MouseFilterEnum.Ignore;
        box.AddThemeConstantOverride("separation", 2);
        AddChild(box);
        _swatch = new LaneSwatch
        {
            Lane = _lane,
            Forward = true,
            CustomMinimumSize = LaneSwatch.IconSize,
            SizeFlagsHorizontal = SizeFlags.ShrinkCenter,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        box.AddChild(_swatch);
        _title = new Label { Text = LaneCaption.Of(_lane), MouseFilter = MouseFilterEnum.Ignore };
        _title.AddThemeFontSizeOverride("font_size", 18);
        box.AddChild(_title);
        var detail = new Label
        {
            Text = LaneDetail.Of(_lane),
            MouseFilter = MouseFilterEnum.Ignore,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        };
        detail.AddThemeColorOverride("font_color", UiKit.Muted);
        box.AddChild(detail);
    }

    public override Variant _GetDragData(Vector2 atPosition)
    {
        var preview = new PanelContainer();
        var style = new StyleBoxFlat
        {
            BgColor = UiKit.ButtonPressed,
            BorderColor = UiKit.Accent,
        };
        style.SetBorderWidthAll(1);
        style.SetCornerRadiusAll(6);
        style.ContentMarginLeft = 10;
        style.ContentMarginRight = 10;
        style.ContentMarginTop = 6;
        style.ContentMarginBottom = 6;
        preview.AddThemeStyleboxOverride("panel", style);
        preview.AddChild(new Label { Text = LaneCaption.Of(_lane) });
        SetDragPreview(preview);
        return LaneDrag.Pack(_lane);
    }
}

public static class LaneCaption
{
    public static string Of(RoadLane lane) => lane.Kind switch
    {
        LaneKind.Shoulder => "Shoulder",
        LaneKind.Median => "Median",
        LaneKind.Rail => "Railroad",
        LaneKind.Walk => "Walkway",
        LaneKind.Sidewalk => "Sidewalk",
        LaneKind.Bike => "Bike lane",
        LaneKind.Transit when lane.Tram => "Tramway / public transport",
        LaneKind.Transit => "Public transport",
        LaneKind.Tram => "Tramway",
        LaneKind.Parking => "Parallel parking",
        LaneKind.Barrier => "Noise barrier",
        LaneKind.Dirt => "Dirt road",
        LaneKind.Gravel => "Gravel road",
        LaneKind.Grass => "Grass patch",
        LaneKind.Travel when lane.Tram => "Tramway / road",
        _ => LaneSpeed.Format(lane.WidthMeters),
    };
}

public static class LaneDetail
{
    public static string Of(RoadLane lane) => lane.Kind switch
    {
        LaneKind.Shoulder => "2 m paved, 1 m grass",
        LaneKind.Median => "6 m grass",
        LaneKind.Rail => "4.00 m",
        LaneKind.Walk => "2.50 m",
        LaneKind.Sidewalk => "1 m to 3 m",
        LaneKind.Bike => "1.75 m",
        LaneKind.Transit => LaneSpeed.Format(lane.WidthMeters),
        LaneKind.Tram => "3.50 m",
        LaneKind.Parking => "2.50 m",
        LaneKind.Barrier => "0.50 m",
        LaneKind.Dirt => "4.00 m",
        LaneKind.Gravel => "3.50 m",
        LaneKind.Grass => "3 m grass",
        LaneKind.Travel when lane.Tram => LaneSpeed.Format(lane.WidthMeters),
        _ => "Lane",
    };
}

public static class LaneDrag
{
    public static Variant Pack(RoadLane lane, int fromIndex = -1) =>
        new Godot.Collections.Dictionary
        {
            ["kind"] = (int)lane.Kind,
            ["paved"] = lane.PavedMeters,
            ["grass"] = lane.GrassMeters,
            ["tram"] = lane.Tram,
            ["forested"] = lane.Forested,
            ["from"] = fromIndex,
        };

    public static bool TryRead(Variant data, out RoadLane lane) =>
        TryRead(data, out lane, out _);

    public static bool TryRead(Variant data, out RoadLane lane, out int fromIndex)
    {
        lane = default;
        fromIndex = -1;
        if (data.VariantType != Variant.Type.Dictionary)
            return false;
        var dict = data.AsGodotDictionary();
        if (!dict.ContainsKey("kind"))
            return false;
        var tram = dict.ContainsKey("tram") && dict["tram"].AsBool();
        var forested = dict.ContainsKey("forested") && dict["forested"].AsBool();
        lane = new RoadLane((LaneKind)dict["kind"].AsInt32(), dict["paved"].AsSingle(), dict["grass"].AsSingle(), tram, forested);
        if (dict.ContainsKey("from"))
            fromIndex = dict["from"].AsInt32();
        return lane.WidthMeters > 0f;
    }
}

public static class LanePaint
{
    public static readonly Color Asphalt = new(90f / 255f, 98f / 255f, 112f / 255f);
    public static readonly Color Grass = new(0.36f, 0.48f, 0.32f);
    public static readonly Color Median = new(0.28f, 0.42f, 0.26f);
    public static readonly Color Edge = new(0.93f, 0.94f, 0.95f, 0.7f);
    public static readonly Color Walk = new(0.72f, 0.73f, 0.68f);
    public static readonly Color Sidewalk = new(0.80f, 0.78f, 0.74f);
    public static readonly Color Curb = new(0.45f, 0.44f, 0.42f);
    public static readonly Color Bike = new(0.22f, 0.46f, 0.62f);
    public static readonly Color Transit = new(0.93f, 0.45f, 0.12f);
    public static readonly Color Ballast = new(0.24f, 0.24f, 0.26f);
    public static readonly Color Rail = new(0.78f, 0.79f, 0.82f);
    public static readonly Color Sleeper = new(0.45f, 0.36f, 0.28f);
    public static readonly Color Barrier = new(0.62f, 0.63f, 0.66f);
    public static readonly Color BarrierEdge = new(0.38f, 0.40f, 0.44f);
    public static readonly Color Dirt = new(0.50f, 0.35f, 0.20f);
    public static readonly Color DirtRut = new(0.34f, 0.22f, 0.12f);
    public static readonly Color Gravel = new(0.62f, 0.58f, 0.50f);
    public static readonly Color GravelStone = new(0.78f, 0.75f, 0.66f);
    public static readonly Color GravelDark = new(0.42f, 0.39f, 0.34f);
    public static readonly Color Canopy = new(0.14f, 0.34f, 0.12f, 0.78f);
    public static readonly Color Trunk = new(0.36f, 0.24f, 0.12f, 0.9f);
}

/// <summary>Painted sizes in metres, matching the lane widths.</summary>
public static class RoadMark
{
    public const float Paint = 0.12f;
    public const float Dash = 3f;
    public const float Gap = 3f;
    public const float PairGap = 0.10f;
    public const float Stall = CurbParking.StallMeters;
    public const float Gauge = 1.435f;
    public const float Rail = 0.07f;
    public const float SleeperEvery = 0.60f;
    public const float SleeperAlong = 0.26f;
    public const float SleeperAcross = 2.60f;
    public const float Curb = 0.15f;
    public const float Arrow = 5f;
    public const float ArrowEvery = 20f;
    public const float ArrowWidth = 0.30f;
    public const float Rut = 0.40f;
    public const float RutTrack = 1.60f;
    public const float StoneEvery = 0.60f;
    public const float Stone = 0.12f;
    public const float TreeEvery = 8f;
    public const float TreeCanopy = 6f;
    public const float TreeTrunk = 0.35f;
}

public static class RoadInk
{
    /// <summary>A stroke that keeps partial coverage when it is only a fraction of a pixel wide.</summary>
    public static void Stroke(CanvasItem item, Vector2 from, Vector2 to, Color color, float width)
    {
        if (width <= 0.02f || from.DistanceSquaredTo(to) <= 0.0001f)
            return;
        item.DrawLine(from, to, color, width, antialiased: true);
    }

    /// <summary>How many repeats fit in a length, so the first and last gap are the same size.</summary>
    public static int Slots(float length, float spacing) =>
        Math.Max(1, (int)Math.Round(length / Math.Max(spacing, 0.01f)));
}

public static class LaneArt
{
    public static void Draw(CanvasItem item, Rect2 rect, RoadLane lane, bool forward, float pixelsPerMeter, bool periodic = false)
    {
        switch (lane.Kind)
        {
            case LaneKind.Shoulder:
                DrawShoulder(item, rect, lane, forward, pixelsPerMeter);
                break;
            case LaneKind.Median:
                item.DrawRect(rect, LanePaint.Median);
                break;
            case LaneKind.Grass:
                item.DrawRect(rect, LanePaint.Grass);
                break;
            case LaneKind.Walk:
                item.DrawRect(rect, LanePaint.Walk);
                break;
            case LaneKind.Sidewalk:
                item.DrawRect(rect, LanePaint.Sidewalk);
                DrawEdgeBand(item, rect, forward, RoadMark.Curb * pixelsPerMeter, LanePaint.Curb);
                break;
            case LaneKind.Bike:
                item.DrawRect(rect, LanePaint.Bike);
                DrawEdgeBand(item, rect, forward, RoadMark.Paint * pixelsPerMeter, LanePaint.Edge);
                break;
            case LaneKind.Transit:
                item.DrawRect(rect, LanePaint.Transit);
                break;
            case LaneKind.Tram:
                item.DrawRect(rect, LanePaint.Asphalt);
                break;
            case LaneKind.Parking:
                item.DrawRect(rect, LanePaint.Asphalt);
                var stall = RoadMark.Stall * pixelsPerMeter;
                var paint = RoadMark.Paint * pixelsPerMeter;
                if (stall > paint)
                {
                    if (periodic)
                    {
                        var slots = RoadInk.Slots(rect.Size.Y, stall);
                        var step = rect.Size.Y / slots;
                        for (var i = 0; i < slots; i++)
                        {
                            var y = rect.Position.Y + (i + 0.5f) * step;
                            RoadInk.Stroke(item, new Vector2(rect.Position.X, y), new Vector2(rect.End.X, y), LanePaint.Edge, paint);
                        }
                    }
                    else
                    {
                        for (var y = rect.Position.Y + paint * 0.5f; y < rect.End.Y; y += stall)
                            RoadInk.Stroke(item, new Vector2(rect.Position.X, y), new Vector2(rect.End.X, y), LanePaint.Edge, paint);
                    }
                }
                break;
            case LaneKind.Barrier:
                item.DrawRect(rect, LanePaint.Barrier);
                DrawEdgeBand(item, rect, true, RoadMark.Paint * pixelsPerMeter, LanePaint.BarrierEdge);
                DrawEdgeBand(item, rect, false, RoadMark.Paint * pixelsPerMeter, LanePaint.BarrierEdge);
                break;
            case LaneKind.Dirt:
                DrawDirt(item, rect, pixelsPerMeter);
                break;
            case LaneKind.Gravel:
                DrawGravel(item, rect, pixelsPerMeter, periodic);
                break;
            case LaneKind.Rail:
                item.DrawRect(rect, LanePaint.Ballast);
                DrawSleepers(item, rect, pixelsPerMeter, periodic);
                DrawRails(item, rect, pixelsPerMeter);
                break;
            default:
                item.DrawRect(rect, LanePaint.Asphalt);
                break;
        }

        if (lane.Kind == LaneKind.Tram || lane.Tram)
            DrawRails(item, rect, pixelsPerMeter);
    }

    private static void DrawEdgeBand(CanvasItem item, Rect2 rect, bool onLeft, float width, Color color)
    {
        width = Math.Min(width, rect.Size.X);
        var x = onLeft ? rect.Position.X + width * 0.5f : rect.End.X - width * 0.5f;
        RoadInk.Stroke(item, new Vector2(x, rect.Position.Y), new Vector2(x, rect.End.Y), color, width);
    }

    private static void DrawRails(CanvasItem item, Rect2 rect, float pixelsPerMeter)
    {
        var gap = RoadMark.Gauge * pixelsPerMeter;
        var rail = RoadMark.Rail * pixelsPerMeter;
        if (gap + rail > rect.Size.X)
            gap = Math.Max(0f, rect.Size.X - rail);
        var left = rect.GetCenter().X - gap * 0.5f;
        var right = rect.GetCenter().X + gap * 0.5f;
        RoadInk.Stroke(item, new Vector2(left, rect.Position.Y), new Vector2(left, rect.End.Y), LanePaint.Rail, rail);
        RoadInk.Stroke(item, new Vector2(right, rect.Position.Y), new Vector2(right, rect.End.Y), LanePaint.Rail, rail);
    }

    private static void DrawSleepers(CanvasItem item, Rect2 rect, float pixelsPerMeter, bool periodic)
    {
        var across = Math.Min(rect.Size.X, RoadMark.SleeperAcross * pixelsPerMeter);
        var along = RoadMark.SleeperAlong * pixelsPerMeter;
        var step = RoadMark.SleeperEvery * pixelsPerMeter;
        if (step <= along)
            return;
        var x = rect.GetCenter().X;
        if (periodic)
        {
            var slots = RoadInk.Slots(rect.Size.Y, step);
            var gap = rect.Size.Y / slots;
            for (var i = 0; i < slots; i++)
            {
                var y = rect.Position.Y + (i + 0.5f) * gap;
                RoadInk.Stroke(item, new Vector2(x - across * 0.5f, y), new Vector2(x + across * 0.5f, y), LanePaint.Sleeper, along);
            }

            return;
        }

        for (var y = rect.Position.Y + along * 0.5f; y < rect.End.Y; y += step)
            RoadInk.Stroke(item, new Vector2(x - across * 0.5f, y), new Vector2(x + across * 0.5f, y), LanePaint.Sleeper, along);
    }

    private static void DrawDirt(CanvasItem item, Rect2 rect, float pixelsPerMeter)
    {
        item.DrawRect(rect, LanePaint.Dirt);
        var rut = Math.Min(RoadMark.Rut * pixelsPerMeter, rect.Size.X * 0.3f);
        var track = RoadMark.RutTrack * pixelsPerMeter;
        if (rut <= 0.2f || track + rut > rect.Size.X)
            return;
        var center = rect.GetCenter().X;
        item.DrawRect(new Rect2(center - track * 0.5f - rut * 0.5f, rect.Position.Y, rut, rect.Size.Y), LanePaint.DirtRut);
        item.DrawRect(new Rect2(center + track * 0.5f - rut * 0.5f, rect.Position.Y, rut, rect.Size.Y), LanePaint.DirtRut);
    }

    public static void DrawTrees(CanvasItem item, Rect2 rect, float pixelsPerMeter, bool periodic)
    {
        var spacing = RoadMark.TreeEvery * pixelsPerMeter;
        if (spacing < 1f || rect.Size.Y < 1f)
            return;
        var canopy = RoadMark.TreeCanopy * 0.5f * pixelsPerMeter;
        var trunk = RoadMark.TreeTrunk * 0.5f * pixelsPerMeter;
        if (canopy < 0.6f)
            return;
        var x = rect.GetCenter().X;
        if (periodic)
        {
            var slots = RoadInk.Slots(rect.Size.Y, spacing);
            var step = rect.Size.Y / slots;
            for (var i = 0; i < slots; i++)
                DrawTree(item, new Vector2(x, rect.Position.Y + (i + 0.5f) * step), canopy, trunk);
            return;
        }

        for (var y = rect.Position.Y + spacing * 0.5f; y < rect.End.Y; y += spacing)
            DrawTree(item, new Vector2(x, y), canopy, trunk);
    }

    private static void DrawTree(CanvasItem item, Vector2 center, float canopy, float trunk)
    {
        item.DrawCircle(center, canopy, LanePaint.Canopy);
        item.DrawCircle(center, trunk, LanePaint.Trunk);
    }

    private static void DrawGravel(CanvasItem item, Rect2 rect, float pixelsPerMeter, bool periodic)
    {
        item.DrawRect(rect, LanePaint.Gravel);
        var step = RoadMark.StoneEvery * pixelsPerMeter;
        var stone = RoadMark.Stone * pixelsPerMeter;
        if (step <= stone)
            return;
        var columns = new[] { 0.22f, 0.40f, 0.58f, 0.78f };
        if (periodic)
        {
            var slots = RoadInk.Slots(rect.Size.Y, step);
            var gap = rect.Size.Y / slots;
            for (var i = 0; i < slots; i++)
            {
                var y = rect.Position.Y + (i + 0.5f) * gap;
                DrawStoneRow(item, rect, y, stone, columns, i);
            }

            return;
        }

        var row = 0;
        for (var y = rect.Position.Y + step * 0.5f; y < rect.End.Y; y += step)
            DrawStoneRow(item, rect, y, stone, columns, row++);
    }

    private static void DrawStoneRow(CanvasItem item, Rect2 rect, float y, float stone, float[] columns, int row)
    {
        for (var column = 0; column < columns.Length; column++)
        {
            var x = rect.Position.X + rect.Size.X * columns[column];
            var color = (column + row) % 2 == 0 ? LanePaint.GravelStone : LanePaint.GravelDark;
            RoadInk.Stroke(item, new Vector2(x - stone, y), new Vector2(x + stone, y), color, stone);
        }
    }

    private static void DrawShoulder(CanvasItem item, Rect2 rect, RoadLane lane, bool forward, float pixelsPerMeter)
    {
        var grass = rect.Size.X * lane.GrassMeters / lane.WidthMeters;
        var paved = rect.Size.X - grass;
        var line = Math.Min(RoadMark.Paint * pixelsPerMeter, rect.Size.X);
        var seam = rect.Position.X + (forward ? paved : grass);
        if (!forward)
        {
            item.DrawRect(new Rect2(rect.Position.X, rect.Position.Y, grass, rect.Size.Y), LanePaint.Grass);
            item.DrawRect(new Rect2(rect.Position.X + grass, rect.Position.Y, paved, rect.Size.Y), LanePaint.Asphalt);
        }
        else
        {
            item.DrawRect(new Rect2(rect.Position.X, rect.Position.Y, paved, rect.Size.Y), LanePaint.Asphalt);
            item.DrawRect(new Rect2(rect.Position.X + paved, rect.Position.Y, grass, rect.Size.Y), LanePaint.Grass);
        }

        RoadInk.Stroke(item, new Vector2(seam, rect.Position.Y), new Vector2(seam, rect.End.Y), LanePaint.Edge, line);
    }
}

public static class LaneMarks
{
    public static void Arrow(CanvasItem item, Vector2 center, bool forward, float length, float width)
    {
        var sign = forward ? -1f : 1f;
        var head = length * 0.42f;
        var half = width;
        var tip = center + new Vector2(0, sign * length * 0.5f);
        var tail = center + new Vector2(0, -sign * length * 0.5f);
        var neck = tip - new Vector2(0, sign * head);
        var color = new Color(0.95f, 0.96f, 0.97f, 0.95f);
        item.DrawLine(tail, neck, color, Math.Max(width * 0.45f, 0.5f), antialiased: true);
        item.DrawColoredPolygon(
            new[]
            {
                tip,
                neck + new Vector2(-half, 0),
                neck + new Vector2(half, 0),
            },
            color);
    }
}
