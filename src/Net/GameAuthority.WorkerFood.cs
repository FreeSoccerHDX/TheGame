using System;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.15 worker food (rules and numbers: src/Game/WorkerFood.cs). Every step of a worker (StepUnit, full
// and coarse simulation) raises its hunger by dt × WorkerFoodRules.HungerPerSecond — a few float
// operations, no search. At WorkerFoodRules.EatAt it eats one item of its food slot. With an empty slot
// it takes food from the team's stockpile when it unloads at a drop-off anyway (FoodAtDropOff), or from
// WorkerFoodRules.FetchAt on walks to the nearest drop-off for it (Unit.FoodTrip; the stockpile is looked
// at most every WorkerFoodRules.CheckSeconds). A hungry worker works and walks slower (shorter dt); a
// starving one works on (slowly) only at what brings food, and with an empty store the hungry eat at the
// buildings that hold food (GameAuthority.Famine49.cs). Hunger only counts with the world's
// hunger/thirst switch on (NeedsEnabled). Clients get the hunger in UnitUpsertEvent only when its band
// changes (WorkerFoodRules.Band) or the slot changes. The hero puts food into the slot or takes it out
// with WorkerFoodCommand (unit panel).
public sealed partial class GameAuthority
{
    /// <summary>
    /// Speed of the natural hunger (1 = WorkerFoodRules.HungerPerSecond). Scripted test runs (tour, multiplayer
    /// test with debug commands) set 0: their long runs must not starve the workers; steps set hunger by DebugHungerCommand.
    /// </summary>
    public double WorkerHungerScale { get; set; } = 1;

    /// <summary>A worker ate one item of its slot: unit, item (tests, logs).</summary>
    public event Action<Unit, string> UnitAte;
    /// <summary>A worker took food from the stockpile into its slot: unit, item, count (tests, logs).</summary>
    public event Action<Unit, string, int> UnitFoodTaken;

    /// <summary>
    /// Hunger of one worker step. Returns true when the food logic took over the step (food trip, starving);
    /// a hungry worker gets a shorter <paramref name="dt"/> for its order.
    /// </summary>
    bool WorkerFoodStep(Unit u, UnitBrain b, ref double dt)
    {
        if (!NeedsEnabled || !(dt > 0) || u.Kind != UnitRules.Worker) return false;
        WorkerThirstStep(u, b, ref dt); // 0.52.1
        float before = u.Hunger;
        u.Hunger = (float)Math.Min(WorkerFoodRules.MaxHunger, before + dt * WorkerFoodRules.HungerPerSecond * WorkerHungerScale * SeasonHunger); // 0.19: winter
        if (u.Hunger >= WorkerFoodRules.EatAt && u.FoodCount > 0) EatFromSlot(u);
        if (WorkerFoodRules.Band(before) != WorkerFoodRules.Band(u.Hunger)) _unitsDirty.Add(u.Id);
        bool mayLeave = WorkerFoodRules.MayFetch(u.Order);
        if (u.FoodTrip)
        {
            if (mayLeave)
            {
                FoodTripStep(u, b, dt);
                return true;
            }
            { u.FoodTrip = false; Mark(u); }
        }
        if (u.FoodCount <= 0 && u.Hunger >= WorkerFoodRules.FetchAt && mayLeave && JobTime >= b.NextFoodCheck)
        {
            b.NextFoodCheck = JobTime + WorkerFoodRules.CheckSeconds;
            if (Village != null && WorkerFoodRules.ChooseFood(Village.Of(u.Team)) != null)
            {
                { u.FoodTrip = true; Mark(u); }
                StopWalking(b);
                FoodTripStep(u, b, dt);
                return true;
            }
            if (WorkerFoodRules.IsHungry(u) && u.Activity != UnitActivity.Inside && FoodSite(u) is { } site) // 0.49: the store is empty
            {
                b.FoodAt = site.Id;
                u.FoodTrip = true;
                Mark(u);
                StopWalking(b);
                FoodTripStep(u, b, dt);
                return true;
            }
        }
        if (!WorkerFoodRules.IsHungry(u)) return false;
        if (WorkerFoodRules.IsStarving(u) && mayLeave && !FeedsVillage(u))
        {
            if (u.Auto && u.Order != UnitOrder.Idle) SetIdle(u); // 0.49: the board has only food work for him now
            SetWaitReason(u, WaitReasons.Starving); // 0.36 worker status
            StopWalking(b);
            u.Activity = UnitActivity.Idle;
            return true;
        }
        dt *= WorkerFoodRules.HungrySpeed;
        return false;
    }


    /// <summary>Eats one item of the slot.</summary>
    void EatFromSlot(Unit u)
    {
        string item = u.FoodItem;
        int v = WorkerFoodRules.ValueOf(item);
        if (u.FoodCount <= 0 || v <= 0)
        {
            (u.FoodItem, u.FoodCount) = (null, 0);
            _unitsDirty.Add(u.Id);
            return;
        }
        u.Hunger = Math.Max(0f, u.Hunger - v);
        u.FoodCount--;
        if (u.FoodCount <= 0) (u.FoodItem, u.FoodCount) = (null, 0);
        _unitsDirty.Add(u.Id);
        UnitAte?.Invoke(u, item);
    }

    /// <summary>Food trip: walk to the nearest drop-off and fill the slot there; then back to the order.</summary>
    void FoodTripStep(Unit u, UnitBrain b, double dt)
    {
        if (u.FoodCount > 0)
        {
            EndFoodTrip(u, b);
            return;
        }
        if (b.FoodAt != 0)
        {
            FoodSiteStep(u, b, dt); // 0.49
            return;
        }
        var drop = CachedDropOff(u, b, out var f);
        if (drop == null)
        {
            EndFoodTrip(u, b);
            return;
        }
        var way = WalkToDoor(u, b, drop, f, dt); // 0.39: at the entrance side
        if (way == WalkResult.Arrived)
        {
            StopWalking(b);
            u.Activity = UnitActivity.Idle;
            Face(u, f.CenterX - u.X, f.CenterZ - u.Z);
            TakeFoodFromStock(u);
            EndFoodTrip(u, b);
            return;
        }
        if (way == WalkResult.Failed) EndFoodTrip(u, b);
    }

    void EndFoodTrip(Unit u, UnitBrain b)
    {
        b.NextFoodCheck = JobTime + WorkerFoodRules.CheckSeconds;
        b.FoodAt = 0;
        b.HasGoal = false;
        if (u.FoodTrip) { u.FoodTrip = false; Mark(u); }
    }

    /// <summary>Fills an empty slot from the team's stockpile (WorkerFoodRules.ChooseFood); eats at once when hungry. False if nothing was taken.</summary>
    bool TakeFoodFromStock(Unit u)
    {
        if (Village == null || u.FoodCount > 0) return false;
        string item = WorkerFoodRules.ChooseFood(Village.Of(u.Team));
        if (item == null) return false;
        int n = Village.Take(u.Team, item, WorkerFoodRules.SlotCapacity(item));
        if (n <= 0) return false;
        SyncVillage(u.Team, item);
        (u.FoodItem, u.FoodCount) = (item, n);
        _unitsDirty.Add(u.Id);
        UnitFoodTaken?.Invoke(u, item, n);
        if (u.Hunger >= WorkerFoodRules.EatAt) EatFromSlot(u);
        return true;
    }

    /// <summary>A worker unloading at a drop-off takes food for its empty slot right there (no extra trip later).</summary>
    void FoodAtDropOff(Unit u)
    {
        if (!NeedsEnabled || u.Kind != UnitRules.Worker || u.FoodCount > 0 || u.Hunger < WorkerFoodRules.DropOffFetchAt) return;
        TakeFoodFromStock(u);
    }

    /// <summary>WorkerFoodCommand / DebugHungerCommand; false = not one of them.</summary>
    bool HandleWorkerFood(int netId, Player p, GameCommand command)
    {
        switch (command)
        {
            case WorkerFoodCommand c:
                WorkerFood(netId, p, c);
                return true;
            case DebugHungerCommand d:
                if (!AllowDebugCommands || !float.IsFinite(d.Hunger)) return true;
                int team = TeamOf(netId);
                foreach (var u in Units.All)
                {
                    if (u.Team != team || u.Kind != UnitRules.Worker || (d.UnitId > 0 && u.Id != d.UnitId)) continue;
                    u.Hunger = Math.Clamp(d.Hunger, 0f, WorkerFoodRules.MaxHunger);
                    Brain(u).NextFoodCheck = 0;
                    _unitsDirty.Add(u.Id);
                }
                FlushUnits();
                return true;
            default:
                return false;
        }
    }

    void WorkerFood(int netId, Player p, WorkerFoodCommand c)
    {
        var u = Units.Get(c.UnitId);
        if (u == null || c.Count == 0) return;
        if (!TeamRules.CanControl(TeamOf(netId), u.Team) || u.Kind != UnitRules.Worker) // 0.30: team membership only
        {
            Sink?.Send(netId, new NoticeEvent(TextNotYourUnit, true));
            return;
        }
        if (Dist(p.X, p.Z, u.X, u.Z) > WorkerFoodRules.HandReach + ReachSlack)
        {
            Sink?.Send(netId, new NoticeEvent(TextTooFar, true));
            return;
        }
        if (c.Count > 0)
        {
            string item = c.Item;
            if (!VillageRules.IsFood(item))
            {
                Sink?.Send(netId, new NoticeEvent(WorkerFoodRules.TextNotFood, true));
                return;
            }
            if (u.FoodCount > 0 && u.FoodItem != item)
            {
                Sink?.Send(netId, new NoticeEvent(WorkerFoodRules.TextSlotOther, true));
                return;
            }
            int room = WorkerFoodRules.SlotCapacity(item) - Math.Max(0, u.FoodCount);
            int have = p.Inventory.Count(item);
            int n = Math.Min(Math.Min(c.Count, have), room);
            if (n <= 0)
            {
                Sink?.Send(netId, new NoticeEvent(have <= 0 ? WorkerFoodRules.TextNoFoodInInventory : WorkerFoodRules.TextSlotFull, true));
                return;
            }
            n = p.Inventory.Remove(item, n);
            if (n <= 0) return;
            (u.FoodItem, u.FoodCount) = (item, Math.Max(0, u.FoodCount) + n);
            Brain(u).NextFoodCheck = 0;
            _unitsDirty.Add(u.Id);
            FlushUnits();
            SyncInventory(netId, p);
            Sink?.Send(netId, new NoticeEvent($"Dem Arbeiter gegeben: {ItemDatabase.Amount(item, n)}", false));
            return;
        }
        if (u.FoodCount <= 0 || u.FoodItem == null)
        {
            Sink?.Send(netId, new NoticeEvent(WorkerFoodRules.TextSlotEmpty, true));
            return;
        }
        string food = u.FoodItem;
        int want = Math.Min(-c.Count, u.FoodCount);
        int left = p.Inventory.Add(food, want);
        int moved = want - left;
        if (moved <= 0)
        {
            Sink?.Send(netId, new NoticeEvent(TextInventoryFull, true));
            return;
        }
        u.FoodCount -= moved;
        if (u.FoodCount <= 0) (u.FoodItem, u.FoodCount) = (null, 0);
        _unitsDirty.Add(u.Id);
        FlushUnits();
        SyncInventory(netId, p);
        Sink?.Send(netId, new NoticeEvent($"Vom Arbeiter genommen: {ItemDatabase.Amount(food, moved)}", false));
    }
}
