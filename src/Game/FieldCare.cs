using System;
using System.Collections.Generic;

namespace ModularSandbox.Game;

/// <summary>
/// 0.13 field care: while the grain grows, the farmer walks to random spots on the field and tends it
/// (waters, weeds, loosens the soil). Every finished action moves the field's growth timer
/// (FoodState.Sown) <see cref="BoostSeconds"/> ahead, so a tended field ripens sooner; an untended field
/// grows at the old speed (FoodRules.GrowSeconds). The yield per harvest stays FoodRules.GrainPerHarvest.
/// The current action is the worker's Unit.Want (only used by Carry orders otherwise, cleared by every new
/// order) and is synced with UnitUpsertEvent when it changes; the authority logic is in
/// src/Net/GameAuthority.FieldCare.cs.
/// </summary>
public static class FieldCareRules
{
    public const string Water = "tend.water";
    public const string Weed = "tend.weed";
    public const string Loosen = "tend.loosen";
    public static readonly string[] Tasks = { Water, Weed, Loosen };

    /// <summary>Seconds of work at one spot.</summary>
    public const double TendSeconds = 4;
    /// <summary>Growth seconds one finished action adds.</summary>
    public const double BoostSeconds = 3;
    /// <summary>
    /// Coarse simulation (far from every player, dt ≈ 1 s): no walking; one action counts every this many
    /// seconds (TendSeconds plus the average short walk between two spots in the full simulation).
    /// </summary>
    public const double CoarseCycleSeconds = 5;
    /// <summary>Spots keep this share of the field's size away from its edges.</summary>
    public const double SpotMargin = 0.15;
    /// <summary>The next spot is at least this far (m) from the worker, so it really walks.</summary>
    public const double MinStep = 1.0;

    /// <summary>German job text of a care action ("Feld gießen", …) or null when <paramref name="task"/> is none.</summary>
    public static string TaskText(string task) => task switch
    {
        Water => "Feld gießen",
        Weed => "Unkraut jäten",
        Loosen => "Boden lockern",
        _ => null,
    };

    public static bool IsTask(string task) => TaskText(task) != null;

    /// <summary>Tool in the hand: watering can, hoe, or the bare hands for weeding.</summary>
    public static string ToolOf(string task) => task switch
    {
        Water => "can",
        Loosen => "hoe",
        _ => null,
    };

    /// <summary>Seconds of one work-animation cycle (slow pouring, quick weeding).</summary>
    public static float WorkCycle(string task) => task switch
    {
        Water => 2.4f,
        Weed => 0.7f,
        Loosen => 1.1f,
        _ => 1f,
    };

    /// <summary>Growth seconds a field is moved ahead: at most what is left until ripe (never past it).</summary>
    public static double BoostFor(FoodState s, double now, double seconds)
    {
        if (s == null || s.Sown == 0 || !(seconds > 0)) return 0;
        double left = FoodRules.GrowSeconds - (now - s.Sown);
        return Math.Clamp(Math.Min(seconds, left), 0, seconds);
    }

    /// <summary>Workers tending the field right now (employed there with a care action; clients see both through UnitUpsertEvent).</summary>
    public static int Tending(IEnumerable<Unit> units, long fieldId)
    {
        int n = 0;
        if (units == null) return 0;
        foreach (var u in units)
            if (u != null && u.Order == UnitOrder.Work && u.Target == fieldId && IsTask(u.Want)) n++;
        return n;
    }

    /// <summary>"wird gepflegt" / "wird von 2 Arbeitern gepflegt", null for nobody.</summary>
    public static string TendedText(int workers) => workers <= 0 ? null : workers == 1 ? "wird gepflegt" : $"wird von {workers} Arbeitern gepflegt";

    /// <summary>The field's status (FoodRules.StatusText) plus " · wird gepflegt" while workers tend it.</summary>
    public static string StatusText(Building b, double now, IEnumerable<Unit> units)
    {
        string s = FoodRules.StatusText(b, now);
        if (b?.Def != FoodRules.Field || TendedText(Tending(units, b.Id)) is not { } t) return s;
        return s.Length > 0 ? $"{s} · {t}" : t;
    }

    /// <summary>Growth seconds with one worker tending all the time, given the seconds of one action cycle (tend + walk).</summary>
    public static double TendedGrowSeconds(double cycleSeconds) =>
        FoodRules.GrowSeconds / (1 + BoostSeconds / Math.Max(0.1, cycleSeconds));
}
