using Godot;

namespace Megablock;

public partial class WorldCanvas : Node2D
{
    private readonly Dictionary<string, MeshInstance2D> _meshes = new();
    private Camera2D _camera = null!;
    private Node2D _cityRoot = null!;
    private ViewLayer _backdrop = null!;
    private ViewLayer _plate = null!;
    private ViewLayer _guides = null!;
    private ViewLayer _roads = null!;
    private StampOverlay _overlay = null!;
    private (int X, int Y, int Tool, int RoadX, int RoadY, int BuildX, int BuildY, int MeasureX, int MeasureY, int TapeX, int TapeY) _ghostKey;
    private bool _ghostValid;
    private string _hover = "";
    private bool _painting;
    private bool _panning;
    private bool _hasMouse;
    private bool _initialized;
    private bool _framePending = true;
    private bool _autoFrame = true;
    private bool _coarse;
    private Vector2 _lastViewSize;
    private Vector2 _localMouse;
    private Vector2I _lastCell = new(-9999, -9999);
    private GridCell? _buildingStart;
    private bool _revertStationaryClick;
    private readonly MapRulerState _rulers = new();
    private bool _rulerDragging;
    private bool _rulerEditOpen;
    private bool _rulerHorizontal;
    private int _rulerStartOrigin;
    private int _rulerStartCell;
    private EditorMode _seenMode;
    private string _seenEditingId = "";

    public EditorSession Session { get; set; } = null!;
    public TemplateTextureCache Textures { get; set; } = null!;
    public RoadTextureCache RoadTextures { get; set; } = null!;
    public Control? Host { get; set; }
    public event Action<string>? HoverChanged;

    public void RedrawBlock()
    {
        _plate?.QueueRedraw();
        _guides?.QueueRedraw();
        _roads?.QueueRedraw();
        _overlay?.QueueRedraw();
    }

    public float CameraZoom => _camera == null ? 1f : _camera.Zoom.X;

    public Vector2 CameraPosition => _camera == null ? Vector2.Zero : _camera.Position;

    public Vector2 CameraViewSize => ViewSize();

    public override void _Ready()
    {
        if (Session == null || Textures == null || RoadTextures == null)
            throw new InvalidOperationException("WorldCanvas is missing its session.");

        TextureFilter = TextureFilterEnum.Nearest;
        _camera = new Camera2D
        {
            Name = "Camera",
            Enabled = true,
            AnchorMode = Camera2D.AnchorModeEnum.DragCenter,
        };
        AddChild(_camera);
        _camera.MakeCurrent();

        _backdrop = new ViewLayer { Name = "Backdrop", Host = this, Kind = ViewLayer.LayerKind.Backdrop };
        AddChild(_backdrop);

        _cityRoot = new Node2D { Name = "CityMeshes" };
        AddChild(_cityRoot);

        _plate = new ViewLayer { Name = "Plate", Host = this, Kind = ViewLayer.LayerKind.Plate };
        AddChild(_plate);

        _guides = new ViewLayer { Name = "Guides", Host = this, Kind = ViewLayer.LayerKind.Guides, ZIndex = 2 };
        AddChild(_guides);

        _roads = new ViewLayer
        {
            Name = "Roads",
            Host = this,
            Kind = ViewLayer.LayerKind.Roads,
            ZIndex = 3,
            TextureFilter = TextureFilterEnum.LinearWithMipmaps,
        };
        AddChild(_roads);

        _overlay = new StampOverlay { Name = "StampGhost", Canvas = this, ZIndex = 10 };
        _overlay.TextureFilter = TextureFilterEnum.Nearest;
        AddChild(_overlay);
        _rulers.Changed += () =>
        {
            _guides.QueueRedraw();
            _backdrop.QueueRedraw();
        };
    }

    public override void _Process(double delta)
    {
        if (Host == null)
            return;

        var local = Host.GetLocalMousePosition();
        var size = Host.Size;
        if (size.X > 10 && size.Y > 10 && (_framePending || (_autoFrame && size != _lastViewSize)))
        {
            _framePending = false;
            FrameCurrent(size);
        }
        _lastViewSize = size;

        var inside = local.X >= 0 && local.Y >= 0 && local.X < size.X && local.Y < size.Y;

        PanWithKeys(delta);
        if (inside)
        {
            _hasMouse = true;
            _localMouse = local;
            UpdateHover(local);
        }
        else if (_hasMouse)
        {
            _hasMouse = false;
            SetHover("—");
        }

        if (_rulerDragging && !Input.IsMouseButtonPressed(MouseButton.Left))
            EndRulerDrag();
        else if (_rulerDragging)
            SlideRuler();

        RefreshGhost();

        UpdateLod();
    }

    public void Apply(SessionNotice notice)
    {
        var editingId = Session.Editing?.Id ?? "";
        var contextChanged = !_initialized || _seenMode != Session.Mode || _seenEditingId != editingId;
        _initialized = true;
        _seenMode = Session.Mode;
        _seenEditingId = editingId;
        if (contextChanged)
        {
            _autoFrame = true;
            _framePending = true;
        }
        if (contextChanged || Session.Tool is not (PaintTool.Building or PaintTool.Empty))
            _buildingStart = null;
        if (notice.RebuildCity || contextChanged)
            RebuildMeshes();
        var block = Session.Mode == EditorMode.Block;
        _backdrop.Visible = !block;
        _cityRoot.Visible = !block;
        _plate.Visible = block;
        _guides.Visible = block && Session.Editing != null;
        _roads.Visible = block && Session.Editing != null;
        _plate.QueueRedraw();
        _roads.QueueRedraw();
        RefreshZoomLayers();
        _ghostValid = false;
        _overlay.QueueRedraw();
    }

    public void HandleGuiInput(InputEvent @event)
    {
        if (Host != null)
            _localMouse = Host.GetLocalMousePosition();

        if (@event is not InputEventMouseButton button)
            return;

        if (button.ButtonIndex == MouseButton.WheelUp && button.Pressed)
        {
            if (TryRuler(_localMouse, out var rulerHorizontal))
                AdjustRulerSpacing(rulerHorizontal, -1);
            else
                ZoomBy(1.1f);
            return;
        }

        if (button.ButtonIndex == MouseButton.WheelDown && button.Pressed)
        {
            if (TryRuler(_localMouse, out var rulerHorizontal))
                AdjustRulerSpacing(rulerHorizontal, 1);
            else
                ZoomBy(1f / 1.1f);
            return;
        }

        if (button.ButtonIndex == MouseButton.Middle)
            return;

        if (button.ButtonIndex == MouseButton.Left)
        {
            if (button.Pressed)
            {
                if (TryRuler(_localMouse, out var horizontal))
                {
                    BeginRulerDrag(horizontal, _localMouse);
                    return;
                }

                if (button.DoubleClick && Session.Tool == PaintTool.Empty)
                {
                    HandleDoubleClick(Host != null ? Host.GetLocalMousePosition() : _localMouse);
                    return;
                }

                _painting = true;
                _lastCell = new Vector2I(-9999, -9999);
                if (Host != null)
                    ApplyPrimary(Host.GetLocalMousePosition());
            }
            else
            {
                EndRulerDrag();
                ReleasePaint();
            }

            return;
        }

        if (button.ButtonIndex == MouseButton.Right && button.Pressed)
        {
            if (Session.HasRoadOrigin || Session.HasSurveyOrigin)
            {
                Session.CancelRoad();
                return;
            }

            CancelBuildingArea();
            _painting = false;
            Session.UseMeasure();
        }
    }

    public bool IsPlacingZone => _buildingStart.HasValue;

    public bool IsPanning => _panning;

    public bool ContainsScreenPoint(Vector2 screenPoint) =>
        Host != null && Host.GetGlobalRect().HasPoint(screenPoint);

    public void SetPanning(bool panning)
    {
        _panning = panning;
        if (panning)
            _autoFrame = false;
    }

    public void PanBy(Vector2 screenDelta)
    {
        if (screenDelta == Vector2.Zero)
            return;
        _autoFrame = false;
        _camera.Position -= screenDelta / _camera.Zoom;
        ClampCamera();
    }

    public void CancelBuildingArea()
    {
        if (_buildingStart == null)
            return;
        _buildingStart = null;
        _painting = false;
        _overlay.QueueRedraw();
    }

    public void ReleaseButton(MouseButton button)
    {
        if (button == MouseButton.Left)
            ReleasePaint();
        else if (button == MouseButton.Right)
            _painting = false;
        else if (button == MouseButton.Middle)
            _panning = false;
    }

    private void DrawBackdrop(CanvasItem item)
    {
        var pixels = ViewScale.CellPixels;
        item.DrawRect(new Rect2(0, 0, Session.City.Width * pixels, Session.City.Height * pixels), ToColor(CellPalette.Background), true);
        DrawGrid(item, Session.City.Width, Session.City.Height, 16);
        MapRulerState.Draw(item, _rulers, Session.City.Width, Session.City.Height);
    }

    private void DrawPlate(CanvasItem item)
    {
        if (Session.Editing == null)
        {
            item.DrawString(ThemeDB.FallbackFont, new Vector2(24, 48), "Create a block to start.", HorizontalAlignment.Left, -1, 20, Colors.White);
            return;
        }

        DrawBlock(item, Session.Editing);
    }

    /// <summary>
    /// Lines whose width is kept constant on screen. Zoom redraws only this layer.
    /// </summary>
    private void DrawGuides(CanvasItem item)
    {
        var template = Session.Editing;
        if (template == null)
            return;
        DrawSymmetryLines(item, template);
        DrawGrid(item, template.Width, template.Height, 1);
        if (Session.IsRoadTool || Session.Tool == PaintTool.Empty || Session.Tool == PaintTool.Measure || Session.Tool == PaintTool.Survey)
            DrawMargin(item, template);
        MapRulerState.Draw(item, template.RulerSpacing, template.RulerSpacingY, template.RulerOriginX, template.RulerOriginY, template.Width, template.Height);
    }

    /// <summary>
    /// Road ribbons keep a constant size in the world, so the camera scales them and zoom does not redraw them.
    /// </summary>
    private void DrawRoadLayer(CanvasItem item)
    {
        var template = Session.Editing;
        if (template == null)
            return;
        DrawRoads(item, template.Roads, ToColor(CellPalette.Road));
        DrawJunctionMarks(item, template, ViewScale.CellPixels);
        DrawBorderLinks(item, template, ViewScale.CellPixels);
    }

    private void RefreshZoomLayers()
    {
        if (Session.Mode == EditorMode.City)
            _backdrop.QueueRedraw();
        else
            _guides.QueueRedraw();
    }

    public void DrawGhost(Node2D overlay)
    {
        if (_hasMouse && Session.Editing != null && Session.Tool is PaintTool.Building or PaintTool.Empty)
        {
            var point = WorldPoint(_localMouse);
            if (Session.Tool == PaintTool.Empty)
            {
                var marked = new Color(0.86f, 0.32f, 0.28f, 0.72f);
                foreach (var line in Session.PreviewEraseRoad(point.X, point.Y))
                {
                    DrawPolygonOn(overlay, RoadGeometry.Corners(line), marked);
                    var radius = line.HalfWidthCells * ViewScale.CellPixels;
                    overlay.DrawCircle(new Vector2(line.X0, line.Y0) * ViewScale.CellPixels, radius, marked);
                    overlay.DrawCircle(new Vector2(line.X1, line.Y1) * ViewScale.CellPixels, radius, marked);
                }

                var surveyWidth = 3f / Math.Max(_camera.Zoom.X, 0.001f);
                foreach (var line in Session.PreviewEraseSurvey(point.X, point.Y))
                {
                    overlay.DrawLine(
                        new Vector2(line.X0, line.Y0) * ViewScale.CellPixels,
                        new Vector2(line.X1, line.Y1) * ViewScale.CellPixels,
                        marked,
                        surveyWidth);
                }
            }

            var face = Session.PreviewZone(point.X, point.Y);
            if (face != null)
            {
                var erasing = Session.Tool == PaintTool.Empty;
                var zone = ToColor(CellPalette.For(Cell.Building(1, Session.BuildingUse)));
                var fill = erasing ? new Color(0.86f, 0.32f, 0.28f, 0.28f) : new Color(zone.R, zone.G, zone.B, 0.38f);
                DrawTriangles(overlay, face.Triangles, fill);
            }
        }

        if (_hasMouse && _buildingStart is { } start && Session.Editing is { } editing)
        {
            var end = BuildingEnd(_localMouse, editing);
            var erasing = Session.Tool == PaintTool.Empty;
            var zone = ToColor(CellPalette.For(Cell.Building(1, Session.BuildingUse)));
            var fill = erasing ? new Color(0.86f, 0.32f, 0.28f, 0.28f) : new Color(zone.R, zone.G, zone.B, 0.38f);
            var edge = erasing ? new Color(0.92f, 0.45f, 0.40f, 0.9f) : new Color(zone.R, zone.G, zone.B, 0.9f);
            var quads = Session.PreviewZoneQuads(start, end);
            if (quads.Count > 0)
            {
                foreach (var quad in quads)
                {
                    DrawPolygonOn(overlay, quad, fill);
                    DrawPolygonOn(overlay, quad, edge, filled: false);
                }
            }
            else
            {
                foreach (var cell in Session.PreviewBuildingArea(start, end))
                {
                    var rect = CellRect(cell.X, cell.Y);
                    overlay.DrawRect(rect, fill, true);
                    overlay.DrawRect(rect, edge, false, 1f);
                }
            }

            if (erasing)
            {
                foreach (var line in Session.PreviewEraseRoads(start, end))
                    DrawPolygonOn(overlay, RoadGeometry.Corners(line), edge);
            }
        }

        if (_hasMouse && Session.HasSurveyOrigin && Session.Editing != null)
        {
            var aim = RoadAim(_localMouse);
            var color = new Color(0.95f, 0.62f, 0.28f, 0.9f);
            var width = 2f / Math.Max(_camera.Zoom.X, 0.001f);
            foreach (var line in Session.PreviewSurvey(aim.X, aim.Y))
            {
                if (!SurveyGeometry.TryVisible(line, Session.Editing.Roads, out var x0, out var y0, out var x1, out var y1))
                    continue;
                overlay.DrawLine(
                    new Vector2(x0, y0) * ViewScale.CellPixels,
                    new Vector2(x1, y1) * ViewScale.CellPixels,
                    color,
                    width);
            }
        }

        if (_hasMouse && Session.HasRoadOrigin && Session.Editing != null)
        {
            var aim = RoadAim(_localMouse);
            var preview = Session.PreviewRoad(aim.X, aim.Y).ToArray();
            var joined = new List<RoadLine>(Session.Editing.Roads);
            joined.AddRange(preview);
            DrawRoads(overlay, preview, ToColor(CellPalette.Road), 0.55f, joined);
        }

        DrawMeasure(overlay);

        if (!_hasMouse || Session.Tool != PaintTool.Stamp || Session.StampTemplateId == null)
            return;
        var stamp = Session.Library.Find(Session.StampTemplateId);
        if (stamp == null || !TryCell(_localMouse, out var x, out var y))
            return;

        var legal = Session.Mode == EditorMode.City
            ? StampRules.CanPlaceIntoCity(Session.City, Session.Library, stamp.Id, x, y, out _)
            : Session.Editing != null && StampRules.CanPlaceIntoTemplate(Session.Editing, Session.Library, stamp.Id, x, y, Session.Mirror, out _);
        var texture = Textures.Get(stamp, Session.Library, ViewScale.FinePixelsPerCell);
        var tint = legal ? new Color(1, 1, 1, 0.55f) : new Color(1f, 0.4f, 0.35f, 0.55f);
        var copies = Session.Mode == EditorMode.Block && Session.Editing is { } host && host.Width == host.Height && legal
            ? BlockSymmetry.StampCopies(x, y, stamp.Width, stamp.Height, host.Width, Session.Mirror)
            : new List<StampCopy> { new(x, y, stamp.Width, stamp.Height, 0) };
        foreach (var copy in copies)
            DrawStamp(overlay, texture, copy.X, copy.Y, stamp.Width, stamp.Height, copy.Symmetry, tint);
    }

    private void DrawBlock(CanvasItem item, BlockTemplate template)
    {
        var pixels = ViewScale.CellPixels;
        item.DrawRect(new Rect2(0, 0, template.Width * pixels, template.Height * pixels), ToColor(CellPalette.Empty), true);
        var zoning = ToColor(CellPalette.Zoning);
        zoning.A = 0.16f;
        foreach (var face in template.ZoneLayout.Faces)
            DrawTriangles(item, face.Triangles, zoning);
        foreach (var filled in template.FilledZones())
            DrawTriangles(item, filled.Face.Triangles, ToColor(CellPalette.For(Cell.Building(filled.Floors, filled.Use))));
        foreach (var (cell, polygon) in RoadGeometry.Pieces(template))
            DrawPolygonOn(item, polygon, ToColor(CellPalette.For(cell)));

        var survey = new Color(0.95f, 0.62f, 0.28f, 0.95f);
        var surveyWidth = ScreenLineWidth(2f);
        foreach (var line in template.Surveys)
        {
            if (!SurveyGeometry.TryVisible(line, template.Roads, out var x0, out var y0, out var x1, out var y1))
                continue;
            item.DrawLine(new Vector2(x0, y0) * pixels, new Vector2(x1, y1) * pixels, survey, surveyWidth);
        }

        foreach (var child in template.Children)
        {
            var stamped = Session.Library.Find(child.TemplateId);
            if (stamped == null)
                continue;
            var texture = Textures.Get(stamped, Session.Library, ViewScale.FinePixelsPerCell);
            DrawStamp(item, texture, child.X, child.Y, stamped.Width, stamped.Height, child.Symmetry, Colors.White);
            var (width, height) = BlockSymmetry.OrientedSize(stamped.Width, stamped.Height, child.Symmetry);
            item.DrawRect(new Rect2(child.X * pixels, child.Y * pixels, width * pixels, height * pixels), new Color(1, 1, 1, 0.4f), false, 2);
        }

    }

    private void DrawMargin(CanvasItem item, BlockTemplate template)
    {
        var outline = ToColor(CellPalette.Grid);
        var width = ScreenLineWidth(1f);
        for (var x = 0; x < template.Width; x++)
        {
            item.DrawRect(CellRect(x, -1), outline, false, width);
            item.DrawRect(CellRect(x, template.Height), outline, false, width);
        }

        for (var y = 0; y < template.Height; y++)
        {
            item.DrawRect(CellRect(-1, y), outline, false, width);
            item.DrawRect(CellRect(template.Width, y), outline, false, width);
        }
    }

    private static void DrawTriangles(CanvasItem item, (float X, float Y)[][] triangles, Color color)
    {
        foreach (var triangle in triangles)
            DrawPolygonOn(item, triangle, color);
    }

    private Vector2 WorldPoint(Vector2 local)
    {
        var world = ScreenToWorld(local, _camera.Zoom.X) / ViewScale.CellPixels;
        return world;
    }

    private void DrawRoads(CanvasItem item, IReadOnlyList<RoadLine> roads, Color color, float alpha = 1f, IReadOnlyList<RoadLine>? joined = null)
    {
        var flat = color;
        flat.A *= alpha;
        var tint = new Color(1f, 1f, 1f, flat.A);
        var filter = item.TextureFilter;
        item.TextureFilter = CanvasItem.TextureFilterEnum.LinearWithMipmaps;
        foreach (var joint in RoadGeometry.Joints(roads, joined))
        {
            RoadLine? widest = null;
            foreach (var road in roads)
            {
                if (!RoadPattern.OnCenterline(road, (int)MathF.Round(joint.X), (int)MathF.Round(joint.Y)))
                    continue;
                if (widest == null || road.HalfWidthCells > widest.Value.HalfWidthCells)
                    widest = road;
            }

            if (widest is { } source && RoadTextures.Texture(source.DesignId) is { } texture)
                DrawCap(item, source, joint.X, joint.Y, joint.RadiusCells, texture, tint);
            else
                item.DrawCircle(new Vector2(joint.X, joint.Y) * ViewScale.CellPixels, joint.RadiusCells * ViewScale.CellPixels, flat);
        }

        foreach (var line in roads)
        {
            if (RoadTextures.Texture(line.DesignId) is { } texture)
                DrawRibbon(item, line, texture, tint);
            else
                DrawPolygonOn(item, RoadGeometry.Corners(line), flat);
        }

        item.TextureFilter = filter;
    }

    private static void DrawRibbon(CanvasItem item, RoadLine line, Texture2D texture, Color tint)
    {
        if (!RoadPattern.TryAxes(line, out var length, out var ax, out var ay, out var px, out var py))
            return;
        var half = line.HalfWidthCells;
        var pixels = ViewScale.CellPixels;
        var periodCells = texture.GetHeight() / RoadPattern.PixelsPerMeter / SimConstants.CellSizeMeters;
        if (periodCells < 1e-3f)
            periodCells = length;
        var count = Math.Max(1, (int)Math.Ceiling(length / periodCells - 1e-4f));
        for (var i = 0; i < count; i++)
        {
            var a0 = Math.Min(i * periodCells, length);
            var a1 = Math.Min((i + 1f) * periodCells, length);
            if (a1 - a0 < 1e-4f)
                continue;
            var v1 = (a1 - a0) / periodCells;
            Vector2 At(float along, float side) => new(
                (line.X0 + ax * along + px * side) * pixels,
                (line.Y0 + ay * along + py * side) * pixels);
            var points = new[] { At(a0, half), At(a1, half), At(a1, -half), At(a0, -half) };
            var uvs = new[] { new Vector2(0f, 0f), new Vector2(0f, v1), new Vector2(1f, v1), new Vector2(1f, 0f) };
            var colors = new[] { tint, tint, tint, tint };
            item.DrawPolygon(points, colors, uvs, texture);
        }
    }

    private static void DrawCap(CanvasItem item, RoadLine line, float cx, float cy, float radiusCells, Texture2D texture, Color tint)
    {
        if (!RoadPattern.TryAxes(line, out var length, out var ax, out var ay, out var px, out var py))
            return;
        const int steps = 20;
        var points = new Vector2[steps + 1];
        var uvs = new Vector2[steps + 1];
        var colors = new Color[steps + 1];
        var pixels = ViewScale.CellPixels;
        var period = texture.GetHeight() / RoadPattern.PixelsPerMeter;
        if (period < 1e-3f)
            period = 1f;
        RoadPattern.Map(line, cx, cy, period, length, ax, ay, px, py, out _, out var along);
        var v = along - MathF.Floor(along);
        void Put(int index, float x, float y)
        {
            points[index] = new Vector2(x, y) * pixels;
            RoadPattern.Map(line, x, y, period, length, ax, ay, px, py, out var u, out _);
            uvs[index] = new Vector2(Mathf.Clamp(u, 0f, 1f), v);
            colors[index] = tint;
        }

        Put(0, cx, cy);
        for (var i = 0; i < steps; i++)
        {
            var angle = i / (float)(steps - 1) * Mathf.Tau;
            Put(i + 1, cx + MathF.Cos(angle) * radiusCells, cy + MathF.Sin(angle) * radiusCells);
        }

        item.DrawPolygon(points, colors, uvs, texture);
    }

    private static void DrawPolygonOn(CanvasItem item, (float X, float Y)[] polygon, Color color, bool filled = true)
    {
        if (polygon.Length < 3)
            return;
        var points = new Vector2[polygon.Length];
        for (var i = 0; i < polygon.Length; i++)
            points[i] = new Vector2(polygon[i].X * ViewScale.CellPixels, polygon[i].Y * ViewScale.CellPixels);
        if (!filled)
        {
            var loop = new Vector2[polygon.Length + 1];
            for (var i = 0; i < polygon.Length; i++)
                loop[i] = points[i];
            loop[^1] = points[0];
            item.DrawPolyline(loop, color, 1f);
            return;
        }

        var colors = new Color[polygon.Length];
        for (var i = 0; i < colors.Length; i++)
            colors[i] = color;
        item.DrawPolygon(points, colors);
    }

    private void DrawJunctionMarks(CanvasItem item, BlockTemplate template, float size)
    {
        if (size < 4)
            return;
        var inner = Mathf.Max(2f, size * 0.35f);
        var color = ToColor(CellPalette.Intersection);
        foreach (var (x, y) in RoadGeometry.Junctions(template.Roads))
        {
            var origin = new Vector2(x * size - inner / 2f, y * size - inner / 2f);
            item.DrawRect(new Rect2(origin, new Vector2(inner, inner)), color, true);
        }
    }

    private void DrawBorderLinks(CanvasItem item, BlockTemplate template, float size)
    {
        var radius = Mathf.Max(3f, size * 0.32f);
        var color = ToColor(CellPalette.BorderLink);
        foreach (var (x, y) in RoadGeometry.BorderConnections(template.Roads, template.Width, template.Height))
            item.DrawCircle(new Vector2(x, y) * size, radius, color);
    }

    private void DrawGrid(CanvasItem item, int cellsWide, int cellsHigh, int step)
    {
        var pixels = ViewScale.CellPixels;
        var color = ToColor(CellPalette.Grid);
        var width = ScreenLineWidth(1f);
        for (var x = 0; x <= cellsWide; x += step)
            item.DrawLine(new Vector2(x * pixels, 0), new Vector2(x * pixels, cellsHigh * pixels), color, width);
        for (var y = 0; y <= cellsHigh; y += step)
            item.DrawLine(new Vector2(0, y * pixels), new Vector2(cellsWide * pixels, y * pixels), color, width);
    }

    private float ScreenLineWidth(float screenPixels) =>
        Mathf.Min(screenPixels / _camera.Zoom.X, 2f);

    private void RebuildMeshes()
    {
        Textures.Trim(Session.Library);
        foreach (var node in _meshes.Values)
        {
            _cityRoot.RemoveChild(node);
            node.Free();
        }

        _meshes.Clear();
        foreach (var group in Session.City.Placements.GroupBy(placement => placement.TemplateId))
        {
            var template = Session.Library.Find(group.Key);
            if (template == null)
                continue;
            var placements = group.ToList();
            if (placements.Count == 0)
                continue;

            var instance = new MeshInstance2D
            {
                Name = template.Id,
                Mesh = CityMeshBuilder.Build(placements, template.Width, template.Height, ViewScale.CellPixels),
                TextureFilter = TextureFilterEnum.Nearest,
            };
            _cityRoot.AddChild(instance);
            _meshes[template.Id] = instance;
        }

        ApplyTextures();
    }

    private void ApplyTextures()
    {
        var pixelsPerCell = _coarse ? ViewScale.CoarsePixelsPerCell : ViewScale.FinePixelsPerCell;
        foreach (var pair in _meshes)
        {
            var template = Session.Library.Find(pair.Key);
            if (template == null)
                continue;
            pair.Value.Texture = Textures.Get(template, Session.Library, pixelsPerCell);
        }
    }

    private void UpdateLod()
    {
        if (Session.Mode != EditorMode.City)
            return;
        var coarse = _camera.Zoom.X < ViewScale.CoarseZoomThreshold;
        if (coarse == _coarse)
            return;
        _coarse = coarse;
        ApplyTextures();
    }

    private void FrameCurrent(Vector2 view)
    {
        if (!TryHostSize(out var cellsWide, out var cellsHigh))
            return;

        var world = new Vector2(cellsWide, cellsHigh) * ViewScale.CellPixels;
        _camera.Position = world * 0.5f;
        var outside = (MapRulerState.OffsetCells + MapRulerState.ThicknessCells) * 2f * ViewScale.CellPixels;
        var framed = world + Vector2.One * outside;
        var zoomX = view.X / (framed.X * 1.12f);
        var zoomY = view.Y / (framed.Y * 1.12f);
        var zoom = Mathf.Clamp(Mathf.Min(zoomX, zoomY), ViewScale.MinZoom, ViewScale.MaxZoom);
        _camera.Zoom = new Vector2(zoom, zoom);
        RefreshZoomLayers();
    }

    private void ZoomBy(float factor)
    {
        var oldZoom = _camera.Zoom.X;
        var newZoom = Mathf.Clamp(oldZoom * factor, ViewScale.MinZoom, ViewScale.MaxZoom);
        if (Mathf.IsEqualApprox(oldZoom, newZoom))
            return;

        _autoFrame = false;
        var before = ScreenToWorld(_localMouse, oldZoom);
        _camera.Zoom = new Vector2(newZoom, newZoom);
        var after = ScreenToWorld(_localMouse, newZoom);
        _camera.Position += before - after;
        ClampCamera();
        RefreshZoomLayers();
    }

    private Vector2 ScreenToWorld(Vector2 localPixel, float zoom)
    {
        var size = ViewSize();
        return _camera.Position + (localPixel - size * 0.5f) / zoom;
    }

    private Vector2 ViewSize()
    {
        if (Host != null && Host.Size.X > 10)
            return Host.Size;
        var size = GetViewportRect().Size;
        return size.X > 10 ? size : new Vector2(1100, 800);
    }

    private void DrawMeasure(Node2D overlay)
    {
        if (Session.Tool != PaintTool.Measure)
            return;

        MeasureSegment? shown = Session.MeasureLine;
        if (_hasMouse && TryMeasureVertex(_localMouse, out var mouseX, out var mouseY)
            && Session.TryPreviewMeasure(mouseX, mouseY, out var preview))
            shown = preview;
        if (shown is not { } segment)
            return;

        var color = new Color(0.96f, 0.86f, 0.42f, 0.95f);
        var start = new Vector2(segment.X0, segment.Y0) * ViewScale.CellPixels;
        var end = new Vector2(segment.X1, segment.Y1) * ViewScale.CellPixels;
        var width = 1.75f / Math.Max(_camera.Zoom.X, 0.001f);
        overlay.DrawLine(start, end, color, width);
        var mark = 4f / Math.Max(_camera.Zoom.X, 0.001f);
        overlay.DrawCircle(start, mark, color);
        overlay.DrawCircle(end, mark, color);

        var zoom = Math.Max(_camera.Zoom.X, 0.001f);
        var fontSize = (int)Mathf.Clamp(15f / zoom, 8f, 48f);
        var box = 96f / zoom;
        var origin = (start + end) * 0.5f + new Vector2(-box * 0.5f, -8f / zoom);
        overlay.DrawString(ThemeDB.FallbackFont, origin, segment.Label, HorizontalAlignment.Center, box, fontSize, color);
    }

    private bool TryMeasureVertex(Vector2 local, out int x, out int y)
    {
        (x, y) = WorldVertex(local);
        if (Session.Mode == EditorMode.City)
            return x >= 0 && y >= 0 && x <= Session.City.Width && y <= Session.City.Height;
        return Session.Editing != null && RoadGeometry.OnVertex(x, y, Session.Editing.Width, Session.Editing.Height);
    }

    private void ApplyPrimary(Vector2 local)
    {
        if (Session.Tool == PaintTool.Measure)
        {
            if (TryMeasureVertex(local, out var measureX, out var measureY))
                Session.TryMeasureClick(measureX, measureY);
            return;
        }

        if (Session.IsRoadTool)
        {
            if (Session.HasRoadOrigin)
            {
                var aim = RoadAim(local);
                Session.TryRoadClick(aim.X, aim.Y);
            }
            else if (TryRoadStart(local, out var startX, out var startY))
            {
                Session.TryRoadClick(startX, startY);
            }

            return;
        }

        if (Session.Tool == PaintTool.Survey)
        {
            if (Session.HasSurveyOrigin)
            {
                var aim = RoadAim(local);
                Session.TrySurveyClick(aim.X, aim.Y);
            }
            else if (TrySurveyStart(local, out var startX, out var startY))
            {
                Session.TrySurveyClick(startX, startY);
            }

            return;
        }

        if (Session.Tool == PaintTool.Building)
        {
            var point = WorldPoint(local);
            Session.TryFillZone(point.X, point.Y);
            return;
        }

        if (Session.Tool == PaintTool.Empty)
        {
            var point = WorldPoint(local);
            if (!Session.TryErasePoint(point.X, point.Y) && TryCell(local, out var eraseX, out var eraseY, allowMargin: true))
                Session.TryErase(eraseX, eraseY);
            return;
        }

        if (!TryCell(local, out var x, out var y))
            return;

        if (Session.Tool != PaintTool.Stamp && _lastCell.X == x && _lastCell.Y == y)
            return;
        _lastCell = new Vector2I(x, y);
        if (Session.Tool == PaintTool.Stamp)
            Session.TryStamp(x, y);
        else
            Session.TryPaint(x, y);
    }

    private void UpdateHover(Vector2 local)
    {
        if (TryRuler(local, out _))
        {
            SetHover("Ruler — scroll changes the gap, drag slides the marks by one cell");
            return;
        }

        if (!TryCell(local, out var x, out var y, allowMargin: true))
        {
            SetHover("—");
            return;
        }

        var template = Session.Mode == EditorMode.Block ? Session.Editing : null;
        if (template?.InMargin(x, y) == true)
        {
            SetHover(template.HasEntry(x, y) ? "Entry point" : "Block margin");
            return;
        }

        SetHover($"{x}, {y}");
    }

    private void SetHover(string text)
    {
        if (text == _hover)
            return;
        _hover = text;
        HoverChanged?.Invoke(text);
    }

    private void RefreshGhost()
    {
        var cell = !_hasMouse
            ? new GridCell(int.MinValue, int.MinValue)
            : Session.IsRoadTool || Session.Tool == PaintTool.Measure || Session.Tool == PaintTool.Survey
                ? WorldVertex(_localMouse)
                : WorldCell(_localMouse);
        var tape = Session.MeasureLine;
        var originX = Session.Tool == PaintTool.Survey ? Session.SurveyOriginX : Session.RoadOriginX;
        var originY = Session.Tool == PaintTool.Survey ? Session.SurveyOriginY : Session.RoadOriginY;
        var key = (
            cell.X,
            cell.Y,
            (int)Session.Tool,
            originX ?? int.MinValue,
            originY ?? int.MinValue,
            _buildingStart?.X ?? int.MinValue,
            _buildingStart?.Y ?? int.MinValue,
            Session.MeasureOriginX ?? int.MinValue,
            Session.MeasureOriginY ?? int.MinValue,
            tape?.X1 ?? int.MinValue,
            tape?.Y1 ?? int.MinValue);
        if (_ghostValid && key == _ghostKey)
            return;
        _ghostValid = true;
        _ghostKey = key;
        _overlay.QueueRedraw();
    }

    private bool TryCell(Vector2 local, out int x, out int y, bool allowMargin = false)
    {
        if (!TryHostSize(out var hostWidth, out var hostHeight))
        {
            x = 0;
            y = 0;
            return false;
        }

        (x, y) = WorldCell(local);
        return (x >= 0 && y >= 0 && x < hostWidth && y < hostHeight)
            || (allowMargin && Session.Mode == EditorMode.Block && Session.Editing!.InMargin(x, y));
    }

    private GridCell WorldCell(Vector2 local)
    {
        var world = ScreenToWorld(local, _camera.Zoom.X) / ViewScale.CellPixels;
        return new GridCell(Mathf.FloorToInt(world.X), Mathf.FloorToInt(world.Y));
    }

    private GridCell WorldVertex(Vector2 local)
    {
        var world = ScreenToWorld(local, _camera.Zoom.X) / ViewScale.CellPixels;
        return new GridCell(Mathf.RoundToInt(world.X), Mathf.RoundToInt(world.Y));
    }

    private GridCell RoadAim(Vector2 local)
    {
        if (Session.Editing != null && _camera != null)
        {
            var world = ScreenToWorld(local, _camera.Zoom.X) / ViewScale.CellPixels;
            if (RoadGeometry.TrySnapToCenterline(Session.Editing.Roads, world.X, world.Y, out var x, out var y))
                return new GridCell(x, y);
        }

        return WorldVertex(local);
    }

    private bool TrySurveyStart(Vector2 local, out int x, out int y)
    {
        x = 0;
        y = 0;
        if (Session.Editing == null || _camera == null)
            return false;

        var world = ScreenToWorld(local, _camera.Zoom.X) / ViewScale.CellPixels;
        if (RoadGeometry.TrySnapToCenterline(Session.Editing.Roads, world.X, world.Y, out x, out y))
            return true;
        if (SurveyGeometry.TrySnapToLine(Session.Editing.Surveys, world.X, world.Y, out x, out y))
            return true;

        (x, y) = WorldVertex(local);
        return RoadGeometry.OnVertex(x, y, Session.Editing.Width, Session.Editing.Height);
    }

    private bool TryRoadStart(Vector2 local, out int x, out int y)
    {
        x = 0;
        y = 0;
        if (Session.Editing == null || _camera == null)
            return false;

        var world = ScreenToWorld(local, _camera.Zoom.X) / ViewScale.CellPixels;
        if (RoadGeometry.TrySnapToCenterline(Session.Editing.Roads, world.X, world.Y, out x, out y))
            return true;
        if (RoadGeometry.TryNearestBorder(world.X, world.Y, Session.Editing.Width, Session.Editing.Height, out x, out y))
            return true;

        (x, y) = WorldVertex(local);
        return RoadGeometry.OnVertex(x, y, Session.Editing.Width, Session.Editing.Height);
    }

    private bool TryVertex(Vector2 local, out int x, out int y)
    {
        if (Session.Editing == null)
        {
            x = 0;
            y = 0;
            return false;
        }

        (x, y) = WorldVertex(local);
        return RoadGeometry.OnVertex(x, y, Session.Editing.Width, Session.Editing.Height);
    }

    private GridCell BuildingEnd(Vector2 local, BlockTemplate block)
    {
        var (x, y) = WorldCell(local);
        return new GridCell(Math.Clamp(x, 0, block.Width - 1), Math.Clamp(y, 0, block.Height - 1));
    }

    private void DrawSymmetryLines(CanvasItem item, BlockTemplate template)
    {
        if (!TrySymmetryRing(template, Session.Mirror, out var center, out var ring))
            return;
        var line = new Color(0.78f, 0.84f, 0.8f, 0.85f);
        var width = ScreenLineWidth(1.5f);
        foreach (var point in ring)
            item.DrawLine(center, point, line, width);
    }

    private static bool TrySymmetryRing(BlockTemplate template, MirrorMode mirror, out Vector2 center, out Vector2[] ring)
    {
        center = Vector2.Zero;
        ring = Array.Empty<Vector2>();
        if (!BlockSymmetry.Applies(template))
            return false;
        var size = template.Width * ViewScale.CellPixels;
        center = new Vector2(size, size) * 0.5f;
        ring = mirror == MirrorMode.Four
            ? new[]
            {
                new Vector2(0, center.Y),
                new Vector2(center.X, 0),
                new Vector2(size, center.Y),
                new Vector2(center.X, size),
            }
            : new[]
            {
                new Vector2(0, center.Y),
                new Vector2(0, 0),
                new Vector2(center.X, 0),
                new Vector2(size, 0),
                new Vector2(size, center.Y),
                new Vector2(size, size),
                new Vector2(center.X, size),
                new Vector2(0, size),
            };
        return true;
    }

    private static void DrawStamp(CanvasItem item, Texture2D texture, int cellX, int cellY, int cellsWide, int cellsHigh, int symmetry, Color tint)
    {
        var pixels = ViewScale.CellPixels;
        item.DrawSetTransformMatrix(StampTransform(symmetry, cellsWide * pixels, cellsHigh * pixels, cellX * pixels, cellY * pixels));
        item.DrawTextureRect(texture, new Rect2(0, 0, cellsWide * pixels, cellsHigh * pixels), false, tint);
        item.DrawSetTransformMatrix(Transform2D.Identity);
    }

    private static Transform2D StampTransform(int symmetry, float width, float height, float destX, float destY) => symmetry switch
    {
        1 => new Transform2D(new Vector2(-1, 0), new Vector2(0, 1), new Vector2(destX + width, destY)),
        2 => new Transform2D(new Vector2(1, 0), new Vector2(0, -1), new Vector2(destX, destY + height)),
        3 => new Transform2D(new Vector2(-1, 0), new Vector2(0, -1), new Vector2(destX + width, destY + height)),
        4 => new Transform2D(new Vector2(0, 1), new Vector2(-1, 0), new Vector2(destX + height, destY)),
        5 => new Transform2D(new Vector2(0, -1), new Vector2(1, 0), new Vector2(destX, destY + width)),
        6 => new Transform2D(new Vector2(0, 1), new Vector2(1, 0), new Vector2(destX, destY)),
        7 => new Transform2D(new Vector2(0, -1), new Vector2(-1, 0), new Vector2(destX + height, destY + width)),
        _ => new Transform2D(new Vector2(1, 0), new Vector2(0, 1), new Vector2(destX, destY)),
    };

    private static Rect2 CellRect(int x, int y)
    {
        var pixels = ViewScale.CellPixels;
        return new Rect2(x * pixels, y * pixels, pixels, pixels);
    }

    private void AdjustRulerSpacing(bool horizontal, int delta)
    {
        if (Session.Mode == EditorMode.Block && Session.Editing is { } block)
        {
            var spacingX = block.RulerSpacing + (horizontal ? delta : 0);
            var spacingY = block.RulerSpacingY + (horizontal ? 0 : delta);
            Session.SetRuler(spacingX, spacingY, block.RulerOriginX, block.RulerOriginY);
            return;
        }

        var spacing = (horizontal ? _rulers.SpacingX : _rulers.SpacingY) + delta;
        _rulers.SetSpacing(horizontal, spacing);
    }

    private void BeginRulerDrag(bool horizontal, Vector2 local)
    {
        _rulerDragging = true;
        _rulerHorizontal = horizontal;
        _painting = false;
        var cell = WorldCell(local);
        _rulerStartCell = horizontal ? cell.X : cell.Y;
        if (Session.Mode == EditorMode.Block && Session.Editing is { } block)
        {
            Session.BeginRulerChange();
            _rulerEditOpen = true;
            _rulerStartOrigin = horizontal ? block.RulerOriginX : block.RulerOriginY;
            return;
        }

        _rulerStartOrigin = horizontal ? _rulers.OriginX : _rulers.OriginY;
    }

    private void SlideRuler()
    {
        var cell = WorldCell(_localMouse);
        var along = _rulerHorizontal ? cell.X : cell.Y;
        var origin = _rulerStartOrigin + along - _rulerStartCell;
        if (Session.Mode == EditorMode.Block && Session.Editing is { } block)
        {
            if (_rulerHorizontal)
                Session.WriteRuler(block.RulerSpacing, block.RulerSpacingY, origin, block.RulerOriginY);
            else
                Session.WriteRuler(block.RulerSpacing, block.RulerSpacingY, block.RulerOriginX, origin);
            _guides.QueueRedraw();
            return;
        }

        _rulers.SetOrigin(_rulerHorizontal, origin);
    }

    private void EndRulerDrag()
    {
        if (!_rulerDragging && !_rulerEditOpen)
            return;
        _rulerDragging = false;
        if (!_rulerEditOpen)
            return;
        _rulerEditOpen = false;
        Session.EndRulerChange();
    }

    private bool TryRuler(Vector2 local, out bool horizontal)
    {
        horizontal = false;
        if (_camera == null || !TryHostSize(out var cellsWide, out var cellsHigh))
            return false;

        var world = ScreenToWorld(local, _camera.Zoom.X);
        var pixels = ViewScale.CellPixels;
        var gap = pixels * MapRulerState.OffsetCells;
        var outer = gap + pixels * MapRulerState.ThicknessCells;
        var onTop = world.Y >= -outer && world.Y < -gap && world.X >= 0 && world.X <= cellsWide * pixels;
        var onLeft = world.X >= -outer && world.X < -gap && world.Y >= 0 && world.Y <= cellsHigh * pixels;
        if (onTop)
        {
            horizontal = true;
            return true;
        }

        return onLeft;
    }

    private bool TryHostSize(out int width, out int height)
    {
        if (Session.Mode == EditorMode.City)
        {
            width = Session.City.Width;
            height = Session.City.Height;
            return true;
        }

        if (Session.Editing != null)
        {
            width = Session.Editing.Width;
            height = Session.Editing.Height;
            return true;
        }

        width = 0;
        height = 0;
        return false;
    }

    private void PanWithKeys(double delta)
    {
        var focus = GetViewport()?.GuiGetFocusOwner();
        if (focus is LineEdit or SpinBox)
            return;
        if (Input.IsKeyPressed(Key.Ctrl) || Input.IsKeyPressed(Key.Alt) || Input.IsKeyPressed(Key.Meta))
            return;

        var direction = Vector2.Zero;
        if (Input.IsKeyPressed(Key.A))
            direction.X -= 1;
        if (Input.IsKeyPressed(Key.D))
            direction.X += 1;
        if (Input.IsKeyPressed(Key.W))
            direction.Y -= 1;
        if (Input.IsKeyPressed(Key.S))
            direction.Y += 1;
        if (direction == Vector2.Zero)
            return;

        _autoFrame = false;
        const float pixelsPerSecond = 900f;
        _camera.Position += direction.Normalized() * pixelsPerSecond * (float)delta / _camera.Zoom;
        ClampCamera();
    }

    private void ClampCamera()
    {
        if (!TryHostSize(out var width, out var height))
            return;
        var margin = ViewScale.CellPixels * 8f;
        var maxX = Math.Max(-margin, width * ViewScale.CellPixels + margin);
        var maxY = Math.Max(-margin, height * ViewScale.CellPixels + margin);
        _camera.Position = new Vector2(
            Mathf.Clamp(_camera.Position.X, -margin, maxX),
            Mathf.Clamp(_camera.Position.Y, -margin, maxY));
    }

    private void ReleasePaint()
    {
        if (!_painting)
            return;
        _painting = false;
        var stationary = false;
        if (_buildingStart is { } start && Session.Editing is { } block && Host != null)
        {
            var end = BuildingEnd(Host.GetLocalMousePosition(), block);
            stationary = end.X == start.X && end.Y == start.Y;
            var erase = Session.Tool == PaintTool.Empty;
            CancelBuildingArea();
            if (erase)
                Session.TryEraseArea(start, end);
            else
                Session.TryBuildArea(start, end);
        }

        _revertStationaryClick = stationary && Session.StrokeMutated;
        Session.EndStroke();
    }

    private void HandleDoubleClick(Vector2 local)
    {
        _painting = false;
        _buildingStart = null;
        _overlay.QueueRedraw();
        if (_revertStationaryClick)
        {
            _revertStationaryClick = false;
            Session.TryUndo();
        }

        Session.CancelRoad();
        if (TryCell(local, out var x, out var y))
            Session.TryRemoveAt(x, y);
        Session.EndStroke();
    }

    private static Color ToColor(Rgba color) => new(color.R / 255f, color.G / 255f, color.B / 255f, color.A / 255f);

    private sealed partial class ViewLayer : Node2D
    {
        public enum LayerKind
        {
            Backdrop,
            Plate,
            Guides,
            Roads,
        }

        public WorldCanvas Host = null!;
        public LayerKind Kind;

        public override void _Draw()
        {
            switch (Kind)
            {
                case LayerKind.Backdrop:
                    Host.DrawBackdrop(this);
                    break;
                case LayerKind.Plate:
                    Host.DrawPlate(this);
                    break;
                case LayerKind.Roads:
                    Host.DrawRoadLayer(this);
                    break;
                default:
                    Host.DrawGuides(this);
                    break;
            }
        }
    }
}
