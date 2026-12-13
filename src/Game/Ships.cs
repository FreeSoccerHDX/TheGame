using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Serialization;

namespace ModularSandbox.Game;

// 0.40 harbour, passengers and landing (agent W), Godot-free: HarbourRules and ShipyardState (Building.Ships, the queue of
// ordered ships), ShipTexts, and ShoreRules – the place beside a ship where people get on and off (shared by the authority
// and the client's preview). Authority: GameAuthority.Harbour.cs and GameAuthority.Ships.cs.

/// <summary>Ships ordered at a harbour (Building.Ships): paid when ordered, built by its workers one after another.</summary>
public sealed class ShipyardState
{
    /// <summary>Boat kinds in order; the first one is being built.</summary>
    public List<string> Queue { get; set; } = new();
    /// <summary>Work seconds done on the first one.</summary>
    public double Work { get; set; }
    /// <summary>Ships launched so far.</summary>
    public int Built { get; set; }
    /// <summary>"" or why the finished ship cannot be launched.</summary>
    public string Status { get; set; } = "";

    public ShipyardState Clone() => new() { Queue = new List<string>(Queue ?? new List<string>()), Work = Work, Built = Built, Status = Status };
}

/// <summary>Numbers and German texts of the harbour.</summary>
public static class HarbourRules
{
    public const string Harbour = "building.harbour";
    public const int MaxQueue = 5;
    /// <summary>Ships of the clan that lie still within this distance (m) of the launch point are repaired.</summary>
    public const double RepairRange = 60;
    /// <summary>Health one worker mends per second; one plank mends PlankHealth.</summary>
    public const double RepairPerSecond = 5, PlankHealth = 10;
    public const string PlankItem = "item.planks";
    /// <summary>Share of the price that comes back when a ship is broken up.</summary>
    public const double ScrapShare = 0.5;

    public const string TextQueueFull = "Die Werft hat genug Aufträge (höchstens 5)";
    public const string TextNoWater = "Vor dem Hafen ist kein freies Wasser für das fertige Schiff";
    public const string TextWaitWorker = "Wartet auf Arbeiter";
    public const string TextIdle = "Keine Aufträge – bestell ein Schiff";
    public const string TextNoPlanks = "Wartet auf Bretter zum Reparieren";
    public const string TextLaunched = "{0} ist fertig und liegt vor dem Hafen";
    public const string TextBuilding = "Baut: {0}";
    public const string TextRepairing = "Repariert: {0}";

    public static bool IsHarbour(BuildingDef def) => def?.Id == Harbour;
    public static bool Busy(Building b) => b?.Ships?.Queue is { Count: > 0 };
    public static BoatSpec Current(Building b) => Busy(b) && BoatRules.Known(b.Ships.Queue[0]) ? BoatRules.Get(b.Ships.Queue[0]) : null;
    /// <summary>Progress 0..1 of the ship being built.</summary>
    public static double Progress(Building b) => Current(b) is { } s ? Math.Clamp(b.Ships.Work / Math.Max(1, s.BuildSeconds), 0, 1) : 0;

    public static IEnumerable<BoatSpec> Offers => BoatRules.Kinds.Where(k => k.Orderable);
    public static string PriceText(BoatSpec s) => string.Join(", ", s.Cost.Select(c => $"{c.Amount} {ItemDatabase.NameOf(c.Item)}"));
}

/// <summary>German texts around ships and passengers.</summary>
public static class ShipTexts
{
    public const string Full = "Das Schiff ist voll";
    public const string Gone = "Das Schiff ist nicht mehr da";
    public const string NotYours = "Dieses Schiff gehört dir nicht";
    public const string FarShore = "Zu weit vom Ufer – fahr näher an Land oder an einen Steg";
    public const string NoWay = "Kein Weg zum Schiff";
    public const string TooFar = "Geh näher an das Schiff heran";
    public const string Aboard = "Auf dem Schiff geht das nicht – steig erst aus";
    public const string NotHelm = "Das Schiff gehört einem anderen Clan – du fährst nur mit";
    public const string UnitTrip = "Geht an Bord";
    public const string Ashore = "An Land – wartet auf Befehle";
    public const string NotEmpty = "Erst müssen alle aussteigen";
    public const string Sunk = "{0} ist gesunken – alle haben sich an Land gerettet";
    public const string SunkEmpty = "{0} ist gesunken";
    public const string Comes = "{0} kommt zum nächsten Ufer und holt die Leute ab";

    public static string BoardedHero(BoatSpec s) => $"An Bord: {s.Name} – Rechtsklick aufs Wasser oder Bewegungstasten steuern";
    public static string Seats(Boat b) => $"An Bord: {b.Aboard} von {b.Spec.Capacity}";
    public static string Order(Boat b) => b.Order switch
    {
        BoatOrder.Route => "Sucht einen Weg",
        BoatOrder.Sail => "Segelt " + Distance(b.GoalX - b.X, b.GoalZ - b.Z),
        BoatOrder.Steer => "Von Hand gesteuert",
        _ => "Liegt vor Anker",
    };

    static string Distance(double dx, double dz)
    {
        double d = Math.Sqrt(dx * dx + dz * dz);
        return d >= 950 ? string.Format(CultureInfo.GetCultureInfo("de-DE"), "(noch {0:0.0} km)", d / 1000) : $"(noch {Math.Max(0, Math.Round(d / 10) * 10):0} m)";
    }
}

/// <summary>Where people get on and off a ship: the nearest land or pier beside the hull, else shallow water to wade.</summary>
public static class ShoreRules
{
    /// <summary>Ground above this (m over the water) is dry.</summary>
    public const float Dry = 0.05f;
    /// <summary>Deepest water people wade in when no dry place is in reach.</summary>
    public const float Wade = -0.95f;
    /// <summary>Highest bank they climb.</summary>
    public const float High = 5f;
    /// <summary>From a wading place dry land must lie within this distance (m).</summary>
    public const double WadeHome = 100;

    /// <summary>Distance from the middle of the ship within which people get on and off.</summary>
    public static double Reach(BoatSpec s) => s.Length * 0.5 + BoatRules.LandReach;

    /// <summary>A person can stand here: not too steep (an edge on one side, as on a pier, is fine).</summary>
    public static bool Standable(Func<double, double, float> ground, double x, double z, float low)
    {
        float h = ground(x, z);
        if (!(h >= low && h <= High)) return false;
        int level = 0;
        for (int i = 0; i < 4; i++)
        {
            float n = ground(x + (i == 0 ? 0.6 : i == 1 ? -0.6 : 0), z + (i == 2 ? 0.6 : i == 3 ? -0.6 : 0));
            if (Math.Abs(n - h) < 0.45f) level++;
        }
        return level >= 2;
    }

    /// <summary>The landing place of a ship lying at (x, z), or null (only deep water around). <paramref name="free"/>: no tree or building there.</summary>
    public static (double X, double Z, bool Wading)? Landing(BoatSpec s, double x, double z, Func<double, double, float> ground, Func<double, double, bool> free)
    {
        if (ground == null) return null;
        (double X, double Z)? wade = null;
        double reach = Reach(s);
        for (double r = s.Width * 0.5 + 0.6; r <= reach; r += 1)
        {
            int n = Math.Clamp((int)(Math.Tau * r / 1.2), 10, 96);
            for (int i = 0; i < n; i++)
            {
                double a = i * Math.Tau / n, px = x + Math.Cos(a) * r, pz = z + Math.Sin(a) * r;
                float h = ground(px, pz);
                if (h < Wade || h > High || (h < Dry && wade != null)) continue;
                if (!Standable(ground, px, pz, Wade) || (free != null && !free(px, pz))) continue;
                if (h >= Dry) return (px, pz, false);
                wade = (px, pz);
            }
        }
        if (wade is not { } w) return null;
        return WaterRules.NearestLand(ground, w.X, w.Z, WadeHome) != null ? (w.X, w.Z, true) : null;
    }

    /// <summary>Free places for <paramref name="count"/> people around a landing place, the nearest first (the last ones may repeat).</summary>
    public static List<(double X, double Z)> Spots(double x, double z, int count, Func<double, double, float> ground, Func<double, double, bool> free)
    {
        var list = new List<(double X, double Z)>();
        float h = ground?.Invoke(x, z) ?? 0f, low = Math.Min(h - 0.05f, h >= Dry ? Dry : Wade);
        for (int ring = 0; ring < 12 && list.Count < count; ring++)
        {
            int n = ring == 0 ? 1 : ring * 6;
            for (int i = 0; i < n && list.Count < count; i++)
            {
                double a = i * Math.Tau / n, px = x + Math.Cos(a) * ring * 0.8, pz = z + Math.Sin(a) * ring * 0.8;
                if (ring > 0 && ground != null && (Math.Abs(ground(px, pz) - h) > 0.5f + ring * 0.3f || !Standable(ground, px, pz, low))) continue;
                if (free != null && !free(px, pz)) continue;
                list.Add((px, pz));
            }
        }
        if (list.Count == 0) list.Add((x, z));
        for (int i = 0; list.Count < count; i++) list.Add(list[i]);
        return list;
    }
}
