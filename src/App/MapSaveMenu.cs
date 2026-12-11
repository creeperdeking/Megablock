using Godot;

namespace Megablock;

/// <summary>Header control that lists map saves. The first row starts an empty copy of this map.</summary>
public partial class MapSaveMenu : Control
{
    private const ulong DoubleClickMs = 450;

    private MapCatalog? _catalog;
    private Button _button = null!;
    private LineEdit _rename = null!;
    private ColorRect _shade = null!;
    private PanelContainer _drop = null!;
    private ScrollContainer _scroll = null!;
    private VBoxContainer _list = null!;
    private Control? _host;
    private Control? _overlay;
    private ConfirmationDialog _confirm = null!;
    private string? _pendingDeleteId;
    private bool _renaming;
    private ulong _buttonClickMs;
    private ulong _currentRowClickMs;

    public event Action? NewMapRequested;
    public event Action<string>? MapChosen;
    public event Action<string>? RenameCommitted;
    public event Action<string>? DeleteRequested;

    public bool IsOpen => _drop != null && _drop.Visible;

    public void Dismiss()
    {
        if (IsOpen)
            Close();
    }

    /// <summary>Drops the typed name and closes the field. Returns true when a rename was in progress.</summary>
    public bool CancelRename()
    {
        if (!_renaming)
            return false;
        _renaming = false;
        _rename.Visible = false;
        _button.Visible = true;
        ShowCurrentName();
        return true;
    }

    public override void _Ready()
    {
        CustomMinimumSize = new Vector2(220, 36);
        MouseFilter = MouseFilterEnum.Stop;

        _button = UiKit.MakeButton("Map");
        _button.SetAnchorsPreset(LayoutPreset.FullRect);
        _button.Alignment = HorizontalAlignment.Left;
        _button.ClipText = true;
        _button.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _button.FocusMode = FocusModeEnum.None;
        _button.AddThemeFontSizeOverride("font_size", 16);
        _button.TooltipText = "Choose a saved map.";
        _button.Pressed += OnButtonPressed;
        AddChild(_button);

        _rename = new LineEdit
        {
            Visible = false,
            FocusMode = FocusModeEnum.All,
        };
        _rename.SetAnchorsPreset(LayoutPreset.FullRect);
        _rename.AddThemeFontSizeOverride("font_size", 16);
        _rename.TextSubmitted += _ => CommitRename();
        _rename.FocusExited += CommitRename;
        _rename.GuiInput += OnRenameInput;
        AddChild(_rename);

        _shade = new ColorRect
        {
            Visible = false,
            Color = new Color(0, 0, 0, 0),
            MouseFilter = MouseFilterEnum.Stop,
        };
        _shade.GuiInput += OnShadeInput;

        _drop = new PanelContainer
        {
            Visible = false,
            MouseFilter = MouseFilterEnum.Stop,
        };
        _drop.AddThemeStyleboxOverride("panel", UiKit.PanelStyle());
        _scroll = new ScrollContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        _drop.AddChild(_scroll);
        _list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _list.AddThemeConstantOverride("separation", 4);
        _scroll.AddChild(_list);
        _confirm = new ConfirmationDialog
        {
            Title = "Delete map",
            OkButtonText = "Delete",
        };
        _confirm.Confirmed += OnDeleteConfirmed;
        AddChild(_confirm);
        if (_catalog != null)
            ShowCurrentName();
    }

    public void Bind(MapCatalog catalog)
    {
        _catalog = catalog;
        if (_button != null)
            ShowCurrentName();
    }

    public void Attach(Control host)
    {
        if (_overlay == null)
        {
            // The map is drawn after the header. A list that lives in the header is painted under that map,
            // so the popup sits on the window itself, above every other control.
            var root = GetTree().CurrentScene as Control ?? this;
            _overlay = new Control
            {
                Name = "SaveMenu",
                MouseFilter = MouseFilterEnum.Ignore,
                ZIndex = 100,
                ZAsRelative = false,
            };
            root.AddChild(_overlay);
            _overlay.AddChild(_shade);
            _overlay.AddChild(_drop);
        }

        UseHost(host);
    }

    public void UseHost(Control host)
    {
        if (_host == host)
        {
            PlaceOverlay();
            return;
        }

        if (_host != null)
            _host.Resized -= PlaceOverlay;
        if (IsOpen)
            Close();
        _host = host;
        _host.Resized += PlaceOverlay;
        PlaceOverlay();
    }

    private void PlaceOverlay()
    {
        if (_overlay?.GetParent() is not Control root)
            return;
        _overlay.Position = Vector2.Zero;
        _overlay.Size = root.Size;
        _shade.Position = Vector2.Zero;
        _shade.Size = root.Size;
    }

    private void OnButtonPressed()
    {
        if (_renaming || _catalog == null)
            return;
        var now = Time.GetTicksMsec();
        var quick = now - _buttonClickMs < DoubleClickMs;
        _buttonClickMs = now;
        if (quick)
        {
            _buttonClickMs = 0;
            BeginRename();
            return;
        }

        if (_drop.Visible)
            Close();
        else
            Open();
    }

    private void Open()
    {
        if (_catalog == null || _overlay == null)
            return;
        Rebuild();
        PlaceOverlay();
        var rows = 1 + _catalog.Maps.Count;
        var height = Mathf.Min(24 + rows * 42, 440);
        var button = _button.GetGlobalRect();
        var below = button.Position + new Vector2(0, button.Size.Y + 4);
        var viewport = GetViewport().GetVisibleRect();
        var x = Mathf.Clamp(below.X, 8, Mathf.Max(8, viewport.Size.X - 308));
        var y = Mathf.Clamp(below.Y, 8, Mathf.Max(8, viewport.Size.Y - height - 8));
        _drop.Position = new Vector2(x, y) - _overlay.GetGlobalRect().Position;
        _drop.Size = new Vector2(300, height);
        _drop.CustomMinimumSize = _drop.Size;
        _shade.Visible = true;
        _drop.Visible = true;
    }

    private void Close()
    {
        _shade.Visible = false;
        _drop.Visible = false;
    }

    private void Rebuild()
    {
        if (_catalog == null)
            return;
        while (_list.GetChildCount() > 0)
        {
            var child = _list.GetChild(0);
            _list.RemoveChild(child);
            child.Free();
        }

        var fresh = UiKit.MakeButton("New map");
        fresh.CustomMinimumSize = new Vector2(0, 34);
        fresh.Alignment = HorizontalAlignment.Left;
        fresh.FocusMode = FocusModeEnum.None;
        fresh.TooltipText = "Start an empty Los Angeles map.";
        fresh.Pressed += () =>
        {
            Close();
            NewMapRequested?.Invoke();
        };
        _list.AddChild(fresh);

        foreach (var slot in _catalog.Maps)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 6);
            var name = UiKit.MakeButton(slot.Name);
            name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            name.CustomMinimumSize = new Vector2(0, 34);
            name.Alignment = HorizontalAlignment.Left;
            name.ClipText = true;
            name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            name.FocusMode = FocusModeEnum.None;
            if (slot.Id == _catalog.CurrentId)
            {
                name.AddThemeColorOverride("font_color", UiKit.Accent);
                name.TooltipText = "Double-click to rename this save.";
            }

            var id = slot.Id;
            var label = slot.Name;
            name.Pressed += () => OnNamePressed(id);
            row.AddChild(name);

            var bin = UiKit.MakeButton("Bin");
            bin.CustomMinimumSize = new Vector2(88, 34);
            bin.FocusMode = FocusModeEnum.None;
            bin.TooltipText = "Delete this save.";
            bin.Pressed += () => AskDelete(id, label);
            row.AddChild(bin);
            _list.AddChild(row);
        }
    }

    private void OnNamePressed(string id)
    {
        if (_catalog == null)
            return;
        if (id != _catalog.CurrentId)
        {
            Close();
            MapChosen?.Invoke(id);
            return;
        }

        var now = Time.GetTicksMsec();
        if (now - _currentRowClickMs < DoubleClickMs)
        {
            _currentRowClickMs = 0;
            BeginRename();
            return;
        }

        _currentRowClickMs = now;
    }

    private void AskDelete(string id, string name)
    {
        _pendingDeleteId = id;
        _confirm.DialogText = name + " will be deleted forever (a long time).";
        _confirm.PopupCentered();
    }

    private void OnDeleteConfirmed()
    {
        var id = _pendingDeleteId;
        _pendingDeleteId = null;
        if (id == null)
            return;
        Close();
        DeleteRequested?.Invoke(id);
    }

    private void BeginRename()
    {
        if (_catalog == null || _renaming)
            return;
        Close();
        _renaming = true;
        _rename.Text = _catalog.Current.Name;
        _button.Visible = false;
        _rename.Visible = true;
        Callable.From(() =>
        {
            if (!GodotObject.IsInstanceValid(_rename) || !_renaming)
                return;
            _rename.GrabFocus();
            _rename.SelectAll();
        }).CallDeferred();
    }

    private void OnRenameInput(InputEvent @event)
    {
        if (@event is not InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape })
            return;
        if (_catalog != null)
            _rename.Text = _catalog.Current.Name;
        _rename.ReleaseFocus();
        GetViewport().SetInputAsHandled();
    }

    private void CommitRename()
    {
        if (!_renaming || _catalog == null)
            return;
        _renaming = false;
        var name = _rename.Text.Trim();
        _rename.Visible = false;
        _button.Visible = true;
        if (name.Length == 0 || name == _catalog.Current.Name)
        {
            ShowCurrentName();
            return;
        }

        RenameCommitted?.Invoke(name);
    }

    private void ShowCurrentName()
    {
        if (_catalog == null)
            return;
        _button.Text = _catalog.Current.Name + "  ▾";
    }

    private void OnShadeInput(InputEvent @event)
    {
        if (@event is not InputEventMouseButton { Pressed: true })
            return;
        Close();
        GetViewport().SetInputAsHandled();
    }
}
