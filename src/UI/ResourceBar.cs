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
/// "Arbeiter x / y". "Mehr ▾" directly right of the bar resources (0.13) unfolds a panel attached below
/// them with only the stockpile entries the bar does not show (Setzlinge, Werkzeuge, Brot, …); each bar
/// entry names itself in its tooltip. Shows the session's VillageStore (the authority's on a host,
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
    /// <summary>Screen rectangle of the expanded list (empty while closed; tests, the HUD's hover check).</summary>
    public Rect2 ListRect => Visible && Expanded ? _listPanel.GetGlobalRect() : new Rect2();
    /// <summary>Screen rectangle of the "Mehr ▾" toggle (tests).</summary>
    public Rect2 MoreRect => Visible ? _more.GetGlobalRect() : new Rect2();
    /// <summary>Label of the toggle ("Mehr ▾" / "Weniger ▴"; tests).</summary>
    public string MoreText => _more.Text;
    /// <summary>Stockpile keys the expanded list shows (only those not in the bar; tests).</summary>
    public IReadOnlyList<string> ExtraKeys => _extraKeys;
    readonly List<string> _extraKeys = new();
    /// <summary>Plain text of the bar, e.g. "Holz 0 · Stein 0 · Nahrung 100 · Bretter 0 · Arbeiter 0 / 5" (tests).</summary>
    public string Text { get; private set; } = "";
    /// <summary>0.15: tooltip of the Nahrung entry (total and every food item; tests).</summary>
    public string FoodTooltip { get; private set; } = "";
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
        foreach (var key in VillageRules.BarKeys) _counts[key] = AddEntry(_row, key, 22, 16, tooltip: true);

        // 0.13: the toggle sits right of the bar resources (it only unfolds further stockpile entries).
        _more = CraftingStyle.SmallButton(MoreLabel, 0, 26, 13);
        _more.Name = "More";
        _more.TooltipText = "Weitere Vorräte im Dorflager";
        _more.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _more.CustomMinimumSize = new Vector2(78, _more.CustomMinimumSize.Y); // same width for both labels: the bar does not jump
        _more.Pressed += () =>
        {
            SetExpanded(!Expanded);
            AudioManager.Play(Sfx.UiClick);
        };
        _row.AddChild(_more);

        _row.AddChild(Separator());
        var popBox = CraftingStyle.Quiet(UiTheme.HBox(5));
        popBox.MouseFilter = MouseFilterEnum.Pass; // 0.31: tooltip with workers and soldiers
        popBox.AddChild(CraftingStyle.Text("Arbeiter", 15, UiTheme.TextDim));
        _pop = CraftingStyle.Text("0 / 0", 16, UiTheme.Text, bold: true);
        _pop.Name = "Population";
        popBox.AddChild(_pop);
        _row.AddChild(popBox);

        _row.AddChild(Separator()); // 0.12: current age (Main.BindTech)
        _age = CraftingStyle.Text("", 16, UiTheme.AccentHover, bold: true);
        _age.Name = "Age";
        _row.AddChild(_age);

        _listPanel = new PanelContainer { Name = "List", MouseFilter = MouseFilterEnum.Stop, Visible = false };
        _listPanel.AddThemeStyleboxOverride("panel", UiTheme.Shadowed(UiTheme.Box(UiTheme.Panel, 8, new Color(1, 1, 1, 0.08f), 1, 14, 10), 10, 0.35f));
        AddChild(_listPanel); // placed below the bar's left edge in _Process
        var col = CraftingStyle.Quiet(UiTheme.VBox(6));
        _listPanel.AddChild(col);
        col.AddChild(CraftingStyle.Text("Weitere Vorräte", 15, UiTheme.AccentHover, bold: true));
        _list = new GridContainer { Columns = 3, MouseFilter = MouseFilterEnum.Ignore };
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
    static Label AddEntry(Container parent, string key, float icon, int font, bool withName = false, bool tooltip = false)
    {
        var box = CraftingStyle.Quiet(UiTheme.HBox(5));
        box.Name = "Entry_" + key;
        if (tooltip)
        {
            box.TooltipText = VillageRules.NameOf(key); // 0.13: the bar shows no names, its tooltip does
            box.MouseFilter = MouseFilterEnum.Pass;
        }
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
        _more.Text = on ? LessLabel : MoreLabel;
        _dirty = true;
    }

    const string MoreLabel = "Mehr ▾", LessLabel = "Weniger ▴";

    public override void _Process(double delta)
    {
        using var prof = ModularSandbox.Game.Profiler.Scope("ui"); // 0.15 profiler
        if (!Visible) return;
        _capTimer -= delta;
        if (_capTimer <= 0)
        {
            _capTimer = 1.0; // capacities follow finished storehouses
            _dirty = true;
        }
        if (_dirty) Refresh();
        // 0.13: attached below the bar, left-aligned with its resources.
        var bar = _panel.GetRect();
        _listPanel.Position = new Vector2(bar.Position.X, bar.End.Y + 4);
    }

    /// <summary>0.31: "32 / 40", with soldiers "32 · Soldaten 8 / 40" (behind the label "Arbeiter"; the limit counts both).</summary>
    public static string PopulationText(int workers, int soldiers, int cap) =>
        soldiers > 0 ? $"{Math.Max(0, workers - soldiers)} · Soldaten {soldiers} / {cap}" : $"{workers} / {cap}";

    void Refresh()
    {
        _dirty = false;
        if (_store == null) return;
        var items = _store.Of(_team);
        var parts = new List<string>();
        foreach (var (key, label) in _counts)
        {
            int n = _store.Count(_team, key); // 0.15: Nahrung = the points of all food items
            if (key == VillageRules.Food && label.GetParent() is Control foodBox)
                foodBox.TooltipText = FoodTooltip = $"Nahrung: {UiTheme.Number(n)} (alle Lebensmittel im Dorflager zusammen)\n" + VillageRules.FoodBreakdown(items)
                    + "\nJedes Lebensmittel hat ein eigenes Lagerlimit (Dorfzentrum, Reiter „Lager“)."; // 0.32
            int keyCap = CapacityOf?.Invoke(key) ?? int.MaxValue;
            label.Text = keyCap == int.MaxValue ? UiTheme.Number(n) : $"{UiTheme.Number(n)}/{UiTheme.Number(keyCap)}";
            double fill = StorageRules.Fill(n, keyCap);
            label.AddThemeColorOverride("font_color", fill >= 1 ? new Color(1f, 0.45f, 0.4f) : fill >= 0.9 ? UiTheme.Warning : UiTheme.Text);
            parts.Add(keyCap == int.MaxValue ? $"{VillageRules.NameOf(key)} {n}" : $"{VillageRules.NameOf(key)} {n}/{keyCap}");
        }
        var (workers, cap) = _store.Population(_team);
        int soldiers = _store.Soldiers(_team); // 0.31: soldiers take a place too, but are no workers
        _pop.Text = PopulationText(workers, soldiers, cap);
        _pop.AddThemeColorOverride("font_color", cap > 0 && workers >= cap ? UiTheme.Warning : UiTheme.Text);
        if (_pop.GetParent() is Control popBox)
            popBox.TooltipText = $"{workers - soldiers} Arbeiter" + (soldiers > 0 ? $" und {soldiers} Soldaten" : "") + $" – {workers} von {cap} Plätzen belegt.\nHäuser und Dorfzentren geben mehr Platz.";
        Text = string.Join(" · ", parts) + $" · Arbeiter {_pop.Text}";

        // 0.13: only what the bar does not show already (no tooltip repeating the bar).
        var all = items.Where(kv => kv.Value > 0 && Array.IndexOf(VillageRules.BarKeys, kv.Key) < 0)
            .OrderBy(kv => VillageRules.NameOf(kv.Key)).ToList();
        _extraKeys.Clear();
        _extraKeys.AddRange(all.Select(kv => kv.Key));
        _more.TooltipText = all.Count == 0 ? "Keine weiteren Vorräte im Dorflager" : $"Weitere Vorräte im Dorflager ({all.Count})";
        if (!Expanded) return;
        foreach (var c in _list.GetChildren())
        {
            _list.RemoveChild(c);
            c.QueueFree();
        }
        if (all.Count == 0) _list.AddChild(CraftingStyle.Text("Sonst nichts im Lager.", 14, UiTheme.TextDim));
        foreach (var (key, n) in all)
        {
            var label = AddEntry(_list, key, 20, 15, withName: true);
            label.Text = StorageRules.Text(n, CapacityOf?.Invoke(key) ?? int.MaxValue); // 0.32: every food item has its own cap
        }
        _list.Columns = Math.Clamp(all.Count, 1, 3);
        _listPanel.Size = Vector2.Zero; // shrink to the new content
    }
}
