using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// Village economy in the game flow (0.11): sets up the authority's village part when a world opens
// (stockpile from the save, start stock and town centre for new worlds, the world's
// hunger/thirst setting, construction sites), binds the resource bar, opens the village window of a
// town centre or storehouse and lets the hero work on a construction site (one HeroBuildCommand per
// VillageRules.HeroCycle while the figure stands next to it).
public partial class Main
{
    long _heroSite;

    /// <summary>Hero work cycles sent so far (tests).</summary>
    public int HeroBuildCycles { get; private set; }

    /// <summary>
    /// Authority side (single player, host, dedicated server): village store, needs setting, which
    /// buildings become construction sites (all; with --shots, --mp-test or --village-sites-only only the
    /// "Dorf" buildings, a test helper so the older checks find working buildings), start stock for a
    /// village without a save file and a town centre near the spawn when the team has none.
    /// </summary>
    void InitVillage(GameAuthority authority, WorldSession session, SaveInfo save, WorldGenerator gen)
    {
        session.Village ??= new VillageStore();
        authority.Village = session.Village;
        session.NeedsEnabled = authority.NeedsEnabled = save.Config.NeedsEnabled;
        bool testSites = _args.Has("shots") || _args.Has("mp-test") || _args.Has("village-sites-only");
        session.NightRest = authority.NightRestEnabled = save.Config.NightRest && !testSites; // 0.44 Feierabend (0.51: until a clan chooses itself, GameAuthority.NightRest44.cs); the test modes keep working at night (night44 turns it on)
        authority.PopulationCapEnabled = !testSites; // 0.45 population limit per age; the test modes keep housing only (popcap45 turns it on)
        authority.PopulationLimit = Gnomeworks.Game.PopulationRules.WorldLimit(save.Config.PopulationLimit);
        authority.OreDeposits = Gnomeworks.Game.DepositRules.Option(save.Config.OreDeposits); // 0.46
        authority.VillageAi.Difficulty = ServerAiDifficulty() ?? Gnomeworks.Game.AiVillageRules.Clamp(save.Config.AiVillages); // 0.47 KI-Dörfer (VillageAi.cs)
        InitCombat(authority, save, testSites); // 0.14 (MainCombat.cs)
        // 0.31: in the test modes the stone defence is built as sites too (the hero builds a wall line, TourWalls.cs).
        authority.ConstructionSites = testSites ? def => VillageRules.TestVillageBuilding(def) || DefenseRules.TierOf(def) >= 1 || def.Id == WayRules.StoneStairs : _ => true; // 0.36: barracks now in "Verteidigung"; 0.38: stone stairs (their site is not walked on, TourWays38.cs)
        int team = VillageRules.DefaultTeam;
        authority.WonderLegacy = save.Config.WonderLegacy; // 0.49 (GameAuthority.Wonder49.cs)
        if (!session.Village.FromFile) authority.SeedPlayerStock(team);
        InitTech(authority, session, testSites); // 0.12 (MainTech.cs)
        InitTerrain(authority, session, gen); // 0.14 ramps (MainTerrain.cs)
        AdoptTerrain(authority, save); // a world of another generator version gets the new ground (MainNewGround.cs)
        InitCaves(authority, session, gen); // 0.16 caves (MainCaves.cs)
        InitFactions(authority, session, gen); // 0.17 NPC factions and settlements (MainFactions.cs)
        InitSeasons(authority, session, save, gen); // 0.19 seasons and weather level 2 (MainSeasons.cs)
        InitDiplomacy(authority, session, save); // 0.19 player factions and diplomacy (MainDiplomacy.cs)
        InitWaypoints(authority, session); // 0.32 map waypoints (MainWaypoints.cs)
        InitClearMarks(authority, session); // 0.39 marked trees and rocks (MainDemolish.cs)
        InitOreMap45(authority, session, gen); // 0.45 ore map: explored chunks, ground of the deposits (MainOreMap45.cs)
        InitBoats(authority, session, gen); // 0.40 boats (MainBoats.cs)
        if (NewGround != null) authority.FloatBoatsOnNewGround();
        InitMilitary(authority); // 0.30 military: server log lines (TourMilitary.cs)
        InitRunes(authority, session, save); // 0.16 runes (MainRunes.cs)
        InitHeroSkills(authority); // 0.16 hero progression (MainHeroSkills.cs)
        InitWorldEvents(authority, session, testSites, save.Config.Events); // 0.17 events (MainWorldEvents.cs); 0.18 world option "Ereignisse"
        // Start level of worker intelligence: the world option; the test modes run a village that works by itself (--worker-level N: another one).
        authority.WorkerStart = int.TryParse(_args.Get("worker-level"), out int workerLevel) ? workerLevel : testSites ? IntelligenceRules.BoardLevel : save.Config.WorkerStart;
        InitIntelligence(authority); // 0.17 worker intelligence (MainIntelligence.cs)
        InitScripts(authority); // 0.18 script mods: only the authority runs them (MainScripts.cs)
        // 0.12 job board: idle workers take jobs by these priorities (the test modes start with all off).
        authority.EnsureJobPriorities(team, testSites ? JobRules.OffPriorities : JobRules.DefaultPriorities);
        var (sx, sz) = gen.FindSpawn();
        var tc = authority.EnsureTownCenter(team, sx, sz);
        if (tc != null) GD.Print($"[village] town centre #{tc.Id} placed at ({tc.X}, {tc.Z}) near the spawn ({sx:0}, {sz:0})");
        GD.Print($"[village] stockpile {VillageText(session.Village, team)}; hunger/thirst {(session.NeedsEnabled ? "on" : "off")}; "
            + $"construction sites {(testSites ? "village buildings only (test)" : "all buildings")}");
        if (_args.Has("debug-commands"))
        {
            LogVillageStates(session.Village, team);
            authority.HeroBlow = text => GD.Print("[combat] blow of " + text);
        }
    }

    /// <summary>
    /// Test servers: every state of the stockpile as "[village] now team=1 …". tools/mp_test.ps1 looks up what a client saw in this
    /// list: workers go on after a client left, so the state a later joiner gets is a later one, but never one the server did not have.
    /// </summary>
    static void LogVillageStates(VillageStore store, int team)
    {
        string last = null;
        void Log(int changed)
        {
            if (changed != team) return;
            string now = VillageText(store, team);
            if (now == last) return;
            last = now;
            GD.Print("[village] now " + now);
        }
        store.Changed += Log;
        Log(team);
    }

    /// <summary>"team=1 item.wood=12 village.food=100 workers=0 cap=5" (logs, tools/mp_test.ps1).</summary>
    static string VillageText(VillageStore store, int team = VillageRules.DefaultTeam)
    {
        if (store == null) return $"team={team} none";
        var items = store.Of(team).Where(kv => kv.Value > 0).OrderBy(kv => kv.Key, System.StringComparer.Ordinal).Select(kv => $"{kv.Key}={kv.Value}");
        var (w, cap) = store.Population(team);
        return $"team={team} {string.Join(" ", items)} workers={w} cap={cap}".Replace("  ", " ");
    }

    /// <summary>A game started (BindGameWindows): resource bar and village window follow the session.</summary>
    void BindVillage()
    {
        _hud.Resources.Bind(_session?.Village);
        var buildings = _session?.Buildings;
        _hud.Resources.CapacityOf = buildings == null ? null : key => TechRules.StorageCapacity(buildings.All, _session?.Tech, VillageRules.LocalTeam, key); // 0.12; 0.15: with the research bonus
        _hud.Resources.Eaters = () =>
        {
            int team = VillageRules.LocalTeam, workers = 0, upkeep = 0;
            if (_session?.Units != null)
                foreach (var u in _session.Units.All)
                    if (u.Team != team) continue;
                    else if (u.Kind == UnitRules.Worker) workers++;
                    else upkeep += MilitaryRules.Get(u.Kind)?.Upkeep ?? 0;
            return (workers, upkeep, SeasonRules.Hunger(_session?.Clock?.Season ?? SeasonRules.Spring));
        };
        VillageWindow.Find(_hud)?.Close();
    }

    /// <summary>The hero reached the building of a right click: build, repair, tear down, drink, work in the field or put his goods into the stock.</summary>
    void HeroAtBuilding(Building building, BuildingDef def)
    {
        var p = _world.Player;
        switch (p.CommandAt(building, p.RepairClick))
        {
            case ClickCommand.Demolish or ClickCommand.Build or ClickCommand.Repair:
                StartHeroBuild(building);
                break;
            case ClickCommand.Drink:
                DrinkAtWell(building); // MainWell.cs
                break;
            case ClickCommand.Work:
                StartHeroWork(building); // MainHeroWork.cs
                break;
            case ClickCommand.Open: // 0.42: town centre and storehouse open their window, nothing goes in by itself
                if (PlayerCharacter.HasWindow(building, def)) OpenBuildingWindow(building, def);
                break;
        }
    }

    /// <summary>Opens the window of a village building; false = another kind of building (Main.OpenBuildingWindow).</summary>
    bool OpenVillageBuilding(Building building, BuildingDef def)
    {
        if (HeroWorkRules.CanWork(def)) // field, mill, mine …: storage, workers, recipe (MainHeroWork.cs)
        {
            OpenWorkBuilding(building.Id);
            return true;
        }
        if (MilitaryRules.TrainsTroops(def)) // 0.30 military: Kaserne and Schießstand open the troop window (the Kaserne's research via its button)
        {
            CloseItemWindows(); // 0.54: it would lie over them
            ResearchWindow.Find(_hud)?.Close();
            TroopWindow.OpenFor(_hud, _session, building.Id);
            return true;
        }
        if (BuildingUseRules.UseOf(def) == BuildingUse.Research) // 0.13: the school opens the research window; 0.15: the page of this building
        {
            CloseItemWindows(); // 0.54
            var w = ResearchWindow.Ensure(_hud, _session);
            if (!w.IsOpen || w.Building != def.Id || w.BuildingId != building.Id) w.OpenFor(def.Id, building.Id); // 0.31: this building's research only
            return true;
        }
        if (!VillageRules.IsDropOff(def) && !VillageRules.Trains(def)) return false;
        OpenVillage(building.Id);
        return true;
    }

    void OpenVillage(long buildingId, bool look = false)
    {
        _hud.Storage.Close();
        _hud.Crafting.Close();
        _hud.GetNodeOrNull<MachineWindow>("Machine")?.Close();
        StationWindow.Find(_hud)?.Close();
        VillageWindow.OpenFor(_hud, _session, buildingId, look);
    }

    void StartHeroBuild(Building site)
    {
        _heroSite = site.Id;
        _heroSiteWasSite = site.Construction != null; // 0.31: only a finished site leads on along a wall line (MainWalls.cs)
        // 0.13: the figure hammers (PlayerBuilding.cs); every hit of the swing sends one HeroBuildCommand.
        var p = _world?.Player;
        if (p == null) return;
        HookBuildStrike(p);
        p.BeginBuildWork(site);
    }

    void StopHeroBuild()
    {
        if (_heroSite == 0) return;
        _heroSite = 0;
        _hud.Interaction.HideWork();
        _world?.Player?.EndBuildWork();
    }

    /// <summary>Every frame while playing: the hero works on the chosen site until it is finished or the figure leaves.</summary>
    void TickVillage(double delta)
    {
        TickAutoBuild(); // 0.13: walk to the next own new site and start (MainConstruction.cs)
        TickHeroAutoBuild(delta); // 0.36: an idle hero builds sites close by (MainHeroAutoBuild.cs)
        HookHeroWork(); // 0.13: the hero's work at a field, mill ... (MainHeroWork.cs)
        if (_heroSite == 0) return;
        var p = _world?.Player;
        var b = _session?.Buildings.Get(_heroSite);
        if (p == null || b == null || !DemolishRules.HeroHammers(b) || _state != State.Playing || _session.Actions == null) // 0.34: tear-down too
        {
            // Finished (the "finished" sound plays at the site, BuildingViewSiteBars.cs): on to the next own site.
            bool done = b != null ? !DemolishRules.HeroHammers(b) : _autoSeries == DemolishSeries; // 0.39: torn down: on to the next one of the list (MainDemolish.cs)
            StopHeroBuild();
            if (!done) CancelAutoBuild();
            else if (_heroSiteWasSite && b != null) ContinueWallLine(b); // 0.31: on to the next own site of the wall line (MainWalls.cs)
            return;
        }
        // Walking away (a new target, WASD), gathering or swimming ends the work (PlayerBuilding.cs), and the
        // queue of own new sites with it.
        if (!p.IsBuilding || p.BuildSiteId != b.Id)
        {
            StopHeroBuild();
            CancelAutoBuild();
        }
        // 0.13: the progress shows on the bar above the site (BuildingViewSiteBars.cs), not in the HUD.
    }
}
