using System;
using System.Collections.Generic;
using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

/// <summary>
/// 0.40: the hero never stands in what is being built. <see cref="SpotBeside"/> finds the nearest free spot beside a
/// footprint (StandRules): the placement of a building on the spot he stands on waits until he has walked out (Main), and
/// work on a site is only begun from outside (<see cref="WalkOutFirst"/>). A site that appears around him all the same
/// (he walked in while the placement was on its way to the server) does not throw him out any more: it lets him
/// through while he walks to the nearest side.
/// </summary>
public partial class PlayerCharacter
{
    const float LeaveSeconds = 4f;
    long _leaving;
    float _leaveLeft;

    /// <summary>Sites the hero walked out of after they appeared around him (tests).</summary>
    public int WalkOuts { get; private set; }

    /// <summary>The hero stands where a building of this footprint and level would stand (paths go under him).</summary>
    public bool StandsIn(BuildingDef def, Footprint f, int level)
    {
        if (def == null || WayRules.IsPath(def) || Swimming || !StandRules.InWay(f, WorldX, WorldZ)) return false;
        bool ground = level == 0 || LevelRules.IsPlatform(def); // a platform stands on posts from the ground
        return ground ? Level == 0 && !OnStructure : OnStructure && Level == level;
    }

    /// <summary>The nearest free spot beside the footprints, first one he can walk to straight; null = none.</summary>
    public (double X, double Z)? SpotBeside(IReadOnlyList<Footprint> sites)
    {
        float h = OnStructure ? _surface : GroundAt(WorldX, WorldZ);
        return StandRules.Beside(sites, WorldX, WorldZ, (x, z) => CanStand(x, z)
                   && NavSearch.CanWalkStraight(_nav, WorldX, WorldZ, h, Level, OnStructure, new NavPoint(x, z, Level, h, OnStructure)))
               ?? StandRules.Beside(sites, WorldX, WorldZ, CanStand);
    }

    /// <summary>Free ground (or the same platform) to stand on at (x, z).</summary>
    bool CanStand(double x, double z)
    {
        if (!_gen.InBounds(x, z) || _obstacles.Clearance(x, z) < Radius + 0.04 || _obstacles.ExtraBlocks(x, z, Radius)) return false;
        if (OnStructure) return LevelRules.StepTo(LevelStore, GroundAt, _surface, x, z) is { OnStructure: true };
        float g = GroundAt(x, z);
        return WaterLevel - g < 0.6f && Mathf.Abs(g - GroundAt(WorldX, WorldZ)) <= Distance(x, z) * MaxGrade + 0.1f;
    }

    /// <summary>True for work that is done from beside the building: building, upgrading, repairing, tearing down.</summary>
    static bool WorkedFromOutside(Building b) =>
        !WayRules.IsPath(BuildingDatabase.Get(b.Def)) && (b.Construction != null || b.Upgrade != null || DemolishRules.Running(b) || DefenseRules.NeedsRepair(b));

    /// <summary>
    /// He wants to work on a building but stands in its footprint (a field, a pasture, a gate): walks to the nearest free
    /// side. True = on the way, the work waits.
    /// </summary>
    bool WalkOutFirst(Building b, Footprint f)
    {
        if (OnStructure || !WorkedFromOutside(b)) return _walkingOut = false;
        double d = f.DistanceTo(WorldX, WorldZ);
        if (_walkingOut && HasTarget && d < StandRules.Clear) return true; // not right at the edge: on to the spot
        _walkingOut = false;
        if (!StandRules.InWay(f, WorldX, WorldZ) || ++_useTries > 3) return false;
        if (SpotBeside(new[] { f }) is not { } spot) return false; // closed in: from where he stands, as before
        WalkTo(spot.X, spot.Z);
        return _walkingOut = true;
    }

    bool _walkingOut;

    /// <summary>A building was added or changed: does it stand around the hero now? Then he walks out of it.</summary>
    void CheckWalledIn(Building b)
    {
        if (_obstacles == null || _leaving != 0 || OnStructure || Swimming || Airborne || !IsInsideTree()) return;
        var def = BuildingDatabase.Get(b.Def);
        var f = b.GetFootprint(def);
        if (f.DistanceTo(WorldX, WorldZ) >= Radius - 0.02 || !_obstacles.Blocks(b)) return;
        if (SpotBeside(new[] { f }) is not { } spot) return;
        _leaving = b.Id;
        _leaveLeft = LeaveSeconds;
        _obstacles.PassThrough = b.Id;
        WalkOuts++;
        SetMoveTarget(spot.X, spot.Z);
    }

    /// <summary>Ends the passage as soon as he is out (or after a few seconds).</summary>
    void UpdateLeaving(float dt)
    {
        if (_leaving == 0) return;
        var b = _session?.Buildings.Get(_leaving);
        _leaveLeft -= dt;
        if (b != null && _leaveLeft > 0f && b.GetFootprint().DistanceTo(WorldX, WorldZ) < Radius) return;
        _leaving = 0;
        _obstacles.PassThrough = 0;
    }
}
