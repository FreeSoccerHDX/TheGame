using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

// How a faction settlement grows from a hamlet to a small walled town. Godot-free.
//
// - TownPlan lays out every building a settlement will ever have (SettlementSite.Buildings), in building order: the
//   levels of data/factions.json name the kinds ("house", "field", "wall" = the whole palisade ring …). The order is
//   fixed per world, so the state only needs FactionState.Built (how many of them were finished) and the damage.
// - A stone wall section replaces the palisade section on its place (SettlementBuilding.Replaces).
// - TownRules: cost of the next building (paid with the faction's resources), stores and their goods, strength and
//   guards, all from what stands unbroken. A broken building is repaired before anything new is built.

/// <summary>A kind of settlement building (data/factions.json "kinds").</summary>
public sealed class TownKind
{
    public string Id { get; set; } = "";
    /// <summary>German name.</summary>
    public string Name { get; set; } = "";
    /// <summary>The player building with the same look; what a takeover makes of it.</summary>
    public string Def { get; set; } = "";
    /// <summary>Resources the faction pays (a repair of a broken one: half).</summary>
    public double Cost { get; set; } = 80;
    /// <summary>Hit points in a siege.</summary>
    public float Health { get; set; } = 250;
    /// <summary>Military strength it can hold, and guards it sends out.</summary>
    public double Strength { get; set; }
    public int Guards { get; set; }
    /// <summary>Villagers living there (they come along in a takeover).</summary>
    public int Villagers { get; set; }
    /// <summary>Share of a full store of goods kept there (0 = none).</summary>
    public double Goods { get; set; }
    /// <summary>Part of the ring: no target a siege needs.</summary>
    public bool Ring { get; set; }
    /// <summary>Units and heroes walk through (the open gate).</summary>
    public bool Passable { get; set; }
    /// <summary>Shoots arrows at attackers.</summary>
    public bool Shoots { get; set; }
}

/// <summary>Goods a faction keeps in every store.</summary>
public sealed class TownGoods
{
    public string Item { get; set; } = "";
    /// <summary>Most of it in one full store.</summary>
    public int Count { get; set; } = 20;
}

/// <summary>The fixed plan of a settlement: every building in the order it is built.</summary>
public static class TownPlan
{
    /// <summary>The ring runs along the cells Low .. High-1 around the centre.</summary>
    public const int Low = -26, High = 26;
    /// <summary>Half the width of the open gate.</summary>
    public const int GateHalf = 2;

    static readonly double[] Columns = { -20, -13.5, -7, 0, 7, 13.5, 20 };

    public static List<SettlementBuilding> Make(FactionData data, int seed, int id, double cx, double cz, string archetype)
    {
        var rng = new Random(unchecked(seed * 31 + id * 7717 + 11));
        var swap = data.Archetypes.FirstOrDefault(q => q.Id == archetype)?.Swap;
        int x0 = (int)Math.Round(cx), z0 = (int)Math.Round(cz), gate = rng.Next(4);
        var list = new List<SettlementBuilding>();
        // Free places: a grid with lanes between, without the middle (hall) and the road to the gate.
        var free = new List<(double X, double Z, double Roll)>();
        foreach (double dz in Columns)
        foreach (double dx in Columns)
        {
            double roll = rng.NextDouble();
            if (dx == 0 && dz == 0) continue;
            var (along, side) = Turned(dx, dz, gate);
            if (Math.Abs(along) < 1 && side > 0) continue;
            free.Add((dx, dz, roll));
        }
        for (int level = 0; level < data.Levels.Count; level++)
            foreach (string entry in data.Levels[level].Builds ?? new List<string>())
            {
                string kind = swap != null && swap.TryGetValue(entry, out var other) ? other : entry;
                switch (kind)
                {
                    case "hall":
                        list.Add(Place(data, kind, level, x0, z0, rng.Next(4)));
                        break;
                    case "wall":
                        foreach (var f in Ring(gate)) list.Add(Section(kind, level, f, x0, z0, -1));
                        break;
                    case "gate":
                        list.Add(Section(kind, level, Strip(gate, -GateHalf, GateHalf), x0, z0, -1));
                        break;
                    case "stonewall":
                    case "stonegate":
                        string old = kind == "stonegate" ? "gate" : "wall";
                        for (int i = 0, n = list.Count; i < n; i++)
                        {
                            if (list[i].Kind != old || list[i].ReplacedBy >= 0) continue;
                            list[i].ReplacedBy = list.Count;
                            list.Add(Section(kind, level, list[i].Footprint, 0, 0, i));
                        }
                        break;
                    case "gatetower":
                        foreach (int s in new[] { -1, 1 })
                        {
                            var (tx, tz) = Turned(s * 4, 24, gate, back: true);
                            list.Add(Section("tower", level, new Footprint((int)tx - 1, (int)tz - 1, 2, 2), x0, z0, -1));
                        }
                        break;
                    case "corner":
                        foreach (var (sx, sz) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) })
                            list.Add(Section("tower", level, new Footprint(sx > 0 ? High - 3 : Low + 1, sz > 0 ? High - 3 : Low + 1, 2, 2), x0, z0, -1));
                        break;
                    default:
                        if (free.Count == 0) break;
                        var spot = free.OrderBy(s => Score(kind, s.X, s.Z, s.Roll, gate)).First();
                        free.Remove(spot);
                        list.Add(Place(data, kind, level, x0 + spot.X, z0 + spot.Z, rng.Next(4)));
                        break;
                }
            }
        return list;
    }

    /// <summary>Lower = built there first: homes and stores near the hall, fields outside, the barracks at the gate.</summary>
    static double Score(string kind, double x, double z, double roll, int gate)
    {
        double d = Math.Sqrt(x * x + z * z);
        var (along, side) = Turned(x, z, gate);
        return kind switch
        {
            "field" => -d + roll * 6,
            "barracks" => Math.Sqrt(along * along + (side - 16) * (side - 16)) + roll * 4,
            _ => d + roll * 8,
        };
    }

    /// <summary>A point seen from the gate's side (along it, towards it), or <paramref name="back"/> from there to x, z.</summary>
    static (double, double) Turned(double x, double z, int gate, bool back = false) => gate switch
    {
        0 => (x, z),
        1 => (z, x),
        2 => (x, -z),
        _ => back ? (-z, x) : (z, -x),
    };

    /// <summary>A strip of the ring on a side (0 = +Z, 1 = +X, 2 = -Z, 3 = -X) between two points along it.</summary>
    static Footprint Strip(int side, int from, int to) => side switch
    {
        0 => new Footprint(from, High - 1, to - from, 1),
        1 => new Footprint(High - 1, from, 1, to - from),
        2 => new Footprint(from, Low, to - from, 1),
        _ => new Footprint(Low, from, 1, to - from),
    };

    static IEnumerable<Footprint> Ring(int gate)
    {
        for (int k = 0; k < 4; k++)
        {
            int side = (gate + k) % 4, end = side % 2 == 0 ? High : High - 1;
            var cuts = k == 0 ? new[] { -end, -14, -GateHalf, GateHalf, 14, end } : new[] { -end, -9, 9, end };
            for (int i = 0; i + 1 < cuts.Length; i++)
                if (cuts[i] != -GateHalf) yield return Strip(side, cuts[i], cuts[i + 1]);
        }
    }

    static SettlementBuilding Section(string kind, int level, Footprint f, int x0, int z0, int replaces)
    {
        var at = new Footprint(f.X0 + x0, f.Z0 + z0, f.W, f.D);
        return new SettlementBuilding { Kind = kind, Level = level, X = at.CenterX, Z = at.CenterZ, Footprint = at, Rotation = f.D > f.W ? 1 : 0, Replaces = replaces };
    }

    static SettlementBuilding Place(FactionData data, string kind, int level, double x, double z, int rotation)
    {
        var def = BuildingDatabase.Get(data.Kind(kind)?.Def);
        int sx = def?.SizeX ?? 4, sz = def?.SizeZ ?? 4;
        var f0 = Footprint.Of(sx, sz, 0, 0, rotation);
        var f = Footprint.Of(sx, sz, (int)Math.Round(x - f0.W * 0.5), (int)Math.Round(z - f0.D * 0.5), rotation);
        return new SettlementBuilding { Kind = kind, Level = level, X = f.CenterX, Z = f.CenterZ, Rotation = rotation, Footprint = f };
    }
}

/// <summary>Growth, repair, stores and guards of a settlement.</summary>
public static class TownRules
{
    /// <summary>Strength one guard stands for (lost when he falls).</summary>
    public const double StrengthPerGuard = 6;
    /// <summary>Most guards at once.</summary>
    public const int MaxGuards = 24;
    /// <summary>A repair costs this share of the building.</summary>
    public const double RepairShare = 0.5;
    /// <summary>World seconds without a blow before anybody builds or repairs again.</summary>
    public const double CalmSeconds = 180;
    /// <summary>Strategy ticks in which an empty store fills.</summary>
    public const int FillTicks = 30;
    /// <summary>Share of the goods left in unbroken stores that a surrender hands over at once.</summary>
    public const double SurrenderGoods = 0.5;
    /// <summary>Most resources saved up.</summary>
    public const double MaxResources = 400;
    /// <summary>Town towers: range (m), seconds between arrows, damage.</summary>
    public const double TowerRange = 20, TowerSeconds = 2.4;
    public const float TowerDamage = 9f;
    /// <summary>Attackers this close to the edge call the guards; they go in again after this long without any (s).</summary>
    public const double AlarmMargin = 10, QuietSeconds = 40;

    public const string GuardSpear = "guard_spear", GuardBow = "guard_bow";

    public const string TextAnnexButton = "Eingliedern";
    public const string TextAnnexTooltip = "Die Siedlung wird Teil deines Dorfes: Gebäude, Vorräte und Bewohner gehören dir.\nZerstörte Häuser übernimmst du als Ruinen. Es gibt dann keinen Tribut und keinen Handel mehr.";
    public const string TextAnnexNotBeaten = "Eingliedern kannst du nur eine Siedlung, die dir unterworfen ist";

    public static string TextAnnexed(string name, int buildings, int people) =>
        $"{name} gehört jetzt deinem Clan: {buildings} Gebäude" + (people == 0 ? "" : people == 1 ? ", 1 neuer Arbeiter" : $", {people} neue Arbeiter");
    public static string TextAnnexedOthers(string name, string team) => $"{team} hat {name} übernommen";
    public static string TextGuards(string name) => $"Die Wache von {name} rückt aus";
    public static string TextLoot(string name, string goods) => $"Lager von {name} aufgebrochen: {goods}";

    public static bool IsGuardKind(string kind) => kind is GuardSpear or GuardBow;

    /// <summary>The building under way (index of SettlementSite.Buildings): a broken one first, else the next of the plan; -1 = the town is complete.</summary>
    public static int Next(SettlementSite site, FactionState s)
    {
        if (site == null || s == null) return -1;
        if (s.Damage != null)
        {
            int broken = -1;
            foreach (int i in s.Damage.Keys)
                if ((broken < 0 || i < broken) && ConquestRules.IsStanding(site, s, i) && ConquestRules.Broken(s, site, i)) broken = i;
            if (broken >= 0) return broken;
        }
        return s.Built < site.Buildings.Count ? s.Built : -1;
    }

    /// <summary>Resources the building under way costs.</summary>
    public static double Cost(SettlementSite site, FactionState s, int index, FactionData data = null)
    {
        if (site == null || index < 0 || index >= site.Buildings.Count) return 0;
        double cost = (data ?? FactionDatabase.Data).Kind(site.Buildings[index].Kind)?.Cost ?? 80;
        return index < s.Built ? cost * RepairShare : cost;
    }

    /// <summary>0..1: how far the building under way is.</summary>
    public static double Progress(SettlementSite site, FactionState s)
    {
        double cost = Cost(site, s, Next(site, s));
        return cost <= 0 ? 0 : Math.Clamp(s.Resources / cost, 0, 1);
    }

    /// <summary>Finishes the building under way when its cost is there. Returns its index, or -1.</summary>
    public static int Advance(SettlementSite site, FactionState s, FactionData data = null)
    {
        int i = Next(site, s);
        if (i < 0 || s.Resources < Cost(site, s, i, data)) return -1;
        s.Resources -= Cost(site, s, i, data);
        if (i < s.Built) s.Damage.Remove(i);
        else
        {
            s.Built++;
            if (site.Buildings[i].Replaces >= 0) s.Damage?.Remove(site.Buildings[i].Replaces);
            s.Level = LevelAt(site, s.Built);
        }
        if (s.Damage is { Count: 0 }) s.Damage = null;
        return i;
    }

    /// <summary>The highest level whose buildings were all built.</summary>
    public static int LevelAt(SettlementSite site, int built)
    {
        if (site.Buildings.Count == 0) return 0;
        if (built >= site.Buildings.Count) return site.Buildings[^1].Level;
        return Math.Max(0, site.Buildings[built].Level - 1);
    }

    /// <summary>How many buildings a settlement of a level has finished.</summary>
    public static int BuiltAt(SettlementSite site, int level) => site.Buildings.Count(b => b.Level <= level);

    static IEnumerable<TownKind> Whole(SettlementSite site, FactionState s, FactionData data)
    {
        foreach (int i in ConquestRules.StandingIndexes(site, s))
            if (!ConquestRules.Broken(s, site, i) && data.Kind(site.Buildings[i].Kind) is { } k) yield return k;
    }

    /// <summary>Share of the standing buildings that are not broken.</summary>
    public static double WholeShare(SettlementSite site, FactionState s)
    {
        int all = 0, whole = 0;
        foreach (int i in ConquestRules.StandingIndexes(site, s))
        {
            all++;
            if (!ConquestRules.Broken(s, site, i)) whole++;
        }
        return all == 0 ? 0 : (double)whole / all;
    }

    /// <summary>Most strength the standing buildings can hold.</summary>
    public static double StrengthCap(SettlementSite site, FactionState s, FactionData data = null) => Whole(site, s, data ?? FactionDatabase.Data).Sum(k => k.Strength);

    /// <summary>Guards the settlement can send out now: by its buildings, and no more than its strength carries.</summary>
    public static int Guards(SettlementSite site, FactionState s, FactionData data = null) =>
        Math.Min(Math.Min(MaxGuards, Whole(site, s, data ?? FactionDatabase.Data).Sum(k => k.Guards)), (int)Math.Floor((s?.Strength ?? 0) / StrengthPerGuard + 1e-9));

    public static int Villagers(SettlementSite site, FactionState s, FactionData data = null) => Whole(site, s, data ?? FactionDatabase.Data).Sum(k => k.Villagers);

    /// <summary>Full stores (the hall counts as a part of one).</summary>
    public static double Stores(SettlementSite site, FactionState s, FactionData data = null) => Whole(site, s, data ?? FactionDatabase.Data).Sum(k => k.Goods);

    /// <summary>Fills the stores by a share of their room.</summary>
    public static void Fill(SettlementSite site, FactionState s, double share, FactionData data = null)
    {
        data ??= FactionDatabase.Data;
        double stores = Stores(site, s, data);
        if (stores <= 0) return;
        s.Goods ??= new Dictionary<string, int>();
        foreach (var g in data.Archetypes.FirstOrDefault(a => a.Id == s.Archetype)?.Goods ?? new List<TownGoods>())
        {
            int cap = (int)Math.Floor(g.Count * stores), have = s.Goods.GetValueOrDefault(g.Item);
            if (have < cap) s.Goods[g.Item] = Math.Min(cap, have + (int)Math.Ceiling(cap * share));
        }
    }

    /// <summary>Takes a share of the goods out of the stores.</summary>
    public static List<ItemStack> TakeGoods(FactionState s, double share)
    {
        var list = new List<ItemStack>();
        if (s?.Goods == null) return list;
        foreach (var (item, count) in s.Goods.OrderBy(g => g.Key, StringComparer.Ordinal).ToList())
        {
            int n = Math.Min(count, (int)Math.Round(count * Math.Clamp(share, 0, 1)));
            if (n <= 0) continue;
            s.Goods[item] = count - n;
            list.Add(new ItemStack(item, n));
        }
        return list;
    }

    /// <summary>What falls out of a store that just broke: its part of all goods.</summary>
    public static List<ItemStack> StoreLoot(SettlementSite site, FactionState s, int index, FactionData data = null)
    {
        double own = (data ?? FactionDatabase.Data).Kind(site.Buildings[index].Kind)?.Goods ?? 0;
        return own <= 0 ? new List<ItemStack>() : TakeGoods(s, own / (own + Stores(site, s, data)));
    }

    /// <summary>The hall is broken, or everything but the ring: the settlement gives up once no guard stands any more.</summary>
    public static bool Beaten(SettlementSite site, FactionState s, FactionData data = null)
    {
        data ??= FactionDatabase.Data;
        bool any = false, all = true;
        foreach (int i in ConquestRules.StandingIndexes(site, s))
        {
            var b = site.Buildings[i];
            bool broken = ConquestRules.Broken(s, site, i);
            if (b.Kind == "hall" && broken) return true;
            if (data.Kind(b.Kind)?.Ring == true) continue;
            any = true;
            all &= broken;
        }
        return any && all;
    }
}
