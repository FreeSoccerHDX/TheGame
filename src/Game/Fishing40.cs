using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Serialization;

namespace Gnomeworks.Game;

// 0.40 fisher with boats (agent F), Godot-free: where the boats of a fisher's hut lie and fish, what a place yields, how
// fished places recover. Shared by the authority (GameAuthority.Fishing.cs), the building window and the build preview.
// - FishingSite: jetty (foot on land, head in the water), berths and the fishing spots a boat reaches from there. A hut
//   without navigable water on any side has no site: its workers fish from the bank as before 0.40 (GameAuthority.TripWork).
// - Catch: more fish over deep water (FishingRules.Catch); far spots cost rowing time (Cycle), so the best one is in between.
// - Depletion: a catch lowers the yield of its 16 m cell; it recovers by itself (exponentially, so the takings of several
//   huts simply add up). Every hut keeps only its own recent takings (FoodState.Fished).

/// <summary>What a fishing boat and its worker do (Boat.Task; saved and sent with the boat).</summary>
public enum FishingTask : byte
{
    /// <summary>Lies at the jetty, nobody aboard.</summary>
    Moored = 0,
    /// <summary>The worker walks over the jetty to the boat.</summary>
    Boarding = 1,
    /// <summary>On the way to the fishing spot.</summary>
    Out = 2,
    /// <summary>The line is in the water.</summary>
    Fishing = 3,
    /// <summary>On the way back to the jetty.</summary>
    Back = 4,
    /// <summary>Close to the jetty: glides to its berth.</summary>
    Docking = 5,
    /// <summary>The worker walks over the jetty to the land.</summary>
    Landing = 6,
}

/// <summary>A 16 m cell of the water that was fished (Cell = world position / FishingRules.Cell, rounded down).</summary>
public sealed class FishedSpot
{
    public int X { get; set; }
    public int Z { get; set; }
    /// <summary>Share of the fish missing at <see cref="At"/> (it shrinks by itself, FishingRules.UsedAt).</summary>
    public double Used { get; set; }
    /// <summary>Game time of the last catch (WorldChanges.Now).</summary>
    public double At { get; set; }
    public FishedSpot Clone() => (FishedSpot)MemberwiseClone();
}

/// <summary>A place a boat can fish at: its cell, the deepest point in it, how far it is to row (m).</summary>
public readonly record struct FishingSpot(int CellX, int CellZ, double X, double Z, float Depth, double Way);

/// <summary>Expected yield of a hut: fish per minute of one boat, average depth of the spots used.</summary>
public readonly record struct FishingYield(double PerMinute, double Depth);

/// <summary>Jetty, berths and fishing spots of one hut.</summary>
public sealed class FishingSite
{
    /// <summary>Where a worker steps onto the jetty (land).</summary>
    public double FootX, FootZ;
    /// <summary>End of the jetty.</summary>
    public double HeadX, HeadZ;
    /// <summary>Navigable water at the jetty (the boats start there).</summary>
    public double LaunchX, LaunchZ;
    /// <summary>Unit vector from the foot to the head.</summary>
    public double DirX, DirZ;
    public double Length;
    /// <summary>The side of the hut the jetty lies on (rotation as LevelRules.Front).</summary>
    public int Rotation;
    public List<FishingSpot> Spots = new();

    /// <summary>The place of the n-th boat: both sides of the jetty, across its head, then at anchor behind it.</summary>
    public (double X, double Z, float Heading) Berth(int n, WaterMap map = null)
    {
        double along, side = 0;
        float heading = BoatMotion.HeadingTo(DirX, DirZ);
        if (n <= 1) (along, side) = (0.2, n == 0 ? 1.5 : -1.5);
        else if (n == 2) (along, heading) = (4.2, BoatMotion.HeadingTo(-DirZ, DirX));
        else along = 7.4 + (n - 3) * 3.2;
        double x = LaunchX + DirX * along - DirZ * side, z = LaunchZ + DirZ * along + DirX * side;
        for (int i = 0; i < 5 && map != null && map.DepthAt(x, z) < 0.35f; i++) (x, z) = (x + DirX * 0.3, z + DirZ * 0.3); // a little farther out where it is too shallow
        return (x, z, heading);
    }
}

/// <summary>Numbers, texts and calculations of the fisher's boats.</summary>
public static class FishingRules
{
    /// <summary>Side of a fishing cell (m) and how far from the jetty the boats fish.</summary>
    public const int Cell = 16;
    public const double Range = 96;
    /// <summary>Seconds with the line in the water per trip.</summary>
    public const double FishSeconds = 20;
    /// <summary>Seconds of a trip that are neither rowing at full speed nor fishing (door, casting off, docking), without the jetty.</summary>
    public const double HandlingSeconds = 10;
    /// <summary>Longest jetty (m): flatter coasts are refused, an old hut there keeps fishing from the bank.</summary>
    public const double LongestJetty = 26;
    /// <summary>Fish of one trip over shallow water and, at most, over deep water.</summary>
    public const double ShallowCatch = 2.0, DeepCatch = 3.8;
    /// <summary>Depths (m) between which the catch grows.</summary>
    public const double ShallowDepth = 1, DeepDepth = 8;
    /// <summary>Share of the fish one trip takes from its cell; what is missing shrinks to 1/e in RecoverSeconds; a cell never gives less than LeastRichness.</summary>
    public const double TakePerTrip = 0.12, RecoverSeconds = 240, LeastRichness = 0.25;
    /// <summary>Free storage (fish) a worker wants before he sails.</summary>
    public const int RoomForTrip = 5;
    /// <summary>Speed on the jetty (m/s) and of the boat gliding to its berth.</summary>
    public const double JettyWalk = 1.8, DockSpeed = 1.1;

    public const string TextNoBoat = "Wartet auf ein Boot";
    public const string TextRowsBack = "Der Fischer rudert noch zurück";
    public const string TextBank = "Zu wenig Wasser für Boote – der Fischer angelt vom Ufer";

    /// <summary>Fish of one trip at a spot of this depth with all its fish.</summary>
    public static double Catch(double depth) =>
        ShallowCatch + (DeepCatch - ShallowCatch) * Math.Clamp((depth - ShallowDepth) / (DeepDepth - ShallowDepth), 0, 1);

    /// <summary>Seconds of one trip to a spot this many metres away, from a jetty of this length.</summary>
    public static double Cycle(double way, double jetty = 7) => 2 * way / BoatRules.Get(BoatRules.Fishing).Speed + 2 * jetty / JettyWalk + FishSeconds + HandlingSeconds;

    /// <summary>Missing share of a cell some seconds later.</summary>
    public static double UsedAt(double used, double since) => used <= 0 ? 0 : used * Math.Exp(-Math.Max(0, since) / RecoverSeconds);

    /// <summary>What a cell still gives (LeastRichness..1).</summary>
    public static double Richness(double used) => Math.Clamp(1 - used, LeastRichness, 1);

    public static (int X, int Z) CellOf(double x, double z) => ((int)Math.Floor(x / Cell), (int)Math.Floor(z / Cell));

    /// <summary>Notes a catch in the hut's own list (recovered entries go).</summary>
    public static void Note(FoodState s, int cellX, int cellZ, double take, double now)
    {
        s.Fished ??= new List<FishedSpot>();
        s.Fished.RemoveAll(f => f == null || UsedAt(f.Used, now - f.At) < 0.01);
        var spot = s.Fished.Find(f => f.X == cellX && f.Z == cellZ);
        if (spot == null) s.Fished.Add(spot = new FishedSpot { X = cellX, Z = cellZ, At = now });
        spot.Used = UsedAt(spot.Used, now - spot.At) + take;
        spot.At = now;
    }

    /// <summary>Missing share of a cell by the lists of all huts (the authority keeps a running sum instead).</summary>
    public static double UsedBy(IEnumerable<Building> huts, int cellX, int cellZ, double now)
    {
        double used = 0;
        foreach (var b in huts)
            if (b?.Def == FoodRules.Fisher && b.Food?.Fished is { } list)
                foreach (var f in list)
                    if (f != null && f.X == cellX && f.Z == cellZ) used += UsedAt(f.Used, now - f.At);
        return used;
    }

    /// <summary>The best spot now: fish per minute of rowing and fishing, less where others fish. Index into the list, -1 = none.</summary>
    public static int Choose(IReadOnlyList<FishingSpot> spots, Func<FishingSpot, double> used, Func<FishingSpot, bool> busy = null)
    {
        int best = -1;
        double bestScore = 0;
        for (int i = 0; i < spots.Count; i++)
        {
            var s = spots[i];
            double score = Catch(s.Depth) * Richness(used?.Invoke(s) ?? 0) / Cycle(s.Way);
            if (busy != null && score > bestScore && busy(s)) score *= 0.4;
            if (score > bestScore) (best, bestScore) = (i, score);
        }
        return best;
    }

    /// <summary>What <paramref name="boats"/> boats bring from here in the long run, per boat (plays 20 trips each).</summary>
    public static FishingYield Expect(FishingSite site, int boats, Func<FishingSpot, double> usedNow = null)
    {
        if (site == null || site.Spots.Count == 0) return default;
        boats = Math.Clamp(boats, 1, 12);
        var used = new Dictionary<(int, int), (double Used, double At)>();
        if (usedNow != null)
            foreach (var s in site.Spots)
                if (usedNow(s) is > 0 and var u) used[(s.CellX, s.CellZ)] = (u, 0);
        var free = new double[boats];
        for (int i = 0; i < boats; i++) free[i] = i * 11;
        double fish = 0, depth = 0, seconds = 0;
        int trips = boats * 20;
        for (int t = 0; t < trips; t++)
        {
            int b = 0;
            for (int i = 1; i < boats; i++)
                if (free[i] < free[b]) b = i;
            double now = free[b];
            double Used(FishingSpot s) => used.TryGetValue((s.CellX, s.CellZ), out var u) ? UsedAt(u.Used, now - u.At) : 0;
            int at = Choose(site.Spots, Used);
            if (at < 0) return default;
            var spot = site.Spots[at];
            double cycle = Cycle(spot.Way, site.Length);
            fish += Catch(spot.Depth) * Richness(Used(spot));
            depth += spot.Depth;
            seconds += cycle;
            used[(spot.CellX, spot.CellZ)] = (Used(spot) + TakePerTrip, now);
            free[b] = now + cycle;
        }
        return new FishingYield(fish / seconds * 60, depth / trips);
    }

    public static string Grade(double perMinute) => perMinute switch { < 1.9 => "mager", < 2.4 => "mittel", < 3 => "gut", _ => "sehr gut" };

    static readonly CultureInfo De = global::Gnomeworks.Game.GermanFormat.Culture;

    /// <summary>"Fischgrund: gut, Ø 12 m tief"; with the rate "… · etwa 3,1 Fische/min je Boot".</summary>
    public static string Text(FishingYield y, bool rate = false)
    {
        string depth = y.Depth >= WaterMap.MaxDepth - 0.5 ? "über 12" : y.Depth.ToString(y.Depth < 3 ? "0.0" : "0", De);
        string text = $"Fischgrund: {Grade(y.PerMinute)}, Ø {depth} m tief";
        return rate ? $"{text} · etwa {y.PerMinute.ToString("0.0", De)} Fische/min je Boot" : text;
    }

    /// <summary>
    /// Jetty, berths and fishing spots of a hut, or null when no side of it has navigable water (ShoreNeeds.Fisher).
    /// The side the front points to counts first, then the side nearest to the water; <paramref name="problem"/> = why not.
    /// </summary>
    public static FishingSite SiteOf(Footprint f, int rotation, WaterMap map, Func<double, double, float> ground, out string problem, float waterLevel = 0f)
    {
        // The front first; another side when it is clearly nearer to the water (or the only one).
        ShoreSpot shore = default;
        int side = -1;
        double best = double.MaxValue;
        problem = WaterRules.ShoreProblem(f, rotation, map, ShoreNeeds.Fisher, out var front, out int hint);
        if (problem != null && hint < 0) return null;
        for (int turn = 0; turn < 4; turn++)
        {
            int r = (((rotation % 4) + 4) % 4 + turn) % 4;
            var spot = front;
            if (turn == 0 ? problem != null : WaterRules.ShoreProblem(f, r, map, ShoreNeeds.Fisher, out spot, out _) != null) continue;
            double far = f.DistanceTo(spot.LaunchX, spot.LaunchZ) * (turn == 0 ? 0.65 : 1);
            if (far >= best) continue;
            (best, side, shore) = (far, r, spot);
        }
        problem = null;
        double dx = shore.LaunchX - shore.ShoreX, dz = shore.LaunchZ - shore.ShoreZ, d = Math.Sqrt(dx * dx + dz * dz);
        if (d < 0.1)
        {
            var (fx, fz) = LevelRules.Front(side);
            (dx, dz, d) = (fx, fz, 1);
        }
        (dx, dz) = (dx / d, dz / d);
        // Foot: the last dry spot on the way from the wall to the water (the lattice of the map is too coarse for this).
        double x = shore.ShoreX, z = shore.ShoreZ;
        for (int i = 0; i < 60 && f.DistanceTo(x, z) > 0.45; i++) (x, z) = (x - dx * 0.25, z - dz * 0.25);
        while (f.DistanceTo(x, z) < 0.45 && !f.Contains(x, z)) (x, z) = (x + dx * 0.1, z + dz * 0.1);
        for (int i = 0; i < 80 && ground != null; i++)
        {
            double nx = x + dx * 0.25, nz = z + dz * 0.25;
            if (!(ground(nx, nz) > waterLevel + 0.12f) || Dist(nx, nz, shore.LaunchX, shore.LaunchZ) < 1) break;
            (x, z) = (nx, nz);
        }
        var site = new FishingSite
        {
            FootX = x, FootZ = z, LaunchX = shore.LaunchX, LaunchZ = shore.LaunchZ, DirX = dx, DirZ = dz, Rotation = side,
            HeadX = shore.LaunchX + dx * 1.7, HeadZ = shore.LaunchZ + dz * 1.7,
        };
        site.Length = Dist(site.FootX, site.FootZ, site.HeadX, site.HeadZ);
        if (site.Length > LongestJetty)
        {
            problem = WaterRules.TextShallow;
            return null;
        }
        site.Spots = Survey(map, site.LaunchX, site.LaunchZ, ShoreNeeds.Fisher.MinDepth);
        return site;
    }

    static double Dist(double ax, double az, double bx, double bz) => Math.Sqrt((ax - bx) * (ax - bx) + (az - bz) * (az - bz));

    /// <summary>The fishing cells a boat reaches from (x, z) within <see cref="Range"/>: a flood over every second lattice point (8 m).</summary>
    public static List<FishingSpot> Survey(WaterMap map, double x, double z, float minDepth)
    {
        const int Step = 2;
        var cells = new SortedDictionary<(int, int), FishingSpot>();
        if (WaterRules.NearestOpen(map, x, z, minDepth, 4, even: true) is not { } start) return new List<FishingSpot>();
        var way = new Dictionary<(int, int), double> { [start] = Dist(x, z, WaterMap.At(start.X), WaterMap.At(start.Z)) };
        var queue = new Queue<(int X, int Z)>();
        queue.Enqueue(start);
        while (queue.Count > 0)
        {
            var at = queue.Dequeue();
            double px = WaterMap.At(at.X), pz = WaterMap.At(at.Z), steps = way[at];
            // Steps run along the lattice: the straight line where the water is open, about 0.8 of the steps around a headland.
            double row = Math.Max(Dist(x, z, px, pz), steps * 0.8);
            var key = CellOf(px, pz);
            float depth = map.Depth(at.X, at.Z);
            if (!cells.TryGetValue(key, out var known) || depth > known.Depth) cells[key] = new FishingSpot(key.X, key.Z, px, pz, depth, row);
            for (int i = 0; i < 4; i++)
            {
                int dx = i == 0 ? 1 : i == 1 ? -1 : 0, dz = i == 2 ? 1 : i == 3 ? -1 : 0;
                var n = (X: at.X + dx * Step, Z: at.Z + dz * Step);
                if (way.ContainsKey(n) || Dist(x, z, WaterMap.At(n.X), WaterMap.At(n.Z)) > Range) continue;
                if (!map.Open(at.X + dx, at.Z + dz, minDepth) || !map.Open(n.X, n.Z, minDepth)) continue;
                way[n] = steps + Step * WaterMap.Cell;
                queue.Enqueue(n);
            }
        }
        var list = cells.Values.Where(s => s.Way >= 10).ToList(); // not right at the jetty
        return list.Count > 0 ? list : cells.Values.ToList();
    }
}
