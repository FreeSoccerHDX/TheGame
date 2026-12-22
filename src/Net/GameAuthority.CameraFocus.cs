using System;
using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.37: camera points (CameraFocusRules in src/Game/CameraFocus.cs has the rules and the anti-spying limit).
//
// Every player reports where its camera looks (CameraFocusCommand, free camera included, at most twice a second when
// it moved). The authority keeps the limited point per player and uses it
// - in the one near test NearAnyPlayer (GameAuthority.UnitSim.cs): units, buildings, power and despawns near the camera
//   run the exact simulation like those near the hero (radius − CameraFocusRules.NearMargin);
// - for the guests' unit interest (FlushUnits, SendUnitMoves, ForgetFarUnits): units within
//   CameraFocusRules.UnitInterestRadius of the camera point are sent with every sync;
// - for the guests' region interest (TickInterest): regions around the camera point join the area;
// - for nearby visual events (arrows, blows, hits: PlayerSees).
// A player without reports has no camera point: everything works as before 0.37. A zoomed-out camera (Far) has none for the
// simulation; 0.47.1: its point still counts for what a guest receives (ViewCamera), like the host who reads everything.
public sealed partial class GameAuthority
{
    sealed class CameraPoint
    {
        public double X, Z;
        public CameraFocusRules.Anchor How;
        public bool Valid;
        /// <summary>0.47.1: the point counts for what the player receives (also zoomed far out, where Valid is false).</summary>
        public bool View;
    }

    readonly Dictionary<int, CameraPoint> _cameras = new();
    /// <summary>Valid camera points (refreshed with the unit classification; NearAnyPlayer walks this list).</summary>
    readonly List<CameraPoint> _cameraList = new();

    /// <summary>Camera reports received and how many were pulled back by the anti-spying rule (tests, profiler notes).</summary>
    public long CameraReports { get; private set; }
    public long CameraClamped { get; private set; }

    bool HandleCameraFocus(int netId, Player p, GameCommand command)
    {
        if (command is not CameraFocusCommand c) return false;
        CameraReports++;
        if (!_cameras.TryGetValue(netId, out var cam)) _cameras[netId] = cam = new CameraPoint();
        if (!double.IsFinite(c.X) || !double.IsFinite(c.Z))
        {
            cam.Valid = cam.View = false;
            cam.How = CameraFocusRules.Anchor.None;
        }
        else
        {
            int team = TeamOf(netId);
            var (x, z, how) = CameraFocusRules.Limit(p.X, p.Z, c.X, c.Z,
                (bx, bz, r) => OwnBuildingNear(team, bx, bz, r), (ux, uz, r) => OwnUnitNear(team, ux, uz, r));
            if (how == CameraFocusRules.Anchor.Clamped) CameraClamped++;
            cam.X = x;
            cam.Z = z;
            cam.How = how;
            cam.View = how != CameraFocusRules.Anchor.None;
            cam.Valid = cam.View && !c.Far;
        }
        RefreshCameraList();
        return true;
    }

    readonly List<Building> _camNear = new();

    bool OwnBuildingNear(int team, double x, double z, double radius)
    {
        Buildings.Near(x, z, radius, _camNear);
        foreach (var b in _camNear)
            if (b.Team == team && b.GetFootprint().DistanceTo(x, z) <= radius) return true; // Near gives candidates only
        return false;
    }

    bool OwnUnitNear(int team, double x, double z, double radius)
    {
        double r2 = radius * radius;
        foreach (var u in Units.All)
        {
            if (u.Team != team) continue;
            double dx = u.X - x, dz = u.Z - z;
            if (dx * dx + dz * dz <= r2) return true;
        }
        return false;
    }

    /// <summary>
    /// Rebuilds the list of valid camera points: drops points of players that left, and points accepted only for the hero
    /// once the hero walked away from them (without a new report; anti-spying).
    /// </summary>
    void RefreshCameraList()
    {
        _cameraList.Clear();
        if (_cameras.Count == 0) return;
        List<int> gone = null;
        foreach (var (netId, cam) in _cameras)
        {
            if (!_players.TryGetValue(netId, out var p))
            {
                (gone ??= new List<int>()).Add(netId);
                continue;
            }
            if (cam.View && cam.How is CameraFocusRules.Anchor.Hero or CameraFocusRules.Anchor.Clamped)
            {
                double dx = cam.X - p.X, dz = cam.Z - p.Z, max = CameraFocusRules.MaxFromHero + 10;
                if (dx * dx + dz * dz > max * max) cam.Valid = cam.View = false;
            }
            if (cam.Valid) _cameraList.Add(cam);
        }
        if (gone != null)
            foreach (int id in gone) _cameras.Remove(id);
    }

    /// <summary>The player's valid camera point (false: none, e.g. zoomed out).</summary>
    public bool TryGetCameraPoint(int netId, out double x, out double z)
    {
        bool ok = _cameras.TryGetValue(netId, out var c) && c.Valid;
        x = ok ? c.X : 0;
        z = ok ? c.Z : 0;
        return ok;
    }

    /// <summary>How the player's camera point was accepted (tests and the debug notice).</summary>
    public CameraFocusRules.Anchor CameraAnchorOf(int netId) => _cameras.TryGetValue(netId, out var c) ? c.How : CameraFocusRules.Anchor.None;

    CameraPoint ValidCamera(int netId) => _journeys.TryGetValue(netId, out var j) ? j.Ahead // 0.40: during a portal trip's warm-up the target portal
        : _cameras.TryGetValue(netId, out var c) && c.Valid ? c : null;

    /// <summary>0.47.1: the point the player looks at for what it receives: as <see cref="ValidCamera"/>, but also while zoomed far out.</summary>
    CameraPoint ViewCamera(int netId) => _journeys.TryGetValue(netId, out var j) ? j.Ahead
        : _cameras.TryGetValue(netId, out var c) && c.View ? c : null;

    /// <summary>Near visual events (arrows, blows, hits): within <paramref name="radius"/> of the hero or within the unit interest of the camera point.</summary>
    bool PlayerSees(int netId, Player p, double x, double z, double radius)
    {
        double dx = p.X - x, dz = p.Z - z;
        if (dx * dx + dz * dz <= radius * radius) return true;
        var c = ValidCamera(netId);
        if (c == null) return false;
        double cx = c.X - x, cz = c.Z - z, r = Math.Min(radius, CameraFocusRules.UnitInterestRadius);
        return cx * cx + cz * cz <= r * r;
    }

    /// <summary>
    /// Is this unit in the player's unit interest (hero radius or camera point)? <paramref name="fast"/>: every sync.
    /// <paramref name="far"/> (0.47.1): a peaceful unit beyond the old radius, up to UnitLod.FarInterestRadius: state and position
    /// together once a second. Wolves and bandits keep the old radius (nobody draws them farther away).
    /// </summary>
    static bool InUnitInterest(Player p, CameraPoint c, Unit u, out bool fast, out bool far)
    {
        far = false;
        if (InNearInterest(p, c, u.X, u.Z, out fast)) return true;
        if (CombatRules.IsHostile(u)) return false;
        const double r2 = UnitLod.FarInterestRadius * UnitLod.FarInterestRadius;
        double dx = p.X - u.X, dz = p.Z - u.Z;
        far = dx * dx + dz * dz <= r2;
        if (!far && c != null)
        {
            dx = c.X - u.X;
            dz = c.Z - u.Z;
            far = dx * dx + dz * dz <= r2;
        }
        return far;
    }

    static bool InNearInterest(Player p, CameraPoint c, double x, double z, out bool fast)
    {
        double dx = p.X - x, dz = p.Z - z, d2 = dx * dx + dz * dz;
        bool hero = d2 <= UnitLod.InterestRadius * UnitLod.InterestRadius;
        fast = hero && d2 <= UnitLod.FastSyncRadius * UnitLod.FastSyncRadius;
        if (c != null && !fast)
        {
            double cx = c.X - x, cz = c.Z - z;
            if (cx * cx + cz * cz <= CameraFocusRules.UnitInterestRadius * CameraFocusRules.UnitInterestRadius)
            {
                fast = c.Valid || c.How == CameraFocusRules.Anchor.None; // what the camera looks at moves smoothly (5 a second); zoomed far out (0.47.1) or not
                return true;
            }
        }
        return hero;
    }

    /// <summary>Test op of DebugInterestCommand: "camera-info" answers with the sender's camera point.</summary>
    public const string CameraNotice = "Kamerapunkt ";

    /// <summary>Does this unit run the coarse simulation now? (tests; false for unknown units)</summary>
    public bool IsUnitCoarse(long id) => Units.Get(id) is { } u && Brain(u).Coarse;

    bool HandleCameraDebug(int netId, DebugInterestCommand d)
    {
        if (d.Op == "camera-clear")
        {
            // Test cleanup: removes the sender's team's workers within Count metres of (X, Z).
            int team = TeamOf(netId);
            double r = Math.Clamp(d.Count, 1, 60);
            var drop = new List<long>();
            foreach (var u in Units.All)
                if (u.Team == team && u.Kind == UnitRules.Worker && Math.Abs(u.X - d.X) <= r && Math.Abs(u.Z - d.Z) <= r) drop.Add(u.Id);
            foreach (long id in drop) RemoveUnit(id);
            Sink?.Send(netId, new NoticeEvent(CameraNotice + "cleared " + drop.Count, false));
            return true;
        }
        if (d.Op != "camera-info") return false;
        var c = ValidCamera(netId);
        Sink?.Send(netId, new NoticeEvent(c == null
            ? CameraNotice + "none " + CameraAnchorOf(netId)
            : FormattableString.Invariant($"{CameraNotice}{c.X:0.0} {c.Z:0.0} {c.How}"), false));
        return true;
    }
}
