using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;

namespace ModularSandbox;

// 0.34 research perks in the game flow (src/Game/ResearchPerks.cs, GameAuthority.ResearchPerks.cs):
// - "Wetterkunde": the clock shows tomorrow's forecast only when the local team researched it.
// - "Gedankenlenkung": the build menu places and tears down without the hero's reach; a click on a far own building
//   opens its window at once (no walk there). 0.40: the building's own window (town centre: Dorf, Arbeit, Lager; before:
//   only research), look-only for taking out, putting in and training (RemoteView), and also in the free camera (Z),
//   where the click did nothing since 0.34 (PlayerCharacter returned before the building was picked).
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
        if (_world?.Player != null) { _world.Player.RemoteUse = RemoteUseBuilding; _world.Player.NoReachLimit = () => LocalNoReachLimit; _world.Player.FreeCameraUse = FreeCameraUseBuilding; }
        CraftSources.LocalTech = () => _session?.Tech?.Of(VillageRules.LocalTeam); // 0.40 "Hergestellt in: …"
        RemoteView.NoReachLimit = () => LocalNoReachLimit; // 0.40: building windows stay open from afar
    }

    /// <summary>
    /// "Gedankenlenkung": a click on an own finished building beyond the build reach opens its window without walking
    /// there; true = handled.
    /// </summary>
    bool RemoteUseBuilding(Building b)
    {
        var p = _world?.Player;
        var def = BuildingDatabase.Get(b?.Def);
        if (p == null || def == null || !MayUseRemotely(b)) return false;
        if (b.GetFootprint(def).DistanceTo(p.WorldX, p.WorldZ) <= BuildRules.Reach) return false; // near: used as always
        return OpenRemotely(b, def);
    }

    bool MayUseRemotely(Building b) => b != null && _state == State.Playing && _session != null && !_overlay.IsOpen && LocalNoReachLimit
        && b.Construction == null && VillageRules.TeamOf(b) == VillageRules.LocalTeam && !DefenseRules.Wrecked(b);

    /// <summary>0.40: texts of the free camera for buildings that open no window from there.</summary>
    public const string TextFreeNeedsPerk = "Freie Kamera: Gebäude öffnest du erst mit der Forschung „Gedankenlenkung“ (Dorfzentrum) – oder klicke zuerst deinen Helden an";
    public const string TextFreeNeedsHero = "Dafür muss dein Held hingehen – klicke ihn zuerst an";

    /// <summary>
    /// 0.40: left click on a building in the free camera while the hero is not selected: with "Gedankenlenkung" its window
    /// opens at any distance and the hero stays where he is; what needs the hero (sites, crafting stations, machines,
    /// foreign buildings) says so. True = a building was clicked (handled).
    /// </summary>
    bool FreeCameraUseBuilding(Building b)
    {
        if (b == null || _state != State.Playing || _session == null || _overlay.IsOpen) return false;
        var def = BuildingDatabase.Get(b.Def);
        if (def == null || !World.PlayerCharacter.CanUse(b)) return false; // walls, paths: nothing to open
        if (VillageRules.TeamOf(b) != VillageRules.LocalTeam) return false;
        if (!LocalNoReachLimit) _hud.Feed.Message(TextFreeNeedsPerk);
        else if (!MayUseRemotely(b) || !OpenRemotely(b, def)) _hud.Feed.Message(TextFreeNeedsHero);
        return true;
    }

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
