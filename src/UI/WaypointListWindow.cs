using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// 0.33 window "Wegpunkte": every waypoint of the player's view (= what the server shares with it), nearest first, with
/// symbol, name, sharing, owner, distance and direction. Per row: "Ziel" (the compass and the minimap point there; again =
/// off), "Bearbeiten" / "Ansehen" (the 0.32 window "Wegpunkt") and "Löschen" for waypoints set on the map that the player
/// may change (built ones go with their post). Opened with "toggle_waypoint_list" (L), the button "Wegpunkte-Liste" in
/// the map (M) or "/wegpunkt" in the chat. Rules: <see cref="WaypointListRules"/>. Created by Main.BindMinimap as child
/// "WaypointList" of the HUD.
/// </summary>
public partial class WaypointListWindow : Control, INeedsMouse
{
    /// <summary>The small symbol badge of a row.</summary>
    sealed partial class Badge : Control
    {
        public string Icon = WaypointRules.DefaultIcon;
        public Color Color = Colors.White;
        public bool Own;
        public override void _Draw() => WaypointIcons.DrawBadge(this, Size * 0.5f, 12f, Icon, Color, Own);
    }

    sealed class Row
    {
        public long Id;
        public PanelContainer Panel;
        public Badge Badge;
        public Label Name, Info, Distance;
        public Button Target, Edit, Delete;
    }

    readonly PanelContainer _panel;
    readonly Label _title, _empty, _hint;
    readonly VBoxContainer _rows;
    readonly ScrollContainer _scroll;
    readonly List<Row> _rowPool = new();
    WorldSession _session;
    WaypointStore _store;
    bool _dirty = true;
    double _refresh;

    public bool IsOpen => Visible;
    /// <summary>Main: may the local player change this waypoint (owner; shared ones also the clan)?</summary>
    public Func<Waypoint, bool> CanEdit { get; set; }
    /// <summary>Main: where the hero stands.</summary>
    public Func<(double X, double Z)?> HeroPosition { get; set; }
    /// <summary>Main: the compass target (0 = none) and how to set it.</summary>
    public Func<long> Target { get; set; }
    public Action<long> SetTarget { get; set; }
    /// <summary>Main: open the waypoint window for one waypoint.</summary>
    public Action<long> OpenWaypoint { get; set; }
    /// <summary>Main: may the list open now (playing, no menu)?</summary>
    public Func<bool> CanToggle { get; set; }

    /// <summary>The rows shown (tests).</summary>
    public IReadOnlyList<WaypointListEntry> Entries { get; private set; } = Array.Empty<WaypointListEntry>();
    /// <summary>Everything the window shows as text (tests, screenshots).</summary>
    public string ShownText { get; private set; } = "";
    public Rect2 PanelRect => IsOpen ? _panel.GetGlobalRect() : new Rect2();

    public static WaypointListWindow Find(Control hud) => hud?.GetNodeOrNull<WaypointListWindow>("WaypointList");

    public static WaypointListWindow Ensure(Control hud, WorldSession session, WaypointStore store)
    {
        var w = Find(hud);
        if (w == null)
        {
            w = new WaypointListWindow { Name = "WaypointList", Visible = false };
            hud.AddChild(w);
        }
        w.Bind(session, store);
        return w;
    }

    public WaypointListWindow()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        _panel = new PanelContainer { Name = "Panel", MouseFilter = MouseFilterEnum.Stop };
        _panel.AddThemeStyleboxOverride("panel", UiTheme.Shadowed(UiTheme.Box(UiTheme.Panel, 10, new Color(1, 1, 1, 0.08f), 1, 0, 0), 16, 0.4f));
        AddChild(_panel);
        var margin = CraftingStyle.Quiet(UiTheme.Margin(18, 12, 16, 14));
        _panel.AddChild(margin);
        var col = CraftingStyle.Quiet(UiTheme.VBox(8));
        margin.AddChild(col);

        var header = CraftingStyle.Quiet(UiTheme.HBox(12));
        col.AddChild(header);
        _title = CraftingStyle.Text("Wegpunkte", 24, UiTheme.Text, bold: true);
        _title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        header.AddChild(_title);
        var close = UiTheme.Button("×", 34, 34, 22);
        close.FocusMode = FocusModeEnum.None;
        close.AddThemeStyleboxOverride("normal", UiTheme.Box(new Color(0, 0, 0, 0), 6, null, 0, 0, 0));
        close.AddThemeStyleboxOverride("hover", UiTheme.Box(new Color(1, 1, 1, 0.08f), 6, null, 0, 0, 0));
        close.AddThemeColorOverride("font_color", UiTheme.TextDim);
        close.TooltipText = KeyText.Resolve("Schließen (Esc oder {key:toggle_waypoint_list})");
        close.Pressed += Close;
        header.AddChild(close);

        _scroll = new ScrollContainer { Name = "Scroll", HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        _scroll.SizeFlagsVertical = SizeFlags.ExpandFill;
        col.AddChild(_scroll);
        _rows = CraftingStyle.Quiet(UiTheme.VBox(4));
        _rows.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _scroll.AddChild(_rows);
        _empty = CraftingStyle.Text(WaypointListRules.TextEmpty, 14, UiTheme.TextDim);
        _empty.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        col.AddChild(_empty);

        _hint = CraftingStyle.Text(KeyText.Resolve("Ziel: Kompass und Minikarte zeigen dorthin, bis du ankommst (nochmal klicken = aus).\nUmschalt+Klick auf der Karte ({key:toggle_map}) setzt neue Wegpunkte."), 13, UiTheme.TextDim);
        _hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        col.AddChild(_hint);
    }

    public void Bind(WorldSession session, WaypointStore store)
    {
        if (_store != null) _store.Changed -= MarkDirty;
        _session = session;
        _store = store;
        if (_store != null) _store.Changed += MarkDirty;
        _dirty = true;
        Close();
    }

    void MarkDirty() => _dirty = true;

    public override void _ExitTree()
    {
        if (_store != null) _store.Changed -= MarkDirty;
        _store = null;
    }

    public void Toggle()
    {
        if (IsOpen) Close();
        else Open();
    }

    public void Open()
    {
        if (_store == null) return;
        Visible = true;
        _dirty = true;
        Refresh();
        Place();
        Core.AudioManager.Play(Core.Sfx.InventoryOpen);
    }

    public void Close()
    {
        if (!Visible) return;
        Visible = false;
        Core.AudioManager.Play(Core.Sfx.InventoryClose);
    }

    /// <summary>Rebuilds the rows from the view (pooled controls; only text and buttons change).</summary>
    public void Refresh()
    {
        _dirty = false;
        var hero = HeroPosition?.Invoke() ?? (0, 0);
        Entries = WaypointListRules.Entries(_store?.All, hero.X, hero.Z, Core.GameSettings.Current.MyId, CanEdit);
        long target = Target?.Invoke() ?? 0;
        while (_rowPool.Count < Entries.Count) _rowPool.Add(MakeRow());
        for (int i = 0; i < _rowPool.Count; i++)
        {
            var row = _rowPool[i];
            bool on = i < Entries.Count;
            row.Panel.Visible = on;
            if (!on) continue;
            var e = Entries[i];
            var w = e.Waypoint;
            row.Id = w.Id;
            row.Badge.Icon = w.Icon;
            row.Badge.Color = WaypointIcons.ColorOf(w.Color);
            row.Badge.Own = e.Own;
            row.Badge.QueueRedraw();
            row.Name.Raw().Text = row.Name.TooltipText = w.Name;
            string owner = e.Own ? "von dir" : string.IsNullOrEmpty(w.OwnerName) ? "von einem Mitspieler" : $"von {w.OwnerName}";
            row.Info.Text = row.Info.TooltipText = $"{WaypointRules.IconName(w.Icon)} · {WaypointRules.ShareText(w.Share)} · {owner}{(w.Building != 0 ? " · Pfosten" : "")}";
            row.Distance.Text = $"{UiTheme.Number(e.Distance)} m {e.Direction}";
            row.Target.SetPressedNoSignal(w.Id == target);
            row.Target.TooltipText = w.Id == target ? "Ziel aufheben" : $"Als Ziel setzen\nKompass und Minikarte zeigen auf „{w.Name}“,\nbis du dort ankommst.";
            row.Edit.Text = e.CanEdit ? "Bearbeiten" : "Ansehen";
            row.Delete.Visible = e.CanDelete;
        }
        _empty.Visible = Entries.Count == 0;
        _title.Text = Entries.Count == 0 ? "Wegpunkte" : $"Wegpunkte ({Entries.Count})";
        ShownText = string.Join(" | ", new[] { _title.Text }.Concat(Entries.Select(e =>
            WaypointListRules.Line(e) + (e.Waypoint.Id == target ? " [Ziel]" : "") + (e.CanDelete ? " [Löschen]" : "") + (e.CanEdit ? " [Bearbeiten]" : " [Ansehen]"))));
    }

    Row MakeRow()
    {
        var row = new Row();
        row.Panel = new PanelContainer { MouseFilter = MouseFilterEnum.Pass };
        row.Panel.AddThemeStyleboxOverride("panel", UiTheme.Box(UiTheme.RowBg, 6, null, 0, 8, 5));
        var h = CraftingStyle.Quiet(UiTheme.HBox(10));
        row.Panel.AddChild(h);
        row.Badge = new Badge { CustomMinimumSize = new Vector2(30, 30), MouseFilter = MouseFilterEnum.Ignore, SizeFlagsVertical = SizeFlags.ShrinkCenter };
        h.AddChild(row.Badge);
        var text = CraftingStyle.Quiet(UiTheme.VBox(0));
        text.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        h.AddChild(text);
        row.Name = CraftingStyle.Text("", 16, UiTheme.Text, bold: true);
        CraftingStyle.Ellipsis(row.Name);
        row.Name.MouseFilter = MouseFilterEnum.Pass; // 0.49: the full name as tooltip
        text.AddChild(row.Name);
        row.Info = CraftingStyle.Text("", 12, UiTheme.TextDim);
        CraftingStyle.Ellipsis(row.Info);
        row.Info.MouseFilter = MouseFilterEnum.Pass;
        text.AddChild(row.Info);
        row.Distance = CraftingStyle.Text("", 14, UiTheme.Text);
        row.Distance.CustomMinimumSize = new Vector2(92, 0);
        row.Distance.HorizontalAlignment = HorizontalAlignment.Right;
        row.Distance.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        h.AddChild(row.Distance);
        row.Target = UiTheme.Button("Ziel", 58, 30, 14);
        row.Target.ToggleMode = true;
        row.Target.FocusMode = FocusModeEnum.None;
        row.Target.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        row.Target.Pressed += () => PressTarget(row.Id);
        h.AddChild(row.Target);
        row.Edit = UiTheme.Button("Bearbeiten", 96, 30, 14);
        row.Edit.FocusMode = FocusModeEnum.None;
        row.Edit.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        row.Edit.TooltipText = "Öffnet den Wegpunkt: Name, Symbol, Farbe, Teilen mit.\nOhne Recht zum Ändern nur zum Ansehen.";
        row.Edit.Pressed += () => PressEdit(row.Id);
        h.AddChild(row.Edit);
        row.Delete = UiTheme.Button("Löschen", 74, 30, 14);
        row.Delete.FocusMode = FocusModeEnum.None;
        row.Delete.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        row.Delete.TooltipText = "Löschen\nEntfernt diesen Wegpunkt für alle, die ihn sehen.\nGebaute Wegpunkte verschwinden mit ihrem Pfosten.";
        ConfirmPanel.Danger(row.Delete);
        row.Delete.Pressed += () => AskDelete(row.Id); // 0.49
        h.AddChild(row.Delete);
        _rows.AddChild(row.Panel);
        return row;
    }

    /// <summary>"Ziel": set this waypoint as the compass target, or clear it when it already is.</summary>
    public void PressTarget(long id)
    {
        if (id <= 0) return;
        SetTarget?.Invoke(Target?.Invoke() == id ? 0 : id);
        Core.AudioManager.Play(Core.Sfx.UiClick);
        _dirty = true;
    }

    public void PressEdit(long id)
    {
        if (_store?.Get(id) == null) return;
        OpenWaypoint?.Invoke(id);
    }

    /// <summary>0.49: the button asks first: there is no way back.</summary>
    void AskDelete(long id)
    {
        if (_store?.Get(id) is { } w) ConfirmPanel.Ask(this, WaypointWindow.DeleteTitle(w), WaypointWindow.DeleteText(w), "Löschen", () => PressDelete(id));
    }

    /// <summary>"Löschen": only for rows that allow it (the server checks the rights again).</summary>
    public bool PressDelete(long id)
    {
        var e = Entries.FirstOrDefault(x => x.Waypoint.Id == id);
        if (e == null || !e.CanDelete || _session?.Actions == null) return false;
        _session.Actions.Send(new WaypointCommand("remove", id));
        if (Target?.Invoke() == id) SetTarget?.Invoke(0);
        return true;
    }

    /// <summary>Screen rectangle of a row's button ("Ziel", "Bearbeiten", "Löschen"; tests).</summary>
    public Rect2 ButtonRect(long id, string which)
    {
        var row = _rowPool.FirstOrDefault(r => r.Id == id && r.Panel.Visible);
        var b = row == null ? null : which switch { "Ziel" => row.Target, "Löschen" => row.Delete, _ => row.Edit };
        return b != null && b.IsVisibleInTree() ? UiReveal.Rect(b) : new Rect2();
    }

    void Place()
    {
        var size = GetViewportRect().Size;
        float w = Mathf.Min(640f, size.X - 60f);
        // As high as the rows need, at most 560 px (or the screen); longer lists scroll.
        float maxH = Mathf.Min(560f, size.Y - 160f);
        _scroll.CustomMinimumSize = new Vector2(0, 0);
        float fixedH = _panel.GetCombinedMinimumSize().Y;
        float rowsH = _empty.Visible ? 0f : _rows.GetCombinedMinimumSize().Y;
        _scroll.CustomMinimumSize = new Vector2(0, Mathf.Clamp(rowsH, 0f, Mathf.Max(60f, maxH - fixedH)));
        float h = Mathf.Min(maxH, _panel.GetCombinedMinimumSize().Y);
        _panel.Size = new Vector2(w, h);
        _panel.Position = new Vector2(Mathf.Round((size.X - w) * 0.5f), Mathf.Max(60f, Mathf.Round((size.Y - h) * 0.42f)));
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e.IsActionPressed("toggle_waypoint_list") && !e.IsEcho() && (IsOpen || CanToggle?.Invoke() == true))
        {
            Toggle();
            GetViewport().SetInputAsHandled();
        }
        else if (IsOpen && e.IsActionPressed("ui_cancel"))
        {
            Close();
            GetViewport().SetInputAsHandled();
        }
    }

    public override void _Process(double delta)
    {
        if (!Visible) return;
        if (_session?.Actions == null || _store == null)
        {
            Close();
            return;
        }
        _refresh -= delta;
        if (_dirty || _refresh <= 0)
        {
            _refresh = 1.0; // distances while walking
            Refresh();
        }
        Place();
    }
}
