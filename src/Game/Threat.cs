using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

// The threat budget: how much may attack one colony at once. Godot-free rules shared by the authority (GameAuthority.Raids.cs)
// and the tests; the numbers are in data/enemies.json ("raids" and the "raid…" values of the modes).
//
// A colony has an economic worth (workers, buildings, age) and a defence worth (soldiers, towers, walls). The budget is
// what the economy attracts; a colony without defence meets only UndefendedShare of it, and every point of defence adds
// DefenceShare (< 1) of itself until the full economic budget is reached. So soldiers always gain more than they attract.
// One raid spends the budget on attackers (RaidPlan); bandit camps, factions and world events all share it.

/// <summary>What the threat budget looks at: one colony right now.</summary>
public readonly record struct ColonyFacts(int Workers, int Buildings, int Age, int Soldiers = 0, int Towers = 0, int WallTier = -1, int WallPieces = 0, double Seconds = double.MaxValue, int Raids = 99);

/// <summary>Numbers of the raids (data/enemies.json "raids").</summary>
public sealed class RaidRules
{
    /// <summary>World seconds between the warning and the arrival.</summary>
    public double WarnSeconds { get; set; } = 75;
    /// <summary>World seconds a raid lasts before the attackers go home; a scout stays only ScoutSeconds.</summary>
    public double RaidSeconds { get; set; } = 180;
    public double ScoutSeconds { get; set; } = 45;
    /// <summary>Attackers appear this far from the raided town centre, on the side they come from.</summary>
    public double SpawnDistance { get; set; } = 80;
    /// <summary>Economic worth per worker and building (0.44: the worth of the age is "threat" in ages.json, AgeRules.Threat).</summary>
    public double WorkerPoints { get; set; } = 0.1;
    public double BuildingPoints { get; set; } = 0.05;
    /// <summary>Defence worth of a soldier, a manned tower, a palisade and a stone wall around the village.</summary>
    public double SoldierPoints { get; set; } = 1.2;
    public double TowerPoints { get; set; } = 2;
    public double PalisadePoints { get; set; } = 1;
    public double StonePoints { get; set; } = 2;
    /// <summary>Share of the economic worth a colony without any defence meets, and the share of its defence worth added to it.</summary>
    public double UndefendedShare { get; set; } = 0.9;
    public double DefenceShare { get; set; } = 0.35;
    /// <summary>Share of the budget of the first raid; every raid survived adds RaidStep until the full budget.</summary>
    public double FirstShare { get; set; } = 0.6;
    public double RaidStep { get; set; } = 0.2;
    /// <summary>Most points and most attackers of one raid.</summary>
    public double MaxPoints { get; set; } = 30;
    public int MaxUnits { get; set; } = 18;
    /// <summary>0.49: the cap grows from this many residents on, up to 1 + LargeShare of it LargeSpan residents later.</summary>
    public int LargeWorkers { get; set; } = 150;
    public double LargeSpan { get; set; } = 450;
    public double LargeShare { get; set; } = 0.5;
    /// <summary>0.49: a raid splits up only into parts of at least this many attackers (ages.json "raidSides").</summary>
    public int SideUnits { get; set; } = 6;
    /// <summary>A colony with fewer workers and no soldiers meets at most SmallUnits weak bandits.</summary>
    public int SmallWorkers { get; set; } = 20;
    public int SmallUnits { get; set; } = 3;
    /// <summary>Below this budget only plain bandits come, no trained warriors or archers.</summary>
    public double TrainedPoints { get; set; } = 4;
    /// <summary>Share of the budget spent on archers (after the ram).</summary>
    public double ArcherShare { get; set; } = 0.35;
    /// <summary>0.45: share of the archers' budget for crossbowmen (ages with AgeRules.RaidCrossbows) and the most of them in one raid.</summary>
    public double CrossbowShare { get; set; } = 0.6;
    public int MaxCrossbows { get; set; } = 2;
    /// <summary>0.46: share of the budget (after the rams) for Panzerbanditen and for drones; the most of them: AgeRules.RaidIronclads, RaidDrones.</summary>
    public double IroncladShare { get; set; } = 0.4;
    public double DroneShare { get; set; } = 0.2;
    /// <summary>A ram comes only against real walls (palisade or stone, at least RamWalls pieces) of a colony with RamWorkers and a budget of RamPoints; a second one at twice the budget against stone.</summary>
    public int RamWalls { get; set; } = 12;
    public int RamWorkers { get; set; } = 30;
    public double RamPoints { get; set; } = 6;
    /// <summary>Price of an attacker by enemy kind.</summary>
    public Dictionary<string, double> Cost { get; set; } = new()
    {
        [WarbandRules.BanditScout] = 0.5, [CombatRules.Bandit] = 1, [WarbandRules.BanditWarrior] = 1.6, [WarbandRules.BanditArcher] = 1.4, [WarbandRules.BanditCrossbow] = 2.2, [WarbandRules.BanditIronclad] = 3.5, [WarbandRules.BanditDrone] = 3, [WarbandRules.BanditRam] = 3,
    };

    public double CostOf(string kind) => Cost != null && Cost.TryGetValue(kind ?? "", out double c) ? Math.Max(0.1, c) : 1;
}

/// <summary>The attackers of one raid: enemy kinds and how many of each.</summary>
public sealed class RaidPlan
{
    public int Scouts { get; set; }
    public int Bandits { get; set; }
    public int Warriors { get; set; }
    public int Archers { get; set; }
    public int Rams { get; set; }
    /// <summary>0.45: crossbowmen.</summary>
    public int Crossbows { get; set; }
    /// <summary>0.46: Panzerbanditen and captured drones.</summary>
    public int Ironclads { get; set; }
    public int Drones { get; set; }

    public int Total => Scouts + Bandits + Warriors + Archers + Crossbows + Ironclads + Drones + Rams;
    public bool OnlyScouts => Total > 0 && Total == Scouts;

    /// <summary>Enemy kinds in spawn order (rams last: they walk behind).</summary>
    public List<string> Kinds()
    {
        var list = new List<string>();
        void Put(string kind, int n)
        {
            for (int i = 0; i < n; i++) list.Add(kind);
        }
        Put(WarbandRules.BanditScout, Scouts);
        Put(WarbandRules.BanditIronclad, Ironclads);
        Put(WarbandRules.BanditWarrior, Warriors);
        Put(CombatRules.Bandit, Bandits);
        Put(WarbandRules.BanditArcher, Archers);
        Put(WarbandRules.BanditCrossbow, Crossbows);
        Put(WarbandRules.BanditDrone, Drones);
        Put(WarbandRules.BanditRam, Rams);
        return list;
    }

    public RaidPlan Clone() => (RaidPlan)MemberwiseClone();

    /// <summary>"2 Banditenkrieger, 1 Banditenschütze und 1 Rammbock".</summary>
    public string Text()
    {
        var parts = new List<string>();
        foreach (var g in Kinds().GroupBy(k => k))
        {
            var k = EnemyDatabase.Get(g.Key);
            int n = g.Count();
            parts.Add($"{n} {(k == null ? g.Key : n == 1 || string.IsNullOrEmpty(k.Plural) ? k.Name : k.Plural)}");
        }
        return parts.Count <= 1 ? string.Join("", parts) : string.Join(", ", parts.Take(parts.Count - 1)) + " und " + parts[^1];
    }
}

/// <summary>The raids of one colony (saved in entities/factions.json "raids"): pause, warning and the raid under way.</summary>
public sealed class TeamRaid
{
    public int Team { get; set; }
    /// <summary>World seconds when the colony was first seen (its age counts from here).</summary>
    public double Since { get; set; }
    /// <summary>Raids so far and the world seconds when the last one ended.</summary>
    public int Count { get; set; }
    public double EndedAt { get; set; } = -1e9;
    /// <summary>World seconds of the arrival of an announced raid (0 = none announced) and where it comes from.</summary>
    public double ArrivesAt { get; set; }
    /// <summary>World seconds the attackers appeared (0 = no raid under way).</summary>
    public double StartedAt { get; set; }
    public RaidPlan Plan { get; set; }
    /// <summary>"camp", "faction", "event" or "debug" with the id of the camp or faction.</summary>
    public string Source { get; set; }
    public int SourceId { get; set; } = -1;
    public double FromX { get; set; }
    public double FromZ { get; set; }
    /// <summary>0.43: where the attackers of the announced raid will appear (found at the warning; HasSpawn = known).</summary>
    public double SpawnX { get; set; }
    public double SpawnZ { get; set; }
    public bool SpawnSea { get; set; }
    public bool HasSpawn { get; set; }
    /// <summary>0.49: further places where parts of a big raid appear (null = all at the first one) and how many attackers came.</summary>
    public List<RaidSide> Sides { get; set; }
    public int Came { get; set; }
    /// <summary>Attackers still in the world.</summary>
    public List<long> Units { get; set; } = new();

    [System.Text.Json.Serialization.JsonIgnore] public bool Announced => ArrivesAt > 0;
    [System.Text.Json.Serialization.JsonIgnore] public bool Running => StartedAt > 0;

    public TeamRaid Clone()
    {
        var c = (TeamRaid)MemberwiseClone();
        c.Plan = Plan?.Clone();
        c.Sides = Sides?.Select(s => new RaidSide { X = s.X, Z = s.Z, Sea = s.Sea }).ToList();
        c.Units = new List<long>(Units ?? new List<long>());
        return c;
    }
}

/// <summary>Rules and texts of the threat budget.</summary>
public static partial class ThreatRules
{
    public static RaidRules Rules => EnemyDatabase.Raids;

    /// <summary>What the economy of a colony attracts (points).</summary>
    public static double EconomyWorth(ColonyFacts c, RaidRules r = null)
    {
        r ??= Rules;
        return Math.Max(0, c.Workers) * r.WorkerPoints + Math.Max(0, c.Buildings) * r.BuildingPoints + AgeRules.Threat(c.Age); // 0.44: ages.json
    }

    /// <summary>What its soldiers, manned towers and walls are worth (points).</summary>
    public static double DefenceWorth(ColonyFacts c, RaidRules r = null)
    {
        r ??= Rules;
        double walls = c.WallPieces < r.RamWalls || c.WallTier < 0 ? 0 : c.WallTier == 0 ? r.PalisadePoints : r.StonePoints;
        return Math.Max(0, c.Soldiers) * r.SoldierPoints + Math.Max(0, c.Towers) * r.TowerPoints + walls;
    }

    /// <summary>Is the colony old and big enough to be raided at all in this mode?</summary>
    public static bool Established(ColonyFacts c, EnemyMode mode)
    {
        if (!CombatRules.Aggressive(mode)) return false;
        var m = EnemyDatabase.Mode(mode);
        return c.Seconds >= m.RaidMinSeconds && c.Workers + c.Soldiers >= m.RaidMinWorkers && c.Buildings >= m.RaidMinBuildings;
    }

    /// <summary>The budget (points) of everything that may attack the colony at once; 0 = no raid.</summary>
    public static double Budget(ColonyFacts c, EnemyMode mode, RaidRules r = null)
    {
        if (!CombatRules.Aggressive(mode)) return 0;
        r ??= Rules;
        double eco = EconomyWorth(c, r);
        double met = Math.Min(eco, eco * Math.Clamp(r.UndefendedShare, 0, 1) + DefenceWorth(c, r) * Math.Clamp(r.DefenceShare, 0, 0.9));
        double ramp = Math.Min(1, r.FirstShare + r.RaidStep * Math.Max(0, c.Raids));
        return Math.Min(MaxPoints(c, mode, r), met * ramp * Math.Max(0, EnemyDatabase.Mode(mode).RaidFactor));
    }

    /// <summary>Points an attacker group costs.</summary>
    public static double CostOf(RaidPlan p, RaidRules r = null)
    {
        r ??= Rules;
        return p == null ? 0 : p.Kinds().Sum(r.CostOf);
    }

    /// <summary>True for a small colony without soldiers: only a few weak bandits.</summary>
    public static bool Small(ColonyFacts c, RaidRules r = null) => c.Soldiers <= 0 && c.Workers < (r ?? Rules).SmallWorkers;

    /// <summary>
    /// The raid on a colony: spends at most its budget (and at most <paramref name="sourcePoints"/>, the strength of a
    /// faction) on attackers; at least one scout. Null = this mode has no raids. <paramref name="factor"/> (0.49): bigger
    /// than the caps allow, for the raids of the wonder.
    /// </summary>
    public static RaidPlan Plan(ColonyFacts c, EnemyMode mode, double sourcePoints = double.MaxValue, RaidRules r = null, double factor = 1)
    {
        if (!CombatRules.Aggressive(mode)) return null;
        r ??= Rules;
        double left = Math.Min(Budget(c, mode, r) * factor, sourcePoints);
        int maxUnits = MaxUnits(c, mode, r, factor); // 0.46: ages.json; 0.49: more for large colonies (Threat49.cs)
        var p = new RaidPlan();
        double bandit = r.CostOf(CombatRules.Bandit), warrior = r.CostOf(WarbandRules.BanditWarrior), archer = r.CostOf(WarbandRules.BanditArcher), ram = r.CostOf(WarbandRules.BanditRam);
        if (left < bandit)
        {
            p.Scouts = 1;
            return p;
        }
        if (Small(c, r) || left < r.TrainedPoints)
        {
            int most = Small(c, r) ? Math.Max(1, r.SmallUnits) : maxUnits;
            p.Bandits = Math.Clamp((int)(left / bandit), 1, Math.Max(1, most));
            return p;
        }
        if (c.WallTier >= 0 && c.WallPieces >= r.RamWalls && c.Workers >= r.RamWorkers && left >= r.RamPoints && left >= ram)
        {
            p.Rams = c.WallTier >= 1 && left >= r.RamPoints * 3 ? 2 : 1;
            left -= p.Rams * ram;
        }
        // 0.46: from the late ages on ("raidIronclads", "raidDrones" of ages.json).
        double late = left, ironclad = r.CostOf(WarbandRules.BanditIronclad), drone = r.CostOf(WarbandRules.BanditDrone);
        p.Ironclads = Math.Clamp((int)(late * Math.Clamp(r.IroncladShare, 0, 1) / ironclad), 0, AgeRules.RaidIronclads(c.Age));
        p.Drones = Math.Clamp((int)(late * Math.Clamp(r.DroneShare, 0, 1) / drone), 0, AgeRules.RaidDrones(c.Age));
        left = Math.Max(0, left - p.Ironclads * ironclad - p.Drones * drone);
        if (AgeRules.RaidArchers(c.Age)) // 0.44: "raidArchers" of ages.json
        {
            double shots = left * Math.Clamp(r.ArcherShare, 0, 1);
            if (AgeRules.RaidCrossbows(c.Age)) // 0.45: "raidCrossbows" of ages.json
            {
                double crossbow = r.CostOf(WarbandRules.BanditCrossbow);
                p.Crossbows = Math.Clamp((int)(shots * Math.Clamp(r.CrossbowShare, 0, 1) / crossbow), 0, Math.Max(0, r.MaxCrossbows));
                shots -= p.Crossbows * crossbow;
                left -= p.Crossbows * crossbow;
            }
            p.Archers = Math.Min((int)(shots / archer), maxUnits / 3);
            left -= p.Archers * archer;
        }
        p.Warriors = Math.Min((int)(left / warrior), Math.Max(0, maxUnits - p.Total));
        left -= p.Warriors * warrior;
        if (left >= bandit && p.Total < maxUnits) p.Bandits = 1;
        return p;
    }

    /// <summary>Seconds between two raids on one colony in this mode.</summary>
    public static double Pause(EnemyMode mode) => Math.Max(60, EnemyDatabase.Mode(mode).RaidPauseSeconds);

    /// <summary>May a new raid on this colony be announced now (established, none announced or running, pause over)?</summary>
    public static bool MayRaid(TeamRaid t, ColonyFacts c, EnemyMode mode, double now) =>
        Established(c, mode) && (t == null || (!t.Announced && !t.Running && now - t.EndedAt >= Pause(mode)));

    // ---------------------------------------------------------------- texts

    /// <summary>"Nordosten": where (dx, dz) lies (north = -z).</summary>
    public static string Wind(double dx, double dz) => EventRules.Direction(dx, dz) is { } d && d.StartsWith("im ", StringComparison.Ordinal) ? d[3..] : "der Nähe";

    /// <summary>The rough size a lookout can tell.</summary>
    public static string RoughSize(RaidPlan p)
    {
        int n = p?.Total ?? 0;
        string size = p?.OnlyScouts == true ? "ein einzelner Späher" : n <= 1 ? "ein einzelner Bandit" : n <= 3 ? "wenige Banditen" : n <= 6 ? "ein kleiner Trupp (etwa 5)" : n <= 11 ? "ein Kriegstrupp (etwa 10)" : n < 20 ? "ein großer Kriegstrupp (über 10)" : "ein Heer (über 20)";
        return (p?.Rams ?? 0) > 0 ? size + " mit Rammbock" : size;
    }

    public static string TextWarning(RaidPlan p, string who, string wind, double seconds) =>
        $"Angriff in {Math.Max(5, Math.Round(seconds / 5) * 5):0} s aus {wind}: {RoughSize(p)}{(string.IsNullOrEmpty(who) ? "" : $" ({who})")}";

    public static string TextArrived(RaidPlan p, string who, string wind, bool sea) =>
        p?.OnlyScouts == true && sea ? $"Ein Späher landet mit einem Boot ({wind}) und zieht bald wieder ab"
        : p?.OnlyScouts == true ? $"Ein Späher schleicht um dein Dorf ({wind}) und zieht bald wieder ab"
        : $"{(sea ? "Angreifer landen mit Booten" : "Überfall")} aus {wind}{(string.IsNullOrEmpty(who) ? "" : $" – {who}")}: {p?.Text()}";

    public const string TextCalledOff = "Der angekündigte Überfall fällt aus", TextBeaten = "Überfall abgewehrt", TextLeft = "Die Angreifer ziehen ab";
}
