using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace Gnomeworks.Game;

// 0.46 (package E) drones. A Drohnenhafen (building.drone_port, required power) keeps a few drones. They are no units: no
// inhabitants, no food, no sleep, no path finding. A drone is a small record in its port (Building.Drones): a straight
// flight from A to B with its seconds, its task and its load. So it is saved and sent with the building, the server only
// counts seconds and acts at the end of a flight, and every client works out the same place in between (Place).
//   Tasks come from the job board of the workers (GameAuthority.Jobs.cs): what a drone carries is taken there like the load
//   of a carrier, and the other way round, so nothing is carried twice.
//   drone.carry (Transportdrohnen): goods within the range of the port.  drone.build (Baudrohnen): sites and repairs there.
//   drone.net (Drohnennetz): a port hands goods on to another port of the clan when the goal lies there (Building.Parcels).
// Authority: src/Net/GameAuthority.Drones46.cs; picture: src/World/DroneView46.cs. Godot-free (CoreTests).

/// <summary>What a drone does right now.</summary>
public enum DronePhase : byte
{
    /// <summary>On its pad (also with a load nobody takes at the moment).</summary>
    Docked = 0,
    /// <summary>On the way to the goods.</summary>
    Fetch = 1,
    /// <summary>On the way to the goal of its load.</summary>
    Bring = 2,
    /// <summary>On the way to another port (Target) that takes the load on.</summary>
    Relay = 3,
    /// <summary>On the way to a site or damaged building.</summary>
    ToSite = 4,
    /// <summary>Hovers there and works.</summary>
    Build = 5,
    /// <summary>On the way back to its pad.</summary>
    Home = 6,
}

/// <summary>One drone of a port (Building.Drones; the index in the list is its pad).</summary>
public sealed class Drone
{
    public DronePhase Phase { get; set; }
    /// <summary>The flight: start and goal (m) with the height over the ground there, seconds flown and in all.</summary>
    public double X0 { get; set; }
    public double Z0 { get; set; }
    public float H0 { get; set; }
    public double X1 { get; set; }
    public double Z1 { get; set; }
    public float H1 { get; set; }
    public float T { get; set; }
    public float Time { get; set; }
    /// <summary>What it carries, or is going to fetch (<see cref="Count"/> 0).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string Item { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Count { get; set; }
    /// <summary>Items it is going to fetch (taken on the job board).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Plan { get; set; }
    /// <summary>Where it fetches: a building's products (0 = the village stock) or, with <see cref="Pile"/>, a pile.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long Source { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Pile { get; set; }
    /// <summary>Who gets it (0 = the village stock), the next port or the site.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long Target { get; set; }
    /// <summary>Relay: who gets the load in the end (0 = the village stock).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long Final { get; set; }
    /// <summary>Reserved material of a running upgrade.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Up { get; set; }

    [JsonIgnore]
    public bool Flying => Phase != DronePhase.Docked && Phase != DronePhase.Build;
    [JsonIgnore]
    public bool Loaded => Count > 0 && !string.IsNullOrEmpty(Item);
    /// <summary>The building its load (or the load it fetches) is for, 0 = the village stock.</summary>
    [JsonIgnore]
    public long Receiver => Phase == DronePhase.Relay ? Final : Target;

    public Drone Clone() => (Drone)MemberwiseClone();
}

/// <summary>Goods waiting in a port for one of its drones (handed over by a drone of another port; Building.Parcels).</summary>
public sealed class DroneParcel
{
    public string Item { get; set; }
    public int Count { get; set; }
    /// <summary>Who gets it, 0 = the village stock.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long Target { get; set; }

    public DroneParcel Clone() => (DroneParcel)MemberwiseClone();
}

/// <summary>Numbers, texts and the flight of the drones.</summary>
public static class DroneRules
{
    public const string Port = "building.drone_port";
    /// <summary>Modifiers (&gt; 0): the three steps of the research.</summary>
    public const string KeyCarry = "drone.carry", KeyBuild = "drone.build", KeyNet = "drone.net";

    /// <summary>Drones and range (m, from the middle of the port) at level 1, and per upgrade step.</summary>
    public const int BaseDrones = 4, DronesPerLevel = 2, MaxDrones = BaseDrones + 2 * DronesPerLevel;
    public const double BaseRange = 60, RangePerLevel = 20;
    /// <summary>Items one drone carries (a worker's bare hands).</summary>
    public const int Load = UnitRules.CarryCapacity;
    /// <summary>Speed (m/s), seconds for take-off and landing together, seconds to load or unload.</summary>
    public const double Speed = 9, LiftSeconds = 2, HandleSeconds = 1;
    /// <summary>Work on a site per second (a worker = UnitRules.BuildWorkPerSecond).</summary>
    public const double BuildShare = 0.5;
    /// <summary>Drones on one site at once.</summary>
    public const int PerSite = 2;
    /// <summary>Seconds between two looks at the job board, and between two steps of a port far from every player.</summary>
    public const double ScanSeconds = 1, FarSeconds = 1;
    /// <summary>A port goes on wanting power for so long after it last had something to do (s).</summary>
    public const double WishSeconds = 10;
    /// <summary>Changed drones are sent this often (s).</summary>
    public const double SendSeconds = 0.25;
    /// <summary>Cruising height over the ground (m) and the height of the pads.</summary>
    public const float Cruise = 11f, PadHeight = 0.62f;

    public const string TextNotLearned = "Drohnen brauchen die Forschung „Transportdrohnen“ (Labor)";
    public const string TextNoStore = "Kein Lager in Reichweite";

    public static bool IsPort(BuildingDef def) => def?.Id == Port;
    public static bool IsPort(Building b) => b?.Def == Port;

    public static int Drones(Building b) => BaseDrones + DronesPerLevel * UpgradeRules.Tier(b);
    public static double Range(Building b) => BaseRange + RangePerLevel * UpgradeRules.Tier(b);

    /// <summary>The pad of drone <paramref name="slot"/> (world m): two rows of four along the port, turned with it.</summary>
    public static (double X, double Z) Pad(Building b, Footprint f, int slot)
    {
        var (x, z) = PadLocal(slot);
        double a = BuildAngle.Degrees(b.Rotation) * Math.PI / 180; // the model turns about Y by −a (BuildingView)
        return (f.CenterX + x * Math.Cos(a) - z * Math.Sin(a), f.CenterZ + x * Math.Sin(a) + z * Math.Cos(a));
    }

    /// <summary>A pad in the model's own axes (front −Z).</summary>
    public static (float X, float Z) PadLocal(int slot) => (-2.4f + slot % 4 * 1.6f, slot < 4 ? -1.95f : -0.25f);

    /// <summary>Seconds of a flight over this distance, loading or unloading at its end included.</summary>
    public static float FlightSeconds(double distance, bool handle) => (float)(Math.Max(0, distance) / Speed + LiftSeconds + (handle ? HandleSeconds : 0));

    /// <summary>
    /// Where a drone is after <paramref name="t"/> seconds of its flight: share of the way (eased at both ends) and share of the
    /// cruising height (0 on the ground spots, 1 on the way). The same on the server and on every client.
    /// </summary>
    public static (double Way, double Up) Place(Drone d, double t)
    {
        if (d.Phase == DronePhase.Docked || d.Time <= 0) return (1, 0);
        bool handles = d.Phase is DronePhase.Fetch or DronePhase.Bring;
        double fly = Math.Max(0.1, d.Time - (handles ? HandleSeconds : 0)), s = Math.Clamp(t / fly, 0, 1);
        double lift = Math.Min(0.5, LiftSeconds / 2 / fly);
        double way = s <= lift * 0.5 ? 0 : s >= 1 - lift * 0.5 ? 1 : (s - lift * 0.5) / (1 - lift);
        double up = Smooth(Math.Min(1, Math.Min(s, 1 - s) / lift));
        return (way, up);
    }

    /// <summary>Height over the ground at such a place.</summary>
    public static float HeightAt(Drone d, double way, double up)
    {
        double h = d.H0 + (d.H1 - d.H0) * way;
        return (float)(h + (Math.Max(h, Cruise) - h) * up);
    }

    static double Smooth(double x) => x * x * (3 - 2 * x);

    /// <summary>The point over the ground (x, z) after <paramref name="t"/> seconds.</summary>
    public static (double X, double Z) At(Drone d, double t)
    {
        double w = Place(d, t).Way;
        return (d.X0 + (d.X1 - d.X0) * w, d.Z0 + (d.Z1 - d.Z0) * w);
    }

    /// <summary>A client takes over the drones the server reports.</summary>
    public static void Apply(Building port, Dictionary<int, Drone> drones, List<DroneParcel> parcels)
    {
        if (port == null) return;
        port.Parcels = parcels;
        foreach (var (slot, d) in drones ?? new Dictionary<int, Drone>())
        {
            if (slot is < 0 or >= MaxDrones || d == null) continue;
            port.Drones ??= new List<Drone>();
            while (port.Drones.Count <= slot) port.Drones.Add(new Drone());
            port.Drones[slot] = d;
        }
    }

    /// <summary>What the research allows, in one line for the window.</summary>
    public static string SkillText(double carry, double build, double net) =>
        carry <= 0 && build <= 0 ? TextNotLearned
        : (build > 0 ? "Tragen Waren, bauen und reparieren im Umkreis" : "Tragen Waren im Umkreis")
          + (net > 0 ? " · geben Waren an andere Häfen weiter" : "");

    /// <summary>"3 von 4 unterwegs" and what they do.</summary>
    public static string CountText(Building b)
    {
        int all = Drones(b), carry = 0, build = 0, home = 0;
        foreach (var d in b?.Drones ?? new List<Drone>())
            if (d.Phase is DronePhase.ToSite or DronePhase.Build) build++;
            else if (d.Phase == DronePhase.Home) home++;
            else if (d.Phase != DronePhase.Docked) carry++;
        int rest = Math.Max(0, all - carry - build - home);
        var parts = new List<string>();
        if (carry > 0) parts.Add($"{carry} {(carry == 1 ? "trägt" : "tragen")}");
        if (build > 0) parts.Add($"{build} {(build == 1 ? "baut" : "bauen")}");
        if (home > 0) parts.Add($"{home} auf dem Rückweg");
        if (rest > 0) parts.Add($"{rest} im Hafen");
        return string.Join(" · ", parts);
    }

    /// <summary>Goods in the port: parcels of other ports and loads of landed drones, "" = none.</summary>
    public static string WaitingText(Building b)
    {
        var sums = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var d in b?.Drones ?? new List<Drone>())
            if (d.Phase == DronePhase.Docked && d.Loaded) sums[d.Item] = sums.GetValueOrDefault(d.Item) + d.Count;
        foreach (var p in b?.Parcels ?? new List<DroneParcel>()) sums[p.Item] = sums.GetValueOrDefault(p.Item) + p.Count;
        return string.Join(", ", sums.Select(s => $"{s.Value} {ItemDatabase.NameOf(s.Key)}"));
    }
}
