using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.31 (agent U): playtest feedback on building windows and the HUD. Tour step "buildingwindows" and multiplayer step
// "buildingwindows" (tools/mp_test.ps1): the mill shows its storage once (input -> product, count / most, click and
// right click take), the sawmill has a batch bar and carriers fetch its wood, the watchtower window (crew,
// "Hinauswerfen", hit points, upgrade), stockpile categories, wrapped tooltips, build menu tabs inside the panel,
// the right HUD column without overlaps, soldiers apart from workers in the top bar.
public partial class Main
{
    /// <summary>Tour step "buildingwindows". Prints "[auto] buildingwindows: …" lines and takes screenshots bw_*.</summary>
    async Task TourBuildingWindows(string dir)
    {
        var p = _world?.Player;
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null);
        if (p == null || _authority == null || tc == null)
        {
            GD.Print("[auto] buildingwindows: setup ok=False");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        var menu = _hud.Build;
        var rig = _world.Rig;
        var prios0 = JobRules.Keys.ToDictionary(k => k, k => JobRules.Priority(_session.Village.JobsOf(team), JobRules.Parse(k).Value));
        _authority.SetJobPriorities(team, JobRules.OffPriorities);
        var cleanup = new List<long>();
        var spawned = new List<long>();
        try
        {
            _authority.VillageDeposit(team, "item.wood", 300);
            _authority.VillageDeposit(team, "item.stone", 150);
            StockAt("item.planks", 100, room: 60);
            _authority.VillageDeposit(team, "item.sticks", 20);
            var millDef = BuildingDatabase.Get(FoodRules.Mill);
            var tf = tc.GetFootprint();
            var open = OpenGround(millDef, tf.CenterX + 14, tf.Z0 - 14, half: 11, maxR: 300, noUnits: true);
            _world.TeleportPlayer(open?.X ?? tf.CenterX + 14, open?.Z ?? tf.Z0 - 14);
            rig.RotateTo(0f);
            rig.ZoomTo(16f, 50f);
            rig.SnapToTarget();
            await Wait(0.6);

            async Task<Building> Put(string defId, int dx, int dz)
            {
                var def = BuildingDatabase.Get(defId);
                (int X, int Z)? cell = null;
                foreach (var (ox, oz) in new[] { (dx, dz), (dx + 4, dz), (dx, dz + 4), (dx - 4, dz), (dx, dz - 4), (dx + 7, dz + 7), (dx - 7, dz - 7) })
                    if ((cell = FreeCell(def, (int)Math.Floor(p.WorldX) + ox, (int)Math.Floor(p.WorldZ) + oz)) != null) break;
                if (cell is not { } c)
                {
                    GD.Print($"[auto] buildingwindows: no cell for {defId} near ({p.WorldX:0}, {p.WorldZ:0}): {menu.CheckPlacement(def, (int)Math.Floor(p.WorldX) + dx, (int)Math.Floor(p.WorldZ) + dz, 0)}");
                    return null;
                }
                menu.Open();
                menu.Select(def.Id);
                await Frames(2);
                menu.PlaceAt(c.X, c.Z);
                await Frames(3);
                menu.Close();
                var b = _session.Buildings.All.FirstOrDefault(o => o.Def == def.Id && o.X == c.X && o.Z == c.Z);
                if (b?.Construction != null) _authority.AddBuildWork(b.Id, 1000);
                if (b != null) cleanup.Add(b.Id);
                await Frames(2);
                return b;
            }

            // 1) The mill: one storage display (grain -> bread with count / most), the slot grid is gone; click and right click take.
            var mill = await Put(FoodRules.Mill, -3, -7);
            if (mill == null)
            {
                GD.Print("[auto] buildingwindows: no room for the mill ok=False");
                return;
            }
            _authority.InsertInto(mill, FoodRules.Grain, 8);
            _authority.InsertInto(mill, FoodRules.Bread, 63);
            var inv = _authority.InventoryOf(NetConst.HostNetId);
            int bread0 = inv.Count(FoodRules.Bread);
            await Frames(2);
            p.WalkToAndOpen(mill);
            bool millOpen = await WaitFor(() => _hud.Storage.IsOpen && _hud.Storage.BuildingId == mill.Id, 10);
            await Wait(0.5);
            var wp = _hud.Storage.Workplace;
            var lines = wp.FlowLines().ToList();
            var grid = _hud.Storage.FindChild("Panel", true, false)?.FindChildren("*", "GridContainer", true, false).OfType<GridContainer>().FirstOrDefault(g => g.GetParent() != null && g.GetChildCount() > 0 && g.GetChild(0) is StorageSlot);
            bool gridHidden = grid == null || !grid.IsVisibleInTree();
            int breadStack = ItemDatabase.StackSizeOf(FoodRules.Bread);
            await Shot(dir, "bw_mill");
            Click(wp.FlowSlotRect(FoodRules.Bread).GetCenter());
            bool took = await WaitFor(() => inv.Count(FoodRules.Bread) == bread0 + Math.Min(breadStack, 63), 3);
            int afterClick = GameAuthority.StoredCount(mill, FoodRules.Bread);
            Click(wp.FlowSlotRect(FoodRules.Bread).GetCenter(), MouseButton.Right);
            bool half = await WaitFor(() => GameAuthority.StoredCount(mill, FoodRules.Bread) < afterClick, 3);
            int afterHalf = GameAuthority.StoredCount(mill, FoodRules.Bread);
            await Wait(0.3);
            string after = string.Join(" ", wp.FlowLines());
            bool millOk = millOpen && gridHidden && lines.Count == 2 && lines[0].StartsWith(FoodRules.Grain + "=8 / ") && lines[1].StartsWith(FoodRules.Bread + "=63 / ")
                          && took && half && afterHalf > 0 && after.Contains($"{FoodRules.Bread}={afterHalf} / ");
            GD.Print($"[auto] buildingwindows: mill window {millOpen}, slot grid hidden {gridHidden}, entries '{string.Join(" ", lines)}', click took a stack {took} ({afterClick} left), right click half {half} ({afterHalf} left), now '{after}' ok={millOk}");
            _hud.Storage.Close();
            CloseWindows49();
            inv.Remove(FoodRules.Bread, inv.Count(FoodRules.Bread) - bread0);

            // 2) The sawmill: batch bar like a recipe; carriers fetch the wood from the stockpile (shown in the window).
            var saw = await Put(SawmillRules.Sawmill, 6, -6);
            if (saw == null)
            {
                GD.Print("[auto] buildingwindows: no room for the sawmill ok=False");
                return;
            }
            // 0.49: a store beside it. In a long tour the free ground is far from the village and the carriers were still on their way
            // with the first wood when the 60 s for the saw were over.
            if (await Put(VillageRules.Storehouse, 0, 6) == null)
            {
                GD.Print("[auto] buildingwindows: no room for the storehouse ok=False");
                return;
            }
            _authority.SetJobPriorities(team, new Dictionary<string, int> { ["transport"] = JobRules.VeryHigh, ["wood"] = JobRules.VeryHigh, ["craft"] = JobRules.VeryHigh });
            // A long tour may have used up the stockpile's wood: the carriers need some to fetch.
            _authority.Handle(NetConst.HostNetId, new DebugGrantCommand(SawmillRules.Wood, 30));
            var sf = saw.GetFootprint();
            var known = _session.Units.All.Select(u => u.Id).ToHashSet();
            for (int i = 0; i < 3; i++) _authority.SpawnWorker(team, sf.CenterX + 2 + i, sf.Z0 - 3);
            spawned.AddRange(_authority.Units.All.Where(u => !known.Contains(u.Id)).Select(u => u.Id));
            await Frames(3);
            p.WalkToAndOpen(saw);
            bool sawOpen = await WaitFor(() => _hud.Storage.IsOpen && _hud.Storage.BuildingId == saw.Id, 10);
            string carrierStatus = "", carrierWorkers = "";
            bool carrierSeen = await WaitFor(() =>
            {
                if (wp.StatusText.Contains("Träger") || wp.WorkersText.Contains("Träger"))
                {
                    carrierStatus = wp.StatusText;
                    carrierWorkers = wp.WorkersText;
                    return true;
                }
                return false;
            }, 25);
            if (carrierSeen) await Shot(dir, "bw_sawmill_carriers");
            double barMax = 0;
            bool sawing = await WaitFor(() =>
            {
                barMax = Math.Max(barMax, wp.BarValue);
                return wp.BarValue is > 0.25 and < 0.9;
            }, 60);
            await Shot(dir, "bw_sawmill");
            bool planks = await WaitFor(() => GameAuthority.StoredCount(saw, SawmillRules.Planks) > 0 || barMax > 0.9, 20);
            bool sawOk = sawOpen && carrierSeen && sawing && wp.RecipeShown && wp.FlowLines().Any(l => l.StartsWith(SawmillRules.Wood + "=")) && wp.FlowLines().Any(l => l.StartsWith(SawmillRules.Planks + "="));
            if (!sawOk) // 0.33: diagnosis of the long-tour failure "carriers never fetch wood for a new sawmill"
            {
                int st = VillageRules.TeamOf(saw);
                var mates = _authority.Units.All.Where(u => u.Team == st && u.Kind == UnitRules.Worker).ToList();
                GD.Print($"[auto] buildingwindows: sawmill diagnosis: sawmill team {st} (workers' team {team}), level {_authority.IntelligenceOf(st)}, "
                         + $"priorities {string.Join(",", JobRules.Keys.Select(k => $"{k}={_authority.JobPriority(st, JobRules.Parse(k).Value)}"))}, wood in store {_session.Village.Count(st, SawmillRules.Wood)}, "
                         + $"workers {mates.Count} (idle {mates.Count(u => u.Order == UnitOrder.Idle)}, resting {mates.Count(u => u.Resting)}, auto {mates.Count(u => u.Auto)}, held {mates.Count(u => u.Mind != IntelligenceRules.MindTeam)}, squads {mates.Count(u => u.Squad != 0)}), "
                         + $"orders {string.Join(",", mates.GroupBy(u => u.Order).Select(gr => $"{gr.Key}:{gr.Count()}"))}, alarm {_authority.AlarmActive(st)}, rules {_session.Village.RulesOf(st)?.Rules.Count ?? 0}");
                foreach (long id in spawned)
                    if (_authority.Units.Get(id) is { } u)
                        GD.Print($"[auto] buildingwindows: sawmill diagnosis: spawned #{u.Id} order {u.Order} target {u.Target} auto {u.Auto} resting {u.Resting} level {_authority.WorkerLevel(u)} mind {u.Mind} squad {u.Squad} at ({u.X:0.0}, {u.Z:0.0}), sawmill at ({sf.CenterX:0.0}, {sf.CenterZ:0.0})");
            }
            GD.Print($"[auto] buildingwindows: sawmill window {sawOpen}, carriers shown {carrierSeen} ('{carrierStatus}' / '{carrierWorkers}'), batch bar up to {barMax:0.00}, planks {planks}, entries '{string.Join(" ", wp.FlowLines())}', status '{wp.StatusText}' ok={sawOk}");
            _hud.Storage.Close();
            CloseWindows49();
            _authority.SetJobPriorities(team, JobRules.OffPriorities);

            // 3) The watchtower window: crew, "Hinauswerfen", hit points and repair, upgrade.
            var tower = await Put(DefenseRules.Watchtower, -8, 3);
            if (tower == null)
            {
                GD.Print("[auto] buildingwindows: no room for the tower ok=False");
                return;
            }
            _authority.StartUpgrade(0, tower.Id); // level 2: two places
            _authority.AddUpgradeWorkSupplied(tower, 1000);
            // Two archers of our own (the village's workers may rest): ordered to the tower, they climb in.
            var twf = tower.GetFootprint();
            known = _session.Units.All.Select(u => u.Id).ToHashSet();
            _authority.SpawnSoldier(team, MilitaryRules.Archer, twf.CenterX + 2, twf.Z0 - 2); // 0.34: only Bogenschützen garrison towers
            _authority.SpawnSoldier(team, MilitaryRules.Archer, twf.CenterX - 2, twf.Z0 - 2);
            var guards = _authority.Units.All.Where(u => !known.Contains(u.Id)).Select(u => u.Id).ToList();
            spawned.AddRange(guards);
            _session.Actions.Send(new UnitOrderCommand(guards, UnitOrder.Build, twf.CenterX, twf.CenterZ, null, tower.Id));
            await WaitFor(() => _authority.GarrisonOf(tower.Id) >= 2, 30);
            _authority.HurtBuilding(tower, 120, 0); // after they are up (an ordered worker would repair instead)
            p.WalkToAndOpen(tower);
            bool towerOpen = await WaitFor(() => _hud.Storage.IsOpen && _hud.Storage.BuildingId == tower.Id, 10);
            await Wait(0.6);
            var ts = _hud.Storage.Tower;
            string crew0 = ts.CrewText, health = ts.HealthText, repair = ts.RepairText, stats = ts.StatsText;
            var archers = ts.ArcherIds.ToList();
            bool upgradeShown = _hud.Storage.Upgrade.Visible && _hud.Storage.Upgrade.TitleText.Contains("Stufe 2");
            await Shot(dir, "bw_tower");
            // 0.33: "Hinauswerfen" swaps: an idle worker of our own (spawned beside the tower) takes the place, the limit stays.
            known = _session.Units.All.Select(u => u.Id).ToHashSet();
            _authority.SpawnSoldier(team, MilitaryRules.Archer, twf.CenterX, twf.Z0 - 3); // 0.34: an idle archer takes the place
            spawned.AddRange(_authority.Units.All.Where(u => !known.Contains(u.Id)).Select(u => u.Id));
            bool kicked = archers.Count > 0 && ts.PressKick(archers[0]);
            bool left = await WaitFor(() => archers.Count > 0 && !(_authority.Units.Get(archers[0]) is { Order: UnitOrder.Work } u && u.Target == tower.Id), 3);
            bool swapped = await WaitFor(() => archers.Count > 0 && _authority.Units.All.Count(u => u.Order == UnitOrder.Work && u.Target == tower.Id && u.Id != archers[0]) == 2, 3);
            bool cooldown = archers.Count > 0 && _authority.KickCooldownLeft(archers[0], tower.Id) > 0;
            await Wait(0.5);
            string crew1 = ts.CrewText, crewValue = ts.CrewValueText;
            await Shot(dir, "bw_tower_kicked");
            bool towerOk = towerOpen && archers.Count == 2 && crew0.Contains("2 / 2") && health.Contains("/") && ts.RepairButtonShown && repair.StartsWith("Beschädigt")
                           && upgradeShown && kicked && left && swapped && cooldown && _session.Buildings.Get(tower.Id)?.Crew == null && crewValue == "2 / 2";
            GD.Print($"[auto] buildingwindows: tower window {towerOpen}, stats '{stats}', crew '{crew0}' archers {archers.Count}, health '{health}', repair '{repair.Split('\n')[0]}', upgrade shown {upgradeShown}, kicked {kicked} left {left} swapped {swapped} cooldown {cooldown}, crew now '{crew1}' allowed {crewValue} ok={towerOk}");
            // The − / + limit stays the separate control.
            ts.PressCrew(-1);
            bool less = await WaitFor(() => _session.Buildings.Get(tower.Id)?.Crew == 1, 3);
            await Wait(0.4); // the window refreshes its buttons (+ was greyed out at every place)
            ts.PressCrew(+1);
            bool more = await WaitFor(() => _session.Buildings.Get(tower.Id)?.Crew == null, 3);
            GD.Print($"[auto] buildingwindows: tower crew limit less {less} more {more} ok={less && more}");
            _hud.Storage.Close();
            CloseWindows49();

            // 4) Stockpile categories (town centre window).
            _authority.VillageDeposit(team, FoodRules.Bread, 5);
            _authority.VillageDeposit(team, "item.planks", 10);
            _world.TeleportPlayer(tf.CenterX, tf.Z0 - 3);
            await Wait(0.5);
            UseBuildingNow(tc);
            await WaitFor(() => VillageWindow.Find(_hud)?.IsOpen == true, 5);
            await Wait(0.5);
            var vw = VillageWindow.Find(_hud);
            vw?.ShowTab(VillageWindow.TabStock); // 0.32: the stockpile has its own tab
            vw?.SetFoodExpanded(false); // an earlier step (foodstock) may have unfolded it
            await Frames(3);
            string cats = vw == null ? "" : string.Join(",", vw.StockCategoryNames);
            bool woodBau = vw?.StockRowCategory("item.wood") == StockCategories.Building && vw.StockRowCategory("item.planks") == StockCategories.Building;
            bool foodFolded = vw != null && !vw.FoodExpanded && vw.StockRowRect(FoodRules.Bread).Size.X == 0;
            await Shot(dir, "bw_stock");
            vw?.SetFoodExpanded(true);
            await Frames(3);
            bool foodOpen = vw != null && vw.StockRowRect(FoodRules.Bread).Size.X > 0;
            await Shot(dir, "bw_stock_food");
            vw?.SetFoodExpanded(false);
            bool barSum = _hud.Resources.Text.Contains("Nahrung");
            GD.Print($"[auto] buildingwindows: stock categories '{cats}', wood and planks under Baustoffe {woodBau}, Nahrung folded {foodFolded} unfolds {foodOpen}, top bar keeps the Nahrung sum {barSum} ok={cats.StartsWith(StockCategories.Food) && cats.Contains(StockCategories.Building) && woodBau && foodFolded && foodOpen && barSum}");
            vw?.Close();
            CloseWindows49();

            // 5) Build menu: the tabs stay inside the panel (wrap); a card's tooltip wraps at ~360 px.
            menu.Open();
            menu.ShowCategory("Verteidigung");
            await Frames(4);
            var panel = menu.PanelRect;
            var cats2 = BuildingDatabase.All.Select(BuildMenu.CategoryOf).Distinct().ToList();
            var outside = cats2.Where(c => menu.TabRect(c) is { Size.X: > 0 } r && (r.End.X > panel.End.X + 0.5f || r.Position.X < panel.Position.X - 0.5f)).ToList();
            var cardRect = menu.CardRect(DefenseRules.Watchtower);
            var at = UiScale.ToWindow(cardRect.GetCenter());
            GetViewport().PushInput(new InputEventMouseMotion { Position = at, GlobalPosition = at });
            await Wait(0.3);
            GetViewport().PushInput(new InputEventMouseMotion { Position = at + new Vector2(1, 0), GlobalPosition = at + new Vector2(1, 0) });
            string wrapped = "";
            bool tip = await WaitFor(() => (wrapped = TooltipStyler.LastWrapped).Length > 0 && wrapped.Contains(BuildingDatabase.Get(DefenseRules.Watchtower).Name), 4);
            await Wait(0.2);
            await Shot(dir, "bw_menu_tooltip");
            var font = ThemeDB.FallbackFont;
            int widest = wrapped.Split('\n').Select(l => (int)font.GetStringSize(l, HorizontalAlignment.Left, -1, 16).X).DefaultIfEmpty(0).Max();
            GetViewport().PushInput(new InputEventMouseMotion { Position = new Vector2(5, 5), GlobalPosition = new Vector2(5, 5) });
            menu.Close();
            GD.Print($"[auto] buildingwindows: build menu tabs outside the panel [{string.Join(",", outside)}] (panel {panel.Size.X:0} px), tooltip shown {tip} lines {wrapped.Split('\n').Length} widest ~{widest} px ok={outside.Count == 0 && tip && wrapped.Split('\n').Length >= 2}");

            // 6) The right HUD column: idle button, events button and the profiler never overlap (also at 1280 and 2560 px).
            known = _session.Units.All.Select(u => u.Id).ToHashSet();
            _authority.SpawnWorker(team, p.WorldX + 3, p.WorldZ + 3);
            spawned.AddRange(_authority.Units.All.Where(u => !known.Contains(u.Id)).Select(u => u.Id));
            _session.Actions.Send(new DebugEventCommand("event.wolf_tracks"));
            var events = EventPanel.Find(_hud);
            await WaitFor(() => events != null && (events.BadgeShown || events.CardRect.Size.X > 0), 5);
            _hud.Profiling.SetFrame(true);
            string hud = "";
            bool hudOk = true;
            var window = GetWindow();
            var size0 = window.Size;
            foreach (var size in new[] { new Vector2I(1280, 720), new Vector2I(1920, 1080), new Vector2I(2560, 1440) })
            {
                window.Size = size;
                await Wait(0.8);
                var idle = _world.Units.Panel.IdleButton;
                var idleRect = idle.Visible ? idle.GetGlobalRect() : new Rect2();
                var evRect = events?.BadgeShown == true ? events.BadgeRect : events?.CardRect ?? new Rect2();
                var profRect = _hud.Profiling.GetGlobalRect();
                bool clean = !(idleRect.Size.X > 0 && evRect.Size.X > 0 && idleRect.Intersects(evRect))
                             && !(evRect.Size.X > 0 && profRect.Size.X > 0 && evRect.Intersects(profRect))
                             && !(idleRect.Size.X > 0 && profRect.Size.X > 0 && idleRect.Intersects(profRect));
                hudOk &= clean && idleRect.Size.X > 0 && evRect.Size.X > 0;
                hud += $" {size.X}: idle {idleRect.Position.Y:0}-{idleRect.End.Y:0} events {evRect.Position.Y:0}-{evRect.End.Y:0} profiler {profRect.Position.Y:0} clean {clean};";
                await Shot(dir, $"bw_hud_{size.X}");
            }
            window.Size = size0;
            _hud.Profiling.SetFrame(false);
            await Wait(0.5);
            GD.Print($"[auto] buildingwindows: right HUD column{hud} ok={hudOk}");

            // 7) Top bar: soldiers apart from workers.
            _session.Actions.Send(new DebugTroopsCommand("spawn", MilitaryRules.Kinds.First().Id, p.WorldX + 4, p.WorldZ - 4, 2));
            bool soldiers = await WaitFor(() => _session.Village.Soldiers(team) >= 2 && _hud.Resources.Text.Contains("Soldaten"), 5);
            await Shot(dir, "bw_topbar");
            var (w, cap) = _session.Village.Population(team);
            GD.Print($"[auto] buildingwindows: top bar '{_hud.Resources.Text.Split(" · Arbeiter ").LastOrDefault()}' workers {w} soldiers {_session.Village.Soldiers(team)} cap {cap} ok={soldiers}");
        }
        finally
        {
            if (_hud.Storage.IsOpen) _hud.Storage.Close();
            CloseWindows49();
            _session.Actions.Send(new DebugTroopsCommand("clear"));
            _authority.SetJobPriorities(team, prios0);
            foreach (long id in spawned)
                if (_authority.Units.Get(id) != null) _authority.RemoveUnit(id);
            foreach (long id in cleanup)
                if (_session.Buildings.Get(id) != null) _authority.Handle(NetConst.HostNetId, new RemoveBuildingCommand(id));
        }
    }

    // ---------------------------------------------------------------- multiplayer

    readonly Dictionary<long, string> _mpCrewSeen = new();
    int _mpSoldiersSeen = -1;

    /// <summary>Logs crew limits and the soldier count (tools/mp_test.ps1): "[mp] crew~ #id crew=N" and "[mp] soldiers~ team=T n=N".</summary>
    void MpWatchBuildingWindows()
    {
        void OnBuilding(Building b)
        {
            if (b == null || (b.Crew == null && !_mpCrewSeen.ContainsKey(b.Id))) return;
            string line = $"#{b.Id} {b.Def} crew={(b.Crew?.ToString() ?? "all")}";
            if (_mpCrewSeen.TryGetValue(b.Id, out var last) && last == line) return;
            _mpCrewSeen[b.Id] = line;
            GD.Print($"[mp] crew~ {line}");
        }
        foreach (var b in _session.Buildings.All) OnBuilding(b);
        _session.Buildings.Added += OnBuilding;
        _session.Buildings.Changed += OnBuilding;
        _session.Village.Changed += team =>
        {
            if (team != VillageRules.DefaultTeam) return;
            int n = _session.Village.Soldiers(team);
            if (n == _mpSoldiersSeen) return;
            _mpSoldiersSeen = n;
            GD.Print($"[mp] soldiers~ team={team} n={n}");
        };
    }

    /// <summary>
    /// Multiplayer test step "buildingwindows" (roles "a" and "walk"): a watchtower (debug building), SetCrewCommand 0
    /// (the mirror shows crew=0) and back (crew=all); two soldiers (debug) appear apart from the workers on the mirror,
    /// then go again. Prints "[mp] buildingwindows: … ok=…".
    /// </summary>
    async Task MpBuildingWindows()
    {
        var p = _world.Player;
        const int team = VillageRules.DefaultTeam;
        string result = "no tower";
        bool ok = false;
        try
        {
            var def = BuildingDatabase.Get(DefenseRules.Watchtower);
            _session.Actions.Send(new DebugGrantCommand("item.wood", 60));
            _session.Actions.Send(new DebugGrantCommand("item.stone", 20));
            await WaitFor(() => !InGame || (_session.Village.Count(team, "item.wood") >= 50 && _session.Village.Count(team, "item.stone") >= 10), 5);
            if (!InGame) return;
            var menu = _hud.Build;
            menu.Open();
            menu.Select(def.Id);
            await Frames(2);
            (int X, int Z)? spot = null;
            foreach (var (dx, dz) in new[] { (7, -7), (-9, 7), (10, 6), (-7, -10), (13, -2), (-12, -3) })
            {
                spot = FreeCell(def, (int)Math.Floor(p.WorldX) + dx, (int)Math.Floor(p.WorldZ) + dz);
                if (spot != null) break;
            }
            string problem = spot is { } sp ? menu.PlaceAt(sp.X, sp.Z) : "no free spot";
            Building Found() => spot is { } s2 ? _session.Buildings.All.FirstOrDefault(b => b.Def == def.Id && b.X == s2.X && b.Z == s2.Z) : null;
            await WaitFor(() => !InGame || Found() != null, 5);
            menu.Close();
            var tower = Found();
            if (tower == null)
            {
                result = $"tower not placed: {problem}";
                return;
            }
            Building Mirror() => _session.Buildings.Get(tower.Id);
            await WaitFor(() => !InGame || Mirror()?.Construction == null, 25);
            _session.Actions.Send(new SetCrewCommand(tower.Id, 0));
            bool zero = await WaitFor(() => !InGame || Mirror()?.Crew == 0, 6);
            _session.Actions.Send(new SetCrewCommand(tower.Id, 5));
            bool all = await WaitFor(() => !InGame || (Mirror() != null && Mirror().Crew == null), 6);
            await MpTowerSwap(tower);
            if (!InGame) return;
            int soldiers0 = _session.Village.Soldiers(team);
            _session.Actions.Send(new DebugTroopsCommand("spawn", MilitaryRules.Kinds.First().Id, p.WorldX + 3, p.WorldZ + 3, 2));
            bool soldiers = await WaitFor(() => !InGame || _session.Village.Soldiers(team) >= soldiers0 + 2, 6);
            await WaitFor(() => !InGame || _hud.Resources.Text.Contains("Soldaten"), 3); // the bar refreshes on the next frame
            string bar = _hud.Resources.Text;
            _session.Actions.Send(new DebugTroopsCommand("clear"));
            bool gone = await WaitFor(() => !InGame || _session.Village.Soldiers(team) == 0, 6);
            if (!InGame) return;
            ok = Mirror()?.Construction == null && zero && all && soldiers && gone && bar.Contains("Soldaten");
            result = $"tower #{tower.Id} crew 0 {zero} back to all {all}, soldiers {soldiers0} -> +2 {soldiers} (bar '{bar.Split(" · Arbeiter ").LastOrDefault()}'), cleared {gone}";
        }
        finally
        {
            if (InGame) GD.Print($"[mp] buildingwindows: {result} ok={ok}");
        }
    }

    /// <summary>
    /// 0.33 multiplayer check (part of "buildingwindows"): two debug workers beside the tower, one ordered up; then
    /// "Hinauswerfen" (SetCrewCommand with the unchanged limit and Release): on the mirror he leaves, another worker
    /// takes the place and the limit stays every place. Prints "[mp] towerswap: … ok=…".
    /// </summary>
    async Task MpTowerSwap(Building tower)
    {
        string result = "no archer";
        bool ok = false;
        try
        {
            var f = tower.GetFootprint();
            var known = _session.Units.All.Select(u => u.Id).ToHashSet();
            _session.Actions.Send(new DebugTroopsCommand("spawn", MilitaryRules.Archer, f.CenterX, f.Z0 - 2.5, 2)); // 0.34: only Bogenschützen garrison towers
            await WaitFor(() => !InGame || _session.Units.All.Count(u => !known.Contains(u.Id) && u.Kind == MilitaryRules.Archer) >= 2, 6);
            if (!InGame) return;
            var mine = _session.Units.All.Where(u => !known.Contains(u.Id) && u.Kind == MilitaryRules.Archer).Select(u => u.Id).ToList();
            IEnumerable<Unit> Up() => _session.Units.All.Where(u => u.Order == UnitOrder.Work && u.Target == tower.Id);
            if (!Up().Any() && mine.Count > 0) _session.Actions.Send(new UnitOrderCommand(new List<long> { mine[0] }, UnitOrder.Build, f.CenterX, f.CenterZ, null, tower.Id));
            await WaitFor(() => !InGame || Up().Any(), 15);
            if (!InGame) return;
            long kicked = Up().Select(u => u.Id).FirstOrDefault();
            if (kicked == 0) return;
            var def = BuildingDatabase.Get(tower.Def);
            _session.Actions.Send(new SetCrewCommand(tower.Id, TowerRules.CrewSlots(_session.Buildings.Get(tower.Id), def), kicked));
            bool swapped = await WaitFor(() => !InGame || (Up().Any() && Up().All(u => u.Id != kicked)), 8);
            if (!InGame) return;
            long sub = Up().Select(u => u.Id).FirstOrDefault();
            bool limit = _session.Buildings.Get(tower.Id)?.Crew == null;
            ok = swapped && sub != 0 && sub != kicked && limit;
            result = $"tower #{tower.Id} kicked #{kicked} -> #{sub} up, swapped {swapped}, limit kept {limit}";
        }
        finally
        {
            if (InGame) GD.Print($"[mp] towerswap: {result} ok={ok}");
        }
    }
}
