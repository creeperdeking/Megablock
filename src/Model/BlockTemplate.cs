namespace Megablock;

/// <summary>
/// A reusable block. Cells are the painted grid. Children are stamped templates,
/// stored as references so a megablock stays a grid of smaller blocks.
/// </summary>
public sealed class BlockTemplate
{
    private readonly List<Placement> _children = new();

    public BlockTemplate(string id, string name, int width, int height)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("Block id is required.", nameof(id));
        if (width < 1 || height < 1 || width > SimConstants.MaxTemplateSize || height > SimConstants.MaxTemplateSize)
            throw new ArgumentOutOfRangeException(nameof(width), "Block size is out of range.");

        Id = id;
        Name = string.IsNullOrWhiteSpace(name) ? "Block" : name.Trim();
        Width = width;
        Height = height;
        Cells = new Cell[width * height];
        Revision = 1;
    }

    public string Id { get; }
    public string Name { get; set; }
    public int Width { get; }
    public int Height { get; }
    public Cell[] Cells { get; }
    public IReadOnlyList<Placement> Children => _children;
    public int Revision { get; private set; }
    public TemplateStats Stats { get; private set; } = TemplateStats.Zero;

    public bool InBounds(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

    public int Index(int x, int y) => y * Width + x;

    public Cell Get(int x, int y) => Cells[Index(x, y)];

    public void SetCell(int x, int y, Cell cell)
    {
        Cells[Index(x, y)] = cell;
        Revision++;
    }

    public void AddChild(Placement placement)
    {
        _children.Add(placement);
        Revision++;
    }

    public void RemoveChildAt(int index)
    {
        _children.RemoveAt(index);
        Revision++;
    }

    public int FindTopChildAt(TemplateLibrary library, int cellX, int cellY)
    {
        for (var i = _children.Count - 1; i >= 0; i--)
        {
            var placement = _children[i];
            var child = library.Find(placement.TemplateId);
            if (child == null)
                continue;
            if (cellX >= placement.X && cellY >= placement.Y
                && cellX < placement.X + child.Width
                && cellY < placement.Y + child.Height)
                return i;
        }

        return -1;
    }

    public void ClearCells(int x, int y, int width, int height)
    {
        var changed = false;
        for (var cy = y; cy < y + height; cy++)
        {
            for (var cx = x; cx < x + width; cx++)
            {
                if (!InBounds(cx, cy))
                    continue;
                var index = Index(cx, cy);
                if (Cells[index].Kind == CellKind.Empty)
                    continue;
                Cells[index] = Cell.Empty;
                changed = true;
            }
        }

        if (changed)
            Revision++;
    }

    public void LoadContents(Cell[] cells, IReadOnlyList<Placement> children)
    {
        if (cells.Length != Cells.Length)
            throw new InvalidDataException("Cell count does not match the block size.");

        Array.Copy(cells, Cells, cells.Length);
        _children.Clear();
        _children.AddRange(children);
        Revision = 1;
    }

    internal void ApplyStats(TemplateStats stats) => Stats = stats;

    internal void BumpRevision() => Revision++;
}
