using System;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.36 (agent E) windows and selection. WorkerGiveCommand: items of the hero's inventory into one own worker in hand
// reach (WorkerFoodRules.HandReach) – food into his food slot (same kind, only what fits), a tool into the tool slot of
// its class (his old tool comes back into the bag). KickOutCommand ("Rausholen" in the building window): an own worker
// inside a building (asleep in a house, working in a mine, the mill or a closed workplace) comes out at once, leaves
// his job and waits for the player's order; the job board leaves him alone for OccupantRules.KickOutGrace seconds.
// Rules and texts: src/Game/WorkerGive.cs. Nothing new is saved (the worker's slots and order are saved as before).
public sealed partial class GameAuthority
{
    /// <summary>A worker was taken out of a building with "Rausholen" (tests, logs).</summary>
    public event Action<Unit, Building> WorkerKickedOut;

    /// <summary>WorkerGiveCommand / KickOutCommand; false = not one of them.</summary>
    bool HandleOccupants(int netId, Player p, GameCommand command)
    {
        switch (command)
        {
            case WorkerGiveCommand c:
                WorkerGive(netId, p, c);
                return true;
            case KickOutCommand c:
                KickOut(netId, c);
                return true;
            case DebugOccupantCommand d: // tests (MP step "windows36")
                if (!AllowDebugCommands || Units.Get(d.UnitId) is not { } u || Buildings.Get(d.BuildingId) == null || !TeamRules.CanControl(TeamOf(netId), u.Team)) return true;
                Reset(u, UnitOrder.Idle);
                {
                    u.Home = d.BuildingId;
                    u.Activity = UnitActivity.Inside;
                    Mark(u);
                }
                FlushUnits();
                return true;
            default:
                return false;
        }
    }

    void WorkerGive(int netId, Player p, WorkerGiveCommand c)
    {
        var u = Units.Get(c.UnitId);
        var inv = p.Inventory;
        if (u == null || c.Slot < 0 || c.Slot >= inv.SlotCount || inv[c.Slot].IsEmpty) return;
        if (!TeamRules.CanControl(TeamOf(netId), u.Team))
        {
            Sink?.Send(netId, new NoticeEvent(TextNotYourUnit, true));
            return;
        }
        if (u.Activity == UnitActivity.Inside || Dist(p.X, p.Z, u.X, u.Z) > WorkerFoodRules.HandReach + ReachSlack)
        {
            Sink?.Send(netId, new NoticeEvent(WorkerGiveRules.TextTooFar, true));
            return;
        }
        var stack = inv[c.Slot];
        int n = WorkerGiveRules.Fits(u, stack, c.Count, out string why);
        if (n <= 0)
        {
            Sink?.Send(netId, new NoticeEvent(why ?? WorkerGiveRules.TextCannotTake, true));
            return;
        }
        string item = stack.Item;
        if (WorkerGiveRules.TargetOf(item, out int toolSlot) == WorkerGiveTarget.Food)
        {
            n = inv.RemoveFromSlot(c.Slot, n);
            if (n <= 0) return;
            (u.FoodItem, u.FoodCount) = (item, Math.Max(0, u.FoodItem == item ? u.FoodCount : 0) + n);
            Brain(u).NextFoodCheck = 0;
        }
        else
        {
            string old = u.ToolIn(toolSlot);
            var back = old == null ? ItemStack.Empty : new ItemStack(old, 1) { Wear = u.WearIn(toolSlot) };
            if (!inv.SwapOutOne(c.Slot, back, out var taken))
            {
                Sink?.Send(netId, new NoticeEvent(TextInventoryFull, true));
                return;
            }
            u.SetTool(toolSlot, taken.Item, taken.Wear);
            Brain(u).NextToolCheck = 0;
            n = 1;
        }
        _unitsDirty.Add(u.Id);
        FlushUnits();
        SyncInventory(netId, p);
        Sink?.Send(netId, new NoticeEvent($"Dem Arbeiter gegeben: {n} {ItemDatabase.NameOf(item)} ({WorkerGiveRules.TargetText(item)})", false));
    }

    void KickOut(int netId, KickOutCommand c)
    {
        var u = Units.Get(c.UnitId);
        var b = Buildings.Get(c.BuildingId);
        if (u == null || b == null) return;
        if (!TeamRules.CanControl(TeamOf(netId), u.Team))
        {
            Sink?.Send(netId, new NoticeEvent(TextNotYourUnit, true));
            return;
        }
        if (!OccupantRules.IsInside(u, b.Id))
        {
            Sink?.Send(netId, new NoticeEvent(OccupantRules.TextNotInside, true));
            Sink?.Send(netId, new UnitUpsertEvent(u.Clone())); // 0.40: his window still listed the unit: correct his copy at once
            return;
        }
        _mineJobs.Remove(u.Id); // a started mine load is lost (he leaves without it)
        _alarmGuards.Remove(u.Id); // 0.40
        ClearQueue(u); // 0.49
        // 0.40: not back into the same building right after the grace (job board, substitutes, garrisons: KickedFrom).
        BlockTarget(u.Id, b.Id, JobTime + OccupantRules.KickOutCooldown);
        if (MilitaryRules.IsSoldier(u))
        {
            TroopIdle(u); // 0.40: an archer climbs down and guards beside the tower (he was set idle like a worker)
            _unitsDirty.Add(u.Id);
            FlushUnits();
            WorkerKickedOut?.Invoke(u, b);
            Sink?.Send(netId, new NoticeEvent(OccupantRules.TextOutSoldier, false));
            return;
        }
        SetIdle(u); // wakes a sleeper (Reset), ends the employment, visible again at the door
        var st = JobOf(u);
        st.WasAuto = false;
        st.NextCheck = JobTime + OccupantRules.KickOutGrace; // the player's turn: no new job at once
        st.PinnedUntil = JobTime + OccupantRules.KickOutGrace;
        st.HoldUntil = JobTime + OccupantRules.KickOutGrace; // 0.40: NextCheck alone was reset by every change of the work distribution
        st.IdleReason = OccupantRules.TextHeld;
        _unitsDirty.Add(u.Id);
        FlushUnits();
        WorkerKickedOut?.Invoke(u, b);
        Sink?.Send(netId, new NoticeEvent(AtSea(u) ? FishingRules.TextRowsBack : OccupantRules.TextOut, false));
    }
}
