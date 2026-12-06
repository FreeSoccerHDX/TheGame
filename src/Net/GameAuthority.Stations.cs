using System;
using System.Collections.Generic;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// Storage transfers (roadmap stage 22) and station state (stage 21).
// StorageTransferCommand moves items between the player's inventory and a storage building
// (chest) within StationRange of the player. Stacking follows the Inventory rules (stack size of
// the item): ToSlot -1 tops up stacks of the same item first, then fills empty slots in order;
// a given ToSlot takes the items only if it is empty or holds the same item (otherwise the items
// go anywhere they fit). Count 0 = the whole stack. What does not fit stays in the source slot.
// The changed building goes to everybody as BuildingUpsertEvent (a copy), the player gets an
// InventorySyncEvent.
public sealed partial class GameAuthority
{
    public const string TextStorageFull = "Kiste voll";
    public const string TextNotStorage = "Das ist kein Lager";

    /// <summary>StorageTransferCommand; false = not handled.</summary>
    bool HandleStations(int netId, Player p, GameCommand command)
    {
        if (command is not StorageTransferCommand c) return HandleStationCrafting(netId, p, command);
        TransferStorage(netId, p, c);
        return true;
    }

    /// <summary>Per-frame station state: the order queues of the crafting stations (GameAuthority.StationCrafting.cs).</summary>
    void TickStations(double dt) => TickStationCrafting(dt);

    void TransferStorage(int netId, Player p, StorageTransferCommand c)
    {
        var b = Buildings?.Get(c.BuildingId);
        if (b == null)
        {
            Sink?.Send(netId, new BuildingRemovedEvent(c.BuildingId, 0)); // the sender's mirror is out of date
            return;
        }
        var def = BuildingDatabase.Get(b.Def);
        if (def == null || def.StorageSlots <= 0)
        {
            Sink?.Send(netId, new NoticeEvent(TextNotStorage, true));
            return;
        }
        if (StationRules.Distance(b, p.X, p.Z) > StationRange)
        {
            Sink?.Send(netId, new NoticeEvent(TextTooFar, true));
            return;
        }
        if (SiteRefused(netId, b)) return; // 0.11: construction site
        if (c.IntoStorage && !BuildingUseRules.AcceptsSomePlayerItems(def)) // 0.13: workplaces are filled by workers only
        {
            Sink?.Send(netId, new NoticeEvent(BuildingUseRules.TextNoPutIn, true));
            return;
        }
        if (c.IntoStorage && c.FromSlot >= 0 && c.FromSlot < p.Inventory.SlotCount && !p.Inventory[c.FromSlot].IsEmpty
            && !BuildingUseRules.AcceptsPlayerItem(def, p.Inventory[c.FromSlot].Item)) // 0.15: the forester takes saplings only
        {
            Sink?.Send(netId, new NoticeEvent(BuildingUseRules.TextOnlyInputs(def), true)); // 0.34: inputs of production buildings too
            return;
        }

        var storage = ToSlots(b.Storage, UpgradeRules.StorageSlots(b, def)); // 0.15: upgraded buildings hold more
        var inventory = new ItemStack[p.Inventory.SlotCount];
        for (int i = 0; i < inventory.Length; i++) inventory[i] = p.Inventory[i];

        var (from, to) = c.IntoStorage ? (inventory, storage) : (storage, inventory);
        if (c.FromSlot < 0 || c.FromSlot >= from.Length || from[c.FromSlot].IsEmpty) return;
        var stack = from[c.FromSlot];
        int want = c.Count <= 0 ? stack.Count : Math.Min(c.Count, stack.Count);
        int moved = Put(to, c.ToSlot, stack.Item, want, stack.Wear); // 0.13: a used tool keeps its wear
        if (moved <= 0)
        {
            Sink?.Send(netId, new NoticeEvent(c.IntoStorage ? TextStorageFull : TextInventoryFull, true));
            return;
        }
        from[c.FromSlot] = stack.Count - moved > 0 ? new ItemStack(stack.Item, stack.Count - moved) : ItemStack.Empty;

        p.Inventory.LoadData(ToData(inventory));
        b.Storage = ToData(storage);
        if (c.IntoStorage) IgniteAfterInsert(b); // 0.32: a generator lights the fuel at once, it can not be taken back (GameAuthority.Power.cs)
        Buildings.Upsert(b); // same object: raises Changed for the host's own view
        Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), netId));
        SyncInventory(netId, p);
        if (moved < want) Sink?.Send(netId, new NoticeEvent(c.IntoStorage ? TextStorageFull : TextInventoryFull, true));
    }

    /// <summary>
    /// Puts up to <paramref name="count"/> of an item into the slots: into slot <paramref name="toSlot"/>
    /// if it is empty or holds the same item, otherwise (or for -1) like Inventory.Add. Returns the amount put.
    /// </summary>
    static int Put(ItemStack[] slots, int toSlot, string item, int count, int wear = 0)
    {
        int size = Math.Max(1, ItemDatabase.StackSizeOf(item));
        if (wear != 0)
        {
            // 0.13: a used tool (stack size 1) only goes into an empty slot, as it is.
            int at = toSlot >= 0 && toSlot < slots.Length && slots[toSlot].IsEmpty ? toSlot : Array.FindIndex(slots, s => s.IsEmpty);
            if (at < 0) return 0;
            slots[at] = new ItemStack(item, Math.Min(count, size)) { Wear = wear };
            return Math.Min(count, size);
        }
        if (toSlot >= 0 && toSlot < slots.Length)
        {
            var s = slots[toSlot];
            if (s.IsEmpty || s.Item == item)
            {
                int have = s.IsEmpty ? 0 : s.Count;
                int put = Math.Min(count, Math.Max(0, size - have));
                if (put > 0) slots[toSlot] = new ItemStack(item, have + put);
                return put;
            }
        }
        int left = count;
        for (int i = 0; i < slots.Length && left > 0; i++)
        {
            var s = slots[i];
            if (s.IsEmpty || s.Item != item || s.Count >= size) continue;
            int put = Math.Min(left, size - s.Count);
            slots[i] = new ItemStack(item, s.Count + put);
            left -= put;
        }
        for (int i = 0; i < slots.Length && left > 0; i++)
        {
            if (!slots[i].IsEmpty) continue;
            int put = Math.Min(left, size);
            slots[i] = new ItemStack(item, put);
            left -= put;
        }
        return count - left;
    }

    static ItemStack[] ToSlots(List<SlotData> data, int count)
    {
        var slots = new ItemStack[count];
        Array.Fill(slots, ItemStack.Empty);
        if (data == null) return slots;
        foreach (var d in data)
        {
            if (d == null || d.Slot < 0 || d.Slot >= count || string.IsNullOrEmpty(d.Item) || d.Count <= 0) continue;
            slots[d.Slot] = new ItemStack(d.Item, d.Count) { Wear = Math.Max(0, d.Wear) };
        }
        return slots;
    }

    /// <summary>Non-empty slots in slot order (like Inventory.ToData).</summary>
    static List<SlotData> ToData(ItemStack[] slots)
    {
        var list = new List<SlotData>();
        for (int i = 0; i < slots.Length; i++)
        {
            if (!slots[i].IsEmpty) list.Add(new SlotData { Slot = i, Item = slots[i].Item, Count = slots[i].Count, Wear = slots[i].Wear });
        }
        return list;
    }
}
