using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using static System.FormattableString;

namespace Gnomeworks;

// 0.45 handcarts: tour step "handcart45" and the multiplayer group "handcart45" (host "hc5a", guest "hc5b").
public partial class Main
{
    bool _handcart45Done;

    Building SpawnNow45(string def, double x, double z, List<Building> made)
    {
        var o = OpenGround(BuildingDatabase.Get(def), x, z, 6, 160, noUnits: true) ?? (x, z);
        var b = _authority.Buildings.Add(new Building { Def = def, X = (int)Math.Floor(o.X), Z = (int)Math.Floor(o.Z), Team = VillageRules.DefaultTeam });
        _authority.Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), 0));
        made?.Add(b);
        return b;
    }

    /// <summary>
    /// Tour step "handcart45": two carriers, two carts and a mill about 30 m from the town centre. The carriers take the
    /// carts themselves and bring 30 grain at once ("handcart45_grain", "handcart45_wood" show the carts with their load), the
    /// village window says "Handkarren: 2 im Einsatz, 0 im Lager" ("handcart45_window"); without carriers both lie in the stock
    /// again. Prints "[auto] handcart45: … ok=…".
    /// </summary>
    async Task TourHandcart45(string dir)
    {
        const int team = VillageRules.DefaultTeam;
        var store = _session?.Village;
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null && VillageRules.TeamOf(b) == team);
        if (_world?.Player == null || store == null || _authority == null || tc == null)
        {
            GD.Print("[auto] handcart45: setup ok=False (no player, village, authority or town centre)");
            return;
        }
        var prios0 = JobRules.Keys.ToDictionary(k => k, k => JobRules.Priority(store.JobsOf(team), JobRules.Parse(k).Value));
        var tech = _authority.Tech.Team(team);
        bool had = tech.Researched.Contains(CartRules.Tech);
        var made = new List<Building>();
        var units = new List<long>();
        VillageWindow window = null;
        var tf = tc.GetFootprint();
        try
        {
            if (_hud.Storage.IsOpen) _hud.Storage.Close();
            if (_hud.Inventory.IsOpen) _hud.Inventory.Close();
            _authority.ClearEnemies();
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            if (!had) tech.Researched.Add(CartRules.Tech);
            _authority.Tech.Raise(team);
            store.Take(team, CartRules.Item, 999);
            _authority.VillageDeposit(team, CartRules.Item, 2);
            foreach (var (item, n) in new[] { (FoodRules.Grain, 90), ("item.wood", 60), (FoodRules.Bread, 40) })
                if (store.Count(team, item) < n) _authority.VillageDeposit(team, item, n - store.Count(team, item));
            int grain = store.Count(team, FoodRules.Grain);

            // 1) Carriers take the carts and carry three loads at once; the carts are drawn with the load on them.
            var mill = SpawnNow45(FoodRules.Mill, tf.CenterX + 30, tf.CenterZ + 12, made);
            _world.TeleportPlayer(tf.CenterX, tf.Z0 + tf.D + 2);
            for (int i = 0; i < 3; i++) units.Add(_authority.SpawnWorker(team, tf.CenterX - 2 + i, tf.Z0 + tf.D + 3));
            _session.Actions.Send(new TransportCommand(TransportCommand.Count, Value: 2));
            _authority.SetJobPriorities(team, JobRules.OffPriorities.ToDictionary(kv => kv.Key, kv => kv.Key == "transport" ? JobRules.VeryHigh : 0));
            int normal = _authority.WorkerCarryCapacity(team), most = 0, total = -1;
            Unit Loaded(string item) => _session.Units.All.Where(u => u.Cart && u.Carry == item && u.CarryCount > normal).OrderByDescending(u => u.CarryCount).FirstOrDefault();
            async Task<bool> Photo(string item, string name)
            {
                if (!await WaitFor(() => Loaded(item) != null, 60)) return false;
                await Wait(0.9); // on his way
                var u = Loaded(item);
                if (u == null) return false;
                most = Math.Max(most, u.CarryCount);
                _world.TeleportPlayer(u.X + 1.8, u.Z + 1.8);
                _world.Rig.RotateTo(Mathf.Pi * 0.75f);
                _world.Rig.ZoomTo(7f, 28f);
                _world.Rig.SnapToTarget();
                await Wait(0.5);
                await Shot(dir, name);
                return _world.Units.CartsShown > 0 && _world.Units.CartLoadsShown > 0;
            }
            bool seen = await Photo(FoodRules.Grain, "handcart45_grain");
            total = store.Count(team, CartRules.Item) + _authority.CartsInUse(team);
            bool brought = await WaitFor(() => GameAuthority.StoredCount(mill, FoodRules.Grain) >= 20, 60);
            bool ok1 = seen && most > normal && brought && total == 2;
            GD.Print($"[auto] handcart45: load {most} with a cart (by hand {normal}), drawn {seen}, at the mill {brought}, stock {grain} grain, {total} carts in all ok={ok1}");

            // 2) Long goods on the cart: a pile of wood comes to the stock.
            // On free ground: with a tree or a building of an earlier step on the spot the carriers find no way to the pile.
            var (px, pz) = OpenGround(BuildingDatabase.Get("building.chest"), tf.CenterX - 24, tf.CenterZ + 16, 3, 40, noUnits: true) ?? (tf.CenterX - 24, tf.CenterZ + 16);
            var pile = _authority.Piles.Drop(px, pz, new[] { new ItemStack("item.wood", 30) });
            _authority.Sink?.Broadcast(new PileUpsertEvent(pile.Clone(), 0));
            bool wood = await Photo("item.wood", "handcart45_wood");
            if (!wood)
            {
                GD.Print($"[auto] handcart45: pile left {_authority.Piles.Get(pile.Id)?.Items?.Sum(i => i?.Count ?? 0) ?? 0}, wood {store.Count(team, "item.wood")} in stock, {_authority.Piles.All.Count()} piles, pile at {px - tf.CenterX:0}/{pz - tf.CenterZ:0}");
                foreach (var u in _session.Units.All.Where(u => u.Cart || u.Porter != 0))
                    GD.Print($"[auto] handcart45: #{u.Id} cart {u.Cart} {u.Order} {u.Source}->{u.Target} carries {u.CarryCount} {u.Carry}, no way to it for {_authority.PileBlockLeft(u.Id, pile.Id):0} s, at {u.X - tf.CenterX:0}/{u.Z - tf.CenterZ:0}: {UnitRules.JobText(u)}");
            }
            GD.Print($"[auto] handcart45: wood on a cart drawn {wood} ok={wood}");

            // 3) The village window counts them.
            _world.TeleportPlayer(tf.CenterX, tf.Z0 + tf.D + 1.2);
            await WaitFor(() => _authority.CartsInUse(team) == 2, 30);
            await Wait(0.3);
            UseBuildingNow(tc);
            await Frames(3);
            window = VillageWindow.Find(_hud);
            window?.ShowTab(VillageWindow.TabWork);
            await Wait(0.6);
            // 0.46: a carrier may end his trip just now: the line must follow the carts, whatever their number.
            string Line() => (window?.PortersText ?? "").Split('\n').FirstOrDefault(l => l.StartsWith("Handkarren")) ?? "-";
            bool ok3 = await WaitFor(() => _authority.CartsInUse(team) is var use && use > 0 && Line() == CartRules.Text(use, 2 - use, true), 20);
            string text = Line();
            for (Node n = window?.PorterMore; n != null; n = n.GetParent())
                if (n is ScrollContainer sc) sc.EnsureControlVisible(window.PorterMore);
            await Frames(3);
            await Shot(dir, "handcart45_window");
            GD.Print($"[auto] handcart45: village window '{text}' ok={ok3}");
            window?.Close();

            // 4) No carriers any more: the carts go back into the stock.
            _session.Actions.Send(new TransportCommand(TransportCommand.Count, Value: 0));
            bool back = await WaitFor(() => _authority.CartsInUse(team) == 0, 60);
            int stock = store.Count(team, CartRules.Item);
            bool ok4 = back && stock == 2;
            GD.Print($"[auto] handcart45: without carriers {stock} carts in the stock, given back {back} ok={ok4}");
            GD.Print($"[auto] handcart45: all ok={ok1 && wood && ok3 && ok4}");
        }
        catch (Exception e)
        {
            GD.Print($"[auto] handcart45: failed {e.Message} ok=False");
        }
        finally
        {
            window?.Close();
            _session.Actions.Send(new TransportCommand(TransportCommand.Count, Value: -1));
            foreach (long id in units) _authority.RemoveUnit(id);
            foreach (var b in made)
            {
                _authority.Buildings.Remove(b.Id);
                _authority.Sink?.Broadcast(new BuildingRemovedEvent(b.Id, 0));
            }
            store.Take(team, CartRules.Item, 999);
            if (!had) tech.Researched.Remove(CartRules.Tech);
            _authority.Tech.Raise(team);
            _authority.SetJobPriorities(team, prios0);
            _world.TeleportPlayer(tf.CenterX, tf.Z0 + tf.D + 1.2);
        }
    }

    // ---------------------------------------------------------------- multiplayer ("handcart45")

    /// <summary>
    /// MP group "handcart45": the host sets up a village with two carts, carriers and a mill. The guest sees two carriers with a
    /// cart (also drawn) and none in the stock; after the host wants no carriers he sees none in use and two in the stock.
    /// Prints "[mp] handcart45: host …" / "[mp] handcart45: guest …".
    /// </summary>
    async Task MpHandcart45(string role, IPlayerDirectory dir)
    {
        const int team = VillageRules.DefaultTeam;
        try
        {
            await WaitFor(() => !InGame || dir.Players.Count >= 2, 100);
            if (!InGame) return;
            await Wait(2);
            int Used() => _session.Units.All.Count(u => u.Cart && u.Team == team);
            int Stock() => _session.Village.Count(team, CartRules.Item);
            if (role == "hc5a")
            {
                var a = _authority;
                double hx = _world.Player.WorldX, hz = _world.Player.WorldZ;
                a.SetJobPriorities(team, JobRules.OffPriorities);
                var tc = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null) ?? SpawnNow45(VillageRules.TownCenter, hx + 8, hz, null);
                var f = tc.GetFootprint();
                SpawnNow45(FoodRules.Mill, f.CenterX + 18, f.CenterZ + 6, null);
                SpawnNow45(FoodRules.Mill, f.CenterX - 18, f.CenterZ + 6, null);
                a.Tech.Team(team).Researched.Add(CartRules.Tech);
                a.Tech.Raise(team);
                a.VillageDeposit(team, CartRules.Item, 2);
                a.VillageDeposit(team, FoodRules.Bread, 40);
                a.VillageDeposit(team, FoodRules.Grain, 100);
                for (int i = 0; i < 3; i++) a.SpawnWorker(team, f.CenterX - 2 + i, f.Z0 - 2);
                _session.Actions.Send(new TransportCommand(TransportCommand.Count, Value: 3));
                a.SetJobPriorities(team, JobRules.OffPriorities.ToDictionary(kv => kv.Key, kv => kv.Key == "transport" ? JobRules.VeryHigh : 0));
                bool used = await WaitFor(() => !InGame || a.CartsInUse(team) == 2 && Stock() == 0, 90);
                GD.Print($"[mp] handcart45: host carts in use {a.CartsInUse(team)}, stock {Stock()} ok={used && InGame}");
                await Wait(12); // the guest looks
                _session.Actions.Send(new TransportCommand(TransportCommand.Count, Value: 0));
                bool back = await WaitFor(() => !InGame || a.CartsInUse(team) == 0, 60);
                GD.Print($"[mp] handcart45: host without carriers in use {a.CartsInUse(team)}, stock {Stock()} ok={back && Stock() == 2}");
                await WaitFor(() => !InGame || dir.Players.Count < 2, 60);
            }
            else
            {
                bool seen = await WaitFor(() => !InGame || Used() == 2 && Stock() == 0, 120);
                bool drawn = await WaitFor(() => !InGame || _world.Units.CartsShown > 0, 10);
                var u = _session.Units.All.FirstOrDefault(x => x.Cart);
                GD.Print(Invariant($"[mp] handcart45: guest sees {Used()} carts in use ('{(u == null ? "-" : UnitRules.JobText(u))}'), stock {Stock()}, drawn {_world.Units.CartsShown} ok={seen && drawn && InGame}"));
                bool back = await WaitFor(() => !InGame || Used() == 0 && Stock() == 2, 90);
                GD.Print($"[mp] handcart45: guest after it {Used()} in use, stock {Stock()} ok={back && InGame}");
                await Wait(1);
            }
        }
        catch (Exception e)
        {
            GD.Print($"[mp] handcart45: failed {e.Message} ok=False");
        }
        finally
        {
            _handcart45Done = true;
        }
    }
}
