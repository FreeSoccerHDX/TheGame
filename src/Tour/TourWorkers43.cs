using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.43 (agent E) worker and carrier fixes: the "Handwerk" priority, carrier places by the researched load, the no-way block.
public partial class Main
{
    /// <summary>
    /// Tour step "workers43": (1) the village window has a "Handwerk" row; "Sehr hoch" by click sets it, the carrier line reads
    /// "Träger x/y …"; (2) a weapon smith gets no worker with only "Bauen" on, one with "Handwerk"; (3) after the carry research
    /// a mill's 24 grain get ceil(24 / load) carriers (not three); (4) a pile inside a ring of chests is tried once and then
    /// blocked, not handed out every half second. Prints "[auto] workers43: … ok=…".
    /// </summary>
    async Task TourWorkers43(string dir)
    {
        var p = _world?.Player;
        var store = _session?.Village;
        const int team = VillageRules.DefaultTeam;
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null && VillageRules.TeamOf(b) == team);
        if (p == null || store == null || _authority == null || tc == null)
        {
            GD.Print("[auto] workers43: setup ok=False (no player, village, authority or town centre)");
            return;
        }
        var prios0 = JobRules.Keys.ToDictionary(k => k, k => JobRules.Priority(store.JobsOf(team), JobRules.Parse(k).Value));
        var made = new List<Building>();
        var units = new List<long>();
        var techs = new List<string>();
        ItemPile pile = null;
        VillageWindow window = null;
        var tf = tc.GetFootprint();
        Building Spawn(string defId, int x, int z)
        {
            var b = _authority.Buildings.Add(new Building { Def = defId, X = x, Z = z, Team = BuildingDatabase.Get(defId)?.Id == "building.chest" ? 0 : team });
            _authority.Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), 0));
            made.Add(b);
            return b;
        }
        (int X, int Z) Spot(string defId, double dx, double dz)
        {
            var o = OpenGround(BuildingDatabase.Get(defId), tf.CenterX + dx, tf.CenterZ + dz, 6, 120, noUnits: true) ?? (tf.CenterX + dx, tf.CenterZ + dz);
            return ((int)Math.Floor(o.X), (int)Math.Floor(o.Z));
        }
        try
        {
            if (_hud.Storage.IsOpen) _hud.Storage.Close();
            if (_hud.Inventory.IsOpen) _hud.Inventory.Close();
            _authority.ClearEnemies();
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            _session.Actions.Send(new TransportCommand(TransportCommand.Count, Value: -1));

            // 1) The village window: a "Handwerk" row, "Sehr hoch" by click; the carrier line.
            _world.TeleportPlayer(tf.CenterX, tf.Z0 + tf.D + 1.2);
            await Wait(0.4);
            UseBuildingNow(tc);
            await Frames(3);
            window = VillageWindow.Find(_hud);
            if (window != null) Click(window.TabRect(VillageWindow.TabWork).GetCenter());
            await Frames(4);
            var craftButton = window?.FindChild($"Job_{JobRules.KeyOf(JobCategory.Craft)}_{JobRules.VeryHigh}", true, false) as Button;
            if (craftButton != null)
            {
                for (Node n = craftButton; n != null; n = n.GetParent())
                    if (n is ScrollContainer sc) sc.EnsureControlVisible(craftButton);
                await Frames(2);
                Click(craftButton.GetGlobalRect().GetCenter());
            }
            bool craftSet = await WaitFor(() => _authority.JobPriority(team, JobCategory.Craft) == JobRules.VeryHigh, 3);
            await Wait(0.6);
            string porters = window?.PortersText ?? "";
            await Shot(dir, "workers43_jobs");
            bool ok1 = craftButton != null && craftSet && porters.StartsWith("Träger ") && porters.Contains('/');
            GD.Print($"[auto] workers43: Handwerk row {craftButton != null}, set by click {craftSet}, carriers '{porters.Split('\n')[0]}' ok={ok1}");
            window?.Close();

            // 2) The weapon smith is "Handwerk": not staffed with only "Bauen" on, staffed with "Handwerk".
            var (sx, sz) = Spot(WeaponRules.Smith, -16, 14);
            var smith = Spawn(WeaponRules.Smith, sx, sz);
            var smf = smith.GetFootprint();
            _world.TeleportPlayer(smf.CenterX, smf.Z0 - 4);
            _authority.SetJobPriorities(team, JobRules.OffPriorities.ToDictionary(kv => kv.Key, kv => kv.Key == "build" ? JobRules.VeryHigh : 0));
            for (int i = 0; i < 2; i++) units.Add(_authority.SpawnWorker(team, smf.CenterX + i, smf.Z0 - 2.5));
            bool Staffed() => _authority.Units.All.Any(u => u.Order == UnitOrder.Work && u.Target == smith.Id);
            bool buildOnly = !await WaitFor(Staffed, 9);
            _authority.SetJobPriorities(team, JobRules.OffPriorities.ToDictionary(kv => kv.Key, kv => kv.Key == "craft" ? JobRules.VeryHigh : 0));
            bool craftStaffs = await WaitFor(Staffed, 20);
            bool ok2 = buildOnly && craftStaffs;
            GD.Print($"[auto] workers43: weapon smith with only Bauen staffed {!buildOnly}, with Handwerk {craftStaffs} ok={ok2}");

            // 3) Carrier places by the researched load: a mill's 24 grain.
            foreach (var t in TechDatabase.All.Where(t => t.Effects.Any(e => e.Modifier == TechRules.KeyCarry)))
                if (!_authority.Tech.Team(team).Researched.Contains(t.Id))
                {
                    _authority.Tech.Team(team).Researched.Add(t.Id);
                    techs.Add(t.Id);
                }
            _authority.Tech.Raise(team);
            int cap = _authority.WorkerCarryCapacity(team);
            _authority.Handle(NetConst.HostNetId, new DebugGrantCommand("item.grain", 120));
            var (mx, mz) = Spot(FoodRules.Mill, 16, 14);
            var mill = Spawn(FoodRules.Mill, mx, mz);
            var mf = mill.GetFootprint();
            _world.TeleportPlayer(mf.CenterX, mf.Z0 - 4);
            int need = BuildingDatabase.Get(FoodRules.Mill).Inputs.Where(i => i.Item == "item.grain").Sum(i => i.Amount) - GameAuthority.StoredCount(mill, "item.grain");
            int slots = (need + cap - 1) / cap, oldSlots = (need + UnitRules.CarryCapacity - 1) / UnitRules.CarryCapacity;
            var sent = new HashSet<long>();
            void OnJob(Unit u, JobCategory c)
            {
                if (c == JobCategory.Transport && u.Target == mill.Id && u.Want == "item.grain") sent.Add(u.Id);
            }
            _authority.JobAssigned += OnJob;
            _authority.SetJobPriorities(team, JobRules.OffPriorities.ToDictionary(kv => kv.Key, kv => kv.Key == "transport" ? JobRules.VeryHigh : 0));
            for (int i = 0; i < 6; i++) units.Add(_authority.SpawnWorker(team, mf.CenterX - 3 + i, mf.Z0 - 3));
            await WaitFor(() => sent.Count > 0, 20);
            await Wait(1.5); // the same scan and the next ones
            _authority.JobAssigned -= OnJob;
            bool ok3 = cap >= 2 * UnitRules.CarryCapacity && sent.Count >= 1 && sent.Count <= slots && slots < oldSlots;
            GD.Print($"[auto] workers43: load {cap} after research, {need} grain: {sent.Count} carriers sent (places {slots}, with the base load {oldSlots}) ok={ok3}");

            // 4) A pile in a ring of chests: tried once, then blocked for the worker.
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            var (rx, rz) = Spot(VillageRules.TownCenter, 0, -22);
            int cx = rx + 3, cz = rz + 3;
            for (int i = -3; i <= 3; i++)
                foreach (var (x, z) in new[] { (cx + i, cz - 3), (cx + i, cz + 3), (cx - 3, cz + i), (cx + 3, cz + i) })
                    if (!made.Any(b => b.X == x && b.Z == z)) Spawn("building.chest", x, z);
            string item = new[] { "item.wood", "item.stone", "item.sticks" }.OrderByDescending(i => _authority.StorageFree(team, i)).First();
            pile = _authority.Piles.Drop(cx + 0.5, cz + 0.5, new[] { new ItemStack(item, 5) });
            _authority.Sink?.Broadcast(new PileUpsertEvent(pile.Clone(), 0));
            _world.TeleportPlayer(cx + 0.5, cz - 7);
            long hauler = _authority.SpawnWorker(team, cx + 0.5, cz - 6);
            units.Add(hauler);
            int given = 0, blocked = 0;
            long pileId = pile.Id;
            // 0.44 fix (chain transport,workers43): the block is per worker – idle workers of earlier steps each try the
            // pile once as well. So: per worker at most one try more than its blocks, and never more than two.
            var givenTo = new Dictionary<long, int>();
            var blockedFor = new Dictionary<long, int>();
            void OnHaul(Unit u, JobCategory c)
            {
                if (u.Order != UnitOrder.Haul || u.Target != pileId) return;
                given++;
                givenTo[u.Id] = givenTo.GetValueOrDefault(u.Id) + 1;
            }
            void OnBlock(Unit u, long target)
            {
                if (target != -pileId) return;
                blocked++;
                blockedFor[u.Id] = blockedFor.GetValueOrDefault(u.Id) + 1;
            }
            _authority.JobAssigned += OnHaul;
            _authority.NoWayBlocked += OnBlock;
            _authority.SetJobPriorities(team, JobRules.OffPriorities.ToDictionary(kv => kv.Key, kv => kv.Key == "transport" ? JobRules.VeryHigh : 0));
            await WaitFor(() => blocked > 0, 20);
            await Wait(12);
            _authority.JobAssigned -= OnHaul;
            _authority.NoWayBlocked -= OnBlock;
            await Shot(dir, "workers43_ring");
            bool perWorker = givenTo.All(kv => kv.Value <= blockedFor.GetValueOrDefault(kv.Key) + 1 && kv.Value <= 2);
            bool ok4 = blocked >= 1 && given >= 1 && perWorker;
            GD.Print($"[auto] workers43: pile in a ring of chests handed out {given}x to {givenTo.Count} workers (most {givenTo.Values.DefaultIfEmpty(0).Max()}x one), blocked {blocked}x ok={ok4}");

            GD.Print($"[auto] workers43: Handwerk {ok1 && ok2}, carrier places {ok3}, no-way block {ok4} ok={ok1 && ok2 && ok3 && ok4}");
        }
        catch (Exception e)
        {
            GD.Print($"[auto] workers43: failed {e.Message} ok=False");
        }
        finally
        {
            window?.Close();
            foreach (long id in units) _authority.RemoveUnit(id);
            foreach (var b in made)
            {
                _authority.Buildings.Remove(b.Id);
                _authority.Sink?.Broadcast(new BuildingRemovedEvent(b.Id, 0));
            }
            if (pile != null && _authority.Piles.Get(pile.Id) != null)
            {
                _authority.Piles.Remove(pile.Id);
                _authority.Sink?.Broadcast(new PileRemovedEvent(pile.Id));
            }
            foreach (var t in techs) _authority.Tech.Team(team).Researched.Remove(t);
            if (techs.Count > 0) _authority.Tech.Raise(team);
            _authority.SetJobPriorities(team, prios0);
            _world.TeleportPlayer(tf.CenterX, tf.Z0 + tf.D + 1.2);
        }
    }

    /// <summary>0.43: the village window grew a row ("Handwerk"): scrolls the rules button fully into view, then clicks it.</summary>
    async Task ClickRulesButton(VillageWindow window)
    {
        if (window?.FindChild("RulesButton", true, false) is not Control b) return;
        for (Node n = b; n != null; n = n.GetParent())
            if (n is ScrollContainer sc) sc.EnsureControlVisible(b);
        await Frames(2);
        Click(b.GetGlobalRect().GetCenter());
    }
}
