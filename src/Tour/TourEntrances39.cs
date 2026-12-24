using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;
using static System.FormattableString;

namespace Gnomeworks;

// 0.39 (agent C): units use the entrance side of a turned building (training, storing, sleeping), the Werkzeugmacher as a
// workplace like the Waffenschmiede. Tour steps "entrances39" and "toolmaker39", MP step "entrances39" (tools/mp_test.ps1).
public partial class Main
{
    static bool AtFront39(Building b, double x, double z, double depth = 2.4) => b != null && EntranceRules.InFront(b.GetFootprint(), b.Rotation, x, z, depth);

    /// <summary>Places a turned building with the build menu and finishes it.</summary>
    async Task<Building> Place39(string defId, double cx, double cz, int rotation, List<Building> placed, string shot = null, string dir = null)
    {
        var def = BuildingDatabase.Get(defId);
        var (x, z) = Footprint.OriginFor(def, rotation, cx, cz);
        var f = Footprint.Of(def, x, z, rotation);
        _world.TeleportPlayer(f.X1 + 2.0, f.CenterZ);
        await Frames(2);
        var menu = _hud.Build;
        menu.Open();
        menu.Select(def.Id);
        menu.SetRotation(rotation);
        await Frames(2);
        if (shot != null)
        {
            _world.TeleportPlayer(f.X1 + 5.0, f.CenterZ);
            _world.Rig.RotateTo(0f);
            _world.Rig.ZoomTo(15f, 50f);
            _world.Rig.SnapToTarget();
            await Wait(0.5);
            menu.SetProcess(false); // the real mouse must not move the preview
            _world.Buildings.ShowGhost(def, x, z, rotation, true);
            await Frames(3);
            await Shot(dir, shot);
            menu.SetProcess(true);
        }
        menu.PlaceAt(x, z);
        await Frames(3);
        menu.SetRotation(0);
        menu.Close();
        var b = _session.Buildings.All.FirstOrDefault(o => o.Def == def.Id && o.X == x && o.Z == z);
        if (b != null) placed.Add(b);
        if (b?.Construction != null) _authority.AddBuildWork(b.Id, 1000);
        await WaitFor(() => b == null || _session.Buildings.Get(b.Id)?.Construction == null, 3);
        CancelAutoBuild();
        StopHeroBuild();
        return b == null ? null : _session.Buildings.Get(b.Id);
    }

    /// <summary>Looks at a building from its front, the hero beside it.</summary>
    async Task LookAtFront39(Building b, float distance, float pitch)
    {
        var f = b.GetFootprint();
        var (dx, dz) = MineRules.Front(b.Rotation);
        double half = (dx != 0 ? f.W : f.D) * 0.5 + 2.5, side = (dx != 0 ? f.D : f.W) * 0.5 + 1.2;
        _world.TeleportPlayer(f.CenterX + dx * half + dz * side, f.CenterZ + dz * half + dx * side);
        _world.Rig.RotateTo((float)Math.Atan2(dx, dz)); // the camera stands in front
        _world.Rig.ZoomTo(distance, pitch);
        _world.Rig.SnapToTarget();
        await Wait(0.6);
    }

    /// <summary>
    /// Tour step "entrances39" (list workers,village before it): Schießstand, house and Lager turned by 90°: the preview
    /// arrow ("entrances39_arrow"), archers come out at the gate, a worker from behind walks round and goes to bed through
    /// the door, two with a load hand in at the Lager's front. Prints "[auto] entrances39: … ok=…".
    /// </summary>
    async Task TourEntrances39(string dir)
    {
        var p = _world?.Player;
        if (p == null || _authority == null)
        {
            GD.Print("[auto] entrances39: setup ok=False");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        var me = NetConst.HostNetId;
        double hx = p.WorldX, hz = p.WorldZ, hour = _authority.Clock.HourOfDay;
        var placed = new List<Building>();
        var spawned = new List<long>();
        var trained = new List<(long Building, double X, double Z)>();
        var stored = new List<(long Unit, double X, double Z)>();
        void OnTroop(Building b, Unit u)
        {
            trained.Add((b.Id, u.X, u.Z));
            spawned.Add(u.Id);
        }
        void OnStore(Unit u, string item, int n, int ok) => stored.Add((u.Id, u.X, u.Z));
        _authority.TroopTrained += OnTroop;
        _authority.UnitDeposited += OnStore;
        if (_hud.Storage.IsOpen) _hud.Storage.Close();
        _authority.ClearEnemies();
        try
        {
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            foreach (var (item, n) in new[] { ("item.wood", 200), ("item.stone", 120) }) _authority.VillageDeposit(team, item, n);
            var big = BuildingDatabase.Get(MilitaryRules.ArcheryRange);
            var open = OpenGround(big, hx + 24, hz + 18, 14, 260, noUnits: true) ?? OpenGround(big, hx + 24, hz + 18, 11, 300);
            if (open is not { } o)
            {
                GD.Print("[auto] entrances39: no open ground ok=False");
                return;
            }
            // 1) The Schießstand, turned: preview with the arrow, gate, archers at the gate.
            var range = await Place39(MilitaryRules.ArcheryRange, o.X - 7, o.Z - 5, 1, placed, "entrances39_arrow", dir);
            var house = await Place39(VillageRules.House, o.X + 6, o.Z - 6, 1, placed);
            var store = await Place39(VillageRules.Storehouse, o.X + 5, o.Z + 5, 1, placed);
            if (range == null || house == null || store == null)
            {
                GD.Print($"[auto] entrances39: not placed (range {range != null}, house {house != null}, store {store != null}) ok=False");
                return;
            }
            _authority.Handle(me, new DebugTroopsCommand("unlock", MilitaryRules.TechArcher));
            _authority.Handle(me, new DebugTroopsCommand("room", X: o.X - 12, Z: o.Z + 60, Count: 3));
            foreach (var c in MilitaryRules.Get(MilitaryRules.Archer).Cost) _authority.Handle(me, new DebugGrantCommand(c.Item, c.Amount * 2));
            await LookAtFront39(range, 13f, 38f);
            _session.Actions.Send(new TrainTroopsCommand(range.Id, MilitaryRules.Archer, 2));
            bool queued = await WaitFor(() => _session.Buildings.Get(range.Id)?.Troops?.Queue?.Count == 2, 3);
            for (int i = 0; i < 4 && trained.Count < 2; i++)
            {
                _authority.Handle(me, new DebugTroopsCommand("advance", Building: range.Id, Value: 60));
                await Wait(0.4);
            }
            bool out2 = await WaitFor(() => trained.Count(t => t.Building == range.Id) >= 2, 10);
            bool gate = _world.Buildings.NodeOf(range.Id)?.FindChild("Door", true, false) != null;
            bool atGate = trained.Where(t => t.Building == range.Id).All(t => AtFront39(range, t.X, t.Z, 1.6));
            await Wait(0.4);
            await Shot(dir, "entrances39_archers");
            GD.Print($"[auto] entrances39: turned Schießstand: gate {gate}, queued {queued}, {trained.Count} archers trained, in front of the gate {atGate} ({string.Join(" ", trained.Select(t => Invariant($"{t.X:0.0},{t.Z:0.0}")))}) ok={gate && queued && out2 && atGate}");

            // 2) The house: a worker starting behind it goes in at the door.
            var hf = house.GetFootprint();
            _authority.Clock.SetHourOfDay(23);
            long sid = _authority.SpawnWorker(team, hf.X0 - 1.5, hf.CenterZ);
            spawned.Add(sid);
            var s = _session.Units.Get(sid);
            bool bed = _authority.GoHome(s);
            bool asleep = await WaitFor(() => s.Activity == UnitActivity.Inside, 40);
            var home = _session.Buildings.Get(s.Home);
            bool door = asleep && AtFront39(home, s.X, s.Z);
            GD.Print(Invariant($"[auto] entrances39: a worker from behind goes to bed in house #{s.Home} (turned one: {home?.Id == house.Id}), bed {bed}, inside {asleep}, through the door {door} ({s.X:0.0},{s.Z:0.0}) ok={bed && asleep && door}"));
            _authority.Clock.SetHourOfDay(10);

            // 3) The Lager: two workers with a load from behind and from the side.
            var sf = store.GetFootprint();
            await LookAtFront39(store, 13f, 38f);
            var loaders = new List<long>();
            foreach (var (x, z) in new[] { (sf.X0 - 2.0, sf.CenterZ), (sf.CenterX, sf.Z1 + 2.0) })
            {
                long id = _authority.SpawnWorker(team, x, z);
                loaders.Add(id);
                spawned.Add(id);
                var u = _session.Units.Get(id);
                (u.Order, u.Carry, u.CarryCount, u.Want, u.Delivering) = (UnitOrder.Carry, "item.wood", 3, "item.wood", true);
            }
            await WaitFor(() => stored.Any(t => loaders.Contains(t.Unit)), 40);
            await Shot(dir, "entrances39_store");
            bool both = await WaitFor(() => loaders.All(id => stored.Any(t => t.Unit == id)), 40);
            var mine = stored.Where(t => loaders.Contains(t.Unit)).ToList();
            bool front = mine.All(t => AtFront39(store, t.X, t.Z));
            GD.Print($"[auto] entrances39: turned Lager: both loads handed in {both} at the front {front} ({string.Join(" ", mine.Select(t => Invariant($"{t.X:0.0},{t.Z:0.0}")))}) ok={both && front}");
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] entrances39 failed: {e}");
            GD.Print("[auto] entrances39: exception ok=False");
        }
        finally
        {
            _authority.TroopTrained -= OnTroop;
            _authority.UnitDeposited -= OnStore;
            _authority.Clock.SetHourOfDay(hour);
            foreach (var id in spawned) _authority.RemoveUnit(id);
            foreach (var b in placed)
                if (_session.Buildings.Get(b.Id) is { } live) _hud.Build.RemoveBuilding(live);
            _world.TeleportPlayer(hx, hz);
            await Frames(3);
        }
    }

    /// <summary>
    /// Tour step "toolmaker39" (list workers,village before it): no tools in the store, a woodcutter without an axe orders
    /// one; the toolmaker fetches wood and stone, works hidden inside with the light on (window: status, occupants, three
    /// recipes), carries the axe to the store, the woodcutter takes it. Prints "[auto] toolmaker39: … ok=…".
    /// </summary>
    async Task TourToolmaker39(string dir)
    {
        var p = _world?.Player;
        if (p == null || _authority == null)
        {
            GD.Print("[auto] toolmaker39: setup ok=False");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        double hx = p.WorldX, hz = p.WorldZ;
        var stock = _session.Village;
        var placed = new List<Building>();
        var spawned = new List<long>();
        var parked = new Dictionary<string, int>();
        var ordered = new List<string>();
        var forged = new List<string>();
        var carried = new List<(string Item, int N, bool Out)>();
        (long Unit, double X, double Z)? went = null;
        Building shop = null;
        void OnOrder(Unit u, string cls) => ordered.Add(cls);
        void OnForge(Building b, string item) => forged.Add(item);
        void OnCarry(Unit u, Building b, string item, int n, bool o) { if (b.Id == shop?.Id) carried.Add((item, n, o)); }
        void OnEnter(Unit u, Building b, bool inside) { if (inside && b.Id == shop?.Id) went ??= (u.Id, u.X, u.Z); }
        _authority.ToolOrderedBy += OnOrder;
        _authority.ToolForged += OnForge;
        _authority.GoodsCarried += OnCarry;
        _authority.WorkplaceEntered += OnEnter;
        if (_hud.Storage.IsOpen) _hud.Storage.Close();
        _authority.ClearEnemies();
        // 0.43 fix: the chest test hooks of TourWorkers off (like TourToolmaking): its DepositOverride takes only what
        // VillageDeposit takes, and that refuses tools, so every axe carried to the store vanished and the woodcutter never got one.
        _authority.DropOffOverride = null;
        _authority.DepositOverride = null;
        int woodParked = 0;
        try
        {
            foreach (var d in ItemDatabase.All.Where(d => d.IsTool && UnitRules.ToolSlotOf(d.ToolClass) >= 0))
                if (stock.Count(team, d.Id) is > 0 and var n) parked[d.Id] = stock.Take(team, d.Id, n);
            foreach (var item in new[] { "item.wood", "item.stone" })
                if (stock.Count(team, item) is < 80 and var have) _authority.Handle(NetConst.HostNetId, new DebugGrantCommand(item, 80 - have));
            woodParked = Math.Max(0, stock.Count(team, "item.wood") - 80); // room in the store, so that the woodcutter works
            if (woodParked > 0) woodParked = stock.Take(team, "item.wood", woodParked);
            var def = BuildingDatabase.Get(ToolMakingRules.Toolmaker);
            var open = OpenGround(def, hx - 18, hz - 14, 7, 220, noUnits: true) ?? OpenGround(def, hx - 18, hz - 14, 5, 260);
            var tree = open is { } at ? FindNode(at.X, at.Z, n => n.IsTree && !_session.Changes.IsDepleted(n.Id), 90) : null;
            shop = open is { } o ? await Place39(def.Id, o.X, o.Z, 0, placed) : null;
            if (shop == null || tree == null)
            {
                GD.Print($"[auto] toolmaker39: not placed (shop {shop != null}, tree {tree != null}) ok=False");
                return;
            }
            long bid = shop.Id;
            Building Shop() => _session.Buildings.Get(bid);
            var f = shop.GetFootprint();
            // The woodcutter without an axe; then the board sends somebody to the workshop and a carrier with the material ("build" and "transport" are on).
            long wid = _authority.SpawnWorker(team, tree.X + 1.5, tree.Z + 1.5);
            spawned.Add(wid);
            var w = _session.Units.Get(wid);
            _authority.Handle(NetConst.HostNetId, new DebugWearCommand(wid, 0, null, 0));
            _session.Actions.Send(new UnitOrderCommand(new List<long> { wid }, UnitOrder.Gather, tree.X, tree.Z, tree.Id));
            var prio = JobRules.OffPriorities.ToDictionary(kv => kv.Key, kv => kv.Value);
            prio["build"] = prio["transport"] = prio["craft"] = JobRules.MaxPriority; // 0.43: the toolmaker is "Handwerk"
            _authority.SetJobPriorities(team, prio);
            spawned.Add(_authority.SpawnWorker(team, f.CenterX + 2, f.Z0 - 4));
            spawned.Add(_authority.SpawnWorker(team, f.CenterX - 2, f.Z0 - 4));
            bool order = await WaitFor(() => ordered.Contains("axe"), 30);
            bool bare = w.Making == null && w.Order == UnitOrder.Gather;
            bool inside = await WaitFor(() => went is { } e && _session.Units.Get(e.Unit)?.Activity == UnitActivity.Inside && Shop()?.Food?.Working == true, 150);
            long tid = went?.Unit ?? 0;
            Unit T() => _session.Units.Get(tid);
            bool fetched = carried.Any(c => !c.Out && c.Item == "item.wood") && carried.Any(c => !c.Out && c.Item == "item.stone");
            bool door = went is { } q && AtFront39(shop, q.X, q.Z) && OccupantRules.IsInside(T(), bid);
            await LookAtFront39(shop, 10f, 28f);
            await Shot(dir, "toolmaker39_inside");
            GD.Print($"[auto] toolmaker39: axe ordered {order}, the woodcutter works on without it {bare}; toolmaker #{tid} got wood and stone from carriers {fetched}, works inside {inside}, in at the door {door} ok={order && bare && fetched && inside && door}");

            // The window like the smith's: status, worker, the tools of stone, iron and steel (0.49), the handcart and two hammers (0.45), the toolmaker listed as inside.
            _hud.Storage.Open(bid);
            await Wait(0.6);
            string status = "", workers = "";
            if (_hud.Storage.FindChildren("*", "", true, false).OfType<WorkplaceSection>().FirstOrDefault(x => x.Visible) is { } sec) (status, workers) = (sec.StatusText, sec.WorkersText);
            int recipes = BuildingToggleRules.Toggles(def).Count;
            await Shot(dir, "toolmaker39_window");
            _hud.Storage.Close();
            GD.Print($"[auto] toolmaker39: window status '{status}', workers '{workers}', {recipes} recipes ok={status.Contains("Fertigt") && workers.Length > 0 && recipes == 12}");

            bool outside = await WaitFor(() => carried.Any(c => c.Out), 120);
            await Wait(0.3);
            await Shot(dir, "toolmaker39_carry");
            bool got = await WaitFor(() => UnitRules.HasTool(w, "axe"), 150);
            GD.Print($"[auto] toolmaker39: made {string.Join(", ", forged)}, carried out {outside} ({string.Join(", ", carried.Where(c => c.Out).Select(c => $"{c.N} {c.Item}"))}), the woodcutter has {w.Tool0 ?? "-"} {got} ok={outside && got && forged.Contains("item.stone_axe")}");
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] toolmaker39 failed: {e}");
            GD.Print("[auto] toolmaker39: exception ok=False");
        }
        finally
        {
            _authority.ToolOrderedBy -= OnOrder;
            _authority.ToolForged -= OnForge;
            _authority.GoodsCarried -= OnCarry;
            _authority.WorkplaceEntered -= OnEnter;
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            foreach (var id in spawned) _authority.RemoveUnit(id);
            foreach (var b in placed)
                if (_session.Buildings.Get(b.Id) is { } live) _hud.Build.RemoveBuilding(live);
            foreach (var (item, n) in parked) _authority.Handle(NetConst.HostNetId, new DebugGrantCommand(item, n));
            if (woodParked > 0) stock.Add(team, "item.wood", woodParked);
            _world.TeleportPlayer(hx, hz);
            await Frames(3);
        }
    }

    /// <summary>
    /// MP step "entrances39" (role a, tools/mp_test.ps1 group "entrances39"), seen through the client's mirror: a turned
    /// Schießstand lets its archer out at the gate; a turned Lager and a turned Werkzeugmacher: a worker without an axe makes
    /// the toolmaker fetch material at the Lager's front, work hidden inside and carry the tool to the Lager.
    /// </summary>
    Task MpEntrances39() => MpInRoom49("entrances39", 16, MpEntrances39Here);

    async Task MpEntrances39Here()
    {
        long archer = 0, cutter = 0;
        try
        {
            var p = _world.Player;
            const int rot = 1;
            async Task<Building> Put(string id, int ox, int oz)
            {
                var def = BuildingDatabase.Get(id);
                if (Spot38(def, (int)Math.Floor(p.WorldX) + ox, (int)Math.Floor(p.WorldZ) + oz, 2) is not { } s) return null;
                _session.Actions.Send(new DebugTroopsCommand("building", id, s.X, s.Z, rot));
                Building Here() => _session.Buildings.All.FirstOrDefault(b => b.Def == id && b.X == s.X && b.Z == s.Z);
                await WaitFor(() => !InGame || Here() != null, 10);
                return Here();
            }
            _session.Actions.Send(new DebugTroopsCommand("daytime")); // 0.47 (r47c): under load this step began at 18:00 and the toolmaker went to bed
            var range = await Put(MilitaryRules.ArcheryRange, 5, -2);
            var store = await Put(VillageRules.Storehouse, -8, 4);
            var shop = await Put(ToolMakingRules.Toolmaker, -8, -6);
            if (!InGame) return;
            if (range == null || store == null || shop == null || range.Rotation != rot || store.Rotation != rot || shop.Rotation != rot)
            {
                GD.Print($"[mp] entrances39: buildings missing (range {range != null}, store {store != null}, shop {shop != null}) ok=False");
                return;
            }
            // 1) The archer.
            _session.Actions.Send(new DebugTroopsCommand("unlock", MilitaryRules.TechArcher));
            _session.Actions.Send(new DebugTroopsCommand("room", X: p.WorldX + 10, Z: p.WorldZ + 60, Count: 3));
            foreach (var c in MilitaryRules.Get(MilitaryRules.Archer).Cost) _session.Actions.Send(new DebugGrantCommand(c.Item, c.Amount));
            foreach (var item in new[] { "item.wood", "item.stone" }) _session.Actions.Send(new DebugGrantCommand(item, 60));
            await Wait(1);
            // 0.42: not over the store's capacity (earlier steps): a worker with a load would rest "Lager voll" and could be the toolmaker.
            await TrimStoreForTest(VillageRules.TeamOf(store), 40, "item.wood", "item.stone");
            var rf = range.GetFootprint();
            p.WalkTo(rf.X1 + 2.5, rf.CenterZ);
            await WaitFor(() => !InGame || !p.HasTarget || rf.DistanceTo(p.WorldX, p.WorldZ) < 3, 25);
            var known = _session.Units.All.Select(u => u.Id).ToHashSet();
            _session.Actions.Send(new TrainTroopsCommand(range.Id, MilitaryRules.Archer, 1));
            bool queued = await WaitFor(() => !InGame || _session.Buildings.Get(range.Id)?.Troops?.Queue?.Count == 1, 15);
            _session.Actions.Send(new DebugTroopsCommand("advance", Building: range.Id, Value: 120));
            Unit New() => _session.Units.All.FirstOrDefault(u => !known.Contains(u.Id) && u.Kind == MilitaryRules.Archer);
            bool trained = await WaitFor(() => !InGame || New() != null, 20);
            if (!InGame) return;
            var a = New();
            archer = a?.Id ?? 0;
            bool gate = a != null && AtFront39(range, a.X, a.Z, 2.5);
            string where = a == null ? "-" : Invariant($"{a.X:0.0},{a.Z:0.0}");

            // 2) The toolmaker: a woodcutter without an axe needs one (a stocked axe would simply be taken: then the reserve counts).
            _session.Actions.Send(new JobPriorityCommand("transport", 0));
            var tree = FindNode(p.WorldX, p.WorldZ, n => n.IsTree && !_session.Changes.IsDepleted(n.Id), 90);
            var sf = shop.GetFootprint();
            known = _session.Units.All.Select(u => u.Id).ToHashSet();
            _session.Actions.Send(new DebugSpawnWorkersCommand(1, sf.CenterX, sf.Z1 + 2.5));
            await WaitFor(() => !InGame || _session.Units.All.Any(u => !known.Contains(u.Id) && u.Kind == UnitRules.Worker), 10);
            cutter = _session.Units.All.FirstOrDefault(u => !known.Contains(u.Id) && u.Kind == UnitRules.Worker)?.Id ?? 0;
            void Bare()
            {
                if (tree == null || cutter == 0) return;
                _session.Actions.Send(new DebugWearCommand(cutter, 0, null, 0));
                _session.Actions.Send(new UnitOrderCommand(new List<long> { cutter }, UnitOrder.Gather, tree.X, tree.Z, tree.Id));
            }
            _session.Actions.Send(new JobPriorityCommand("build", JobRules.MaxPriority));
            _session.Actions.Send(new JobPriorityCommand("craft", JobRules.MaxPriority)); // 0.43: the toolmaker is "Handwerk"
            Bare();
            _session.Actions.Send(new DebugSpawnWorkersCommand(1, sf.CenterX + 2, sf.Z0 - 2.5));
            Unit Maker() => _session.Units.All.FirstOrDefault(u => u.Order == UnitOrder.Work && u.Target == shop.Id);
            await WaitFor(() => !InGame || Maker() != null, 30); // 0.49: before the carrier comes, or the job board may send him into the shop
            // A third worker carries for the shop (sent again and again: the store may be too far for the village's own carriers).
            await Wait(1);
            known = _session.Units.All.Select(u => u.Id).ToHashSet();
            _session.Actions.Send(new DebugSpawnWorkersCommand(1, sf.CenterX - 2, sf.Z0 - 3.5));
            await WaitFor(() => !InGame || _session.Units.All.Any(u => !known.Contains(u.Id) && u.Kind == UnitRules.Worker), 10);
            long porter = _session.Units.All.FirstOrDefault(u => !known.Contains(u.Id) && u.Kind == UnitRules.Worker)?.Id ?? 0;
            void SendPorter() => _session.Actions.Send(new TransportCommand(TransportCommand.Send, shop.Id, new List<long> { porter }));
            long maker = 0;
            string carry = null, made = null;
            bool fetched = false, hidden = false, doorOk = true, storeOk = true, done = false;
            int steps = 0;
            var wrong = new List<string>();
            // 0.49 (M2 of 2026-12-23): the change of the load comes with the place where it happened. Looked at once a frame, a loaded
            // PC showed the carrier metres on ("shop door False, store front False" while everything was right).
            void OnPorter(Unit u)
            {
                if (u.Id != porter || done || u.Carry == carry) return;
                // The load changed: material taken or a tool handed in at the Lager, material brought in or a tool taken at the shop.
                bool tool = ToolMakingRules.IsWorkerTool(u.Carry ?? carry);
                var at = (u.Carry != null) == tool ? shop : _session.Buildings.All.Where(b => VillageRules.IsDropOff(BuildingDatabase.Get(b.Def))).OrderBy(b => b.GetFootprint().DistanceTo(u.X, u.Z)).FirstOrDefault();
                bool front = AtFront39(at, u.X, u.Z, 3.5); // the mirror is a moment behind
                if (!front) wrong.Add(Inv($"{carry ?? "-"}>{u.Carry ?? "-"} at ({u.X:0.0}, {u.Z:0.0}), {at?.Def} #{at?.Id} at ({at?.X}, {at?.Z}) r{at?.Rotation}"));
                if (at == shop) doorOk &= front;
                else storeOk &= front;
                if (u.Carry is "item.wood" or "item.stone") fetched = true;
                if (tool && u.Carry != null) made = u.Carry;
                if (tool && u.Carry == null) done = true;
                carry = u.Carry;
            }
            _session.Units.Changed += OnPorter;
            await WaitFor(() =>
            {
                if (!InGame) return true;
                if (++steps % 600 == 0 && !hidden && _session.Units.Get(cutter) is { } c && UnitRules.HasTool(c, "axe")) Bare(); // took a stocked axe
                if (Maker() is { } m && maker == 0) maker = m.Id;
                // 0.47 (r47b): an automatic toolmaker takes other work while the material is on its way (other workshops of
                // earlier steps): the player puts him back, then he waits there.
                if (steps % 300 == 0 && maker != 0 && Maker() == null) _session.Actions.Send(new UnitOrderCommand(new List<long> { maker }, UnitOrder.Work, shop.X, shop.Z, Target: shop.Id));
                if (steps % 300 == 0 && _session.Units.Get(porter) is { Order: not UnitOrder.Carry, CarryCount: 0 } && porter != maker) SendPorter();
                if (maker == 0) return false;
                hidden |= _session.Units.Get(maker)?.Activity == UnitActivity.Inside && _session.Buildings.Get(shop.Id)?.Food?.Working == true;
                return done;
            }, 240);
            _session.Units.Changed -= OnPorter;
            if (!InGame) return;
            foreach (string w in wrong) GD.Print($"[mp] entrances39-front: {w}");
            if (!done) PrintUnits47("entrances39", maker, porter, cutter);
            GD.Print($"[mp] entrances39: turned Schießstand #{range.Id}: queued {queued}, archer trained {trained} at the gate {gate} ({where}); turned Werkzeugmacher #{shop.Id}: toolmaker #{maker}, carrier #{porter} fetched {fetched}, works inside {hidden}, brought {made ?? "-"} to the store {done}, shop door {doorOk}, store front {storeOk} ok={queued && trained && gate && fetched && hidden && done && doorOk && storeOk}");
        }
        catch (Exception e)
        {
            GD.Print($"[mp] entrances39: failed {e.Message} ok=False");
        }
        finally
        {
            if (InGame)
            {
                _session.Actions.Send(new JobPriorityCommand("build", 0));
                _session.Actions.Send(new JobPriorityCommand("craft", 0));
                if (archer > 0) _session.Actions.Send(new DebugTroopsCommand("clear"));
                if (cutter > 0) _session.Actions.Send(new UnitOrderCommand(new List<long> { cutter }, UnitOrder.Idle, _world.Player.WorldX, _world.Player.WorldZ));
            }
        }
    }
}
