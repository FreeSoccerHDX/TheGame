using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.37 portals on the client: the window "Portal" (using a finished portal opens it), the build preview refuses portals
// near enemy villages like the server (PortalRules.NearProblem), and PortalTravelEvent moves the own hero and shows a
// flash at both portals (src/Game/Portals.cs, src/Net/GameAuthority.Portals.cs). 0.40: MainPortalGate.cs shows the
// warm-up, the screen transition and the arrival of heroes.
public partial class Main
{
    IGameActions _portalActions;

    /// <summary>0.37: trips seen by this client (tests): own hero trips, all trips.</summary>
    int _portalOwnTrips, _portalTripsSeen;

    void BindPortals()
    {
        if (_portalActions != null) _portalActions.EventReceived -= OnPortalEvent;
        _portalActions = _session?.Actions;
        if (_portalActions != null) _portalActions.EventReceived += OnPortalEvent;
        ResetPortalGate(); // 0.40 (MainPortalGate.cs)
        var window = PortalWindow.Ensure(_hud, _session);
        window.HeroPosition = () => _world?.Player is { } p ? (p.WorldX, p.WorldZ) : null;
        _hud.Build.ExtraProblem = PortalPreviewProblem;
        BindPortals42(); // 0.42: placement distances, map names, name field (MainPortals42.cs)
    }

    /// <summary>The build preview: a portal near an NPC settlement, a camp or a clan at war is refused like on the server.</summary>
    string PortalPreviewProblem(BuildingDef def, Footprint f)
    {
        if (def?.MaxPerClan > 0 && CastleRules.LimitProblem(def, VillageRules.LocalTeam, _session?.Buildings?.All) is { } limit) return limit; // 0.45: one Burg per clan
        if (!PortalRules.IsPortal(def) || _session == null) return null;
        var teams = _session.Teams;
        return PortalRules.NearProblem(f, VillageRules.LocalTeam, _world?.Generator?.Factions?.Sites,
            id => _session.Factions?.Get(id) is { Abandoned: true }, _session.Factions?.Camps, _session.Buildings?.Near(f.CenterX, f.CenterZ, PortalRules.EnemyRadius + 4),
            (a, b) => teams != null && teams.Stance(a, b) == DiplomacyStance.War, t => teams?.NameOf(t));
    }

    /// <summary>A finished portal was used (clicked): its window.</summary>
    bool PortalUsed(Building building, BuildingDef def)
    {
        if (!PortalRules.IsPortal(def)) return false;
        if (building.Construction != null) return false;
        _hud.Crafting.Close();
        _hud.Storage.Close();
        PortalWindow.Find(_hud)?.OpenFor(building.Id);
        return true;
    }

    void OnPortalEvent(GameEvent e)
    {
        if (_world == null || _session == null) return;
        if (e is PortalGateEvent g) OnPortalGate(g); // 0.40 (MainPortalGate.cs)
        if (e is not PortalTravelEvent t) return;
        _portalTripsSeen++;
        var fx = PortalDeparted(t);
        if (fx == null)
            foreach (long id in new[] { t.From, t.To })
                if (_session.Buildings.Get(id) is { } b)
                {
                    var f = b.GetFootprint();
                    var at = new Vector3((float)(f.CenterX - _world.OriginX), PortalFx.FloorOf(_world, b), (float)(f.CenterZ - _world.OriginZ));
                    PortalModels.Flash(_world, at);
                    AudioManager.PlayAt(Sfx.PortalArrive, at, t.NetId == 0 ? -10f : 0f); // units: quieter
                }
        if (t.NetId == 0 || t.NetId != _portalActions?.LocalNetId || _world.Player == null)
        {
            fx?.SoundArrival();
            return;
        }
        _portalOwnTrips++;
        PortalWindow.Find(_hud)?.Close();
        _world.Player.StopAttack();
        _world.TeleportPlayer(t.X, t.Z);
        if (t.Facing is { } facing) _world.Player.Facing = (float)facing; // 0.40: looks out of the gate
        PortalArrived(t);
        fx?.SoundArrival();
    }
}
