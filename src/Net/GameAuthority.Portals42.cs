using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.42 portal names (rules in src/Game/Portals.cs): PortalCommand "name" sets Building.PortalName of an own or clan
// portal (also a site); it is saved and synced with the building (NetInterest.CoarseKey: to everybody, for the map and
// the target lists). The level of a portal ("Ausbau", the 0.15 building upgrade) raises its range: PortalRange(Building).
public sealed partial class GameAuthority
{
    /// <summary>0.42: a portal got a new name: portal, name ("" = none; tests, logs).</summary>
    public event System.Action<Building, string> PortalRenamed;

    void PortalRename(int netId, PortalCommand c)
    {
        var b = Buildings?.Get(c.BuildingId);
        if (!PortalRules.IsPortal(b)) { PortalRefuse(netId, PortalRules.TextGone); return; }
        if (netId != 0 && !MayUsePortalTeam(netId, VillageRules.TeamOf(b))) { PortalRefuse(netId, PortalRules.TextNotOwn); return; }
        string name = PortalRules.CleanName(c.Name);
        string now = name.Length == 0 ? null : name;
        if (b.PortalName == now) return;
        b.PortalName = now;
        BroadcastBuilding(b, netId);
        PortalRenamed?.Invoke(b, name);
    }
}
