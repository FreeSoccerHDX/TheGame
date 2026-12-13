using System;
using System.Collections.Generic;
using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

// 0.40 the hero at a portal (src/Game/PortalGate.cs): a right click on an own finished portal walks to its front and into the
// gate, and in the passage he stands on the portal's floor (on a slope the floor lies above the ground, like every foundation).
public partial class PlayerCharacter
{
    readonly List<Building> _gateNear = new();

    /// <summary>"move_to" on an own finished portal: walk into its gate. False = no such portal under the cursor.</summary>
    bool ClickPortal(Vector2 screen) =>
        PickBuilding(screen) is { } b && PortalRules.IsPortal(b) && VillageRules.TeamOf(b) == VillageRules.LocalTeam && PortalRules.Ready(b) && WalkIntoPortal(b);

    /// <summary>Walks through the front into the middle of the gate; the server starts the journey there.</summary>
    public bool WalkIntoPortal(Building b)
    {
        var def = b == null ? null : BuildingDatabase.Get(b.Def);
        if (Swimming || !PortalGateRules.HasGate(b, def)) return false;
        var (x, z) = PortalGateRules.Middle(b, def);
        // Already in the passage or straight before or behind its opening: directly; else round to the front.
        var p = PortalGateRules.Passage(b, def);
        bool inLine = b.GetFootprint(def).W > b.GetFootprint(def).D ? Math.Abs(WorldX - x) < 1.4 : Math.Abs(WorldZ - z) < 1.4;
        if (p.DistanceTo(WorldX, WorldZ) < 2.5 && inLine) SetMoveTarget(x, z);
        else WalkTo(x, z, notify: true);
        return true;
    }

    /// <summary>Height added to the ground in the passage of a portal (blends in over the last 0.7 m before it).</summary>
    float GateLift(float ground)
    {
        if (_session?.Buildings is not { } store || _view == null) return 0f;
        store.Near(WorldX, WorldZ, 6, _gateNear);
        float lift = 0f;
        foreach (var b in _gateNear)
        {
            if (!PortalRules.IsPortal(b)) continue;
            var def = BuildingDatabase.Get(b.Def);
            if (!PortalGateRules.HasGate(b, def)) continue;
            double d = PortalGateRules.Passage(b, def).DistanceTo(WorldX, WorldZ);
            if (d >= 0.7) continue;
            float floor = PortalFx.FloorOf(_view, b) + PortalGateRules.SlabHeight;
            lift = Mathf.Max(lift, (floor - ground) * (float)(1.0 - d / 0.7));
        }
        return lift;
    }
}
