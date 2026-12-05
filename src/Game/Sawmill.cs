namespace ModularSandbox.Game;

// Sawmill (0.15, "Sägewerk", age "Dorf"): a production building like the mill. Carriers bring logs (item.wood)
// from the stockpile into its storage ("inputs"); each employed worker saws at the bench; every
// SawSeconds of work (all workers together) turn WoodPerUnit log into PlanksPerUnit planks in the storage,
// and carriers take the planks to the stockpile. Godot-free; the worker tick is in
// src/Net/GameAuthority.Sawmill.cs, the model in src/World/SawmillModels.cs.

/// <summary>Ids and numbers of the sawmill.</summary>
public static class SawmillRules
{
    public const string Sawmill = "building.sawmill";
    public const string Wood = "item.wood";
    public const string Planks = "item.planks";
    /// <summary>Logs per sawing unit.</summary>
    public const int WoodPerUnit = 1;
    /// <summary>Planks per sawing unit (hand 2, workbench 4, saw station 6).</summary>
    public const int PlanksPerUnit = 4;
    /// <summary>Seconds of work per unit (one worker; two workers saw twice as fast).</summary>
    public const double SawSeconds = 8;

    public static string StatusText(Building b) => b?.Food?.Working == true ? "Sägt Bretter" : "Wartet auf Holz";
}
