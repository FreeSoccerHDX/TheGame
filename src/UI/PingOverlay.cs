using System;
using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>0.42: the symbols of the signal kinds (wheel, markers, map and minimap draw the same).</summary>
public static class PingIcons
{
    public static Color ColorOf(PingKind kind)
    {
        var (r, g, b) = PingRules.Rgb(kind);
        return new Color(r, g, b);
    }

    /// <summary>A round badge of radius <paramref name="r"/> with the kind's symbol (dark rim, coloured disc, white symbol).</summary>
    public static void DrawBadge(CanvasItem c, Vector2 at, float r, PingKind kind, float alpha = 1f)
    {
        var col = ColorOf(kind) with { A = alpha };
        c.DrawCircle(at, r + 2f, new Color(0f, 0f, 0f, 0.8f * alpha));
        c.DrawCircle(at, r, col);
        DrawSymbol(c, at, r * 0.62f, kind, new Color(1f, 1f, 1f, alpha), new Color(0.08f, 0.05f, 0.03f, 0.9f * alpha));
    }

    /// <summary>The symbol alone in <paramref name="s"/> (half size).</summary>
    public static void DrawSymbol(CanvasItem c, Vector2 at, float s, PingKind kind, Color fg, Color shade)
    {
        float w = Mathf.Max(1.5f, s * 0.32f);
        switch (kind)
        {
            case PingKind.Here: // a map pin
                c.DrawCircle(at + new Vector2(0, -s * 0.3f), s * 0.55f, fg);
                c.DrawColoredPolygon(new[] { at + new Vector2(-s * 0.48f, -s * 0.1f), at + new Vector2(s * 0.48f, -s * 0.1f), at + new Vector2(0, s * 0.95f) }, fg);
                c.DrawCircle(at + new Vector2(0, -s * 0.3f), s * 0.22f, shade);
                break;
            case PingKind.Danger: // a warning triangle with "!"
                c.DrawColoredPolygon(new[] { at + new Vector2(0, -s), at + new Vector2(s * 0.98f, s * 0.78f), at + new Vector2(-s * 0.98f, s * 0.78f) }, fg);
                c.DrawLine(at + new Vector2(0, -s * 0.38f), at + new Vector2(0, s * 0.22f), shade, w * 0.8f);
                c.DrawCircle(at + new Vector2(0, s * 0.5f), w * 0.45f, shade);
                break;
            case PingKind.Attack: // crossed swords
                c.DrawLine(at + new Vector2(-s, -s), at + new Vector2(s * 0.8f, s * 0.8f), fg, w);
                c.DrawLine(at + new Vector2(s, -s), at + new Vector2(-s * 0.8f, s * 0.8f), fg, w);
                c.DrawLine(at + new Vector2(s * 0.25f, s * 0.75f), at + new Vector2(s * 0.75f, s * 0.25f), fg, w);
                c.DrawLine(at + new Vector2(-s * 0.25f, s * 0.75f), at + new Vector2(-s * 0.75f, s * 0.25f), fg, w);
                break;
            case PingKind.Defend: // a shield
                c.DrawColoredPolygon(new[]
                {
                    at + new Vector2(-s * 0.85f, -s * 0.85f), at + new Vector2(s * 0.85f, -s * 0.85f), at + new Vector2(s * 0.8f, s * 0.1f),
                    at + new Vector2(0, s), at + new Vector2(-s * 0.8f, s * 0.1f),
                }, fg);
                c.DrawLine(at + new Vector2(0, -s * 0.6f), at + new Vector2(0, s * 0.65f), shade, w * 0.6f);
                break;
            case PingKind.Resources: // a gem
                c.DrawColoredPolygon(new[] { at + new Vector2(0, -s), at + new Vector2(s * 0.8f, -s * 0.15f), at + new Vector2(0, s), at + new Vector2(-s * 0.8f, -s * 0.15f) }, fg);
                c.DrawLine(at + new Vector2(-s * 0.8f, -s * 0.15f), at + new Vector2(s * 0.8f, -s * 0.15f), shade, w * 0.45f);
                break;
            default: // Hilfe: a cross in a ring
                c.DrawArc(at, s * 0.9f, 0, Mathf.Tau, 24, fg, w * 0.7f, true);
                c.DrawLine(at + new Vector2(-s * 0.5f, 0), at + new Vector2(s * 0.5f, 0), fg, w);
                c.DrawLine(at + new Vector2(0, -s * 0.5f), at + new Vector2(0, s * 0.5f), fg, w);
                break;
        }
    }
}

/// <summary>
/// 0.42 signals on screen (created by Main.BindPings as child "Pings" of the HUD, below the windows):
/// <list type="bullet">
/// <item>the markers of the signals the server sent (PingEvent): a badge with the kind, a pulsing ring, the name and the
/// distance at the spot in the world, or an arrow at the screen edge pointing there when it is off screen;</item>
/// <item>the key "ping": a tap sets the standard signal at the mouse (first person: the crosshair; over the map or the
/// minimap: that place), holding it opens the wheel at the mouse; moving the mouse picks a kind, letting go (or a left
/// click) sets it, a right click or Esc cancels. Ping key + left click sets the standard signal at the clicked spot.</item>
/// </list>
/// </summary>
public partial class PingOverlay : Control
{
    public sealed class Active
    {
        public int NetId;
        public string Name;
        public PingKind Kind;
        public double X, Z;
        public float Height = float.NaN;
        public long Tick;
        public double Age;
    }

    public const float WheelRadius = 150f, WheelDeadZone = 30f;
    /// <summary>0.52.1: the disc, and how far from its centre the middle of a symbol with its name lies (every name stays inside its own sector).</summary>
    const float WheelDisc = WheelRadius + 22f, WheelItems = 108f;

    WorldView _world;
    readonly List<Active> _pings = new();

    /// <summary>Main: may the player use the key now (playing, no menu, no chat input)?</summary>
    public Func<bool> CanUse { get; set; }
    /// <summary>Main: the mouse is captured (first person): signals aim at the crosshair, the wheel follows mouse motion.</summary>
    public Func<bool> Captured { get; set; }
    /// <summary>Main: the world place under the mouse on the map or the minimap, or null.</summary>
    public Func<(double X, double Z)?> MapTarget { get; set; }
    /// <summary>Main: sends the signal (PingCommand).</summary>
    public Action<PingKind, double, double> Send { get; set; }
    /// <summary>Main: the simulation tick of the world this game sees (signals expire after PingRules.LifeSeconds of it); -1 = none.</summary>
    public Func<long> NowTick { get; set; }
    /// <summary>Main: whether a signal at (x, z) shows in the world now (same cave as the hero, or both outside).</summary>
    public Func<double, double, bool> ShowAt { get; set; }

    /// <summary>Signals shown now (tests, map and minimap layers).</summary>
    public IReadOnlyList<Active> Pings => _pings;
    /// <summary>The wheel is open (tests) and the kind under the pointer (-1 = none).</summary>
    public bool WheelOpen => _wheel;
    public int WheelSelected => _selected;
    /// <summary>Markers drawn in the world and arrows at the screen edge in the last frame (tests).</summary>
    public int DrawnMarkers { get; private set; }
    public int DrawnArrows { get; private set; }

    bool _holding, _wheel, _simHold;
    ulong _pressMsec;
    (double X, double Z)? _target;
    Vector2 _centre, _virtual;
    int _selected = -1;

    public static PingOverlay Ensure(Control hud, WorldView world)
    {
        var o = hud.GetNodeOrNull<PingOverlay>("Pings");
        if (o == null)
        {
            o = new PingOverlay { Name = "Pings" };
            hud.AddChild(o);
            HudOrder.BelowWindows(hud, o);
        }
        o._world = world;
        o._pings.Clear();
        o.CloseWheel();
        return o;
    }

    public static PingOverlay Find(Control hud) => hud?.GetNodeOrNull<PingOverlay>("Pings");

    public PingOverlay()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
    }

    /// <summary>A signal from the server (PingEvent).</summary>
    public Active Add(int netId, string name, PingKind kind, double x, double z, long tick)
    {
        // A player's new signal of the same kind close to his last one replaces it (no stacks of the same marker).
        _pings.RemoveAll(p => p.NetId == netId && p.Kind == kind && Math.Abs(p.X - x) < 3 && Math.Abs(p.Z - z) < 3);
        var a = new Active { NetId = netId, Name = name ?? "", Kind = kind, X = x, Z = z, Tick = tick };
        _pings.Add(a);
        if (_pings.Count > 24) _pings.RemoveAt(0);
        QueueRedraw();
        return a;
    }

    /// <summary>Seconds a signal has been shown (simulation ticks of the world; the frame time where there is no simulation).</summary>
    double AgeOf(Active a)
    {
        long now = NowTick?.Invoke() ?? -1;
        return now >= 0 && a.Tick >= 0 && now >= a.Tick ? (now - a.Tick) / (double)Net.GameAuthority.TickRate : a.Age;
    }

    // ---------------------------------------------------------------- key and wheel

    public override void _UnhandledInput(InputEvent e)
    {
        if (!e.IsActionPressed("ping") || e.IsEcho() || _holding || CanUse?.Invoke() != true) return;
        GetViewport().SetInputAsHandled();
        _target = TargetAt(PointerNow());
        _holding = _target != null;
        _pressMsec = Time.GetTicksMsec();
    }

    public override void _Input(InputEvent e)
    {
        if (!_holding) return;
        if (e is InputEventMouseMotion mm && _wheel && Captured?.Invoke() == true)
        {
            _virtual += mm.Relative;
            if (_virtual.Length() > WheelRadius) _virtual = _virtual.Normalized() * WheelRadius;
            GetViewport().SetInputAsHandled(); // the view does not turn while the wheel is open
            QueueRedraw();
            return;
        }
        if (e is InputEventMouseButton { Pressed: true } mb)
        {
            if (mb.ButtonIndex == MouseButton.Left)
            {
                if (_wheel) Finish(_selected);
                else
                {
                    var at = TargetAt(Captured?.Invoke() == true ? Centre() : mb.Position);
                    if (at != null) _target = at;
                    Finish((int)PingRules.Standard); // ping key + click: the standard signal there
                }
                GetViewport().SetInputAsHandled();
            }
            else if (mb.ButtonIndex == MouseButton.Right)
            {
                CloseWheel();
                GetViewport().SetInputAsHandled();
            }
            return;
        }
        if (e.IsActionPressed("ui_cancel"))
        {
            CloseWheel();
            GetViewport().SetInputAsHandled();
        }
    }

    Vector2 Centre() => GetViewportRect().Size * 0.5f;

    Vector2 PointerNow() => Captured?.Invoke() == true ? Centre() : GetViewport().GetMousePosition();

    /// <summary>The world place a signal at a screen point marks: map/minimap under the mouse, else the ground there, else the hero.</summary>
    (double X, double Z)? TargetAt(Vector2 screen)
    {
        if (Captured?.Invoke() != true && MapTarget?.Invoke() is { } m) return m;
        var w = _world;
        if (w == null || !IsInstanceValid(w) || w.Rig == null) return null;
        if (w.PickGround(screen, out double x, out double z)) return (x, z);
        return w.Player != null ? (w.Player.WorldX, w.Player.WorldZ) : null;
    }

    /// <summary>Tests: the key as a player uses it. kind &lt; 0: a tap (standard signal); else the wheel with that kind picked.</summary>
    public bool Simulate(Vector2 screen, int kind)
    {
        _target = TargetAt(screen);
        if (_target == null) return false;
        _holding = true;
        if (kind < 0)
        {
            Finish((int)PingRules.Standard);
            return true;
        }
        OpenWheel(screen);
        var (dx, dy) = PingRules.SectorDir(kind);
        Point(new Vector2((float)dx, (float)dy) * (WheelRadius * 0.7f));
        Finish(_selected);
        return true;
    }

    /// <summary>Tests: opens the wheel at a screen point and moves the pointer by an offset (no signal yet).</summary>
    public void SimulateWheel(Vector2 screen, Vector2 offset)
    {
        _target = TargetAt(screen);
        _holding = _target != null;
        if (!_holding) return;
        _simHold = true; // held until CloseWheel (no real key)
        OpenWheel(screen);
        Point(offset);
    }

    void Point(Vector2 offset)
    {
        _virtual = offset;
        _selected = PingRules.SectorAt(offset.X, offset.Y, WheelDeadZone);
    }

    void OpenWheel(Vector2 at)
    {
        var size = GetViewportRect().Size;
        float m = WheelRadius + 40f;
        _centre = new Vector2(Mathf.Clamp(at.X, m, Mathf.Max(m, size.X - m)), Mathf.Clamp(at.Y, m, Mathf.Max(m, size.Y - m)));
        _virtual = Vector2.Zero;
        _selected = -1;
        _wheel = true;
        QueueRedraw();
    }

    void Finish(int kind)
    {
        var t = _target;
        CloseWheel();
        if (t is { } at && PingRules.Valid(kind)) Send?.Invoke((PingKind)kind, at.X, at.Z);
    }

    public void CloseWheel()
    {
        _holding = _wheel = _simHold = false;
        _selected = -1;
        _target = null;
        QueueRedraw();
    }

    public override void _Process(double delta)
    {
        for (int i = _pings.Count - 1; i >= 0; i--)
        {
            _pings[i].Age += delta;
            if (AgeOf(_pings[i]) >= PingRules.LifeSeconds) _pings.RemoveAt(i);
        }
        if (_holding)
        {
            if (CanUse?.Invoke() != true) CloseWheel();
            else if (!_simHold && !Input.IsActionPressed("ping"))
            {
                if (_wheel) Finish(_selected);
                else Finish((int)PingRules.Standard);
            }
            else
            {
                if (!_wheel && (Time.GetTicksMsec() - _pressMsec) / 1000.0 >= PingRules.HoldSeconds) OpenWheel(PointerNow());
                if (_wheel && !_simHold)
                {
                    var off = Captured?.Invoke() == true ? _virtual : GetViewport().GetMousePosition() - _centre;
                    _selected = PingRules.SectorAt(off.X, off.Y, WheelDeadZone);
                    _virtual = off;
                }
            }
        }
        if (_pings.Count > 0 || _wheel || DrawnMarkers + DrawnArrows > 0) QueueRedraw();
    }

    // ---------------------------------------------------------------- drawing

    public override void _Draw()
    {
        int markers = 0, arrows = 0;
        var w = _world;
        var cam = w != null && IsInstanceValid(w) ? w.Rig?.Camera : null;
        var size = GetViewportRect().Size;
        var font = ThemeDB.FallbackFont;
        if (cam != null && cam.IsInsideTree() && w.Player != null) // not while the world is being closed
            foreach (var a in _pings)
            {
                if (ShowAt?.Invoke(a.X, a.Z) == false) continue;
                double age = AgeOf(a);
                float alpha = (float)Math.Clamp((PingRules.LifeSeconds - age) / 1.5, 0, 1);
                if (float.IsNaN(a.Height)) a.Height = Mathf.Max(w.Player.GroundAt(a.X, a.Z), 0f);
                var at = new Vector3((float)(a.X - w.OriginX), a.Height + 1.4f, (float)(a.Z - w.OriginZ));
                bool behind = cam.IsPositionBehind(at);
                var p = cam.UnprojectPosition(at);
                const float margin = 34f;
                var col = PingIcons.ColorOf(a.Kind);
                double dx = a.X - w.Player.WorldX, dz = a.Z - w.Player.WorldZ;
                string dist = PingRules.DistanceText(Math.Sqrt(dx * dx + dz * dz));
                if (!behind && p.X >= margin && p.Y >= margin && p.X <= size.X - margin && p.Y <= size.Y - margin)
                {
                    markers++;
                    float pulse = (float)((age * 1.4) % 1.0);
                    DrawArc(p, 16f + pulse * 26f, 0, Mathf.Tau, 32, col with { A = (1f - pulse) * 0.8f * alpha }, 3f, true);
                    DrawLine(p + new Vector2(0, 15f), p + new Vector2(0, 34f), new Color(0, 0, 0, 0.6f * alpha), 3f);
                    DrawLine(p + new Vector2(0, 15f), p + new Vector2(0, 34f), col with { A = alpha }, 1.5f);
                    PingIcons.DrawBadge(this, p, 14f, a.Kind, alpha);
                    if (font != null)
                    {
                        string text = $"{a.Name}: {L.T(PingRules.Label(a.Kind))}";
                        var tp = p + new Vector2(20f, -2f);
                        DrawStringOutline(font, tp, text, HorizontalAlignment.Left, -1, 15, 5, new Color(0, 0, 0, 0.85f * alpha));
                        DrawString(font, tp, text, HorizontalAlignment.Left, -1, 15, col.Lightened(0.35f) with { A = alpha });
                        var dp = p + new Vector2(20f, 15f);
                        DrawStringOutline(font, dp, dist, HorizontalAlignment.Left, -1, 14, 4, new Color(0, 0, 0, 0.8f * alpha));
                        DrawString(font, dp, dist, HorizontalAlignment.Left, -1, 14, new Color(1, 1, 1, 0.85f * alpha));
                    }
                    continue;
                }
                // Off screen: an arrow at the edge towards it.
                arrows++;
                var mid = size * 0.5f;
                var dir = behind ? mid - p : p - mid;
                if (dir.LengthSquared() < 1f) dir = new Vector2(0, -1);
                dir = dir.Normalized();
                float kx = dir.X != 0 ? (mid.X - margin - 6f) / Mathf.Abs(dir.X) : float.MaxValue;
                float ky = dir.Y != 0 ? (mid.Y - margin - 6f) / Mathf.Abs(dir.Y) : float.MaxValue;
                var edge = mid + dir * Mathf.Min(kx, ky);
                var side = new Vector2(-dir.Y, dir.X);
                var tip = edge + dir * 18f;
                DrawColoredPolygon(new[] { tip + dir * 2f, edge + side * 13f - dir * 2f, edge - side * 13f - dir * 2f }, new Color(0, 0, 0, 0.8f * alpha));
                DrawColoredPolygon(new[] { tip, edge + side * 10f, edge - side * 10f }, col with { A = alpha });
                var badge = edge - dir * 16f;
                PingIcons.DrawBadge(this, badge, 12f, a.Kind, alpha);
                if (font != null)
                {
                    var dp = badge + new Vector2(-14f, 28f);
                    DrawStringOutline(font, dp, dist, HorizontalAlignment.Left, -1, 14, 4, new Color(0, 0, 0, 0.8f * alpha));
                    DrawString(font, dp, dist, HorizontalAlignment.Left, -1, 14, new Color(1, 1, 1, 0.9f * alpha));
                }
            }
        DrawnMarkers = markers;
        DrawnArrows = arrows;
        if (_wheel) DrawWheel(font);
    }

    void DrawWheel(Font font)
    {
        var c = _centre;
        int n = PingRules.Count;
        float step = Mathf.Tau / n;
        static Vector2 At(float a) => new(Mathf.Cos(a), Mathf.Sin(a));
        DrawCircle(c, WheelDisc, new Color(0.03f, 0.06f, 0.08f, 0.8f), true, -1f, true);
        // Below everything: the picked sector lit, then all separators; symbols and names on top of them.
        if (_selected >= 0 && _selected < n)
        {
            var col = PingIcons.ColorOf((PingKind)_selected);
            float a0 = -Mathf.Pi / 2 + _selected * step - step / 2;
            var pts = new List<Vector2>();
            for (int i = 0; i <= 24; i++) pts.Add(c + At(a0 + step * i / 24f) * WheelDisc);
            for (int i = 8; i >= 0; i--) pts.Add(c + At(a0 + step * i / 8f) * WheelDeadZone);
            DrawColoredPolygon(pts.ToArray(), col with { A = 0.35f });
            DrawArc(c, WheelDisc - 2f, a0, a0 + step, 24, col, 4f, true);
        }
        for (int k = 0; k < n; k++)
        {
            var dir = At(-Mathf.Pi / 2 + k * step - step / 2);
            DrawLine(c + dir * WheelDeadZone, c + dir * WheelDisc, new Color(1, 1, 1, 0.18f), 1.5f, true);
        }
        DrawArc(c, WheelDisc, 0, Mathf.Tau, 64, new Color(1, 1, 1, 0.25f), 1.5f, true);
        DrawArc(c, WheelDeadZone, 0, Mathf.Tau, 32, new Color(1, 1, 1, 0.35f), 1.5f, true);
        for (int k = 0; k < n; k++)
        {
            var kind = (PingKind)k;
            var (dx, dy) = PingRules.SectorDir(k);
            bool sel = k == _selected;
            var mid = c + new Vector2((float)dx, (float)dy) * WheelItems;
            PingIcons.DrawBadge(this, mid + new Vector2(0, -13f), sel ? 22f : 19f, kind);
            if (font == null) continue;
            string label = L.T(PingRules.Label(kind));
            var lp = mid + new Vector2(-font.GetStringSize(label, HorizontalAlignment.Left, -1, 14).X * 0.5f, 27f);
            DrawStringOutline(font, lp, label, HorizontalAlignment.Left, -1, 14, 4, Colors.Black);
            DrawString(font, lp, label, HorizontalAlignment.Left, -1, 14, sel ? Colors.White : new Color(0.85f, 0.88f, 0.9f));
        }
        // the pointer
        DrawCircle(c + _virtual.LimitLength(WheelRadius), 4f, new Color(1, 1, 1, 0.9f), true, -1f, true);
    }
}
