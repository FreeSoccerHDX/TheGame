using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.World;

/// <summary>
/// 0.53 chests that soldiers bring out of a cave (CaveRaids53.cs): on the shoulders of the one who carries it, or on the
/// ground with a label. A right click on one sends the hero there and he opens it; near it the prompt offers the same.
/// </summary>
public partial class CaveView
{
    /// <summary>A click on a mouth with soldiers (or the prompt's button): opens the window for the squad (cave, soldiers or null).</summary>
    public System.Action<int, IEnumerable<long>> RaidRequested { get; set; }

    readonly Dictionary<int, (Node3D Node, Label3D Label)> _hauls = new();
    /// <summary>Height at which a chest is carried, and its size there.</summary>
    const float CarryHeight = 1.25f, CarryScale = 0.62f;

    /// <summary>Chests shown right now (tests).</summary>
    public int HaulsShown => _hauls.Count;
    /// <summary>Where a chest is drawn (tests).</summary>
    public Vector3? HaulPoint(int id) => _hauls.TryGetValue(id, out var h) ? h.Node.Position : null;

    void UpdateHauls()
    {
        var known = _session?.CaveRaids?.Chests;
        if (known == null) return;
        foreach (int id in _hauls.Keys.Where(id => !known.Any(c => c.Id == id)).ToList())
        {
            _hauls[id].Node.QueueFree();
            _hauls.Remove(id);
        }
        foreach (var c in known)
        {
            if (!_hauls.TryGetValue(c.Id, out var h)) _hauls[c.Id] = h = BuildHaul(c);
            var carrier = c.Carrier != 0 ? _session.Units?.Get(c.Carrier) : null;
            var (x, z) = carrier != null ? _view.Units?.ShownPosition(c.Carrier) ?? (carrier.X, carrier.Z) : (c.X, c.Z);
            h.Node.Position = Local(x, z, Ground(x, z) + (carrier != null ? CarryHeight : 0f));
            h.Node.Scale = Vector3.One * (carrier != null ? CarryScale : 1f);
            if (carrier != null) h.Node.Rotation = new Vector3(0f, carrier.Facing, 0f);
            h.Label.Visible = carrier == null;
        }
    }

    (Node3D, Label3D) BuildHaul(CaveChestInfo c)
    {
        var root = new Node3D { Name = $"Haul{c.Id}" };
        AddChild(root);
        root.AddChild(Mesh(new BoxMesh { Size = new Vector3(1.0f, 0.5f, 0.62f) }, ChestWood(), new Vector3(0f, 0.25f, 0f)));
        root.AddChild(Mesh(new BoxMesh { Size = new Vector3(1.0f, 0.2f, 0.62f) }, ChestWood(), new Vector3(0f, 0.62f, 0f)));
        root.AddChild(Mesh(new BoxMesh { Size = new Vector3(1.04f, 0.06f, 0.66f) }, ChestIron(), new Vector3(0f, 0.51f, 0f)));
        foreach (float x in new[] { -0.36f, 0.36f })
            root.AddChild(Mesh(new BoxMesh { Size = new Vector3(0.08f, 0.74f, 0.65f) }, ChestIron(), new Vector3(x, 0.365f, 0f)));
        root.AddChild(Mesh(new BoxMesh { Size = new Vector3(0.16f, 0.18f, 0.05f) }, GoldMat(), new Vector3(0f, 0.5f, -0.34f)));
        var label = new Label3D
        {
            Text = CaveRaidRules.TextChest, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, FontSize = 40, PixelSize = 0.01f, OutlineSize = 9,
            Position = new Vector3(0f, 1.5f, 0f), Modulate = new Color(1f, 0.86f, 0.45f),
        };
        root.AddChild(WorldLabel.Limit(label));
        return (root, label);
    }

    /// <summary>The own chest on the ground nearest to (x, z) within <paramref name="reach"/>, or null.</summary>
    CaveChestInfo HaulNear(double x, double z, double reach) => _session?.CaveRaids?.Chests
        .Where(c => c.Carrier == 0 && c.Team == VillageRules.LocalTeam && Dist(x, z, c.X, c.Z) <= reach).OrderBy(c => Dist(x, z, c.X, c.Z)).FirstOrDefault();

    /// <summary>The own chest on the ground under a screen position, or null.</summary>
    public CaveChestInfo PickHaul(Vector2 screen)
    {
        var cam = _view?.Rig?.Camera;
        if (cam == null || HeroCave >= 0) return null;
        Vector3 from = cam.ProjectRayOrigin(screen), dir = cam.ProjectRayNormal(screen);
        CaveChestInfo best = null;
        float bestD = float.MaxValue;
        foreach (var c in _session?.CaveRaids?.Chests ?? new())
        {
            if (c.Carrier != 0 || c.Team != VillageRules.LocalTeam || !_hauls.TryGetValue(c.Id, out var h)) continue;
            if (!RayHits(from - h.Node.Position, dir, new Aabb(new Vector3(-0.7f, -0.1f, -0.7f), new Vector3(1.4f, 1.1f, 1.4f)), out float t) || t >= bestD || HillInFront(from, dir, t)) continue;
            (best, bestD) = (c, t);
        }
        return best;
    }

    /// <summary>The right click on a chest: the hero walks there and opens it.</summary>
    bool ClickHaul(Vector2 screen)
    {
        if (PickHaul(screen) is not { } c || MouthCovered(screen)) return false;
        WalkAndUse(c.Id, CaveAction.OpenHaul, c.X, c.Z);
        return true;
    }

    /// <summary>The right click with units selected (UnitControl): soldiers and a cave mouth open the window for the squad.</summary>
    public bool CommandSoldiers(Vector2 screen, IReadOnlyCollection<long> units)
    {
        if (CaveRaidRules.HeroEnters || RaidRequested == null || PickMouth(screen) is not { } s) return false;
        var soldiers = units.Where(id => MilitaryRules.IsSoldier(_session?.Units?.Get(id))).ToList();
        if (soldiers.Count == 0) return false;
        RaidRequested(s.Id, soldiers);
        return true;
    }
}
