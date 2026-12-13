using System;

namespace ModularSandbox.Game;

// 0.14 animal husbandry (Tierhaltung, roadmap stage 32), Age-of-Empires style: a fenced pasture
// ("Weide", 8×8, sheep) and a chicken coop ("Hühnerstall", 3×3, chickens). The animals are no units:
// a building keeps only a small HerdState (count, grass, growth and product timers, the "slaughter
// surplus" switch) in Building.Food.Herd — saved with the building, synced with BuildingUpsertEvent only
// when something visible changes. Where each animal walks is a pure function of the building id, the
// animal's index and the game time (AnimalPose), so every client draws the same herd without any
// per-animal network traffic, and the authority sends the herder to where an animal is.
// The herd grows slowly up to the capacity while it is fed (pasture grass regrows; grain from the
// building's storage is optional extra feed); the herder (job category food) or the hero collects
// the products (wool, eggs) into the building's storage and slaughters the surplus above the capacity
// (meat). Carriers take everything to the stockpile; eggs and meat count as Nahrung there.
// Authority logic: src/Net/GameAuthority.Herds.cs; view: src/World/HerdModels.cs.

/// <summary>Numbers of one kind of herd building (sheep pasture, chicken coop).</summary>
public sealed class HerdKind
{
    public string Building { get; init; }
    /// <summary>German names: one animal, several animals ("Schaf", "Schafe").</summary>
    public string Animal { get; init; }
    public string Animals { get; init; }
    /// <summary>German name of the feeding ground in the status ("Weide", "Auslauf").</summary>
    public string Ground { get; init; }
    public int Capacity { get; init; }
    /// <summary>Animals a new building comes with.</summary>
    public int Start { get; init; }
    /// <summary>Game seconds per new animal while the herd (at least 2) is fed and below its limit.</summary>
    public double BirthSeconds { get; init; }
    /// <summary>The product item and the seconds one animal needs for one unit of it (while fed and tended).</summary>
    public string Product { get; init; }
    public double ProductSeconds { get; init; }
    /// <summary>Most product units one collect task takes.</summary>
    public int CollectBatch { get; init; }
    /// <summary>Meat of one slaughtered animal.</summary>
    public int MeatPerAnimal { get; init; }
    /// <summary>Nahrung (stockpile) one bought animal costs.</summary>
    public int BuyCost { get; init; }
    /// <summary>Feed on the ground: most, regrowth per second, eaten per animal per second.</summary>
    public double GrassMax { get; init; }
    public double RegrowPerSecond { get; init; }
    public double EatPerSecond { get; init; }
    /// <summary>The enclosure in model coordinates (origin at the footprint centre, front towards −Z, rotation 0).</summary>
    public double PenX0 { get; init; }
    public double PenX1 { get; init; }
    public double PenZ0 { get; init; }
    public double PenZ1 { get; init; }
    /// <summary>Feeding trough in model coordinates.</summary>
    public double TroughX { get; init; }
    public double TroughZ { get; init; }
    /// <summary>True: the herder walks inside the fence (pasture); false: he works from outside the front fence (coop).</summary>
    public bool WalkIn { get; init; }
    /// <summary>Wander animation: seconds of one walk-and-graze segment and of its walking part; frequency scale of the path.</summary>
    public double SegmentSeconds { get; init; }
    public double WalkSeconds { get; init; }
    public double PathFrequency { get; init; }
    /// <summary>Task of the herder that collects the product (shear, collect eggs).</summary>
    public string CollectTask { get; init; }
}

/// <summary>State of a herd (Building.Food.Herd; null until the finished building is first ticked).</summary>
public sealed class HerdState
{
    public int Count { get; set; }
    /// <summary>Feed on the ground (0..HerdKind.GrassMax).</summary>
    public double Grass { get; set; }
    /// <summary>Seconds towards the next animal.</summary>
    public double Growth { get; set; }
    /// <summary>Product units ready to collect (fraction counts up).</summary>
    public double Product { get; set; }
    /// <summary>"Überschuss schlachten": the herd may grow one above the capacity and the herder slaughters it (meat).</summary>
    public bool Slaughter { get; set; } = true;
    /// <summary>Totals (status, tests).</summary>
    public int Born { get; set; }
    public int Slaughtered { get; set; }

    public HerdState Clone() => (HerdState)MemberwiseClone();
}

/// <summary>Rules, numbers and texts of the herd buildings (see the header of this file).</summary>
public static class HerdRules
{
    /// <summary>0.39: what one bought animal costs, for the shared payment rules (PayRules).</summary>
    public static BuildCost[] BuyPrice(HerdKind k) => new[] { new BuildCost { Item = VillageRules.Food, Amount = k.BuyCost } };

    public const string Pasture = "building.pasture";
    public const string Coop = "building.coop";
    public const string Wool = "item.wool";
    public const string Egg = "item.egg";
    public const string Meat = "item.meat";

    // Tasks of the herder (Unit.Want while he works there; synced with UnitUpsertEvent).
    public const string Shear = "herd.shear";
    public const string Eggs = "herd.eggs";
    public const string Feed = "herd.feed";
    public const string Butcher = "herd.slaughter";
    public const string Watch = "herd.watch";

    /// <summary>Feeding with grain starts below this share of the ground's feed; one grain adds <see cref="GrainFeed"/>.</summary>
    public const double FeedBelow = 0.35;
    public const double GrainFeed = 8;
    /// <summary>Coarse simulation (far from every player): a task takes its seconds plus this walk.</summary>
    public const double CoarseWalk = 2;
    /// <summary>The herder stands this far from the animal he works at.</summary>
    public const double WorkDistance = 0.55;

    public static readonly HerdKind Sheep = new()
    {
        Building = Pasture, Animal = "Schaf", Animals = "Schafe", Ground = "Weide", Capacity = 8, Start = 2, BirthSeconds = 150,
        Product = Wool, ProductSeconds = 90, CollectBatch = 3, MeatPerAnimal = 3, BuyCost = 30,
        GrassMax = 60, RegrowPerSecond = 0.08, EatPerSecond = 0.0125,
        PenX0 = -3.3, PenX1 = 3.3, PenZ0 = -3.3, PenZ1 = 3.3, TroughX = 2.7, TroughZ = 2.9, WalkIn = true,
        SegmentSeconds = 11, WalkSeconds = 4, PathFrequency = 0.3, CollectTask = Shear,
    };

    public static readonly HerdKind Chickens = new()
    {
        Building = Coop, Animal = "Huhn", Animals = "Hühner", Ground = "Auslauf", Capacity = 6, Start = 2, BirthSeconds = 80,
        Product = Egg, ProductSeconds = 40, CollectBatch = 4, MeatPerAnimal = 1, BuyCost = 10,
        GrassMax = 30, RegrowPerSecond = 0.03, EatPerSecond = 0.01,
        PenX0 = -1.15, PenX1 = 1.15, PenZ0 = -1.2, PenZ1 = 0.0, TroughX = -0.95, TroughZ = -0.05, WalkIn = false,
        SegmentSeconds = 5, WalkSeconds = 1.6, PathFrequency = 0.9, CollectTask = Eggs,
    };

    public static HerdKind KindOf(string def) => def switch
    {
        Pasture => Sheep,
        Coop => Chickens,
        _ => null,
    };

    public static bool IsHerd(string def) => KindOf(def) != null;

    /// <summary>A new herd: the start animals on a full ground.</summary>
    public static HerdState Initial(HerdKind k) => new() { Count = k.Start, Grass = k.GrassMax };

    // ---------------------------------------------------------------- simulation

    /// <summary>What changed in one <see cref="Step"/>.</summary>
    [Flags]
    public enum Changes
    {
        None = 0,
        /// <summary>The number of animals changed (born).</summary>
        Count = 1,
        /// <summary>The shown feed share (10 % steps) changed or the herd became hungry / fed.</summary>
        Grass = 2,
    }

    /// <summary>True while the animals have feed (they grow and give products only then).</summary>
    public static bool Fed(HerdState h) => h != null && h.Grass > 1e-6;

    /// <summary>The herd may grow up to this: the capacity, one more with "Überschuss schlachten".</summary>
    public static int Limit(HerdState h, HerdKind k) => k.Capacity + (h.Slaughter ? 1 : 0);

    /// <summary>Shown feed share in 10 % steps (0..10).</summary>
    public static int GrassStep(HerdState h, HerdKind k) => (int)Math.Floor(Math.Clamp(h.Grass / k.GrassMax, 0, 1) * 10 + 1e-9);

    /// <summary>
    /// Advances a herd <paramref name="dt"/> game seconds: the ground regrows and the animals eat; a fed herd of
    /// at least two grows towards its limit; while <paramref name="tended"/> (a herder or the hero works there)
    /// the fed animals make product units (wool grows, hens lay). Works with any dt (coarse ticks, time jumps).
    /// </summary>
    public static Changes Step(HerdState h, HerdKind k, double dt, bool tended, double birthFactor = 1.0) // 0.19: birthFactor = season (SeasonRules.HerdBirth)
    {
        if (h == null || k == null || !(dt > 0) || !double.IsFinite(dt)) return Changes.None;
        int step0 = GrassStep(h, k), count0 = h.Count;
        bool fed0 = Fed(h);
        h.Grass = Math.Clamp(h.Grass + (k.RegrowPerSecond - h.Count * k.EatPerSecond) * dt, 0, k.GrassMax);
        bool fed = Fed(h);
        if (fed && h.Count >= 2 && h.Count < Limit(h, k))
        {
            h.Growth += dt * Math.Max(0, birthFactor);
            while (h.Growth >= k.BirthSeconds && h.Count < Limit(h, k))
            {
                h.Growth -= k.BirthSeconds;
                h.Count++;
                h.Born++;
            }
        }
        if (h.Count >= Limit(h, k)) h.Growth = 0;
        if (fed && tended && h.Count > 0) h.Product = Math.Min(h.Product + dt * h.Count / k.ProductSeconds, k.Capacity);
        var c = Changes.None;
        if (h.Count != count0) c |= Changes.Count;
        if (GrassStep(h, k) != step0 || fed != fed0) c |= Changes.Grass;
        return c;
    }

    /// <summary>
    /// The next task of the herder: slaughter the surplus (switch on, room for the meat), feed grain when the
    /// ground runs low, collect the products, else watch the herd.
    /// </summary>
    public static string NextTask(HerdState h, HerdKind k, int meatRoom, int productRoom, bool hasGrain)
    {
        if (h == null || k == null) return Watch;
        if (h.Slaughter && h.Count > k.Capacity && meatRoom >= k.MeatPerAnimal) return Butcher;
        if (hasGrain && h.Grass < k.GrassMax * FeedBelow) return Feed;
        if (h.Product >= 1 && productRoom >= 1) return k.CollectTask;
        return Watch;
    }

    /// <summary>True for the tasks that produce or feed (the hero does those; "watch" is waiting).</summary>
    public static bool IsWork(string task) => task is Shear or Eggs or Feed or Butcher;

    public static bool IsTask(string task) => TaskText(task) != null;

    /// <summary>Product units one collect task takes (whole units, at most the batch and the room).</summary>
    public static int CollectAmount(HerdState h, HerdKind k, int room) =>
        h == null ? 0 : Math.Max(0, Math.Min(Math.Min((int)Math.Floor(h.Product + 1e-9), k.CollectBatch), room));

    /// <summary>Seconds of work of a task at the spot.</summary>
    public static double TaskSeconds(string task) => task switch
    {
        Shear => 4,
        Eggs => 3,
        Feed => 3,
        Butcher => 5,
        _ => 5, // watching
    };

    /// <summary>German job text of a herder's task, or null when it is none.</summary>
    public static string TaskText(string task) => task switch
    {
        Shear => "Schafe scheren",
        Eggs => "Eier einsammeln",
        Feed => "Tiere füttern",
        Butcher => "Überzählige Tiere schlachten",
        Watch => "Herde hüten",
        _ => null,
    };

    /// <summary>Tool in the herder's hand: the basket for grain and eggs, bare hands otherwise.</summary>
    public static string ToolOf(string task) => task is Feed or Eggs ? "basket" : null;

    /// <summary>German status ("Schafe 4 / 8 · Weide 75 %", "… · hungrig"), or null for other buildings.</summary>
    public static string StatusText(Building b)
    {
        var k = KindOf(b?.Def);
        if (k == null) return null;
        var h = b.Food?.Herd;
        if (h == null) return b.Construction != null ? "" : $"{k.Animals} {k.Start} / {k.Capacity}";
        string text = $"{k.Animals} {h.Count} / {k.Capacity} · {k.Ground} {GrassStep(h, k) * 10} %";
        if (!Fed(h)) text += " · hungrig";
        return text;
    }

    /// <summary>Seconds until the next animal, or NaN when the herd does not grow now (full, hungry, fewer than two).</summary>
    public static double SecondsToBirth(HerdState h, HerdKind k) =>
        h != null && k != null && Fed(h) && h.Count >= 2 && h.Count < Limit(h, k) ? Math.Max(0, k.BirthSeconds - h.Growth) : double.NaN;

    // ---------------------------------------------------------------- where the animals are

    static ulong Mix(ulong x)
    {
        x ^= x >> 33;
        x *= 0xff51afd7ed558ccdUL;
        x ^= x >> 33;
        x *= 0xc4ceb9fe1a85ec53UL;
        x ^= x >> 33;
        return x;
    }

    static double Rand(long seed, int index, int n) =>
        (Mix(unchecked((ulong)seed * 0x9E3779B97F4A7C15UL + (ulong)index * 0x632BE59BD9B4E019UL + (ulong)n * 0x2545F4914F6CDD1DUL)) >> 11) * (1.0 / (1UL << 53));

    /// <summary>
    /// Where animal <paramref name="index"/> of herd <paramref name="seed"/> (the building id) is at game time
    /// <paramref name="time"/>, in model coordinates (inside the enclosure): smooth wandering made of two sine
    /// waves per axis along a "walk clock" that only runs during the walking part of each segment, so the animal
    /// walks a few seconds and then grazes (stands) for a while. Facing: yaw like Unit.Facing (atan2(−dx, −dz)).
    /// Pure and deterministic: the authority and every client get the same answer.
    /// </summary>
    public static (double X, double Z, double Facing, bool Moving) AnimalPose(HerdKind k, long seed, int index, double time)
    {
        double R(int n) => Rand(seed, index, n);
        double seg = k.SegmentSeconds * (0.8 + 0.4 * R(1)), walk = k.WalkSeconds * (0.75 + 0.5 * R(2));
        double t = time + R(3) * seg;
        double n0 = Math.Floor(t / seg), into = t - n0 * seg;
        bool moving = into < walk;
        double tau = n0 * walk + Math.Min(into, walk) + R(4) * 1000;
        double f = k.PathFrequency;
        double f1 = f * (0.8 + 0.5 * R(5)), f2 = f * (0.45 + 0.4 * R(6)), g1 = f * (0.8 + 0.5 * R(7)), g2 = f * (0.45 + 0.4 * R(8));
        double p1 = R(9) * 6.2832, p2 = R(10) * 6.2832, q1 = R(11) * 6.2832, q2 = R(12) * 6.2832;
        double cx = (k.PenX0 + k.PenX1) / 2, ax = (k.PenX1 - k.PenX0) / 2, cz = (k.PenZ0 + k.PenZ1) / 2, az = (k.PenZ1 - k.PenZ0) / 2;
        double x = cx + ax * (0.62 * Math.Sin(f1 * tau + p1) + 0.38 * Math.Sin(f2 * tau + p2));
        double z = cz + az * (0.62 * Math.Sin(g1 * tau + q1) + 0.38 * Math.Sin(g2 * tau + q2));
        double dx = ax * (0.62 * f1 * Math.Cos(f1 * tau + p1) + 0.38 * f2 * Math.Cos(f2 * tau + p2));
        double dz = az * (0.62 * g1 * Math.Cos(g1 * tau + q1) + 0.38 * g2 * Math.Cos(g2 * tau + q2));
        double facing = dx * dx + dz * dz > 1e-9 ? Math.Atan2(-dx, -dz) : 0;
        return (x, z, facing, moving);
    }

    /// <summary>Model coordinates of a building → world coordinates (quarter turns clockwise seen from above, like BuildingView).</summary>
    public static (double X, double Z) ToWorld(Footprint f, int rotation, double x, double z)
    {
        int r = ((rotation % 4) + 4) % 4;
        var (wx, wz) = r switch
        {
            1 => (-z, x),
            2 => (-x, -z),
            3 => (z, -x),
            _ => (x, z),
        };
        return (f.CenterX + wx, f.CenterZ + wz);
    }
}
