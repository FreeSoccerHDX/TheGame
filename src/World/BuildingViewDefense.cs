using System;
using System.Collections.Generic;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.World;

// Defence in the world (0.14): a health bar (red to green, "Tor 240 / 400") above every damaged finished building
// near the local figure, arrows flying from a watchtower to its target (ArrowEvent: bow sound at the tower, hit
// sound on arrival), blows on buildings (BuildingHitEvent: thud, dust, the breaking sound when it falls), gate
// leaves that swing open while an own worker or a hero is close (enemies never open them) and the archer on a
// manned tower (Building.Garrison). All players see the same: the state comes with the building upserts.
public partial class BuildingView
{
    sealed class Arrow
    {
        public MeshInstance3D Node;
        public Vector3 From, To;
        public float T, Duration;
    }

    sealed class GateLeaves
    {
        public Node3D Root, Left, Right;
        public float Open, Want;
    }

    readonly Dictionary<long, SiteBar> _hpBars = new();
    readonly Dictionary<long, GateLeaves> _gates = new();
    readonly List<Arrow> _arrows = new();
    readonly List<long> _defScratch = new();
    IGameActions _defenseActions;
    double _defenseTimer;
    StandardMaterial3D _arrowMaterial;

    /// <summary>Arrow and building-hit events seen (tests).</summary>
    public int ArrowsSeen { get; private set; }
    public int BuildingHitsSeen { get; private set; }
    /// <summary>Health bars shown right now (tests).</summary>
    public int HealthBarsShown
    {
        get
        {
            int n = 0;
            foreach (var b in _hpBars.Values) if (b.Root.Visible) n++;
            return n;
        }
    }
    /// <summary>Text of a building's health bar ("Tor 240 / 400"), or null (tests).</summary>
    public string HealthBarText(long id) => _hpBars.TryGetValue(id, out var bar) && bar.Root.Visible ? bar.Label.Text : null;
    /// <summary>The archer of a tower is drawn (tests).</summary>
    public bool GuardShown(long id) => _nodes.TryGetValue(id, out var e) && e.Node.FindChild("Guard", true, false) is Node3D g && g.Visible;

    void UpdateDefense(double delta)
    {
        if (_view == null) return;
        HookDefenseEvents();
        AnimateArrows((float)delta);
        AnimateGates((float)delta);
        _defenseTimer -= delta;
        if (_defenseTimer > 0) return;
        _defenseTimer = 0.1;

        double fx, fz;
        var p = _view.Player;
        if (p != null && IsInstanceValid(p))
        {
            fx = p.WorldX;
            fz = p.WorldZ;
        }
        else
        {
            fx = _view.FocusWorldX;
            fz = _view.FocusWorldZ;
        }
        bool anyGate = false;
        foreach (var (b, node) in _nodes.Values)
        {
            var def = BuildingDatabase.Get(b.Def);
            var f = b.GetFootprint(def);
            double dx = f.CenterX - fx, dz = f.CenterZ - fz;
            bool near = dx * dx + dz * dz <= SiteBarRange * SiteBarRange;
            // Health bar.
            if (near && b.Construction == null && b.Damage >= 0.5f)
            {
                if (!_hpBars.TryGetValue(b.Id, out var bar))
                {
                    bar = CreateBar(def?.Name ?? b.Def);
                    _hpBars[b.Id] = bar;
                    AddChild(bar.Root);
                }
                bar.Root.Visible = true;
                bar.Root.Position = node.Position + new Vector3(0f, Math.Max(1.2f, (def?.Height ?? 2f) * node.Scale.Y) + 0.7f, 0f);
                SetHealthBar(bar, b);
            }
            else if (_hpBars.TryGetValue(b.Id, out var hidden)) hidden.Root.Visible = false;
            if (def?.Defense == null) continue;
            // Archer on a manned tower.
            if (DefenseRules.IsTower(def) && node.FindChild("Guard", true, false) is Node3D guard) guard.Visible = b.Construction == null && b.Garrison > 0;
            // Gate leaves.
            if (DefenseRules.IsGate(def) && b.Construction == null)
            {
                anyGate = true;
                if (!_gates.TryGetValue(b.Id, out var g) || g.Root != node || !IsInstanceValid(g.Left))
                {
                    g = new GateLeaves { Root = node, Left = node.FindChild("DoorL", true, false) as Node3D, Right = node.FindChild("DoorR", true, false) as Node3D };
                    _gates[b.Id] = g;
                }
                g.Want = near && FriendNear(f, 3.2) ? 1f : 0f;
            }
        }
        // Bars and gates of buildings that are gone.
        _defScratch.Clear();
        foreach (var id in _hpBars.Keys) if (!_nodes.ContainsKey(id)) _defScratch.Add(id);
        foreach (var id in _defScratch)
        {
            if (_hpBars.Remove(id, out var bar)) bar.Root.QueueFree();
        }
        if (!anyGate) _gates.Clear();
        else
        {
            _defScratch.Clear();
            foreach (var id in _gates.Keys) if (!_nodes.ContainsKey(id)) _defScratch.Add(id);
            foreach (var id in _defScratch) _gates.Remove(id);
        }
    }

    /// <summary>A worker of a player team, the local hero or another player within <paramref name="radius"/> of the gate.</summary>
    bool FriendNear(Footprint f, double radius)
    {
        var p = _view.Player;
        if (p != null && IsInstanceValid(p) && f.DistanceTo(p.WorldX, p.WorldZ) <= radius) return true;
        var remotes = _view.Remotes;
        if (remotes != null)
            foreach (int id in remotes.NetIds)
                if (remotes.TryGetPosition(id, out double rx, out double rz) && f.DistanceTo(rx, rz) <= radius) return true;
        var units = _view.Session?.Units;
        if (units != null)
            foreach (var u in units.All)
                if (!CombatRules.IsHostile(u) && Math.Abs(u.X - f.CenterX) < radius + 2 && Math.Abs(u.Z - f.CenterZ) < radius + 2 && f.DistanceTo(u.X, u.Z) <= radius) return true;
        return false;
    }

    void AnimateGates(float dt)
    {
        foreach (var g in _gates.Values)
        {
            if (Math.Abs(g.Open - g.Want) < 1e-3f) continue;
            g.Open = Mathf.MoveToward(g.Open, g.Want, dt * 1.6f);
            float a = Mathf.SmoothStep(0f, 1f, g.Open) * Mathf.DegToRad(100f);
            if (g.Left != null && IsInstanceValid(g.Left)) g.Left.Rotation = new Vector3(0f, a, 0f);
            if (g.Right != null && IsInstanceValid(g.Right)) g.Right.Rotation = new Vector3(0f, -a, 0f);
        }
    }

    static void SetHealthBar(SiteBar bar, Building b)
    {
        float max = DefenseRules.MaxHealth(b), hp = DefenseRules.Health(b);
        float frac = Math.Clamp(hp / Math.Max(1f, max), 0f, 1f);
        int percent = Math.Clamp((int)Math.Ceiling(hp), 0, 100000);
        if (percent == bar.Percent) return;
        bar.Percent = percent;
        var frame = new Color(0.08f, 0.06f, 0.04f, 0.92f);
        var empty = new Color(0.22f, 0.12f, 0.1f, 0.85f);
        var fill = new Color(0.9f, 0.22f, 0.16f).Lerp(new Color(0.4f, 0.85f, 0.3f), frac);
        var top = fill.Lightened(0.25f);
        int inner = BarW - 4, filled = (int)Math.Round(inner * frac);
        bar.Image.Fill(frame);
        for (int y = 2; y < BarH - 2; y++)
        for (int x = 2; x < BarW - 2; x++)
            bar.Image.SetPixel(x, y, x - 2 < filled ? (y < 5 ? top : fill) : empty);
        bar.Texture.Update(bar.Image);
        bar.Label.Text = $"{bar.Name} {Math.Ceiling(hp):0} / {max:0}";
    }

    // ---------------------------------------------------------------- events: arrows and blows

    void HookDefenseEvents()
    {
        var actions = _view.Session?.Actions;
        if (ReferenceEquals(actions, _defenseActions)) return;
        if (_defenseActions != null) _defenseActions.EventReceived -= OnDefenseEvent;
        _defenseActions = actions;
        if (_defenseActions != null) _defenseActions.EventReceived += OnDefenseEvent;
    }

    void UnhookDefenseEvents()
    {
        if (_defenseActions != null) _defenseActions.EventReceived -= OnDefenseEvent;
        _defenseActions = null;
    }

    void OnDefenseEvent(GameEvent e)
    {
        if (!IsInstanceValid(this) || !IsInsideTree())
        {
            UnhookDefenseEvents();
            return;
        }
        switch (e)
        {
            case ArrowEvent a:
                ArrowsSeen++;
                if (!ShootBall(a)) ShootArrow(a); // 0.46: the Kanonenturm (BuildingViewLate46.cs)
                break;
            case TroopArrowEvent ta: // 0.30 military: an archer's arrow (from the archer's hands)
                ArrowsSeen++;
                ShootTroopArrow(ta);
                break;
            case TeslaFlashEvent flash: // 0.46 Teslaturm (BuildingViewLate46.cs)
                ShowFlash(flash);
                break;
            case StoneThrowEvent stone: // 0.45 Katapult (StoneView.cs)
                ThrowStone(stone);
                break;
            case BuildingHitEvent h:
                BuildingHitsSeen++;
                var at = new Vector3((float)(h.X - _view.OriginX), Mathf.Max(TileBuilder.SurfaceHeight(_view.Generator, h.X, h.Z), 0f) + 1.0f, (float)(h.Z - _view.OriginZ));
                SiteDust.Puff(_view, at);
                AudioManager.PlayAt(h.Destroyed ? Sfx.WallBreak : Sfx.WallHit, at, h.Destroyed ? 0f : -3f);
                if (h.Destroyed)
                {
                    SiteDust.Puff(_view, at + new Vector3(0.4f, -0.3f, 0.2f));
                    SiteDust.Puff(_view, at + new Vector3(-0.4f, -0.5f, -0.2f));
                }
                break;
        }
    }

    void ShootArrow(ArrowEvent a)
    {
        if (!_nodes.TryGetValue(a.Tower, out var tower)) return;
        var def = BuildingDatabase.Get(tower.Building.Def);
        var from = tower.Node.Position + new Vector3(0f, (def?.Height ?? 5f) * 0.64f + 1.0f, 0f);
        double tx = a.ToX, tz = a.ToZ; // 0.36: the aim point (where the target will be when the arrow arrives)
        var to = new Vector3((float)(tx - _view.OriginX), Mathf.Max(TileBuilder.SurfaceHeight(_view.Generator, tx, tz), -0.5f) + 0.9f + HoverOf(a.Target), (float)(tz - _view.OriginZ));
        LaunchArrow(from, to);
    }

    void ShootTroopArrow(TroopArrowEvent a)
    {
        var units = _view.Session?.Units;
        double fx = a.FromX, fz = a.FromZ, tx = a.ToX, tz = a.ToZ;
        if (units?.Get(a.Unit) is { } archer) (fx, fz) = (archer.X, archer.Z);
        // 0.36: the arrow flies to the aim point of the authority (its damage comes when it arrives there).
        var from = new Vector3((float)(fx - _view.OriginX), Mathf.Max(TileBuilder.SurfaceHeight(_view.Generator, fx, fz), -0.5f) + 0.75f + HoverOf(a.Unit), (float)(fz - _view.OriginZ));
        var to = new Vector3((float)(tx - _view.OriginX), Mathf.Max(TileBuilder.SurfaceHeight(_view.Generator, tx, tz), -0.5f) + 0.7f + HoverOf(a.Target), (float)(tz - _view.OriginZ));
        if (ShootDart(a.Unit, from, to)) return; // 0.46: a drone (BuildingViewLate46.cs)
        LaunchArrow(from, to);
    }

    void LaunchArrow(Vector3 from, Vector3 to)
    {
        _arrowMaterial ??= new StandardMaterial3D { AlbedoColor = new Color(0.35f, 0.24f, 0.14f), Roughness = 0.8f };
        var node = new MeshInstance3D
        {
            Name = "Arrow",
            Mesh = new BoxMesh { Size = new Vector3(0.05f, 0.05f, 0.8f) },
            MaterialOverride = _arrowMaterial,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Position = from,
        };
        // White fletching at the back.
        node.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.14f, 0.02f, 0.16f) }, MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.92f, 0.9f, 0.85f) }, Position = new Vector3(0, 0, 0.34f) });
        AddChild(node);
        var flat = new Vector2(to.X - from.X, to.Z - from.Z).Length();
        _arrows.Add(new Arrow { Node = node, From = from, To = to, Duration = (float)ProjectileRules.FlightSeconds(flat, from.Y - to.Y) }); // 0.36: same flight as the authority
        AudioManager.PlayAt(Sfx.ArrowShot, from, -4f);
    }

    void AnimateArrows(float dt)
    {
        AnimateStones(dt); // 0.45
        AnimateLate(dt); // 0.46
        for (int i = _arrows.Count - 1; i >= 0; i--)
        {
            var a = _arrows[i];
            if (!IsInstanceValid(a.Node))
            {
                _arrows.RemoveAt(i);
                continue;
            }
            a.T += dt;
            float t = Mathf.Clamp(a.T / a.Duration, 0f, 1f);
            float arc = a.From.DistanceTo(a.To) * 0.12f;
            var pos = a.From.Lerp(a.To, t) + new Vector3(0f, 4f * arc * t * (1f - t), 0f);
            var ahead = a.From.Lerp(a.To, Mathf.Min(1f, t + 0.05f)) + new Vector3(0f, 4f * arc * (t + 0.05f) * (0.95f - t), 0f);
            a.Node.Position = pos;
            if ((ahead - pos).LengthSquared() > 1e-6f && Mathf.Abs((ahead - pos).Normalized().Y) < 0.999f) a.Node.LookAt(ahead + (ahead - pos) * 10f, Vector3.Up); // 0.33: no LookAt straight down (colinear warning)
            if (t >= 1f)
            {
                AudioManager.PlayAt(Sfx.ArrowHit, a.To, -5f);
                a.Node.QueueFree();
                _arrows.RemoveAt(i);
            }
        }
    }
}
