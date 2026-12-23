using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

/// <summary>Rules of the power system (stage 24), Godot-free and shared by authority, views and tests.</summary>
public static class PowerRules
{
    public const string WaterWheel = "building.water_wheel";
    public const string BurnerGenerator = "building.burner_generator";
    public const string Pole = "building.power_pole";
    /// <summary>0.33: the Hochspannungsmast: 20 m to other poles, 8 m to generators and consumers (BuildingDef.PowerLocalRange).</summary>
    public const string Pylon = "building.power_pylon";
    public const string Lamp = "building.lamp";
    public const string TextNeedsWater = "Das Wasserrad muss ins Wasser ragen";
    /// <summary>Seconds one unit of fuel keeps a burner generator running.</summary>
    public static readonly Dictionary<string, double> FuelSeconds = new()
    {
        ["item.wood"] = 60, ["item.planks"] = 10, // 0.49: was 30; 1 log saws into 6 planks, so they burn as long as the log
        ["item.sticks"] = 15,
    };

    public static bool IsFuel(string item) => item != null && FuelSeconds.ContainsKey(item);
    public static bool NeedsWater(BuildingDef def) => def?.Id == WaterWheel;
    public static bool IsPowerNode(BuildingDef def) => def != null && (def.PowerUse > 0 || def.PowerOutput > 0 || def.PowerRange > 0);

    /// <summary>Water wheel: at least one footprint cell must be water (others may be land). Null = fine.</summary>
    public static string WaterProblem(BuildingDef def, Footprint f, Func<double, double, float> groundAt)
    {
        if (!NeedsWater(def) || groundAt == null) return null;
        return TouchesWater(f, groundAt) ? null : TextNeedsWater;
    }

    public static bool TouchesWater(Footprint f, Func<double, double, float> groundAt)
    {
        if (groundAt == null) return false;
        foreach (var (cx, cz) in f.Cells())
            if (groundAt(cx + 0.5, cz + 0.5) < GameAuthority.WaterLevel) return true;
        return false;
    }

    /// <summary>
    /// Splits the power nodes into networks (connected components of <see cref="Connects"/>): a pole links every
    /// power node whose footprint lies within its PowerRange of the pole's centre (pole↔pole uses the larger range).
    /// Generators and consumers only connect through poles; nodes without any pole form their own network.
    /// 0.16: grid-bucketed (<see cref="Links"/>), so thousands of nodes stay cheap.
    /// </summary>
    public static List<List<Building>> Networks(IEnumerable<Building> buildings)
    {
        var nodes = Nodes(buildings);
        var parent = Enumerable.Range(0, nodes.Count).ToArray();
        int Find(int i) { while (parent[i] != i) i = parent[i] = parent[parent[i]]; return i; }
        foreach (var (i, j) in Links(nodes)) parent[Find(i)] = Find(j);
        return Enumerable.Range(0, nodes.Count).GroupBy(Find).Select(g => g.Select(i => nodes[i].B).ToList()).ToList();
    }

    // ---------------------------------------------------------------- 0.16 power poles and industry

    /// <summary>0.16: the village's generator (GameAuthority.Industry.cs): a stoker burns logs from its storage.</summary>
    public const string SteamEngine = "building.steam_engine";
    /// <summary>0.46: the Kraftwerk of the Elektrozeit: like the steam engine (fuel order, stokers, upgrades), five times the power.</summary>
    public const string PowerPlant = "building.power_plant";
    /// <summary>0.46: a generator with a boiler: burns the fuels of the Schmelze in the player's order and needs a stoker.</summary>
    public static bool IsBoiler(string defId) => defId is SteamEngine or PowerPlant;
    /// <summary>0.46: seconds one log keeps the Kraftwerk running (250 kW: twice the energy per log of the steam engine).</summary>
    public const double PlantSecondsPerLog = 12;
    /// <summary>
    /// 0.16: the fixed reach of a power pole in metres (data: "powerRange" of building.power_pole). Everything whose
    /// footprint lies within it of the pole's centre is connected automatically – no wires are laid by hand.
    /// </summary>
    public const float PoleRange = 8f;
    /// <summary>0.16: extra speed of a powered industry building at full power (1 = twice as fast); unpowered it works at base speed.</summary>
    public const double IndustryBoost = 1.0;
    /// <summary>0.16: seconds one log keeps the steam engine running (only while its network draws power).</summary>
    public const double SteamSecondsPerLog = 30;
    public const string SteamFuel = "item.wood";

    /// <summary>0.16: a village work building that runs faster with power (mill, sawmill: "powerUse" and "workerSlots").</summary>
    public static bool IsIndustry(BuildingDef def) => def != null && def.PowerUse > 0 && def.WorkerSlots > 0 && !def.RequiresPower; // 0.46: required power is no accelerator

    /// <summary>0.16: a consumer draws power right now: industry only while it works (Building.Food.Working), 0.46 required power while it wants to work (Building.PowerDraw), lamps always.</summary>
    public static bool ConsumerActive(Building b, BuildingDef def) => PowerNeedRules.Requires(def) ? b?.PowerDraw == true : !IsIndustry(def) || b?.Food?.Working == true;

    /// <summary>0.16: speed multiplier of an industry building at this power satisfaction (1 unpowered … 1 + IndustryBoost).</summary>
    public static double SpeedFactor(float satisfaction) => 1.0 + IndustryBoost * Math.Clamp(satisfaction, 0f, 1f);

    /// <summary>
    /// Seconds one unit of fuel keeps this generator running, 0 = no fuel. 0.40: the steam engine burns the fuels of the
    /// Schmelze (SmeltRules.Fuels), each as many times longer as a log (coal 112.5, charcoal 75, logs 30, sticks 11.25 s).
    /// </summary>
    public static double FuelSecondsOf(BuildingDef def, string item)
    {
        if (IsBoiler(def?.Id)) return SmeltRules.IsFuel(item) ? (def.Id == PowerPlant ? PlantSecondsPerLog : SteamSecondsPerLog) * SmeltRules.BurnSeconds(item) / SmeltRules.BurnSeconds(SteamFuel) : 0;
        return item != null && FuelSeconds.TryGetValue(item, out var s) ? s : 0;
    }

    /// <summary>0.32: seconds one unit of fuel keeps this generator running at its upgrade level (GeneratorRules.BurnFactor).</summary>
    public static double FuelSecondsOf(Building b, BuildingDef def, string item) => FuelSecondsOf(def, item) * GeneratorRules.BurnFactor(b, def);

    /// <summary>0.32: seconds of running in the storage (not counting the burning item).</summary>
    public static double StoredFuelSeconds(Building b, BuildingDef def)
    {
        double sum = 0;
        if (b?.Storage == null) return 0;
        foreach (var s in b.Storage)
            if (s != null && s.Count > 0 && !SmeltRules.Unwanted(b, s.Item)) sum += s.Count * FuelSecondsOf(b, def, s.Item);
        return sum;
    }

    /// <summary>0.32: share 0..1 of the burning item still left (0 = cold).</summary>
    public static double BurnShare(Building b, BuildingDef def)
    {
        if (b?.BurnItem == null || b.BurnLeft <= 0) return 0;
        double total = FuelSecondsOf(b, def, b.BurnItem);
        return total <= 0 ? 0 : Math.Clamp(b.BurnLeft / total, 0, 1);
    }

    /// <summary>A power node with its definition and footprint (Links, PowerGraph).</summary>
    public readonly record struct Node(Building B, BuildingDef D, Footprint F);

    /// <summary>The power nodes among the buildings (all of them, sites included; callers filter).</summary>
    public static List<Node> Nodes(IEnumerable<Building> buildings)
    {
        var list = new List<Node>();
        foreach (var b in buildings ?? Enumerable.Empty<Building>())
        {
            var def = BuildingDatabase.Get(b?.Def);
            if (IsPowerNode(def)) list.Add(new Node(b, def, b.GetFootprint(def)));
        }
        return list;
    }

    /// <summary>
    /// 0.16: are two power nodes connected? A pole reaches every node whose footprint is within its range of the
    /// pole's centre; two poles use the larger range (either direction). Two non-poles never connect directly.
    /// 0.33: a pole reaches generators and consumers only within its <see cref="LocalRange"/> (Hochspannungsmast 8 m).
    /// </summary>
    public static bool Connects(in Node a, in Node b)
    {
        float ra = a.D.PowerRange, rb = b.D.PowerRange;
        if (ra <= 0 && rb <= 0) return false;
        if (ra > 0 && rb > 0)
        {
            double r = Math.Max(ra, rb);
            return b.F.DistanceTo(a.F.CenterX, a.F.CenterZ) <= r || a.F.DistanceTo(b.F.CenterX, b.F.CenterZ) <= r;
        }
        return ra > 0 ? b.F.DistanceTo(a.F.CenterX, a.F.CenterZ) <= LocalRange(a.D) : a.F.DistanceTo(b.F.CenterX, b.F.CenterZ) <= LocalRange(b.D);
    }

    /// <summary>0.33: reach of a pole to generators and consumers (Hochspannungsmast: shorter than to other poles).</summary>
    public static float LocalRange(BuildingDef def) => def == null ? 0 : def.PowerLocalRange > 0 ? Math.Min(def.PowerLocalRange, def.PowerRange) : def.PowerRange;

    /// <summary>
    /// 0.16: every connected pair (i &lt; j, indices into <paramref name="nodes"/>), found through a grid of cells as
    /// large as the longest pole range: each pole only looks at the nodes in the cells around it.
    /// </summary>
    public static List<(int A, int B)> Links(IReadOnlyList<Node> nodes)
    {
        var links = new List<(int, int)>();
        if (nodes == null || nodes.Count < 2) return links;
        double maxRange = 0, maxHalf = 0;
        foreach (var n in nodes)
        {
            maxRange = Math.Max(maxRange, n.D.PowerRange);
            maxHalf = Math.Max(maxHalf, Math.Max(n.F.W, n.F.D) * 0.75);
        }
        if (maxRange <= 0) return links;
        double cell = Math.Max(4.0, maxRange);
        var grid = new Dictionary<(int, int), List<int>>();
        (int, int) CellOf(double x, double z) => ((int)Math.Floor(x / cell), (int)Math.Floor(z / cell));
        for (int i = 0; i < nodes.Count; i++)
        {
            var key = CellOf(nodes[i].F.CenterX, nodes[i].F.CenterZ);
            if (!grid.TryGetValue(key, out var list)) grid[key] = list = new List<int>();
            list.Add(i);
        }
        int reach = (int)Math.Ceiling((maxRange + maxHalf) / cell);
        for (int i = 0; i < nodes.Count; i++)
        {
            if (nodes[i].D.PowerRange <= 0) continue;
            var (cx, cz) = CellOf(nodes[i].F.CenterX, nodes[i].F.CenterZ);
            for (int gx = cx - reach; gx <= cx + reach; gx++)
            for (int gz = cz - reach; gz <= cz + reach; gz++)
            {
                if (!grid.TryGetValue((gx, gz), out var list)) continue;
                foreach (int j in list)
                {
                    if (j == i) continue;
                    if (nodes[j].D.PowerRange > 0 && j < i) continue; // pole pairs once (the lower index finds them)
                    if (!Connects(nodes[i], nodes[j])) continue;
                    links.Add(i < j ? (i, j) : (j, i));
                }
            }
        }
        return links;
    }

    /// <summary>Satisfaction of a network: min(1, supply / demand); 1 without demand.</summary>
    public static float Satisfaction(float supply, float demand) =>
        demand <= 0f ? 1f : Math.Clamp(supply / demand, 0f, 1f);
}

// Energy: generators, lines, consumers (roadmap stage 24). Owner: energy agent.
public sealed partial class GameAuthority
{
    /// <summary>Seconds between network recomputations.</summary>
    public const double PowerInterval = 0.25;

    /// <summary>Optional hook: does a consumer draw power right now (e.g. a machine with work)? Default: always.</summary>
    public Func<Building, bool> IsConsumerActive { get; set; }

    /// <summary>Per network info by building id: supply and demand in kW (for the info text).</summary>
    readonly Dictionary<long, (float Supply, float Demand)> _powerNet = new();
    readonly Dictionary<long, float> _satisfaction = new();
    double _powerTimer = PowerInterval;

    /// <summary>0.32: SetGeneratorCommand ("Aktiviert" / "Deaktiviert"); false = not a power command.</summary>
    bool HandlePower(int netId, Player p, GameCommand command)
    {
        if (command is not SetGeneratorCommand c) return false;
        SetGenerator(netId, c.BuildingId, c.On);
        return true;
    }

    /// <summary>0.32: a generator was switched on (true) or off (tests, logs).</summary>
    public event Action<Building, bool> GeneratorSwitched;

    /// <summary>
    /// 0.32: switches a fuel generator of a team the sender may control on or off (netId 0 = tests, no check).
    /// Off keeps the storage and the burning item; on lights the next item at once. True = applied.
    /// </summary>
    public bool SetGenerator(int netId, long buildingId, bool on)
    {
        var b = Buildings?.Get(buildingId);
        var def = BuildingDatabase.Get(b?.Def);
        if (b == null || !GeneratorRules.IsFuelGenerator(def) || b.Construction != null)
        {
            if (netId != 0) Sink?.Send(netId, new NoticeEvent(GeneratorRules.TextNoGenerator, true));
            return false;
        }
        if (netId != 0 && !CanControl(netId, VillageRules.TeamOf(b)))
        {
            Sink?.Send(netId, new NoticeEvent(GeneratorRules.TextNotOwn, true));
            return false;
        }
        if (b.Off == !on) return true;
        b.Off = !on;
        if (on) Ignite(b, def);
        BroadcastBuilding(b, netId);
        GeneratorSwitched?.Invoke(b, on);
        return true;
    }

    /// <summary>
    /// 0.32: lights the next fuel item of a generator that is on and cold: one item leaves the storage and burns
    /// (Building.BurnItem/BurnLeft), so it can not be taken back. The steam engine needs its stoker. True = lit.
    /// </summary>
    bool Ignite(Building b, BuildingDef def)
    {
        if (b == null || b.Off || b.Construction != null || b.BurnLeft > 0 || !GeneratorRules.IsFuelGenerator(def)) return false;
        if (PowerRules.IsBoiler(def.Id) && !BoilerStaffed(b)) return false;
        return LightNext(b, def, 0);
    }

    /// <summary>Takes the next fuel item out of the storage into the fire with <paramref name="carry"/> seconds already used; false = none.</summary>
    bool LightNext(Building b, BuildingDef def, double carry)
    {
        // 0.40: a building with a fuel order (Dampfmaschine) burns the first allowed fuel of it.
        string next = SmeltRules.HasFuelOrder(def.Id) ? SmeltRules.NextToBurn(b, i => StoredCount(b, i)) : null;
        var slot = b.Storage?.FirstOrDefault(s => s != null && s.Count > 0 && (SmeltRules.HasFuelOrder(def.Id) ? s.Item == next : PowerRules.FuelSecondsOf(def, s.Item) > 0));
        if (slot == null)
        {
            if (b.BurnItem != null || b.BurnLeft != 0)
            {
                b.BurnItem = null;
                b.BurnLeft = 0;
                MarkBuildingDirty(b);
            }
            return false;
        }
        string item = slot.Item;
        slot.Count--;
        if (slot.Count <= 0) b.Storage.Remove(slot);
        b.BurnItem = item;
        b.BurnLeft = (float)Math.Max(0, PowerRules.FuelSecondsOf(b, def, item) - carry);
        MarkBuildingDirty(b);
        FuelBurned?.Invoke(b, item);
        return true;
    }

    /// <summary>0.32: lights a fuel generator right after fuel was put in (StorageTransferCommand, InsertInto).</summary>
    void IgniteAfterInsert(Building b)
    {
        var def = BuildingDatabase.Get(b?.Def);
        if (GeneratorRules.IsFuelGenerator(def)) Ignite(b, def);
    }

    /// <summary>Recomputes networks and balances supply/demand. Runs before TickMachines.</summary>
    void TickPower(double dt)
    {
        if (Buildings == null) return;
        _powerTimer += dt;
        if (_powerTimer < PowerInterval) return;
        double step = _powerTimer;
        _powerTimer = 0;
        _powerClock += step;
        _powerRound++;
        RecomputePowerCore(step, all: !FarSimEnabled);
    }

    // 0.30 (stage 28): far networks (no member near a player) are balanced every BuildingLod.PowerFarEvery intervals;
    // generators then burn the exact time since the network's last balance (GameAuthority.FarSim.cs).
    double _powerClock;
    long _powerRound;
    readonly List<bool> _powerNetFar = new();
    readonly List<double> _powerNetLast = new();

    /// <summary>Generator output right now in kW (water wheel needs water, burner generator fuel, 0.16 steam engine logs and a stoker).</summary>
    public float GeneratorOutput(Building b)
    {
        var def = BuildingDatabase.Get(b?.Def);
        if (def == null || def.PowerOutput <= 0 || b.Construction != null || b.Off || DefenseRules.Wrecked(b)) return 0f; // 0.32: switched off, 0.36: below 20 %
        if (PowerRules.IsBoiler(def.Id)) return SteamRunning(b) ? GeneratorRules.Output(b, def) : 0f; // 0.16 (GameAuthority.Industry.cs); 0.33: by level
        if (PowerRules.NeedsWater(def)) return PowerRules.TouchesWater(b.GetFootprint(def), GroundAt) ? def.PowerOutput : 0f;
        if (def.StorageSlots > 0) return b.BurnLeft > 0 ? GeneratorRules.Output(b, def) : 0f; // 0.32: only while an item burns
        return def.PowerOutput;
    }

    /// <summary>0.16: the cached network topology (rebuilt only when a power building is added, removed or finished).</summary>
    readonly PowerGraph _powerGraph = new();

    /// <summary>0.16: how often the network topology was rebuilt (tests: not every tick).</summary>
    public int PowerGraphRebuilds => _powerGraph.Rebuilds;

    /// <summary>Recomputes all networks now (also used by tests); <paramref name="dt"/> burns fuel.</summary>
    public void RecomputePower(double dt = 0)
    {
        _powerClock += Math.Max(0, dt);
        RecomputePowerCore(dt, all: true);
    }

    void RecomputePowerCore(double dt, bool all)
    {
        bool rebuilt = _powerGraph.Update(Buildings.All); // 0.11: sites do not work (finished buildings only)
        if (rebuilt) _powerNet.Clear();
        var nets = _powerGraph.Networks;
        if (rebuilt || _powerNetFar.Count != nets.Count)
        {
            _powerNetFar.Clear();
            _powerNetLast.Clear();
            for (int n = 0; n < nets.Count; n++)
            {
                _powerNetFar.Add(false);
                _powerNetLast.Add(_powerClock - Math.Max(0, dt));
            }
        }
        for (int n = 0; n < nets.Count; n++)
        {
            var net = nets[n];
            if (!all && _powerNetFar[n] && (_powerRound + n) % BuildingLod.PowerFarEvery != 0)
            {
                FarStats.PowerFarSkips++;
                continue; // 0.30: far network, balanced once a second (staggered)
            }
            double netDt = dt > 0 ? Math.Max(0, _powerClock - _powerNetLast[n]) : 0; // the time since this network's last balance
            _powerNetLast[n] = _powerClock;
            bool near = all;
            float supply = 0f, demand = 0f;
            _netClaims.Clear();
            foreach (long id in net)
            {
                var b = Buildings.Get(id);
                if (b == null) continue;
                var def = BuildingDatabase.Get(b.Def);
                if (b.BurnLeft <= 0 && GeneratorRules.IsFuelGenerator(def)) Ignite(b, def); // 0.32: fuel lights at once
                supply += GeneratorOutput(b);
                if (!near && NearAnyPlayer(b.X, b.Z, BuildingLod.CoarseRadius)) near = true;
                if (PowerNeedRules.Requires(def)) _netClaims.Add(ClaimOf(b, def)); // 0.46 (GameAuthority.Power46.cs)
                else if (def.PowerUse > 0 && (IsConsumerActive?.Invoke(b) ?? PowerRules.ConsumerActive(b, def))) demand += def.PowerUse;
            }
            // 0.46: required power first (each building its full need or none), accelerators and lamps share the rest.
            float rest = supply, needed = 0f, served = demand;
            if (_netClaims.Count > 0)
            {
                rest = PowerShare.Share(_netClaims, supply, _powerClock);
                foreach (var c in _netClaims)
                {
                    if (!c.Wants) continue;
                    needed += c.Need;
                    if (c.On) served += c.Need;
                }
            }
            float sat = rest <= 0.001f ? 0f : PowerRules.Satisfaction(rest, demand); // 0.16: no supply = no power, also while idle
            demand += needed;
            foreach (long id in net)
            {
                var b = Buildings.Get(id);
                if (b == null) continue;
                _powerNet[b.Id] = (supply, demand);
                var def = BuildingDatabase.Get(b.Def);
                float output = def.PowerOutput > 0 ? GeneratorOutput(b) : 0f;
                bool required = PowerNeedRules.Requires(def);
                var claim = required ? _powerClaims.GetValueOrDefault(b.Id) : null;
                bool on = claim?.On == true;
                float value = required ? (on ? 1f : claim?.Enough == true ? PowerNeedRules.StartingShare : PowerNeedRules.StoppedShare(supply, Math.Max(needed, def.PowerUse))) : def.PowerUse > 0 ? sat : def.PowerOutput > 0 ? (output > 0 ? 1f : 0f) : (supply > 0 ? 1f : 0f);
                _satisfaction[b.Id] = required && !on ? 0f : value; // 0.46: never half a factory
                if (Math.Abs(b.Power - value) > 0.005f)
                {
                    b.Power = value;
                    MarkBuildingDirty(b);
                }
                if (netDt > 0 && GeneratorRules.IsFuelGenerator(def) && served > 0 && output > 0) BurnFuel(b, def, netDt);
            }
            _powerNetFar[n] = !near;
        }
        if (!rebuilt) return;
        PruneClaims(); // 0.46
        foreach (var id in _satisfaction.Keys.Where(id => _powerGraph.NetworkOf(id) < 0).ToList()) _satisfaction.Remove(id);
        foreach (var id in _powerNet.Keys.Where(id => _powerGraph.NetworkOf(id) < 0).ToList()) _powerNet.Remove(id);
    }

    /// <summary>
    /// Burns fuel of a generator (0.32): the burning item runs down by <paramref name="dt"/>; when it is used up the
    /// next item of the storage is lit with the rest of the time. The building goes out to the clients when an item
    /// is lit or goes out and every <see cref="BurnSyncSeconds"/> of burning (the window runs its bar in between).
    /// </summary>
    void BurnFuel(Building b, BuildingDef def, double dt)
    {
        double before = b.BurnLeft;
        double left = before - dt;
        while (left <= 0)
        {
            if (!LightNext(b, def, 0)) return; // out of fuel: cold (LightNext marked it)
            left += b.BurnLeft; // the next item burns the rest of the time
            before = double.MaxValue; // a new item: send it
        }
        b.BurnLeft = (float)left;
        if (Math.Floor(before / BurnSyncSeconds) != Math.Floor(left / BurnSyncSeconds)) MarkBuildingDirty(b);
    }

    /// <summary>0.32: the burning item's time left goes out to the clients this often (seconds of burning).</summary>
    public const double BurnSyncSeconds = 5;

    /// <summary>0.16: a generator used up one unit of fuel (tests, logs); 0.32: raised when the item is lit (it leaves the storage then).</summary>
    public event Action<Building, string> FuelBurned;

    /// <summary>Supply and demand (kW) of the network a building belongs to; (0, 0) if none.</summary>
    public (float Supply, float Demand) PowerNetwork(Building b) =>
        b != null && _powerNet.TryGetValue(b.Id, out var v) ? v : (0f, 0f);

    /// <summary>
    /// Share of the requested power a consumer gets this tick, 0..1. Buildings without a power need
    /// (BuildingDef.PowerUse = 0) always get 1. Machines scale their speed with it.
    /// </summary>
    public float PowerSatisfaction(Building b)
    {
        if (b == null) return 1f;
        var def = BuildingDatabase.Get(b.Def);
        if (def == null || def.PowerUse <= 0) return 1f;
        return _satisfaction.TryGetValue(b.Id, out var s) ? s : 0f;
    }

    /// <summary>0.16: speed multiplier of a powered industry building (mill, sawmill): 1 unpowered, up to 1 + IndustryBoost.</summary>
    public double PowerSpeed(Building b)
    {
        var def = BuildingDatabase.Get(b?.Def);
        return PowerRules.IsIndustry(def) ? PowerRules.SpeedFactor(PowerSatisfaction(b)) : 1.0;
    }
}

/// <summary>
/// 0.16: the topology of the power networks, cached. <see cref="Update"/> hashes the finished power buildings
/// (id, position, rotation, type) – O(buildings) without allocations – and only rebuilds the links and networks
/// (grid-bucketed, PowerRules.Links) when that hash changes. Keeps ids, not objects (a client's mirror replaces
/// Building objects on every update). Godot-free; used by the authority, the client's info texts and PowerView.
/// </summary>
public sealed class PowerGraph
{
    readonly List<long[]> _nets = new();
    readonly List<(long A, long B)> _links = new();
    readonly Dictionary<long, int> _netOf = new();
    readonly List<Building> _scratch = new();
    long _key;
    bool _built;

    /// <summary>Networks as building ids (each a connected component).</summary>
    public IReadOnlyList<long[]> Networks => _nets;
    /// <summary>Connected pairs (pole–node and pole–pole) as building ids.</summary>
    public IReadOnlyList<(long A, long B)> Links => _links;
    /// <summary>Times the topology was rebuilt.</summary>
    public int Rebuilds { get; private set; }

    /// <summary>Index of the network of a building, -1 if it is no (finished) power building.</summary>
    public int NetworkOf(long id) => _netOf.TryGetValue(id, out int n) ? n : -1;

    /// <summary>The ids of the network that contains the building, or null.</summary>
    public long[] NetworkIds(long id) => _netOf.TryGetValue(id, out int n) ? _nets[n] : null;

    /// <summary>Recomputes the topology if the finished power buildings changed; true when it was rebuilt.</summary>
    public bool Update(IEnumerable<Building> buildings)
    {
        _scratch.Clear();
        ulong sum = 0, mix = 0;
        foreach (var b in buildings ?? Enumerable.Empty<Building>())
        {
            if (b == null || b.Construction != null) continue;
            var def = BuildingDatabase.Get(b.Def);
            if (!PowerRules.IsPowerNode(def)) continue;
            _scratch.Add(b);
            ulong h = Hash(b, def);
            sum += h;
            mix ^= h * 0x9E3779B97F4A7C15UL + (h >> 29);
        }
        long key = (long)(sum * 31 + mix) ^ _scratch.Count;
        if (_built && key == _key) return false;
        _built = true;
        _key = key;
        Rebuilds++;
        var nodes = PowerRules.Nodes(_scratch);
        var parent = new int[nodes.Count];
        for (int i = 0; i < parent.Length; i++) parent[i] = i;
        int Find(int i) { while (parent[i] != i) i = parent[i] = parent[parent[i]]; return i; }
        _links.Clear();
        foreach (var (i, j) in PowerRules.Links(nodes))
        {
            _links.Add((nodes[i].B.Id, nodes[j].B.Id));
            parent[Find(i)] = Find(j);
        }
        _nets.Clear();
        _netOf.Clear();
        var byRoot = new Dictionary<int, List<long>>();
        var order = new List<int>();
        for (int i = 0; i < nodes.Count; i++)
        {
            int r = Find(i);
            if (!byRoot.TryGetValue(r, out var list))
            {
                byRoot[r] = list = new List<long>();
                order.Add(r);
            }
            list.Add(nodes[i].B.Id);
        }
        foreach (int r in order)
        {
            var ids = byRoot[r].ToArray();
            foreach (long id in ids) _netOf[id] = _nets.Count;
            _nets.Add(ids);
        }
        _scratch.Clear();
        return true;
    }

    static ulong Hash(Building b, BuildingDef def)
    {
        unchecked
        {
            ulong h = (ulong)b.Id * 0x9E3779B97F4A7C15UL;
            h ^= (ulong)(uint)b.X * 0xC2B2AE3D27D4EB4FUL;
            h = (h << 23 | h >> 41) ^ (ulong)(uint)b.Z * 0x165667B19E3779F9UL;
            h ^= (ulong)(b.Rotation & 3) << 61;
            h ^= (ulong)(uint)def.Id.GetHashCode() * 0x27D4EB2F165667C5UL;
            return h ^ (h >> 31);
        }
    }
}

/// <summary>Client-side summary of a power network from mirrored buildings (Building.Power of generators = producing).</summary>
public static class PowerInfo
{
    static readonly PowerGraph _graph = new();

    /// <summary>The topology of the mirrored buildings (cached; rebuilt when power buildings change).</summary>
    public static PowerGraph Graph(IEnumerable<Building> all)
    {
        _graph.Update(all);
        return _graph;
    }

    /// <summary>Supply/demand in kW of the network that contains <paramref name="b"/>, or null if b is no (finished) power building.</summary>
    public static (float Supply, float Demand)? Of(Building b, IEnumerable<Building> all)
    {
        if (b == null || all == null || !PowerRules.IsPowerNode(BuildingDatabase.Get(b.Def))) return null;
        var ids = Graph(all).NetworkIds(b.Id);
        if (ids == null) return null;
        float supply = 0f, demand = 0f;
        foreach (var x in Members(ids, all))
        {
            var def = BuildingDatabase.Get(x.Def);
            if (def == null) continue;
            if (def.PowerOutput > 0 && x.Power > 0.5f) supply += GeneratorRules.Output(x, def); // 0.32: by upgrade level
            if (def.PowerUse > 0 && PowerRules.ConsumerActive(x, def)) demand += def.PowerUse;
        }
        return (supply, demand);
    }

    /// <summary>Buildings of a network by id (one pass over the collection).</summary>
    public static List<Building> Members(long[] ids, IEnumerable<Building> all)
    {
        var want = new HashSet<long>(ids ?? Array.Empty<long>());
        var list = new List<Building>(want.Count);
        foreach (var x in all ?? Enumerable.Empty<Building>())
            if (x != null && want.Contains(x.Id)) list.Add(x);
        return list;
    }

    /// <summary>"Netz: 30/2 kW (100 %)" for the hover text; "" for buildings without power.</summary>
    public static string Text(Building b, IEnumerable<Building> all)
    {
        var info = Of(b, all);
        if (info == null) return "";
        var (s, d) = info.Value;
        int pct = (int)Math.Round((s <= 0 ? 0f : PowerRules.Satisfaction(s, d)) * 100f);
        var def = BuildingDatabase.Get(b.Def);
        string stopped = PowerNeedRules.Stopped(b, def) ? $" – {PowerNeedRules.Title(PowerNeedRules.Problem(b, def, int.MaxValue))}, steht still" : ""; // 0.46
        return $"Netz: {s:0}/{d:0} kW ({pct} %){stopped}";
    }

    /// <summary>0.16: "Erzeugung 50 kW · Verbrauch 15 kW · 100 %" for the building window; "" for buildings without power.</summary>
    public static string NetworkLine(Building b, IEnumerable<Building> all)
    {
        var info = Of(b, all);
        if (info == null) return "";
        var (s, d) = info.Value;
        int pct = (int)Math.Round((s <= 0 ? 0f : PowerRules.Satisfaction(s, d)) * 100f);
        return $"Erzeugung {s:0} kW · Verbrauch {d:0} kW · {pct} %";
    }
}
