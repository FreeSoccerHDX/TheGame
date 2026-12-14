using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// The other work areas around an area that is being placed or moved: thin, pale circles with the building's name, so a new
// area can be laid beside them instead of over them.
public partial class AreaOverlay
{
    /// <summary>Most neighbours shown (the nearest ones) and how far (m) their circle may be from the own one.</summary>
    const int MaxNeighbours = 16;
    const double NeighbourGap = 25;
    static readonly Color OldColor = new(0.82f, 0.84f, 0.86f, 0.5f);
    static readonly Color NeighbourColor = new(1f, 0.95f, 0.75f, 0.3f);

    sealed class Neighbour
    {
        public Ring Ring;
        public Label3D Name;
        public Building Building;
    }

    Ring _oldRing;
    readonly List<Neighbour> _neighbours = new();
    double _neighbourTimer;
    (long Id, string Def) _neighboursOf;

    /// <summary>The pale dashed circle of the old place is shown (tests).</summary>
    public bool OldShown => _oldRing?.Node.Visible == true;
    /// <summary>Ids and labels of the neighbours shown now (tests).</summary>
    public List<(long Id, string Text)> Neighbours => _neighbours.Where(n => n.Ring.Node.Visible).Select(n => (n.Building.Id, n.Name.Text)).ToList();

    /// <summary>Shows the areas around building <paramref name="of"/> (null or one without an area: none).</summary>
    void ShowNeighbours(Building of, (double X, double Z)? centre, double delta)
    {
        double own = RadiusOf(of);
        if (own <= 0)
        {
            foreach (var n in _neighbours) n.Ring.Node.Visible = n.Name.Visible = false;
            _neighboursOf = default;
            return;
        }
        // Which ones: looked up a few times a second; the circles themselves follow every frame (moved origin, set radius).
        _neighbourTimer -= delta;
        if (_neighboursOf != (of.Id, of.Def) || _neighbourTimer <= 0)
        {
            _neighboursOf = (of.Id, of.Def);
            _neighbourTimer = 0.25;
            var (x, z) = centre ?? ForestryRules.AreaCentre(of);
            Pick(x, z, own, of.Id, Kind(of.Def));
        }
        foreach (var n in _neighbours)
        {
            var b = n.Building == null ? null : _session.Buildings.Get(n.Building.Id);
            Show(n.Ring, b, NeighbourColor, null);
            n.Name.Visible = n.Ring.Node.Visible;
            if (!n.Name.Visible) continue;
            float y = _ground != null ? Mathf.Max(_ground.Height(n.Ring.X, n.Ring.Z), 0f) : 0f;
            n.Name.Position = new Vector3((float)(n.Ring.X - _view.OriginX), y + 2.5f, (float)(n.Ring.Z - _view.OriginZ));
        }
    }

    /// <summary>Only areas of the same kind are compared: work areas, tower ranges, reach of power poles.</summary>
    static int Kind(string id) => BuildingDatabase.Get(id) is not { } def ? 0 : DefenseRules.IsTower(def) ? 1 : def.PowerRange > 0 ? 2 : 0;

    void Pick(double x, double z, double own, long self, int kind)
    {
        int team = VillageRules.LocalTeam;
        var near = new List<(double Distance, Building B)>();
        foreach (var b in _session.Buildings.All)
        {
            if (b.Id == self || VillageRules.TeamOf(b) != team || Kind(b.Def) != kind) continue;
            double r = RadiusOf(b);
            if (r <= 0) continue;
            var (bx, bz) = ForestryRules.AreaCentre(b);
            double d = Math.Sqrt((bx - x) * (bx - x) + (bz - z) * (bz - z));
            if (d <= own + r + NeighbourGap) near.Add((d, b));
        }
        near.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        int count = Math.Min(near.Count, MaxNeighbours);
        // A building keeps its circle, so the ground line is not drawn again when the order changes.
        var wanted = near.Take(count).Select(n => n.B).ToList();
        foreach (var n in _neighbours)
            if (n.Building != null && !wanted.Remove(wanted.Find(b => b.Id == n.Building.Id))) n.Building = null;
        foreach (var b in wanted)
        {
            var slot = _neighbours.Find(n => n.Building == null);
            if (slot == null) _neighbours.Add(slot = new Neighbour { Ring = NewRing("Neighbour", ThinWidth), Name = NewName() });
            slot.Building = b;
            slot.Name.Text = BuildingDatabase.Get(b.Def)?.Name ?? b.Def;
        }
    }

    Label3D NewName()
    {
        var l = new Label3D
        {
            Name = "NeighbourName", Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true, FixedSize = true, PixelSize = 0.0006f,
            FontSize = 28, OutlineSize = 8, Modulate = new Color(1f, 0.97f, 0.86f, 0.85f), OutlineModulate = new Color(0, 0, 0, 0.6f), RenderPriority = 3, Visible = false,
        };
        AddChild(l);
        return l;
    }
}
