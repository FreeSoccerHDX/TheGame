using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;

namespace ModularSandbox.UI;

/// <summary>
/// Village resource bar at the top centre of the HUD (0.11): icon and amount of the most important
/// stockpile resources (VillageRules.BarKeys: Holz, Stein, Nahrung, Bretter) and the population
/// "Arbeiter x / y". "Alle ▾" opens a list with every resource of the stockpile below the bar (the
/// tooltip of the bar lists them too). Shows the session's VillageStore (the authority's on a host,
/// the mirror's on a client); hidden while not bound.
/// </summary>
public partial class ResourceBar : Control
{
    const float Top = 8;

    readonly PanelContainer _panel;
    readonly HBoxContainer _row;
    readonly Dictionary<string, Label> _counts = new();
    readonly Label _pop;
    readonly Label _age;
    readonly Button _more;
    readonly PanelContainer _listPanel;
    readonly GridContainer _list;

    VillageStore _store;
    int _team = VillageRules.DefaultTeam;
    bool _dirty = true;
    double _capTimer;

    /// <summary>0.12: storage capacity of a stockpile key (StorageRules over the session's buildings); null = no limits shown.</summary>
    public Func<string, int> CapacityOf { get; set; }

    /// <summary>The bar's panel (tests, screenshots).</summary>
    public Rect2 PanelRect => Visible ? _panel.GetGlobalRect() : new Rect2();
    /// <summary>The expanded list is open.</summary>
    public bool Expanded => _listPanel.Visible;
    /// <summary>Plain text of the bar, e.g. "Holz 0 · Stein 0 · Nahrung 100 · Bretter 0 · Arbeiter 0 / 5" (tests).</summary>
    public string Text { get; private set; } = "";
    /// <summary>Name of the shown age ("Siedlung"; 0.12), "" while none is set.</summary>
    public string AgeText => _age.Text;

    public ResourceBar()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        Visible = false;

        _panel = new PanelContainer { Name = "Panel", MouseFilter = MouseFilterEnum.Stop };
        _panel.AddThemeStyleboxOverride("panel", UiTheme.Box(new Color(0.04f, 0.08f, 0.11f, 0.78f), 8, new Color(1, 1, 1, 0.07f), 1, 12, 5));
        _panel.SetAnchorsPreset(LayoutPreset.CenterTop);
        _panel.GrowHorizontal = GrowDirection.Both;
        _panel.OffsetTop = Top;
        AddChild(_panel);
        _row = UiTheme.HBox(14);
        _row.MouseFilter = MouseFilterEnum.Ignore;
        _panel.AddChild(_row);
        foreach (var key in VillageRules.BarKeys) _counts[key] = AddEntry(_row, key, 22, 16);

        _row.AddChild(Separator());
        var popBox = CraftingStyle.Quiet(UiTheme.HBox(5));
        popBox.AddChild(CraftingStyle.Text("Arbeiter", 15, UiTheme.TextDim));
        _pop = CraftingStyle.Text("0 / 0", 16, UiTheme.Text, bold: true);
        _pop.Name = "Population";
        popBox.AddChild(_pop);
        _row.AddChild(popBox);

        _row.AddChild(Separator()); // 0.12: current age (Main.BindTech)
        _age = CraftingStyle.Text("", 16, UiTheme.AccentHover, bold: true);
        _age.Name = "Age";
        _row.AddChild(_age);

        _more = CraftingStyle.SmallButton("Alle ▾", 0, 26, 13);
        _more.Name = "More";
        _more.TooltipText = "Alle Rohstoffe im Dorflager";
        _more.Pressed += () =>
        {
            SetExpanded(!Expanded);
            AudioManager.Play(Sfx.UiClick);
        };
        _row.AddChild(_more);

        _listPanel = new PanelContainer { Name = "List", MouseFilter = MouseFilterEnum.Stop, Visible = false };
        _listPanel.AddThemeStyleboxOverride("panel", UiTheme.Shadowed(UiTheme.Box(UiTheme.Panel, 8, new Color(1, 1, 1, 0.08f), 1, 14, 10), 10, 0.35f));
        _listPanel.SetAnchorsPreset(LayoutPreset.CenterTop);
        _listPanel.GrowHorizontal = GrowDirection.Both;
        AddChild(_listPanel);
        var col = CraftingStyle.Quiet(UiTheme.VBox(6));
        _listPanel.AddChild(col);
        col.AddChild(CraftingStyle.Text("Dorflager", 15, UiTheme.AccentHover, bold: true));
        _list = new GridContainer { Columns = 2, MouseFilter = MouseFilterEnum.Ignore };
        _list.AddThemeConstantOverride("h_separation", 22);
        _list.AddThemeConstantOverride("v_separation", 4);
        col.AddChild(_list);
    }

    static Control Separator()
    {
        var s = new ColorRect { Color = new Color(1, 1, 1, 0.12f), CustomMinimumSize = new Vector2(1, 22), MouseFilter = MouseFilterEnum.Ignore };
        s.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        return s;
    }

    /// <summary>Icon and count of one stockpile key; returns the count label.</summary>
    static Label AddEntry(Container parent, string key, float icon, int font, bool withName = false)
    {
        var box = CraftingStyle.Quiet(UiTheme.HBox(5));
        box.Name = "Entry_" + key;
        var tex = new TextureRect
        {
            Texture = GameData.Icon(VillageRules.IconItemOf(key)),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            CustomMinimumSize = new Vector2(icon, icon),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        box.AddChild(tex);
        if (withName) box.AddChild(CraftingStyle.Text(VillageRules.NameOf(key), font - 1, UiTheme.TextDim));
        var count = CraftingStyle.Text("0", font, UiTheme.Text, bold: true);
        count.CustomMinimumSize = new Vector2(withName ? 0 : 56, 0);
        box.AddChild(count);
        parent.AddChild(box);
        return count;
    }

    /// <summary>Shows the stockpile of a team (null hides the bar).</summary>
    public void Bind(VillageStore store, int team = VillageRules.DefaultTeam)
    {
        if (_store != null) _store.Changed -= OnChanged;
        _store = store;
        _team = team;
        if (_store != null && IsInsideTree()) _store.Changed += OnChanged;
        Visible = store != null;
        SetExpanded(false);
        _dirty = true;
    }

    public override void _EnterTree()
    {
        if (_store != null) _store.Changed += OnChanged;
    }

    public override void _ExitTree()
    {
        if (_store != null) _store.Changed -= OnChanged;
    }

    void OnChanged(int team)
    {
        if (team == _team) _dirty = true;
    }

    /// <summary>Shows the team's current age (0.12) with a tooltip, e.g. "Zeitalter: Dorf".</summary>
    public void SetAge(string name, string tooltip = null)
    {
        _age.Text = name ?? "";
        _age.TooltipText = tooltip ?? "";
        _age.MouseFilter = string.IsNullOrEmpty(tooltip) ? MouseFilterEnum.Ignore : MouseFilterEnum.Stop;
    }

    public void SetExpanded(bool on)
    {
        _listPanel.Visible = on;
        _more.Text = on ? "Alle ▴" : "Alle ▾";
        _dirty = true;
    }

    public override void _Process(double delta)
    {
        if (!Visible) return;
        _capTimer -= delta;
        if (_capTimer <= 0)
        {
            _capTimer = 1.0; // capacities follow finished storehouses
            _dirty = true;
        }
        if (_dirty) Refresh();
        _listPanel.OffsetTop = _panel.GetRect().End.Y + 6;
    }

    void Refresh()
    {
        _dirty = false;
        if (_store == null) return;
        var items = _store.Of(_team);
        var parts = new List<string>();
        foreach (var (key, label) in _counts)
        {
            int n = items.TryGetValue(key, out int c) ? c : 0;
            int keyCap = CapacityOf?.Invoke(key) ?? int.MaxValue;
            label.Text = keyCap == int.MaxValue ? UiTheme.Number(n) : $"{UiTheme.Number(n)}/{UiTheme.Number(keyCap)}";
            double fill = StorageRules.Fill(n, keyCap);
            label.AddThemeColorOverride("font_color", fill >= 1 ? new Color(1f, 0.45f, 0.4f) : fill >= 0.9 ? UiTheme.Warning : UiTheme.Text);
            parts.Add(keyCap == int.MaxValue ? $"{VillageRules.NameOf(key)} {n}" : $"{VillageRules.NameOf(key)} {n}/{keyCap}");
        }
        var (workers, cap) = _store.Population(_team);
        _pop.Text = $"{workers} / {cap}";
        _pop.AddThemeColorOverride("font_color", cap > 0 && workers >= cap ? UiTheme.Warning : UiTheme.Text);
        Text = string.Join(" · ", parts) + $" · Arbeiter {workers} / {cap}";

        var all = items.Where(kv => kv.Value > 0).OrderBy(kv => Array.IndexOf(VillageRules.BarKeys, kv.Key) is int i && i >= 0 ? i : 99)
            .ThenBy(kv => VillageRules.NameOf(kv.Key)).ToList();
        _panel.TooltipText = all.Count == 0 ? "Das Dorflager ist leer"
            : "Dorflager:\n" + string.Join("\n", all.Select(kv => $"{VillageRules.NameOf(kv.Key)}: {StorageRules.Text(kv.Value, CapacityOf?.Invoke(kv.Key) ?? int.MaxValue)}"));
        if (!Expanded) return;
        foreach (var c in _list.GetChildren())
        {
            _list.RemoveChild(c);
            c.QueueFree();
        }
        if (all.Count == 0) _list.AddChild(CraftingStyle.Text("Das Dorflager ist leer.", 14, UiTheme.TextDim));
        foreach (var (key, n) in all)
        {
            var label = AddEntry(_list, key, 20, 15, withName: true);
            label.Text = StorageRules.Text(n, CapacityOf?.Invoke(key) ?? int.MaxValue);
        }
    }
}
