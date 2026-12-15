using System;
using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.42 portals on the client: while a portal is placed, the cursor hint lists the nearest own portals with their
// distance and whether they are in range (PortalRules.PlacementLinks) and PortalLinkOverlay draws a line to each; the
// map shows the portals of the village with their names (layer "Portale"); typing a name in the portal window stops the
// hero's keys.
public partial class Main
{
    void BindPortals42()
    {
        _hud.Build.ExtraHint = PortalPlacementHint;
        var window = PortalWindow.Find(_hud);
        if (window != null)
        {
            window.Typing -= OnPortalTyping;
            window.Typing += OnPortalTyping;
        }
        PortalLinkOverlay.Ensure(_hud, () => _world, () => _hud?.Build, PortalPlacementLinks);
        PortalMapLayer.Register();
    }

    void OnPortalTyping(bool typing)
    {
        if (_world == null || _state != State.Playing) return;
        _world.InputEnabled = !typing && !_overlay.IsOpen;
    }

    /// <summary>0.42: the range of a new portal (level 1) of the local team.</summary>
    double LocalPortalRange() => PortalRules.Range(_session?.Tech?.Modifier(VillageRules.LocalTeam, PortalRules.KeyRange) ?? 0);

    /// <summary>0.42: the own portals seen from a portal about to stand on <paramref name="f"/>.</summary>
    List<PortalRules.PlacementLink> PortalPlacementLinks(Footprint f)
    {
        if (_session?.Buildings == null) return new List<PortalRules.PlacementLink>();
        return PortalRules.PlacementLinks(f, _session.Buildings.All, LocalPortalRange(),
            b => PortalRules.Range(_session.Tech?.Modifier(VillageRules.TeamOf(b), PortalRules.KeyRange) ?? 0, b),
            team => team == VillageRules.LocalTeam);
    }

    /// <summary>0.42: the cursor hint while placing a portal.</summary>
    string PortalPlacementHint(BuildingDef def, Footprint f) =>
        !PortalRules.IsPortal(def) || _session == null ? null : PortalRules.PlacementText(PortalPlacementLinks(f), LocalPortalRange());
}
