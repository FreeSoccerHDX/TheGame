using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.34 research perks: tour step "perks", multiplayer step "perks" (MainResearchPerks.cs, GameAuthority.ResearchPerks.cs).
public partial class Main
{
    /// <summary>Grants or takes a tech of the local team (DebugTechCommand) and waits until the mirror shows it; true = done.</summary>
    async Task<bool> SetPerkForTest(string id, bool on)
    {
        _session.Actions.Send(new DebugTechCommand(id, on));
        return await WaitFor(() => !InGame || _session.Tech.Of(VillageRules.LocalTeam).Has(id) == on, 6);
    }

    /// <summary>The far test building: a cheap village building without an age (Werkzeugmacher).</summary>
    static BuildingDef PerkSiteDef => BuildingDatabase.Get("building.toolmaker");

    /// <summary>
    /// Tour step "perks": (1) the techs sit where they belong (Wetterkunde: Labor, age Handwerk; Gedankenlenkung: Dorfzentrum,
    /// last age), their cards; (2) without "Wetterkunde" the clock has no forecast line and its tooltip names the research,
    /// with it "Vorhersage: morgen …"; (3) without "Gedankenlenkung" a building ~40 m away is "Zu weit weg" and the
    /// authority refuses it; with it the build menu allows it, the authority places it, a far town centre opens its village
    /// window on a click (0.40: look-only, with the button "Forschung"; before only the research page), a far upgradable
    /// building the window with its upgrade (which stays open) and the upgrade starts, the far site
    /// is torn down. Shots "perks_no_forecast", "perks_forecast", "perks_lab_card", "perks_tc_card", "perks_remote_research",
    /// "perks_remote_upgrade". Restores the research, the hero's place and the test buildings.
    /// </summary>
    async Task TourResearchPerks(string dir)
    {
        var a = _session?.Actions;
        var p = _world?.Player;
        if (a == null || p == null || _authority == null || _session.Tech == null)
        {
            GD.Print("[auto] perks: no game ok=False");
            return;
        }
        int team = VillageRules.LocalTeam;
        bool lore0 = LocalKnowsForecast, mind0 = LocalNoReachLimit;
        // An earlier step (raids) may have left the hero lying defeated: wait until he stands again at the town centre,
        // else the respawn moves him during the far-placement check below.
        if (_authority.HeroIsDown(NetConst.HostNetId))
        {
            await WaitFor(() => !_authority.HeroIsDown(NetConst.HostNetId), GameAuthority.HeroDownSeconds + 4);
            await Wait(0.5);
        }
        double hx = p.WorldX, hz = p.WorldZ;
        Building site = null, prop = null;
        var research = ResearchWindow.Ensure(_hud, _session);
        try
        {
            research.Close();
            UpgradeWindow.Find(_hud)?.Close();
            VillageWindow.Find(_hud)?.Close();
            _hud.Build.Close();

            // 1) Data: where the techs are researched.
            var lore = TechDatabase.Get(ResearchPerks.WeatherLore);
            var mind = TechDatabase.Get(ResearchPerks.MindControl);
            bool dataOk = lore != null && mind != null && TechRules.BuildingOf(lore.Id) == "building.laboratory" && lore.Age == "age.craft"
                          && TechRules.BuildingOf(mind.Id) == VillageRules.TownCenter && TechDatabase.AgeIndex(mind.Age) == TechDatabase.Ages.Count - 1;
            GD.Print($"[auto] perks: data lore={lore?.Name}@{TechRules.BuildingOf(ResearchPerks.WeatherLore)}/{lore?.Age} mind={mind?.Name}@{TechRules.BuildingOf(ResearchPerks.MindControl)}/{mind?.Age} ok={dataOk}");
            research.OpenFor("building.laboratory");
            research.ShowAge(TechDatabase.AgeIndex("age.craft"));
            await Wait(0.4);
            bool labCard = research.IsOpen && research.Building == "building.laboratory" && research.TabAges().Any(x => x.Id == "age.craft")
                           == (TechDatabase.AgeIndex("age.craft") <= TechRules.AgeIndex(_session.Tech.Of(VillageRules.LocalTeam)) + 1); // 0.44: later ages have no tab
            await Shot(dir, "perks_lab_card");
            research.OpenFor(VillageRules.TownCenter);
            research.ShowAge(TechDatabase.Ages.Count - 1);
            await Wait(0.4);
            await Shot(dir, "perks_tc_card");
            research.Close();
            GD.Print($"[auto] perks: research cards lab tab Handwerk={labCard} ok={labCard}");

            // 2) Wetterkunde: no forecast without it, the forecast with it.
            await SetPerkForTest(ResearchPerks.WeatherLore, false);
            await Wait(0.6);
            bool hidden = !_hud.Clock.ForecastShown && _hud.Clock.ForecastText == "" && _hud.Clock.WeatherTooltip.Contains("Wetterkunde")
                          && _hud.Clock.Text.StartsWith("Tag ");
            await Shot(dir, "perks_no_forecast");
            await SetPerkForTest(ResearchPerks.WeatherLore, true);
            await Wait(0.6);
            bool shown = _hud.Clock.ForecastShown && _hud.Clock.ForecastText.StartsWith("Vorhersage: morgen ") && !_hud.Clock.WeatherTooltip.Contains("Wetterkunde");
            await Shot(dir, "perks_forecast");
            GD.Print($"[auto] perks: forecast without='{_hud.Clock.Text}' hidden={hidden} with='{_hud.Clock.ForecastText}' shown={shown} ok={hidden && shown}");

            // 3) Gedankenlenkung. Stock for the test building first (CheckPlacement checks the cost too).
            await SetPerkForTest(ResearchPerks.MindControl, false);
            var def = PerkSiteDef;
            _authority.VillageDeposit(team, "item.wood", 120);
            _authority.VillageDeposit(team, "item.stone", 30);
            await Wait(0.3);
            (double X, double Z)? spot = null;
            foreach (var (ox, oz) in new[] { (40.0, 10.0), (-40.0, -10.0), (10.0, -45.0), (-10.0, 45.0), (70.0, 0.0), (-70.0, 0.0) })
                if (spot is not { } found || Dist(found.X, found.Z, hx, hz) < BuildRules.Reach + 12) spot = OpenGround(def, hx + ox, hz + oz, 6, 120, noUnits: true);
            if (spot is not { } g || Dist(g.X, g.Z, hx, hz) < BuildRules.Reach + 12)
            {
                GD.Print($"[auto] perks: no far ground ({spot}) ok=False");
                return;
            }
            int sx = (int)Math.Floor(g.X), sz = (int)Math.Floor(g.Z);
            string farBefore = _hud.Build.CheckPlacement(def, sx, sz, 0);
            a.Send(new PlaceBuildingCommand(def.Id, sx, sz, 0));
            await Wait(1.2);
            bool refused = farBefore == BuildRules.TextTooFar && !_session.Buildings.All.Any(b => b.Def == def.Id && b.X == sx && b.Z == sz);
            await SetPerkForTest(ResearchPerks.MindControl, true);
            string farAfter = _hud.Build.CheckPlacement(def, sx, sz, 0);
            a.Send(new PlaceBuildingCommand(def.Id, sx, sz, 0));
            await WaitFor(() => (site = _session.Buildings.All.FirstOrDefault(b => b.Def == def.Id && b.X == sx && b.Z == sz)) != null, 4);
            bool placed = farAfter == null && site != null && Dist(p.WorldX, p.WorldZ, hx, hz) < 2; // the hero did not walk
            GD.Print(Inv($"[auto] perks: far place {Dist(g.X, g.Z, hx, hz):0} m without='{farBefore}' refused={refused} with='{farAfter ?? "-"}' placed={placed} (site {site != null}, hero moved {Dist(p.WorldX, p.WorldZ, hx, hz):0.0} m) ok={refused && placed}"));

            // A far town centre opens its window (0.40) and from there its research page; a far upgradable building the window with its upgrade.
            var tc = _session.Buildings.All.Where(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == team && b.Construction == null)
                .OrderBy(b => b.GetFootprint().DistanceTo(hx, hz)).FirstOrDefault();
            var udef = BuildingDatabase.All.Where(d => UpgradeRules.CanUpgrade(d) && VillageRules.TestVillageBuilding(d) && !TechRules.IsResearchBuilding(d.Id)
                    && d.SizeX <= 3 && d.SizeZ <= 3 && d.Defense == null).OrderBy(d => d.SizeX * d.SizeZ).FirstOrDefault();
            var pspot = udef == null ? null : OpenGround(udef, g.X + 14, g.Z, 6, 80, noUnits: true);
            if (pspot is { } q)
            {
                prop = _authority.Buildings.Add(new Building { Def = udef.Id, X = (int)Math.Floor(q.X), Z = (int)Math.Floor(q.Z), Team = team });
                _authority.VillageDeposit(team, "item.wood", 400);
                _authority.VillageDeposit(team, "item.stone", 200);
                _authority.VillageDeposit(team, "item.planks", 200);
            }
            // The hero stands at least 25 m from both (teleport on open ground, restored below).
            var stand = tc == null ? null : OpenGround(def, tc.GetFootprint().CenterX - 30, tc.GetFootprint().CenterZ - 30, 3, 80, noUnits: false);
            if (stand is { } st) _world.TeleportPlayer(st.X, st.Z);
            await Wait(0.5);
            bool tcFar = tc != null && tc.GetFootprint().DistanceTo(p.WorldX, p.WorldZ) > BuildRules.Reach;
            bool usedTc = tc != null && OpenClickedBuilding(tc);
            await Wait(0.5);
            var village = VillageWindow.Find(_hud);
            usedTc &= village?.IsOpen == true && village.OutOfReach && village.PressResearch();
            await Wait(0.5);
            bool researchOpen = usedTc && research.IsOpen && research.Building == VillageRules.TownCenter && research.BuildingId == tc.Id;
            await Shot(dir, "perks_remote_research");
            research.Close();
            village?.Close();
            bool upgradeOk = false;
            string upgradeText = "no upgradable test building";
            if (prop != null)
            {
                bool far = prop.GetFootprint().DistanceTo(p.WorldX, p.WorldZ) > BuildRules.Reach;
                bool used = OpenClickedBuilding(prop);
                await Wait(1.0); // longer than the window's range check (0.3 s)
                var uw = UpgradeWindow.Find(_hud);
                bool open = used && (uw is { IsOpen: true } && uw.BuildingId == prop.Id
                                     || _hud.Storage.IsOpen && _hud.Storage.BuildingId == prop.Id && _hud.Storage.OutOfReach); // 0.40: storage and work buildings show their own window
                a.Send(new UpgradeBuildingCommand(prop.Id)); // the authority has no reach check for upgrades
                await WaitFor(() => _session.Buildings.Get(prop.Id)?.Upgrade != null, 3);
                bool started = _session.Buildings.Get(prop.Id)?.Upgrade != null;
                await Shot(dir, "perks_remote_upgrade");
                uw?.Close();
                _hud.Storage.Close();
                _hud.Inventory.Close(); // it opened beside the window
                upgradeOk = far && open && started;
                upgradeText = $"{udef.Id} far={far} window={open} started={started}";
            }
            GD.Print($"[auto] perks: remote use tc far={tcFar} research window={researchOpen} upgrade {upgradeText} ok={tcFar && researchOpen && upgradeOk}");

            // Tear the far site down from where the hero stands; then without the perk the far spot is too far again.
            bool removeSent = site != null && _hud.Build.RemoveBuilding(site);
            bool removed = removeSent && await WaitFor(() => _session.Buildings.Get(site.Id) == null, 4);
            await SetPerkForTest(ResearchPerks.MindControl, false);
            await Wait(0.3);
            string farAgain = _hud.Build.CheckPlacement(def, sx, sz, 0);
            GD.Print($"[auto] perks: far tear-down sent={removeSent} removed={removed} without again='{farAgain}' ok={removed && farAgain == BuildRules.TextTooFar}");
            if (removed) site = null;
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] perks failed: {e}");
            GD.Print($"[auto] perks: exception ok=False {e.Message}");
        }
        finally
        {
            research.Close();
            UpgradeWindow.Find(_hud)?.Close();
            if (site != null && _session.Buildings.Get(site.Id) != null) _authority.Handle(NetConst.HostNetId, new RemoveBuildingCommand(site.Id));
            if (prop != null)
            {
                if (prop.Upgrade != null) a.Send(new UpgradeBuildingCommand(prop.Id, true));
                await Wait(0.3);
                _authority.Handle(NetConst.HostNetId, new RemoveBuildingCommand(prop.Id));
                if (_session.Buildings.Get(prop.Id) != null) _session.Buildings.Remove(prop.Id);
            }
            _world.TeleportPlayer(hx, hz);
            await SetPerkForTest(ResearchPerks.WeatherLore, lore0);
            await SetPerkForTest(ResearchPerks.MindControl, mind0);
        }
    }

    // ---------------------------------------------------------------- multiplayer

    /// <summary>
    /// Multiplayer step "perks" (role a): without "Wetterkunde" her clock has no forecast, with it (DebugTechCommand on the
    /// server) it has one; without "Gedankenlenkung" the server refuses a building ~40 m away, with it the server places it and
    /// lets her tear it down from there. Prints "[mp] perks: …"; the server logs "[perks] debug …". Restores the research.
    /// </summary>
    async Task MpResearchPerks()
    {
        var a = _session.Actions;
        var p = _world.Player;
        int team = VillageRules.LocalTeam;
        bool lore0 = LocalKnowsForecast, mind0 = LocalNoReachLimit;
        Building site = null;
        try
        {
            await SetPerkForTest(ResearchPerks.WeatherLore, false);
            if (!InGame) return;
            await Wait(0.8);
            bool hidden = !_hud.Clock.ForecastShown && _hud.Clock.ForecastText == "";
            bool granted = await SetPerkForTest(ResearchPerks.WeatherLore, true);
            if (!InGame) return;
            await Wait(0.8);
            bool shown = granted && _hud.Clock.ForecastShown && _hud.Clock.ForecastText.StartsWith("Vorhersage: morgen ");
            GD.Print($"[mp] perks: forecast team={team} hidden={hidden} with='{_hud.Clock.ForecastText}' ok={hidden && shown}");

            await SetPerkForTest(ResearchPerks.MindControl, false);
            var def = PerkSiteDef;
            a.Send(new DebugGrantCommand("item.wood", 120));
            a.Send(new DebugGrantCommand("item.stone", 30));
            foreach (var c in def.Cost) // 0.36: earlier steps (mines, reserved upgrades) may have used the stock up
                if (_session.Village.Count(team, c.Item) + _session.Inventory.Count(c.Item) < c.Amount + 5) a.Send(new DebugGrantCommand(c.Item, c.Amount + 5));
            await WaitFor(() => !InGame || (_session.Village.Count(team, "item.stone") >= 30 && def.Cost.All(c => _session.Village.Count(team, c.Item) + _session.Inventory.Count(c.Item) >= c.Amount)), 4);
            if (!InGame) return;
            double hx = p.WorldX, hz = p.WorldZ;
            var spot = OpenGround(def, hx + 40, hz + 10, 6, 100, noUnits: true);
            // 0.36: the hero may stand among the cliffs at the mines (iron step): other directions too.
            foreach (var (ox, oz) in new[] { (-40.0, -10.0), (10.0, 40.0), (-10.0, -40.0), (60.0, 60.0), (-60.0, -60.0) })
            {
                if (spot is { } sp0 && Dist(sp0.X, sp0.Z, hx, hz) >= BuildRules.Reach + 12) break;
                spot = OpenGround(def, hx + ox, hz + oz, 6, 100, noUnits: true);
            }
            if ((spot is not { } sp1 || Dist(sp1.X, sp1.Z, hx, hz) < BuildRules.Reach + 12)
                && _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == team) is { } tcb)
            {
                var tf = tcb.GetFootprint(); // the open ground around the own town centre, far from the hero at the mines
                spot = OpenGround(def, tf.CenterX + 20, tf.CenterZ + 20, 6, 100, noUnits: true);
            }
            if (spot is null)
                GD.Print($"[mp] perks-diag: no open ground near ({hx:0}, {hz:0}): '{_hud.Build.CheckPlacement(def, (int)hx + 40, (int)hz + 10, 0, true, 0)}'");
            if (spot is not { } g || Dist(g.X, g.Z, hx, hz) < BuildRules.Reach + 12)
            {
                GD.Print($"[mp] perks: far place no ground ok=False");
                return;
            }
            int sx = (int)Math.Floor(g.X), sz = (int)Math.Floor(g.Z);
            a.Send(new PlaceBuildingCommand(def.Id, sx, sz, 0));
            await Wait(2.0);
            bool refused = !_session.Buildings.All.Any(b => b.Def == def.Id && b.X == sx && b.Z == sz);
            bool mind = await SetPerkForTest(ResearchPerks.MindControl, true);
            if (!InGame) return;
            a.Send(new PlaceBuildingCommand(def.Id, sx, sz, 0));
            await WaitFor(() => !InGame || (site = _session.Buildings.All.FirstOrDefault(b => b.Def == def.Id && b.X == sx && b.Z == sz)) != null, 6);
            if (!InGame) return;
            bool placed = mind && site != null;
            bool removed = false;
            if (site != null)
            {
                a.Send(new RemoveBuildingCommand(site.Id));
                removed = await WaitFor(() => !InGame || _session.Buildings.Get(site.Id) == null, 6);
                if (removed) site = null;
            }
            double far = Dist(g.X, g.Z, p.WorldX, p.WorldZ);
            GD.Print(Inv($"[mp] perks: far build {far:0} m team={team} refused={refused} placed={placed} removed={removed} ok={refused && placed && removed && far > BuildRules.Reach + 8}"));
        }
        finally
        {
            if (InGame)
            {
                if (site != null) a.Send(new RemoveBuildingCommand(site.Id));
                await SetPerkForTest(ResearchPerks.MindControl, mind0);
                await SetPerkForTest(ResearchPerks.WeatherLore, lore0);
                GD.Print($"[mp] perks: restored lore={LocalKnowsForecast} mind={LocalNoReachLimit} ok={LocalKnowsForecast == lore0 && LocalNoReachLimit == mind0}");
            }
        }
    }
}
