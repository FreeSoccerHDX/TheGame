using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>One building of the build menu: icon, name and cost (missing items in red); a click chooses it.</summary>
public partial class BuildCard : Button
{
    const float Width = 160, Height = 92, IconSize = 40; // 0.49: the name has a line of its own above icon and cost
    /// <summary>Width of a card (the menu sizes the card row with it).</summary>
    public const float CardWidth = Width;

    readonly VBoxContainer _cost;
    /// <summary>0.45: the name ends before the arrow of a group card.</summary>
    readonly Control _arrowRoom = new() { Name = "ArrowRoom", CustomMinimumSize = new Vector2(20, 0), MouseFilter = MouseFilterEnum.Ignore, Visible = false };
    string _costTip = ""; // 0.36: coloured cost lines of the tooltip
    bool _active;

    public BuildingDef Def { get; }
    /// <summary>Why the building is still locked ("Benötigt: Zeitalter Dorf"; 0.12), null = available.</summary>
    public string LockText { get; private set; }

    /// <summary>The card shows the arrow of its group (BuildMenuGroups44.cs).</summary>
    public bool HasArrow { set => _arrowRoom.Visible = value; }

    public BuildCard(BuildingDef def)
    {
        Def = def;
        Name = "Card_" + def.Id;
        FocusMode = FocusModeEnum.None;
        CustomMinimumSize = new Vector2(Width, Height);
        TooltipText = BaseTooltip(def);
        ApplyStyle(this, false);

        var margin = CraftingStyle.Quiet(UiTheme.Margin(6, 5, 2, 5));
        margin.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(margin);
        var rows = CraftingStyle.Quiet(UiTheme.VBox(2));
        margin.AddChild(rows);
        var name = CraftingStyle.Text(def.Name, NameSize(def.Name), UiTheme.Text, bold: true);
        name.VerticalAlignment = VerticalAlignment.Center;
        name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        name.CustomMinimumSize = new Vector2(0, 18);
        var title = CraftingStyle.Quiet(UiTheme.HBox(0));
        title.AddChild(name);
        title.AddChild(_arrowRoom);
        rows.AddChild(title);
        var row = CraftingStyle.Quiet(UiTheme.HBox(6));
        rows.AddChild(row);

        var back = new Panel { CustomMinimumSize = new Vector2(IconSize, IconSize), MouseFilter = MouseFilterEnum.Ignore };
        back.AddThemeStyleboxOverride("panel", CraftingStyle.IconBack);
        back.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        var icon = new TextureRect
        {
            Texture = IconOf(def),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        icon.SetAnchorsPreset(LayoutPreset.FullRect);
        icon.OffsetLeft = icon.OffsetTop = 4;
        icon.OffsetRight = icon.OffsetBottom = -4;
        back.AddChild(icon);
        row.AddChild(back);

        var col = CraftingStyle.Quiet(UiTheme.VBox(1));
        col.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(col);
        _cost = CraftingStyle.Quiet(UiTheme.VBox(0));
        col.AddChild(_cost);
        AddRoleBadge(def); // 0.15
        Refresh(null);
    }

    /// <summary>0.15: "Spieler" / "Dorf" in the bottom left corner (player or village building), empty for the rest.</summary>
    public string RoleBadge { get; private set; } = "";

    /// <summary>0.42: name and one short sentence (BuildMenuTexts); "Spieler"/"Dorf" is the badge on the card.</summary>
    static string BaseTooltip(BuildingDef def) => BuildMenuTexts.Of(def) is { Length: > 0 } line ? $"{def.Name}\n{line}" : def.Name;

    void AddRoleBadge(BuildingDef def)
    {
        var role = BuildingRoleRules.RoleOf(def);
        if (role == BuildingRole.Neutral) return;
        RoleBadge = role == BuildingRole.Player ? "Spieler" : "Dorf";
        var color = role == BuildingRole.Player ? new Color(0.45f, 0.72f, 0.95f) : new Color(0.62f, 0.86f, 0.48f);
        var badge = new PanelContainer { Name = "Role", MouseFilter = MouseFilterEnum.Ignore };
        badge.AddThemeStyleboxOverride("panel", UiTheme.Box(color with { A = 0.16f }, 4, color with { A = 0.55f }, 1, 4, 0));
        badge.AddChild(CraftingStyle.Text(RoleBadge, 10, color, bold: true));
        badge.SetAnchorsPreset(LayoutPreset.BottomLeft); // 0.46: under the icon, off the third cost line
        badge.GrowHorizontal = GrowDirection.End;
        badge.GrowVertical = GrowDirection.Begin;
        badge.OffsetLeft = 5;
        badge.OffsetBottom = -4;
        AddChild(badge);
    }

    /// <summary>
    /// Cost lines "6 Bretter" with the colour of what the inventory plus the village stockpile
    /// <paramref name="stock"/> hold (red = missing; 0.11: the stockpile pays first).
    /// </summary>
    public void Refresh(Inventory inv, IReadOnlyDictionary<string, int> stock = null)
    {
        foreach (var c in _cost.GetChildren()) c.QueueFree();
        // 0.36: the cost as a small table (name | amount), green when there, red "have/need" when missing.
        var rows = TableRules.CostRows(Def.Cost, inv == null ? null : item => BuildRules.Have(item, inv, stock));
        bool all = TableRules.AllThere(rows);
        var table = UiTables.Table(rows, rows.Exists(r => r.Value.Length > 5) ? 9 : 11);
        table.AddThemeConstantOverride("h_separation", 3); // 0.46: and the smaller type: "Steinziegel 60/140" stays on the card
        _cost.AddChild(table);
        _costTip = rows.Count > 0 ? "\nKosten:\n" + UiTables.Rich(rows) : "";
        TooltipText = BaseTooltip(Def) + _costTip;
        Modulate = all || inv == null ? Colors.White : new Color(1, 1, 1, 0.85f);
    }

    string _shown;

    /// <summary>
    /// 0.40: the lock and cost of the card as they are now; the labels and the tooltip are only built again when something
    /// shown changed (true). Building them costs about 0.5 ms, and the stock changes with every load a worker brings.
    /// </summary>
    public bool Update(Inventory inv, IReadOnlyDictionary<string, int> stock, string locked)
    {
        var rows = TableRules.CostRows(Def.Cost, inv == null ? null : item => BuildRules.Have(item, inv, stock));
        string now = locked != null ? "L" + locked : (inv == null ? "N" : "C") + string.Join("|", rows);
        if (now == _shown) return false;
        _shown = now;
        Refresh(inv, stock);
        SetLock(locked);
        return true;
    }

    /// <summary>Greys the card out with the reason (0.12: age or tech missing; null = available). Call after <see cref="Refresh"/>.</summary>
    public void SetLock(string text)
    {
        LockText = text;
        Disabled = text != null;
        TooltipText = BaseTooltip(Def) + (text != null ? $"\n{text}" : _costTip); // 0.36: the cost table in colour
        if (text == null) return;
        foreach (var c in _cost.GetChildren()) c.QueueFree();
        var l = CraftingStyle.Text(text, 11, UiTheme.Warning);
        l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _cost.AddChild(l);
        Modulate = new Color(1, 1, 1, 0.55f);
    }

    public void SetActive(bool active)
    {
        if (_active == active) return;
        _active = active;
        ApplyStyle(this, active);
    }

    /// <summary>The tear-down toggle of the menu (same look as a card).</summary>
    public static Button Toggle(string title, string tooltip)
    {
        var b = new Button { Text = title, FocusMode = FocusModeEnum.None, TooltipText = tooltip, CustomMinimumSize = new Vector2(110, 0) };
        b.AddThemeFontSizeOverride("font_size", 16);
        b.AddThemeColorOverride("font_color", UiTheme.Text);
        ApplyStyle(b, false);
        return b;
    }

    /// <summary>0.49: the largest type (13 to 10) in which the name fits on the card, beside the arrow of a group.</summary>
    static int NameSize(string name)
    {
        var font = UiTheme.Bold;
        for (int size = 13; size > 10; size--)
            if (font.GetStringSize(L.T(name), HorizontalAlignment.Left, -1, size).X <= Width - 8 - 20) return size;
        return 10;
    }

    /// <summary>The name does not fit on the card (tests: none).</summary>
    public bool NameCut => UiTheme.Bold.GetStringSize(L.T(Def.Name), HorizontalAlignment.Left, -1, NameSize(Def.Name)).X > Width - 8 - (_arrowRoom.Visible ? 20 : 0);

    /// <summary>0.49: the small digit that chooses this tab or card (0 = none).</summary>
    public static void SetNumber(Button b, int n)
    {
        var l = b.GetNodeOrNull<Label>("Digit");
        if (l == null)
        {
            if (n == 0) return;
            l = CraftingStyle.Text("", 11, UiTheme.AccentHover, bold: true);
            l.Name = "Digit";
            l.MouseFilter = MouseFilterEnum.Ignore;
            if (b is BuildCard)
            {
                l.SetAnchorsPreset(LayoutPreset.BottomRight);
                l.GrowHorizontal = GrowDirection.Begin;
                l.GrowVertical = GrowDirection.Begin;
                l.OffsetRight = -6;
                l.OffsetBottom = -3;
                l.AddThemeFontSizeOverride("font_size", 15);
            }
            else l.Position = new Vector2(4, 0);
            b.AddChild(l);
        }
        l.Visible = n > 0;
        if (n > 0) l.Text = n.ToString();
    }

    /// <summary>A category tab of the menu (same look as a card, smaller).</summary>
    public static Button Tab(string title)
    {
        var b = new Button { Text = title, Name = "Tab_" + title, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(76, 28) }; // 0.31: a bit narrower (the tabs wrap when they do not fit)
        b.AddThemeFontSizeOverride("font_size", 14);
        b.AddThemeColorOverride("font_color", UiTheme.TextDim);
        b.AddThemeColorOverride("font_hover_color", UiTheme.Text);
        ApplyStyle(b, false, padding: TabPadding);
        return b;
    }

    /// <summary>0.49: room beside the text of a tab.</summary>
    const float TabPadding = 14;

    public static void SetTabActive(Button b, bool active)
    {
        ApplyStyle(b, active, padding: TabPadding);
        b.AddThemeColorOverride("font_color", active ? UiTheme.Text : UiTheme.TextDim);
    }

    public static void SetToggleActive(Button b, bool active)
    {
        ApplyStyle(b, active, danger: true);
        b.AddThemeColorOverride("font_color", active ? new Color(1f, 0.85f, 0.82f) : UiTheme.Text);
    }

    static void ApplyStyle(Button b, bool active, bool danger = false, float padding = 0)
    {
        StyleBoxFlat Pad(StyleBoxFlat box)
        {
            if (padding > 0) box.ContentMarginLeft = box.ContentMarginRight = padding;
            return box;
        }
        var activeBox = danger
            ? UiTheme.Box(UiTheme.Danger.Darkened(0.35f), 6, UiTheme.Danger, 2, 0, 0)
            : CraftingStyle.RowSelected;
        activeBox = Pad(activeBox);
        b.AddThemeStyleboxOverride("normal", active ? activeBox : Pad(CraftingStyle.Row));
        b.AddThemeStyleboxOverride("hover", active ? activeBox : Pad(CraftingStyle.RowHover));
        b.AddThemeStyleboxOverride("pressed", activeBox);
        b.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        b.AddThemeStyleboxOverride("disabled", CraftingStyle.Row); // locked cards (0.12)
    }

    /// <summary>The building's icon from res://assets/icons/ (raw PNG first, like item icons), else the item placeholder.</summary>
    public static Texture2D IconOf(BuildingDef def)
    {
        string file = def.Icon ?? "";
        Texture2D tex = Gnomeworks.Core.ModAssets.Icon(def.Id, file); // stage 45: asset packs first
        if (tex == null && file.Length > 0)
        {
            string path = System.IO.Path.IsPathRooted(file) ? file : "res://assets/icons/" + file; // mods: absolute path
            string global = ProjectSettings.GlobalizePath(path);
            if (System.IO.File.Exists(global))
            {
                var image = Image.LoadFromFile(global);
                if (image != null && !image.IsEmpty()) tex = ImageTexture.CreateFromImage(image);
            }
            else if (ResourceLoader.Exists(path)) tex = ResourceLoader.Load<Texture2D>(path);
        }
        return tex ?? GameData.Icon(null);
    }
}
