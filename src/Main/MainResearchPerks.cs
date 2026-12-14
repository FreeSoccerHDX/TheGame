using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.34 research perks in the game flow (src/Game/ResearchPerks.cs, GameAuthority.ResearchPerks.cs):
// - "Wetterkunde": the clock shows tomorrow's forecast only when the local team researched it.
// - "Gedankenlenkung": the build menu places and tears down without the hero's reach; a click on a far own building
//   opens its window (town centre: Dorf, Arbeit, Lager), look-only for taking out, putting in and training (RemoteView).
public partial class Main
{
    /// <summary>The local team researched "Gedankenlenkung".</summary>
    bool LocalNoReachLimit => ResearchPerks.NoReachLimit(_session?.Tech?.Of(VillageRules.LocalTeam));

    /// <summary>The local team researched "Wetterkunde".</summary>
    bool LocalKnowsForecast => ResearchPerks.HasForecast(_session?.Tech?.Of(VillageRules.LocalTeam));

    /// <summary>Authority side (InitTech): logs the test grants ("[perks] debug #2 team 1 tech.mind_control=True"; tools/mp_test.ps1).</summary>
    void InitResearchPerks(GameAuthority authority)
    {
        authority.TechDebugged -= OnTechDebugged;
        authority.TechDebugged += OnTechDebugged;
    }

    static void OnTechDebugged(int netId, int team, string id, bool on) => GD.Print($"[perks] debug #{netId} team {team} {id}={on}");

    /// <summary>BindTech: build menu, clock and hero follow the local team's research.</summary>
    void BindResearchPerks()
    {
        _hud.Build.NoReachLimit = () => LocalNoReachLimit;
        _hud.Clock.ForecastKnown = () => _session?.Tech == null || LocalKnowsForecast;
        if (_world?.Player != null) { _world.Player.OpenBuilding = OpenClickedBuilding; _world.Player.CanOpenHere = CanOpenHere; _world.Player.NoReachLimit = () => LocalNoReachLimit; }
        CraftSources.LocalTech = () => _session?.Tech?.Of(VillageRules.LocalTeam); // 0.40 "Hergestellt in: …"
        RemoteView.NoReachLimit = () => LocalNoReachLimit; // 0.40: building windows stay open from afar
    }

    /// <summary>A left click on a building whose window is out of reach.</summary>
    public static string TextOpenTooFar => $"Zu weit weg zum Öffnen – {Core.InputSetup.DescribeAction("command", 0, shortForm: true)} auf das Gebäude schickt deinen Helden hin";

    /// <summary>
    /// The left click on a building, also in the free camera: next to the hero its window opens; farther away only with
    /// "Gedankenlenkung" (then look-only), else a message. The hero never moves. False = it has no window now (a site, a
    /// wall, a ruin): its card shows instead.
    /// </summary>
    bool OpenClickedBuilding(Building b)
    {
        var def = BuildingDatabase.Get(b?.Def);
        if (def == null || _state != State.Playing || _session == null || _overlay.IsOpen || !PlayerCharacter.HasWindow(b, def)) return false;
        if (InOpenReach(b, def)) OpenBuildingWindow(b, def);
        else if (!MayUseRemotely(b) || !OpenRemotely(b, def)) _hud.Feed.Message(TextOpenTooFar);
        return true;
    }

    bool CanOpenHere(Building b) => BuildingDatabase.Get(b?.Def) is { } def && (InOpenReach(b, def) || MayUseRemotely(b));

    /// <summary>The hero stands next to the building or within the range in which its window stays open.</summary>
    bool InOpenReach(Building b, BuildingDef def)
    {
        if (_world?.Player is not { } p) return false;
        double edge = b.GetFootprint(def).DistanceTo(p.WorldX, p.WorldZ);
        if (edge <= PlayerCharacter.UseReach || (PortalRules.IsPortal(def) && edge <= PortalRules.UseReach)) return true;
        bool village = VillageRules.IsDropOff(def) || VillageRules.Trains(def) || MilitaryRules.TrainsTroops(def);
        return StationRules.Distance(b, p.WorldX, p.WorldZ) <= (village ? RemoteView.VillageRange(def) : RemoteView.StorageRange);
    }

    bool MayUseRemotely(Building b) => b != null && _state == State.Playing && _session != null && !_overlay.IsOpen && LocalNoReachLimit
        && b.Construction == null && VillageRules.TeamOf(b) == VillageRules.LocalTeam && !DefenseRules.Wrecked(b);

    /// <summary>
    /// 0.40: the window a building shows from afar – the same one as next to it. Town centre and storehouse: the village
    /// window (tabs Dorf, Arbeit, Lager; "Forschung und Zeitalter" in its header); school, laboratory, academy: research;
    /// barracks, range, stable: troops; every building with storage, workers, crew or residents: the building window;
    /// others: the upgrade window. False = it has nothing to show from afar (crafting stations, machines).
    /// </summary>
    bool OpenRemotely(Building b, BuildingDef def)
    {
        string what;
        if (VillageRules.IsDropOff(def) || VillageRules.Trains(def))
        {
            OpenVillage(b.Id);
            what = "village";
        }
        else if (MilitaryRules.TrainsTroops(def))
        {
            ResearchWindow.Find(_hud)?.Close();
            TroopWindow.OpenFor(_hud, _session, b.Id);
            what = "troops";
        }
        else if (TechRules.IsResearchBuilding(def.Id))
        {
            ResearchWindow.Ensure(_hud, _session).OpenFor(def.Id, b.Id);
            what = "research";
        }
        else if (PortalRules.IsPortal(def)) // travelling needs the hero at the portal (its window closes out of reach)
        {
            if (_world?.Player is not { } p || b.GetFootprint(def).DistanceTo(p.WorldX, p.WorldZ) > PortalRules.UseReach || !PortalUsed(b, def)) return false;
            what = "portal";
        }
        else if (HeroWorkRules.CanWork(def) || def.StorageSlots > 0 || DefenseRules.IsTower(def) || def.Population > 0 || BuildingUseRules.InfoWindow(def)
                 || BuildingUseRules.UseOf(def) == BuildingUse.Power)
        {
            _hud.Crafting.Close();
            _hud.GetNodeOrNull<MachineWindow>("Machine")?.Close();
            OpenWorkBuilding(b.Id);
            what = "storage";
        }
        else if (BuildingUseRules.UseOf(def) == BuildingUse.Waypoint)
        {
            OpenWaypointOfBuilding(b.Id);
            what = "waypoint";
        }
        else if (UpgradeRules.CanUpgrade(def))
        {
            UpgradeWindow.OpenFor(_hud, _session, b.Id).NoReachLimit = () => LocalNoReachLimit;
            what = "upgrade";
        }
        else return false;
        GD.Print($"[perks] remote {what} window {def.Id} #{b.Id}");
        return true;
    }
}
