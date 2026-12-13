using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

/// <summary>
/// Walking on levels (roadmap stage 11): on and near platforms and stairs every step goes through
/// <see cref="LevelRules.StepTo"/>: the figure takes the surface (ground, stairs slope, platform
/// floor) closest to its current height within one step. Stairs lift it smoothly between level 0
/// and +1; at platform edges and the high sides of stairs there is no surface within a step, so
/// the figure is blocked there (it slides along the edge). 0.40: a jump with the movement keys goes over the edge: it
/// falls to the ground or lands on the next deck; there is no fall damage. Obstacles count per
/// level (<see cref="ObstacleField.Level"/>).
/// </summary>
public partial class PlayerCharacter
{
    /// <summary>Level the figure stands on (0 = ground, 1 = platforms; the upper half of stairs counts as +1).</summary>
    public int Level { get; private set; }
    /// <summary>True while standing on a platform or stairs (Elevation follows them, not the ground).</summary>
    public bool OnStructure { get; private set; }

    float _surface;
    /// <summary>0.40: the movement keys are held this frame; he jumped off a structure and has not landed yet.</summary>
    bool _leapInput, _leapt;
    /// <summary>0.40: jumps over the edge of a wall walk or platform so far (tests).</summary>
    public int LeapCount { get; private set; }

    BuildingStore LevelStore => _view?.Session?.Buildings;

    void ResetLevel()
    {
        Level = 0;
        OnStructure = false;
        if (_obstacles != null) _obstacles.Level = 0;
    }

    /// <summary>
    /// 0.38: longest part (m) of one frame's step taken at once on and around structures. A slow frame (a loaded client:
    /// 5–10 fps) moved the figure up to a metre at once; on steep stairs (stone stairs up to 125 %) that rise is more than
    /// <see cref="LevelRules.MaxStep"/>, so every step was refused and the figure stood still at the stairs for good.
    /// In parts of this length the walking rules hold at any frame rate (NavSearch checks paths every 0.2 m as well).
    /// </summary>
    public const float LevelSubStep = 0.2f;

    /// <summary>Moves by <paramref name="step"/> under the level rules; false = not near platforms or stairs (normal walking).</summary>
    bool MoveOnLevels(Vector2 step)
    {
        var store = LevelStore;
        if (store == null) return false;
        int n = System.Math.Max(1, Mathf.CeilToInt(step.Length() / LevelSubStep));
        if (!OnStructure && Level == 0)
        {
            bool near = false;
            for (int i = 1; i <= n && !near; i++) near = LevelRules.InWalkable(store, WorldX + step.X * i / n, WorldZ + step.Y * i / n);
            if (!near) return false;
        }
        var part = step / n;
        for (int i = 0; i < n; i++) MoveOnLevelsPart(store, part);
        return true;
    }

    /// <summary>One part (at most <see cref="LevelSubStep"/>) of a step under the level rules.</summary>
    void MoveOnLevelsPart(BuildingStore store, Vector2 step)
    {
        double tx = WorldX + step.X, tz = WorldZ + step.Y;
        _obstacles.Level = Level;
        var (nx, nz) = _obstacles.Resolve(tx, tz, Radius);
        (nx, nz) = ClampWorld(nx, nz);
        float h = OnStructure ? _surface : _leapt ? Elevation : GroundAt(WorldX, WorldZ); // 0.40: in the air beside a deck he lands on it
        if (TryStep(store, nx, nz, h)) return;
        if (TryLeap(store, nx, nz)) return; // 0.40: over the edge
        // Blocked at an edge: slide along it (one axis at a time).
        if (TryStep(store, nx, WorldZ, h) || TryStep(store, WorldX, nz, h)) return;
        // 0.37: the path steps onto stairs from their side where they are still low; arriving next to that waypoint
        // (a few cm off, where the stairs are just too high) the figure would slide along the side for ever: onto it.
        if (!OnStructure && WaypointToBoard() is { } w && System.Math.Abs(w.Height - h) <= LevelRules.MaxStep) TryStep(store, w.X, w.Z, h);
    }

    /// <summary>
    /// 0.38: after a server correction (the figure was on the ground level until now): stands it on the structure at
    /// (x, z) whose surface lies within a step of <paramref name="height"/> (its height before). False = the ground.
    /// </summary>
    bool KeepStructure(double x, double z, float height)
    {
        var store = LevelStore;
        if (store == null || !LevelRules.InWalkable(store, x, z)) return false;
        if (LevelRules.StepTo(store, GroundAt, height, x, z) is not { OnStructure: true } s) return false;
        Level = s.Level;
        OnStructure = true;
        _surface = s.Height;
        _obstacles.Level = Level;
        return true;
    }

    /// <summary>
    /// 0.40: in a jump the movement keys carry the figure over the edge of a structure (and on beside it while it
    /// falls). Where something stands beside the edge (a house against the wall) the usual blocking holds.
    /// </summary>
    bool TryLeap(BuildingStore store, double x, double z)
    {
        if (!Airborne || !(_leapInput && OnStructure || _leapt)) return false;
        float ground = GroundAt(x, z);
        if (Elevation < ground - 0.05f || InsideBlock(store, x, z)) return false;
        if (!_leapt)
        {
            _leapt = true;
            LeapCount++;
        }
        WorldX = x;
        WorldZ = z;
        ResetLevel();
        _top = 0f;
        _yOffset = 0f;
        return true;
    }

    /// <summary>The point lies in a wall, stairs or another solid building on the ground (no room to fall).</summary>
    static bool InsideBlock(BuildingStore store, double x, double z)
    {
        foreach (var b in LevelRules.NearList(store, x, z, 1))
        {
            var def = BuildingDatabase.Get(b.Def);
            if (b.Level != 0 || LevelRules.IsPlatform(def) || DefenseRules.IsGate(def) || WalkRules.Passes(WalkRules.TopOf(def), 0f)) continue;
            if (b.GetFootprint(def).Contains(x, z)) return true;
        }
        return false;
    }

    bool TryStep(BuildingStore store, double x, double z, float height)
    {
        if (LevelRules.StepTo(store, GroundAt, height, x, z) is not { } s) return false;
        if (_leapt && s.OnStructure && s.Height > Elevation + WalkRules.StepUp) return false; // 0.40: not pulled up onto a deck he falls past
        WorldX = x;
        WorldZ = z;
        Level = s.Level;
        OnStructure = s.OnStructure;
        _surface = s.Height;
        _obstacles.Level = Level;
        return true;
    }

    /// <summary>On a structure a click aims at the plane of the figure's feet, not the ground below.</summary>
    (double X, double Z) PickOnLevel(Vector2 screen, double x, double z)
    {
        var cam = _view?.Rig?.Camera;
        if (cam == null) return (x, z);
        Vector3 o = cam.ProjectRayOrigin(screen), d = cam.ProjectRayNormal(screen);
        if (Mathf.Abs(d.Y) < 1e-4f) return (x, z);
        float t = (Elevation - o.Y) / d.Y;
        if (t <= 0f) return (x, z);
        var hit = o + d * t;
        return (hit.X + _view.OriginX, hit.Z + _view.OriginZ);
    }

    void SetMoveTarget((double X, double Z) p) => SetMoveTarget(p.X, p.Z);

    /// <summary>Elevation while on a structure (true = handled; the ground rule otherwise).</summary>
    bool UpdateLevelElevation(float dt)
    {
        if (!OnStructure) return false;
        // The structure under the figure was torn down: back onto the ground.
        if (LevelRules.StepTo(LevelStore, GroundAt, _surface, WorldX, WorldZ) is not { OnStructure: true } s)
        {
            ResetLevel();
            return false;
        }
        _surface = s.Height;
        Swimming = false;
        if (Airborne)
        {
            Elevation = AirStep(_surface, dt); // a jump on a platform or stairs (PlayerJump.cs)
            return true;
        }
        _yOffset *= Mathf.Exp(-dt * 6f);
        Elevation = _surface + _yOffset;
        return true;
    }
}
