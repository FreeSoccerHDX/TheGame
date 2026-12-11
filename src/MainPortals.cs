using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;
using ModularSandbox.World;

namespace ModularSandbox;

// 0.37 portals on the client: the window "Portal" (using a finished portal opens it), the build preview refuses portals
// near enemy villages like the server (PortalRules.NearProblem), and PortalTravelEvent moves the own hero and shows a
// flash at both portals (src/Game/Portals.cs, src/Net/GameAuthority.Portals.cs).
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
        var window = PortalWindow.Ensure(_hud, _session);
        window.HeroPosition = () => _world?.Player is { } p ? (p.WorldX, p.WorldZ) : null;
        _hud.Build.ExtraProblem = PortalPreviewProblem;
    }

    /// <summary>The build preview: a portal near an NPC settlement, a camp or a clan at war is refused like on the server.</summary>
    string PortalPreviewProblem(BuildingDef def, Footprint f)
    {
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
        if (e is not PortalTravelEvent t || _world == null || _session == null) return;
        _portalTripsSeen++;
        foreach (long id in new[] { t.From, t.To })
            if (_session.Buildings.Get(id) is { } b)
            {
                var f = b.GetFootprint();
                float y = Mathf.Max(TileBuilder.SurfaceHeight(_world.Generator, f.CenterX, f.CenterZ), 0f);
                PortalModels.Flash(_world, new Vector3((float)(f.CenterX - _world.OriginX), y, (float)(f.CenterZ - _world.OriginZ)));
            }
        if (t.NetId == 0 || t.NetId != _portalActions?.LocalNetId || _world.Player == null) return;
        _portalOwnTrips++;
        PortalWindow.Find(_hud)?.Close();
        _world.Player.StopAttack();
        _world.TeleportPlayer(t.X, t.Z);
        AudioManager.Play(Sfx.EventNotice);
    }
}
