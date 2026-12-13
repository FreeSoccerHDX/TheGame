using System;
using System.Collections.Generic;
using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.39 payments (rules and texts: src/Game/PayRules.cs): building, upgrade, training and the other village payments a
// player orders take the stockpile first and the rest from his backpack, all or nothing. Upgrades also use what lies in
// the building itself, and a store (town centre, Lager) already holds the village's material: nothing has to be carried.
public sealed partial class GameAuthority
{
    /// <summary>0.39: a player paid something out of his backpack: net id, item, count (tests, server log).</summary>
    public event Action<int, string, int> PaidFromBackpack;

    /// <summary>The places a payment of this player may use.</summary>
    PaySource PayFrom(int team, Player p, Building own = null) => PaySource.Of(Village, team, p?.Inventory, own);

    Player PlayerOf(int netId) => _players.TryGetValue(netId, out var p) ? p : null;

    /// <summary>
    /// Takes a cost from the building's storage (<paramref name="own"/>), the stockpile and the player's backpack; true =
    /// paid. False: nothing was taken, <paramref name="missing"/> is the message. Sends the new stock and inventory.
    /// </summary>
    bool TryPay(int netId, Player p, int team, IEnumerable<BuildCost> cost, out List<PayPart> plan, out string missing, Building own = null)
    {
        missing = null;
        plan = new List<PayPart>();
        if (Village == null) return true; // rule tests without a village: free, as before
        var costs = cost?.ToList() ?? new List<BuildCost>();
        var from = PayFrom(team, p, own);
        if (PayRules.Plan(costs, from) is not { } found)
        {
            missing = PayRules.Missing(costs, from);
            return false;
        }
        plan = found;
        if (TakePlan(netId, team, p?.Inventory, plan, own)) SyncInventory(netId, p);
        return true;
    }

    /// <summary>Takes the parts of a plan and syncs the stockpile; true = the backpack changed (the caller syncs it).</summary>
    bool TakePlan(int netId, int team, Inventory bag, List<PayPart> plan, Building own = null)
    {
        var keys = new List<string>();
        bool pack = false;
        foreach (var part in plan)
        {
            if (part.FromOwn > 0) TakeFromOwn(own, part.Item, part.FromOwn);
            if (part.FromStock > 0)
            {
                Village.Take(team, part.Item, part.FromStock);
                keys.Add(part.Item);
            }
            if (part.FromPack <= 0) continue;
            PayRules.TakeFromPack(bag, part.Item, part.FromPack, out int change);
            if (change > 0)
            {
                Village.Add(team, part.Item, change); // the rest of the last food item
                keys.Add(part.Item);
            }
            pack = true;
            PaidFromBackpack?.Invoke(netId, part.Item, part.FromPack);
        }
        if (keys.Count > 0) SyncVillage(team, keys.ToArray());
        return pack;
    }

    /// <summary>Takes items out of a building's own storage slots; returns the count taken.</summary>
    int TakeFromOwn(Building b, string item, int count)
    {
        var def = BuildingDatabase.Get(b?.Def);
        if (def is not { StorageSlots: > 0 } || count <= 0) return 0;
        var slots = ToSlots(b.Storage, UpgradeRules.StorageSlots(b, def));
        int left = count;
        for (int i = 0; i < slots.Length && left > 0; i++)
        {
            if (slots[i].IsEmpty || slots[i].Item != item) continue;
            int take = Math.Min(left, slots[i].Count);
            slots[i] = slots[i].Count > take ? slots[i] with { Count = slots[i].Count - take } : ItemStack.Empty;
            left -= take;
        }
        b.Storage = ToData(slots);
        MarkBuildingDirty(b);
        return count - left;
    }

    /// <summary>
    /// Gives back a cancelled training: into the stockpile as far as it has room (0.15), the rest lies as a pile beside the
    /// building (0.39: nothing is lost when the store is full). The caller syncs the stockpile.
    /// </summary>
    void RefundCost(Building at, int team, IEnumerable<BuildCost> cost, int times, ICollection<string> keys)
    {
        if (Village == null) return;
        var rest = new List<ItemStack>();
        foreach (var c in cost ?? Enumerable.Empty<BuildCost>())
        {
            int amount = c.Amount * times, left = amount - StockAdd(team, c.Item, amount);
            keys.Add(c.Item);
            if (left <= 0) continue;
            if (c.Item != VillageRules.Food)
            {
                rest.Add(new ItemStack(c.Item, left));
                continue;
            }
            foreach (var food in VillageRules.FoodChangeItems) // Nahrung is no item: bread, apples and a little change
            {
                int value = Math.Max(1, VillageRules.FoodValue(food)), n = left / value;
                if (n > 0) rest.Add(new ItemStack(food, n));
                left -= n * value;
            }
            if (left > 0) Village.Add(team, c.Item, left);
        }
        if (rest.Count == 0 || at == null) return;
        var f = at.GetFootprint();
        var (x, z) = PileSpotBeside(f.CenterX, f.Z0 - 1.5, f);
        if (Piles.Drop(x, z, rest) is { } pile) Sink?.Broadcast(new PileUpsertEvent(pile.Clone(), 0));
    }

    // ---------------------------------------------------------------- upgrades: what counts as delivered

    /// <summary>A store: the stockpile lies in this building, material for its own upgrade needs no carrier.</summary>
    static bool HoldsStock(Building b) => VillageRules.IsDropOff(BuildingDatabase.Get(b?.Def));

    /// <summary>The materials of a paid upgrade: only what comes out of the stockpile has to be carried, and not to a store.</summary>
    static Dictionary<string, int> ToCarry(Building b, List<PayPart> plan)
    {
        var need = new Dictionary<string, int>(StringComparer.Ordinal);
        if (!HoldsStock(b))
            foreach (var part in plan)
                if (part.FromStock > 0) need[part.Item] = part.FromStock;
        return need;
    }

    /// <summary>
    /// A running upgrade that waits for material it has: a store (upgrades started before 0.39 in old saves) has all
    /// reserved items on site, other buildings use what came into their own storage meanwhile (the reserved ones go back).
    /// </summary>
    void SettleOwnStock(Building b)
    {
        if (!UpgradeRunning(b) || !UpgradeSupplyRules.AnyMissing(b)) return;
        bool changed = false;
        foreach (var item in b.UpgradeMissing.Keys.ToList())
        {
            int waiting = UpgradeSupplyRules.Waiting(b, item);
            if (waiting <= 0) continue;
            if (HoldsStock(b))
            {
                b.UpgradeMissing[item] -= waiting;
                b.UpgradeWait[item] = 0;
                changed = true;
                continue;
            }
            int own = Math.Min(waiting, PayRules.OwnCount(b, item));
            if (own <= 0) continue;
            own = UpgradeSupplyRules.Deliver(b, item, TakeFromOwn(b, item, own), own: true, out int freed);
            changed = true;
            if (freed > 0 && Village != null)
            {
                Village.Add(VillageRules.TeamOf(b), item, freed);
                SyncVillage(VillageRules.TeamOf(b), item);
            }
            UpgradeSupplied?.Invoke(b, item, own);
            if (b.UpgradeMissing == null) break;
        }
        if (!changed) return;
        b.UpgradeWait = UpgradeSupplyRules.Clean(b.UpgradeWait);
        b.UpgradeMissing = UpgradeSupplyRules.Clean(b.UpgradeMissing);
        BroadcastBuilding(b, 0);
    }
}
