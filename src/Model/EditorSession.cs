namespace Megablock;

public enum EditorMode
{
    Block,
    City,
}

public enum PaintTool
{
    Empty,
    Road,
    Intersection,
    Building,
    Stamp,
}

public readonly record struct SessionNotice(bool RefreshLibrary, bool RebuildCity, bool Persist, bool RefreshChrome);

public sealed class EditorSession
{
    public EditorSession(CityDocument city)
    {
        City = city;
    }

    public TemplateLibrary Library { get; } = new();
    public CityDocument City { get; }
    public BlockTemplate? Editing { get; private set; }
    public EditorMode Mode { get; private set; } = EditorMode.Block;
    public PaintTool Tool { get; private set; } = PaintTool.Road;
    public string? StampTemplateId { get; private set; }
    public byte BuildingFloors { get; set; } = 5;
    public BuildingUse BuildingUse { get; set; } = BuildingUse.Residential;
    public string Status { get; private set; } = "Paint roads, intersections, and buildings.";
    public bool StrokeMutated { get; private set; }

    public event Action<SessionNotice>? Changed;

    public void SetStatus(string status)
    {
        if (Status == status)
            return;
        Status = status;
        Changed?.Invoke(new SessionNotice(false, false, false, false));
    }

    public BlockTemplate CreateTemplate(string name, int width, int height)
    {
        EndStroke();
        width = Math.Clamp(width, 1, SimConstants.MaxTemplateSize);
        height = Math.Clamp(height, 1, SimConstants.MaxTemplateSize);
        if (string.IsNullOrWhiteSpace(name))
            name = "Block";

        var template = new BlockTemplate(Guid.NewGuid().ToString("N"), name.Trim(), width, height);
        Library.Add(template);
        Editing = template;
        Mode = EditorMode.Block;
        TemplateMath.Recompute(template, Library);
        Status = $"Editing {template.Name}.";
        Changed?.Invoke(new SessionNotice(true, true, true, true));
        return template;
    }

    public void AdoptLoaded(BlockTemplate template, bool select)
    {
        Library.Add(template);
        if (select)
            Editing = template;
    }

    public void SelectLoaded(string id)
    {
        var template = Library.Find(id);
        if (template == null)
            return;
        Editing = template;
        Mode = EditorMode.Block;
        Status = $"Editing {template.Name}.";
    }

    public bool TryEdit(string id, out string? error)
    {
        EndStroke();
        var template = Library.Find(id);
        if (template == null)
        {
            error = "No such block.";
            SetStatus(error);
            return false;
        }

        Editing = template;
        Mode = EditorMode.Block;
        Status = $"Editing {template.Name}.";
        Changed?.Invoke(new SessionNotice(true, false, false, true));
        error = null;
        return true;
    }

    public bool TryDelete(string id, out string? error)
    {
        EndStroke();
        var template = Library.Find(id);
        if (template == null)
        {
            error = "No such block.";
            SetStatus(error);
            return false;
        }

        if (StampRules.IsReferenced(Library, City, id))
        {
            error = "That block is stamped somewhere. Remove those stamps first.";
            SetStatus(error);
            return false;
        }

        Library.Remove(id);
        if (Editing?.Id == id)
            Editing = Library.All.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
        if (StampTemplateId == id)
        {
            StampTemplateId = null;
            if (Tool == PaintTool.Stamp)
                Tool = PaintTool.Road;
        }

        Status = "Deleted block.";
        Changed?.Invoke(new SessionNotice(true, true, true, true));
        error = null;
        return true;
    }

    public void RenameEditing(string name)
    {
        if (Editing == null)
            return;
        name = string.IsNullOrWhiteSpace(name) ? Editing.Name : name.Trim();
        if (name == Editing.Name)
            return;
        Editing.Name = name;
        Status = $"Renamed to {name}.";
        Changed?.Invoke(new SessionNotice(true, false, true, true));
    }

    public void SetMode(EditorMode mode)
    {
        if (Mode == mode)
            return;
        EndStroke();
        Mode = mode;
        Status = mode == EditorMode.City
            ? "Stamp blocks onto the city grid."
            : Editing == null ? "Create a block to edit." : $"Editing {Editing.Name}.";
        Changed?.Invoke(new SessionNotice(false, true, false, true));
    }

    public void SetTool(PaintTool tool)
    {
        if (Tool == tool)
            return;
        EndStroke();
        Tool = tool;
        Changed?.Invoke(new SessionNotice(false, false, false, true));
    }

    public void UseStamp(string id)
    {
        EndStroke();
        if (Library.Find(id) == null)
        {
            SetStatus("Select a block to stamp.");
            return;
        }

        StampTemplateId = id;
        Tool = PaintTool.Stamp;
        Status = $"Stamping {Library.Find(id)!.Name}. Click the grid to place it.";
        Changed?.Invoke(new SessionNotice(false, false, false, true));
    }

    public bool TryPaint(int x, int y)
    {
        if (Mode != EditorMode.Block || Editing == null)
        {
            SetStatus("Switch to Block to paint cells.");
            return false;
        }

        if (Tool == PaintTool.Stamp)
            return TryStamp(x, y);

        if (!Editing.InBounds(x, y))
            return false;
        if (StampRules.CellCovered(Editing, Library, x, y))
        {
            SetStatus("That cell is covered by a stamped block.");
            return false;
        }

        var cell = Tool switch
        {
            PaintTool.Empty => Cell.Empty,
            PaintTool.Road => Cell.Road,
            PaintTool.Intersection => Cell.Intersection,
            PaintTool.Building => Cell.Building(BuildingFloors, BuildingUse),
            _ => Cell.Empty,
        };

        if (Editing.Get(x, y).Equals(cell))
            return true;

        Editing.SetCell(x, y, cell);
        TemplateMath.Recompute(Editing, Library);
        StrokeMutated = true;
        if (Status.Length > 0)
        {
            Status = "";
            Changed?.Invoke(new SessionNotice(false, false, false, false));
        }
        else
        {
            Changed?.Invoke(new SessionNotice(false, false, false, false));
        }

        return true;
    }

    public bool TryErase(int x, int y)
    {
        if (Mode == EditorMode.City)
            return TryRemoveCityPlacement(x, y);
        if (Editing == null || !Editing.InBounds(x, y))
            return false;

        var childIndex = Editing.FindTopChildAt(Library, x, y);
        if (childIndex >= 0)
        {
            Editing.RemoveChildAt(childIndex);
            TemplateMath.Recompute(Editing, Library);
            StrokeMutated = true;
            Status = "Removed stamped block.";
            Changed?.Invoke(new SessionNotice(false, false, false, false));
            return true;
        }

        if (Editing.Get(x, y).Kind == CellKind.Empty)
            return true;

        Editing.SetCell(x, y, Cell.Empty);
        TemplateMath.Recompute(Editing, Library);
        StrokeMutated = true;
        Changed?.Invoke(new SessionNotice(false, false, false, false));
        return true;
    }

    public bool TryStamp(int x, int y)
    {
        if (StampTemplateId == null || Library.Find(StampTemplateId) == null)
        {
            SetStatus("Select a saved block, then Stamp.");
            return false;
        }

        if (Mode == EditorMode.City)
            return StampOntoCity(x, y);
        if (Editing == null)
            return false;

        if (!StampRules.TryPlaceIntoTemplate(Editing, Library, StampTemplateId, x, y, out var error))
        {
            SetStatus(error ?? "Can't stamp there.");
            return false;
        }

        TemplateMath.RecomputeAll(Library);
        TemplateMath.BumpAncestors(Library, Editing.Id);
        Status = "Stamped a block.";
        Changed?.Invoke(new SessionNotice(false, true, true, false));
        return true;
    }

    public void EndStroke()
    {
        if (!StrokeMutated)
            return;
        StrokeMutated = false;
        if (Editing != null)
            TemplateMath.BumpAncestors(Library, Editing.Id);
        TemplateMath.RecomputeAll(Library);
        Status = "Block updated.";
        Changed?.Invoke(new SessionNotice(false, true, true, false));
    }

    private bool StampOntoCity(int x, int y)
    {
        if (!StampRules.TryPlaceIntoCity(City, Library, StampTemplateId!, x, y, out var error))
        {
            SetStatus(error ?? "Can't stamp there.");
            return false;
        }

        Status = "Placed a block in the city.";
        Changed?.Invoke(new SessionNotice(false, true, true, false));
        return true;
    }

    private bool TryRemoveCityPlacement(int x, int y)
    {
        if (!StampRules.TryRemoveTop(City.Placements, Library, x, y, out _))
            return false;
        Status = "Removed a city block.";
        Changed?.Invoke(new SessionNotice(false, true, true, false));
        return true;
    }
}
