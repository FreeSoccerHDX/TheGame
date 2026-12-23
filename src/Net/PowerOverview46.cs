using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

/// <summary>0.46: one power network in numbers (kW) for the overview.</summary>
public sealed class PowerNetInfo
{
    public List<long> Ids { get; } = new();
    /// <summary>Delivered now / possible if every generator ran.</summary>
    public float Supply, Capacity;
    /// <summary>Wanted now by buildings that need power, and by accelerators and lamps.</summary>
    public float Required, Extra;
    public int Generators, Running, Poles, Consumers;
    /// <summary>Buildings that stand still for lack of power.</summary>
    public List<Building> Stopped { get; } = new();
    /// <summary>The place to show: a stopped building, else the biggest generator, else any member.</summary>
    public Building Focus;
    /// <summary>The building the network is named after.</summary>
    public string Name = "";
    public float Demand => Required + Extra;
    /// <summary>0 = fine, 1 = accelerators or lamps get less, 2 = buildings stand still.</summary>
    public int Level => Stopped.Count > 0 ? 2 : Demand > Supply + 0.01f ? 1 : 0;
}

/// <summary>
/// 0.46 (package B): production, use and bottleneck of every power network of a team. Computed from the synced buildings
/// (Power, PowerDraw, Food.Working), so it is the same on the server and on clients. Godot-free.
/// </summary>
public static class PowerOverview
{
    /// <summary>The networks with at least one building of the team and a generator or consumer, worst and biggest first.</summary>
    public static List<PowerNetInfo> Of(int team, IReadOnlyCollection<Building> all)
    {
        var nets = new Dictionary<int, PowerNetInfo>();
        var own = new HashSet<int>();
        var best = new Dictionary<int, float>();
        if (all == null) return new List<PowerNetInfo>();
        var graph = PowerInfo.Graph(all);
        foreach (var b in all)
        {
            int n = b == null ? -1 : graph.NetworkOf(b.Id);
            var def = n < 0 ? null : BuildingDatabase.Get(b.Def);
            if (def == null) continue;
            if (!nets.TryGetValue(n, out var net)) nets[n] = net = new PowerNetInfo();
            if (VillageRules.TeamOf(b) == team) own.Add(n);
            net.Ids.Add(b.Id);
            if (def.PowerRange > 0) net.Poles++;
            if (def.PowerOutput > 0)
            {
                float output = GeneratorRules.Output(b, def);
                net.Generators++;
                net.Capacity += output;
                if (b.Power > 0.5f)
                {
                    net.Running++;
                    net.Supply += output;
                }
            }
            if (def.PowerUse > 0)
            {
                net.Consumers++;
                bool needs = PowerNeedRules.Requires(def);
                if (PowerRules.ConsumerActive(b, def))
                {
                    if (needs) net.Required += def.PowerUse;
                    else net.Extra += def.PowerUse;
                }
                if (PowerNeedRules.Stopped(b, def)) net.Stopped.Add(b);
            }
            float weight = def.PowerOutput > 0 ? 1000 + def.PowerOutput : def.PowerUse;
            if (net.Focus != null && weight <= best[n]) continue;
            best[n] = weight;
            net.Focus = b;
            net.Name = def.Name;
        }
        foreach (var net in nets.Values) if (net.Stopped.Count > 0) net.Focus = net.Stopped[0];
        return nets.Where(n => own.Contains(n.Key) && n.Value.Generators + n.Value.Consumers > 0).Select(n => n.Value)
            .OrderByDescending(n => n.Level).ThenByDescending(n => n.Capacity).ThenByDescending(n => n.Demand).ThenBy(n => n.Ids[0]).ToList();
    }

    /// <summary>"Erzeugung 250 von 300 kW · Verbrauch 180 kW (davon Pflicht 120 kW)".</summary>
    public static string Numbers(PowerNetInfo n) =>
        $"Erzeugung {n.Supply:0}{(n.Capacity > n.Supply + 0.5f ? $" von {n.Capacity:0}" : "")} kW · Verbrauch {n.Demand:0} kW" + (n.Required > 0 ? $" (davon Pflicht {n.Required:0} kW)" : "");

    /// <summary>The bottleneck in one sentence, with what helps.</summary>
    public static string Bottleneck(PowerNetInfo n)
    {
        string help = n.Generators == 0 ? n.Poles == 0 ? "kein Strommast in Reichweite" : "kein Erzeuger im Netz"
            : n.Running == 0 ? "kein Erzeuger läuft (Brennstoff, Heizer oder Schalter prüfen)"
            : n.Running < n.Generators ? $"es fehlen {Math.Max(1, n.Demand - n.Supply):0} kW, {n.Generators - n.Running} von {n.Generators} Erzeugern stehen still"
            : $"es fehlen {Math.Max(1, n.Demand - n.Supply):0} kW, baue mehr Erzeuger oder Ausbauten";
        if (n.Stopped.Count > 0) return Plural.Text(n.Stopped.Count, "{1} steht still: {2}", "{1} stehen still: {2}", Names(n.Stopped), n.Demand <= n.Supply + 0.01f ? "läuft gleich wieder an" : help);
        if (n.Level == 1) return (n.Supply - n.Required <= 0.01f ? "Beschleuniger und Lampen bekommen nichts: " : $"Beschleuniger und Lampen bekommen {100 * (n.Supply - n.Required) / Math.Max(n.Extra, 0.01f):0} %: ") + help;
        return n.Consumers == 0 ? "Kein Verbraucher angeschlossen" : n.Supply <= 0 ? "Kein Verbrauch, " + help : $"Alles versorgt, {n.Supply - n.Demand:0} kW frei";
    }

    /// <summary>"2× Fabrik, Teslaturm" (at most three types).</summary>
    public static string Names(IReadOnlyList<Building> list)
    {
        var groups = list.GroupBy(b => BuildingDatabase.Get(b.Def)?.Name ?? "Gebäude").OrderByDescending(g => g.Count()).ToList();
        return string.Join(", ", groups.Take(3).Select(g => g.Count() > 1 ? $"{g.Count()}× {g.Key}" : g.Key)) + (groups.Count > 3 ? " …" : "");
    }
}
