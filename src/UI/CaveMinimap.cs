using System;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.World;

namespace ModularSandbox.UI;

/// <summary>
/// 0.34 cave minimap ("Höhlenkarte"): underground it takes the place of the corner minimap (same spot below the compass,
/// same size, same switch "Minikarte anzeigen" / key N). It shows only what this player has explored of the cave
/// (CaveView.ExploredOf, filled by the authority's CaveMapEvent; saved per player and cave): floor light, rock dark,
/// the rest black. The exit is always marked (green, on the rim when it is far), the chest once its cell was seen,
/// other heroes in the cave and the own hero arrow in the middle. North up or turned with the view like the minimap.
/// Created by Main.BindCaves as child "CaveMinimap" of the HUD.
/// </summary>
public partial class CaveMinimap : Control
{
    public const string Title = "Höhlenkarte";
    /// <summary>Metres per pixel (a cave is about 80 m wide).</summary>
    public const float MetresPerPixel = 0.4f;
    const double RedrawSeconds = 1.0 / 8;

    sealed partial class View : Control
    {
        public CaveMinimap Map;
        public override void _Draw() => Map.DrawMap(this);
    }

    readonly View _view;
    readonly Label _title;
    readonly Vector2[] _tri = new Vector2[3];
    WorldView _world;
    CaveView _caves;
    double _redraw;
    float _turn;

    /// <summary>Main: the game is running (no menu, no overlay).</summary>
    public Func<bool> Playing { get; set; }

    /// <summary>Shown now (tests).</summary>
    public bool Shown => Visible;
    public int Redraws { get; private set; }
    /// <summary>Explored cells drawn by the last redraw (tests).</summary>
    public int DrawnCells { get; private set; }
    /// <summary>The exit mark of the last redraw: inside the map (true) or on its rim (tests).</summary>
    public bool ExitInside { get; private set; }
    public bool ExitDrawn { get; private set; }
    public int DrawnPlayers { get; private set; }
    public Rect2 MapRect => Visible ? _view.GetGlobalRect() : new Rect2();

    public static CaveMinimap Find(Control hud) => hud?.GetNodeOrNull<CaveMinimap>("CaveMinimap");

    public static CaveMinimap Ensure(Control hud, WorldView world, CaveView caves)
    {
        var m = Find(hud);
        if (m == null)
        {
            m = new CaveMinimap { Name = "CaveMinimap" };
            hud.AddChild(m);
        }
        m._world = world;
        m._caves = caves;
        m._redraw = 0;
        return m;
    }

    public CaveMinimap()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.TopRight);
        GrowHorizontal = GrowDirection.Begin;
        _view = new View { Map = this, Name = "View", ClipContents = true, MouseFilter = MouseFilterEnum.Ignore };
        AddChild(_view);
        _title = new Label { Name = "Title", Text = Title, MouseFilter = MouseFilterEnum.Ignore };
        _title.AddThemeFontSizeOverride("font_size", 12);
        _title.AddThemeColorOverride("font_color", new Color(0.85f, 0.8f, 0.7f));
        _title.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.9f));
        _title.AddThemeConstantOverride("outline_size", 4);
        _title.Position = new Vector2(6, 3);
        _view.AddChild(_title);
        Visible = false;
    }

    public override void _ExitTree()
    {
        if (Visible) HudColumn.ReportMinimap(0);
    }

    CaveSite Site()
    {
        if (_world == null || !IsInstanceValid(_world) || _world.Player == null || _caves == null || !IsInstanceValid(_caves)) return null;
        return _caves.HeroCave >= 0 ? _world.Generator?.Caves?.Get(_caves.HeroCave) : null;
    }

    public override void _Process(double delta)
    {
        var site = Site();
        bool show = site != null && GameSettings.Current.ShowMinimap && (Playing?.Invoke() ?? false);
        if (Visible != show)
        {
            Visible = show;
            if (!show) HudColumn.ReportMinimap(0);
            _redraw = 0;
        }
        if (!show) return;
        Layout();
        _redraw -= delta;
        if (_redraw > 0) return;
        _redraw = RedrawSeconds;
        _view.QueueRedraw();
    }

    void Layout()
    {
        var hud = GetParent() as Control;
        float size = MinimapRules.Size(hud?.Size.Y ?? GetViewportRect().Size.Y);
        float top = GameSettings.Current.ShowFps ? HudColumn.Top : HudColumn.CompassBottom + HudColumn.Gap;
        OffsetRight = -20;
        OffsetLeft = -20 - size;
        OffsetTop = top;
        OffsetBottom = top + size;
        _view.Position = Vector2.Zero;
        _view.Size = new Vector2(size, size);
        HudColumn.ReportMinimap(top + size);
    }

    /// <summary>Tests: redraw at the next frame.</summary>
    public void RedrawNow() => _redraw = 0;

    Vector2 ToMini(double x, double z, double hx, double hz, Vector2 centre)
    {
        var (px, py) = MinimapRules.ToMap(x - hx, z - hz, MetresPerPixel, _turn);
        return centre + new Vector2(px, py);
    }

    void DrawMap(View v)
    {
        Redraws++;
        DrawnCells = DrawnPlayers = 0;
        ExitDrawn = ExitInside = false;
        var size = v.Size;
        var centre = size * 0.5f;
        v.DrawRect(new Rect2(Vector2.Zero, size), new Color(0.02f, 0.02f, 0.03f, 0.94f));
        var site = Site();
        var hero = _world?.Player;
        if (site == null || hero == null) return;
        _turn = MinimapRules.Turn(GameSettings.Current.MinimapNorthUp, _world.Rig?.Yaw ?? 0f);
        double hx = hero.WorldX, hz = hero.WorldZ;
        var lay = site.Layout;
        var bits = _caves.ExploredOf(site.Id);

        // Explored cells, drawn unturned around the hero and turned as a whole.
        float cellPx = site.Cell / MetresPerPixel;
        v.DrawSetTransformMatrix(new Transform2D(_turn, centre));
        var floor = new Color(0.56f, 0.5f, 0.42f);
        var rock = new Color(0.24f, 0.21f, 0.2f);
        double reach = size.X * 0.75 * MetresPerPixel + site.Cell;
        if (bits != null)
            for (int cz = 0; cz < lay.Depth; cz++)
            for (int cx = 0; cx < lay.Width; cx++)
            {
                if (!CaveMapRules.Has(bits, cz * lay.Width + cx)) continue;
                var (wx, wz) = site.World(cx, cz);
                if (Math.Abs(wx + site.Cell * 0.5 - hx) > reach || Math.Abs(wz + site.Cell * 0.5 - hz) > reach) continue;
                var at = new Vector2((float)((wx - hx) / MetresPerPixel), (float)((wz - hz) / MetresPerPixel));
                v.DrawRect(new Rect2(at, new Vector2(cellPx + 0.4f, cellPx + 0.4f)), lay.IsFloor(cx, cz) ? floor : rock);
                DrawnCells++;
            }
        v.DrawSetTransformMatrix(Transform2D.Identity);

        // The chest once seen.
        var (chx, chz) = site.ChestPos;
        var (ccx, ccz) = site.CellOf(chx, chz);
        if (CaveMapRules.Explored(lay, bits, ccx, ccz))
        {
            var c = ToMini(chx, chz, hx, hz, centre);
            if (MinimapRules.Inside(c.X - centre.X, c.Y - centre.Y, size.X, 4f))
            {
                v.DrawRect(new Rect2(c - new Vector2(4.5f, 3.5f), new Vector2(9, 7)), new Color(0.85f, 0.65f, 0.2f));
                v.DrawRect(new Rect2(c - new Vector2(4.5f, 3.5f), new Vector2(9, 7)), new Color(0, 0, 0, 0.9f), false, 1.2f);
            }
        }

        // The exit: always marked (on the rim when far).
        var (ex, ez) = site.ExitPos;
        var e = ToMini(ex, ez, hx, hz, centre);
        ExitInside = MinimapRules.Inside(e.X - centre.X, e.Y - centre.Y, size.X, 8f);
        if (!ExitInside)
        {
            var (rx, ry) = MinimapRules.OnRim(e.X - centre.X, e.Y - centre.Y, size.X, 9f);
            e = centre + new Vector2(rx, ry);
        }
        var green = new Color(0.4f, 0.95f, 0.45f);
        v.DrawCircle(e, 7.5f, new Color(0f, 0f, 0f, 0.85f));
        v.DrawCircle(e, 6f, green);
        _tri[0] = e + new Vector2(0, -4.5f);
        _tri[1] = e + new Vector2(3.8f, 1.5f);
        _tri[2] = e + new Vector2(-3.8f, 1.5f);
        v.DrawColoredPolygon(_tri, new Color(0.05f, 0.15f, 0.05f)); // "up and out"
        v.DrawRect(new Rect2(e + new Vector2(-1.2f, 1.2f), new Vector2(2.4f, 3f)), new Color(0.05f, 0.15f, 0.05f));
        ExitDrawn = true;

        // Other heroes in this cave.
        var remotes = _world.Remotes;
        if (remotes != null)
            foreach (int id in remotes.NetIds)
            {
                var rp = remotes.Get(id);
                if (rp == null || !rp.HasState || !site.Contains(rp.WorldX, rp.WorldZ)) continue;
                var p = ToMini(rp.WorldX, rp.WorldZ, hx, hz, centre);
                if (!MinimapRules.Inside(p.X - centre.X, p.Y - centre.Y, size.X, 2f)) continue;
                DrawArrow(v, p, MinimapRules.ArrowFacing(rp.Facing, _turn), CharacterModel.TunicColor(rp.Info?.ColorIndex ?? 0), 6f);
                DrawnPlayers++;
            }

        // The hero in the middle, north mark, frame.
        DrawArrow(v, centre, MinimapRules.ArrowFacing(hero.Facing, _turn), UiTheme.Warning, 8.5f);
        var font = ThemeDB.FallbackFont;
        if (_turn != 0f && font != null)
        {
            var (nx, ny) = MinimapRules.OnRim(MathF.Sin(_turn) * 1000f, -MathF.Cos(_turn) * 1000f, size.X, 9f);
            var at = centre + new Vector2(nx - 4.5f, ny + 5f);
            v.DrawStringOutline(font, at, "N", HorizontalAlignment.Left, -1, 13, 4, Colors.Black);
            v.DrawString(font, at, "N", HorizontalAlignment.Left, -1, 13, new Color(0.95f, 0.45f, 0.4f));
        }
        v.DrawRect(new Rect2(Vector2.Zero, size), new Color(0.9f, 0.75f, 0.5f, 0.35f), false, 1.5f);
    }

    void DrawArrow(View v, Vector2 p, float facing, Color color, float size)
    {
        var fwd = new Vector2(-Mathf.Sin(facing), -Mathf.Cos(facing));
        var side = new Vector2(-fwd.Y, fwd.X);
        var tip = p + fwd * size;
        var left = p - fwd * size * 0.6f + side * size * 0.7f;
        var notch = p - fwd * size * 0.25f;
        var right = p - fwd * size * 0.6f - side * size * 0.7f;
        _tri[0] = tip;
        _tri[1] = left;
        _tri[2] = notch;
        v.DrawColoredPolygon(_tri, color);
        _tri[1] = notch;
        _tri[2] = right;
        v.DrawColoredPolygon(_tri, color);
        v.DrawPolyline(new[] { tip, left, notch, right, tip }, new Color(0f, 0f, 0f, 0.9f), 1.2f);
    }
}
