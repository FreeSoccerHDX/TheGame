using System;
using System.Collections.Generic;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.39 (agent C): the Werkzeugmacher as a workplace. Its worker runs the smith's code (GameAuthority.Weapons.cs: to the
// door, works inside, fetches missing material himself, carries finished tools out when no carrier comes). Here is what is
// different: tools are made ON DEMAND. A worker that misses a tool orders it (PlanToolTrip → OrderTool) and works on with
// bare hands; the workshop makes what is ordered plus a small reserve of the kinds the village uses (ToolMakingRules.Wanted).
// While nothing is needed nobody works there: the job board does not offer the place and an automatic worker takes other
// work. If no tool came for ToolMakingRules.OrderWait seconds (nobody works there), the worker makes it himself as in 0.15.
// Orders live in the authority only (nothing saved; workers order again within seconds after loading).
public sealed partial class GameAuthority
{
    /// <summary>The toolmaker finished a tool: building, item (tests, logs).</summary>
    public event Action<Building, string> ToolForged;
    /// <summary>A worker ordered a tool of a class at the toolmaker (tests, logs).</summary>
    public event Action<Unit, string> ToolOrderedBy;

    readonly Dictionary<long, (int Team, string Class, double Until)> _toolOrders = new();

    sealed class ToolNeed
    {
        public double At = double.NegativeInfinity;
        public readonly Dictionary<string, (int Orders, bool Used)> Of = new();
    }

    readonly Dictionary<int, ToolNeed> _toolNeeds = new();
    readonly List<long> _toolOrdersDone = new();

    /// <summary>Open orders of a tool class and whether the team uses the class (counted once a second per team with a workshop).</summary>
    (int Orders, bool Used) ToolNeedOf(int team, string toolClass)
    {
        if (!_toolNeeds.TryGetValue(team, out var n)) _toolNeeds[team] = n = new ToolNeed();
        if (JobTime - n.At >= 1 || JobTime < n.At)
        {
            n.At = JobTime;
            n.Of.Clear();
            _toolOrdersDone.Clear();
            foreach (var (id, o) in _toolOrders)
            {
                if (JobTime > o.Until || Units.Get(id) == null) _toolOrdersDone.Add(id);
                else if (o.Team == team) n.Of[o.Class] = (n.Of.GetValueOrDefault(o.Class).Orders + 1, true);
            }
            foreach (long id in _toolOrdersDone) _toolOrders.Remove(id);
            foreach (var p in ToolMakingRules.Products)
            {
                string cls = ItemDatabase.Get(p.Item)?.ToolClass;
                int slot = UnitRules.ToolSlotOf(cls);
                if (slot < 0 || n.Of.ContainsKey(cls)) continue;
                foreach (var u in Units.All)
                    if (u.Team == team && u.Kind == UnitRules.Worker && u.ToolIn(slot) != null)
                    {
                        n.Of[cls] = (0, true); // the first one found ends the search: cheap also with many workers
                        break;
                    }
            }
        }
        return n.Of.GetValueOrDefault(toolClass);
    }

    /// <summary>Tools of a class in the stockpile and in the workshop.</summary>
    int ToolsReady(Building b, string toolClass)
    {
        int n = 0, team = VillageRules.TeamOf(b);
        foreach (var d in ToolDefs(toolClass) ?? new List<ItemDef>()) n += (Village?.Count(team, d.Id) ?? 0) + StoredCount(b, d.Id);
        return n;
    }

    /// <summary>How many of a product the village has above what it wants (WeaponRules.Pick): the smith up to StockCap, the toolmaker on demand.</summary>
    int ShopOver(Building b, SmithProduct p, int reserve = ToolMakingRules.Reserve)
    {
        if (b.Def != ToolMakingRules.Toolmaker) return (Village?.Count(VillageRules.TeamOf(b), p.Item) ?? 0) + StoredCount(b, p.Item) - WeaponRules.StockCap;
        string cls = ItemDatabase.Get(p.Item)?.ToolClass;
        if (cls == null) return 0;
        var (orders, used) = ToolNeedOf(VillageRules.TeamOf(b), cls);
        return ToolsReady(b, cls) - ToolMakingRules.Wanted(orders, used, reserve);
    }

    /// <summary>Somebody waits for a tool of this kind.</summary>
    bool ToolOrdered(Building b, string item) =>
        b.Def == ToolMakingRules.Toolmaker && ItemDatabase.Get(item)?.ToolClass is { } cls && ToolNeedOf(VillageRules.TeamOf(b), cls).Orders > 0;

    /// <summary>The worker takes finished things out: a load like the smith; tools also one by one when one is ordered or nothing is left to make.</summary>
    bool ShopCarriesOut(Building b, int finished)
    {
        if (finished <= 0) return false;
        if (WeaponRules.CarriesOut(finished, FreeSlots(b))) return true;
        if (b.Def != ToolMakingRules.Toolmaker) return false;
        foreach (var p in ToolMakingRules.Products)
            if (StoredCount(b, p.Item) > 0 && ToolOrdered(b, p.Item)) return true;
        return SmithPick(b) < 0;
    }

    double ShopFetchWait(Building b)
    {
        foreach (var p in b.Def == ToolMakingRules.Toolmaker ? ToolMakingRules.Products : Array.Empty<SmithProduct>())
            if (ToolOrdered(b, p.Item)) return ToolMakingRules.OrderFetchWait;
        return WeaponRules.FetchWait;
    }

    /// <summary>A switched-on tool the village wants (at least <paramref name="reserve"/> ready) whose material is here or in the stockpile.</summary>
    bool ToolCanBeMade(Building b, int reserve, string toolClass = null)
    {
        int team = VillageRules.TeamOf(b);
        foreach (var p in ToolMakingRules.Products)
        {
            if (toolClass != null && ItemDatabase.Get(p.Item)?.ToolClass != toolClass) continue;
            if (!BuildingToggleRules.Enabled(b, p.Item) || toolClass == null && ShopOver(b, p, reserve) >= 0) continue;
            bool ok = true;
            foreach (var c in p.Inputs)
                if (StoredCount(b, c.Item) + (Village?.Count(team, c.Item) ?? 0) < c.Amount) ok = false;
            if (ok) return true;
        }
        return false;
    }

    /// <summary>The workshop needs a worker: a tool is ordered or the reserve is used up, or an ordered one lies inside.</summary>
    bool ToolmakerNeeded(Building b)
    {
        if (ToolCanBeMade(b, ToolMakingRules.ReserveLow)) return true;
        foreach (var p in ToolMakingRules.Products)
            if (StoredCount(b, p.Item) > 0 && ToolOrdered(b, p.Item)) return true;
        return false;
    }

    /// <summary>At the door with nothing to make: an automatic worker takes other work, one the player put there waits.</summary>
    bool ToolmakerRests(Unit u, Building b)
    {
        if (b.Def != ToolMakingRules.Toolmaker || ToolCanBeMade(b, ToolMakingRules.Reserve)) return false;
        if (u.Auto && !ToolmakerNeeded(b))
        {
            SetIdle(u);
            return true;
        }
        bool wanted = false;
        foreach (var p in ToolMakingRules.Products) wanted |= ShopOver(b, p) < 0;
        SetWaitReason(u, wanted ? WaitReasons.Material : WaitReasons.EnoughTools);
        return true;
    }

    /// <summary>
    /// A worker misses a tool and the stockpile has none: true = ordered at a toolmaker that can make it (he works on with
    /// bare hands and looks again), false = he gets it himself (no workshop that works, or it took too long).
    /// </summary>
    bool OrderTool(Unit u, UnitBrain br, string toolClass)
    {
        if (Buildings == null || Village == null) return false;
        Building shop = null;
        foreach (var b in Buildings.All)
        {
            if (b.Def != ToolMakingRules.Toolmaker || b.Construction != null || VillageRules.TeamOf(b) != u.Team || DefenseRules.Wrecked(b)) continue;
            if (u.Order == UnitOrder.Work && u.Target == b.Id) continue;
            bool staffed = _employed.TryGetValue(b.Id, out var set) && set.Count > 0;
            if (!staffed && !IntelligenceRules.UsesBoard(WorkerLevel(u))) continue; // nobody goes to work there by himself
            if (!staffed && JobPriority(u.Team, JobRules.CategoryOf(BuildingDatabase.Get(b.Def))) <= 0) continue;
            if (!ToolCanBeMade(b, 0, toolClass) && !ToolStoredIn(b, toolClass)) continue;
            shop = b;
            break;
        }
        if (shop == null || (!double.IsNaN(br.ToolOrderAt) && JobTime - br.ToolOrderAt > ToolMakingRules.OrderWait))
        {
            EndToolOrder(u);
            return false;
        }
        if (double.IsNaN(br.ToolOrderAt) || br.ToolOrderAt > JobTime)
        {
            br.ToolOrderAt = JobTime;
            if (_toolNeeds.TryGetValue(u.Team, out var n)) n.At = double.NegativeInfinity; // count again at once
            ToolOrderedBy?.Invoke(u, toolClass);
        }
        _toolOrders[u.Id] = (u.Team, toolClass, JobTime + UnitRules.ToolCheckSeconds * 2.5);
        return true;
    }

    static bool ToolStoredIn(Building b, string toolClass)
    {
        foreach (var p in ToolMakingRules.Products)
            if (StoredCount(b, p.Item) > 0 && ItemDatabase.Get(p.Item)?.ToolClass == toolClass) return true;
        return false;
    }

    void EndToolOrder(Unit u)
    {
        if (_brains.TryGetValue(u.Id, out var br)) br.ToolOrderAt = double.NaN;
        _toolOrders.Remove(u.Id);
    }
}
