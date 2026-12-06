using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;

namespace ModularSandbox;

// 0.34 research perks in the game flow (src/Game/ResearchPerks.cs, GameAuthority.ResearchPerks.cs):
// - "Wetterkunde": the clock shows tomorrow's forecast only when the local team researched it.
// - "Gedankenlenkung": the build menu places and tears down without the hero's reach; a click on a far own research
//   building opens its research page at once, on a far upgradable building its upgrade window (no walk there).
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
        if (_world?.Player != null) { _world.Player.RemoteUse = RemoteUseBuilding; _world.Player.NoReachLimit = () => LocalNoReachLimit; }
    }

    /// <summary>
    /// "Gedankenlenkung": a click on an own finished building beyond the build reach opens its research page (research
    /// buildings) or its upgrade window (upgradable buildings) without walking there; true = handled.
    /// </summary>
    bool RemoteUseBuilding(Building b)
    {
        if (b == null || _state != State.Playing || _session == null || _overlay.IsOpen || !LocalNoReachLimit) return false;
        var p = _world?.Player;
        var def = BuildingDatabase.Get(b.Def);
        if (p == null || def == null || b.Construction != null || VillageRules.TeamOf(b) != VillageRules.LocalTeam) return false;
        if (b.GetFootprint(def).DistanceTo(p.WorldX, p.WorldZ) <= BuildRules.Reach) return false; // near: used as always
        if (TechRules.IsResearchBuilding(def.Id))
        {
            var w = ResearchWindow.Ensure(_hud, _session);
            w.OpenFor(def.Id, b.Id);
            GD.Print($"[perks] remote research window {def.Id} #{b.Id}");
            return true;
        }
        if (UpgradeRules.CanUpgrade(def))
        {
            var w = UpgradeWindow.OpenFor(_hud, _session, b.Id);
            w.NoReachLimit = () => LocalNoReachLimit;
            GD.Print($"[perks] remote upgrade window {def.Id} #{b.Id}");
            return true;
        }
        return false;
    }
}
