using System.Collections.Generic;
using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

// 0.31 wall joints in the building view: every finished palisade / stone wall segment shows the model of
// DefenseModels.Joined for its neighbours (WallJoin.Mask over the cells of all walls, gates and towers shown):
// straight pieces as before, corners, T-junctions, crossings and the steps of a diagonal line with a post in the
// middle and an arm to every neighbour, so a drawn ring has no gaps. Recomputed when a defence building comes,
// goes or changes (a site finished); a model is only replaced when its joints changed.
public partial class BuildingView
{
    readonly HashSet<(int, int)> _defenseCells = new();
    bool _wallsStale = true;

    /// <summary>Wall segments whose model is a joint (corner, T, crossing, diagonal step) right now (tests).</summary>
    public int WallJointsShown { get; private set; }

    /// <summary>The joint mask (WallJoin bits, world directions) a wall segment shows, or -1 (tests).</summary>
    public int WallMaskOf(long id) =>
        _nodes.TryGetValue(id, out var e) && e.Node.GetNodeOrNull<Node3D>("Model") is { } m && m.HasMeta("joinMask") ? (int)m.GetMeta("joinMask") : -1;

    /// <summary>A building came, went or changed: walls look at their neighbours again (next frame).</summary>
    void WallsTouched(Building b)
    {
        if (b != null && (BuildingDatabase.Get(b.Def)?.Defense != null || LevelRules.IsConnector(BuildingDatabase.Get(b.Def)))) _wallsStale = true; // 0.37: stairs open a wall walk's parapet
    }

    void UpdateWallJoints()
    {
        if (!_wallsStale) return;
        _wallsStale = false;
        _defenseCells.Clear();
        foreach (var (b, _) in _nodes.Values)
        {
            if (b.Level != 0) continue;
            var def = BuildingDatabase.Get(b.Def);
            if (def?.Defense == null) continue;
            foreach (var c in b.GetFootprint(def).Cells()) _defenseCells.Add(c);
        }
        int joints = 0;
        foreach (var (b, node) in _nodes.Values)
        {
            if (b.Construction != null || b.Level != 0) continue;
            var def = BuildingDatabase.Get(b.Def);
            string id = string.IsNullOrEmpty(def?.Model) ? def?.Id : def.Model;
            if (!DefenseRules.IsWall(def) || !DefenseModels.Joins(id)) continue;
            int mask = WallJoin.Mask(b.X, b.Z, b.Rotation, (x, z) => _defenseCells.Contains((x, z)));
            if (WayRules.IsWalkway(def)) mask |= WalkwayOpenSides(b.X, b.Z); // 0.37: no parapet where stairs arrive
            if (!WallJoin.Straight(mask)) joints++;
            var old = node.GetNodeOrNull<Node3D>("Model");
            if (old != null && old.HasMeta("joinMask") && (int)old.GetMeta("joinMask") == mask) continue;
            if (old == null && node.GetNodeOrNull<Node3D>(VillageModels.SiteName) != null) continue;
            if (old != null)
            {
                node.RemoveChild(old);
                old.QueueFree();
            }
            var model = CopyOf($"{id}:{mask}", () => DefenseModels.Joined(id, mask)); // 0.40
            model.Name = "Model";
            model.SetMeta("joinMask", mask);
            // The mask is in world directions: turn the model back against the building's rotation.
            model.Rotation = new Vector3(0f, b.Rotation * Mathf.Pi * 0.5f, 0f);
            node.AddChild(model);
        }
        WallJointsShown = joints;
        UpdateTowerDoors();
    }

    const string TowerDoorsName = "TowerDoors";

    /// <summary>0.40: a finished stone tower shows a door at the deck of every stone wall that meets it (the walkway runs through).</summary>
    void UpdateTowerDoors()
    {
        var walk = new HashSet<(int, int)>();
        foreach (var (b, _) in _nodes.Values)
        {
            var def = BuildingDatabase.Get(b.Def);
            if (WalkwayRules.Carries(b, def)) foreach (var c in b.GetFootprint(def).Cells()) walk.Add(c);
        }
        foreach (var (b, node) in _nodes.Values)
        {
            var def = BuildingDatabase.Get(b.Def);
            if (!DefenseRules.IsTower(def) || !WayRules.IsPassage(def)) continue;
            int mask = 0;
            if (WalkwayRules.Carries(b, def))
            {
                var f = b.GetFootprint(def);
                for (int k = 0; k < 2; k++)
                {
                    if (walk.Contains((f.X0 + k, f.Z0 - 1))) mask |= DefenseModels.TowerDoorBit(0, k);
                    if (walk.Contains((f.X1, f.Z0 + k))) mask |= DefenseModels.TowerDoorBit(1, k);
                    if (walk.Contains((f.X0 + k, f.Z1))) mask |= DefenseModels.TowerDoorBit(2, k);
                    if (walk.Contains((f.X0 - 1, f.Z0 + k))) mask |= DefenseModels.TowerDoorBit(3, k);
                }
            }
            var old = node.GetNodeOrNull<Node3D>(TowerDoorsName);
            if ((old == null ? 0 : (int)old.GetMeta("mask")) == mask) continue;
            if (old != null)
            {
                node.RemoveChild(old);
                old.QueueFree();
            }
            if (DefenseModels.TowerDoors(mask, WayRules.Deck(def)) is not { } doors) continue;
            doors.Name = TowerDoorsName;
            doors.SetMeta("mask", mask);
            doors.Rotation = new Vector3(0f, b.Rotation * Mathf.Pi * 0.5f, 0f); // the mask is in world directions
            node.AddChild(doors);
        }
    }

    /// <summary>0.37: sides of the wall walk cell (x, z) that stairs lead onto (DefenseModels.WalkOpen* bits).</summary>
    int WalkwayOpenSides(int x, int z)
    {
        int open = 0;
        foreach (var (s, _) in _nodes.Values)
        {
            var sd = BuildingDatabase.Get(s.Def);
            if (!LevelRules.IsConnector(sd) || s.Level != 0) continue;
            var f = s.GetFootprint(sd);
            if (f.DistanceTo(x + 0.5, z + 0.5) > 1.5) continue;
            foreach (var (cx, cz) in LevelRules.CellsBeyondFront(f, s.Rotation))
            {
                if (cx != x || cz != z) continue;
                var (fx, fz) = LevelRules.Front(s.Rotation); // the stairs rise towards the wall: it is open on the side facing them
                open |= fx > 0 ? DefenseModels.WalkOpenW : fx < 0 ? DefenseModels.WalkOpenE : fz > 0 ? DefenseModels.WalkOpenN : DefenseModels.WalkOpenS;
            }
        }
        return open;
    }
}
