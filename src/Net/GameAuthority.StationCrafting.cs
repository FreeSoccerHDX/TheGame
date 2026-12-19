using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// Crafting at station buildings (workbench, campfire; 0.10, see src/Game/StationCrafting.cs).
// StationCraftCommand moves the ingredients of the ordered units from the player into the station
// (Building.Crafting), TickStationCrafting works through the orders of every station (also with
// nobody near) and puts the results into the station's output slots; StationTakeCommand moves them
// into the inventory, StationCancelCommand hands the held ingredients of cancelled units to the
// canceller. Command changes go out at once (BuildingUpsertEvent), progress batched via
// MarkBuildingDirty (GameAuthority.Logistics.cs).
public sealed partial class GameAuthority
{
    public const string TextNotStation = "Das ist keine Werkstatt";
    public const string TextStationOrdersFull = "Keine weiteren Aufträge möglich";
    public const string TextStationOutputEmpty = "Da liegt nichts";

    /// <summary>"„Bretter (Werkbank)“ entsteht an der Werkbank – geh hin und öffne sie mit Linksklick".</summary>
    public static string UseStationText(RecipeDef recipe) =>
        $"„{recipe?.DisplayName}“ entsteht {(recipe?.Station == "campfire" ? "am" : "an der")} {StationRules.Name(recipe?.Station)} – geh hin und öffne sie mit Linksklick";

    /// <summary>Station order commands; false = not handled.</summary>
    bool HandleStationCrafting(int netId, Player p, GameCommand command)
    {
        switch (command)
        {
            case StationCraftCommand c:
                OrderAtStation(netId, p, c);
                return true;
            case StationCancelCommand c:
                CancelAtStation(netId, p, c);
                return true;
            case StationTakeCommand c:
                TakeFromStation(netId, p, c);
                return true;
            default:
                return false;
        }
    }

    Building StationInReach(int netId, Player p, long id, out BuildingDef def)
    {
        def = null;
        var b = Buildings?.Get(id);
        if (b == null)
        {
            Sink?.Send(netId, new BuildingRemovedEvent(id, 0));
            return null;
        }
        def = BuildingDatabase.Get(b.Def);
        if (!StationCraftRules.IsCraftStation(def))
        {
            Sink?.Send(netId, new NoticeEvent(TextNotStation, true));
            return null;
        }
        if (SiteRefused(netId, b)) return null; // 0.11: construction site
        if (StationRules.Distance(b, p.X, p.Z) > StationRange)
        {
            Sink?.Send(netId, new NoticeEvent(TextTooFar, true));
            return null;
        }
        CatchUpFar(b); // 0.30 (stage 28): a far one (just teleported there) is brought up to date first
        return b;
    }

    void BroadcastStation(int netId, Building b)
    {
        Buildings.Upsert(b); // same object: raises Changed for the host's own view
        Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), netId));
    }

    void OrderAtStation(int netId, Player p, StationCraftCommand c)
    {
        var recipe = RecipeDatabase.Get(c.RecipeId);
        if (recipe == null || c.Count <= 0) return;
        if (RecipeLocked(TeamOf(netId), recipe.Id) is { } locked) // 0.12: tech "unlocks"
        {
            Sink?.Send(netId, new NoticeEvent(locked, true));
            return;
        }
        var b = StationInReach(netId, p, c.BuildingId, out var def);
        if (b == null || recipe.Station != def.Station) return;
        var s = b.Crafting ??= new StationState();
        s.Orders ??= new List<StationOrder>();

        int count = Math.Min(Math.Min(c.Count, RecipeRules.MaxUnitsPerJob), RecipeRules.MaxUnits(recipe, p.Inventory));
        if (count < 1)
        {
            Sink?.Send(netId, new NoticeEvent(CraftMissingText(recipe, RecipeRules.MissingText(recipe, RecipeRules.Counts(p.Inventory))), true));
            return;
        }
        var last = s.Orders.Count > 0 ? s.Orders[^1] : null;
        bool merge = last != null && last.RecipeId == recipe.Id && last.Count < RecipeRules.MaxUnitsPerJob;
        if (merge) count = Math.Min(count, RecipeRules.MaxUnitsPerJob - last.Count);
        else if (s.Orders.Count >= StationCraftRules.MaxOrders)
        {
            Sink?.Send(netId, new NoticeEvent($"{TextStationOrdersFull} (höchstens {StationCraftRules.MaxOrders})", true));
            return;
        }

        foreach (var i in recipe.Inputs) p.Inventory.Remove(i.Item, i.Count * count);
        if (merge) last.Count += count;
        else
        {
            if (s.Orders.Count == 0) s.Progress = 0;
            s.Orders.Add(new StationOrder { RecipeId = recipe.Id, Count = count });
        }
        if (s.Orders.Count == 1 || s.ProgressMax <= 0) s.ProgressMax = recipe.CraftSeconds;
        SyncInventory(netId, p);
        BroadcastStation(netId, b);
    }

    void CancelAtStation(int netId, Player p, StationCancelCommand c)
    {
        var b = StationInReach(netId, p, c.BuildingId, out _);
        var s = b?.Crafting;
        if (s?.Orders == null || s.Orders.Count == 0) return;
        var cancelled = new List<StationOrder>();
        if (c.Index == -1)
        {
            cancelled.AddRange(s.Orders);
            s.Orders.Clear();
        }
        else
        {
            if (c.Index < 0 || c.Index >= s.Orders.Count) return;
            cancelled.Add(s.Orders[c.Index]);
            s.Orders.RemoveAt(c.Index);
        }
        if (c.Index <= 0)
        {
            s.Progress = 0;
            var next = s.Orders.Count > 0 ? RecipeDatabase.Get(s.Orders[0].RecipeId) : null;
            s.ProgressMax = next?.CraftSeconds ?? 0;
        }
        if (s.Orders.Count == 0)
        {
            s.Working = false;
            s.Status = StationCraftRules.StatusIdle;
        }

        // The held ingredients go back to the player who cancelled; what does not fit lands on the ground.
        var back = new List<ItemStack>();
        foreach (var o in cancelled)
        {
            var r = RecipeDatabase.Get(o.RecipeId);
            if (r == null || o.Count <= 0) continue;
            foreach (var i in r.Inputs) back.Add(new ItemStack(i.Item, i.Count * o.Count));
        }
        GiveOrDrop(netId, p, back);
        BroadcastStation(netId, b);
    }

    void TakeFromStation(int netId, Player p, StationTakeCommand c)
    {
        var b = StationInReach(netId, p, c.BuildingId, out _);
        if (b == null) return;
        var s = b.Crafting ??= new StationState();
        var output = ToSlots(s.Output, StationCraftRules.OutputSlots);
        if (c.FromSlot < 0 || c.FromSlot >= output.Length || output[c.FromSlot].IsEmpty)
        {
            Sink?.Send(netId, new NoticeEvent(TextStationOutputEmpty, true));
            return;
        }
        var inventory = new ItemStack[p.Inventory.SlotCount];
        for (int i = 0; i < inventory.Length; i++) inventory[i] = p.Inventory[i];
        var stack = output[c.FromSlot];
        int want = c.Count <= 0 ? stack.Count : Math.Min(c.Count, stack.Count);
        int moved = Put(inventory, c.ToSlot, stack.Item, want);
        if (moved <= 0)
        {
            Sink?.Send(netId, new NoticeEvent(TextInventoryFull, true));
            return;
        }
        output[c.FromSlot] = stack.Count - moved > 0 ? new ItemStack(stack.Item, stack.Count - moved) : ItemStack.Empty;
        p.Inventory.LoadData(ToData(inventory));
        s.Output = ToData(output);
        BroadcastStation(netId, b);
        SyncInventory(netId, p);
        Sink?.Send(netId, new ItemsGainedEvent(stack.Item, moved, null));
        if (moved < want) Sink?.Send(netId, new NoticeEvent(TextInventoryFull, true));
    }

    /// <summary>Puts items into a player's inventory (gain events) and drops the rest as a pile at the player.</summary>
    void GiveOrDrop(int netId, Player p, List<ItemStack> items)
    {
        if (items.Count == 0) return;
        var overflow = new List<ItemStack>();
        bool any = false;
        foreach (var it in items)
        {
            int rest = p.Inventory.Add(it.Item, it.Count);
            if (it.Count - rest > 0) any = true;
            if (rest > 0) overflow.Add(new ItemStack(it.Item, rest));
        }
        if (any) SyncInventory(netId, p);
        if (overflow.Count > 0)
        {
            var pile = Piles.Drop(p.X, p.Z, overflow);
            if (pile != null) Sink?.Broadcast(new PileUpsertEvent(pile.Clone(), 0));
            Sink?.Send(netId, new NoticeEvent(TextInventoryFullDropped, true));
        }
    }

    /// <summary>Works every crafting station's first order (see <see cref="Tick"/>).</summary>
    void TickStationCrafting(double dt)
    {
        if (Buildings == null || dt <= 0) return;
        ClassifySimBuildings(dt); // 0.30 (stage 28): near stations every tick, far ones once a second (GameAuthority.FarSim.cs)
        StepSimBuildings(_simStations, false, dt);
    }

    /// <summary>One station step; true = the state changed (broadcast).</summary>
    bool RunStation(Building b, StationState s, double dt)
    {
        s.Orders ??= new List<StationOrder>();
        bool wasWorking = s.Working;
        string oldStatus = s.Status;
        s.Working = false;
        var order = s.Orders.Count > 0 ? s.Orders[0] : null;
        var recipe = RecipeDatabase.Get(order?.RecipeId);
        if (order is { Count: > 0 } && recipe != null && !HasRequiredPower(b)) // 0.46
        {
            s.Status = PowerNeedRules.TextNoPower;
            return wasWorking || oldStatus != s.Status;
        }
        if (order == null || order.Count <= 0 || recipe == null)
        {
            if (order != null)
            {
                s.Orders.RemoveAt(0); // recipe vanished (data reloaded): the order is dropped
                s.Progress = 0;
                return true;
            }
            s.Progress = 0;
            s.Status = StationCraftRules.StatusIdle;
            return wasWorking || oldStatus != s.Status;
        }

        s.ProgressMax = recipe.CraftSeconds;
        var output = ToSlots(s.Output, StationCraftRules.OutputSlots);
        var test = (ItemStack[])output.Clone();
        if (!recipe.Outputs.All(o => Put(test, -1, o.Item, o.Count) == o.Count))
        {
            s.Status = StationCraftRules.StatusOutputFull;
            return wasWorking || oldStatus != s.Status;
        }
        s.Working = true;
        s.Status = StationCraftRules.StatusWorking;
        s.Progress += dt;
        if (s.Progress >= s.ProgressMax - 1e-6)
        {
            foreach (var o in recipe.Outputs) Put(output, -1, o.Item, o.Count);
            s.Output = ToData(output);
            s.Progress = 0;
            s.Produced++;
            order.Count--;
            if (order.Count <= 0)
            {
                s.Orders.RemoveAt(0);
                var next = s.Orders.Count > 0 ? RecipeDatabase.Get(s.Orders[0].RecipeId) : null;
                s.ProgressMax = next?.CraftSeconds ?? 0;
                if (next == null)
                {
                    s.Working = false;
                    s.Status = StationCraftRules.StatusIdle;
                }
            }
            Events?.Publish(new ItemsCrafted(0, recipe.Id, recipe.MainOutput, OutputCount(recipe)));
        }
        return true; // progress bar
    }

    /// <summary>What a torn-down station holds: the ingredients of open orders and the output.</summary>
    static List<ItemStack> StationContents(Building b)
    {
        var list = new List<ItemStack>();
        if (b?.Crafting == null) return list;
        foreach (var (item, count) in StationCraftRules.HeldIngredients(b.Crafting))
            if (count > 0) list.Add(new ItemStack(item, count));
        foreach (var s in b.Crafting.Output ?? new List<SlotData>())
            if (s != null && !string.IsNullOrEmpty(s.Item) && s.Count > 0) list.Add(new ItemStack(s.Item, s.Count));
        return list;
    }

    /// <summary>Take from a crafting station's output (machines, carriers); Count -1 = not a crafting station.</summary>
    (string Item, int Count) StationExtract(Building b, Func<string, bool> accept, int max)
    {
        if (!StationCraftRules.IsCraftStation(BuildingDatabase.Get(b?.Def))) return (null, -1);
        var s = b.Crafting;
        if (s?.Output == null) return (null, 0);
        var slots = ToSlots(s.Output, StationCraftRules.OutputSlots);
        for (int i = 0; i < slots.Length; i++)
        {
            var st = slots[i];
            if (st.IsEmpty || (accept != null && !accept(st.Item))) continue;
            int take = Math.Min(max, st.Count);
            slots[i] = st.Count - take > 0 ? new ItemStack(st.Item, st.Count - take) : ItemStack.Empty;
            s.Output = ToData(slots);
            return (st.Item, take);
        }
        return (null, 0);
    }
}
