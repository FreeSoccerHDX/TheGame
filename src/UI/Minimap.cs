using System;
using System.Collections.Generic;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// 0.33 corner minimap ("Minikarte", rules: src/Game/MinimapRules.cs): a square map in the right HUD column below the
/// clock, the compass at its left (0.49: the only north marker, HudLayout49.cs); "Untätige Arbeiter", events and profiler stack below it (<see cref="HudColumn"/>).
/// Draws the terrain chunks of the big map (shared <see cref="MapTerrain"/> cache: nothing is rendered twice), the forest
/// and rocks (0.33 N2: <see cref="MinimapNodes"/>, baked per chunk), the buildings of every team like the big map (own ones
/// blue with a white outline, other clans by their stance (0.49, Game.MapColors), NPC settlement houses in their faction colour), enemies, other players, the waypoints of the player's view and the hero arrow in the middle – only what
/// this game knows (a client: its interest areas; waypoints: what the server shares with it). Redrawn
/// <see cref="MinimapRules.RedrawHz"/> times a second, not every frame. North up or turned with the camera (option, button
/// in its corner). Mouse wheel / + − zoom; a click opens the big map there, a right click sends the selection or the hero there (0.42). Hidden underground, while the big map is open and
/// by the option "Minikarte anzeigen" (key N). Below the map: the line of the compass target ("Ziel: …").
/// Created by Main.BindMinimap as child "Minimap" of the HUD (just above the compass in the draw order).
/// </summary>
public partial class Minimap : Control
{
    /// <summary>The square map (clips its drawing).</summary>
    sealed partial class View : Control
    {
        public Minimap Map;
        public override void _Draw() => Map.DrawMap(this);
        public override void _GuiInput(InputEvent e) => Map.MapInput(this, e);
    }

    readonly View _view;
    readonly Button _zoomIn, _zoomOut, _north;
    readonly Label _target;
    readonly MapDrawContext _ctx = new() { Compact = true };
    readonly Vector2[] _quad = new Vector2[4], _tri = new Vector2[3], _outline = new Vector2[5];
    WorldView _world;
    WorldSession _session;
    MapWindow _map;
    MinimapNodes _nodes;
    double _redraw;
    float _size = MinimapRules.MinSize;
    float _turn;

    /// <summary>Main: the game is running (no menu, no overlay).</summary>
    public Func<bool> Playing { get; set; }
    /// <summary>Main: the hero is underground (no minimap, like no map).</summary>
    public Func<bool> Underground { get; set; }
    /// <summary>Main: the waypoints this player may see (null = none).</summary>
    public Func<WaypointStore> Waypoints { get; set; }
    /// <summary>Main: the switch "Wegpunkte" is on.</summary>
    public Func<bool> WaypointsOn { get; set; }
    /// <summary>Main: the compass target (0 = none).</summary>
    public Func<long> Target { get; set; }
    /// <summary>A click on the map (world position): Main opens the big map there.</summary>
    public event Action<double, double> Clicked;

    /// <summary>The map part is shown now.</summary>
    public bool MapShown => Visible && _view.Visible;
    public bool TargetLineShown => Visible && _target.Visible;
    public string TargetLine => _target.Text;
    public float MetresPerPixel => _ctx.MetresPerPixel;
    public float Turn => _turn;
    public float Side => _size;
    /// <summary>Screen rectangle of the map (tests).</summary>
    public Rect2 MapRect => MapShown ? _view.GetGlobalRect() : new Rect2();
    public Rect2 ZoomInRect => MapShown ? _zoomIn.GetGlobalRect() : new Rect2();

    // What the last redraw showed (tests, MP checks).
    public int Redraws { get; private set; }
    public int DrawnPlayers { get; private set; }
    public int DrawnEnemies { get; private set; }
    /// <summary>Own team's buildings of the last redraw.</summary>
    public int DrawnBuildings { get; private set; }
    /// <summary>0.33 (N2): buildings of other teams (clans) and NPC settlement houses of the last redraw.</summary>
    public int DrawnForeignBuildings { get; private set; }
    public int DrawnNpcBuildings { get; private set; }
    /// <summary>0.33 (N2): teams of the foreign buildings of the last redraw.</summary>
    public readonly HashSet<int> DrawnForeignTeams = new();
    /// <summary>0.33 (N2): the forest and rock dots (null until the first terrain is there).</summary>
    public MinimapNodes Nodes => _nodes;
    public int DrawnChunksReady => _ctx.Terrain?.ReadyCount ?? 0;
    /// <summary>Ids of the waypoints of the last redraw (inside the map or the target on the rim).</summary>
    public readonly List<long> DrawnWaypoints = new();
    public readonly List<string> DrawnPlayerNames = new();
    double _lastDrawMs;
    public double LastDrawMs => _lastDrawMs;

    public static Minimap Find(Control hud) => hud?.GetNodeOrNull<Minimap>("Minimap");

    public static Minimap Ensure(Control hud, WorldView world, WorldSession session, MapWindow map)
    {
        var m = Find(hud);
        if (m == null)
        {
            m = new Minimap { Name = "Minimap" };
            hud.AddChild(m);
        }
        m.Bind(world, session, map);
        return m;
    }

    public Minimap()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.TopRight);
        GrowHorizontal = GrowDirection.Begin;
        _view = new View { Map = this, Name = "View", ClipContents = true, MouseFilter = MouseFilterEnum.Stop, FocusMode = FocusModeEnum.None };
        _view.MouseDefaultCursorShape = CursorShape.PointingHand;
        AddChild(_view);
        _zoomOut = SmallButton("−", "Weiter weg (Mausrad)");
        _zoomOut.Name = "ZoomOut";
        _zoomOut.Pressed += () => ZoomStep(false);
        _zoomIn = SmallButton("+", "Näher heran (Mausrad)");
        _zoomIn.Name = "ZoomIn";
        _zoomIn.Pressed += () => ZoomStep(true);
        _north = SmallButton("", "Karte mit der Kamera drehen (an)\noder fest nach Norden ausrichten (aus).\nAuch in den Optionen: „Minikarte nach Norden ausrichten“.");
        _north.Name = "North";
        _north.ToggleMode = true;
        _north.Toggled += on => SetNorthUp(!on);
        _north.Draw += DrawTurnSymbol;
        _target = new Label { Name = "Target", MouseFilter = MouseFilterEnum.Ignore, HorizontalAlignment = HorizontalAlignment.Right };
        _target.AddThemeStyleboxOverride("normal", UiTheme.Box(new Color(0.04f, 0.08f, 0.11f, 0.78f), 5, null, 0, 6, 1));
        HudText.Fit(_target, 14);
        _target.AddThemeColorOverride("font_color", UiTheme.Warning);
        _target.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.9f));
        _target.AddThemeConstantOverride("outline_size", 4);
        AddChild(_target);
        Visible = false;
    }

    Button SmallButton(string text, string tip)
    {
        var b = new Button { Text = text, FocusMode = FocusModeEnum.None, TooltipText = tip, CustomMinimumSize = new Vector2(22, 22) };
        b.AddThemeFontSizeOverride("font_size", 14);
        b.AddThemeStyleboxOverride("normal", UiTheme.Box(new Color(0.04f, 0.08f, 0.11f, 0.82f), 5, new Color(1, 1, 1, 0.18f), 1, 0, 0));
        b.AddThemeStyleboxOverride("hover", UiTheme.Box(new Color(0.1f, 0.18f, 0.23f, 0.95f), 5, UiTheme.AccentHover, 1, 0, 0));
        b.AddThemeStyleboxOverride("pressed", UiTheme.Box(new Color(0.16f, 0.33f, 0.42f, 0.95f), 5, UiTheme.AccentHover, 1, 0, 0));
        b.AddThemeStyleboxOverride("hover_pressed", UiTheme.Box(new Color(0.2f, 0.38f, 0.48f, 0.95f), 5, UiTheme.AccentHover, 1, 0, 0));
        _view.AddChild(b);
        return b;
    }

    public void Bind(WorldView world, WorldSession session, MapWindow map)
    {
        _world = world;
        _session = session;
        _map = map;
        _ctx.World = world;
        _ctx.Session = session;
        _ctx.MetresPerPixel = MinimapRules.Clean(GameSettings.Current.MinimapMetresPerPixel);
        _north.SetPressedNoSignal(!GameSettings.Current.MinimapNorthUp);
        _redraw = 0;
    }

    public override void _ExitTree()
    {
        HudColumn.ReportMinimap(0);
        _nodes?.Dispose();
        _nodes = null;
    }

    /// <summary>One zoom step (buttons, mouse wheel); kept in the settings.</summary>
    public void ZoomStep(bool closer)
    {
        float mpp = MinimapRules.Zoom(_ctx.MetresPerPixel, closer);
        if (Mathf.IsEqualApprox(mpp, _ctx.MetresPerPixel)) return;
        _ctx.MetresPerPixel = mpp;
        GameSettings.Current.MinimapMetresPerPixel = mpp;
        GameSettings.Current.Save();
        AudioManager.Play(Sfx.UiClick);
        _redraw = 0;
    }

    /// <summary>North up (true) or turned with the camera; kept in the settings.</summary>
    public void SetNorthUp(bool on)
    {
        _north.SetPressedNoSignal(!on);
        if (GameSettings.Current.MinimapNorthUp == on) return;
        GameSettings.Current.MinimapNorthUp = on;
        GameSettings.Current.Save();
        AudioManager.Play(Sfx.UiClick);
        _redraw = 0;
    }

    /// <summary>Settings changed (options menu): zoom and north switch follow.</summary>
    public void SyncSettings()
    {
        _north.SetPressedNoSignal(!GameSettings.Current.MinimapNorthUp);
        _ctx.MetresPerPixel = MinimapRules.Clean(GameSettings.Current.MinimapMetresPerPixel);
        _redraw = 0;
    }

    public override void _Process(double delta)
    {
        using var prof = Profiler.Scope("ui.minimap");
        bool valid = _world != null && IsInstanceValid(_world) && _world.Player != null;
        bool playing = valid && (Playing?.Invoke() ?? false);
        bool underground = Underground?.Invoke() ?? false;
        bool mapShown = MinimapRules.Shown(GameSettings.Current.ShowMinimap, playing, underground, _map != null && IsInstanceValid(_map) && _map.IsOpen);
        long target = Target?.Invoke() ?? 0;
        bool lineShown = playing && !underground && target > 0 && WaypointsOn?.Invoke() != false;
        bool show = mapShown || lineShown;
        if (Visible != show) Visible = show;
        if (!show)
        {
            if (!underground) HudColumn.ReportMinimap(0); // 0.34: underground the cave minimap (CaveMinimap.cs) reports the column
            return;
        }
        Layout(mapShown, lineShown);
        if (!mapShown) return;
        var terrain = _map?.Terrain;
        if (!ReferenceEquals(_ctx.Terrain, terrain)) _ctx.Terrain = terrain;
        if (terrain != null && !_map.IsOpen) terrain.Process(); // uploads finished chunks (the big map does it while open)
        // 0.33 (N2): forest and rocks, one cache per world (generator) and its world changes.
        var gen = terrain?.Generator;
        if (gen != null && (_nodes == null || !ReferenceEquals(_nodes.Generator, gen) || !ReferenceEquals(_nodes.Changes, _session?.Changes)))
        {
            _nodes?.Dispose();
            _nodes = new MinimapNodes(gen, _session?.Changes);
        }
        _nodes?.Process(delta);
        _redraw -= delta;
        if (_redraw > 0) return;
        _redraw = 1.0 / MinimapRules.RedrawHz;
        if (lineShown) UpdateTargetLine(target);
        _view.QueueRedraw();
    }

    /// <summary>0.49: a turning arrow on the button "turn with the camera" (a letter N would be a second north marker).</summary>
    void DrawTurnSymbol()
    {
        var c = _north.Size * 0.5f;
        var color = _north.ButtonPressed ? UiTheme.Text : UiTheme.TextDim;
        const float r = 5.5f;
        _north.DrawArc(c, r, -0.35f * Mathf.Pi, 1.2f * Mathf.Pi, 20, color, 1.8f, true);
        var tip = c + Vector2.FromAngle(-0.35f * Mathf.Pi) * r;
        _north.DrawColoredPolygon(new[] { tip + new Vector2(-5f, -2.5f), tip + new Vector2(2f, -3.5f), tip + new Vector2(1f, 3.5f) }, color);
    }

    void Layout(bool mapShown, bool lineShown)
    {
        var hud = GetParent() as Control;
        float hudHeight = hud?.Size.Y ?? GetViewportRect().Size.Y;
        _size = MinimapRules.Size(hudHeight);
        float top = mapShown ? HudColumn.Top : HudColumn.CompassBottom + HudColumn.Gap; // the line alone: under the compass
        float lineH = lineShown ? 24f : 0f;
        float h = (mapShown ? _size : 0f) + (mapShown && lineShown ? 3f : 0f) + lineH;
        OffsetRight = -20;
        OffsetLeft = -20 - _size;
        OffsetTop = top;
        OffsetBottom = top + h;
        if (_view.Visible != mapShown) _view.Visible = mapShown;
        if (mapShown)
        {
            _view.Position = Vector2.Zero;
            _view.Size = new Vector2(_size, _size);
            float y = _size - 26f;
            _zoomOut.Position = new Vector2(4, y);
            _zoomIn.Position = new Vector2(28, y);
            _north.Position = new Vector2(_size - 26f, 4);
            _zoomOut.Size = _zoomIn.Size = _north.Size = new Vector2(22, 22);
        }
        if (_target.Visible != lineShown) _target.Visible = lineShown;
        if (lineShown)
        {
            float tw = Mathf.Max(60f, _target.GetCombinedMinimumSize().X);
            _target.Position = new Vector2(_size - tw, mapShown ? _size + 3f : 0f);
            _target.Size = new Vector2(tw, lineH);
            if (!mapShown) UpdateTargetLine(Target?.Invoke() ?? 0);
        }
        HudColumn.ReportMinimap(top + h, mapShown ? _size : 0f);
    }

    void UpdateTargetLine(long id)
    {
        var w = Waypoints?.Invoke()?.Get(id);
        var p = _world?.Player;
        if (w == null || p == null)
        {
            _target.Text = "";
            return;
        }
        double dx = w.X - p.WorldX, dz = w.Z - p.WorldZ;
        string text = WaypointListRules.TargetText(w, Math.Sqrt(dx * dx + dz * dz), WaypointRules.Direction(dx, dz));
        if (_target.Text != text) _target.Text = text;
    }

    // ---------------------------------------------------------------- drawing (8 times a second)

    Vector2 ToMini(double x, double z, Vector2 centre)
    {
        var (px, py) = MinimapRules.ToMap(x - _ctx.CenterX, z - _ctx.CenterZ, _ctx.MetresPerPixel, _turn);
        return centre + new Vector2(px, py);
    }

    void DrawMap(View v)
    {
        long t0 = (long)Time.GetTicksUsec();
        Redraws++;
        DrawnPlayers = DrawnEnemies = DrawnBuildings = DrawnForeignBuildings = DrawnNpcBuildings = 0;
        DrawnForeignTeams.Clear();
        DrawnWaypoints.Clear();
        DrawnPlayerNames.Clear();
        var size = v.Size;
        v.DrawRect(new Rect2(Vector2.Zero, size), new Color(0.05f, 0.09f, 0.12f, 0.92f));
        var hero = _world?.Player;
        if (hero == null || !IsInstanceValid(_world)) return;
        _turn = MinimapRules.Turn(GameSettings.Current.MinimapNorthUp, _world.Rig?.Yaw ?? 0f);
        _ctx.CenterX = hero.WorldX;
        _ctx.CenterZ = hero.WorldZ;
        _ctx.LocalTeam = _world.Units?.LocalTeam ?? _ctx.LocalTeam;
        var centre = size * 0.5f;

        // Terrain: the big map's chunks, drawn on an unturned square that covers the turned one, then turned.
        if (_ctx.Terrain != null)
        {
            float side = _turn == 0f ? size.X : size.X * 1.4143f + 2f;
            _ctx.Canvas = v;
            _ctx.Size = new Vector2(side, side);
            v.DrawSetTransformMatrix(new Transform2D(_turn, centre) * new Transform2D(0f, -_ctx.Size * 0.5f));
            _ctx.Terrain.Draw(_ctx, MapTerrain.Kind.Biome, fade: false);
            _nodes?.Draw(_ctx); // 0.33 (N2): forest and rocks over the ground
            v.DrawSetTransformMatrix(Transform2D.Identity);
        }

        DrawBuildings(v, centre, size.X);
        FlushShapes(v);
        DrawEnemies(v, centre, size.X);
        DrawShips(v, centre, size.X); // 0.40
        DrawWaypoints(v, centre, size.X);
        DrawPings(v, centre, size.X); // 0.42 signals of the clan
        DrawPlayers(v, centre, size.X);
        // The hero in the middle.
        DrawArrow(v, centre, MinimapRules.ArrowFacing(hero.Facing, _turn), UiTheme.Warning, 8.5f, new Color(0f, 0f, 0f, 0.9f));
        v.DrawRect(new Rect2(Vector2.Zero, size), new Color(1, 1, 1, 0.22f), false, 1.5f);
        _lastDrawMs = ((long)Time.GetTicksUsec() - t0) / 1000.0;
    }

    /// <summary>
    /// 0.33 (N2): the buildings of every team the game knows (like the big map; a client knows all buildings, see
    /// GameAuthority.Interest.cs): own ones blue with a white outline, allies green, clans at war red, others sand (0.49) – and the houses of the NPC settlements in their faction colour (outline: their stance).
    /// </summary>
    void DrawBuildings(View v, Vector2 centre, float side)
    {
        var store = _session?.Buildings;
        int team = _ctx.LocalTeam;
        float mpp = _ctx.MetresPerPixel;
        double reach = side * 0.75 * mpp + 20;
        double hx = _ctx.CenterX, hz = _ctx.CenterZ;
        var teams = _session?.Teams;
        if (store != null)
            foreach (var b in store.All)
            {
                if (WaypointRules.IsMarker(b.Def)) continue; // posts show as waypoints
                if (Math.Abs(b.X - hx) > reach || Math.Abs(b.Z - hz) > reach) continue;
                var def = BuildingDatabase.Get(b.Def);
                if (def == null) continue;
                int bt = VillageRules.TeamOf(b);
                var kind = MinimapContentRules.BuildingKind(bt, team, bt == team ? DiplomacyStance.Alliance : teams?.Stance(team, bt) ?? DiplomacyStance.Neutral);
                var color = _ctx.SideColor(bt);
                var fp = b.GetFootprint(def);
                if (!Footprint(v, centre, side, fp.X0, fp.Z0, fp.X1, fp.Z1, b.Construction != null ? color with { A = 0.45f } : color.Darkened(kind == MinimapBuildingKind.Own ? 0.05f : 0.15f), kind == MinimapBuildingKind.Own ? OwnOutline : OtherOutline))
                    continue;
                if (kind == MinimapBuildingKind.Own) DrawnBuildings++;
                else
                {
                    DrawnForeignBuildings++;
                    DrawnForeignTeams.Add(bt);
                }
            }
        // NPC settlements (generator layout, what stands now), as on the big map's layer "Siedlungen".
        var sites = _world?.Generator?.Factions;
        var states = _session?.Factions;
        if (sites == null || states == null) return;
        foreach (var site in sites.Sites)
        {
            if (Math.Abs(site.X - hx) > reach + site.Radius || Math.Abs(site.Z - hz) > reach + site.Radius) continue;
            var st = states.Get(site.Id);
            if (st == null || st.Abandoned) continue;
            var fill = FactionView.ColorOf(site.Archetype);
            var ring = FactionView.StanceColor(FactionRules.Stance(st, team));
            foreach (var sb in site.Standing(st.Built))
            {
                var f = sb.Footprint;
                if (Footprint(v, centre, side, f.X0, f.Z0, f.X1, f.Z1, fill.Darkened(0.1f), ring)) DrawnNpcBuildings++;
            }
        }
    }

    static readonly Color OwnOutline = new(1f, 1f, 1f, 0.95f), OtherOutline = new(0f, 0f, 0f, 0.75f);

    // All footprints of a picture go to the renderer as one list of triangles: one draw call each for the filling and the outline
    // were 3 ms a frame in a town of 600 buildings. The order in the list keeps who covers whom.
    // Kept between redraws: new arrays for 600 buildings would be some 250 KB of garbage each time. The engine draws whole
    // arrays, so the unused rest of the indices is zero: triangles without an area.
    Vector2[] _shapePoints = new Vector2[768];
    Color[] _shapeColors = new Color[768];
    int[] _shapeIndices = new int[1920];
    int _shapePointCount, _shapeIndexCount;

    /// <summary>A rectangle around p with the half axes ax and az: filled (width 0) or only its edge, half of the width on each side.</summary>
    void AddRing(Vector2 p, Vector2 ax, Vector2 az, float width, Color color)
    {
        int first = _shapePointCount;
        if (_shapePointCount + 8 > _shapePoints.Length)
        {
            System.Array.Resize(ref _shapePoints, _shapePoints.Length * 2);
            System.Array.Resize(ref _shapeColors, _shapeColors.Length * 2);
        }
        if (_shapeIndexCount + 24 > _shapeIndices.Length) System.Array.Resize(ref _shapeIndices, _shapeIndices.Length * 2);
        void Corners(float grow)
        {
            var x = ax + ax.Normalized() * grow;
            var z = az + az.Normalized() * grow;
            Corner(p - x - z);
            Corner(p + x - z);
            Corner(p + x + z);
            Corner(p - x + z);
        }
        void Corner(Vector2 at)
        {
            _shapePoints[_shapePointCount] = at;
            _shapeColors[_shapePointCount++] = color;
        }
        void Triangle(int a, int b, int c)
        {
            _shapeIndices[_shapeIndexCount++] = first + a;
            _shapeIndices[_shapeIndexCount++] = first + b;
            _shapeIndices[_shapeIndexCount++] = first + c;
        }
        if (width <= 0f)
        {
            Corners(0f);
            Triangle(0, 1, 2);
            Triangle(0, 2, 3);
            return;
        }
        Corners(width * 0.5f);
        Corners(-width * 0.5f);
        for (int i = 0; i < 4; i++)
        {
            int next = (i + 1) % 4;
            Triangle(i, next, next + 4);
            Triangle(i, next + 4, i + 4);
        }
    }

    void FlushShapes(View v)
    {
        if (_shapeIndexCount > 0)
        {
            System.Array.Clear(_shapeIndices, _shapeIndexCount, _shapeIndices.Length - _shapeIndexCount);
            RenderingServer.CanvasItemAddTriangleArray(v.GetCanvasItem(), _shapeIndices, _shapePoints, _shapeColors);
        }
        _shapePointCount = _shapeIndexCount = 0;
    }

    /// <summary>A footprint (axis-aligned in the world, turned with the map) as a filled rectangle with an outline; false when outside.</summary>
    bool Footprint(View v, Vector2 centre, float side, double x0, double z0, double x1, double z1, Color fill, Color outline)
    {
        float mpp = _ctx.MetresPerPixel;
        var p = ToMini((x0 + x1) * 0.5, (z0 + z1) * 0.5, centre);
        if (!MinimapRules.Inside(p.X - centre.X, p.Y - centre.Y, side, 6f)) return false;
        float hw = Mathf.Max(3f, (float)((x1 - x0) / mpp) * 0.5f), hd = Mathf.Max(3f, (float)((z1 - z0) / mpp) * 0.5f);
        float c = MathF.Cos(_turn), s = MathF.Sin(_turn);
        var ax = new Vector2(c, s) * hw;
        var az = new Vector2(-s, c) * hd;
        AddRing(p, ax, az, 0f, fill);
        float w = outline.R > 0.5f || outline.G > 0.5f ? 1.5f : 1f;
        AddRing(p, ax, az, w, outline);
        return true;
    }

    void DrawEnemies(View v, Vector2 centre, float side)
    {
        var units = _session?.Units;
        if (units == null) return;
        var fill = MapPaint.Fill(MapSide.Enemy);
        foreach (var u in units.All)
        {
            if (!CombatRules.IsHostile(u)) continue;
            var p = ToMini(u.X, u.Z, centre);
            if (!MinimapRules.Inside(p.X - centre.X, p.Y - centre.Y, side, 2f)) continue;
            Diamond(v, p, 6f, new Color(0f, 0f, 0f, 0.85f)); // 0.49: larger, enemies were only a few pixels
            Diamond(v, p, 4.6f, u.Kind == CombatRules.Bandit ? fill.Darkened(0.25f) : fill);
            DrawnEnemies++;
        }
    }

    /// <summary>Ships drawn (tests).</summary>
    public int DrawnShips { get; private set; }

    /// <summary>0.40: ships the game knows, pointing where they sail.</summary>
    void DrawShips(View v, Vector2 centre, float side)
    {
        DrawnShips = 0;
        if (_session?.Boats is not { Count: > 0 } boats) return;
        foreach (var b in boats.All)
        {
            var p = ToMini(b.X, b.Z, centre);
            if (!MinimapRules.Inside(p.X - centre.X, p.Y - centre.Y, side, 4f)) continue;
            MapLayers.DrawShip(v, p, MinimapRules.ArrowFacing(b.Heading, _turn), b.Spec.Orderable ? b.Spec.Capacity > 4 ? 9f : 7f : 4.5f, _ctx.SideColor(b.Team), b.Team == _ctx.LocalTeam);
            DrawnShips++;
        }
    }

    void Diamond(View v, Vector2 p, float r, Color color)
    {
        _quad[0] = p + new Vector2(0f, -r);
        _quad[1] = p + new Vector2(r, 0f);
        _quad[2] = p + new Vector2(0f, r);
        _quad[3] = p + new Vector2(-r, 0f);
        v.DrawColoredPolygon(_quad, color);
    }

    void DrawWaypoints(View v, Vector2 centre, float side)
    {
        if (WaypointsOn?.Invoke() == false) return;
        var store = Waypoints?.Invoke();
        if (store == null || store.Count == 0) return;
        string me = GameSettings.Current.MyId;
        long target = Target?.Invoke() ?? 0;
        Waypoint targetWp = null;
        foreach (var w in store.All)
        {
            if (w.Id == target)
            {
                targetWp = w;
                continue;
            }
            var p = ToMini(w.X, w.Z, centre);
            if (!MinimapRules.Inside(p.X - centre.X, p.Y - centre.Y, side, 4f)) continue;
            WaypointIcons.DrawBadge(v, p, 5f, w.Icon, WaypointIcons.ColorOf(w.Color), w.Owner == me);
            DrawnWaypoints.Add(w.Id);
        }
        if (targetWp == null) return;
        // The target: always drawn, on the rim when outside, with a ring.
        var at = ToMini(targetWp.X, targetWp.Z, centre);
        var (rx, ry) = MinimapRules.OnRim(at.X - centre.X, at.Y - centre.Y, side, 9f);
        var tp = centre + new Vector2(rx, ry);
        var col = WaypointIcons.ColorOf(targetWp.Color);
        v.DrawArc(tp, 9.5f, 0f, Mathf.Tau, 24, UiTheme.Warning, 2f, true);
        WaypointIcons.DrawBadge(v, tp, 6f, targetWp.Icon, col, targetWp.Owner == me);
        DrawnWaypoints.Add(targetWp.Id);
    }

    void DrawPlayers(View v, Vector2 centre, float side)
    {
        var remotes = _world?.Remotes;
        if (remotes == null) return;
        foreach (int id in remotes.NetIds)
        {
            var rp = remotes.Get(id);
            if (rp == null || !rp.HasState) continue;
            var p = ToMini(rp.WorldX, rp.WorldZ, centre);
            if (!MinimapRules.Inside(p.X - centre.X, p.Y - centre.Y, side, 2f)) continue;
            DrawArrow(v, p, MinimapRules.ArrowFacing(rp.Facing, _turn), CharacterModel.TunicColor(rp.Info?.ColorIndex ?? 0), 6f, Colors.White);
            DrawnPlayers++;
            DrawnPlayerNames.Add(rp.Info?.Name ?? "");
        }
    }

    /// <summary>An arrow along the facing (0 = north = up when not turned) with a white outline (no allocations).</summary>
    void DrawArrow(View v, Vector2 p, float facing, Color color, float size, Color outline)
    {
        var fwd = new Vector2(-Mathf.Sin(facing), -Mathf.Cos(facing));
        var sideV = new Vector2(-fwd.Y, fwd.X);
        _quad[0] = p + fwd * size;
        _quad[1] = p - fwd * size * 0.6f + sideV * size * 0.7f;
        _quad[2] = p - fwd * size * 0.25f;
        _quad[3] = p - fwd * size * 0.6f - sideV * size * 0.7f;
        // Two triangles (the arrow is concave).
        _tri[0] = _quad[0];
        _tri[1] = _quad[1];
        _tri[2] = _quad[2];
        v.DrawColoredPolygon(_tri, color);
        _tri[1] = _quad[2];
        _tri[2] = _quad[3];
        v.DrawColoredPolygon(_tri, color);
        _outline[0] = _quad[0];
        _outline[1] = _quad[1];
        _outline[2] = _quad[2];
        _outline[3] = _quad[3];
        _outline[4] = _quad[0];
        v.DrawPolyline(_outline, outline, 1.5f, true);
    }

    // ---------------------------------------------------------------- input

    void MapInput(View v, InputEvent e)
    {
        if (e is not InputEventMouseButton { Pressed: true } mb) return;
        if (mb.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown)
        {
            ZoomStep(mb.ButtonIndex == MouseButton.WheelUp);
            v.AcceptEvent();
        }
        else if (mb.ButtonIndex == MouseButton.Left)
        {
            var (x, z) = WorldAt(mb.Position);
            Clicked?.Invoke(x, z);
            v.AcceptEvent();
        }
        else if (mb.ButtonIndex == MouseButton.Right) // 0.42: the selection (else the hero) goes there
        {
            RightClickAt(mb.Position);
            v.AcceptEvent();
        }
    }

    /// <summary>0.42: a right click at a local map position: the selected units walk there, else the hero (UnitControlMap.cs).</summary>
    public MapOrderResult RightClickAt(Vector2 local)
    {
        var (x, z) = WorldAt(local);
        var r = _world?.Units?.OrderFromMap(x, z, Input.IsKeyPressed(Key.Shift)) ?? MapOrderResult.None;
        if (r != MapOrderResult.None) _redraw = 0;
        return r;
    }

    /// <summary>World position under a point of the map (local coordinates of the map).</summary>
    public (double X, double Z) WorldAt(Vector2 local)
    {
        var c = _view.Size * 0.5f;
        var (dx, dz) = MinimapRules.ToWorld(local.X - c.X, local.Y - c.Y, _ctx.MetresPerPixel, _turn);
        return (_ctx.CenterX + dx, _ctx.CenterZ + dz);
    }

    /// <summary>0.42: the world place under the mouse while it is over the map (signals), or null.</summary>
    public (double X, double Z)? MouseWorld()
    {
        if (!_view.IsVisibleInTree()) return null;
        var local = _view.GetLocalMousePosition();
        return new Rect2(Vector2.Zero, _view.Size).HasPoint(local) ? WorldAt(local) : null;
    }

    /// <summary>0.42 (Main.BindPings): the signals to draw: place, kind, 0..1 pulse.</summary>
    public Func<IEnumerable<(double X, double Z, Gnomeworks.Game.PingKind Kind, float Pulse)>> Pings { get; set; }
    /// <summary>0.42: signals drawn in the last redraw (tests).</summary>
    public int DrawnPings { get; private set; }

    void DrawPings(View v, Vector2 centre, float side)
    {
        DrawnPings = 0;
        if (Pings == null) return;
        foreach (var (x, z, kind, pulse) in Pings())
        {
            var p = ToMini(x, z, centre);
            if (!MinimapRules.Inside(p.X - centre.X, p.Y - centre.Y, side, 6f))
            {
                var (rx, ry) = MinimapRules.OnRim(p.X - centre.X, p.Y - centre.Y, side, 9f);
                p = centre + new Vector2(rx, ry);
            }
            else v.DrawArc(p, 8f + pulse * 10f, 0f, Mathf.Tau, 24, PingIcons.ColorOf(kind) with { A = 1f - pulse }, 2f, true);
            PingIcons.DrawBadge(v, p, 6.5f, kind);
            DrawnPings++;
        }
    }

    /// <summary>Tests: a click at a local map position (as the mouse would).</summary>
    public void ClickAt(Vector2 local)
    {
        var (x, z) = WorldAt(local);
        Clicked?.Invoke(x, z);
    }

    /// <summary>The option "Minikarte anzeigen" was switched with the key (true = on).</summary>
    public event Action<bool> Toggled;

    public override void _UnhandledInput(InputEvent e)
    {
        if (!e.IsActionPressed("toggle_minimap") || e.IsEcho() || Playing?.Invoke() != true) return;
        ToggleShown();
        GetViewport().SetInputAsHandled();
    }

    /// <summary>Key N: the minimap on or off (kept in the settings).</summary>
    public void ToggleShown()
    {
        var s = GameSettings.Current;
        s.ShowMinimap = !s.ShowMinimap;
        s.Save();
        AudioManager.Play(Sfx.UiClick);
        _redraw = 0;
        Toggled?.Invoke(s.ShowMinimap);
    }

    /// <summary>Tests: redraw at the next frame.</summary>
    public void RedrawNow() => _redraw = 0;
}
