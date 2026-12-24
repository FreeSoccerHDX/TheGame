using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.16 (agent A): automated checks of power poles with a fixed range and the first industry (rules in
// src/Net/GameAuthority.Power.cs and GameAuthority.Industry.cs): single-player tour step "industry" and the
// multiplayer step (key and group "industry").
public partial class Main
{
    /// <summary>
    /// Single-player tour step (--shots, key "industry"; list workers,village before it). On open ground: a sawmill
    /// and a steam engine through the build menu; the pole's build preview shows its 8 m range circle and the lines to
    /// both ("industry_preview"); the pole is placed; workers stoke and saw: the steam engine runs (smoke,
    /// "industry_engine"), the sawmill gets full power and saws twice as fast; the pole's window shows the network
    /// line, the range circle and the connection lines ("industry_pole_window"); the sawmill's window says ×2
    /// ("industry_sawmill_window"). Prints "[auto] industry: … ok=…".
    /// </summary>
    async Task TourIndustry(string dir)
    {
        var p = _world?.Player;
        if (p == null || _session?.Village == null || _authority == null)
        {
            GD.Print("[auto] industry: setup ok=False (no player, village or authority)");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        var menu = _hud.Build;
        var rig = _world.Rig;
        var sawDef = BuildingDatabase.Get(SawmillRules.Sawmill);
        var steamDef = BuildingDatabase.Get(PowerRules.SteamEngine);
        var poleDef = BuildingDatabase.Get(PowerRules.Pole);
        int sawn = 0;
        void OnSawn(Building b, int n) => sawn += n;
        _authority.PlanksSawn += OnSawn;
        try
        {
            _authority.VillageDeposit(team, "item.wood", 200);
            _authority.VillageDeposit(team, "item.stone", 120);
            _authority.VillageDeposit(team, "item.planks", 40);
            _authority.VillageDeposit(team, "item.gear", 20); // 0.46: the steam engine costs gears
            _authority.InventoryOf(NetConst.HostNetId)?.Add("item.sticks", 6); // the pole costs sticks (paid by the hero)
            async Task<Building> Place(BuildingDef def, int x, int z)
            {
                var f = Footprint.Of(def, x, z, 0);
                _world.TeleportPlayer(f.X0 - 1.5, f.Z0 - 2.0);
                await Frames(2);
                menu.Open();
                menu.Select(def.Id);
                await Frames(2);
                string problem = menu.PlaceAt(x, z);
                await Frames(3);
                menu.Close();
                var b = _session.Buildings.All.FirstOrDefault(o => o.Def == def.Id && o.X == x && o.Z == z);
                if (b == null) GD.Print($"[auto] industry: {def.Id} not placed at {x},{z}: {problem}");
                if (b != null && b.Construction != null) _authority.AddBuildWork(b.Id, 1000);
                return b;
            }
            Vector2 ScreenAt(double x, double z) =>
                rig.Camera.UnprojectPosition(new Vector3((float)(x - _world.OriginX), _world.Generator.Height(x, z), (float)(z - _world.OriginZ)));

            // 1) Sawmill and steam engine 10 m apart on open ground (too far for each other, both within a pole's reach).
            // Near the town centre: carriers bring the logs from a drop-off within JobRules.MaxCarryDistance. In the full
            // tour earlier steps leave the hero far away (more than 1 km), where no worker would ever bring a log.
            var tc = _session.Buildings.All.Where(b => b.Def == VillageRules.TownCenter && b.Construction == null && VillageRules.TeamOf(b) == team)
                .OrderBy(b => (b.X - p.WorldX) * (b.X - p.WorldX) + (b.Z - p.WorldZ) * (b.Z - p.WorldZ)).FirstOrDefault();
            var tcf = tc?.GetFootprint();
            var open = (tcf is { } cf ? OpenGround(sawDef, cf.CenterX - 20, cf.CenterZ + 16, 9, 60, noUnits: true) : null)
                       ?? OpenGround(sawDef, p.WorldX - 20, p.WorldZ + 16, 9, 160, noUnits: true);
            if (open is not { } o)
            {
                GD.Print("[auto] industry: no open ground ok=False");
                return;
            }
            int ox = (int)Math.Floor(o.X), oz = (int)Math.Floor(o.Z);
            var saw = await Place(sawDef, ox - 6, oz - 1);
            var engine = await Place(steamDef, ox + 4, oz - 1);
            if (saw == null || engine == null)
            {
                GD.Print($"[auto] industry: placing failed sawmill={saw != null} engine={engine != null} ok=False");
                return;
            }
            // 2) The pole's build preview between them: range circle and lines to both.
            int px = ox - 1, pz = oz;
            _world.TeleportPlayer(px + 0.5, pz - 6.5);
            rig.RotateTo(Mathf.Pi);
            rig.ZoomTo(16f, 55f);
            rig.SnapToTarget();
            await Wait(0.6);
            menu.Open();
            menu.Select(poleDef.Id);
            await Frames(2);
            menu.PointerOverride = ScreenAt(px + 0.5, pz + 0.5);
            await Frames(5);
            var power = GetTree().Root.FindChild("Power", true, false) as PowerView;
            // 0.33: under load (full tour) the preview may need a few more frames for its lines.
            await WaitFor(() => AreaOverlay.Current?.PreviewShown == true && (power?.HighlightCount ?? 0) >= 2, 10); // 0.34: 10 s for parallel test shards
            bool circle = AreaOverlay.Current?.PreviewShown == true;
            int previewLines = power?.HighlightCount ?? -1;
            await Shot(dir, "industry_preview");
            menu.PointerOverride = null;
            menu.Close();
            var pole = await Place(poleDef, px, pz);
            GD.Print($"[auto] industry: pole preview circle {circle}, {previewLines} preview lines (sawmill + engine), pole #{pole?.Id} placed ok={circle && previewLines >= 2 && pole != null}");
            if (pole == null) return;

            // 3) Workers: a stoker and two sawyers; carriers bring logs.
            var sf = saw.GetFootprint();
            for (int i = 0; i < 6; i++) _authority.SpawnWorker(team, sf.X0 + i, sf.Z0 - 2.0);
            _authority.SetJobPriorities(team, new Dictionary<string, int>
            {
                ["wood"] = JobRules.MaxPriority, ["stone"] = 0, ["food"] = 0, ["build"] = 0, ["transport"] = JobRules.MaxPriority, ["craft"] = JobRules.MaxPriority,
            });
            await WaitUntil(() => engine.Power > 0.5f && saw.Food?.Working == true && saw.Power > 0.99f, 60);
            double speed = _authority.PowerSpeed(saw);
            var (supply, demand) = _authority.PowerNetwork(saw);
            int sawn0 = sawn;
            double t0 = _session.Changes.Now;
            var en = _world.Buildings.NodeOf(engine.Id);
            var ef = engine.GetFootprint();
            _world.TeleportPlayer(ef.X1 + 2.5, ef.Z0 - 3.0);
            rig.RotateTo(Mathf.Pi + 0.5f);
            rig.ZoomTo(14f, 42f);
            rig.SnapToTarget();
            await Wait(1.2);
            bool smoke = SteamModels.Running(en);
            await Shot(dir, "industry_engine");
            await WaitUntil(() =>
            {
                demand = Math.Max(demand, _authority.PowerNetwork(saw).Demand); // the sawmill draws while it saws
                return sawn - sawn0 >= 12 && demand > 0;
            }, 30);
            double secs = Math.Max(0.1, _session.Changes.Now - t0);
            int sawyers = Math.Max(1, _authority.WorkersAt(saw.Id));
            double basePerSec = sawyers * SawmillRules.PlanksPerUnit / SawmillRules.SawSeconds;
            double rate = (sawn - sawn0) / secs;
            bool ok3 = engine.Power > 0.5f && smoke && Math.Abs(speed - 2.0) < 0.01 && Math.Abs(supply - steamDef.PowerOutput) < 0.01 && demand > 0 && sawn - sawn0 >= 12;
            GD.Print(Inv($"[auto] industry: engine #{engine.Id} power={engine.Power:0.00} smoke={smoke} stoker={_authority.WorkersAt(engine.Id)}, net {supply:0}/{demand:0} kW, sawmill #{saw.Id} power={saw.Power:0.00} speed x{speed:0.0}, sawn {sawn - sawn0} planks in {secs:0.0} s by {sawyers} sawyers ({rate:0.00}/s, base {basePerSec:0.00}/s) ok={ok3}"));

            // 4) The pole's window: network line, range circle, connection lines.
            var pf = pole.GetFootprint();
            _world.TeleportPlayer(pf.CenterX, pf.Z0 - 1.5);
            rig.RotateTo(Mathf.Pi);
            rig.ZoomTo(16f, 55f);
            rig.SnapToTarget();
            await Frames(2);
            UseBuildingNow(pole);
            await Wait(0.6);
            var section = PowerSection.Last;
            string net = section?.BuildingId == pole.Id ? section.NetText : "";
            string poleDetail = section?.BuildingId == pole.Id ? section.DetailText : "";
            bool selRing = AreaOverlay.Current?.SelectedShown == true && Math.Abs(AreaOverlay.Current.SelectedRadius - PowerRules.PoleRange) < 0.01;
            int selLines = power?.HighlightCount ?? -1;
            await Shot(dir, "industry_pole_window");
            bool ok4 = _hud.Storage.IsOpen && net.Contains($"Erzeugung {steamDef.PowerOutput:0} kW") && net.Contains("Verbrauch") && selRing && selLines >= 2 && poleDetail.Contains("Verbunden mit 2");
            GD.Print($"[auto] industry: pole window open={_hud.Storage.IsOpen} '{net}' '{poleDetail}' range circle {selRing}, {selLines} connection lines ok={ok4}");
            _hud.Storage.Close();

            // 5) The sawmill's window: ×2.
            _world.TeleportPlayer(sf.CenterX, sf.Z0 - 1.5);
            await Frames(2);
            UseBuildingNow(saw);
            await Wait(0.6);
            section = PowerSection.Last;
            string sawText = section?.BuildingId == saw.Id ? section.DetailText : "";
            await Shot(dir, "industry_sawmill_window");
            bool ok5 = sawText.Contains("×2,0");
            GD.Print($"[auto] industry: sawmill window '{(section?.BuildingId == saw.Id ? section.NetText : "")}' '{sawText}' ok={ok5}");
            _hud.Storage.Close();
            CloseWindows49();

            // 5b) 0.33: the steam engine's upgrade raises its output (50 → 70 → 90 kW), not the stokers.
            {
                _world.TeleportPlayer(ef.CenterX, ef.Z0 - 1.5);
                await Frames(2);
                UseBuildingNow(engine);
                await Wait(0.6);
                string offer = _hud.Storage.Upgrade.EffectsText;
                await Shot(dir, "industry_engine_upgrade");
                _hud.Storage.Close();
                CloseWindows49();
                for (int level = 2; level <= 3; level++)
                {
                    foreach (var c in UpgradeRules.Cost(steamDef, level)) _authority.VillageDeposit(team, c.Item, c.Amount);
                    _authority.StartUpgrade(0, engine.Id);
                    _authority.AddUpgradeWorkSupplied(engine, 1000);
                    await Frames(3);
                }
                await WaitUntil(() => engine.Power > 0.5f && _authority.PowerNetwork(saw).Supply > 89, 20);
                double up = _authority.PowerNetwork(saw).Supply;
                int slots = UpgradeRules.WorkerSlots(engine, steamDef);
                bool ok5b = offer.Contains("Leistung: 50 → 70 kW") && UpgradeRules.Level(engine) == 3 && Math.Abs(up - 90) < 0.01 && slots == 1;
                GD.Print(Inv($"[auto] industry: steam engine upgrade offer '{offer.Split('\n')[0]}', level {UpgradeRules.Level(engine)}, net supply {up:0} kW, stokers {slots} ok={ok5b}"));
            }

            // 6) Without the pole the sawmill keeps working at base speed.
            _world.TeleportPlayer(pf.CenterX, pf.Z0 - 1.5);
            await Wait(0.4);
            _session.Actions.Send(new RemoveBuildingCommand(pole.Id)); // tear the pole down like the player does
            await WaitUntil(() => _session.Buildings.Get(pole.Id) == null, 5);
            await Wait(0.6);
            double unpowered = _authority.PowerSpeed(saw);
            GD.Print(Inv($"[auto] industry: pole removed: sawmill power={saw.Power:0.00} speed x{unpowered:0.0}, engine alone power={engine.Power:0.00} ok={unpowered == 1.0 && saw.Power < 0.01f}"));
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] industry failed: {e}");
            GD.Print($"[auto] industry: exception ok=False {e.Message}");
        }
        finally
        {
            _authority.PlanksSawn -= OnSawn;
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            menu.PointerOverride = null;
        }
    }

    // ---------------------------------------------------------------- multiplayer

    readonly Dictionary<long, string> _mpIndustrySeen = new();

    /// <summary>Logs the power of steam engines and powered industry as this process sees them: "[mp] industry= / industry~ #id def power=X".</summary>
    void MpWatchIndustry()
    {
        if (!MpRuns("industry")) return;
        void OnBuilding(Building b, char mark)
        {
            var def = BuildingDatabase.Get(b?.Def);
            if (def == null || (def.Id != PowerRules.SteamEngine && def.Id != PowerRules.Pole && !PowerRules.IsIndustry(def))) return;
            string line = Inv($"#{b.Id} {b.Def} power={b.Power:0.00}");
            if (_mpIndustrySeen.TryGetValue(b.Id, out var last) && last == line) return;
            _mpIndustrySeen[b.Id] = line;
            GD.Print($"[mp] industry{mark} {line}");
        }
        foreach (var b in _session.Buildings.All) OnBuilding(b, '=');
        _session.Buildings.Added += b => OnBuilding(b, '~');
        _session.Buildings.Changed += b => OnBuilding(b, '~');
    }

    /// <summary>
    /// Multiplayer test step (roles "a" and "walk", key "industry"): wood, planks and stone into the stockpile (debug),
    /// a sawmill, a steam engine and a pole between them through the build menu, three more workers, wood and transport
    /// on "Hoch"; waits until the mirror shows the engine running and the sawmill at full power, and checks the network
    /// line computed from the mirror. Prints "[mp] industry: … ok=…".
    /// </summary>
    async Task MpIndustry()
    {
        var p = _world.Player;
        var store = _session.Village;
        const int team = VillageRules.DefaultTeam;
        var sawDef = BuildingDatabase.Get(SawmillRules.Sawmill);
        var steamDef = BuildingDatabase.Get(PowerRules.SteamEngine);
        var poleDef = BuildingDatabase.Get(PowerRules.Pole);
        string result = "nothing placed";
        bool ok = false;
        var menu = _hud.Build;
        try
        {
            var defs = new[] { sawDef, steamDef, poleDef };
            int Need(string item) => defs.SelectMany(d => d.Cost).Where(c => c.Item == item).Sum(c => c.Amount);
            _session.Actions.Send(new DebugHeroItemsCommand("item.sticks", Need("item.sticks") + 2)); // the pole costs sticks
            foreach (var item in defs.SelectMany(d => d.Cost).Select(c => c.Item).Where(i => i != "item.sticks").Distinct())
                _session.Actions.Send(new DebugGrantCommand(item, Need(item) + (item == "item.wood" ? 40 : 5)));
            await WaitFor(() => !InGame || (defs.SelectMany(d => d.Cost).Where(c => c.Item != "item.sticks").All(c => store.Count(team, c.Item) >= Need(c.Item))
                && _session.Inventory.Count("item.sticks") >= Need("item.sticks")), 5);
            if (!InGame) return;
            // Find a sawmill spot with an engine 10 m east and a pole between them that reaches both.
            int bx = (int)Math.Floor(p.WorldX), bz = (int)Math.Floor(p.WorldZ);
            (int X, int Z)? sawSpot = null, engSpot = null, poleSpot = null;
            void Search()
            {
                // Sawmill spots by distance; the engine 8 m beside it; a pole near the middle that reaches both (all in reach).
                var sawCells = new List<(int X, int Z)>();
                for (int dz = -9; dz <= 9; dz++)
                for (int dx = -9; dx <= 9; dx++) sawCells.Add((bx + dx, bz + dz));
                sawCells.Sort((c1, c2) => ((c1.X - bx) * (c1.X - bx) + (c1.Z - bz) * (c1.Z - bz)).CompareTo((c2.X - bx) * (c2.X - bx) + (c2.Z - bz) * (c2.Z - bz)));
                foreach (var (sx, sz) in sawCells)
                {
                    // 0.37: not right next to the hero (the 5×5 sawmill's nearest spot touched him; the server, with his position a
                    // moment older, then found him inside the footprint: "Hier ist kein Platz").
                    bool ClearOfHero(BuildingDef d, int x, int z) => Footprint.Of(d, x, z, 0).DistanceTo(p.WorldX, p.WorldZ) >= 1.5;
                    if (!ClearOfHero(sawDef, sx, sz) || menu.CheckPlacement(sawDef, sx, sz, 0) != null) continue;
                    foreach (var (ex, ez) in new[] { (sx + 8, sz), (sx - 8, sz), (sx, sz + 7) })
                    {
                        if (!ClearOfHero(steamDef, ex, ez) || menu.CheckPlacement(steamDef, ex, ez, 0) != null) continue;
                        var saw0 = new Building { Id = 1, Def = sawDef.Id, X = sx, Z = sz };
                        var eng0 = new Building { Id = 2, Def = steamDef.Id, X = ex, Z = ez };
                        int mx = (sx + 1 + ex + 1) / 2, mz = (sz + 1 + ez + 1) / 2;
                        for (int qz = mz - 2; qz <= mz + 2 && poleSpot == null; qz++)
                        for (int qx = mx - 2; qx <= mx + 2 && poleSpot == null; qx++)
                        {
                            var pole0 = new Building { Id = 3, Def = poleDef.Id, X = qx, Z = qz };
                            if (saw0.GetFootprint(sawDef).Contains(qx + 0.5, qz + 0.5) || eng0.GetFootprint(steamDef).Contains(qx + 0.5, qz + 0.5)) continue;
                            if (PowerRules.Networks(new[] { saw0, eng0, pole0 }).Count != 1 || menu.CheckPlacement(poleDef, qx, qz, 0) != null) continue;
                            poleSpot = (qx, qz);
                        }
                        if (poleSpot == null) continue;
                        sawSpot = (sx, sz);
                        engSpot = (ex, ez);
                        break;
                    }
                    if (sawSpot != null) break;
                }
            }
            Search();
            // 0.49 (r46a): the steps before leave the ground around the hero crowded: he goes to open ground first.
            if (sawSpot == null && OpenGround(sawDef, p.WorldX, p.WorldZ, 9, 160, noUnits: true) is { } open)
            {
                p.WalkTo(open.X, open.Z);
                await WaitFor(() => !InGame || !p.HasTarget, 90);
                if (!InGame) return;
                (bx, bz) = ((int)Math.Floor(p.WorldX), (int)Math.Floor(p.WorldZ));
                Search();
            }
            if (sawSpot is not { } ss || engSpot is not { } es || poleSpot is not { } ps)
            {
                result = $"no free spot near ({bx}, {bz})";
                return;
            }
            async Task<Building> Put(BuildingDef def, (int X, int Z) at)
            {
                menu.Open();
                menu.Select(def.Id);
                menu.SetRotation(0); // 0.49: as the spot was checked; a cliff mine of an earlier step leaves its turn set
                await Frames(2);
                string problem = menu.PlaceAt(at.X, at.Z);
                Building Found() => _session.Buildings.All.FirstOrDefault(b => b.Def == def.Id && b.X == at.X && b.Z == at.Z);
                await WaitFor(() => !InGame || Found() != null, 5);
                menu.Close();
                if (Found() == null) GD.Print($"[mp] industry: {def.Id} not placed at {at.X},{at.Z}: {problem}");
                return Found();
            }
            var saw = await Put(sawDef, ss);
            var engine = await Put(steamDef, es);
            if (saw != null && engine != null && menu.CheckPlacement(poleDef, ps.X, ps.Z, 0) != null) // e.g. in front of a door: another cell that reaches both
                for (int qz = ps.Z - 3; qz <= ps.Z + 3; qz++)
                for (int qx = ps.X - 3; qx <= ps.X + 3; qx++)
                    if (menu.CheckPlacement(poleDef, qx, qz, 0) == null && PowerRules.Networks(new[] { saw, engine, new Building { Id = -1, Def = poleDef.Id, X = qx, Z = qz } }).Count == 1)
                    {
                        ps = (qx, qz);
                        qz = int.MaxValue - 1;
                        break;
                    }
            var pole = await Put(poleDef, ps);
            if (saw == null || engine == null || pole == null)
            {
                result = $"placing failed sawmill={saw != null} engine={engine != null} pole={pole != null}";
                return;
            }
            var sf = saw.GetFootprint();
            await MpStoreNear(saw); // 0.49: 150 m from the village (after terrain35) nobody carried the logs
            if (!InGame) return;
            // 0.49 (r46e): the sawmill of the step "upgrades" took two of the four workers and the engine 30 of the 40 logs: this
            // sawmill stood still. Hands for the other workshops too, and the store does not run out of wood meanwhile.
            int others = _session.Buildings.All.Where(b => b.Id != saw.Id && b.Id != engine.Id && b.Construction == null && VillageRules.TeamOf(b) == team && BuildingDatabase.Get(b.Def) is { } d && JobRules.CategoryOf(d) == JobCategory.Craft)
                .Sum(b => UpgradeRules.WorkerSlots(b, BuildingDatabase.Get(b.Def)));
            _session.Actions.Send(new DebugSpawnWorkersCommand(4 + Math.Min(8, others), sf.CenterX, sf.Z0 - 2.5));
            double nextWood = 0;
            void KeepWood()
            {
                if (TestClock < nextWood || store.Count(team, "item.wood") >= 60) return;
                nextWood = TestClock + 5;
                _session.Actions.Send(new DebugGrantCommand("item.wood", 40));
            }
            // 0.37: wood one below transport (it also staffs the sawmill, so not 0): on "Hoch" for both every free worker went
            // felling and no one carried the logs from the stockpile to the engine and the sawmill.
            _session.Actions.Send(new JobPriorityCommand("wood", JobRules.MaxPriority - 1));
            _session.Actions.Send(new JobPriorityCommand("transport", JobRules.MaxPriority));
            _session.Actions.Send(new JobPriorityCommand("craft", JobRules.MaxPriority - 1)); // 0.43: sawmill and engine are "Handwerk"
            Building M(long id) => _session.Buildings.Get(id);
            // 0.46: the generator of the step "generator" may still burn its log in the same network: its power counts too.
            float Others() => (PowerInfo.Graph(_session.Buildings.All).NetworkIds(saw.Id) ?? Array.Empty<long>()).Where(id => id != engine.Id)
                .Select(M).Where(b => b?.Power > 0.01f && BuildingDatabase.Get(b.Def)?.PowerOutput > 0).Sum(b => GeneratorRules.Output(b, BuildingDatabase.Get(b.Def)));
            bool running = await WaitFor(() =>
            {
                if (!InGame) return true;
                KeepWood();
                return M(engine.Id)?.Power > 0.5f && M(saw.Id)?.Power > 0.99f && M(saw.Id)?.Food?.Working == true;
            }, 180); // 0.34: 180 s (workers bring the logs; slower under parallel test load)
            if (!InGame) return;
            string net = PowerInfo.NetworkLine(M(saw.Id), _session.Buildings.All);
            ok = running && M(engine.Id)?.Power > 0.5f && M(saw.Id)?.Power > 0.99f && net.Contains($"Erzeugung {steamDef.PowerOutput + Others():0} kW");
            if (!ok) // diagnostics: what the workers do (mirror)
                foreach (var u in _session.Units.All.Where(u => u.Team == team))
                    GD.Print(Inv($"[mp] industry-unit #{u.Id} at ({u.X:0.0}, {u.Z:0.0}) order={u.Order} act={u.Activity} target={u.Target} home={u.Home} auto={u.Auto} carry={u.Carry}x{u.CarryCount}"));
            result = Inv($"engine #{engine.Id} power={M(engine.Id)?.Power ?? -1:0.00} sawmill #{saw.Id} power={M(saw.Id)?.Power ?? -1:0.00} working={M(saw.Id)?.Food?.Working == true} pole #{pole.Id} net='{net}'");
            // 0.33: the upgraded engine (level 2) delivers 70 kW on the mirror too (UpgradeBuildingCommand + debug work).
            foreach (var c in UpgradeRules.Cost(steamDef, 2)) _session.Actions.Send(new DebugGrantCommand(c.Item, c.Amount));
            await Wait(0.5);
            _session.Actions.Send(new UpgradeBuildingCommand(engine.Id));
            await WaitFor(() => !InGame || M(engine.Id)?.Upgrade != null || UpgradeRules.Level(M(engine.Id)) >= 2, 5);
            _session.Actions.Send(new DebugUpgradeCommand(engine.Id, 1000));
            string upNet = "";
            bool upgraded = await WaitFor(() =>
            {
                if (!InGame) return true;
                upNet = PowerInfo.NetworkLine(M(saw.Id), _session.Buildings.All);
                return UpgradeRules.Level(M(engine.Id)) == 2 && upNet.Contains($"Erzeugung {GeneratorRules.Output(M(engine.Id), steamDef) + Others():0} kW") && GeneratorRules.Output(M(engine.Id), steamDef) > 69;
            }, 15);
            if (!InGame) return;
            ok &= upgraded;
            result += $" | upgraded level {UpgradeRules.Level(M(engine.Id))} net='{upNet}' steamup {upgraded}";
        }
        finally
        {
            menu.PointerOverride = null;
            if (InGame)
            {
                GD.Print($"[mp] industry: {result} ok={ok}");
                // Back to the normal priorities: on "Hoch" the carriers keep feeding every sawmill and the engine, the
                // stockpile turns into planks and the woodcutters fell the trees later steps planted (full run).
                _session.Actions.Send(new JobPriorityCommand("wood", 0));
                _session.Actions.Send(new JobPriorityCommand("transport", 0));
                _session.Actions.Send(new JobPriorityCommand("craft", 0));
                await Wait(1.0);
            }
        }
    }
}
