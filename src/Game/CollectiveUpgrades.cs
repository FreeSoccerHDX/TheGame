using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

// 0.40 collective upgrades (research "Bauplanung", school): the town centre's tab "Ausbauten" lists the team's buildings by
// type, upgrade line and level (Groups) and orders many upgrades with one command (CollectiveUpgradeCommand). The whole
// order is paid at once out of the stockpile, or nothing is (Plan); the material is reserved for each building like for a
// single upgrade, and carriers bring it. The upgrades then wait in a line (Building.UpgradeQueue, nearest to the town centre
// first); the authority lets only as many go on at once as Parallel allows, so the village keeps working.
// Godot-free; authority: src/Net/GameAuthority.CollectiveUpgrades.cs, window: src/UI/CollectiveUpgradeTab.cs.

/// <summary>One line of an order: <paramref name="Count"/> buildings of a type whose upgrade line <paramref name="Kind"/> (UpgradeLines) has <paramref name="Done"/> steps.</summary>
public sealed record UpgradeOrder(string Def, string Kind, int Done, int Count);

/// <summary>Buildings of one type and level that can take the next step of one upgrade line.</summary>
public sealed class UpgradeGroup
{
    public string Def { get; init; }
    public string Kind { get; init; }
    public int Done { get; init; }
    public List<Building> Buildings { get; } = new();
    public List<BuildCost> Cost { get; init; }
    public (string Def, string Kind, int Done) Key => (Def, Kind, Done);
}

public static class CollectiveRules
{
    public const string Tech = "tech.building_plan";
    /// <summary>Most lines of one order (more are refused).</summary>
    public const int MaxOrders = 200;
    /// <summary>Upgrades built at the same time: at least one, one per <see cref="WorkersPerUpgrade"/> workers or half the idle ones, at most <see cref="MaxParallel"/>.</summary>
    public const int WorkersPerUpgrade = 8, MaxParallel = 12;
    /// <summary>A started upgrade without any progress for this long (seconds) no longer holds up the waiting ones.</summary>
    public const double StallSeconds = 180;

    public const string TextLocked = "Gemeinsame Ausbauten brauchen die Forschung „Bauplanung“ (Zeitalter Handwerk, Schule)";
    public const string TextNothing = "Nichts ausgewählt";
    public const string TextChanged = "So viele Gebäude können das gerade nicht – bitte neu auswählen";

    public static bool Unlocked(TechTeamData t) => t?.Has(Tech) == true;

    public static int Parallel(int workers, int idle) => Math.Clamp(Math.Max(workers / WorkersPerUpgrade, idle / 2), 1, MaxParallel);

    /// <summary>The upgrade of the building is paid and waits for its turn.</summary>
    public static bool Queued(Building b) => b?.Upgrade != null && b.UpgradeQueue != 0;

    /// <summary>The building can take the next step of a line now (costs and demolition aside: those too are checked here).</summary>
    static bool Open(Building b, BuildingDef def, string kind, int storeMax, int seed, int teamAge) =>
        UpgradeLines.Has(def, kind) && b.Upgrade == null && !DemolishRules.Running(b) && UpgradeLines.Problem(b, def, kind, storeMax, seed, teamAge) == null;

    /// <summary>The team's buildings that can be upgraded, grouped by type, line and level; sorted by name, line, level.</summary>
    public static List<UpgradeGroup> Groups(IEnumerable<Building> buildings, int team, int storeMax, int seed, int teamAge = int.MaxValue)
    {
        var groups = new Dictionary<(string, string, int), UpgradeGroup>();
        foreach (var b in buildings ?? Enumerable.Empty<Building>())
        {
            if (b == null || b.Construction != null || VillageRules.TeamOf(b) != team) continue;
            var def = BuildingDatabase.Get(b.Def);
            if (def == null || WonderRules.Is(def)) continue; // 0.46: a section of the wonder is started at the wonder
            foreach (var kind in UpgradeLines.Kinds)
            {
                if (!Open(b, def, kind, storeMax, seed, teamAge)) continue;
                int done = UpgradeLines.Done(b, kind);
                if (!groups.TryGetValue((b.Def, kind, done), out var g))
                    groups[(b.Def, kind, done)] = g = new UpgradeGroup { Def = b.Def, Kind = kind, Done = done, Cost = UpgradeLines.Cost(def, kind, done) };
                g.Buildings.Add(b);
            }
        }
        return groups.Values.OrderBy(g => BuildingDatabase.Get(g.Def)?.Name ?? g.Def, StringComparer.CurrentCulture).ThenBy(g => g.Def, StringComparer.Ordinal)
            .ThenBy(g => IndexOf(g.Kind)).ThenBy(g => g.Done).ToList();
    }

    static int IndexOf(string kind)
    {
        for (int i = 0; i < UpgradeLines.Kinds.Count; i++)
            if (UpgradeLines.Kinds[i] == kind) return i;
        return UpgradeLines.Kinds.Count;
    }

    /// <summary>
    /// Picks the buildings of an order: of each line the ones nearest to (<paramref name="cx"/>, <paramref name="cz"/>), no building twice
    /// (those no other line of the order could use are taken first). Null = not possible as ordered. The result is sorted by distance.
    /// </summary>
    public static List<(Building B, string Kind)> Pick(IReadOnlyList<UpgradeGroup> groups, IReadOnlyCollection<UpgradeOrder> orders, double cx, double cz)
    {
        if (orders == null || orders.Count == 0 || orders.Count > MaxOrders) return null;
        var lines = new List<(UpgradeGroup G, int Count)>();
        foreach (var o in orders)
        {
            if (o == null || o.Count <= 0) continue;
            var g = groups.FirstOrDefault(x => x.Def == o.Def && x.Kind == UpgradeLines.Valid(o.Kind) && x.Done == o.Done);
            if (g == null || o.Count > g.Buildings.Count || lines.Any(l => l.G == g)) return null;
            lines.Add((g, o.Count));
        }
        if (lines.Count == 0) return null;
        var uses = new Dictionary<long, int>();
        foreach (var (g, _) in lines)
            foreach (var b in g.Buildings) uses[b.Id] = uses.GetValueOrDefault(b.Id) + 1;
        double Distance(Building b)
        {
            var f = b.GetFootprint();
            double dx = f.CenterX - cx, dz = f.CenterZ - cz;
            return dx * dx + dz * dz;
        }
        var taken = new HashSet<long>();
        var result = new List<(Building B, string Kind)>();
        foreach (var (g, count) in lines.OrderBy(l => l.G.Buildings.Count - l.Count))
        {
            var pick = g.Buildings.Where(b => !taken.Contains(b.Id)).OrderBy(b => uses[b.Id]).ThenBy(Distance).ThenBy(b => b.Id).Take(count).ToList();
            if (pick.Count < count) return null;
            foreach (var b in pick)
            {
                taken.Add(b.Id);
                result.Add((b, g.Kind));
            }
        }
        return result.OrderBy(r => Distance(r.B)).ThenBy(r => r.B.Id).ToList();
    }

    /// <summary>Material of all lines together.</summary>
    public static List<BuildCost> Total(IReadOnlyList<UpgradeGroup> groups, IEnumerable<UpgradeOrder> orders)
    {
        var sum = new Dictionary<string, long>(StringComparer.Ordinal);
        var keys = new List<string>();
        foreach (var o in orders ?? Enumerable.Empty<UpgradeOrder>())
        {
            if (o == null || o.Count <= 0) continue;
            var g = groups.FirstOrDefault(x => x.Def == o.Def && x.Kind == UpgradeLines.Valid(o.Kind) && x.Done == o.Done);
            foreach (var c in g?.Cost ?? new List<BuildCost>())
            {
                if (!sum.ContainsKey(c.Item)) keys.Add(c.Item);
                sum[c.Item] = sum.GetValueOrDefault(c.Item) + (long)c.Amount * o.Count;
            }
        }
        return keys.Select(k => new BuildCost { Item = k, Amount = (int)Math.Min(int.MaxValue, sum[k]) }).ToList();
    }

    /// <summary>How many times a cost can be paid out of a stockpile (after <paramref name="spent"/> of it).</summary>
    public static int Affordable(IEnumerable<BuildCost> cost, Func<string, int> have, IReadOnlyCollection<BuildCost> spent = null)
    {
        int n = int.MaxValue;
        foreach (var c in cost ?? Enumerable.Empty<BuildCost>())
            if (c.Amount > 0) n = Math.Min(n, Math.Max(0, have(c.Item) - (spent?.Where(s => s.Item == c.Item).Sum(s => s.Amount) ?? 0)) / c.Amount);
        return n == int.MaxValue ? 0 : n;
    }

    /// <summary>"Im Dorflager fehlen: 20 Bretter, 5 Eisenbarren"; null = enough.</summary>
    public static string Missing(IEnumerable<BuildCost> total, Func<string, int> have)
    {
        var lack = (total ?? Enumerable.Empty<BuildCost>()).Where(c => have(c.Item) < c.Amount).Select(c => new BuildCost { Item = c.Item, Amount = c.Amount - have(c.Item) }).ToList();
        return lack.Count == 0 ? null : $"Im Dorflager fehlen: {UpgradeRules.CostText(lack)}";
    }

    /// <summary>
    /// The most buildings of a line the player can choose: those there are and the stockpile can pay next to the other lines
    /// of the order; buildings another line needs (the same mine for "Ausbau" and "Fokus") do not count twice.
    /// </summary>
    public static int MaxCount(IReadOnlyList<UpgradeGroup> groups, UpgradeGroup g, IReadOnlyCollection<UpgradeOrder> others, Func<string, int> have)
    {
        int max = Math.Min(g.Buildings.Count, Affordable(g.Cost, have, Total(groups, others)));
        bool shared = others.Any(o => o.Count > 0 && o.Def == g.Def);
        while (shared && max > 0 && Pick(groups, others.Append(new UpgradeOrder(g.Def, g.Kind, g.Done, max)).ToList(), 0, 0) == null) max--;
        return max;
    }

    /// <summary>What the next step of a group brings ("Arbeiter 1 → 2", "Erz ×2").</summary>
    public static string EffectText(UpgradeGroup g)
    {
        var def = BuildingDatabase.Get(g.Def);
        var first = g.Buildings.FirstOrDefault();
        return g.Kind switch
        {
            null => first == null ? "" : UpgradeRules.EffectText(first, def),
            StoreRules.KindCapacity => $"+{StoreRules.PercentPerLevel} % Platz",
            StoreRules.KindSpeed => "Schneller ein- und auslagern",
            FocusRules.Kind => "Doppelt so viel Erz (höchstens 90 %)",
            _ => "",
        };
    }

    /// <summary>"Stufe 1 → 2".</summary>
    public static string LevelText(string kind, int done) => $"Stufe {UpgradeLines.ShownLevel(kind, done)} → {UpgradeLines.ShownLevel(kind, done + 1)}";
}
