using System;
using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.42: hostiles appear out of sight of every colony (rules: src/Game/SpawnSafety.cs). Wolf packs and new bandit camps skip
// spots too close to any building, hero or camera point; camps refill and grow only unwatched; raids (camps, factions,
// bandit events) and the enemies of world events are pushed outwards, away from the village they go for, until clear.
public sealed partial class GameAuthority
{
    readonly List<Building> _keepNear = new();

    /// <summary>Distance (m) from (x, z) to the nearest building footprint of any team, at most <paramref name="cap"/>.</summary>
    double BuildingDistance(double x, double z, double cap)
    {
        double best = cap;
        if (Buildings == null) return best;
        Buildings.Near(x, z, cap, _keepNear);
        foreach (var b in _keepNear) best = Math.Min(best, b.GetFootprint().DistanceTo(x, z));
        return best;
    }

    /// <summary>Distance (m) from (x, z) to the nearest hero or camera point, at most <paramref name="cap"/>.</summary>
    double WatcherDistance(double x, double z, double cap)
    {
        double best = cap;
        foreach (var p in _players.Values) best = Math.Min(best, Dist(p.X, p.Z, x, z));
        foreach (var c in _cameraList) best = Math.Min(best, Dist(c.X, c.Z, x, z));
        return best;
    }

    /// <summary>How clear a spawn spot is (≥ 1 = allowed, see <see cref="SpawnSafety.Clearance"/>).</summary>
    public double SpawnClearance(double x, double z) =>
        SpawnSafety.Clearance(BuildingDistance(x, z, SpawnSafety.BuildingKeep * 2), WatcherDistance(x, z, SpawnSafety.PlayerKeep * 2));

    /// <summary>True if a hostile may appear at (x, z): far enough from every building, hero and camera point.</summary>
    public bool SpawnClear(double x, double z) => SpawnClearance(x, z) >= 1;

    /// <summary>
    /// The spawn spot for enemies that go for (targetX, targetZ): (x, z) when clear, else pushed outwards along the line from
    /// the target (and a little to the sides) in PushStep steps up to MaxPush, on dry ground they can walk to the target from.
    /// Nothing clear (a small island all built over): (x, z) as it was.
    /// </summary>
    public (double X, double Z) ClearSpawn(double x, double z, double targetX, double targetZ)
    {
        if (SpawnClear(x, z)) return (x, z);
        double dx = x - targetX, dz = z - targetZ, d = Math.Sqrt(dx * dx + dz * dz);
        double a0 = d < 1 ? 0 : Math.Atan2(dz, dx);
        for (double push = SpawnSafety.PushStep; push <= SpawnSafety.MaxPush + 1e-6; push += SpawnSafety.PushStep)
            foreach (double side in SpawnSafety.SideAngles)
            {
                double a = a0 + side, r = d + push;
                double px = targetX + Math.Cos(a) * r, pz = targetZ + Math.Sin(a) * r;
                if (!DryGround(px, pz) || !OnFoot(px, pz, targetX, targetZ)) continue;
                if (SpawnClear(px, pz)) return (px, pz);
            }
        return (x, z);
    }
}
