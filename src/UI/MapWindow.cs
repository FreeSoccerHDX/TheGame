using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// Map canvas (0.13): draws the enabled <see cref="MapLayers"/> around a centre at a scale (metres per pixel).
/// Mouse wheel zooms around the cursor, dragging with the left button pans, a left click centres there,
/// a right click sends the selection (else the hero) there (0.42), Ctrl + right click looks there with the free camera
/// (within its range around the hero). Used by the map window;
/// <see cref="Follow"/> keeps it centred on the camera.
/// </summary>
public partial class MapView : Control
{
    public const float MinMpp = 0.15f, MaxMpp = 64f;

    public readonly MapDrawContext Context = new() { Labels = new MapLabels() };
    /// <summary>Ids of the layers to draw.</summary>
    public Func<string, bool> LayerOn = _ => true;
    /// <summary>Keep the centre on the camera focus.</summary>
    public bool Follow;
    /// <summary>Hover text (biome, coordinates, distance to the hero), updated when the mouse moves.</summary>
    public string HoverText { get; private set; } = "";
    public event Action HoverChanged;
    /// <summary>0.32: a click without dragging (local position, Shift held); true = handled (waypoints), the map does not centre.</summary>
    public Func<Vector2, bool, bool> Clicked;

    bool _dragging, _moved, _mouseOver;
    /// <summary>0.49 (tests): the point the mouse counts as standing on.</summary>
    internal Vector2? HoverPoint;
    Vector2 _pressAt;

    public MapView()
    {
        ClipContents = true;
        MouseFilter = MouseFilterEnum.Stop;
        TextureFilter = TextureFilterEnum.Linear;
        FocusMode = FocusModeEnum.None;
        MouseEntered += () => _mouseOver = true;
        MouseExited += () => _mouseOver = false;
    }

    public void CenterOn(double x, double z)
    {
        Context.CenterX = x;
        Context.CenterZ = z;
        QueueRedraw();
    }

    public void ZoomTo(float mpp) => Context.MetresPerPixel = Mathf.Clamp(mpp, MinMpp, MaxMpp);

    public override void _Process(double delta)
    {
        using var prof = Gnomeworks.Game.Profiler.Scope("ui.map"); // 0.15 profiler
        if (!IsVisibleInTree()) return;
        var w = Context.World;
        if (Follow && w != null && w.Rig != null) CenterOn(w.FocusWorldX, w.FocusWorldZ);
        if (_orderTime > 0) _orderTime -= delta;
        QueueRedraw();
    }

    /// <summary>0.42: time of the last redraw of the map (ms, tests).</summary>
    public double LastDrawMs { get; private set; }

    public override void _Draw()
    {
        long t0 = (long)Time.GetTicksUsec();
        try
        {
            DrawLayers();
        }
        finally
        {
            LastDrawMs = ((long)Time.GetTicksUsec() - t0) / 1000.0;
        }
    }

    void DrawLayers()
    {
        var c = Context;
        c.Canvas = this;
        c.Size = Size;
        DrawRect(new Rect2(Vector2.Zero, Size), new Color(0.05f, 0.09f, 0.12f));
        if (c.World == null) return;
        c.Labels.Clear();
        foreach (var layer in MapLayers.All)
        {
            if (!LayerOn(layer.Id)) continue;
            try
            {
                layer.Draw(c);
            }
            catch (Exception e)
            {
                GD.PushWarning($"[map] layer {layer.Id} failed: {e.Message}");
            }
        }
        c.Labels.Draw(this, GetThemeDefaultFont(), HoverPoint ?? (_mouseOver ? GetLocalMousePosition() : null)); // 0.49
        DrawCamera(c);
        DrawOrderMark(c);
    }

    /// <summary>The camera: a cross at its focus; with the free camera, its range around the hero.</summary>
    void DrawCamera(MapDrawContext c)
    {
        var w = c.World;
        if (w?.Rig == null) return;
        var rig = w.Rig;
        if (rig.FreeMode && w.Player != null)
        {
            var hero = c.ToScreen(w.Player.WorldX, w.Player.WorldZ);
            DrawArc(hero, rig.FreeRadius / c.MetresPerPixel, 0f, Mathf.Tau, 64, new Color(1f, 1f, 1f, 0.55f), 1.5f, true);
            // 0.47 "Vogelschau": the clan's land (thin rings around the own buildings; at most 200 drawn).
            if (rig.FreeAnchors is { } land)
                for (int i = 0; i < land.Count && i < 200; i++)
                {
                    var a = land[i];
                    var at = c.ToScreen(a.CenterX, a.CenterZ);
                    DrawArc(at, (float)((Gnomeworks.Game.WideCameraRules.TerritoryRadius + a.HalfSize) / c.MetresPerPixel), 0f, Mathf.Tau, 32,
                        new Color(1f, 1f, 1f, 0.22f), 1f, true);
                }
        }
        var f = c.ToScreen(w.FocusWorldX, w.FocusWorldZ);
        float s = c.Compact ? 5f : 7f;
        var col = rig.FreeMode ? UiTheme.Warning : new Color(1f, 1f, 1f, 0.8f);
        DrawLine(f + new Vector2(-s, 0), f + new Vector2(s, 0), col, 1.5f);
        DrawLine(f + new Vector2(0, -s), f + new Vector2(0, s), col, 1.5f);
    }

    public override void _GuiInput(InputEvent e)
    {
        var c = Context;
        if (e is InputEventMouseButton mb)
        {
            if (mb.Pressed && mb.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown)
            {
                // Zoom around the cursor: the point under it stays put.
                var (wx, wz) = c.ToWorld(mb.Position);
                float factor = mb.ButtonIndex == MouseButton.WheelUp ? 1f / 1.2f : 1.2f;
                ZoomTo(c.MetresPerPixel * factor);
                var (nx, nz) = c.ToWorld(mb.Position);
                CenterOn(c.CenterX + wx - nx, c.CenterZ + wz - nz);
                AcceptEvent();
            }
            else if (mb.ButtonIndex == MouseButton.Left)
            {
                if (mb.Pressed)
                {
                    _dragging = true;
                    _moved = false;
                    _pressAt = mb.Position;
                }
                else
                {
                    if (_dragging && !_moved && Clicked?.Invoke(mb.Position, mb.ShiftPressed) == true) { } // 0.32: waypoints
                    else if (_dragging && !_moved && !Follow)
                    {
                        var (wx, wz) = c.ToWorld(mb.Position);
                        CenterOn(wx, wz);
                    }
                    _dragging = false;
                }
                AcceptEvent();
            }
            else if (mb.ButtonIndex == MouseButton.Right && mb.Pressed)
            {
                if (mb.CtrlPressed) LookThere(mb.Position);
                else OrderThere(mb.Position); // 0.42: the selection or the hero goes there
                AcceptEvent();
            }
        }
        else if (e is InputEventMouseMotion mm)
        {
            if (_dragging && (mm.ButtonMask & MouseButtonMask.Left) != 0)
            {
                if (!_moved && (mm.Position - _pressAt).Length() > 4f) _moved = true;
                if (_moved && !Follow) CenterOn(c.CenterX - mm.Relative.X * c.MetresPerPixel, c.CenterZ - mm.Relative.Y * c.MetresPerPixel);
            }
            UpdateHover(mm.Position);
        }
    }

    /// <summary>0.42: where the last map order went and how long its mark still shows (seconds).</summary>
    double _orderX, _orderZ, _orderTime;

    /// <summary>0.42 right click: the selected units walk there, without a selection the hero (UnitControlMap.cs).</summary>
    public MapOrderResult OrderThere(Vector2 local)
    {
        var w = Context.World;
        if (w?.Units == null) return MapOrderResult.None;
        var (x, z) = Context.ToWorld(local);
        var r = w.Units.OrderFromMap(x, z, Input.IsKeyPressed(Key.Shift)); // 0.49: Shift = after the current order
        if (r != MapOrderResult.None) (_orderX, _orderZ, _orderTime) = (x, z, 1.6);
        return r;
    }

    /// <summary>0.42: a shrinking ring where the last order from the map went.</summary>
    void DrawOrderMark(MapDrawContext c)
    {
        if (_orderTime <= 0) return;
        var at = c.ToScreen(_orderX, _orderZ);
        float t = (float)(_orderTime / 1.6);
        var col = new Color(1f, 0.85f, 0.3f, Mathf.Clamp(t * 1.5f, 0f, 1f));
        DrawArc(at, 6f + 10f * t, 0f, Mathf.Tau, 32, col, 2f, true);
        DrawLine(at + new Vector2(-4, 0), at + new Vector2(4, 0), col, 1.5f);
        DrawLine(at + new Vector2(0, -4), at + new Vector2(0, 4), col, 1.5f);
    }

    /// <summary>Ctrl + right click: the free camera looks at that point (clamped to its range around the hero).</summary>
    public void LookThere(Vector2 local)
    {
        var w = Context.World;
        if (w?.Rig == null || w.Player == null) return;
        var (x, z) = Context.ToWorld(local);
        w.Rig.SetFreeMode(true);
        w.Rig.PanTo(new Vector3((float)(x - w.OriginX), 0f, (float)(z - w.OriginZ)));
    }

    internal void UpdateHover(Vector2 local)
    {
        var w = Context.World;
        var gen = Context.Terrain?.Generator;
        if (w == null || gen == null) return;
        var (x, z) = Context.ToWorld(local);
        string text;
        if (!gen.InBounds(x, z)) text = "Außerhalb der Welt";
        else
        {
            text = $"{gen.BiomeName(x, z)} · {Math.Round(gen.Height(x, z)):0} m hoch";
            if (w.Player != null)
            {
                double d = Math.Sqrt((x - w.Player.WorldX) * (x - w.Player.WorldX) + (z - w.Player.WorldZ) * (z - w.Player.WorldZ));
                text += $" · {UiTheme.Number(d)} m vom Helden";
            }
        }
        // 0.49: the marker under the mouse first, and the exact share of the ore while its layer is on
        if (Context.Labels.NameAt(local) is { } name) text = $"{name} · {text}";
        if (LayerOn(MapLayers.Ore) && gen.InBounds(x, z) && gen.Height(x, z) >= 0)
        {
            var vein = Gnomeworks.Game.VeinRules.At(gen.Seed, x, z);
            text += vein.Kind == Gnomeworks.Game.VeinKind.None ? " · kein Erz" : $" · {Gnomeworks.Game.VeinRules.Text(vein)}";
        }
        if (text == HoverText) return;
        HoverText = text;
        HoverChanged?.Invoke();
    }
}

/// <summary>
/// Map window (0.13), toggled with "toggle_map" (M): the map of the world with toggle buttons for its layers
/// (<see cref="MapLayers"/>: Biome, Ressourcen, Gebäude, Arbeiter, Spieler; later features add more), "Zum Helden"
/// and a hover line. The terrain is drawn from the world generator in chunks on background threads
/// (<see cref="MapTerrain"/>); markers show what this game knows (as a client: units in its interest range).
/// Created by Main.BindMap as child "Map" of the HUD.
/// </summary>
public partial class MapWindow : Control, INeedsMouse
{
    /// <summary>Layer switches, kept while the game runs (also across worlds).</summary>
    static readonly Dictionary<string, bool> LayerState = new();

    readonly PanelContainer _panel;
    readonly MapBiomeLegend _legend;
    readonly MapOreLegend _oreLegend;
    /// <summary>0.49: the legend of the layer "Erze" is shown (tests).</summary>
    public bool OreLegendShown => _oreLegend.IsVisibleInTree();
    readonly HFlowContainer _layerRow; // 0.40: wraps into a second row instead of running over the edge
    readonly Label _hover;
    readonly Dictionary<string, Button> _layerButtons = new();
    public readonly MapView View;

    WorldView _world;
    MapTerrain _terrain;
    bool _centredOnce;

    /// <summary>Main: may the key toggle the window now (playing, no menu open)?</summary>
    public Func<bool> CanToggle { get; set; }
    /// <summary>0.31: why the map cannot open now (in a cave: "Unter Tage gibt es keine Karte"), null = it can.</summary>
    public Func<string> Refuse { get; set; }
    /// <summary>0.31: the map was refused (text for the player).</summary>
    public event Action<string> Refused;
    /// <summary>0.31: times the map was refused (tests).</summary>
    public int RefusedCount { get; private set; }
    public bool IsOpen => Visible;
    public MapTerrain Terrain => _terrain;
    public Rect2 PanelRect => IsOpen ? _panel.GetGlobalRect() : new Rect2();

    public static MapWindow Find(Control hud) => hud?.GetNodeOrNull<MapWindow>("Map");

    /// <summary>Finds or creates the window under the HUD and binds it to the game.</summary>
    public static MapWindow Ensure(Control hud, WorldView world, WorldSession session)
    {
        var w = Find(hud);
        if (w == null)
        {
            w = new MapWindow { Name = "Map", Visible = false };
            hud.AddChild(w);
        }
        w.Bind(world, session);
        return w;
    }

    public static bool IsLayerOn(string id) => LayerState.TryGetValue(id, out var on) ? on : MapLayers.Get(id)?.DefaultOn ?? false;

    /// <summary>0.33: a layer switch changed (Main keeps "Wegpunkte" in the settings).</summary>
    public static event Action<string, bool> LayerChanged;
    /// <summary>0.33: the button "Wegpunkte-Liste" in the header.</summary>
    public event Action ListRequested;

    public void SetLayer(string id, bool on)
    {
        bool changed = IsLayerOn(id) != on;
        LayerState[id] = on;
        if (changed) LayerChanged?.Invoke(id, on);
        if (id == "biome" && _legend != null) _legend.Visible = on;
        if (id == MapLayers.Ore && _oreLegend != null) _oreLegend.Visible = on; // 0.49
        if (_layerButtons.TryGetValue(id, out var b)) b.SetPressedNoSignal(on);
        View.QueueRedraw();
    }

    public MapWindow()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        _panel = new PanelContainer { Name = "Panel", MouseFilter = MouseFilterEnum.Stop };
        _panel.AddThemeStyleboxOverride("panel",
            UiTheme.Shadowed(UiTheme.Box(UiTheme.Panel, 10, new Color(1, 1, 1, 0.08f), 1, 0, 0), 16, 0.4f));
        _panel.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_panel);
        var margin = CraftingStyle.Quiet(UiTheme.Margin(16, 10, 16, 12));
        _panel.AddChild(margin);
        var col = CraftingStyle.Quiet(UiTheme.VBox(8));
        margin.AddChild(col);

        var header = CraftingStyle.Quiet(UiTheme.HBox(10));
        col.AddChild(header);
        var title = CraftingStyle.Text("Karte", 24, UiTheme.Text, bold: true);
        title.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        header.AddChild(title);
        _layerRow = CraftingStyle.Quiet(new HFlowContainer());
        _layerRow.AddThemeConstantOverride("h_separation", 10);
        _layerRow.AddThemeConstantOverride("v_separation", 6);
        _layerRow.Name = "Layers";
        _layerRow.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        col.AddChild(_layerRow); // 0.49: an own line below the title, in groups
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var list = UiTheme.Button("Wegpunkte-Liste", 0, 34, 15); // 0.33 (WaypointListWindow)
        list.Name = "WaypointList";
        list.FocusMode = FocusModeEnum.None;
        list.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        list.TooltipText = Game.KeyText.Resolve("Wegpunkte-Liste ({key:toggle_waypoint_list})\nAlle Wegpunkte, die du sehen darfst, nach Entfernung sortiert:\nals Ziel für den Kompass setzen, bearbeiten, eigene löschen.");
        list.Pressed += () => ListRequested?.Invoke();
        header.AddChild(list);
        var hero = UiTheme.Button("Zum Helden", 0, 34, 15);
        hero.Name = "ToHero";
        hero.FocusMode = FocusModeEnum.None;
        hero.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        hero.Pressed += CenterOnHero;
        header.AddChild(hero);
        var close = UiTheme.Button("×", 34, 34, 22);
        close.FocusMode = FocusModeEnum.None;
        close.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        close.AddThemeStyleboxOverride("normal", UiTheme.Box(new Color(0, 0, 0, 0), 6, null, 0, 0, 0));
        close.AddThemeStyleboxOverride("hover", UiTheme.Box(new Color(1, 1, 1, 0.08f), 6, null, 0, 0, 0));
        close.AddThemeColorOverride("font_color", UiTheme.TextDim);
        close.Pressed += Close;
        header.AddChild(close);

        View = new MapView { Name = "View" };
        View.SizeFlagsVertical = SizeFlags.ExpandFill;
        View.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        View.LayerOn = IsLayerOn;
        col.AddChild(View);

        _legend = new MapBiomeLegend { Visible = IsLayerOn("biome") };
        col.AddChild(_legend);
        _oreLegend = new MapOreLegend { Visible = IsLayerOn(MapLayers.Ore) };
        col.AddChild(_oreLegend);
        var footer = CraftingStyle.Quiet(UiTheme.VBox(2)); // 0.49: two lines: both ran into each other on small screens
        col.AddChild(footer);
        _hover = CraftingStyle.Text("", 14, UiTheme.Text);
        CraftingStyle.Ellipsis(_hover);
        footer.AddChild(_hover);
        footer.AddChild(CraftingStyle.Ellipsis(CraftingStyle.Text("Mausrad zoomen · Ziehen verschieben · Klick zentriert · Rechtsklick: hinlaufen (Auswahl, sonst Held) · Strg+Rechtsklick: Kamera · Umschalt+Klick: Wegpunkt", 13, UiTheme.TextDim)));
        View.HoverChanged += () => _hover.Text = View.HoverText;

        BuildLayerButtons();
    }

    void BuildLayerButtons()
    {
        foreach (var child in _layerRow.GetChildren()) child.QueueFree();
        _layerButtons.Clear();
        foreach (string group in MapLayers.Groups)
        {
            var layers = MapLayers.All.Where(l => MapLayers.GroupOf(l.Id) == group).ToList();
            if (layers.Count == 0) continue;
            var box = new PanelContainer { Name = "Group_" + group, MouseFilter = MouseFilterEnum.Ignore };
            box.AddThemeStyleboxOverride("panel", UiTheme.Box(new Color(1f, 1f, 1f, 0.035f), 6, new Color(1f, 1f, 1f, 0.06f), 1, 8, 3));
            _layerRow.AddChild(box);
            var row = CraftingStyle.Quiet(UiTheme.HBox(4));
            box.AddChild(row);
            var caption = CraftingStyle.Text(group, 12, UiTheme.TextDim);
            caption.VerticalAlignment = VerticalAlignment.Center;
            row.AddChild(caption);
            foreach (var layer in layers)
            {
                var b = CraftingStyle.SmallButton(layer.Label, 0, 28, 13);
                b.Name = "Layer_" + layer.Id;
                b.ToggleMode = true;
                b.FocusMode = FocusModeEnum.None;
                b.TooltipText = layer.Tooltip;
                b.AddThemeStyleboxOverride("pressed", UiTheme.Box(UiTheme.Accent.Darkened(0.15f), 5, UiTheme.AccentHover, 1, 8, 2));
                b.AddThemeStyleboxOverride("hover_pressed", UiTheme.Box(UiTheme.Accent, 5, UiTheme.AccentHover, 1, 8, 2));
                b.AddThemeColorOverride("font_pressed_color", Colors.White);
                b.SetPressedNoSignal(IsLayerOn(layer.Id));
                string id = layer.Id;
                b.Toggled += on => SetLayer(id, on);
                row.AddChild(b);
                _layerButtons[id] = b;
            }
        }
    }

    /// <summary>Screen rectangle of a layer's toggle button (tests).</summary>
    public Rect2 LayerButtonRect(string id) => _layerButtons.TryGetValue(id, out var b) ? b.GetGlobalRect() : new Rect2();

    public void Bind(WorldView world, WorldSession session)
    {
        if (!ReferenceEquals(_world, world))
        {
            _centredOnce = false;
            if (_terrain == null || world?.Generator == null || !ReferenceEquals(_terrain.Generator, world.Generator))
                _terrain = world?.Generator == null ? null : MapTerrain.For(world.Generator); // 0.42: kept for the session
        }
        _world = world;
        var c = View.Context;
        c.World = world;
        c.Session = session;
        c.Terrain = _terrain;
        c.LocalTeam = world?.Units?.LocalTeam ?? c.LocalTeam;
        if (_layerButtons.Count != MapLayers.All.Count) BuildLayerButtons();
    }

    public void Toggle()
    {
        if (IsOpen) Close();
        else Open();
    }

    public void Open()
    {
        if (_world == null) return;
        if (Refuse?.Invoke() is { } why) // 0.31: no map underground
        {
            RefusedCount++;
            Refused?.Invoke(why);
            return;
        }
        if (_layerButtons.Count != MapLayers.All.Count) BuildLayerButtons();
        Visible = true;
        Place();
        // Opens centred on the camera (the hero, or where the free camera looks).
        View.CenterOn(_world.FocusWorldX, _world.FocusWorldZ);
        if (!_centredOnce) View.ZoomTo(1.5f);
        _centredOnce = true;
        AudioManager.Play(Sfx.InventoryOpen);
    }

    public void Close()
    {
        if (!Visible) return;
        Visible = false;
        AudioManager.Play(Sfx.InventoryClose);
    }

    public void CenterOnHero()
    {
        var p = _world?.Player;
        if (p != null) View.CenterOn(p.WorldX, p.WorldZ);
    }

    /// <summary>The panel fills most of the screen (space for the resource bar on top and the hint bar below).</summary>
    void Place()
    {
        var size = GetViewportRect().Size;
        float w = Mathf.Min(size.X - 80f, 1500f), h = Mathf.Min(size.Y - 150f, 980f);
        _panel.SetAnchorsPreset(LayoutPreset.TopLeft);
        _panel.Position = new Vector2((size.X - w) * 0.5f, Mathf.Max(56f, (size.Y - h) * 0.5f));
        _panel.Size = new Vector2(w, h);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e.IsActionPressed("toggle_map") && !e.IsEcho() && (IsOpen || CanToggle?.Invoke() == true))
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
        using var prof = Gnomeworks.Game.Profiler.Scope("ui.map"); // 0.15 profiler
        if (!Visible)
        {
            if (_terrain is { CoverReady: false }) _terrain.Process(); // 0.49: the overview of the whole world is there before the map opens
            return;
        }
        if (_world == null || !IsInstanceValid(_world) || Refuse?.Invoke() != null) // 0.31: closes when the hero goes underground
        {
            Close();
            return;
        }
        Place();
        _terrain?.Process();
    }

    // 0.42: the terrain map is not disposed with the window: it stays for the session (MapTerrain.For).
}
