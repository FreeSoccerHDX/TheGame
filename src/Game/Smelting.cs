using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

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
// 0.40: the Dampfmaschine burns the same fuels with the same settings (HasFuelOrder): an item lasts as many times longer as a
// log does (30 s instead of 8, PowerRules.FuelSecondsOf); it has no input and no product of its own. Its wood reserve starts at 0.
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
    /// <summary>Every workshop that runs a SmeltProcess (0.45: Ziegelei and Weberei, Crafts45.cs).</summary>
    public static readonly IReadOnlyList<string> Workshops = new[] { Smelter, Kiln, CraftRules45.Brickworks, CraftRules45.Weaving };

    static readonly SmeltProcess Smelting = new(Smelter, IronRules.Ore, 2, IronRules.Bar, 1, 10, true);
    static readonly SmeltProcess Burning = new(Kiln, Wood, 4, Charcoal, 3, 24, false);
    static readonly SmeltProcess Bricks = new(CraftRules45.Brickworks, CraftRules45.Stone, 3, CraftRules45.Brick, 2, 12, true); // 0.45
    static readonly SmeltProcess Weaving = new(CraftRules45.Weaving, CraftRules45.Wool, 2, CraftRules45.Cloth, 1, 15, false);

    /// <summary>The fuels in their default order.</summary>
    public static readonly IReadOnlyList<string> Fuels = new[] { Coal, Charcoal, Wood, Sticks };

    /// <summary>Wood the village keeps unless the player sets another amount.</summary>
    public const int DefaultReserve = 100;
    public const int MaxReserve = 2000, ReserveStep = 25;

    /// <summary>Carriers bring no further fuel while the allowed fuel in the building lasts this long (seconds).</summary>
    public const double FuelAhead = 60;
    /// <summary>0.40: the same for the Dampfmaschine (ten logs at level 1, as before).</summary>
    public const double EngineFuelAhead = 300;
    /// <summary>0.46: the same for the Kraftwerk: enough for a night without carriers.</summary>
    public const double PlantFuelAhead = 900;

    public const string TextNoOre = "Wartet auf Eisenerz";
    public const string TextNoWood = "Wartet auf Holz";
    public const string TextNoStone = "Wartet auf Stein", TextNoWool = "Wartet auf Wolle"; // 0.45
    public const string TextReserve = "Mindestbestand Holz erreicht";
    public const string TextNoFuelAllowed = "Kein Brennstoff erlaubt";
    public const string TextNoFuel = "Kein Brennstoff im Lager";
    public const string TextNoRoom = "Kein Platz im Gebäude";

    public static SmeltProcess Of(string defId) => defId switch
    {
        Smelter => Smelting, Kiln => Burning, CraftRules45.Brickworks => Bricks, CraftRules45.Weaving => Weaving, _ => null,
    };
    public static bool Is(string defId) => Of(defId) != null;

    /// <summary>0.40: a building run by workers that burns fuel of the stockpile: fuel order, fuels on/off (Schmelze, Dampfmaschine).</summary>
    public static bool HasFuelOrder(string defId) => Net.PowerRules.IsBoiler(defId) || Of(defId)?.NeedsFuel == true;
    /// <summary>0.40: takes wood only above its reserve (Schmelze, Köhlerei, Dampfmaschine, Ziegelei).</summary>
    public static bool HasReserve(string defId) => HasFuelOrder(defId) || Of(defId)?.Input == Wood;
    /// <summary>0.45: carriers bring what <see cref="Wants"/> says, no switches per material (also the Weberei, which takes no wood).</summary>
    public static bool Managed(string defId) => Is(defId) || HasFuelOrder(defId);
    /// <summary>0.42: keeps a "Mindestbestand Holz" in the stockpile: the buildings above and the Sägewerk (no fuel order there).</summary>
    public static bool KeepsWood(string defId) => HasReserve(defId) || defId == SawmillRules.Sawmill;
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

    /// <summary>0.40: seconds one item burns in this building (Dampfmaschine: longer, by its level).</summary>
    public static double BurnSeconds(Building b, string item) =>
        Net.PowerRules.IsBoiler(b?.Def) ? Net.PowerRules.FuelSecondsOf(b, BuildingDatabase.Get(b.Def), item) : BurnSeconds(item);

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
        if (b == null || !HasFuelOrder(b.Def)) return false;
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

    public static int ReserveOf(Building b) => Math.Clamp(b?.WoodReserve ?? (b?.Def is Net.PowerRules.SteamEngine or Net.PowerRules.PowerPlant or SawmillRules.Sawmill ? 0 : DefaultReserve), 0, MaxReserve); // 0.40: an engine starts at 0; 0.42: the Sägewerk too

    // ---------------------------------------------------------------- what to take

    /// <summary>How much of an item the building may take out of a stockpile that holds <paramref name="stock"/> (wood: only above the reserve).</summary>
    public static int Available(Building b, string item, int stock) =>
        Math.Max(0, item == Wood && KeepsWood(b?.Def) ? stock - ReserveOf(b) : stock);

    /// <summary>The fuel that is lit next: the first allowed one of the order lying in the building; null = none.</summary>
    public static string NextToBurn(Building b, Func<string, int> stored) =>
        OrderOf(b).FirstOrDefault(f => BuildingToggleRules.Enabled(b, f) && stored(f) > 0);

    /// <summary>
    /// The fuel to bring from the stockpile: the first allowed one the village can spare; null = none, or what lies in the
    /// building at least as high in the order still lasts <see cref="FuelAhead"/>.
    /// </summary>
    public static string NextToFetch(Building b, Func<string, int> stored, Func<string, int> village)
    {
        double ahead = 0, enough = b?.Def == Net.PowerRules.PowerPlant ? PlantFuelAhead : b?.Def == Net.PowerRules.SteamEngine ? EngineFuelAhead : FuelAhead;
        foreach (var f in OrderOf(b))
        {
            if (!BuildingToggleRules.Enabled(b, f)) continue;
            ahead += stored(f) * BurnSeconds(b, f);
            if (ahead >= enough) return null;
            if (Available(b, f, village(f)) > 0) return f;
        }
        return null;
    }

    /// <summary>Carriers bring this input now (the main input above the reserve, or the one fuel to fetch); not while the store has no room for the product.</summary>
    public static bool Wants(Building b, string item, Func<string, int> stored, Func<string, int> village, bool storeFull)
    {
        var p = Of(b?.Def);
        if (storeFull) return false;
        if (p != null && item == p.Input) return Available(b, item, village(item)) > 0;
        return HasFuelOrder(b?.Def) && item == NextToFetch(b, stored, village);
    }

    /// <summary>A switched-off fuel left in the building: carriers take it back to the store like a product.</summary>
    public static bool Unwanted(Building b, string item) => HasFuelOrder(b?.Def) && IsFuel(item) && !BuildingToggleRules.Enabled(b, item);

    /// <summary>Material and fire for one batch are in the building.</summary>
    public static bool Ready(Building b, Func<string, int> stored) =>
        Of(b?.Def) is { } p && stored(p.Input) >= p.InputCount && (!p.NeedsFuel || b.BurnLeft > 0 || NextToBurn(b, stored) != null);

    /// <summary>Why the building stands still (German; worker and window); null = it has all it needs. <see cref="WaitReasons.Material"/> = the stockpile has it.</summary>
    public static string Problem(Building b, Func<string, int> stored, Func<string, int> village, bool storeFull)
    {
        var p = Of(b?.Def);
        bool fuel = HasFuelOrder(b?.Def);
        if (p == null && !fuel) return null;
        if (storeFull) return WaitReasons.StoreFull;
        int lack = p == null ? 0 : p.InputCount - stored(p.Input);
        if (lack > 0 && Available(b, p.Input, village(p.Input)) < lack)
            return p.Input != Wood ? NoInputText(p) : village(Wood) >= lack ? TextReserve : TextNoWood;
        if (fuel && b.BurnLeft <= 0 && NextToBurn(b, stored) == null)
        {
            var allowed = Fuels.Where(f => BuildingToggleRules.Enabled(b, f)).ToList();
            if (allowed.Count == 0) return TextNoFuelAllowed;
            if (NextToFetch(b, stored, village) == null)
                return allowed.Contains(Wood) && village(Wood) > 0 ? TextReserve : TextNoFuel;
            return WaitReasons.Material;
        }
        return lack > 0 ? WaitReasons.Material : null;
    }

    // ---------------------------------------------------------------- texts

    /// <summary>"Wartet auf Eisenerz" (0.45: Stein, Wolle).</summary>
    static string NoInputText(SmeltProcess p) => p.Building switch { CraftRules45.Brickworks => TextNoStone, CraftRules45.Weaving => TextNoWool, _ => TextNoOre };

    public static string StatusText(Building b) => b?.Def switch
    {
        Kiln => "Brennt Holzkohle",
        CraftRules45.Brickworks => "Brennt Ziegel", // 0.45
        CraftRules45.Weaving => "Webt Tuch",
        _ => "Schmilzt Eisen",
    };

    /// <summary>"30 s" a fuel burns, what that is good for, and what An/Aus means.</summary>
    public static string FuelTooltip(Building b, string item)
    {
        string name = BuildingDatabase.Get(b?.Def)?.Name ?? "Schmelze"; // 0.40: Schmelze, Dampfmaschine (both "die")
        string use = Net.PowerRules.IsBoiler(b?.Def) ? "Es brennt nur, solange Strom gebraucht wird." : b?.Def == CraftRules45.Brickworks ? $"{Bricks.OutputCount} Ziegel brauchen {Bricks.Seconds:0.#} s Feuer." : $"Ein Eisenbarren braucht {Smelting.Seconds:0.#} s Feuer.";
        return $"{ItemDatabase.NameOf(item)} brennt {BurnSeconds(b, item):0.#} s.\n{use}\nAn = die {name} darf es verfeuern.\nAus = gesperrt; was noch in der {name} liegt, kommt ins Lager.";
    }
}
