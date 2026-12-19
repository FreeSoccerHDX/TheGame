using System;

namespace Gnomeworks.Game;

// 0.45 handcarts ("Handkarren"). The Werkzeugmacher makes them on demand (items.json "item.handcart": wood and planks) once
// the research tech.handcart is done (modifier transport.cart: more load in percent, 0 = no carts); they lie in the
// village stock. A carrier takes one by himself at a store (Unit.Cart; the item leaves the stock) and carries CarryFactor
// times as much. The cart goes back into the stock when he stops being a carrier, gets other work, boards a ship or dies.
// Ways: slower on open ground, normal speed on paths, half speed on stairs and wall walks (he bumps the cart up).
// Godot-free; the authority's side is GameAuthority.Carts45.cs, the model src/World/CartView.cs.

/// <summary>Ids, numbers and German texts of the handcarts.</summary>
public static class CartRules
{
    public const string Item = "item.handcart", Tech = "tech.handcart";
    /// <summary>Research modifier: percent more load with a cart (+200 = three times as much); 0 = carts are not known yet.</summary>
    public const string KeyLoad = "transport.cart";
    /// <summary>Most times the normal load (mods).</summary>
    public const int MaxFactor = 10;
    /// <summary>Walking speed with a cart on open ground, on a path and on stairs or wall walks.</summary>
    public const double GroundSpeed = 0.85, PathSpeed = 1.0, StairSpeed = 0.5;
    /// <summary>Handing in and taking out per item at a store: the cart is tipped out.</summary>
    public const double HandlingFactor = 0.5;
    /// <summary>A carrier makes at most this detour (m) to fetch a cart for a job bigger than his normal load.</summary>
    public const double MaxDetour = 20;
    /// <summary>Carts the workshop keeps ready beyond one per carrier; most carts it makes for a village.</summary>
    public const int Spare = 1, MaxCarts = 200;

    public static bool IsCart(string item) => item == Item;

    /// <summary>The team knows handcarts.</summary>
    public static bool Unlocked(TechTeamData t) => TechRules.ModifierSum(t, KeyLoad) > 0;

    /// <summary>Times the normal load with a cart.</summary>
    public static double CarryFactor(double modifier) => modifier > 0 ? Math.Clamp(1 + modifier / 100, 1, MaxFactor) : 1;

    /// <summary>Items a worker carries: his normal load, with a cart CarryFactor times as much.</summary>
    public static int Capacity(int normal, bool cart, double modifier) => cart ? Math.Max(normal, (int)Math.Round(normal * CarryFactor(modifier))) : normal;

    /// <summary>The unit keeps its cart: a carrier who waits, walks or carries; a load too big for the hands is brought away first.</summary>
    public static bool Keeps(Unit u, int normal) => u.CarryCount > normal
        || (u.Porter != 0 || u.PorterAt != 0) && u.Order is UnitOrder.Idle or UnitOrder.Move or UnitOrder.Haul or UnitOrder.Carry or UnitOrder.Flee;

    /// <summary>How many carts the village wants: one per carrier, plus the spare one while the workshop is at it.</summary>
    public static int Wanted(int porters, bool spare) => Math.Min(MaxCarts, Math.Max(0, porters) + (spare ? Spare : 0));

    /// <summary>"Handkarren: 3 im Einsatz, 2 im Lager" for the village window ("" = none and not known).</summary>
    public static string Text(int used, int stock, bool unlocked) =>
        !unlocked && used + stock == 0 ? "" : $"Handkarren: {used} im Einsatz, {stock} im Lager";
}
