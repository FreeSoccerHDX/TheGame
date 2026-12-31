using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.13 tool durability and worker inventory: the single-player tour step "tools" and the multiplayer step.
public partial class Main
{
    const string TourStoneAxe = "item.stone_axe";
    const string TourFlintAxe = "item.flint_axe";

    /// <summary>
    /// Tour step "tools" (after workers, village, jobs): a worker with an almost worn-out stone axe chops
    /// a tree near the town centre; the unit panel shows its tool and carry slots; the axe breaks, the
    /// worker fetches the flint axe from the stockpile and chops on with it. Then the hero's worn axe in
    /// the inventory (durability bar), its breaking and "Alles einlagern" with a spare axe.
    /// Prints "[auto] tools: … ok=…" lines.
    /// </summary>
    async Task TourTools(string dir)
    {
        var p = _world?.Player;
        var units = _world?.Units;
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null);
        if (p == null || units == null || _authority == null || tc == null)
        {
            GD.Print("[auto] tools: setup ok=False (no player, units, authority or town centre)");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        var me = NetConst.HostNetId;
        _authority.DropOffOverride = null;
        _authority.DepositOverride = null;
        string broke = null, taken = null, heroBroke = null;
        void OnBroke(Unit u, string item) => broke ??= item;
        void OnTaken(Unit u, string item) => taken ??= item;
        void OnHeroBroke(int netId, string item) => heroBroke ??= item;
        _authority.UnitToolBroke += OnBroke;
        _authority.UnitToolTaken += OnTaken;
        _authority.HeroToolBroke += OnHeroBroke;
        long id = 0;
        try
        {
            var tf = tc.GetFootprint();
            var tree = FindNode(tf.CenterX, tf.CenterZ, n => n.IsTree && !_session.Changes.IsDepleted(n.Id) && n.Scale > 0.8f, 120)
                       ?? FindNode(tf.CenterX, tf.CenterZ, n => n.IsTree && !_session.Changes.IsDepleted(n.Id), 200);
            if (tree == null)
            {
                GD.Print("[auto] tools: no tree near the town centre ok=False");
                return;
            }
            // Room for wood in the store (an earlier step may have filled it): the worker must not rest.
            int free = _authority.StorageFree(team, "item.wood");
            if (free < 40) _session.Village.Take(team, "item.wood", 40 - free);

            _world.TeleportPlayer(tree.X + 1.5, tree.Z + 6);
            _world.Rig.RotateTo(0f);
            _world.Rig.ZoomTo(14f, 50f);
            _world.Rig.SnapToTarget();
            await Wait(0.8);
            await WaitUntil(() => _world.Terrain.IsSettled, 20);

            // 1) A worker with an almost worn-out stone axe; a flint axe waits in the stockpile.
            id = _authority.SpawnWorker(team, tree.X + 0.5, tree.Z + 3.0);
            var u = _session.Units.Get(id);
            _authority.Handle(me, new DebugWearCommand(id, 0, TourStoneAxe, ToolWear.Max(TourStoneAxe) - 3));
            int flint0 = _session.Village.Count(team, TourFlintAxe);
            _authority.Handle(me, new DebugGrantCommand(TourFlintAxe, 1));
            units.Select(new[] { id });
            await Wait(0.6);
            var panel = units.Panel;
            bool panelOk = panel.InventoryVisible && panel.ToolSlots[0].Item == TourStoneAxe && panel.ToolSlots[0].Caption == $"3/{ToolWear.Max(TourStoneAxe)}"
                           && panel.ToolSlots[1].Item == "item.stone_pickaxe" && panel.CarrySlots.All(s => s.Item == null);
            await Shot(dir, "tools_worker_panel");
            GD.Print(Inv($"[auto] tools: worker #{id} selected, panel '{panel.PanelText}' ok={panelOk && u != null && u.Tool0 == TourStoneAxe && u.Wear0 == ToolWear.Max(TourStoneAxe) - 3}"));

            // 2) Chop: the axe breaks after three strikes, the worker fetches the flint axe and chops on.
            _session.Actions.Send(new UnitOrderCommand(new List<long> { id }, UnitOrder.Gather, tree.X, tree.Z, tree.Id));
            bool sawFetching = false, sawBare = false;
            bool fetched = await WaitFor(() =>
            {
                sawFetching |= u.Fetching;
                sawBare |= u.Tool0 == null;
                return u.Tool0 == TourFlintAxe;
            }, 90);
            GD.Print(Inv($"[auto] tools: axe broke {broke ?? "-"}, bare hands {sawBare}, fetching {sawFetching}, took {taken ?? "-"}, stockpile flint axes {flint0 + 1} -> {_session.Village.Count(team, TourFlintAxe)} ok={fetched && broke == TourStoneAxe && sawFetching && taken == TourFlintAxe && _session.Village.Count(team, TourFlintAxe) == flint0}"));
            _world.Rig.ZoomTo(9f, 45f);
            bool wearing = await WaitFor(() => u.Wear0 > 0, 60);
            await Wait(0.5);
            await Shot(dir, "tools_worker_flint");
            GD.Print(Inv($"[auto] tools: back at work with the flint axe, wear {u.Wear0}, job '{UnitRules.JobText(u)}', panel '{panel.PanelText}' ok={wearing && u.Order == UnitOrder.Gather && panel.ToolSlots[0].Item == TourFlintAxe}"));
            units.Select(null);

            // 3) The hero's worn axe in the inventory: durability bar and tooltip; then it breaks.
            _world.TeleportPlayer(tree.X + 1.5, tree.Z + 6);
            _authority.Handle(me, new DebugWearCommand(0, 0, TourStoneAxe, 110));
            var inv = _session.Inventory;
            await WaitFor(() => inv.Gear(GearRules.Axe).Wear > 0, 3); // 0.34: the hero's axe is in his gear slot
            var gearAxe = inv.Gear(GearRules.Axe);
            string axeItem = gearAxe.IsEmpty ? null : gearAxe.Item;
            int left = axeItem != null ? ToolWear.Left(axeItem, gearAxe.Wear) : -1;
            _hud.Inventory.Open(inv);
            await Wait(0.6);
            await Shot(dir, "tools_inventory");
            CloseWindows49();
            GD.Print(Inv($"[auto] tools: hero's {axeItem} has {left}/{ToolWear.Max(axeItem)} left, '{ToolWear.Text(axeItem, gearAxe.Wear)}' ok={axeItem != null && left > 0 && left < ToolWear.Max(axeItem)}"));

            _authority.Handle(me, new DebugWearCommand(0, 0, TourStoneAxe, int.MaxValue)); // one strike left
            int axes0 = inv.CountWithGear(axeItem);
            var other = FindNode(p.WorldX, p.WorldZ, n => n.IsTree && !_session.Changes.IsDepleted(n.Id) && n.Id != tree.Id, 60) ?? tree;
            bool started = p.StartGathering(other);
            bool heroOk = await WaitFor(() => heroBroke != null, 30);
            if (p.IsGathering) p.StopGathering();
            await Wait(0.3);
            GD.Print(Inv($"[auto] tools: hero chops {other.Id}: started {started}, broke {heroBroke ?? "-"}, {axeItem} {axes0} -> {inv.CountWithGear(axeItem)} ok={heroOk && heroBroke == axeItem && inv.CountWithGear(axeItem) == axes0 - 1}"));

            // 4) "Alles einlagern" with two new stone axes: one goes into the stockpile, the hero keeps the other.
            // 0.34: the kept axe sits in the hero's axe slot; every unused axe in the bag is a spare.
            if (inv.Gear(GearRules.Axe).IsEmpty) _authority.Handle(me, new DebugGearCommand(GearRules.Axe, TourStoneAxe));
            inv.Add(TourStoneAxe, 2);
            int stock0 = _session.Village.Count(team, TourStoneAxe);
            int have0 = inv.CountWithGear(TourStoneAxe);
            int spare = Enumerable.Range(0, inv.SlotCount).Where(i => inv[i].Item == TourStoneAxe && VillageRules.IsSpareTool(inv, i)).Sum(i => inv[i].Count);
            var f = tc.GetFootprint();
            _world.TeleportPlayer(f.CenterX, f.Z0 + f.D + 1.2);
            await Wait(0.5);
            _session.Actions.Send(new VillageDepositCommand(tc.Id));
            await Wait(0.3);
            bool depOk = spare >= 1 && _session.Village.Count(team, TourStoneAxe) == stock0 + spare && inv.CountWithGear(TourStoneAxe) == have0 - spare && !inv.Gear(GearRules.Axe).IsEmpty;
            GD.Print(Inv($"[auto] tools: 'Alles einlagern' with {have0} stone axes: stockpile {stock0} -> {_session.Village.Count(team, TourStoneAxe)}, hero keeps {inv.CountWithGear(TourStoneAxe)} (axe slot {inv.Gear(GearRules.Axe).Item ?? "-"}) ok={depOk}"));
        }
        catch (Exception e)
        {
            GD.Print($"[auto] tools: failed {e.Message} ok=False");
        }
        finally
        {
            _authority.UnitToolBroke -= OnBroke;
            _authority.UnitToolTaken -= OnTaken;
            _authority.HeroToolBroke -= OnHeroBroke;
            units?.Select(null);
            if (id > 0 && _session.Units.Get(id) is { } w) _authority.OrderUnits(me, new UnitOrderCommand(new List<long> { id }, UnitOrder.Idle, w.X, w.Z));
        }
    }

    /// <summary>
    /// Multiplayer step "tools" (role a/walk): a worker with an almost worn-out axe chops a tree; it breaks,
    /// the worker fetches a flint axe from the stockpile (granted by debug command) — seen through the
    /// mirror. Then the hero's own axe breaks (debug wear, real strikes) and a new one is given back.
    /// </summary>
    async Task MpTools()
    {
        var p = _world.Player;
        var store = _session.Units;
        bool Standing(ResourceNode n) => n.IsTree && !_session.Changes.IsDepleted(n.Id);
        var tree = FindNode(p.WorldX, p.WorldZ, n => Standing(n) && n.Scale > 0.8f, 60) ?? FindNode(p.WorldX, p.WorldZ, Standing, 60);
        if (tree == null)
        {
            GD.Print("[mp] tools: no tree within 60 m ok=False");
            return;
        }
        int team = VillageRules.DefaultTeam;
        // An own worker nearby (the population and the village checks of other steps stay as they are); spawn one only if there is none.
        var u = store.All.Where(x => x.Team == team && Dist(x.X, x.Z, p.WorldX, p.WorldZ) < 50).OrderBy(x => Dist(x.X, x.Z, p.WorldX, p.WorldZ)).FirstOrDefault();
        if (u == null)
        {
            var known = store.All.Select(x => x.Id).ToHashSet();
            _session.Actions.Send(new DebugSpawnWorkersCommand(1, tree.X + 0.5, tree.Z + 3.0));
            await WaitFor(() => !InGame || store.All.Any(x => !known.Contains(x.Id)), 10);
            u = store.All.Where(x => !known.Contains(x.Id)).OrderBy(x => x.Id).FirstOrDefault();
        }
        if (!InGame || u == null)
        {
            GD.Print("[mp] tools: no worker spawned ok=False");
            return;
        }
        // 0.46 fix (r46a/r46d): the tree nearest to the worker, back to full wood. The step "workers" had already cut the
        // nearest tree down to one unit: its last strike felled it, the worker took the flint axe at the drop-off (no trip,
        // no Fetching) or the axe never broke, and with no wood left the new axe was never used.
        tree = FindNode(u.X, u.Z, n => Standing(n) && n.Scale > 0.8f && Dist(n.X, n.Z, p.WorldX, p.WorldZ) < 60, 60) ?? tree;
        _session.Actions.Send(new DebugInterestCommand("reset", tree.X, tree.Z, Node: tree.Id));
        await WaitFor(() => !InGame || !_session.Changes.TryGet(tree.Id, out _), 10);
        // 0.49: axes of earlier steps out of the store, so that the granted one is the one he takes (they come back at the end).
        var parked = ItemDatabase.All.Where(d => d.ToolClass == "axe" && _session.Village.Count(team, d.Id) > 0).Select(d => (d.Id, N: _session.Village.Count(team, d.Id))).ToList();
        foreach (var (axeId, n) in parked) _session.Actions.Send(new DebugGrantCommand(axeId, -n));
        await WaitFor(() => !InGame || parked.All(x => _session.Village.Count(team, x.Id) == 0), 10);
        if (!InGame) return;
        int flint0 = _session.Village.Count(team, TourFlintAxe);
        _session.Actions.Send(new DebugGrantCommand(TourFlintAxe, 1));
        _session.Actions.Send(new DebugWearCommand(u.Id, 0, TourStoneAxe, ToolWear.Max(TourStoneAxe) - 2));
        bool worn = await WaitFor(() => !InGame || (u.Tool0 == TourStoneAxe && u.Wear0 == ToolWear.Max(TourStoneAxe) - 2), 10);
        _session.Actions.Send(new UnitOrderCommand(new List<long> { u.Id }, UnitOrder.Gather, tree.X, tree.Z, tree.Id));
        bool sawBare = false, sawFetching = false;
        bool Watch()
        {
            sawBare |= u.Tool0 == null;
            sawFetching |= u.Fetching;
            return u.Tool0 == TourFlintAxe;
        }
        // Two phases with a limit each: walking there and chopping until the axe breaks, then the way to the stockpile
        // (r46b: the walk took 82 s, the fetch 15 s, together over the old single 90 s).
        await WaitFor(() => !InGame || Watch() || sawBare, 90);
        bool fetched = await WaitFor(() => !InGame || Watch(), 90);
        if (!InGame) return;
        // The new axe must be used. A tree felled meanwhile (another worker) gets the worker a new one.
        if (fetched && u.Wear0 == 0 && _session.Changes.IsDepleted(tree.Id)
            && FindNode(u.X, u.Z, n => Standing(n) && n.Id != tree.Id, 60) is { } next)
            _session.Actions.Send(new UnitOrderCommand(new List<long> { u.Id }, UnitOrder.Gather, next.X, next.Z, next.Id));
        bool wearing = await WaitFor(() => !InGame || u.Wear0 > 0, 90);
        // From the stockpile: the stock went down by the granted axe and it is in the worker's slot. Taken on a trip
        // (Fetching) or while unloading at the drop-off (GameAuthority.ToolsAtDropOff) – both are the game's way.
        GD.Print(Inv($"[mp] tools: worker #{u.Id} tree={tree.Id} worn={worn} broke={sawBare} fetched={fetched} via={(sawFetching ? "trip" : "drop-off")} tool0={u.Tool0 ?? "-"} wear0={u.Wear0} stock={flint0 + 1}->{_session.Village.Count(team, TourFlintAxe)} at=({u.X:0.0},{u.Z:0.0}) goal=({u.GoalX:0.0},{u.GoalZ:0.0}) order={u.Order} doing={u.Activity} node={u.Node} full={u.NoDropOff} carry={u.CarryCount} ok={worn && fetched && sawBare && wearing && _session.Village.Count(team, TourFlintAxe) == flint0}"));
        _session.Actions.Send(new UnitOrderCommand(new List<long> { u.Id }, UnitOrder.Idle, u.X, u.Z));
        foreach (var (axeId, n) in parked) _session.Actions.Send(new DebugGrantCommand(axeId, n));

        // The hero's own axe: one strike left, then real strikes break it.
        var inv = _session.Inventory;
        _session.Actions.Send(new DebugWearCommand(0, 0, TourStoneAxe, int.MaxValue));
        await WaitFor(() => !InGame || inv.Gear(GearRules.Axe).Wear > 0, 10); // 0.34: the axe is in the hero's gear slot
        string axe = inv.Gear(GearRules.Axe).IsEmpty ? null : inv.Gear(GearRules.Axe).Item;
        int axes0 = axe == null ? 0 : inv.CountWithGear(axe);
        var other = FindNode(p.WorldX, p.WorldZ, n => n.IsTree && !_session.Changes.IsDepleted(n.Id) && n.Id != tree.Id, 60) ?? tree;
        bool started = p.StartGathering(other);
        bool broke = await WaitFor(() => !InGame || (axe != null && inv.CountWithGear(axe) < axes0), 30);
        if (p.IsGathering) p.StopGathering();
        if (!InGame) return;
        GD.Print(Inv($"[mp] tools: hero axe {axe ?? "-"} started={started} broke={broke && axe != null && inv.CountWithGear(axe) < axes0} count {axes0}->{(axe == null ? 0 : inv.CountWithGear(axe))} ok={broke && axe != null && inv.CountWithGear(axe) < axes0}"));
        if (inv.Gear(GearRules.Axe).IsEmpty) _session.Actions.Send(new DebugWearCommand(0, 0, TourStoneAxe, 0)); // a new axe for the later steps
        await WaitFor(() => !InGame || !inv.Gear(GearRules.Axe).IsEmpty, 5);
    }

    /// <summary>Observer side: logs the tool slots of every unit when they change ("[mp] unit-tools …").</summary>
    void MpWatchTools()
    {
        var store = _session.Units;
        var last = new Dictionary<long, string>();
        string Text(Unit u) => $"tool0={u.Tool0 ?? "-"} wear0={u.Wear0} tool1={u.Tool1 ?? "-"} wear1={u.Wear1} fetching={u.Fetching}";
        foreach (var u in store.All.OrderBy(u => u.Id))
        {
            last[u.Id] = Text(u);
            GD.Print($"[mp] unit-tools= #{u.Id} {last[u.Id]}");
        }
        store.Changed += u =>
        {
            string t = Text(u);
            if (last.TryGetValue(u.Id, out var old) && old == t) return;
            // Wear alone changes with every strike: only log tool changes, fetching and the first wear.
            bool toolsChanged = old == null || !old.StartsWith($"tool0={u.Tool0 ?? "-"} ") || !old.Contains($"tool1={u.Tool1 ?? "-"} ") || !old.EndsWith($"fetching={u.Fetching}");
            last[u.Id] = t;
            if (toolsChanged) GD.Print($"[mp] unit-tools~ #{u.Id} {t}");
        };
    }
}
