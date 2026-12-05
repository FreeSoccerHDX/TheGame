using System;
using System.Collections.Generic;
using System.Linq;

namespace ModularSandbox.Game;

// 0.15 toolmaking (rules and texts; the authority's side is GameAuthority.ToolMaking.cs). A worker whose
// tool broke (or that works without one) goes on a "tool trip": a ready tool from the stockpile first; else it
// takes the material of the best tool it can make (items.json "workerCost") from the stockpile — stone tools
// need a finished Werkzeugmacher of its team ("workerStation") and are made there, wooden tools are carved on
// the spot at the stockpile; with no material at all it works on with bare hands (slow) and looks again later.

/// <summary>Numbers and texts of worker toolmaking (shared by authority, panel and tooltip).</summary>
public static class ToolMakingRules
{
    /// <summary>The village building where workers make stone tools.</summary>
    public const string Toolmaker = "building.toolmaker";
    /// <summary>Tool class of the rake ("Harke") field workers use.</summary>
    public const string Rake = "rake";
    /// <summary>Seconds of making when the item names none.</summary>
    public const double DefaultSeconds = 4;

    /// <summary>Tool trip stages (Unit.MakeStage): to the stockpile, to the workshop with the material, making.</summary>
    public const byte StageStock = 0, StageStation = 1, StageCraft = 2;

    /// <summary>True if workers can make this tool (it has a worker cost).</summary>
    public static bool Makeable(ItemDef def) => def != null && def.IsTool && def.WorkerCost is { Count: > 0 };

    /// <summary>Seconds a worker needs for the tool.</summary>
    public static double Seconds(ItemDef def) => def != null && def.WorkerSeconds > 0 ? def.WorkerSeconds : DefaultSeconds;

    /// <summary>The stockpile (count per key) holds the whole worker cost of the tool.</summary>
    public static bool Affordable(ItemDef def, Func<string, int> count)
    {
        if (!Makeable(def)) return false;
        foreach (var c in def.WorkerCost)
            if (c != null && c.Amount > 0 && count(c.Item) < c.Amount) return false;
        return true;
    }

    /// <summary>"2 Holz, 3 Stein".</summary>
    public static string CostText(ItemDef def) =>
        !Makeable(def) ? "" : string.Join(", ", def.WorkerCost.Where(c => c != null && c.Amount > 0).Select(c => $"{c.Amount} {ItemDatabase.NameOf(c.Item)}"));

    /// <summary>Tooltip line: "Arbeiter fertigen: 2 Holz, 3 Stein (beim Werkzeugmacher)", or "" if workers do not make it.</summary>
    public static string TooltipText(ItemDef def)
    {
        if (!Makeable(def)) return "";
        string where = def.WorkerStation == null ? "am Lager geschnitzt" : $"beim {BuildingDatabase.Get(def.WorkerStation)?.Name ?? def.WorkerStation}";
        return $"Arbeiter fertigen: {CostText(def)} ({where})";
    }

    /// <summary>Panel text of a worker on a tool trip ("Holt Werkzeug", "Holt Material für Steinaxt", "Fertigt Steinaxt", …).</summary>
    public static string TripText(Unit u)
    {
        if (u?.Making == null) return UnitRules.TextFetching;
        var def = ItemDatabase.Get(u.Making);
        string name = def?.Name ?? u.Making;
        bool station = def?.WorkerStation != null;
        return u.MakeStage switch
        {
            StageStation => $"Bringt Material zum {BuildingDatabase.Get(def.WorkerStation)?.Name ?? "Werkzeugmacher"}",
            StageCraft => station ? $"Fertigt {name}" : $"Schnitzt {name}",
            _ => $"Holt Material für {name}",
        };
    }

    /// <summary>Caption of a tool slot while the worker gets or makes the tool of that slot (null = not on a trip for it).</summary>
    public static string SlotTripCaption(Unit u, int slot)
    {
        if (u == null || !u.Fetching || u.ToolIn(slot) != null) return null;
        string cls = UnitRules.ToolSlotClass(slot);
        if (u.Making == null) return u.Order == UnitOrder.Gather && UnitRules.ClassOf(u.GatherKind) == cls ? "wird geholt" : null;
        if (ItemDatabase.Get(u.Making)?.ToolClass != cls) return null;
        return u.MakeStage == StageCraft ? "in Arbeit" : "Material …";
    }

    /// <summary>Share of the durability below which a tool slot caption warns ("fast kaputt").</summary>
    public const float LowShare = 0.2f;
}
