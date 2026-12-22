using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// Machines: furnace, saw (roadmap stage 23). Owner: machines agent.
// TickMachines runs every machine building: every tick near a player, once a second far away (0.30, GameAuthority.FarSim.cs).
// Changes are broadcast batched via MarkBuildingDirty (GameAuthority.Logistics.cs).
public sealed partial class GameAuthority
{
    public const string TextMachineRefused = "Das passt hier nicht hinein";
    public const string TextMachineFull = "Maschine voll";
    public const string TextNotMachine = "Das ist keine Maschine";

    /// <summary>Machine commands (filling, taking, settings); false = not handled.</summary>
    bool HandleMachines(int netId, Player p, GameCommand command)
    {
        switch (command)
        {
            case MachineTransferCommand t:
                TransferMachine(netId, p, t);
                return true;
            case MachineRecipeCommand r:
            {
                var b = MachineInReach(netId, p, r.BuildingId, out var def);
                if (b == null) return true;
                var m = b.Machine ??= new MachineState();
                string id = string.IsNullOrEmpty(r.RecipeId) ? null : r.RecipeId;
                if (id != null && !MachineRules.RecipesFor(def).Any(x => x.Id == id)) return true;
                if (m.RecipeId != id)
                {
                    m.RecipeId = id;
                    m.Progress = 0;
                }
                MarkBuildingDirty(b);
                return true;
            }
        }
        return false;
    }

    Building MachineInReach(int netId, Player p, long id, out BuildingDef def)
    {
        def = null;
        var b = Buildings?.Get(id);
        if (b == null)
        {
            Sink?.Send(netId, new BuildingRemovedEvent(id, 0));
            return null;
        }
        def = BuildingDatabase.Get(b.Def);
        if (!MachineRules.IsMachine(def))
        {
            Sink?.Send(netId, new NoticeEvent(TextNotMachine, true));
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

    void TransferMachine(int netId, Player p, MachineTransferCommand c)
    {
        var b = MachineInReach(netId, p, c.BuildingId, out var def);
        if (b == null || c.Group < 0 || c.Group > 2) return;
        var group = (MachineSlots)c.Group;
        int count = MachineRules.SlotCount(def, group);
        if (count <= 0 || (c.IntoMachine && group == MachineSlots.Output)) return;
        var m = b.Machine ??= new MachineState();
        var slots = ToSlots(m.Group(group), count);
        var inventory = new ItemStack[p.Inventory.SlotCount];
        for (int i = 0; i < inventory.Length; i++) inventory[i] = p.Inventory[i];

        var (from, to) = c.IntoMachine ? (inventory, slots) : (slots, inventory);
        if (c.FromSlot < 0 || c.FromSlot >= from.Length || from[c.FromSlot].IsEmpty) return;
        var stack = from[c.FromSlot];
        if (c.IntoMachine && !Accepts(def, group, stack.Item))
        {
            Sink?.Send(netId, new NoticeEvent(TextMachineRefused, true));
            return;
        }
        int want = c.Count <= 0 ? stack.Count : Math.Min(c.Count, stack.Count);
        int moved = Put(to, c.ToSlot, stack.Item, want);
        if (moved <= 0)
        {
            Sink?.Send(netId, new NoticeEvent(c.IntoMachine ? TextMachineFull : TextInventoryFull, true));
            return;
        }
        from[c.FromSlot] = stack.Count - moved > 0 ? new ItemStack(stack.Item, stack.Count - moved) : ItemStack.Empty;
        p.Inventory.LoadData(ToData(inventory));
        m.SetGroup(group, ToData(slots));
        Buildings.Upsert(b);
        Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), netId));
        SyncInventory(netId, p);
    }

    static bool Accepts(BuildingDef def, MachineSlots group, string item) => group switch
    {
        MachineSlots.Fuel => MachineRules.BurnSeconds(def, item) > 0,
        MachineSlots.Input => MachineRules.IsInput(def, item),
        _ => false,
    };

    /// <summary>
    /// Runs every machine (progress, fuel, power via PowerSatisfaction). 0.30 (stage 28): near ones every tick,
    /// far ones once a second in exact sub-steps (GameAuthority.FarSim.cs).
    /// </summary>
    void TickMachines(double dt)
    {
        if (Buildings == null || dt <= 0) return;
        RefreshSimBuildings();
        StepSimBuildings(_simMachines, true, dt);
    }

    /// <summary>One machine step; true = the state changed visibly (broadcast).</summary>
    bool RunMachine(Building b, BuildingDef def, double dt)
    {
        var m = b.Machine ??= new MachineState();
        bool wasWorking = m.Working;
        string oldStatus = m.Status;
        // 0.47: the slots in reused arrays (machines run every tick; m.Input/m.Output get new lists only when a unit is done)
        var input = ScratchSlots(0, m.Input, MachineRules.SlotCount(def, MachineSlots.Input));
        var output = ScratchSlots(1, m.Output, MachineRules.SlotCount(def, MachineSlots.Output));

        var recipe = PickRecipe(def, m, input);
        bool changed = false;
        m.Working = false;
        if (recipe == null)
        {
            m.ActiveRecipe = null;
            m.Progress = 0;
            m.Status = MachineRules.StatusIdle;
            if (m.FuelLeft > 0) m.FuelLeft = Math.Max(0, m.FuelLeft - dt); // embers burn out
        }
        else
        {
            if (m.ActiveRecipe != recipe.Id)
            {
                m.ActiveRecipe = recipe.Id;
                m.Progress = 0;
                changed = true;
            }
            m.ProgressMax = MachineRules.UnitSeconds(def, recipe);
            var testOut = ScratchCopy(2, output);
            bool fits = true;
            foreach (var o in recipe.Outputs)
                if (Put(testOut, -1, o.Item, o.Count) != o.Count)
                {
                    fits = false;
                    break;
                }
            float power = def.PowerUse > 0 ? Math.Clamp(PowerSatisfaction(b), 0f, 1f) : 1f;
            if (!fits) m.Status = MachineRules.StatusOutputFull;
            else if (power <= 0f) m.Status = MachineRules.StatusNoPower;
            else if (MachineRules.NeedsFuel(def) && m.FuelLeft <= 0 && !LightFuel(def, m))
                m.Status = MachineRules.StatusNoFuel;
            else
            {
                m.Working = true;
                m.Status = power < 1f ? MachineRules.StatusNoPower : MachineRules.StatusWorking;
                m.Progress += dt * power * ProductionFactor(b); // 0.15: "production.speed"
                if (MachineRules.NeedsFuel(def)) m.FuelLeft = Math.Max(0, m.FuelLeft - dt);
                changed = true; // progress bar
                if (m.Progress >= m.ProgressMax - 1e-6)
                {
                    foreach (var i in recipe.Inputs) Take(input, i.Item, i.Count);
                    foreach (var o in recipe.Outputs) Put(output, -1, o.Item, o.Count);
                    m.Input = ToData(input);
                    m.Output = ToData(output);
                    m.Progress = 0;
                    m.Produced++;
                }
            }
        }
        return changed || wasWorking != m.Working || oldStatus != m.Status;
    }

    /// <summary>Burns the next fuel item; false = none.</summary>
    static bool LightFuel(BuildingDef def, MachineState m)
    {
        var fuel = ToSlots(m.Fuel, MachineRules.SlotCount(def, MachineSlots.Fuel));
        for (int i = 0; i < fuel.Length; i++)
        {
            double sec = fuel[i].IsEmpty ? 0 : MachineRules.BurnSeconds(def, fuel[i].Item);
            if (sec <= 0) continue;
            fuel[i] = fuel[i].Count > 1 ? new ItemStack(fuel[i].Item, fuel[i].Count - 1) : ItemStack.Empty;
            m.Fuel = ToData(fuel);
            m.FuelLeft = m.FuelMax = sec;
            return true;
        }
        return false;
    }

    static RecipeDef PickRecipe(BuildingDef def, MachineState m, ItemStack[] input)
    {
        var recipes = MachineRules.RecipesFor(def);
        if (m.RecipeId != null)
        {
            RecipeDef sel = null;
            for (int i = 0; i < recipes.Count && sel == null; i++)
                if (recipes[i].Id == m.RecipeId) sel = recipes[i];
            return sel != null && Has(input, sel) ? sel : null;
        }
        for (int i = 0; i < recipes.Count; i++)
            if (Has(input, recipes[i])) return recipes[i];
        return null;
    }

    static bool Has(ItemStack[] slots, RecipeDef r)
    {
        foreach (var need in r.Inputs)
        {
            int sum = 0;
            foreach (var s in slots)
                if (!s.IsEmpty && s.Item == need.Item) sum += s.Count;
            if (sum < need.Count) return false;
        }
        return true;
    }

    // 0.47: reused slot arrays of RunMachine (one set per group and slot count; the authority ticks on one thread).
    readonly Dictionary<int, ItemStack[]> _machineScratch = new();

    ItemStack[] ScratchArray(int group, int count)
    {
        int key = group << 16 | count;
        if (!_machineScratch.TryGetValue(key, out var a)) _machineScratch[key] = a = new ItemStack[count];
        return a;
    }

    /// <summary>Like ToSlots, into a reused array (valid until the next call with the same group).</summary>
    ItemStack[] ScratchSlots(int group, List<SlotData> data, int count)
    {
        var slots = ScratchArray(group, count);
        Array.Fill(slots, ItemStack.Empty);
        if (data == null) return slots;
        foreach (var d in data)
        {
            if (d == null || d.Slot < 0 || d.Slot >= count || string.IsNullOrEmpty(d.Item) || d.Count <= 0) continue;
            slots[d.Slot] = new ItemStack(d.Item, d.Count) { Wear = Math.Max(0, d.Wear) };
        }
        return slots;
    }

    ItemStack[] ScratchCopy(int group, ItemStack[] from)
    {
        var a = ScratchArray(group, from.Length);
        Array.Copy(from, a, from.Length);
        return a;
    }

    static void Take(ItemStack[] slots, string item, int count)
    {
        for (int i = 0; i < slots.Length && count > 0; i++)
        {
            if (slots[i].IsEmpty || slots[i].Item != item) continue;
            int t = Math.Min(count, slots[i].Count);
            slots[i] = slots[i].Count - t > 0 ? new ItemStack(item, slots[i].Count - t) : ItemStack.Empty;
            count -= t;
        }
    }

    /// <summary>Insert into a machine's input; -1 = not a machine (then storage rules apply).</summary>
    int MachineInsert(Building b, string item, int count)
    {
        var def = BuildingDatabase.Get(b?.Def);
        if (!MachineRules.IsMachine(def)) return -1;
        var m = b.Machine ??= new MachineState();
        bool burns = MachineRules.BurnSeconds(def, item) > 0, input = MachineRules.IsInput(def, item);
        // An item that both burns and is an ingredient (wood in the furnace) fills an empty fuel slot first.
        var order = new List<MachineSlots>();
        if (burns && (!input || m.Fuel == null || m.Fuel.Count(s => s.Count > 0) == 0)) order.Add(MachineSlots.Fuel);
        if (input) order.Add(MachineSlots.Input);
        if (burns && !order.Contains(MachineSlots.Fuel)) order.Add(MachineSlots.Fuel);
        int left = count;
        foreach (var g in order)
        {
            int n = MachineRules.SlotCount(def, g);
            if (n <= 0 || left <= 0) continue;
            var slots = ToSlots(m.Group(g), n);
            int put = Put(slots, -1, item, left);
            if (put > 0) m.SetGroup(g, ToData(slots));
            left -= put;
        }
        return count - left;
    }

    /// <summary>Take from a machine's output; Count -1 = not a machine.</summary>
    (string Item, int Count) MachineExtract(Building b, Func<string, bool> accept, int max)
    {
        var def = BuildingDatabase.Get(b?.Def);
        if (!MachineRules.IsMachine(def)) return (null, -1);
        var m = b.Machine ??= new MachineState();
        var slots = ToSlots(m.Output, MachineRules.SlotCount(def, MachineSlots.Output));
        for (int i = 0; i < slots.Length; i++)
        {
            var s = slots[i];
            if (s.IsEmpty || (accept != null && !accept(s.Item))) continue;
            int take = Math.Min(max, s.Count);
            slots[i] = s.Count - take > 0 ? new ItemStack(s.Item, s.Count - take) : ItemStack.Empty;
            m.Output = ToData(slots);
            return (s.Item, take);
        }
        return (null, 0);
    }
}
