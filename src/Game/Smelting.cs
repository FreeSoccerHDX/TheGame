using System;
using System.Collections.Generic;
using System.Linq;

namespace ModularSandbox.Game;

// 0.39 smelting (agent B). Two village buildings run by workers:
// - Schmelze (building.smelter): 2 iron ore → 1 iron bar (the furnace's recipe.iron_bar). It burns coal, charcoal, wood or
//   sticks; an item burns as long as in the furnace (buildings.json, building.furnace "fuel"), and the fire eats
//   SmeltSeconds of it per bar.
// - Köhlerei (building.charcoal_kiln): 4 wood → 3 charcoal, no fuel. Worth it: 4 wood burn 32 s, 3 charcoal 60 s.
// Settings per building (BuildingSettingsCommand, synced and saved with the building): the order of the fuels
// (Building.FuelOrder), fuels switched off (Building.Disabled) and the wood the village keeps (Building.WoodReserve):
// neither carriers nor the worker take wood out of the stockpile below it.
// The fire uses the first allowed fuel of the order that lies in the building; carriers bring the first allowed one the
// stockpile has. Building.BurnItem/BurnLeft = the item burning (like the generators), FoodState.Progress = seconds of the batch.
// Godot-free: the worker tick is in src/Net/GameAuthority.Smelting.cs, the window part in src/UI/FuelSection.cs.

/// <summary>What one batch of the Schmelze or the Köhlerei turns into what.</summary>
public sealed record SmeltProcess(string Building, string Input, int InputCount, string Output, int OutputCount, double Seconds, bool NeedsFuel)
{
    public IReadOnlyList<BuildCost> Inputs { get; } = new[] { new BuildCost { Item = Input, Amount = InputCount } };
}

/// <summary>Ids, numbers, fuel choice and German texts of the Schmelze and the Köhlerei.</summary>
public static class SmeltRules
{
    public const string Smelter = "building.smelter", Kiln = "building.charcoal_kiln";
    public const string Wood = "item.wood", Coal = "item.coal", Charcoal = "item.charcoal", Sticks = "item.sticks";
    public const string Tech = "tech.metallurgy";

    static readonly SmeltProcess Smelting = new(Smelter, IronRules.Ore, 2, IronRules.Bar, 1, 10, true);
    static readonly SmeltProcess Burning = new(Kiln, Wood, 4, Charcoal, 3, 24, false);

    /// <summary>The fuels in their default order.</summary>
    public static readonly IReadOnlyList<string> Fuels = new[] { Coal, Charcoal, Wood, Sticks };

    /// <summary>Wood the village keeps unless the player sets another amount.</summary>
    public const int DefaultReserve = 100;
    public const int MaxReserve = 2000, ReserveStep = 25;

    /// <summary>Carriers bring no further fuel while the allowed fuel in the building lasts this long (seconds).</summary>
    public const double FuelAhead = 60;
    /// <summary>Seconds the worker waits at the door for carriers before he fetches missing material himself.</summary>
    public const double FetchWait = 6;

    public const string TextNoOre = "Wartet auf Eisenerz";
    public const string TextNoWood = "Wartet auf Holz";
    public const string TextReserve = "Mindestbestand Holz erreicht";
    public const string TextNoFuelAllowed = "Kein Brennstoff erlaubt";
    public const string TextNoFuel = "Kein Brennstoff im Lager";
    public const string TextNoRoom = "Kein Platz im Gebäude";

    public static SmeltProcess Of(string defId) => defId == Smelter ? Smelting : defId == Kiln ? Burning : null;
    public static bool Is(string defId) => Of(defId) != null;
    public static bool IsFuel(string item) => item != null && Fuels.Contains(item);

    /// <summary>Seconds one item burns: the furnace's value (buildings.json).</summary>
    public static double BurnSeconds(string item) => MachineRules.BurnSeconds(BuildingDatabase.Get("building.furnace"), item) is var s and > 0 ? s : item switch
    {
        Coal => 30,
        Charcoal => 20,
        Wood => 8,
        Sticks => 3,
        _ => 0,
    };

    // ---------------------------------------------------------------- settings

    /// <summary>The fuels of a building in the player's order (every fuel exactly once, whatever was saved).</summary>
    public static List<string> OrderOf(Building b)
    {
        var list = new List<string>();
        foreach (var f in (b?.FuelOrder ?? new List<string>()).Concat(Fuels))
            if (IsFuel(f) && !list.Contains(f)) list.Add(f);
        return list;
    }

    /// <summary>Moves a fuel up (negative) or down in the building's order; true = changed.</summary>
    public static bool MoveFuel(Building b, string item, int steps)
    {
        if (b == null || Of(b.Def)?.NeedsFuel != true) return false;
        var order = OrderOf(b);
        int at = order.IndexOf(item);
        if (at < 0) return false;
        int to = (int)Math.Clamp((long)at + steps, 0, order.Count - 1);
        if (to == at) return false;
        order.RemoveAt(at);
        order.Insert(to, item);
        b.FuelOrder = order.SequenceEqual(Fuels) ? null : order;
        return true;
    }

    public static int ReserveOf(Building b) => Math.Clamp(b?.WoodReserve ?? DefaultReserve, 0, MaxReserve);

    // ---------------------------------------------------------------- what to take

    /// <summary>How much of an item the building may take out of a stockpile that holds <paramref name="stock"/> (wood: only above the reserve).</summary>
    public static int Available(Building b, string item, int stock) =>
        Math.Max(0, item == Wood && Is(b?.Def) ? stock - ReserveOf(b) : stock);

    /// <summary>The fuel that is lit next: the first allowed one of the order lying in the building; null = none.</summary>
    public static string NextToBurn(Building b, Func<string, int> stored) =>
        OrderOf(b).FirstOrDefault(f => BuildingToggleRules.Enabled(b, f) && stored(f) > 0);

    /// <summary>
    /// The fuel to bring from the stockpile: the first allowed one the village can spare; null = none, or what lies in the
    /// building at least as high in the order still lasts <see cref="FuelAhead"/>.
    /// </summary>
    public static string NextToFetch(Building b, Func<string, int> stored, Func<string, int> village)
    {
        double ahead = 0;
        foreach (var f in OrderOf(b))
        {
            if (!BuildingToggleRules.Enabled(b, f)) continue;
            ahead += stored(f) * BurnSeconds(f);
            if (ahead >= FuelAhead) return null;
            if (Available(b, f, village(f)) > 0) return f;
        }
        return null;
    }

    /// <summary>Carriers bring this input now (the main input above the reserve, or the one fuel to fetch); not while the store has no room for the product.</summary>
    public static bool Wants(Building b, string item, Func<string, int> stored, Func<string, int> village, bool storeFull)
    {
        var p = Of(b?.Def);
        if (p == null || storeFull) return false;
        if (item == p.Input) return Available(b, item, village(item)) > 0;
        return p.NeedsFuel && item == NextToFetch(b, stored, village);
    }

    /// <summary>A switched-off fuel left in the building: carriers take it back to the store like a product.</summary>
    public static bool Unwanted(Building b, string item) => Of(b?.Def) is { NeedsFuel: true } && IsFuel(item) && !BuildingToggleRules.Enabled(b, item);

    /// <summary>Material and fire for one batch are in the building.</summary>
    public static bool Ready(Building b, Func<string, int> stored) =>
        Of(b?.Def) is { } p && stored(p.Input) >= p.InputCount && (!p.NeedsFuel || b.BurnLeft > 0 || NextToBurn(b, stored) != null);

    /// <summary>Why the building stands still (German; worker and window); null = it has all it needs. <see cref="WaitReasons.Material"/> = the stockpile has it.</summary>
    public static string Problem(Building b, Func<string, int> stored, Func<string, int> village, bool storeFull)
    {
        var p = Of(b?.Def);
        if (p == null) return null;
        if (storeFull) return WaitReasons.StoreFull;
        int lack = p.InputCount - stored(p.Input);
        if (lack > 0 && Available(b, p.Input, village(p.Input)) < lack)
            return p.Input != Wood ? TextNoOre : village(Wood) >= lack ? TextReserve : TextNoWood;
        if (p.NeedsFuel && b.BurnLeft <= 0 && NextToBurn(b, stored) == null)
        {
            var allowed = Fuels.Where(f => BuildingToggleRules.Enabled(b, f)).ToList();
            if (allowed.Count == 0) return TextNoFuelAllowed;
            if (NextToFetch(b, stored, village) == null)
                return allowed.Contains(Wood) && village(Wood) > 0 ? TextReserve : TextNoFuel;
            return WaitReasons.Material;
        }
        return lack > 0 ? WaitReasons.Material : null;
    }

    /// <summary>What the worker fetches himself (item, at most <paramref name="carry"/>); null = nothing.</summary>
    public static string FetchNeed(Building b, BuildingDef def, Func<string, int> stored, Func<string, int> village, int carry, out int count)
    {
        count = 0;
        var p = Of(b?.Def);
        if (p == null) return null;
        string item = stored(p.Input) < p.InputCount ? p.Input : p.NeedsFuel && b.BurnLeft <= 0 && NextToBurn(b, stored) == null ? NextToFetch(b, stored, village) : null;
        if (item == null) return null;
        int amount = def?.Inputs?.FirstOrDefault(c => c?.Item == item)?.Amount ?? carry;
        count = Math.Min(Math.Min(Math.Max(1, carry), amount - stored(item)), Available(b, item, village(item)));
        return count > 0 ? item : null;
    }

    // ---------------------------------------------------------------- texts

    public static string StatusText(Building b) => b?.Def == Kiln ? "Brennt Holzkohle" : "Schmilzt Eisen";

    /// <summary>"30 s" a fuel burns and the bars it melts.</summary>
    public static string FuelTooltip(string item) =>
        $"{ItemDatabase.NameOf(item)} brennt {BurnSeconds(item):0.#} s.\nEin Eisenbarren braucht {Smelting.Seconds:0.#} s Feuer.\nan = die Schmelze darf es verfeuern.\naus = gesperrt; was noch in der Schmelze liegt, kommt ins Lager.";
}
