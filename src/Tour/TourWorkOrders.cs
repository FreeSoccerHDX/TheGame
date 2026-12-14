using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks;

// Work orders by hand: tour step and MP group "workorders". A woodcutter hut employs a worker, refused orders answer at
// the clicked spot and over the worker's head, a fence grows from where the workers stand, the forester plants, and no
// building window changes its width while an upgrade runs.
public partial class Main
{
    async Task TourWorkOrders(string dir)
    {
        var p = _world?.Player;
        var store = _session?.Buildings;
        var tc = store?.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null && VillageRules.TeamOf(b) == VillageRules.DefaultTeam);
        if (p == null || _authority == null || tc == null)
        {
            GD.Print("[auto] workorders: setup ok=False");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        var village = _session.Village;
        var placed = new List<Building>();
        var spawned = new List<long>();
        var parked = new Dictionary<string, int>();
        var size0 = GetWindow().Size;
        int scale0 = GameSettings.Current.UiScale;
        var prios0 = JobRules.Keys.ToDictionary(k => k, k => JobRules.Priority(village.JobsOf(team), JobRules.Parse(k).Value));
        var deposit0 = _authority.DepositOverride;
        void Stock(string item, int n)
        {
            int have = village.Count(team, item);
            parked.TryAdd(item, have);
            if (have > n) village.Take(team, item, have - n);
            else if (have < n) village.Add(team, item, n - have);
        }
        Building Put(string def, int x, int z, float? site = null)
        {
            var b = new Building { Def = def, X = x, Z = z, Owner = GameSettings.Current.PlayerId, Team = team, Construction = site };
            if (BuildingDatabase.Get(def)?.StorageSlots > 0) b.Storage = new List<SlotData>();
            b = store.Add(b);
            _authority.Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), 0));
            placed.Add(b);
            return b;
        }
        Unit Man(double x, double z)
        {
            var u = _authority.Units.Get(_authority.SpawnWorker(team, x, z));
            spawned.Add(u.Id);
            return u;
        }
        // The hero beside the building and its window open, as after a click.
        void Use(Building b)
        {
            var f = b.GetFootprint();
            _world.TeleportPlayer(f.CenterX, f.Z1 + 1.5);
            if (!_hud.Inventory.IsOpen) _hud.Inventory.Toggle(_session.Inventory);
            _hud.Storage.Open(b.Id);
        }
        // What a right click sends (UnitControl.Order).
        void Order(Unit u, UnitOrder order, double x, double z, long target = 0, ResourceId? node = null) =>
            _session.Actions.Send(new UnitOrderCommand(new List<long> { u.Id }, order, x, z, node, target));
        try
        {
            _hud.Build.Close();
            _hud.Storage.Close();
            VillageWindow.Find(_hud)?.Close();
            _world.Units?.Select(null);
            _world.Rig.SetFreeMode(false);
            _authority.DepositOverride = null;
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            var tf = tc.GetFootprint();
            var open = OpenGround(BuildingDatabase.Get(MilitaryRules.ArcheryRange), tf.CenterX + 14, tf.CenterZ + 14, half: 13, maxR: 120, noUnits: true);
            double ox = open?.X ?? tf.CenterX + 20, oz = open?.Z ?? tf.CenterZ + 20;
            _world.TeleportPlayer(ox, oz);
            _world.Rig.SnapToTarget();
            await Wait(0.6);
            await WaitUntil(() => _world.Terrain.IsSettled, 20);
            int cx = (int)Math.Floor(ox), cz = (int)Math.Floor(oz);
            var notes = _world.Units;

            // 1) The forester's window while an upgrade waits for stone, then runs: same place and width in every frame.
            var forester = Put(FoodRules.Forester, cx - 8, cz - 8);
            foreach (var c in UpgradeRules.Cost(BuildingDatabase.Get(forester.Def), 2)) Stock(c.Item, c.Amount + 5);
            await Frames(3);
            _session.Actions.Send(new UpgradeBuildingCommand(forester.Id));
            await WaitFor(() => forester.Upgrade != null, 5);
            var steady = new List<string>();
            bool allSteady = true, once = true;
            foreach (bool running in new[] { false, true })
            {
                var size = new Vector2I(1600, 900);
                forester.UpgradeMissing = running ? null : new Dictionary<string, int> { ["item.stone"] = 10 };
                _authority.Sink?.Broadcast(new BuildingUpsertEvent(forester.Clone(), 0));
                CancelAutoBuild();
                p.ClearTarget();
                await SetLayout38((size, 0, ""));
                Use(forester);
                await Wait(0.6);
                // The scale at which the content just fits is the critical one: try them all.
                int moving = 0, scales = 0;
                string worst = "";
                for (int scale = 60; scale <= 130; scale += running ? 5 : 1)
                {
                    UiScale.TestFactor = scale / 100f;
                    UiScale.Refresh();
                    await Frames(6); // the layout settles
                    var seen = new HashSet<(int, int)>();
                    for (int i = 0; i < 8; i++)
                    {
                        await Frames(1);
                        seen.Add(((int)MathF.Round(_hud.Storage.PanelRect.Position.X * 4), (int)MathF.Round(_hud.Storage.Upgrade.GetGlobalRect().Size.X * 4)));
                    }
                    scales++;
                    if (seen.Count == 1) continue;
                    moving++;
                    worst = $" (at {scale} %: {string.Join(" ", seen)})";
                    if (moving == 1) await Shot(dir, "workorders_window_moves");
                }
                UiScale.TestFactor = null;
                UiScale.Refresh();
                await Wait(0.3);
                allSteady &= _hud.Storage.IsOpen && moving == 0;
                once &= !_hud.Storage.Upgrade.DetailText.Contains("Lagerplätze") && _hud.Storage.Upgrade.EffectsText.Contains("Lagerplätze");
                steady.Add($"{size.Y}p{(running ? " runs" : " waits")}: {moving} of {scales} scales move{worst}");
                await Shot(dir, $"workorders_window_{size.Y}_{(running ? "run" : "wait")}");
                _hud.Storage.Close();
                if (_hud.Inventory.IsOpen) _hud.Inventory.Toggle(_session.Inventory);
            }
            await SetLayout38((size0, scale0, ""));
            GD.Print($"[auto] workorders: building window steady {allSteady} ({string.Join(", ", steady)}), effects named once {once} ok={allSteady && once}");
            _session.Actions.Send(new UpgradeBuildingCommand(forester.Id, Cancel: true));
            await Frames(3);

            // 2) A worker sent to the woodcutter hut stays there and says why he waits.
            var hut = Put(ForestryRules.WoodcutterHut, cx + 5, cz - 8);
            _session.Actions.Send(new SetWorkRadiusCommand(hut.Id, 4));
            await Frames(3);
            var hf = hut.GetFootprint();
            var cutter = Man(cx, cz);
            Order(cutter, UnitOrder.Build, hf.CenterX, hf.CenterZ, hut.Id);
            bool employed = await WaitFor(() => cutter.Order == UnitOrder.Work && cutter.Target == hut.Id, 5);
            bool works = await WaitFor(() => cutter.WaitReason is WaitReasons.NoTree || cutter.Node != null, 25);
            Use(hut);
            await Wait(0.5);
            string crew = _hud.Storage.Workplace.WorkersText, state = _hud.Storage.Workplace.StatusText;
            await Shot(dir, "workorders_hut_window");
            _hud.Storage.Close();
            if (_hud.Inventory.IsOpen) _hud.Inventory.Toggle(_session.Inventory);
            bool hutOk = employed && works && crew.Contains("1 / 2");
            GD.Print($"[auto] workorders: hut employs #{cutter.Id} {employed}, fells or says why not {works} ('{cutter.WaitReason}'), window '{crew}' '{state.Replace('\n', '|')}' ok={hutOk}");

            // 3) Refused: a full workplace, a house. The text stands at the spot and over the worker.
            var field = Put(FoodRules.Field, cx - 8, cz + 1);
            await Frames(2);
            var ff = field.GetFootprint();
            int slots = UpgradeRules.WorkerSlots(field, BuildingDatabase.Get(field.Def));
            var farmers = Enumerable.Range(0, slots).Select(i => Man(cx - 2 + i, cz)).ToList();
            foreach (var m in farmers) Order(m, UnitOrder.Build, ff.CenterX, ff.CenterZ, field.Id);
            await WaitFor(() => farmers.All(m => m.Order == UnitOrder.Work), 5);
            string Last() => notes.LastOrderNote?.Text;
            var extra = Man(cx, cz + 2);
            _world.Units.Select(new[] { extra.Id });
            Order(extra, UnitOrder.Build, ff.CenterX, ff.CenterZ, field.Id);
            bool told = await WaitFor(() => OrderReasons.IsTaken(Last()) && notes.OrderNotesShown.Contains(Last()), 5);
            string taken = Last();
            await Wait(0.3);
            await Shot(dir, "workorders_taken");
            bool kept = await WaitFor(() => extra.Order == UnitOrder.Idle && extra.WaitReason == taken, 25);
            string over = UnitRules.StatusText(extra);
            var house = Put(VillageRules.House, cx + 4, cz + 4);
            await Frames(2);
            var of = house.GetFootprint();
            Order(extra, UnitOrder.Build, of.CenterX, of.CenterZ, house.Id);
            bool noPlaces = await WaitFor(() => Last() == OrderReasons.NoPlaces, 5);
            _world.Units.Select(null);
            GD.Print($"[auto] workorders: full field answers {told} '{taken}', the worker says '{over}' {kept}, house {noPlaces} ok={told && kept && noPlaces}");

            // 4) A fence of 12 drawn away from the worker: he starts at his end and goes on to the next one each time.
            string fence = BuildingDatabase.All.First(d => DefenseRules.IsWall(d) && d.SizeX == 1 && d.SizeZ == 1).Id;
            var line = Enumerable.Range(0, 12).Select(i => Put(fence, cx - 6 + i, cz + 10, 0f)).ToList();
            await Frames(3);
            var built = new List<int>();
            void OnBuilt(Unit u, long b, bool done) { if (done && line.FindIndex(s => s.Id == b) is >= 0 and var i) built.Add(i); }
            _authority.UnitBuilt += OnBuilt;
            var mason = Man(cx + 5.5, cz + 8.2);
            Order(mason, UnitOrder.Build, line[0].X + 0.5, line[0].Z + 0.5, line[0].Id);
            bool all = await WaitFor(() => built.Count >= 12, 180);
            _authority.UnitBuilt -= OnBuilt;
            bool near = built.Count > 0 && built[0] >= 10 && built.Zip(built.Skip(1), (a, b) => Math.Abs(a - b)).DefaultIfEmpty(9).Max() <= 3;
            GD.Print($"[auto] workorders: fence built {all} in the order {string.Join(" ", built)} ok={all && near}");
            await Shot(dir, "workorders_fence");
        }
        catch (Exception e)
        {
            GD.Print($"[auto] workorders: failed {e.Message} ok=False");
        }
        finally
        {
            _hud.Storage.Close();
            if (_hud.Inventory.IsOpen) _hud.Inventory.Toggle(_session.Inventory);
            _world.Units?.Select(null);
            UiScale.TestFactor = null;
            await SetLayout38((size0, scale0, ""));
            foreach (long id in spawned) _authority.RemoveUnit(id);
            foreach (var b in placed)
                if (store.Remove(b.Id)) _authority.Sink?.Broadcast(new BuildingRemovedEvent(b.Id, 0));
            foreach (var (item, n) in parked) Stock(item, n);
            _authority.SetJobPriorities(team, prios0);
            _authority.DepositOverride = deposit0;
        }
    }
    /// <summary>
    /// MP client: a worker sent to the woodcutter hut is employed there for everybody, one sent to a house walks there and
    /// the guest reads the reason at the spot and over his head.
    /// </summary>
    async Task MpWorkOrders()
    {
        var p = _world.Player;
        try
        {
            async Task<Building> Make(string id, int dx, int dz)
            {
                var def = BuildingDatabase.Get(id);
                int x = (int)Math.Floor(p.WorldX) + dx, z = (int)Math.Floor(p.WorldZ) + dz;
                if (FreeCell(def, x, z) is { } cell) (x, z) = (cell.X, cell.Z);
                _session.Actions.Send(new DebugTroopsCommand("building", id, x, z));
                Building b = null;
                await WaitFor(() => !InGame || (b = _session.Buildings.All.FirstOrDefault(o => o.Def == id && o.X == x && o.Z == z && o.Construction == null)) != null, 10);
                return b;
            }
            var hut = await Make(ForestryRules.WoodcutterHut, 4, -2);
            var house = await Make(VillageRules.House, -7, -2);
            var known = _session.Units.All.Select(u => u.Id).ToHashSet();
            _session.Actions.Send(new DebugSpawnWorkersCommand(2, p.WorldX, p.WorldZ + 1.5));
            List<Unit> men = new();
            await WaitFor(() => !InGame || (men = _session.Units.All.Where(u => !known.Contains(u.Id) && u.Kind == UnitRules.Worker).ToList()).Count >= 2, 8);
            if (!InGame) return;
            if (hut == null || house == null || men.Count < 2)
            {
                GD.Print($"[mp] workorders: hut {hut != null}, house {house != null}, workers {men.Count} ok=False");
                return;
            }
            void Send(Unit u, Building b)
            {
                var f = b.GetFootprint();
                _session.Actions.Send(new UnitOrderCommand(new List<long> { u.Id }, UnitOrder.Build, f.CenterX, f.CenterZ, null, b.Id));
            }
            Send(men[0], hut);
            Send(men[1], house);
            Unit U(int i) => _session.Units.Get(men[i].Id);
            bool employed = await WaitFor(() => !InGame || U(0) is { Order: UnitOrder.Work } u && u.Target == hut.Id, 8);
            bool note = await WaitFor(() => !InGame || _world.Units.LastOrderNote?.Text == OrderReasons.NoPlaces, 8);
            bool reason = await WaitFor(() => !InGame || U(1)?.WaitReason == OrderReasons.NoPlaces, 25);
            if (!InGame) return;
            GD.Print($"[mp] workorders: hut #{hut.Id} employs #{men[0].Id} {employed}, house answers {note}, worker #{men[1].Id} says '{U(1)?.WaitReason}' ok={employed && note && reason}");
        }
        catch (Exception e)
        {
            GD.Print($"[mp] workorders: failed {e.Message} ok=False");
        }
    }
}
