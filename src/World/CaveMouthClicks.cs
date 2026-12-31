using System;
using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

/// <summary>
/// 0.40: the cave mouths are used like buildings: the mouse over the rock arch lights it up and shows its name and the key,
/// a right click sends the hero there and he goes in by himself when he arrives. Any other order on the way (movement keys, a
/// click somewhere else, an attack) cancels that. Before, only a circle of 70 pixels around one point of the mouth took
/// the click, nothing showed it, and the hero still went in when he passed the mouth on the way somewhere else.
/// Inside a cave nothing changed (movement keys only).
/// </summary>
public partial class CaveView
{
    /// <summary>The clickable body of a mouth in its own space (front = −Z): arch, lintel and buttresses.</summary>
    static readonly Aabb MouthBox = new(new Vector3(-2.9f, -0.2f, -0.7f), new Vector3(5.8f, 3.5f, 2.3f));
    /// <summary>Mouths farther away from the hero than this do not react (as before).</summary>
    const double MouthRange = 150;

    readonly Dictionary<int, List<MeshInstance3D>> _mouthMeshes = new();
    static StandardMaterial3D _mouthGlow;
    int _litMouth = -1;
    (double X, double Z) _walkGoal;

    /// <summary>Mouth lit up right now (-1 = none; tests).</summary>
    public int LitMouth => _litMouth;
    /// <summary>Cave the hero walks to after a click on its mouth (-1 = none).</summary>
    public int WalkingTo => _pending is { Action: CaveAction.Enter } p ? p.Cave : -1;
    /// <summary>Walks to a mouth that another order cancelled (tests).</summary>
    public int EntersCancelled { get; private set; }

    /// <summary>The middle of a mouth's opening in the 3D scene (tests aim at it).</summary>
    public Vector3? MouthPoint(int cave) =>
        _mouths.TryGetValue(cave, out var m) ? m.Node.Position + new Vector3(0f, 1.3f, 0f) : null;

    /// <summary>The cave whose mouth is under a screen position, nearest to the camera first (hills in front hide it); null = none.</summary>
    public CaveSite PickMouth(Vector2 screen)
    {
        var cam = _view?.Rig?.Camera;
        var p = _view?.Player;
        if (cam == null || p == null || _caves == null || HeroCave >= 0) return null;
        Vector3 from = cam.ProjectRayOrigin(screen), dir = cam.ProjectRayNormal(screen);
        CaveSite best = null;
        float bestD = float.MaxValue;
        foreach (var (id, m) in _mouths)
        {
            var s = _caves.Get(id);
            if (s == null || CaveRaidRules.HeroEnters && Dist(p.WorldX, p.WorldZ, s.EntranceX, s.EntranceZ) > MouthRange) continue; // 0.53: soldiers are sent from anywhere
            var turn = new Basis(Vector3.Up, -s.EntranceFacing);
            Vector3 o = turn * (from - m.Node.Position), d = turn * dir;
            if (!RayHits(o, d, MouthBox, out float t) || t >= bestD || HillInFront(from, dir, t)) continue;
            best = s;
            bestD = t;
        }
        return best;
    }

    static bool RayHits(Vector3 o, Vector3 d, Aabb box, out float t)
    {
        float t0 = 0f, t1 = float.MaxValue;
        t = 0f;
        for (int i = 0; i < 3; i++)
        {
            float lo = box.Position[i], hi = box.End[i];
            if (Mathf.Abs(d[i]) < 1e-7f)
            {
                if (o[i] < lo || o[i] > hi) return false;
                continue;
            }
            float a = (lo - o[i]) / d[i], b = (hi - o[i]) / d[i];
            t0 = Mathf.Max(t0, Mathf.Min(a, b));
            t1 = Mathf.Min(t1, Mathf.Max(a, b));
            if (t0 > t1) return false;
        }
        t = t0;
        return true;
    }

    /// <summary>The ground covers the view before distance <paramref name="t"/> (the last metre and a half belongs to the rock around the mouth).</summary>
    bool HillInFront(Vector3 from, Vector3 dir, float t)
    {
        for (float k = 1f; k < t - 1.5f; k += 1f)
        {
            var at = from + dir * k;
            if (at.Y < Ground(at.X + _view.OriginX, at.Z + _view.OriginZ) - 0.1f) return true;
        }
        return false;
    }

    /// <summary>A unit or a bag in front of the mouth goes first.</summary>
    bool MouthCovered(Vector2 screen) => _view.Units?.PickUnit(screen) != null || _view.Player.PickPile(screen) != null;

    (string Id, string Title, string Detail)? HoverMouth(Vector2 screen)
    {
        if (_view.Player is { } hero && PickHaul(screen) is { } chest && !MouthCovered(screen)) // 0.53
            return ($"haul:{chest.Id}", CaveRaidRules.TextChest, hero.CommandLine(CaveRaidRules.TextOpen));
        if (_view.Player is not { } p || PickMouth(screen) is not { } s || MouthCovered(screen)) return null;
        return ($"cave:{s.Id}", CaveFindRules.Label(s, _session?.Caves?.Get(s.Id), _session?.CavesKnown), p.CommandLine(CaveRaidRules.HeroEnters ? CaveRules.TextEnter : CaveRaidRules.TextSend));
    }

    /// <summary>The right click on a mouth: the hero drops what he does, walks there and goes in.</summary>
    bool ClickMouth(Vector2 screen)
    {
        if (ClickHaul(screen)) return true; // 0.53
        if (PickMouth(screen) is not { } s || MouthCovered(screen)) return false;
        if (!CaveRaidRules.HeroEnters) // 0.53: he stays outside, soldiers go in
        {
            RaidRequested?.Invoke(s.Id, null);
            return true;
        }
        WalkAndUse(s.Id, CaveAction.Enter, s.EntranceX, s.EntranceZ);
        return true;
    }

    /// <summary>The hero drops what he does, walks to a mouth or a chest and uses it.</summary>
    void WalkAndUse(int id, CaveAction action, double x, double z)
    {
        var p = _view.Player;
        p.StopGathering();
        p.StopPickup();
        p.StopDrinking();
        p.StopUsing();
        p.StopPullSapling();
        p.StopAttack();
        _pending = (id, action, x, z);
        _pendingTime = 0;
        if (Dist(p.WorldX, p.WorldZ, x, z) > CaveDatabase.Data.UseReach - 0.3) p.WalkTo(x, z);
        _walkGoal = (p.TargetX, p.TargetZ);
    }

    /// <summary>The hero got another order (or stopped) before he was there.</summary>
    bool OtherOrder(PlayerCharacter p) =>
        !p.HasTarget || p.AttackTargetId != 0 || Math.Abs(p.TargetX - _walkGoal.X) + Math.Abs(p.TargetZ - _walkGoal.Z) > 0.01;

    /// <summary>Lights up the mouth under the mouse, or the one he walks to.</summary>
    void UpdateMouthGlow()
    {
        int want = WalkingTo;
        if (_view.Player?.HoverPlace is { } h && h.StartsWith("cave:") && int.TryParse(h.AsSpan(5), out int id)) want = id;
        if (want == _litMouth) return;
        Light(_litMouth, false);
        Light(want, true);
        _litMouth = want;
    }

    void Light(int cave, bool on)
    {
        if (cave < 0 || !_mouths.TryGetValue(cave, out var m)) return;
        if (!_mouthMeshes.TryGetValue(cave, out var list))
        {
            _mouthMeshes[cave] = list = new List<MeshInstance3D>();
            void Collect(Node n)
            {
                if (n is MeshInstance3D g && g.GetActiveMaterial(0) != _hole) list.Add(g); // the opening stays dark
                foreach (var c in n.GetChildren()) Collect(c);
            }
            Collect(m.Node);
        }
        _mouthGlow ??= new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = new Color(1f, 0.86f, 0.45f, 0.24f), // the highlight colour of buildings
        };
        foreach (var g in list)
            if (IsInstanceValid(g)) g.MaterialOverlay = on ? _mouthGlow : null;
        m.Label.Modulate = on ? new Color(1f, 1f, 1f) : new Color(1f, 0.92f, 0.75f);
        m.Label.OutlineModulate = on ? new Color(0.45f, 0.25f, 0f) : new Color(0f, 0f, 0f);
    }
}
