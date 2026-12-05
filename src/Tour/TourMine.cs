using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.World;

namespace ModularSandbox;

// Automated checks of the mine (0.13, src/Game/Mine.cs): single-player tour step and multiplayer test
// step. Workers are employed by the job board (priority "Stein"); mining is sped up with
// DebugMineAdvance / DebugMineCommand.
public partial class Main
{
    /// <summary>
    /// Single-player tour step (--shots, key "mine"; after village, jobs): checks the placement rule, places a
    /// mine at rocks with the build menu ("Produktion" tab, screenshot "mine_menu") and a storehouse nearby.
    /// Four idle workers next to it and "Stein" on: three are employed, walk to the portal and vanish inside
    /// (not drawn, the counter "3 Arbeiter drinnen" above the mine, muffled knocks; screenshot "mine"), the
    /// fourth finds no slot. Mining is sped up: they come out with stone (screenshot "mine_out"), carry it to
    /// the store and go back in. Priorities go back to "Aus". Prints "[auto] mine: … ok=…".
    /// </summary>
    async Task TourMine(string dir)
    {
        var p = _world?.Player;
        var store = _session?.Village;
        if (p == null || store == null || _authority == null)
        {
            GD.Print("[auto] mine: setup ok=False (no player, village or authority)");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        var menu = _hud.Build;
        var rig = _world.Rig;
        var def = BuildingDatabase.Get(MineRules.Mine);
        int produced = 0;
        void OnProduced(Building b, string item, int n) => produced += n;
        _authority.MineProduced += OnProduced;
        try
        {
            _authority.VillageDeposit(team, "item.wood", 300);
            _authority.VillageDeposit(team, "item.stone", 60);

            // 1) The rule: flat open land is refused, rocks or a slope are needed.
            string flat = MineRules.PlacementProblem(def, Footprint.Of(def, 0, 0, 0), (x, z) => 2f, new List<(double, double)>()) ?? "allowed";

            // 2) Rocks near the spawn, then the nearest allowed mine cell next to them.
            (int X, int Z)? cell = null;
            var tried = new HashSet<ResourceId>();
            for (int tries = 0; tries < 8 && cell == null; tries++)
            {
                var rock = FindNode(p.WorldX, p.WorldZ, n => !n.IsTree && !tried.Contains(n.Id) && !_session.Changes.IsDepleted(n.Id), 400);
                if (rock == null) break;
                tried.Add(rock.Id);
                _world.TeleportPlayer(rock.X, rock.Z + 4);
                await Wait(0.2);
                cell = FoodCell(def, rock.X, rock.Z + 5, 9);
            }
            if (cell is not { } c)
            {
                GD.Print($"[auto] mine: no spot near rocks ({tried.Count} rocks tried) ok=False");
                return;
            }
            var f = Footprint.Of(def, c.X, c.Z, 0);
            _world.TeleportPlayer(f.CenterX, f.Z0 - 3.0);
            await Frames(2);
            menu.Open();
            menu.Select(def.Id);
            await Frames(2);
            bool tab = menu.Category == def.Category;
            await Shot(dir, "mine_menu");
            string problem = menu.PlaceAt(c.X, c.Z);
            await Frames(3);
            menu.Close();
            var mine = _session.Buildings.All.FirstOrDefault(o => o.Def == def.Id && o.X == c.X && o.Z == c.Z);
            if (mine != null && mine.Construction != null) _authority.AddBuildWork(mine.Id, 1000);
            GD.Print($"[auto] mine: placed #{mine?.Id.ToString() ?? "-"} at {c.X},{c.Z} ({problem ?? "ok"}), tab '{menu.Category}', flat open land '{flat}' ok={mine != null && tab && flat == MineRules.TextNeedsRock}");
            if (mine == null) return;

            // 3) A storehouse in front of it (the nearest drop-off for the miners).
            var lagerDef = BuildingDatabase.Get(VillageRules.Storehouse);
            var lc = FoodCell(lagerDef, f.CenterX + 3, f.Z0 - 8, 16);
            Building lager = null;
            if (lc is { } l)
            {
                var lf0 = Footprint.Of(lagerDef, l.X, l.Z, 0);
                _world.TeleportPlayer(lf0.CenterX, lf0.Z0 - 2.0);
                await Frames(2);
                menu.Open();
                menu.Select(lagerDef.Id);
                await Frames(2);
                menu.PlaceAt(l.X, l.Z);
                await Frames(3);
                menu.Close();
                lager = _session.Buildings.All.FirstOrDefault(o => o.Def == lagerDef.Id && o.X == l.X && o.Z == l.Z);
                if (lager != null && lager.Construction != null) _authority.AddBuildWork(lager.Id, 1000);
            }

            // 4) Four idle workers in front of the mine; the older ones get a player order elsewhere.
            var known = _authority.Units.All.Where(u => u.Team == team && u.Kind == UnitRules.Worker).Select(u => u.Id).ToList();
            // (TourFood: they chop wood where they are, so the board staffs the mine with the idle ones here.)
            foreach (var u in _authority.Units.All.Where(u => known.Contains(u.Id)).ToList())
            {
                var tree = _authority.Nodes.Near(u.X, u.Z, 40).Where(n => n.Id.Kind == ResourceKind.Tree && n.Facts.Def != null && !_session.Changes.IsDepleted(n.Id))
                                       .OrderBy(n => Dist(n.Facts.X, n.Facts.Z, u.X, u.Z)).Select(n => (ResourceId?)n.Id).FirstOrDefault();
                var order = tree is { } t && _authority.Nodes.TryGet(t, out var tf)
                    ? new UnitOrderCommand(new List<long> { u.Id }, UnitOrder.Gather, tf.X, tf.Z, t)
                    : new UnitOrderCommand(new List<long> { u.Id }, UnitOrder.Move, u.X, u.Z);
                _authority.OrderUnits(NetConst.HostNetId, order);
            }
            var fresh = new List<long>();
            for (int i = 0; i < 4; i++) fresh.Add(_authority.SpawnWorker(team, f.CenterX - 2.5 + i * 1.6, f.Z0 - 4.0));
            _authority.SetJobPriorities(team, new Dictionary<string, int>
            {
                ["wood"] = 0, ["stone"] = JobRules.MaxPriority, ["food"] = 0, ["build"] = 0, ["transport"] = 0,
            });
            var (px, pz) = MineRules.Portal(mine, def);
            _world.TeleportPlayer(px + 2.5, pz - 1.0); // beside the portal: the mine in the middle of the picture
            rig.RotateTo(Mathf.Pi + 0.5f); // looking at the portal
            rig.ZoomTo(18f, 40f);
            rig.SnapToTarget();
            await WaitUntil(() => _authority.InsideCount(mine.Id) >= def.WorkerSlots, 45);
            var view = _world.Units;
            var mines = view?.Mines;
            await Wait(1.2); // the counter recounts four times a second, a few knocks
            var inside = _authority.Units.All.Where(u => u.Activity == UnitActivity.Inside && u.Target == mine.Id).ToList();
            bool hidden = inside.Count > 0 && inside.All(u => view?.RenderCenter(u.Id) == null);
            var spare = fresh.Select(id => _authority.Units.Get(id)).Where(u => u != null && !(u.Order == UnitOrder.Work && u.Target == mine.Id)).ToList();
            string label = mines?.LabelText(mine.Id);
            await Wait(3.0);
            int knocks = mines?.Knocks ?? 0;
            await Shot(dir, "mine");
            GD.Print($"[auto] mine: {inside.Count}/{def.WorkerSlots} workers inside (by the board {inside.All(u => u.Auto)}), hidden {hidden}, counter '{label}', "
                     + $"{spare.Count} without a slot, knocks {knocks}, doors {mines?.Doors} ok={inside.Count == def.WorkerSlots && hidden && label == MineRules.InsideText(def.WorkerSlots) && spare.Count == 1 && knocks > 0}");

            // 5) Mining sped up: they come out with stone, carry it to the store and go back in.
            int stone0 = store.Count(team, "item.stone");
            int cap = _authority.WorkerCarryCapacity(team);
            _authority.DebugMineAdvance(mine.Id, 1000);
            if (lager != null)
            {
                var lf1 = lager.GetFootprint();
                _world.TeleportPlayer((px + lf1.CenterX) * 0.5 + 2.5, (pz + lf1.CenterZ) * 0.5); // between the mine and the store
                rig.SnapToTarget();
            }
            bool outSeen = await WaitFor(() => _authority.Units.All.Any(u => u.Order == UnitOrder.Work && u.Target == mine.Id && u.CarryCount > 0 && view?.RenderCenter(u.Id) != null), 5);
            await Wait(1.5);
            await Shot(dir, "mine_out");
            await WaitUntil(() => store.Count(team, "item.stone") >= stone0 + inside.Count * cap, 60);
            int stone1 = store.Count(team, "item.stone");
            await WaitUntil(() => _authority.InsideCount(mine.Id) >= def.WorkerSlots, 60);
            int back = _authority.InsideCount(mine.Id);
            var lagerF = lager?.GetFootprint();
            GD.Print($"[auto] mine: came out with loads (visible) {outSeen}, produced {produced}, stone {stone0} -> {stone1} (storehouse #{lager?.Id}), back inside {back} ok={outSeen && stone1 >= stone0 + inside.Count * cap && back == def.WorkerSlots}");

            // 6) 0.13: the hero works at the mine himself: he walks to the portal, hews there with the pickaxe
            // (visible, counts as one miner) and every stone goes straight into the stockpile.
            if (_authority.StorageCapacity(team, "item.stone") - store.Count(team, "item.stone") < 20) store.Take(team, "item.stone", 40);
            int heroMined0 = _authority.HeroMined;
            _world.TeleportPlayer(px + 4.0, pz - 3.0);
            rig.SnapToTarget();
            await Wait(0.4);
            p.AimOverride = CellScreen(def, mine.X, mine.Z, mine.Rotation, 1.0f);
            await Wait(0.35);
            string hover = $"{p.HoverTitle} | {p.HoverDetail}";
            bool hoverOk = p.HoverBuilding?.Id == mine.Id && p.HoverDetail.Contains("mitarbeiten");
            p.AimOverride = null;
            StartUsingToWork(mine); // 0.15: the window opens, "Mitarbeiten" there
            bool works = await WaitFor(() => p.IsHeroWorking && p.HeroWorkId == mine.Id, 12);
            double atPortal = Dist(p.WorldX, p.WorldZ, px, pz);
            bool busy = await WaitFor(() => p.HeroWorkBusy && p.HeroWorkSwings > 0, 5);
            await Wait(1.0);
            await Shot(dir, "mine_hero");
            bool mined = await WaitFor(() => _authority.HeroMined > heroMined0, HeroWorkRules.MineItemSeconds(def) + 6);
            GD.Print(Inv($"[auto] mine: hero hover '{hover}', works {works} at {atPortal:0.0} m from the portal, busy {busy}, swings {p.HeroWorkSwings}, activity '{p.WorkLabel}', hewed {_authority.HeroMined - heroMined0} stone into the stockpile ok={hoverOk && works && atPortal < 1.2 && busy && mined}"));
            p.WalkTo(p.WorldX + 5, p.WorldZ - 5);
            bool stopped = await WaitFor(() => !p.IsHeroWorking && _authority.HeroWorkOf(NetConst.HostNetId) == 0, 5);
            GD.Print($"[auto] mine: walking away ends the hero's work {stopped} ok={stopped}");
        }
        finally
        {
            _authority.MineProduced -= OnProduced;
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            menu.Close();
        }
    }

    // ---------------------------------------------------------------- multiplayer

    readonly Dictionary<long, int> _mpMineSeen = new();

    /// <summary>Logs the workers inside every mine when the count changes (tools/mp_test.ps1): "[mp] mine= / mine~ #id inside=N".</summary>
    void MpWatchMine()
    {
        void Count(string what)
        {
            foreach (var b in _session.Buildings.All)
            {
                if (!MineRules.IsMine(BuildingDatabase.Get(b.Def))) continue;
                int n = _session.Units.All.Count(u => u.Activity == UnitActivity.Inside && u.Order == UnitOrder.Work && u.Target == b.Id);
                if (_mpMineSeen.TryGetValue(b.Id, out int last) && last == n) continue;
                _mpMineSeen[b.Id] = n;
                GD.Print($"[mp] mine{what} #{b.Id} inside={n}");
            }
        }
        Count("=");
        _session.Units.Changed += _ => Count("~");
        _session.Units.Added += _ => Count("~");
        _session.Buildings.Added += _ => Count("~");
    }

    /// <summary>
    /// Multiplayer test step (roles "a" and "walk", key "mine"): walks to rocks nearby, places a mine (paid from the
    /// stockpile, topped up with DebugGrantCommand), spawns three workers, raises "Stein" so the job board employs
    /// them; waits until they are inside (hidden), speeds the mining up (DebugMineCommand) and waits for the stone
    /// in the stockpile. Sets "Stein" back to "Aus" and lets the loads arrive. Prints "[mp] mine: …".
    /// </summary>
    async Task MpMine()
    {
        var p = _world.Player;
        var store = _session.Village;
        const int team = VillageRules.DefaultTeam;
        var def = BuildingDatabase.Get(MineRules.Mine);
        string result = "no mine";
        bool ok = false;
        try
        {
            foreach (var cost in def.Cost)
                if (store.Count(team, cost.Item) < cost.Amount)
                {
                    _session.Actions.Send(new DebugGrantCommand(cost.Item, cost.Amount - store.Count(team, cost.Item)));
                    await WaitFor(() => !InGame || store.Count(team, cost.Item) >= cost.Amount, 5);
                }
            if (!InGame) return;
            var menu = _hud.Build;
            (int X, int Z)? spot = null;
            var tried = new HashSet<ResourceId>();
            for (int tries = 0; tries < 4 && spot == null && InGame; tries++)
            {
                var rock = FindNode(p.WorldX, p.WorldZ, n => !n.IsTree && !tried.Contains(n.Id), 200); // the full run's earlier steps mine the near rocks
                if (rock == null) break;
                tried.Add(rock.Id);
                p.WalkTo(rock.X, rock.Z + 4.5);
                await WaitFor(() => !InGame || Dist(p.WorldX, p.WorldZ, rock.X, rock.Z + 4.5) < 1.5, 60);
                double best = double.MaxValue;
                for (int dz = -9; dz <= 9; dz++)
                for (int dx = -9; dx <= 9; dx++)
                {
                    int x = (int)Math.Floor(rock.X) + dx, z = (int)Math.Floor(rock.Z) + dz;
                    var f = Footprint.Of(def, x, z, 0);
                    double d = Dist(f.CenterX, f.CenterZ, p.WorldX, p.WorldZ);
                    if (d >= best || f.DistanceTo(p.WorldX, p.WorldZ) < 1.5 || menu.CheckPlacement(def, x, z, 0) != null) continue; // not on the figure
                    best = d;
                    spot = (x, z);
                }
            }
            if (!InGame) return;
            if (spot is not { } sp)
            {
                result = $"no mine spot near rocks ({tried.Count} tried)";
                return;
            }
            menu.Open();
            menu.Select(def.Id);
            await Frames(2);
            string problem = menu.PlaceAt(sp.X, sp.Z);
            Building Found() => _session.Buildings.All.FirstOrDefault(b => b.Def == def.Id && b.X == sp.X && b.Z == sp.Z);
            await WaitFor(() => !InGame || Found() != null, 5);
            menu.Close();
            var mine = Found();
            if (mine == null)
            {
                result = $"mine not placed: {problem}";
                return;
            }
            var mf = mine.GetFootprint();
            var known = _session.Units.All.Select(u => u.Id).ToHashSet();
            _session.Actions.Send(new DebugSpawnWorkersCommand(def.WorkerSlots, mf.CenterX, mf.Z0 - 3.0));
            await WaitFor(() => !InGame || _session.Units.All.Count(u => !known.Contains(u.Id)) >= def.WorkerSlots, 10);
            _session.Actions.Send(new JobPriorityCommand("stone", JobRules.MaxPriority));
            int Inside() => _session.Units.All.Count(u => u.Activity == UnitActivity.Inside && u.Order == UnitOrder.Work && u.Target == mine.Id);
            bool entered = await WaitFor(() => !InGame || Inside() >= 1, 60);
            await WaitFor(() => !InGame || Inside() >= def.WorkerSlots, 15);
            int inside = Inside();
            bool auto = _session.Units.All.Where(u => u.Order == UnitOrder.Work && u.Target == mine.Id).All(u => u.Auto);
            if (!InGame) return;
            int stone0 = store.Count(team, "item.stone");
            _session.Actions.Send(new DebugMineCommand(mine.Id, 1000));
            bool came = await WaitFor(() => !InGame || _session.Units.All.Any(u => u.Target == mine.Id && u.CarryCount > 0 && u.Activity != UnitActivity.Inside), 10);
            bool stone = await WaitFor(() => !InGame || store.Count(team, "item.stone") > stone0, 120); // the rock may be far from the stockpile
            int stone1 = store.Count(team, "item.stone");
            ok = entered && inside >= 1 && auto && came && stone;
            result = $"mine #{mine.Id} inside={inside} employed={auto} came-out={came} stone={stone0}->{stone1}";
        }
        finally
        {
            if (InGame)
            {
                _session.Actions.Send(new JobPriorityCommand("stone", 0));
                GD.Print($"[mp] mine: {result} ok={ok}");
                // The workers still carrying finish their trip; then the stockpile stays as the observers compare it.
                await WaitFor(() => !InGame || !_session.Units.All.Any(u => u.Order == UnitOrder.Work && u.CarryCount > 0), 30);
                await Wait(1.0);
                if (InGame) GD.Print($"[mp] village-final {VillageText(_session.Village)}");
            }
        }
    }
}
