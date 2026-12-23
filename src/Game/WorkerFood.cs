using System;
using System.Collections.Generic;

namespace Gnomeworks.Game;

// 0.15 worker food: gnomes slowly get hungry and eat real food items. Godot-free (also compiled into
// CoreTests). Every worker has one food slot (Unit.FoodItem/FoodCount, one item kind) and a hunger
// value in Nahrung points (Unit.Hunger, 0 = full). The authority (GameAuthority.WorkerFood.cs) raises
// the hunger with play time (also in the coarse far simulation, dt ≈ 1 s), lets the worker eat from
// its slot, refills the slot from the team's stockpile (at a drop-off it passes anyway, or on a short
// trip to the nearest town centre/storehouse) and slows a hungry worker down; a starving worker does
// only what brings food (GameAuthority.Famine49.cs). The food value of an item comes from items.json ("food"),
// so later rules (varied food) only need ChooseFood and the values. The player can put food into the
// slot or take it out (WorkerFoodCommand) from the unit panel.

/// <summary>Numbers and texts of the worker food rules.</summary>
public static class WorkerFoodRules
{
    /// <summary>Hunger (Nahrung points) at which a worker starves and works only for food (from full: 30 play minutes).</summary>
    public const float MaxHunger = 60f;
    /// <summary>Hunger per play second: 2 Nahrung a minute (one bread every 15 minutes).</summary>
    public const float HungerPerSecond = 2f / 60f;
    /// <summary>A worker eats one item of its slot when its hunger reaches this.</summary>
    public const float EatAt = 20f;
    /// <summary>An empty slot is refilled on a trip to the stockpile from this hunger on.</summary>
    public const float FetchAt = 30f;
    /// <summary>At a drop-off anyway (unloading), a worker with an empty slot takes food from this hunger on.</summary>
    public const float DropOffFetchAt = 10f;
    /// <summary>From this hunger on the worker is "hungrig" and works and walks slower.</summary>
    public const float HungryAt = 45f;
    /// <summary>Speed share of a hungry worker.</summary>
    public const double HungrySpeed = 0.6;
    /// <summary>A slot holds food worth about this many Nahrung points (at least one item).</summary>
    public const int SlotPoints = 60;
    /// <summary>A hungry worker without food looks into the stockpile at most this often (play seconds).</summary>
    public const double CheckSeconds = 10;
    /// <summary>The hero reaches a worker's food slot from this far (metres).</summary>
    public const double HandReach = 6.0;

    public const string TextHungry = "hungrig";
    public const string TextStarving = "hungrig – arbeitet nicht";
    public const string TextFetching = "Holt Essen";
    public const string TextSlotOther = "Der Arbeiter hat schon anderes Essen dabei – nimm es zuerst heraus";
    public const string TextSlotFull = "Mehr Essen passt nicht in den Essplatz";
    public const string TextNotFood = "Das kann man nicht essen";
    public const string TextNoFoodInInventory = "Du hast nichts zu essen im Inventar";
    public const string TextSlotEmpty = "Der Arbeiter hat kein Essen dabei";

    /// <summary>Nahrung points of one item (its "food" value), 0 = not food.</summary>
    public static int ValueOf(string item) => VillageRules.IsFood(item) ? VillageRules.FoodValue(item) : 0;

    /// <summary>Most items of a kind the slot holds (food worth about <see cref="SlotPoints"/>, at least 1, at most a stack).</summary>
    public static int SlotCapacity(string item)
    {
        int v = ValueOf(item);
        if (v <= 0) return 0;
        int stack = Math.Max(1, ItemDatabase.Get(item)?.StackSize ?? 1);
        return Math.Clamp(SlotPoints / v, 1, stack);
    }

    /// <summary>0.49: with an empty store a hungry worker takes only so much that he is no longer hungry: the others want some too.</summary>
    public static int FamineShare(float hunger, string item)
    {
        int v = ValueOf(item);
        return v <= 0 ? 0 : Math.Clamp((int)Math.Ceiling((hunger - (HungryAt - 5)) / v), 1, SlotCapacity(item));
    }

    /// <summary>
    /// Which food a worker takes from the stockpile: the item with the most Nahrung points in stock (ties: id
    /// order), null if there is none. The one place to add "varied food" rules later.
    /// </summary>
    public static string ChooseFood(IReadOnlyDictionary<string, int> stock)
    {
        string best = null;
        long bestPoints = 0;
        if (stock == null) return null;
        foreach (var kv in stock)
        {
            if (kv.Value <= 0) continue;
            int v = ValueOf(kv.Key);
            if (v <= 0) continue;
            long pts = (long)kv.Value * v;
            if (pts > bestPoints || (pts == bestPoints && string.CompareOrdinal(kv.Key, best) < 0)) (best, bestPoints) = (kv.Key, pts);
        }
        return best;
    }

    /// <summary>Best food item of an inventory to hand to a worker (the slot's kind if it has one), or null.</summary>
    public static string FoodToGive(Inventory inv, Unit u)
    {
        if (inv == null) return null;
        if (u?.FoodCount > 0 && u.FoodItem != null) return inv.Count(u.FoodItem) > 0 ? u.FoodItem : null;
        string best = null;
        int bestValue = 0;
        foreach (var s in inv.ToData())
        {
            if (s == null || s.Count <= 0) continue;
            int v = ValueOf(s.Item);
            if (v > bestValue) (best, bestValue) = (s.Item, v);
        }
        return best;
    }

    /// <summary>The rules apply to this unit (a worker, not an enemy).</summary>
    public static bool Applies(Unit u) => u != null && u.Kind == UnitRules.Worker;

    public static bool IsHungry(Unit u) => Applies(u) && u.Hunger >= HungryAt;
    public static bool IsStarving(Unit u) => Applies(u) && u.Hunger >= MaxHunger - 1e-3f;

    /// <summary>Orders a worker may leave for a short food trip (not player moves or fights).</summary>
    public static bool MayFetch(UnitOrder order) => order is UnitOrder.Idle or UnitOrder.Gather or UnitOrder.Build
        or UnitOrder.Haul or UnitOrder.Work or UnitOrder.Carry;

    /// <summary>Hunger band for network updates: a unit is sent again only when it changes band (cheap; 7.5 minutes apart).</summary>
    public static int Band(float hunger) => hunger >= MaxHunger - 1e-3f ? 99 : hunger >= HungryAt ? 50 : (int)(hunger / 15f);

    /// <summary>"satt 80 %" share of a full stomach, 0..100.</summary>
    public static int Satiety(Unit u) => u == null ? 100 : (int)Math.Round(100 * Math.Clamp(1 - u.Hunger / MaxHunger, 0, 1));

    /// <summary>Status line of a worker with its hunger ("Holt Essen", "hungrig – arbeitet nicht", "Holz fällen (hungrig)").</summary>
    public static string Label(Unit u, string job)
    {
        if (!Applies(u)) return job;
        if (u.FoodTrip) return TextFetching;
        if (IsStarving(u) && MayFetch(u.Order) && (u.Order == UnitOrder.Idle || u.WaitReason == WaitReasons.Starving)) return TextStarving; // 0.49: work that brings food goes on
        if (IsHungry(u)) return $"{job} ({TextHungry})";
        return job;
    }

    /// <summary>Panel caption of the hunger ("satt 80 %", "hungrig 20 %").</summary>
    public static string HungerText(Unit u) => IsStarving(u) ? "hungrig – kein Essen" : IsHungry(u) ? $"hungrig {Satiety(u)} %" : $"satt {Satiety(u)} %";
}
