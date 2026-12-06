using System;
using System.Collections.Generic;
using System.Linq;

namespace ModularSandbox.Game;

// 0.31 trade goods (playtest feedback): trades between clans/players use only what the trading player has with
// him: the hero's inventory and the loads of the team's workers that walk with him (within EscortRadius of the
// hero). Never the clan stockpile. Received goods go into the hero's inventory. Shared by the authority (checks on
// offer and on accept, atomic) and the diplomacy window (what is available). Godot-free.
public static class TradeGoods
{
    /// <summary>Workers of the team within this distance (m) of the hero count as accompanying carriers.</summary>
    public const double EscortRadius = 10.0;

    public const string TextMissing = "Nicht genug dabei";
    public const string TextNoRoom = "Kein Platz im Rucksack für";
    public const string TextGoneFailed = "Handel gescheitert – die Waren sind nicht mehr da";
    public const string TextSource = "Gehandelt wird nur, was dein Held im Rucksack trägt oder Arbeiter deines Clans in seiner Nähe (bis 10 m) tragen – nicht das Lager.";

    /// <summary>Loaded workers of <paramref name="team"/> near the hero, nearest first.</summary>
    public static List<Unit> Escorts(IEnumerable<Unit> units, int team, double x, double z)
    {
        var list = new List<(Unit U, double D)>();
        foreach (var u in units ?? Enumerable.Empty<Unit>())
        {
            if (u.Kind != UnitRules.Worker || u.Team != team || string.IsNullOrEmpty(u.Carry) || u.CarryCount <= 0) continue;
            double dx = u.X - x, dz = u.Z - z, d = dx * dx + dz * dz;
            if (d <= EscortRadius * EscortRadius) list.Add((u, d));
        }
        return list.OrderBy(e => e.D).ThenBy(e => e.U.Id).Select(e => e.U).ToList();
    }

    /// <summary>Count of an item the hero has with him: inventory plus the escorts' loads.</summary>
    public static int Count(Inventory hero, IEnumerable<Unit> escorts, string item)
    {
        long n = hero?.Count(item) ?? 0;
        foreach (var u in escorts ?? Enumerable.Empty<Unit>())
            if (u.Carry == item) n += Math.Max(0, u.CarryCount);
        return (int)Math.Min(n, int.MaxValue);
    }

    /// <summary>All items the hero has with him: item → (inventory, workers), sorted by name id.</summary>
    public static SortedDictionary<string, (int Hero, int Workers)> Available(Inventory hero, IEnumerable<Unit> escorts)
    {
        var d = new SortedDictionary<string, (int Hero, int Workers)>(StringComparer.Ordinal);
        if (hero != null)
            for (int i = 0; i < hero.SlotCount; i++)
            {
                var s = hero[i];
                if (s.IsEmpty) continue;
                var cur = d.GetValueOrDefault(s.Item);
                d[s.Item] = (cur.Hero + s.Count, cur.Workers);
            }
        foreach (var u in escorts ?? Enumerable.Empty<Unit>())
        {
            if (string.IsNullOrEmpty(u.Carry) || u.CarryCount <= 0) continue;
            var cur = d.GetValueOrDefault(u.Carry);
            d[u.Carry] = (cur.Hero, cur.Workers + u.CarryCount);
        }
        return d;
    }

    /// <summary>One part of a payment: from the hero's inventory (Unit null) or from a worker's load.</summary>
    public readonly record struct Take(string Item, int Count, Unit From);

    /// <summary>
    /// How the lines are paid: per line the hero's inventory first, then the escorts nearest first. Null and the German
    /// reason ("Nicht genug dabei: Holz") when anything is short.
    /// </summary>
    public static List<Take> Plan(IEnumerable<ItemStack> lines, Inventory hero, IReadOnlyList<Unit> escorts, out string problem)
    {
        problem = null;
        var plan = new List<Take>();
        var used = new Dictionary<long, int>();
        foreach (var l in lines ?? Enumerable.Empty<ItemStack>())
        {
            int left = l.Count;
            int fromHero = Math.Min(left, hero?.Count(l.Item) ?? 0);
            if (fromHero > 0) plan.Add(new Take(l.Item, fromHero, null));
            left -= fromHero;
            foreach (var u in escorts ?? Array.Empty<Unit>())
            {
                if (left <= 0) break;
                if (u.Carry != l.Item) continue;
                int has = u.CarryCount - used.GetValueOrDefault(u.Id);
                int take = Math.Min(left, has);
                if (take <= 0) continue;
                used[u.Id] = used.GetValueOrDefault(u.Id) + take;
                plan.Add(new Take(l.Item, take, u));
                left -= take;
            }
            if (left > 0)
            {
                problem = $"{TextMissing}: {DiplomacyRules.ItemName(l.Item)}";
                return null;
            }
        }
        return plan;
    }

    /// <summary>
    /// Room check of one side: after the hero's share of <paramref name="pay"/> left the inventory, do all of
    /// <paramref name="receive"/> fit? Works on a copy; null = fits, else the German reason.
    /// </summary>
    public static string RoomProblem(Inventory hero, IEnumerable<Take> pay, IEnumerable<ItemStack> receive)
    {
        var recv = (receive ?? Enumerable.Empty<ItemStack>()).ToList();
        if (recv.Count == 0) return null;
        if (hero == null) return $"{TextNoRoom} {DiplomacyRules.ItemName(recv[0].Item)}";
        var copy = new Inventory(hero.SlotCount);
        copy.LoadData(hero.ToData());
        foreach (var t in pay ?? Enumerable.Empty<Take>())
            if (t.From == null) copy.Remove(t.Item, t.Count);
        foreach (var r in recv)
            if (copy.Add(r.Item, r.Count) > 0) return $"{TextNoRoom} {DiplomacyRules.ItemName(r.Item)}";
        return null;
    }

    /// <summary>Takes a plan out of the inventory and the workers' loads (check first). Returns the workers changed.</summary>
    public static List<Unit> Apply(Inventory hero, IEnumerable<Take> plan)
    {
        var changed = new List<Unit>();
        foreach (var t in plan ?? Enumerable.Empty<Take>())
        {
            if (t.From == null)
            {
                hero?.Remove(t.Item, t.Count);
                continue;
            }
            var u = t.From;
            u.CarryCount = Math.Max(0, u.CarryCount - t.Count);
            if (u.CarryCount == 0)
            {
                u.Carry = null;
                u.Delivering = false;
            }
            if (!changed.Contains(u)) changed.Add(u);
        }
        return changed;
    }

    /// <summary>"12× Holz (10 Rucksack, 2 Arbeiter)" lines of what the hero has with him (UI).</summary>
    public static string AvailableText(SortedDictionary<string, (int Hero, int Workers)> available, Func<string, bool> tradeable)
    {
        var parts = available.Where(kv => tradeable(kv.Key) && kv.Value.Hero + kv.Value.Workers > 0)
            .Select(kv => $"{kv.Value.Hero + kv.Value.Workers}× {DiplomacyRules.ItemName(kv.Key)}"
                          + (kv.Value.Workers > 0 ? $" ({(kv.Value.Hero > 0 ? $"{kv.Value.Hero} Rucksack, " : "")}{kv.Value.Workers} Arbeiter)" : ""))
            .ToList();
        return parts.Count == 0 ? "nichts" : string.Join(", ", parts);
    }

    /// <summary>Items that may be traded: real items that can be stored (no water, no Nahrung points).</summary>
    public static bool Tradeable(string item) => ItemDatabase.Get(item) != null && VillageRules.CanDeposit(item);
}
