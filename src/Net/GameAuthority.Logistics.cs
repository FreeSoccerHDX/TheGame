using System;
using System.Collections.Generic;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// Item hand-over between buildings (roadmap stages 23–25). CONTRACT, owner: lead (keep the API).
// Conveyors (stage 25) and machines (stage 23) move items with InsertInto / ExtractFrom instead of
// touching Building.Storage or machine slots directly. Changes are batched: a changed building is
// marked dirty and broadcast at most FlushInterval seconds later (BuildingUpsertEvent), so a belt
// moving items every frame does not flood the network.
public sealed partial class GameAuthority
{
    /// <summary>Seconds between broadcasts of buildings changed by logistics.</summary>
    public const double FlushInterval = 0.25;

    readonly HashSet<long> _dirtyBuildings = new();
    double _flushTimer;

    /// <summary>
    /// Puts up to <paramref name="count"/> of an item into a building: a machine's input (see
    /// MachineInsert in GameAuthority.Machines.cs) or a storage building's slots. Returns the amount
    /// accepted (0 = full or not accepting).
    /// </summary>
    public int InsertInto(Building b, string item, int count)
    {
        if (b == null || string.IsNullOrEmpty(item) || count <= 0) return 0;
        CatchUpFar(b); // 0.30 (stage 28): a far machine or station is brought up to date first (GameAuthority.FarSim.cs)
        int machine = MachineInsert(b, item, count);
        if (machine >= 0)
        {
            if (machine > 0) MarkBuildingDirty(b);
            return machine;
        }
        var def = BuildingDatabase.Get(b.Def);
        if (def == null || def.StorageSlots <= 0) return 0;
        var slots = ToSlots(b.Storage, UpgradeRules.StorageSlots(b, def)); // 0.15: upgraded buildings hold more
        int put = Put(slots, -1, item, count);
        if (put > 0)
        {
            b.Storage = ToData(slots);
            MarkBuildingDirty(b);
            IgniteAfterInsert(b); // 0.32: a generator lights the fuel at once (GameAuthority.Power.cs)
        }
        return put;
    }

    /// <summary>
    /// Takes up to <paramref name="max"/> items of one kind accepted by <paramref name="accept"/> (null =
    /// any) from a building: a machine's output (MachineExtract) or a storage building's first
    /// matching stack. Returns the item and amount taken, or (null, 0).
    /// </summary>
    public (string Item, int Count) ExtractFrom(Building b, Func<string, bool> accept, int max)
    {
        if (b == null || max <= 0) return (null, 0);
        CatchUpFar(b); // 0.30 (stage 28)
        var machine = MachineExtract(b, accept, max);
        if (machine.Count >= 0)
        {
            if (machine.Count > 0) MarkBuildingDirty(b);
            return machine.Count > 0 ? machine : (null, 0);
        }
        var station = StationExtract(b, accept, max); // crafting station output (0.10)
        if (station.Count >= 0)
        {
            if (station.Count > 0) MarkBuildingDirty(b);
            return station.Count > 0 ? station : (null, 0);
        }
        var def = BuildingDatabase.Get(b.Def);
        if (def == null || def.StorageSlots <= 0) return (null, 0);
        var slots = ToSlots(b.Storage, UpgradeRules.StorageSlots(b, def)); // 0.15
        for (int i = 0; i < slots.Length; i++)
        {
            var s = slots[i];
            if (s.IsEmpty || (accept != null && !accept(s.Item))) continue;
            int take = Math.Min(max, s.Count);
            slots[i] = s.Count - take > 0 ? new ItemStack(s.Item, s.Count - take) : ItemStack.Empty;
            b.Storage = ToData(slots);
            MarkBuildingDirty(b);
            return (s.Item, take);
        }
        return (null, 0);
    }

    /// <summary>Remembers a building whose content changed; broadcast by FlushDirtyBuildings.</summary>
    public void MarkBuildingDirty(Building b)
    {
        if (b != null) _dirtyBuildings.Add(b.Id);
    }

    /// <summary>Called at the end of Tick: broadcasts dirty buildings every FlushInterval.</summary>
    void FlushDirtyBuildings(double dt)
    {
        _flushTimer += dt;
        if (_flushTimer < FlushInterval || _dirtyBuildings.Count == 0) return;
        _flushTimer = 0;
        foreach (var id in _dirtyBuildings)
        {
            var b = Buildings?.Get(id);
            if (b == null) continue;
            Buildings.Upsert(b);
            Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), 0));
        }
        _dirtyBuildings.Clear();
    }
}
