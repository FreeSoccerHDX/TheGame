using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gnomeworks.Game;

// 0.40 boats (agent W), Godot-free: the kinds (BoatSpec, BoatRules), the state of one boat (Boat), their store
// (entities/boats.json; the same class mirrors them on clients) and the motion (BoatMotion). The authority side is
// BoatFleet.cs, the picture World/BoatView.cs. Units aboard are kept inside the boat (Boat.Crew): while they
// sail they are in no UnitStore, so nothing walks, hungers, fights or is sent for them.

/// <summary>Numbers of one kind of boat.</summary>
public sealed class BoatSpec
{
    public string Id { get; init; } = "";
    /// <summary>German name ("Segelboot").</summary>
    public string Name { get; init; } = "";
    /// <summary>With article at the start of a sentence ("Das Segelboot").</summary>
    public string TheName { get; init; } = "";
    public string Description { get; init; } = "";
    /// <summary>Least water depth it sails in (m).</summary>
    public float MinDepth { get; init; } = 0.45f;
    public float Length { get; init; } = 5f;
    public float Width { get; init; } = 1.8f;
    /// <summary>Full speed (m/s; the hero walks 4.2).</summary>
    public float Speed { get; init; } = 6f;
    public float Accel { get; init; } = 2f;
    /// <summary>Turning (radians per second), also standing still.</summary>
    public float TurnRate { get; init; } = 1f;
    public float Health { get; init; } = 100f;
    /// <summary>People it carries (heroes and units).</summary>
    public int Capacity { get; init; }
    /// <summary>0.52: pieces of goods its hold takes, whoever is aboard (0 = no hold).</summary>
    public int Hold { get; init; }
    /// <summary>Players select, order and board it (false: it belongs to a workplace, e.g. the fisher).</summary>
    public bool Orderable { get; init; } = true;
    /// <summary>Price from the village stockpile and work seconds in the harbour (empty = not built there).</summary>
    public List<BuildCost> Cost { get; init; } = new();
    public float BuildSeconds { get; init; }
    public string Icon { get; init; } = "";
}

/// <summary>Kinds, numbers and German texts of the boats.</summary>
public static class BoatRules
{
    public const string Small = "boat.small";
    public const string Large = "boat.large";
    /// <summary>Rowing boat of the fisher (moved by its workplace, never by players).</summary>
    public const string Fishing = "boat.fishing";

    public static readonly IReadOnlyList<BoatSpec> Kinds = new[]
    {
        new BoatSpec
        {
            Id = Small, Name = "Segelboot", TheName = "Das Segelboot", Icon = "build_boat_small.png", Capacity = 4, Hold = 30,
            Description = "Kleines Boot für kurze Fahrten, kommt auch in flaches Wasser",
            MinDepth = 0.45f, Length = 5.6f, Width = 1.9f, Speed = 7f, Accel = 2.2f, TurnRate = 1.1f, Health = 150f,
            Cost = { new BuildCost { Item = "item.planks", Amount = 25 }, new BuildCost { Item = "item.wood", Amount = 15 } }, BuildSeconds = 45,
        },
        new BoatSpec
        {
            Id = Large, Name = "Großes Segelschiff", TheName = "Das große Segelschiff", Icon = "build_boat_large.png", Capacity = 12, Hold = 120,
            Description = "Großes Schiff für weite Fahrten übers Meer, schneller, braucht tieferes Wasser",
            MinDepth = 0.8f, Length = 11f, Width = 3.4f, Speed = 10f, Accel = 1.6f, TurnRate = 0.6f, Health = 400f,
            Cost = { new BuildCost { Item = "item.planks", Amount = 70 }, new BuildCost { Item = "item.wood", Amount = 50 }, new BuildCost { Item = "item.cloth", Amount = 10 } }, // 0.49: sails of Tuch (8 wool before)
            BuildSeconds = 120,
        },
        new BoatSpec
        {
            Id = Fishing, Name = "Fischerboot", TheName = "Das Fischerboot", Icon = "build_boat_small.png", Capacity = 2, Orderable = false,
            Description = "Ruderboot der Fischerhütte",
            MinDepth = 0.4f, Length = 3.8f, Width = 1.5f, Speed = 3.2f, Accel = 1.6f, TurnRate = 1.5f, Health = 80f,
        },
    };

    public static BoatSpec Get(string id)
    {
        foreach (var k in Kinds)
            if (k.Id == id) return k;
        return Kinds[0];
    }

    public static bool Known(string id) => Kinds.Any(k => k.Id == id);

    /// <summary>How near (m) the shore or a pier must be to get on or off (from the hull's edge).</summary>
    public const double LandReach = 12;
    /// <summary>A guest sees boats of others within this distance of hero or camera point; they vanish beyond the second one.</summary>
    public const double SeeRadius = 420, ForgetRadius = 480;
    /// <summary>Seconds between position updates: near the player, and for own boats far away.</summary>
    public const double PoseInterval = 0.15, FarPoseInterval = 1.0;
    /// <summary>Full simulation within this distance of a player; farther boats move once a second along their route.</summary>
    public const double ExactRadius = 260;

    public const string TextNoRoute = "Kein Wasserweg dorthin";
    public const string TextNearest = "Näher kommt {0} nicht heran";
    public const string TextShallow = "Hier ist es zu flach";

    public static string HealthText(float left, float max) =>
        string.Format(global::Gnomeworks.Game.GermanFormat.Culture, "{0:0} / {1:0}", Math.Ceiling(Math.Max(0, left)), max);
}

public enum BoatOrder : byte
{
    /// <summary>Lies still.</summary>
    Idle = 0,
    /// <summary>Looks for a route to Goal (a few ticks on long ways).</summary>
    Route = 1,
    /// <summary>Follows its route to Goal.</summary>
    Sail = 2,
    /// <summary>A hero aboard holds the helm (WASD).</summary>
    Steer = 3,
}

/// <summary>A hero aboard: kept by the player id, so the seat stays his while he is disconnected.</summary>
public sealed class BoatHero
{
    /// <summary>Player id ("" = the local player of a single-player world).</summary>
    public string Player { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Connection id now (0 = not connected).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Net { get; set; }
    public BoatHero Clone() => (BoatHero)MemberwiseClone();
}

/// <summary>One boat. Position and heading are world metres / radians (0 faces -Z, like units).</summary>
public sealed class Boat
{
    public long Id { get; set; }
    public string Kind { get; set; } = BoatRules.Small;
    public int Team { get; set; } = 1;
    public double X { get; set; }
    public double Z { get; set; }
    public float Heading { get; set; }
    public float Speed { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public float Damage { get; set; }
    /// <summary>Building it belongs to (harbour that built it, fisher's hut; 0 = none).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long Home { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public BoatOrder Order { get; set; }
    /// <summary>Where it sails to (Route, Sail).</summary>
    public double GoalX { get; set; }
    public double GoalZ { get; set; }
    /// <summary>Units aboard (kept here, in no UnitStore meanwhile).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<Unit> Crew { get; set; }
    /// <summary>Heroes aboard.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<BoatHero> Heroes { get; set; }
    /// <summary>People to draw when nobody is listed above (a fisher in his boat).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Rowers { get; set; }
    /// <summary>What lies in it (the fisher's catch; free text for the workplace that owns the boat).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string Load { get; set; }
    /// <summary>The worker whose boat this is right now (fisher; he is hidden inside his hut meanwhile; 0 = nobody).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long Worker { get; set; }
    /// <summary>What a fishing boat does (Fishing40.cs).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public FishingTask Task { get; set; }
    /// <summary>0.52: goods in the hold (only the own clan is told).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<ItemStack> Hold { get; set; }
    /// <summary>0.52: the trade trip it is on (ShipTrade.cs; only the own clan is told).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ShipTrip Trip { get; set; }

    [JsonIgnore] public BoatSpec Spec => BoatRules.Get(Kind);
    [JsonIgnore] public int Aboard => (Crew?.Count ?? 0) + (Heroes?.Count ?? 0);
    [JsonIgnore] public int Free => Math.Max(0, Spec.Capacity - Aboard);
    [JsonIgnore] public float HealthLeft => Math.Max(0f, Spec.Health - Damage);
    [JsonIgnore] public bool Moving => Speed > 0.05f || Order != BoatOrder.Idle;
    /// <summary>Unit vector it points to.</summary>
    [JsonIgnore] public (double X, double Z) Forward => (-Math.Sin(Heading), -Math.Cos(Heading));

    /// <summary>Copy with its own lists (the units inside are copied too).</summary>
    public Boat Clone()
    {
        var c = (Boat)MemberwiseClone();
        c.Crew = Crew?.Select(u => u.Clone()).ToList();
        c.Heroes = Heroes?.Select(h => h.Clone()).ToList();
        c.Hold = Hold?.ToList();
        c.Trip = Trip?.Clone();
        return c;
    }
}

/// <summary>Position of a moving boat as it is sent.</summary>
public readonly record struct BoatPose(long Id, double X, double Z, float H, float S);

/// <summary>All boats of a world, ordered by id (authority store and client mirror).</summary>
public sealed class BoatStore
{
    public const string FileName = "boats.json";
    const int FileVersion = 1;

    readonly SortedDictionary<long, Boat> _boats = new();
    /// <summary>Last known place of players whose ship went away while they were not connected (player id → land).</summary>
    readonly SortedDictionary<string, double[]> _stranded = new(StringComparer.OrdinalIgnoreCase);
    long _nextId = 1;

    public string LastError { get; private set; }
    public bool FromFile { get; private set; }

    public IReadOnlyCollection<Boat> All => _boats.Values;
    public int Count => _boats.Count;
    public Boat Get(long id) => _boats.TryGetValue(id, out var b) ? b : null;
    public IEnumerable<Boat> OfHome(long building) => _boats.Values.Where(b => b.Home == building);

    public event Action<Boat> Added, Removed, Changed;

    public Boat Add(Boat boat)
    {
        if (boat == null) return null;
        if (boat.Id <= 0) boat.Id = _nextId;
        _nextId = Math.Max(_nextId, boat.Id + 1);
        _boats[boat.Id] = boat;
        Added?.Invoke(boat);
        return boat;
    }

    public bool Remove(long id)
    {
        if (!_boats.Remove(id, out var b)) return false;
        Removed?.Invoke(b);
        return true;
    }

    /// <summary>Mirror: takes over a boat the server sent.</summary>
    public void Upsert(Boat boat)
    {
        if (boat == null) return;
        bool known = _boats.ContainsKey(boat.Id);
        _boats[boat.Id] = boat;
        _nextId = Math.Max(_nextId, boat.Id + 1);
        if (known) Changed?.Invoke(boat);
        else Added?.Invoke(boat);
    }

    public void Touch(Boat boat) => Changed?.Invoke(boat);

    public void ApplyPoses(IEnumerable<BoatPose> poses)
    {
        foreach (var p in poses ?? Array.Empty<BoatPose>())
            if (Get(p.Id) is { } b) (b.X, b.Z, b.Heading, b.Speed) = (p.X, p.Z, p.H, p.S);
    }

    public void Clear()
    {
        foreach (var id in _boats.Keys.ToList()) Remove(id);
    }

    /// <summary>The boat a unit is aboard of, or null.</summary>
    public Boat WithUnit(long unit)
    {
        foreach (var b in _boats.Values)
            if (b.Crew != null)
                foreach (var u in b.Crew)
                    if (u.Id == unit) return b;
        return null;
    }

    /// <summary>The boat a connected hero is aboard of, or null.</summary>
    public Boat WithHero(int netId)
    {
        if (netId == 0) return null;
        foreach (var b in _boats.Values)
            if (b.Heroes != null)
                foreach (var h in b.Heroes)
                    if (h.Net == netId) return b;
        return null;
    }

    public Boat WithPlayer(string player) =>
        _boats.Values.FirstOrDefault(b => b.Heroes != null && b.Heroes.Any(h => string.Equals(h.Player, player, StringComparison.OrdinalIgnoreCase)));

    public long MaxUnitId => _boats.Values.SelectMany(b => b.Crew ?? Enumerable.Empty<Unit>()).Select(u => u.Id).DefaultIfEmpty(0).Max();

    public void Strand(string player, double x, double z) => _stranded[player ?? ""] = new[] { Math.Round(x, 2), Math.Round(z, 2) };
    public (double X, double Z)? TakeStranded(string player) =>
        _stranded.Remove(player ?? "", out var at) && at is { Length: 2 } ? (at[0], at[1]) : null;

    sealed class FileDto
    {
        public int Version { get; set; }
        public long NextId { get; set; }
        public List<Boat> Boats { get; set; } = new();
        public SortedDictionary<string, double[]> Stranded { get; set; }
    }

    /// <summary>Loads entities/boats.json (missing file = no boats).</summary>
    public void Load(string entitiesFolder)
    {
        FromFile = false;
        LastError = null;
        _boats.Clear();
        _stranded.Clear();
        _nextId = 1;
        if (string.IsNullOrEmpty(entitiesFolder)) return;
        string path = Path.Combine(entitiesFolder, FileName);
        if (!File.Exists(path)) return;
        try
        {
            var file = JsonSerializer.Deserialize<FileDto>(GameJson.StripBom(File.ReadAllText(path)), GameJson.Read)
                       ?? throw new InvalidDataException("empty document");
            if (file.Version > FileVersion) throw new InvalidDataException($"version {file.Version} is newer than {FileVersion}");
            foreach (var b in file.Boats ?? new List<Boat>())
            {
                if (b == null || b.Id <= 0 || !BoatRules.Known(b.Kind) || !double.IsFinite(b.X) || !double.IsFinite(b.Z)) continue;
                b.Crew?.RemoveAll(u => u == null || u.Id <= 0);
                b.Heroes?.RemoveAll(h => h == null);
                b.Hold?.RemoveAll(h => h.IsEmpty);
                if (b.Hold is { Count: 0 }) b.Hold = null;
                foreach (var h in b.Heroes ?? new List<BoatHero>()) h.Net = 0; // nobody is connected yet
                if (b.Order == BoatOrder.Steer) b.Order = BoatOrder.Idle;
                if (b.Order == BoatOrder.Sail) b.Order = BoatOrder.Route; // the route is searched again
                _boats[b.Id] = b;
                _nextId = Math.Max(_nextId, b.Id + 1);
            }
            foreach (var (k, v) in file.Stranded ?? new SortedDictionary<string, double[]>())
                if (v is { Length: 2 }) _stranded[k] = v;
            _nextId = Math.Max(_nextId, file.NextId);
            FromFile = true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or NotSupportedException)
        {
            _boats.Clear();
            SaveFile.MarkUnreadable(path);
            LastError = $"{FileName}: unreadable, skipped ({e.Message})";
        }
    }

    /// <summary>Async save (0.20 pattern): serialised now, written by the SaveWriter. Null when there is nothing to keep.</summary>
    public SaveFile CaptureSave(string entitiesFolder)
    {
        if (string.IsNullOrEmpty(entitiesFolder)) throw new ArgumentException("no entities folder given");
        string path = Path.Combine(entitiesFolder, FileName);
        if (_boats.Count == 0 && _stranded.Count == 0 && !File.Exists(path)) return null;
        var boats = _boats.Values.Select(b => b.Clone()).ToList();
        foreach (var h in boats.SelectMany(b => b.Heroes ?? new List<BoatHero>())) h.Net = 0; // connection ids are not saved
        var file = new FileDto { Version = FileVersion, NextId = _nextId, Boats = boats, Stranded = _stranded.Count > 0 ? _stranded : null };
        int count = boats.Count;
        string json = JsonSerializer.Serialize(file, GameJson.WriteIndented);
        return new SaveFile(path, GameJson.Utf8(json), tmp =>
        {
            var back = JsonSerializer.Deserialize<FileDto>(File.ReadAllText(tmp), GameJson.Read);
            if (back == null || back.Version != FileVersion || back.Boats.Count != count)
                throw new InvalidDataException("validation of the written boats failed");
        });
    }

    /// <summary>Writes entities/boats.json now (only when there is something to keep); problems go to LastError.</summary>
    public void Save(string entitiesFolder)
    {
        LastError = null;
        if (string.IsNullOrEmpty(entitiesFolder)) return;
        try
        {
            var f = CaptureSave(entitiesFolder);
            if (f == null) return;
            Directory.CreateDirectory(entitiesFolder);
            f.WriteNow();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            LastError = $"{FileName}: not written ({e.Message})";
        }
    }
}

/// <summary>What a boat does right now besides its saved state: the points of its route, the helm.</summary>
public sealed class BoatCourse
{
    /// <summary>Points ahead (WaterRoute.Points); At = the next one.</summary>
    public List<(double X, double Z)> Points = new();
    public int At;
    /// <summary>Helm: wanted direction (world, length 0–1).</summary>
    public double SteerX, SteerZ;
    /// <summary>Seconds in which it could not move on.</summary>
    public double Stuck;
    /// <summary>The last step was stopped by shallow water or a pier.</summary>
    public bool Blocked;
    public bool Ended => At >= Points.Count;

    public void Set(List<(double X, double Z)> points)
    {
        Points = points ?? new List<(double, double)>();
        At = 0;
        Stuck = 0;
    }
}

/// <summary>Moves boats: acceleration, turning, slowing down in bends and before the goal; never onto land or into a pier.</summary>
public static class BoatMotion
{
    /// <summary>Longest step of the exact motion (s).</summary>
    public const double MaxStep = 0.2;
    /// <summary>Distance at which the last point counts as reached.</summary>
    public const double Arrive = 0.8;

    public static float Angle(float a)
    {
        a %= MathF.Tau;
        if (a > MathF.PI) a -= MathF.Tau;
        else if (a < -MathF.PI) a += MathF.Tau;
        return a;
    }

    public static float HeadingTo(double dx, double dz) => MathF.Atan2((float)-dx, (float)-dz);

    /// <summary>Follows the course for dt seconds; true when its end is reached (the boat lies still then).</summary>
    public static bool Follow(Boat b, BoatCourse c, WaterMap map, double dt)
    {
        var s = b.Spec;
        while (dt > 1e-6)
        {
            double step = Math.Min(dt, MaxStep);
            dt -= step;
            if (c.Ended)
            {
                b.Speed = 0;
                return true;
            }
            var p = c.Points[c.At];
            double dx = p.X - b.X, dz = p.Z - b.Z, d = Math.Sqrt(dx * dx + dz * dz);
            bool last = c.At == c.Points.Count - 1;
            if (last && d <= Arrive)
            {
                b.Speed = 0;
                c.At++;
                return true;
            }
            if (!last)
            {
                // Round the corner early where the water allows it.
                var n = c.Points[c.At + 1];
                int work = 0;
                if (d < 2.5 || (d < s.Speed * 1.2 && map.LineOpen(b.X, b.Z, n.X, n.Z, s.MinDepth, ref work)))
                {
                    c.At++;
                    continue;
                }
            }
            float diff = Turn(b, HeadingTo(dx, dz), step);
            double want = s.Speed;
            if (diff > 0.35) want = Math.Min(want, Math.Max(0.25, s.TurnRate * d * 0.45)); // the bend must end at the point
            want *= Math.Max(0.04, Math.Cos(Math.Min(diff, 1.55)));
            if (last) want = Math.Min(want, Math.Sqrt(2 * s.Accel * Math.Max(0.02, d - Arrive * 0.5)) + 0.15);
            Advance(b, c, map, want, step, routed: true, Math.Max(0, d));
        }
        return c.Ended;
    }

    /// <summary>Sails where the helm points for dt seconds (length of the direction = throttle; none = comes to rest).</summary>
    public static void Steer(Boat b, BoatCourse c, WaterMap map, double dt)
    {
        var s = b.Spec;
        while (dt > 1e-6)
        {
            double step = Math.Min(dt, MaxStep);
            dt -= step;
            double len = Math.Min(1, Math.Sqrt(c.SteerX * c.SteerX + c.SteerZ * c.SteerZ));
            double want = 0;
            if (len > 0.05)
            {
                float diff = Turn(b, HeadingTo(c.SteerX, c.SteerZ), step);
                want = s.Speed * len * Math.Max(0.12, Math.Cos(Math.Min(diff, 1.5)));
            }
            Advance(b, c, map, want, step, routed: false, double.MaxValue);
        }
    }

    /// <summary>Coarse motion of far boats: straight along the points at full speed; true at the end.</summary>
    public static bool Coarse(Boat b, BoatCourse c, double dt)
    {
        double left = b.Spec.Speed * dt;
        b.Speed = b.Spec.Speed;
        while (!c.Ended)
        {
            var p = c.Points[c.At];
            double dx = p.X - b.X, dz = p.Z - b.Z, d = Math.Sqrt(dx * dx + dz * dz);
            if (d > 0.01) b.Heading = HeadingTo(dx, dz);
            if (d > left)
            {
                b.X += dx / d * left;
                b.Z += dz / d * left;
                return false;
            }
            (b.X, b.Z) = p;
            left -= d;
            c.At++;
        }
        b.Speed = 0;
        return true;
    }

    /// <summary>Turns towards a heading; returns the angle that is left.</summary>
    static float Turn(Boat b, float heading, double dt)
    {
        float diff = Angle(heading - b.Heading), max = b.Spec.TurnRate * (float)dt;
        b.Heading = Angle(b.Heading + Math.Clamp(diff, -max, max));
        return Math.Abs(Angle(heading - b.Heading));
    }

    static void Advance(Boat b, BoatCourse c, WaterMap map, double want, double dt, bool routed, double most)
    {
        var s = b.Spec;
        double a = want > b.Speed ? s.Accel : s.Accel * 2;
        b.Speed = (float)(b.Speed + Math.Clamp(want - b.Speed, -a * dt, a * dt));
        if (b.Speed < 0.02f && want < 0.02)
        {
            b.Speed = 0;
            c.Blocked = false;
            return;
        }
        var (fx, fz) = b.Forward;
        double go = Math.Min(b.Speed * dt, most), nx = b.X + fx * go, nz = b.Z + fz * go;
        if (MayEnter(map, b, nx, nz, s.MinDepth, routed))
        {
            (b.X, b.Z) = (nx, nz);
            c.Stuck = 0;
            c.Blocked = false;
            return;
        }
        b.Speed = Math.Min(b.Speed, 0.3f);
        c.Blocked = true;
        c.Stuck += dt;
    }

    /// <summary>Free water, or (a boat that already lies too shallow or beside a new pier) not worse than where it is.</summary>
    static bool MayEnter(WaterMap map, Boat b, double x, double z, float minDepth, bool routed)
    {
        if (map == null) return true;
        // A routed leg was checked on the lattice; between its points the bottom may be a little higher.
        float need = routed ? minDepth * 0.5f : minDepth;
        if (map.OpenAt(x, z, need)) return true;
        float here = map.DepthAt(b.X, b.Z), there = map.DepthAt(x, z);
        bool solidHere = map.Solid(WaterMap.Index(b.X), WaterMap.Index(b.Z)), solidThere = map.Solid(WaterMap.Index(x), WaterMap.Index(z));
        if (solidThere && !solidHere) return false;
        return there >= need || (there > here + 1e-5f && there > 0.1f);
    }
}
