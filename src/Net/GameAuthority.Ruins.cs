using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// Destroyed buildings (rules, texts and the store: src/Game/Ruins.cs). A building that enemies beat down to 0 is removed
// like a torn-down one; a village building leaves a ruin. Nothing is lost for good: whoever was inside comes out, queued
// training is refunded, its contents lie beside it, and a fallen store leaves half of the stock it had room for as piles.
// RebuildRuinCommand pays half the price and puts an ordinary site where the ruin was; anything built over a ruin clears it.
public sealed partial class GameAuthority
{
    /// <summary>A building fell: its ruin (null = it just vanished) (tests, logs).</summary>
    public event Action<Building, Ruin> BuildingFell;
    /// <summary>A ruin was rebuilt (true) or cleared (false) (tests, logs).</summary>
    public event Action<Ruin, bool> RuinDone;

    RuinStore Ruins => Buildings.Ruins;
    BuildingStore _ruinsHooked;

    void HookRuins()
    {
        if (ReferenceEquals(_ruinsHooked, Buildings)) return;
        if (_ruinsHooked != null) _ruinsHooked.Added -= ClearRuinsUnder;
        _ruinsHooked = Buildings;
        if (Buildings != null) Buildings.Added += ClearRuinsUnder;
    }

    /// <summary>Whatever is built over a ruin clears it.</summary>
    void ClearRuinsUnder(Building b)
    {
        if (b.Level != 0 || Ruins.All.Count == 0) return;
        var f = b.GetFootprint();
        foreach (var r in Ruins.All.Where(r => r.Footprint.Overlaps(f)).ToList()) RemoveRuin(r);
    }

    void RemoveRuin(Ruin r)
    {
        if (Ruins.Remove(r.Id)) Sink?.Broadcast(new RuinEvent(r.Id, null));
    }

    /// <summary>Everybody inside or employed there comes out alive.</summary>
    void LeaveFallen(Building b)
    {
        foreach (var u in Units.All.ToList())
        {
            if (u.Target != b.Id && u.Home != b.Id) continue;
            if (u.Order == UnitOrder.Attack) continue; // a unit id
            bool inside = u.Activity == UnitActivity.Inside;
            if (!inside && u.Order is not (UnitOrder.Work or UnitOrder.Build)) continue;
            _mineJobs.Remove(u.Id);
            _alarmGuards.Remove(u.Id);
            if (MilitaryRules.IsSoldier(u)) TroopIdle(u);
            else SetIdle(u);
            _unitsDirty.Add(u.Id);
        }
    }

    /// <summary>The stock a fallen store held: its share of the room times RuinRules.DropShare leaves the stockpile and lies there.</summary>
    List<ItemStack> StoreLoss(Building b, BuildingDef def, int team)
    {
        var lost = new List<ItemStack>();
        if (Village?.Of(team) is not { } stock || b.Construction != null || !StoreRules.IsStore(def)) return lost;
        var keys = new List<string>();
        foreach (var (item, count) in stock.ToList())
        {
            if (count <= 0 || ItemDatabase.Get(item) == null) continue;
            int without = TechRules.StorageCapacity(Buildings.All, Tech, team, item); // the store is already gone
            int with = TechRules.StorageCapacity(Buildings.All.Append(b), Tech, team, item);
            if (with <= without || with <= 0) continue;
            int n = (int)Math.Floor(count * (1 - (double)without / with) * RuinRules.DropShare);
            if (n <= 0) continue;
            int taken = Village.Take(team, item, n);
            if (taken <= 0) continue;
            lost.Add(new ItemStack(item, taken));
            keys.Add(item);
        }
        if (keys.Count > 0) SyncVillage(team, keys.ToArray());
        return lost;
    }

    void DestroyBuilding(Building b, BuildingDef def)
    {
        HookRuins();
        int team = VillageRules.TeamOf(b);
        var f = b.GetFootprint(def);
        LeaveFallen(b);
        _demolishBy.Remove(b.Id);
        _demolishWork.Remove(b.Id);
        Buildings.Remove(b.Id);
        _dirtyBuildings.Remove(b.Id);
        Sink?.Broadcast(new BuildingRemovedEvent(b.Id, 0));
        Events?.Publish(new BuildingRemoved(0, b.Id, b.Def));
        var keys = new List<string>();
        if (b.Training?.Queued > 0 && def?.TrainCost != null) RefundCost(b, team, def.TrainCost, b.Training.Queued, keys);
        RefundTroops(b, team, keys);
        if (keys.Count > 0) SyncVillage(team, keys.ToArray());
        var rest = new List<ItemStack>();
        foreach (var s in b.Storage ?? new List<SlotData>())
            if (s != null && !string.IsNullOrEmpty(s.Item) && s.Count > 0) rest.Add(new ItemStack(s.Item, s.Count));
        rest.AddRange(StationContents(b));
        rest.AddRange(StoreLoss(b, def, team));
        if (rest.Count > 0) DropGoods(f.CenterX, f.Z1 + 1, rest);
        foreach (var key in _repairOwed.Keys.Where(k => k.Item1 == b.Id).ToList()) _repairOwed.Remove(key);
        _towerStates.Remove(b.Id);
        SyncPopulation(team, force: false);
        Ruin ruin = null;
        if (RuinRules.LeavesRuin(b, def))
        {
            ruin = Ruins.Add(RuinRules.Of(b, Changes.Now));
            Sink?.Broadcast(new RuinEvent(ruin.Id, ruin.Clone(), Fresh: true));
        }
        DefenseNotice($"destroyed:{VillageRules.TeamOf(b)}:{b.Def}", string.Format(ruin != null ? RuinRules.TextFallen : DefenseRules.TextDestroyed, def?.Name ?? b.Def), VillageRules.TeamOf(b), WarningRules.KindDestroyed, b);
        BuildingFell?.Invoke(b, ruin);
    }

    // ---------------------------------------------------------------- commands

    bool HandleRuins(int netId, Player p, GameCommand command)
    {
        if (command is not RuinCommand c) return false;
        HookRuins();
        int team = TeamOf(netId);
        var list = c.Id == 0 ? Ruins.All.Where(r => r.Of.Team == team).OrderBy(r => r.Id).ToList() : Ruins.Get(c.Id) is { } one ? new List<Ruin> { one } : new List<Ruin>();
        if (list.Count == 0)
        {
            if (c.Id != 0) Sink?.Send(netId, new RuinEvent(c.Id, null)); // the sender's mirror is out of date
            return true;
        }
        if (!TeamRules.CanControl(team, list[0].Of.Team))
        {
            BuildRejected(netId, RuinRules.TextNotOwn);
            return true;
        }
        if (c.Rebuild && LandProblem(netId, list[0].Of.X, list[0].Of.Z) is { } land) // 0.49
        {
            BuildRejected(netId, land);
            return true;
        }
        foreach (var r in list)
        {
            if (c.Rebuild)
            {
                if (RebuildRuin(netId, p, r) is not { } problem) continue;
                BuildRejected(netId, problem);
                break; // the material is short: the rest waits
            }
            RemoveRuin(r);
            RuinDone?.Invoke(r, false);
        }
        return true;
    }

    /// <summary>Pays half the price and places the site; returns why not, or null.</summary>
    string RebuildRuin(int netId, Player p, Ruin r)
    {
        var def = BuildingDatabase.Get(r.Of.Def);
        if (def == null) return BuildRules.TextNoRoom;
        int team = r.Of.Team;
        if (CastleRules.LimitProblem(def, team, Buildings.All) is { } limit) return limit; // 0.45
        var positions = _players.Values.Select(o => (o.X, o.Z)).ToList();
        if (PlacementProblem(def, r.Of.X, r.Of.Z, r.Of.Rotation, GroundAt, Nodes, Changes, Buildings, positions) is { } problem) return problem;
        var cost = RuinRules.Cost(def);
        if (PayRules.Plan(cost, PaySource.Of(Village, team, p.Inventory)) is not { } plan)
            return $"{BuildRules.TextMissing}: {VillageRules.CostText(cost)}";
        TakePlan(0, team, p.Inventory, plan);
        var b = r.Of.Clone();
        b.Construction = SiteFor(def) ? 0f : null;
        b.Rebuilt = true;
        if (def.StorageSlots > 0) b.Storage = Enumerable.Range(0, def.StorageSlots).Select(i => new SlotData { Slot = i, Item = "", Count = 0 }).ToList();
        Buildings.Add(b); // clears the ruin
        StepUnitsOutOf(b);
        Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), netId));
        Events?.Publish(new BuildingPlaced(netId, b.Id, b.Def));
        SyncInventory(netId, p);
        if (b.Construction != null) OnSitePlaced(b);
        RuinDone?.Invoke(r, true);
        return null;
    }
}
