using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.49: the buttons of a player storage (StorageWindow): "Alles nehmen", "Gleiches einlagern", "Alles einlagern" and
// "Sortieren" as one command each. The authority moves the stacks, so guests get the same result as the host and a full
// chest or inventory stops exactly where it is full. The same checks as for a single stack (GameAuthority.Stations.cs).
public sealed partial class GameAuthority
{
    public const string TextStorageEmpty = "Hier liegt nichts";
    public const string TextNothingSame = "Du hast nichts dabei, was hier schon liegt";
    public const string TextNothingToPut = "Du hast nichts zum Einlagern dabei";

    /// <summary>The storage building of a player's command if he may use it now; else null and he was told why.</summary>
    Building StorageInReach(int netId, Player p, long id, out BuildingDef def)
    {
        def = null;
        var b = Buildings?.Get(id);
        if (b == null)
        {
            Sink?.Send(netId, new BuildingRemovedEvent(id, 0)); // the sender's mirror is out of date
            return null;
        }
        def = BuildingDatabase.Get(b.Def);
        string why = def == null || def.StorageSlots <= 0 ? TextNotStorage : StationRules.Distance(b, p.X, p.Z) > StationRange ? TextTooFar : null;
        if (why != null)
        {
            Sink?.Send(netId, new NoticeEvent(why, true));
            return null;
        }
        return SiteRefused(netId, b) ? null : b; // 0.11: construction site
    }

    void BulkStorage(int netId, Player p, StorageBulkCommand c)
    {
        var b = StorageInReach(netId, p, c.BuildingId, out var def);
        if (b == null) return;
        bool puts = c.Action is StorageBulk.PutSame or StorageBulk.PutAll;
        if (puts && !BuildingUseRules.AcceptsSomePlayerItems(def))
        {
            Sink?.Send(netId, new NoticeEvent(BuildingUseRules.TextNoPutIn, true));
            return;
        }
        int slots = UpgradeRules.StorageSlots(b, def);
        if (c.Action == StorageBulk.Sort)
        {
            var sorted = new Inventory(slots);
            sorted.LoadData(b.Storage);
            sorted.Sort();
            b.Storage = sorted.ToData();
            Buildings.Upsert(b);
            Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), netId));
            return;
        }

        var storage = ToSlots(b.Storage, slots);
        var inventory = new ItemStack[p.Inventory.SlotCount];
        for (int i = 0; i < inventory.Length; i++) inventory[i] = p.Inventory[i];
        var (from, to) = puts ? (inventory, storage) : (storage, inventory);
        var plan = c.Action switch
        {
            StorageBulk.TakeAll => storage.Select((s, i) => (Slot: i, s.Count)).Where(x => !storage[x.Slot].IsEmpty).ToList(),
            StorageBulk.PutAll => HeroKeepRules.ChestPlan(p.Inventory, c.KeepOwn, item => BuildingUseRules.AcceptsPlayerItem(def, item)),
            _ => SamePlan(p.Inventory, storage, def),
        };
        if (plan.Count == 0)
        {
            Sink?.Send(netId, new NoticeEvent(!puts ? TextStorageEmpty : c.Action == StorageBulk.PutSame ? TextNothingSame : TextNothingToPut, true));
            return;
        }
        int total = 0;
        bool full = false;
        foreach (var (slot, count) in plan)
        {
            var stack = from[slot];
            int want = Math.Min(count, stack.Count), moved = Put(to, -1, stack.Item, want, stack.Wear);
            full |= moved < want;
            if (moved <= 0) continue;
            total += moved;
            from[slot] = stack.Count > moved ? stack with { Count = stack.Count - moved } : ItemStack.Empty;
        }
        if (total > 0)
        {
            p.Inventory.LoadData(ToData(inventory));
            b.Storage = ToData(storage);
            if (puts) IgniteAfterInsert(b); // 0.32: a generator lights the fuel at once
            Buildings.Upsert(b);
            Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), netId));
            SyncInventory(netId, p);
        }
        if (full) Sink?.Send(netId, new NoticeEvent(puts ? TextStorageFull : TextInventoryFull, true));
    }

    /// <summary>Sends a player his inventory after it was changed directly (tests).</summary>
    internal void SendInventory(int netId)
    {
        if (_players.TryGetValue(netId, out var p)) SyncInventory(netId, p);
    }

    /// <summary>"Gleiches einlagern": every unused stack of an item that lies in the storage already.</summary>
    static List<(int Slot, int Count)> SamePlan(Inventory inv, ItemStack[] storage, BuildingDef def)
    {
        var there = storage.Where(s => !s.IsEmpty).Select(s => s.Item).ToHashSet(StringComparer.Ordinal);
        var plan = new List<(int, int)>();
        for (int i = 0; i < inv.SlotCount; i++)
            if (!inv[i].IsEmpty && inv[i].Wear == 0 && there.Contains(inv[i].Item) && BuildingUseRules.AcceptsPlayerItem(def, inv[i].Item)) plan.Add((i, inv[i].Count));
        return plan;
    }
}
