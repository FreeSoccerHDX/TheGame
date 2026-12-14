using System;
using System.Collections.Generic;

namespace Gnomeworks.Game;

// 0.40 the walk-through gate of a portal (building.portal is 6×3 now, the depth stayed). Local frame: "side" along the wide
// front, "out" towards the front (MineRules.Front, turned with the building), both from the footprint centre.
// - Solid: one cell (pillar) at each end of the wide side over the whole depth; the four cells between are the passage.
//   Only a finished portal has a passage; a site blocks like every building. A mod that makes portals narrower than four
//   cells gets a portal without a passage (the window still works).
// - Who walks through: figures whose start or goal lies in the passage (NavSearch); for everybody else the portal stays one
//   block, so no walk leads through a gate by accident. A walk into the gate comes from the front (its back edge counts as
//   closed for that search) unless a building covers the front.
// - The journey (GameAuthority.PortalGate.cs): a hero in the middle of the passage (TriggerDepth) starts the trip to the
//   bound Heimportal; the window's "Reisen" starts one from anywhere in reach. It takes WarmupSeconds of simulated time and
//   ends without any cost when he is hit, falls or goes away from the gate (StrayDistance). He must leave the gate
//   (LeaveSlack) before it reacts to him again.
// Godot-free; used by the authority, both path searches, the hero's collision and the model.
public static class PortalGateRules
{
    /// <summary>Simulated seconds from stepping in (or "Reisen") to the departure.</summary>
    public const double WarmupSeconds = 2.5;
    /// <summary>Cells of a pillar at each end of the wide side.</summary>
    public const int PillarCells = 1;
    /// <summary>The gate takes a hero this close (m, along the depth) to its middle.</summary>
    public const double TriggerDepth = 0.9;
    /// <summary>Outside the passage by more than this (m): he left the gate and it may take him again.</summary>
    public const double LeaveSlack = 0.35;
    /// <summary>A journey ends when the hero is this much farther (m) from the gate's middle than he already was.</summary>
    public const double StrayDistance = 1.6;
    /// <summary>Thickness of the model's floor slab (m): figures in the passage stand on it.</summary>
    public const float SlabHeight = 0.12f;

    public const string TextHurt = "Reise abgebrochen – du wurdest getroffen (nichts bezahlt)";
    public const string TextLeft = "Reise abgebrochen – du hast das Portal verlassen (nichts bezahlt)";
    public const string TextBroken = "Reise abgebrochen – {0} (nichts bezahlt)";
    public const string TextNoTarget = "Dieses Portal hat noch kein Ziel – binde im Fenster ein Heimportal, dann kannst du einfach hindurchgehen";

    /// <summary>A finished portal with a passage.</summary>
    public static bool HasGate(Building b, BuildingDef def) =>
        PortalRules.IsPortal(def) && b != null && b.Construction == null && !BuildAngle.Diagonal(b.Rotation) && def.SizeX >= 2 * PillarCells + 2;

    static (int DX, int DZ) Front(int rotation)
    {
        var (dx, dz) = MineRules.Front(rotation);
        return ((int)Math.Round((double)dx), (int)Math.Round((double)dz));
    }

    /// <summary>The walk-through cells between the pillars.</summary>
    public static Footprint Passage(Building b, BuildingDef def)
    {
        var f = b.GetFootprint(def);
        return Front(b.Rotation).DZ != 0
            ? new Footprint(f.X0 + PillarCells, f.Z0, f.W - 2 * PillarCells, f.D)
            : new Footprint(f.X0, f.Z0 + PillarCells, f.W, f.D - 2 * PillarCells);
    }

    /// <summary>What of a building blocks figures on the ground: the footprint, or the two pillars of a portal.</summary>
    public static IEnumerable<Footprint> SolidParts(Building b, BuildingDef def)
    {
        var f = b.GetFootprint(def);
        if (!HasGate(b, def))
        {
            yield return f;
            yield break;
        }
        if (Front(b.Rotation).DZ != 0)
        {
            yield return new Footprint(f.X0, f.Z0, PillarCells, f.D);
            yield return new Footprint(f.X1 - PillarCells, f.Z0, PillarCells, f.D);
        }
        else
        {
            yield return new Footprint(f.X0, f.Z0, f.W, PillarCells);
            yield return new Footprint(f.X0, f.Z1 - PillarCells, f.W, PillarCells);
        }
    }

    /// <summary>The cells along the back edge of the passage (closed for a walk that goes into the gate).</summary>
    static Footprint BackEdge(Building b, BuildingDef def)
    {
        var p = Passage(b, def);
        var (dx, dz) = Front(b.Rotation);
        if (dz != 0) return new Footprint(p.X0, dz < 0 ? p.Z1 - 1 : p.Z0, p.W, 1);
        return new Footprint(dx < 0 ? p.X1 - 1 : p.X0, p.Z0, 1, p.D);
    }

    /// <summary>
    /// What blocks a path search from (sx, sz) to (gx, gz): the whole footprint, or only the pillars when the way begins or
    /// ends in the passage (going in: also the back edge, unless <paramref name="frontCovered"/>).
    /// </summary>
    public static IEnumerable<Footprint> NavParts(Building b, BuildingDef def, double sx, double sz, double gx, double gz, Func<double, double, bool> frontCovered)
    {
        if (!HasGate(b, def))
        {
            yield return b.GetFootprint(def);
            yield break;
        }
        var p = Passage(b, def);
        bool goal = p.Contains(gx, gz), start = p.Contains(sx, sz);
        if (!goal && !start)
        {
            yield return b.GetFootprint(def);
            yield break;
        }
        foreach (var s in SolidParts(b, def)) yield return s;
        if (!goal || start) yield break;
        var (x, z) = At(b, def, 0, Depth(b, def) * 0.5 + 0.6);
        if (frontCovered?.Invoke(x, z) != true) yield return BackEdge(b, def);
    }

    static double Depth(Building b, BuildingDef def)
    {
        var f = b.GetFootprint(def);
        return Front(b.Rotation).DZ != 0 ? f.D : f.W;
    }

    /// <summary>World position of the local point (side, outwards from the middle).</summary>
    public static (double X, double Z) At(Building b, BuildingDef def, double side, double forward)
    {
        var f = b.GetFootprint(def);
        var (dx, dz) = Front(b.Rotation);
        return (f.CenterX + dx * forward - dz * side, f.CenterZ + dz * forward + dx * side);
    }

    /// <summary>The middle of the gate: where a hero walks to.</summary>
    public static (double X, double Z) Middle(Building b, BuildingDef def)
    {
        var f = b.GetFootprint(def);
        return (f.CenterX, f.CenterZ);
    }

    /// <summary>The hero stands in the middle of the passage: the gate takes him.</summary>
    public static bool Takes(Building b, BuildingDef def, double x, double z)
    {
        if (!HasGate(b, def) || !Passage(b, def).Contains(x, z)) return false;
        var f = b.GetFootprint(def);
        var (dx, dz) = Front(b.Rotation);
        return Math.Abs((x - f.CenterX) * dx + (z - f.CenterZ) * dz) <= TriggerDepth;
    }

    /// <summary>The point lies behind the portal's back edge.</summary>
    public static bool Behind(Building b, BuildingDef def, double x, double z)
    {
        var (mx, mz) = Middle(b, def);
        var (dx, dz) = Front(b.Rotation);
        return (x - mx) * dx + (z - mz) * dz < -Depth(b, def) * 0.5;
    }

    /// <summary>The hero is still in the gate (with a little slack around the passage).</summary>
    public static bool Inside(Building b, BuildingDef def, double x, double z) => HasGate(b, def) && Passage(b, def).DistanceTo(x, z) <= LeaveSlack;

    /// <summary>The hero's facing (radians, 0 = −Z) looking out of a gate at the side <paramref name="rotation"/>.</summary>
    public static double FacingOut(int rotation)
    {
        var (dx, dz) = Front(rotation);
        return Math.Atan2(-dx, -dz);
    }
}
