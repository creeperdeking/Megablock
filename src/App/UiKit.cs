using Godot;

namespace Megablock;

public static class UiKit
{
    public static readonly Color Window = new(0.11f, 0.12f, 0.14f);
    public static readonly Color Panel = new(0.145f, 0.157f, 0.188f);
    public static readonly Color PanelEdge = new(0.24f, 0.26f, 0.30f);
    public static readonly Color Button = new(0.20f, 0.22f, 0.26f);
    public static readonly Color ButtonHover = new(0.26f, 0.29f, 0.34f);
    public static readonly Color ButtonPressed = new(0.34f, 0.30f, 0.20f);
    public static readonly Color Text = new(0.93f, 0.94f, 0.95f);
    public static readonly Color Muted = new(0.68f, 0.71f, 0.76f);
    public static readonly Color Accent = new(0.93f, 0.78f, 0.42f);

    public static Theme BuildTheme()
    {
        var theme = new Theme();
        var field = Flat(new Color(0.10f, 0.11f, 0.13f), PanelEdge, 4);
        var fieldFocus = Flat(new Color(0.10f, 0.11f, 0.13f), Accent, 4);
        theme.SetStylebox("normal", "LineEdit", field);
        theme.SetStylebox("focus", "LineEdit", fieldFocus);
        theme.SetStylebox("read_only", "LineEdit", field);
        theme.SetColor("font_color", "LineEdit", Text);
        theme.SetColor("font_placeholder_color", "LineEdit", Muted);
        theme.SetColor("caret_color", "LineEdit", Accent);
        theme.SetColor("font_color", "Label", Text);
        theme.SetStylebox("panel", "ItemList", Flat(new Color(0.10f, 0.11f, 0.13f), PanelEdge, 4));
        theme.SetColor("font_color", "ItemList", Text);
        theme.SetColor("font_hovered_color", "ItemList", Colors.White);
        theme.SetColor("font_selected_color", "ItemList", Accent);
        theme.SetColor("guide_color", "ItemList", PanelEdge);
        theme.SetStylebox("normal", "OptionButton", Flat(Button, PanelEdge, 4));
        theme.SetStylebox("hover", "OptionButton", Flat(ButtonHover, PanelEdge, 4));
        theme.SetStylebox("pressed", "OptionButton", Flat(ButtonPressed, Accent, 4));
        theme.SetColor("font_color", "OptionButton", Text);
        theme.SetColor("font_hover_color", "OptionButton", Colors.White);
        theme.SetStylebox("panel", "PopupMenu", Flat(Panel, PanelEdge, 4));
        theme.SetColor("font_color", "PopupMenu", Text);
        theme.SetColor("font_hover_color", "PopupMenu", Accent);
        theme.SetStylebox("panel", "TabContainer", new StyleBoxEmpty());
        foreach (var type in new[] { "TabContainer", "TabBar" })
        {
            theme.SetStylebox("tab_selected", type, Flat(ButtonPressed, Accent, 4));
            theme.SetStylebox("tab_unselected", type, Flat(Button, PanelEdge, 4));
            theme.SetStylebox("tab_hovered", type, Flat(ButtonHover, PanelEdge, 4));
            theme.SetColor("font_selected_color", type, Accent);
            theme.SetColor("font_unselected_color", type, Muted);
            theme.SetColor("font_hovered_color", type, Colors.White);
        }

        return theme;
    }

    public static StyleBoxFlat PanelStyle()
    {
        var style = Flat(Panel, PanelEdge, 8);
        style.ContentMarginLeft = 12;
        style.ContentMarginRight = 12;
        style.ContentMarginTop = 12;
        style.ContentMarginBottom = 12;
        return style;
    }

    public static Button MakeButton(string text, bool toggle = false, ButtonGroup? group = null)
    {
        var button = new Button
        {
            Text = text,
            ToggleMode = toggle,
            ButtonGroup = group,
            ClipText = true,
        };
        button.AddThemeStyleboxOverride("normal", Flat(Button, PanelEdge, 4));
        button.AddThemeStyleboxOverride("hover", Flat(ButtonHover, PanelEdge, 4));
        button.AddThemeStyleboxOverride("pressed", Flat(ButtonPressed, Accent, 4));
        button.AddThemeStyleboxOverride("disabled", Flat(new Color(0.16f, 0.17f, 0.19f), PanelEdge, 4));
        button.AddThemeColorOverride("font_color", Text);
        button.AddThemeColorOverride("font_hover_color", Colors.White);
        button.AddThemeColorOverride("font_pressed_color", Accent);
        button.AddThemeColorOverride("font_disabled_color", new Color(0.45f, 0.47f, 0.50f));
        return button;
    }

    public static Label Title(string text)
    {
        var label = new Label { Text = text };
        label.AddThemeFontSizeOverride("font_size", 22);
        label.AddThemeColorOverride("font_color", new Color(0.96f, 0.94f, 0.88f));
        return label;
    }

    public static Label Body(string text, bool muted = false)
    {
        var label = new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        label.AddThemeColorOverride("font_color", muted ? Muted : Text);
        label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        return label;
    }

    private static StyleBoxFlat Flat(Color background, Color border, int radius)
    {
        var style = new StyleBoxFlat
        {
            BgColor = background,
            BorderColor = border,
        };
        style.SetBorderWidthAll(1);
        style.SetCornerRadiusAll(radius);
        style.ContentMarginLeft = 8;
        style.ContentMarginRight = 8;
        style.ContentMarginTop = 5;
        style.ContentMarginBottom = 5;
        return style;
    }
}
