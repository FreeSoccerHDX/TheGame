using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;

namespace ModularSandbox.World;

// 0.40 (agent W) ships in the selection: a left click selects an own ship (Shift: several), a right click on the water
// sends the selected ships there, a right click on a ship lets the selected units – without a selection the hero – go
// aboard. The ship panel (ShipPanel.cs) shows the selected ships, or the one the hero is aboard of. Selected ships get a
// ring on the water and a marker at their goal.
public partial class UnitView
{
    readonly HashSet<long> _ships = new();
    readonly Dictionary<long, (MeshInstance3D Ring, MeshInstance3D Goal)> _shipMarks = new();
    ShipPanel _shipPanel;

    /// <summary>Selected ships (own clan).</summary>
    public IReadOnlyCollection<long> SelectedShips => _ships;
    public ShipPanel ShipPanel => _shipPanel;
    BoatStore ShipStore => _view.Session?.Boats;

    void ReadyShipControl()
    {
        _shipPanel = new ShipPanel { Name = "ShipPanel" };
        _shipPanel.Send = c => _view.Session?.Actions?.Send(c);
        _layer.AddChild(_shipPanel);
    }

    /// <summary>Selects ships of the own clan (clears the units unless <paramref name="add"/>).</summary>
    public void SelectShips(IEnumerable<long> ids, bool add = false)
    {
        if (!add)
        {
            _selected.Clear();
            _ships.Clear();
        }
        foreach (long id in ids)
            if (ShipStore?.Get(id) is { } b && b.Team == LocalTeam && b.Spec.Orderable) _ships.Add(id);
        RefreshPanel();
        RefreshShips();
    }

    /// <summary>The ship under a screen position: the ray meets its hull or its sails.</summary>
    public Boat PickShip(Vector2 screen)
    {
        var cam = _view.Rig?.Camera;
        var boats = _view.Boats;
        if (cam == null || boats == null || boats.Boats.Count == 0) return null;
        Vector3 o = cam.ProjectRayOrigin(screen), d = cam.ProjectRayNormal(screen);
        Boat best = null;
        float near = float.MaxValue;
        foreach (var s in boats.Boats.Values)
        {
            if (!s.Node.Visible || !s.Boat.Spec.Orderable) continue;
            var inv = new Transform3D(new Basis(Vector3.Up, s.Heading), s.Node.GlobalPosition).AffineInverse();
            float w = (float)s.Boat.Spec.Width, l = (float)s.Boat.Spec.Length;
            var hull = new Aabb(new Vector3(-w * 0.6f, -0.3f, -l * 0.52f), new Vector3(w * 1.2f, 1.9f, l * 1.04f));
            var mast = new Aabb(new Vector3(-w * 0.45f, 0, -l * 0.35f), new Vector3(w * 0.9f, Mathf.Max(0.5f, s.Parts.Top), l * 0.65f));
            Vector3 lo = inv * o, ld = inv.Basis * d;
            foreach (var box in new[] { hull, mast })
            {
                if (!BuildingView.RayBox(lo, ld, box.Position, box.End, out float far)) continue;
                if (far < near) (near, best) = (far, s.Boat);
            }
        }
        return best;
    }

    /// <summary>Left click: selects an own ship (true = consumed).</summary>
    bool ClickShip(Vector2 screen, bool shift)
    {
        if (PickShip(screen) is not { } b || b.Team != LocalTeam) return false;
        if (shift && _ships.Contains(b.Id))
        {
            _ships.Remove(b.Id);
            RefreshPanel();
            RefreshShips();
        }
        else SelectShips(new[] { b.Id }, shift);
        AudioManager.Play(Sfx.UiClick);
        return true;
    }

    /// <summary>Right click: go aboard the ship under the cursor, or send the selected ships (true = nothing else to order).</summary>
    bool OrderShips(Vector2 screen, bool heroOnly)
    {
        var actions = _view.Session?.Actions;
        var p = _view.Player;
        if (actions == null || p == null || ShipStore == null || ShipStore.Count == 0) return false;
        if (PickShip(screen) is { } b)
        {
            if (!heroOnly && _selected.Count > 0) actions.Send(new BoatCommand("board", b.Id, Units: _selected.OrderBy(i => i).ToList()));
            else if (p.Ship == b) return true;
            else if (_view.Rig?.FreeMode == true && !p.FreeCamSelected) return false;
            else p.BoardShip(b);
            ShowOrderMarker(b.X, b.Z);
            return true;
        }
        if (heroOnly || _ships.Count == 0) return false;
        if (_view.PickGround(screen, out double x, out double z))
        {
            actions.Send(new BoatCommand("sail", X: x, Z: z, Boats: _ships.OrderBy(i => i).ToList()));
            ShowOrderMarker(x, z);
        }
        return _selected.Count == 0;
    }

    /// <summary>Own ships whose hull lies inside a screen rectangle.</summary>
    List<long> ShipsIn(Rect2 rect)
    {
        var list = new List<long>();
        if (_view.Rig?.Camera is not { } cam || _view.Boats is not { } boats) return list;
        foreach (var s in boats.Boats.Values)
        {
            var c = s.Node.GlobalPosition + new Vector3(0, 0.6f, 0);
            if (s.Node.Visible && s.Boat.Team == LocalTeam && s.Boat.Spec.Orderable && !cam.IsPositionBehind(c) && rect.Grow(6f).HasPoint(cam.UnprojectPosition(c))) list.Add(s.Boat.Id);
        }
        return list;
    }

    /// <summary>The yellow ring where an order went.</summary>
    public void ShowOrderMarker(double x, double z)
    {
        float ground = Mathf.Max(TileBuilder.SurfaceHeight(_view.Generator, x, z), 0f);
        _orderMarker.Position = new Vector3((float)(x - _view.OriginX), ground + 0.1f, (float)(z - _view.OriginZ));
        _orderMarker.Visible = true;
        _orderMarkerTime = 0.5;
    }

    void ProcessShips()
    {
        if (_ships.Count > 0) _ships.RemoveWhere(id => ShipStore?.Get(id) is not { } b || b.Team != LocalTeam);
        foreach (long id in _ships)
        {
            if (_view.Boats?.Get(id) is not { } s) continue;
            if (!_shipMarks.TryGetValue(id, out var m))
            {
                m = (Ring(0.46f, 0.5f), Ring(0.8f, 1.05f));
                _shipMarks[id] = m;
            }
            m.Ring.Transform = new Transform3D(new Basis(Vector3.Up, s.Heading) * Basis.FromScale(new Vector3((float)s.Boat.Spec.Width + 1.6f, 0.4f, (float)s.Boat.Spec.Length + 1.6f)),
                new Vector3((float)(s.X - _view.OriginX), 0.08f, (float)(s.Z - _view.OriginZ)));
            m.Ring.Visible = s.Node.Visible;
            m.Goal.Visible = s.Boat.Order is BoatOrder.Sail or BoatOrder.Route;
            m.Goal.Position = new Vector3((float)(s.Boat.GoalX - _view.OriginX), 0.1f, (float)(s.Boat.GoalZ - _view.OriginZ));
        }
        if (_shipMarks.Count == _ships.Count) return;
        foreach (long id in _shipMarks.Keys.Where(id => !_ships.Contains(id)).ToList())
        {
            _shipMarks[id].Ring.QueueFree();
            _shipMarks[id].Goal.QueueFree();
            _shipMarks.Remove(id);
        }
    }

    MeshInstance3D Ring(float inner, float outer)
    {
        var mi = new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = inner, OuterRadius = outer, Rings = 40, RingSegments = 4, Material = RingMaterial() },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(mi);
        return mi;
    }

    /// <summary>The panel: the selected ships, else the ship the hero is aboard of (units selected: their panel stands there).</summary>
    void RefreshShips()
    {
        if (_shipPanel == null) return;
        var own = _view.Player?.Ship;
        var list = _ships.Select(id => ShipStore?.Get(id)).Where(b => b != null).OrderBy(b => b.Id).ToList();
        if (list.Count == 0 && own != null) list.Add(own);
        _shipPanel.ShowShips(_selected.Count > 0 ? new List<Boat>() : list, own, _view.Session?.Actions?.LocalNetId ?? 0, LocalTeam);
    }
}
