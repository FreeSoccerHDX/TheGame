using System;
using System.Collections.Generic;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.13 tool durability and worker tool slots.
//
// Tools (items with a "durability" in data/items.json) wear by one per harvested unit. The hero's
// best tool of the class (Inventory.BestToolSlot, the one the strike rate uses) wears in Strike; at
// its durability it breaks ("Steinaxt ist zerbrochen"). Workers carry fixed tool slots (Unit.Tool0
// = axe, Unit.Tool1 = pickaxe, a new worker gets the stone kit). A gatherer with a fitting tool works
// at the tool's speed and wears it per strike (coarse simulation: the batched strikes at once);
// without one it works at UnitRules.NoToolFactor. A gatherer without a fitting tool takes one from
// the team's stockpile when it unloads at a drop-off, and walks there for it (Unit.Fetching) when
// the stockpile has one — checked when the tool breaks and at most every UnitRules.ToolCheckSeconds
// while it works with bare hands (no per-tick search). Tools reach the stockpile through
// "Alles einlagern" (unused spare tools; the hero keeps his best tool of each class) or a deposit of
// that tool item. Tool slots go to clients in UnitUpsertEvent / the snapshot (Unit.ToolsData) only
// when they change; UnitPosesEvent is untouched.
public sealed partial class GameAuthority
{
    /// <summary>A worker's tool broke: unit, item (tests, logs).</summary>
    public event Action<Unit, string> UnitToolBroke;
    /// <summary>A worker took a tool from the stockpile: unit, item (tests, logs).</summary>
    public event Action<Unit, string> UnitToolTaken;
    /// <summary>The hero's tool broke: net id, item (tests, logs).</summary>
    public event Action<int, string> HeroToolBroke;

    IReadOnlyCollection<ItemDef> _toolDefsFor;
    readonly Dictionary<string, List<ItemDef>> _toolDefs = new();

    /// <summary>Tool items of a class, best (highest ToolPower) first; cached per item database.</summary>
    List<ItemDef> ToolDefs(string toolClass)
    {
        var all = ItemDatabase.All;
        if (!ReferenceEquals(all, _toolDefsFor))
        {
            _toolDefsFor = all;
            _toolDefs.Clear();
        }
        if (toolClass == null) return null;
        if (_toolDefs.TryGetValue(toolClass, out var list)) return list;
        list = new List<ItemDef>();
        foreach (var def in all)
            if (string.Equals(def.ToolClass, toolClass, StringComparison.OrdinalIgnoreCase)) list.Add(def);
        list.Sort((a, b) => b.ToolPower.CompareTo(a.ToolPower));
        _toolDefs[toolClass] = list;
        return list;
    }

    /// <summary>The best tool of a class in the team's stockpile, or null.</summary>
    public string StockTool(int team, string toolClass)
    {
        var list = ToolDefs(toolClass);
        if (list == null || Village == null) return null;
        foreach (var def in list)
            if (Village.Count(team, def.Id) > 0) return def.Id;
        return null;
    }

    /// <summary>The worker's tool for a class (its definition, cached in the brain), or null.</summary>
    static ItemDef UnitTool(Unit u, UnitBrain b, string toolClass)
    {
        int slot = UnitRules.ToolSlotOf(toolClass);
        string item = slot >= 0 ? u.ToolIn(slot) : null;
        if (item == null) return null;
        if (!ReferenceEquals(item, b.ToolItem) || b.ToolDef == null)
        {
            b.ToolItem = item;
            b.ToolDef = ItemDatabase.Get(item);
        }
        return b.ToolDef;
    }

    /// <summary>Seconds per strike of a worker on a node: with its tool's power, or slower with bare hands (then it may go for a tool).</summary>
    double UnitStrikeCycle(Unit u, UnitBrain b, ResourceDef def)
    {
        var tool = UnitTool(u, b, def?.ToolClass);
        double cycle = StrikeCycle(def, tool);
        if (tool != null || def?.ToolClass == null) return cycle;
        if (JobTime >= b.NextToolCheck)
        {
            b.NextToolCheck = JobTime + UnitRules.ToolCheckSeconds;
            if (UnitRules.ToolSlotOf(def.ToolClass) >= 0 && StockTool(u.Team, def.ToolClass) != null) Mark(u, () => u.Fetching = true);
        }
        return cycle / UnitRules.NoToolFactor;
    }

    /// <summary>Wears the worker's tool of a class by <paramref name="strikes"/>; it breaks at its durability (the worker looks for a new one at once).</summary>
    void WearUnitTool(Unit u, UnitBrain b, string toolClass, int strikes)
    {
        int slot = UnitRules.ToolSlotOf(toolClass);
        string item = slot >= 0 ? u.ToolIn(slot) : null;
        if (item == null || strikes <= 0) return;
        int wear = ToolWear.Apply(item, u.WearIn(slot), strikes);
        if (wear == u.WearIn(slot)) return;
        if (wear < 0)
        {
            u.SetTool(slot, null, 0);
            b.NextToolCheck = 0; // check the stockpile with the next strike
            UnitToolBroke?.Invoke(u, item);
        }
        else u.SetTool(slot, item, wear);
        _unitsDirty.Add(u.Id);
    }

    /// <summary>Takes the best tool of a class from the team's stockpile into the worker's empty slot; false if none.</summary>
    bool TakeToolFromStock(Unit u, string toolClass)
    {
        int slot = UnitRules.ToolSlotOf(toolClass);
        if (slot < 0 || u.ToolIn(slot) != null) return false;
        string item = StockTool(u.Team, toolClass);
        if (item == null || Village.Take(u.Team, item, 1) <= 0) return false;
        SyncVillage(u.Team, item);
        u.SetTool(slot, item, 0);
        _unitsDirty.Add(u.Id);
        UnitToolTaken?.Invoke(u, item);
        return true;
    }

    /// <summary>A gatherer unloading at a drop-off takes a missing tool for its work right there.</summary>
    void ToolsAtDropOff(Unit u)
    {
        if (u.Order != UnitOrder.Gather) return;
        string cls = UnitRules.ClassOf(u.GatherKind);
        if (!UnitRules.HasTool(u, cls)) TakeToolFromStock(u, cls);
        if (u.Fetching) Mark(u, () => u.Fetching = false);
    }

    /// <summary>Gather order, Fetching: walk to the nearest drop-off and take a tool; then back to work.</summary>
    void FetchToolStep(Unit u, UnitBrain b, double dt)
    {
        string cls = UnitRules.ClassOf(u.GatherKind);
        if (UnitRules.HasTool(u, cls))
        {
            Mark(u, () => u.Fetching = false);
            return;
        }
        var drop = CachedDropOff(u, b, out var f);
        if (drop == null)
        {
            Mark(u, () => u.Fetching = false);
            b.NextToolCheck = JobTime + UnitRules.ToolCheckSeconds;
            return;
        }
        if (f.DistanceTo(u.X, u.Z) <= UnitRules.BuildingReach)
        {
            StopWalking(b);
            u.Activity = UnitActivity.Idle;
            TakeToolFromStock(u, cls);
            Mark(u, () => u.Fetching = false);
            b.NextToolCheck = JobTime + UnitRules.ToolCheckSeconds;
            b.HasGoal = false;
            return;
        }
        var (sx, sz) = StandAt(u, f);
        if (Walk(u, b, sx, sz, 0.2, dt) == WalkResult.Failed)
        {
            Mark(u, () => u.Fetching = false);
            b.NextToolCheck = JobTime + UnitRules.ToolCheckSeconds;
        }
    }

    /// <summary>The hero's tool in a slot wears by one strike; a broken tool is announced. True when the inventory changed.</summary>
    bool WearHeroTool(int netId, Player p, int slot)
    {
        if (slot < 0 || !p.Inventory.WearSlot(slot, 1, out string broken)) return false;
        if (broken != null)
        {
            Sink?.Send(netId, new NoticeEvent(ToolWear.BrokenText(broken), true));
            HeroToolBroke?.Invoke(netId, broken);
        }
        return true;
    }

    /// <summary>DebugWearCommand (tests): sets a worker's tool slot or the wear of the hero's best tool.</summary>
    void DebugWear(int netId, DebugWearCommand c)
    {
        if (!AllowDebugCommands || c == null) return;
        if (c.UnitId > 0)
        {
            var u = Units.Get(c.UnitId);
            if (u == null || u.Team != TeamOf(netId) || c.Slot < 0 || c.Slot >= UnitRules.ToolSlots) return;
            u.SetTool(c.Slot, c.Item, c.Wear);
            Brain(u).NextToolCheck = 0;
            _unitsDirty.Add(u.Id);
            FlushUnits();
            return;
        }
        if (!_players.TryGetValue(netId, out var p) || ItemDatabase.Get(c.Item) is not { IsTool: true } def) return;
        int slot = p.Inventory.BestToolSlot(def.ToolClass);
        if (slot < 0)
        {
            p.Inventory.Add(def.Id, 1);
            slot = p.Inventory.BestToolSlot(def.ToolClass);
        }
        if (slot < 0) return;
        var data = p.Inventory.ToData();
        foreach (var s in data)
            if (s.Slot == slot) s.Wear = Math.Clamp(c.Wear, 0, Math.Max(0, ToolWear.Max(s.Item) - 1));
        p.Inventory.LoadData(data);
        SyncInventory(netId, p);
    }

    /// <summary>
    /// "Alles einlagern" (or a deposit of one tool item): unused tools go into the stockpile, but the
    /// hero keeps his best tool of every class. Adds to the lists of DepositAll.
    /// </summary>
    void DepositTools(int team, Player p, string only, List<ItemStack> moved, HashSet<string> keys, List<string> full)
    {
        var inv = p.Inventory;
        for (int i = 0; i < inv.SlotCount; i++)
        {
            var s = inv[i];
            if (s.IsEmpty || s.Wear != 0 || (only != null && s.Item != only)) continue;
            var def = ItemDatabase.Get(s.Item);
            if (def == null || !def.IsTool) continue;
            if (only == null && !VillageRules.IsSpareTool(inv, i)) continue; // keeps his working tool
            if (FreeOfKey(team, s.Item) < s.Count)
            {
                full.Add(def.Name);
                continue;
            }
            var taken = inv.TakeSlot(i);
            Village.Add(team, taken.Item, taken.Count);
            keys.Add(taken.Item);
            int at = moved.FindIndex(m => m.Item == taken.Item);
            if (at >= 0) moved[at] = new ItemStack(taken.Item, moved[at].Count + taken.Count);
            else moved.Add(new ItemStack(taken.Item, taken.Count));
        }
    }
}
