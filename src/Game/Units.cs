using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gnomeworks.Game;

// Worker units (0.11, roadmap stage 31). Godot-free: the authority (GameAuthority.Units.cs) owns
// the store and runs the workers; clients mirror it (snapshot, UnitUpsertEvent, UnitMovesEvent).

/// <summary>The order a unit follows (what the player told it to do).</summary>
public enum UnitOrder : byte
{
    /// <summary>Nothing to do (shown with the idle marker).</summary>
    Idle = 0,
    /// <summary>Walk to a point, then idle.</summary>
    Move = 1,
    /// <summary>Chop or mine nodes of one kind, carry the yield to the nearest drop-off, repeat.</summary>
    Gather = 2,
    /// <summary>Work on a construction site, then the next one nearby.</summary>
    Build = 3,
    /// <summary>Carry the content of an item pile to the nearest drop-off.</summary>
    Haul = 4,
    /// <summary>Employed at a workplace building (0.12 job board, GameAuthority.Jobs.cs): Target = the building.</summary>
    Work = 5,
    /// <summary>Carry items between buildings and stores (0.12): Source → Target, Want = the item (0 = the stockpile at a drop-off).</summary>
    Carry = 6,
    /// <summary>0.14 combat: attack the enemy unit Target (GameAuthority.Combat.cs).</summary>
    Attack = 7,
    /// <summary>0.14 combat: run to the town centre and stay there (low health, or Want = "alarm").</summary>
    Flee = 8,
    /// <summary>0.14 combat: an enemy's own behaviour (wander, chase, attack, raid; AnchorX/Z = home).</summary>
    Roam = 9,
    /// <summary>0.30 military: a soldier walks between AnchorX/Z and GoalX/Z and fights what it meets (GameAuthority.Military.cs).</summary>
    Patrol = 10,
}

/// <summary>What the unit is doing right now (drives the animation).</summary>
public enum UnitActivity : byte
{
    Idle = 0,
    Walk = 1,
    /// <summary>Swinging the tool (chopping, mining, hammering).</summary>
    Work = 2,
    /// <summary>Sitting and resting (0.12: the store is full, the worker waits before it checks again).</summary>
    Rest = 3,
    /// <summary>0.13: inside a mine (GameAuthority.Mine.cs): hidden, not selectable, no walking, no separation.</summary>
    Inside = 4,
    /// <summary>0.48: handing goods in at a store (carrying something) or taking them out (empty hands): bends down and lifts, no tool.</summary>
    Handle = 5,
}

/// <summary>Position and motion of one unit, sent several times a second (UnitMovesEvent).</summary>
/// <param name="VX">Velocity (m/s) for the client's extrapolation between updates.</param>
public readonly record struct UnitPose(long Id, double X, double Z, float Facing, float VX, float VZ, UnitActivity Activity);

/// <summary>One unit (a worker of a team). Copies travel in snapshots and events; the authority's object is the truth.</summary>
public sealed class Unit
{
    public long Id { get; set; }
    public int Team { get; set; } = 1;
    public string Kind { get; set; } = UnitRules.Worker;
    public double X { get; set; }
    public double Z { get; set; }
    /// <summary>0.40: stands on a deck or stairs (GameAuthority.TrackDecks). Needed over a gate only, where people walk below too; not saved or sent.</summary>
    [JsonIgnore] public bool Up { get; set; }
    /// <summary>Rotation around the vertical axis; 0 faces -Z.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] // 0.12: smaller snapshots
    public float Facing { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] // 0.12: smaller snapshots
    public float VX { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] // 0.12: smaller snapshots
    public float VZ { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] // 0.12: smaller snapshots
    public UnitOrder Order { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] // 0.12: smaller snapshots
    public UnitActivity Activity { get; set; }
    /// <summary>Carried item id (null = empty hands) and amount (at most UnitRules.CarryCapacity).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] // 0.12: smaller snapshots
    public string Carry { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] // 0.12: smaller snapshots
    public int CarryCount { get; set; }
    /// <summary>Gather: the node worked on (or walked to).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] // 0.12: smaller snapshots
    public ResourceId? Node { get; set; }
    /// <summary>Gather: kind of node to look for when the current one is used up.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] // 0.12: smaller snapshots
    public ResourceKind GatherKind { get; set; }
    /// <summary>Build: construction site id; Haul: pile id.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] // 0.12: smaller snapshots
    public long Target { get; set; }
    /// <summary>Move: destination; Gather: where the work area is (the last node).</summary>
    public double GoalX { get; set; }
    public double GoalZ { get; set; }
    /// <summary>On the way to a drop-off with the load.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] // 0.12: smaller snapshots
    public bool Delivering { get; set; }
    /// <summary>Gather/Haul: no drop-off found (waits with its load); shown in the panel.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] // 0.12: smaller snapshots
    public bool NoDropOff { get; set; }
    /// <summary>0.12: the job board gave this job (false = a player's order, pinned until it ends).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] // 0.12: smaller snapshots
    public bool Auto { get; set; }
    /// <summary>0.12: resting because the store is full (checks again after a random 3–8 minutes).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] // 0.12: smaller snapshots
    public bool Resting { get; set; }
    /// <summary>0.12 gather point: the worker gathers within JobRules.GatherRadius of it (the first ordered node).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] // 0.12: smaller snapshots
    public double AnchorX { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] // 0.12: smaller snapshots
    public double AnchorZ { get; set; }
    /// <summary>0.12 Carry: building the items come from (0 = the team's stockpile at a drop-off).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] // 0.12: smaller snapshots
    public long Source { get; set; }
    /// <summary>0.12 Carry: the item to carry.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] // 0.12: smaller snapshots
    public string Want { get; set; }

    // 0.13 tool slots (UnitRules.ToolSlotClass: slot 0 the axe, slot 1 the pickaxe): item id (null = empty) and wear.
    // A new worker carries the basic kit (UnitRules.DefaultTools); saved and sent as one compact string, ToolsData.
    [JsonIgnore] public string Tool0 { get; set; } = UnitRules.DefaultAxe;
    [JsonIgnore] public int Wear0 { get; set; }
    [JsonIgnore] public string Tool1 { get; set; } = UnitRules.DefaultPickaxe;
    [JsonIgnore] public int Wear1 { get; set; }
    /// <summary>0.15: slot 2, the rake ("Harke") of field workers.</summary>
    [JsonIgnore] public string Tool2 { get; set; } = UnitRules.DefaultRake;
    [JsonIgnore] public int Wear2 { get; set; }
    /// <summary>0.45: slot 3, the hammer of workshop workers (a new worker has none).</summary>
    [JsonIgnore] public string Tool3 { get; set; }
    [JsonIgnore] public int Wear3 { get; set; }
    /// <summary>0.13: walking to the stockpile to take a tool (its own is missing or broke).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Fetching { get; set; }
    /// <summary>0.15 toolmaking (GameAuthority.ToolMaking.cs): the tool this worker is making for itself on its tool trip (null = none or a ready tool).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string Making { get; set; }
    /// <summary>0.15: stage of the tool trip (ToolMakingRules.StageStock / StageStation / StageCraft).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public byte MakeStage { get; set; }
    /// <summary>0.14 combat: damage taken (0 = full health; CombatRules.Health). Sent only when it changes.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public float Damage { get; set; }
    /// <summary>0.14 combat: health multiplier of an enemy (world option at its spawn; 0 = 1).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public float HealthScale { get; set; }
    /// <summary>0.15 worker food (WorkerFoodRules): Nahrung points eaten away, 0 = full. Sent when its band changes.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public float Hunger { get; set; }
    /// <summary>0.15: the food slot: item id (null = empty) and count.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string FoodItem { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int FoodCount { get; set; }
    /// <summary>0.15: walking to the stockpile for food.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool FoodTrip { get; set; }
    /// <summary>0.17 worker intelligence level 4: member of the squad of rule Squad - 1 of the team (0 = none; Intelligence.cs).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public byte Squad { get; set; }
    /// <summary>0.30 worker intelligence levels 0-2: 0 = acts on the team's level, 1..3 = held by the player at level 0..2 (IntelligenceRules.Effective).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public byte Mind { get; set; }
    /// <summary>Carrier of the village (TransportRules.VillagePorter, PlayerPorter; 0 = ordinary worker): the job board gives him only goods to carry.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public byte Porter { get; set; }
    /// <summary>Carry by a player's order: the building he carries for (0 = none); <see cref="PorterOnce"/>: only what lies there now.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long PorterAt { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool PorterOnce { get; set; }
    /// <summary>0.45: a carrier with a handcart (Carts45.cs; the item left the stock for it).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Cart { get; set; }
    /// <summary>0.30 military: stance of a soldier (TroopStance).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public byte Stance { get; set; }
    /// <summary>0.30 military: experience of a soldier (kills; MilitaryRules.RankOf).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Xp { get; set; }
    /// <summary>
    /// 0.34 sleep (SleepRules, GameAuthority.Sleep.cs): the house the worker walks to or sleeps in (0 = awake). Asleep he is
    /// inside it (UnitActivity.Inside: hidden, not selectable); his order and workplace stay.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long Home { get; set; }
    /// <summary>0.45 house bonus (Housing45.cs): the house he slept in last night, the day he woke there and whether it gave the work bonus.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long SleptAt { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int SleptDay { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Rested { get; set; }
    /// <summary>0.34 military: "Stellung halten" (G) – the soldier never leaves its spot (independent of the stance).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Holding { get; set; }
    /// <summary>0.34 military: the patrol route as flat x,z pairs (null = none). Never changed in place (replaced).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double[] Patrol { get; set; }
    /// <summary>0.34 military: the patrol point the soldier walks to next.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int PatrolIndex { get; set; }
    /// <summary>
    /// 0.36 worker status (agent F): why the worker waits right now, German text ("Wartet auf Setzlinge", "Lager voll",
    /// "Flieht", …); empty/null = not waiting. Set by the authority while the state lasts (GameAuthority.WaitReasons.cs:
    /// SetWaitReason every step; a step that sets none clears it) and sent with the unit like Activity.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string WaitReason { get; set; }
    /// <summary>
    /// 0.38 portals (PortalNetwork.cs): the portal this unit walks to after a manual order; there it steps through
    /// to the portal's Heimportal and pays its share of the fee (nothing is paid before). 0 = none. Saved and synced, so a
    /// trip survives saving and loading.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long PortalTrip { get; set; }
    /// <summary>0.40 ships (GameAuthority.Ships.cs): the ship this unit walks to and boards; -1 = got off far from home, waits for orders; 0 = none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long BoatTrip { get; set; }
    /// <summary>0.39: an automatic Gather order of the job board on nodes the clan marked for clearing (GameAuthority.ClearMarks.cs).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Clearing { get; set; }
    /// <summary>0.49: orders that wait behind the current one (null = none; Shift + right click). Never changed in place (replaced).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public QueuedOrder[] Queue { get; set; }

    /// <summary>
    /// 0.13 network and save form of the tool slots: null (left out) = the unused basic kit, otherwise
    /// "item:wear,item:wear" per slot (empty item = empty slot). None: the basic kit.
    /// </summary>
    [JsonPropertyName("tools")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string ToolsData
    {
        get => UnitRules.EncodeTools(this);
        set => UnitRules.DecodeTools(this, value);
    }

    /// <summary>Item id in a tool slot (null = empty).</summary>
    public string ToolIn(int slot) => slot == 0 ? Tool0 : slot == 1 ? Tool1 : slot == 2 ? Tool2 : slot == 3 ? Tool3 : null;
    /// <summary>Wear of the tool in a slot.</summary>
    public int WearIn(int slot) => slot == 0 ? Wear0 : slot == 1 ? Wear1 : slot == 2 ? Wear2 : slot == 3 ? Wear3 : 0;

    /// <summary>Puts a tool (or null) with its wear into a slot.</summary>
    public void SetTool(int slot, string item, int wear)
    {
        if (string.IsNullOrEmpty(item)) (item, wear) = (null, 0);
        if (slot == 0) (Tool0, Wear0) = (item, Math.Max(0, wear));
        else if (slot == 1) (Tool1, Wear1) = (item, Math.Max(0, wear));
        else if (slot == 2) (Tool2, Wear2) = (item, Math.Max(0, wear)); // 0.15 rake
        else if (slot == 3) (Tool3, Wear3) = (item, Math.Max(0, wear)); // 0.45 hammer
    }

    public Unit Clone() => (Unit)MemberwiseClone();

    /// <summary>Takes over every field of <paramref name="o"/> (mirrors keep their objects).</summary>
    public void CopyFrom(Unit o)
    {
        Team = o.Team;
        Kind = o.Kind;
        X = o.X;
        Z = o.Z;
        Facing = o.Facing;
        VX = o.VX;
        VZ = o.VZ;
        Order = o.Order;
        Activity = o.Activity;
        Carry = o.Carry;
        CarryCount = o.CarryCount;
        Node = o.Node;
        GatherKind = o.GatherKind;
        Target = o.Target;
        GoalX = o.GoalX;
        GoalZ = o.GoalZ;
        Delivering = o.Delivering;
        NoDropOff = o.NoDropOff;
        Auto = o.Auto;
        Resting = o.Resting;
        AnchorX = o.AnchorX;
        AnchorZ = o.AnchorZ;
        Source = o.Source;
        Want = o.Want;
        Tool0 = o.Tool0; // 0.13
        Wear0 = o.Wear0;
        Tool1 = o.Tool1;
        Wear1 = o.Wear1;
        Fetching = o.Fetching;
        Tool2 = o.Tool2; // 0.15 toolmaking
        Wear2 = o.Wear2;
        (Tool3, Wear3) = (o.Tool3, o.Wear3); // 0.45
        Making = o.Making;
        MakeStage = o.MakeStage;
        Damage = o.Damage; // 0.14
        HealthScale = o.HealthScale;
        (Hunger, FoodItem, FoodCount, FoodTrip) = (o.Hunger, o.FoodItem, o.FoodCount, o.FoodTrip); // 0.15 worker food
        Squad = o.Squad; // 0.17
        Mind = o.Mind; // 0.30
        (Porter, PorterAt, PorterOnce, Cart) = (o.Porter, o.PorterAt, o.PorterOnce, o.Cart);
        (Stance, Xp) = (o.Stance, o.Xp); // 0.30 military
        Home = o.Home; // 0.34 sleep
        (SleptAt, SleptDay, Rested) = (o.SleptAt, o.SleptDay, o.Rested); // 0.45 house bonus
        (Holding, Patrol, PatrolIndex) = (o.Holding, o.Patrol, o.PatrolIndex); // 0.34 military control
        WaitReason = o.WaitReason; // 0.36 worker status
        PortalTrip = o.PortalTrip; // 0.38 portals
        BoatTrip = o.BoatTrip; // 0.40 ships
        Clearing = o.Clearing; // 0.39 marked nodes
        Queue = o.Queue; // 0.49
    }

    /// <summary>Tool shown in the hand for the current order: "axe", "pickaxe", "hammer", "basket" or null.</summary>
    [JsonIgnore]
    public string Tool => UnitRules.ToolFor(this);

    [JsonIgnore]
    public bool IsIdle => Order == UnitOrder.Idle;
}

/// <summary>Numbers and texts of the worker rules (shared by authority, view and panel).</summary>
public static class UnitRules
{
    public const string Worker = "worker";
    /// <summary>Most items a worker carries.</summary>
    public const int CarryCapacity = 10;
    /// <summary>Walking speed (m/s; the hero walks 4.2).</summary>
    public const float Speed = 3.4f;
    /// <summary>Radius of a worker (pathfinding, separation).</summary>
    public const float Radius = 0.25f;
    /// <summary>Seconds of build work a worker adds per call (one call a second).</summary>
    public const double BuildWorkPerSecond = 1.0;
    /// <summary>Next node of the same kind is searched within this radius of the last one.</summary>
    public const double NextNodeRadius = 24;
    /// <summary>Next construction site is searched within this radius.</summary>
    public const double NextSiteRadius = 30;
    /// <summary>A worker uses a building (drop-off, site) within this distance of its footprint.</summary>
    public const double BuildingReach = 1.3;
    /// <summary>Most units in one order (0.49: more than a player can have; above it the player is told).</summary>
    public const int MaxOrderUnits = 2000;

    /// <summary>A worker of a woodcutter hut on a tree: employed (Work), but he gathers.</summary>
    public static bool Fells(Unit u) => u is { Order: UnitOrder.Work, Node: not null };

    public static string ToolFor(Unit u) => MilitaryRules.IsSoldier(u) ? MilitaryRules.Get(u.Kind).Tool : u?.Order switch // 0.30: a soldier's weapon
    {
        UnitOrder.Gather or UnitOrder.Work when u.Fetching && u.Making != null && u.MakeStage == ToolMakingRules.StageCraft => "hammer", // 0.15: making a tool
        UnitOrder.Work when u.Fetching || (Fells(u) && u.Delivering) => "basket", // 0.15: a field worker on its tool trip
        UnitOrder.Work when Fells(u) => HasTool(u, "axe") ? "axe" : null,
        UnitOrder.Gather when u.Delivering || u.Fetching => "basket",
        UnitOrder.Gather => HasTool(u, ClassOf(u.GatherKind)) ? ClassOf(u.GatherKind) : null, // 0.13: bare hands without a tool
        UnitOrder.Build => "hammer",
        UnitOrder.Haul => "basket",
        UnitOrder.Carry => "basket",
        UnitOrder.Work => FieldCareRules.ToolOf(u.Want) ?? HerdRules.ToolOf(u.Want), // 0.13 field care: watering can, hoe; 0.14 herder: basket
        UnitOrder.Attack => HasTool(u, "axe") ? "axe" : null, // 0.14: fights with its axe
        _ => null,
    };

    /// <summary>Label of a worker that waits because the store is full (0.13; counts as idle for the player).</summary>
    public const string TextWaitingFull = "wartet – Lager voll";

    /// <summary>
    /// 0.13: idle for the player: free, or resting because the store is full (Unit.Resting; the job board lets it check
    /// again after 3–8 minutes). "." (select the next idle worker) and the rules use it; a player order or a new job
    /// (a site nearby) still wakes it.
    /// </summary>
    public static bool CountsAsIdle(Unit u) => IsFree(u) || WaitsAtFullStore(u);

    /// <summary>
    /// 0.49: a worker the player can give something to do: no order and no reason to stand there. Not: who sleeps or
    /// goes home for the night, rests where he stands at night, stands by as a carrier, or waits at a full store.
    /// </summary>
    public static bool IsFree(Unit u) => u != null && !MilitaryRules.IsSoldier(u) && u.IsIdle && u.Home == 0 && u.Porter == 0
                                         && (u.Activity != UnitActivity.Rest || u.Resting) && !WaitsAtFullStore(u);

    /// <summary>0.13: has work, but the store takes nothing more (0.49: counted apart from the free ones).</summary>
    public static bool WaitsAtFullStore(Unit u) => u is { Resting: true, Home: 0 } && !MilitaryRules.IsSoldier(u)
                                                   && (u.Order != UnitOrder.Idle || u.WaitReason?.StartsWith(WaitReasons.StoreFull, StringComparison.Ordinal) == true);

    /// <summary>0.40: goes aboard ships (everything but a battering ram).</summary>
    public static bool CanSail(Unit u) => u != null && !MilitaryRules.IsSiege(u) && !FlightRules.Flies(u); // 0.45: nor the Katapult; 0.46: a drone flies over the water

    /// <summary>German job name for the panel ("Holz fällen", "Bauen", …).</summary>
    /// <summary>0.36: job text plus the reason the worker waits ("Arbeitet – Wartet auf Setzlinge"); the panel shows it.</summary>
    public static string StatusText(Unit u) => string.IsNullOrEmpty(u?.WaitReason) || MilitaryRules.IsSoldier(u) ? JobText(u) : $"{JobText(u)} – {u.WaitReason}";

    public static string JobText(Unit u) => MilitaryRules.IsSoldier(u) ? MilitaryRules.StatusText(u) : WorkerFoodRules.Label(u, OrderText(u)); // 0.15: "hungrig", "Holt Essen"; 0.30: soldiers

    static string OrderText(Unit u) => u.Home != 0 ? SleepRules.Text(u) : u.Resting ? JobRules.TextResting : u.Order switch // 0.34: asleep or on the way home
    {
        UnitOrder.Gather or UnitOrder.Work when u.Fetching => ToolMakingRules.TripText(u), // 0.13 "Holt Werkzeug"; 0.15 making
        UnitOrder.Work when FieldCareRules.TaskText(u.Want) is { } care => care + (HasTool(u, ToolMakingRules.Rake) ? "" : $" ohne {GameToolName(ToolMakingRules.Rake)} (langsam)"), // 0.13 "Feld gießen", …; 0.15 rake
        UnitOrder.Work when HerdRules.TaskText(u.Want) is { } herd => herd, // 0.14 "Schafe scheren", …
        UnitOrder.Work when u.NoDropOff && u.Delivering => "Kein Lager erreichbar",
        UnitOrder.Work when Fells(u) && u.Delivering => "Bringt Ladung zum Lager",
        UnitOrder.Work when Fells(u) => "Holz fällen" + (HasTool(u, "axe") ? "" : $" ohne {GameToolName("axe")} (langsam)"),
        UnitOrder.Work => JobRules.TextWorking,
        UnitOrder.Carry when u.PorterAt != 0 => "Träger für ein Gebäude",
        UnitOrder.Carry => JobRules.TextCarrying + (u.Cart ? " mit Handkarren" : ""), // 0.45
        UnitOrder.Idle when u.Porter != 0 => u.Cart ? "Träger mit Handkarren" : "Träger",
        UnitOrder.Move when u.PortalTrip != 0 => PortalRules.TextUnitTrip, // 0.38
        UnitOrder.Move when u.BoatTrip > 0 => ShipTexts.UnitTrip, // 0.40
        UnitOrder.Idle when u.BoatTrip < 0 => ShipTexts.Ashore, // 0.40
        UnitOrder.Move => "Unterwegs",
        UnitOrder.Gather when u.NoDropOff => "Kein Lager erreichbar",
        UnitOrder.Gather when u.Delivering => "Bringt Ladung zum Lager",
        UnitOrder.Gather => (u.Clearing ? "Räumt Markiertes: " : "") + (u.GatherKind == ResourceKind.Rock ? "Stein abbauen" : "Holz fällen")
            + (HasTool(u, ClassOf(u.GatherKind)) ? "" : $" ohne {GameToolName(ClassOf(u.GatherKind))} (langsam)"), // 0.13
        UnitOrder.Build when u.Delivering => "Bringt erst seine Ladung weg", // 0.39
        UnitOrder.Build when u.Want != null => "Holt Material für den Ausbau", // 0.39
        UnitOrder.Build => "Bauen",
        UnitOrder.Haul when u.NoDropOff => "Kein Lager erreichbar",
        UnitOrder.Haul => "Trägt Gegenstände",
        UnitOrder.Attack => "Kämpft", // 0.14
        UnitOrder.Flee when u.Want == "alarm" => "Alarm: im Dorfzentrum",
        UnitOrder.Flee => "Flieht in Sicherheit", // 0.36: to a store or house away from the danger
        _ => "Untätig",
    };

    // ---------------------------------------------------------------- 0.13 tools and carry slots

    /// <summary>The basic kit of a new worker.</summary>
    public const string DefaultAxe = "item.stone_axe";
    public const string DefaultPickaxe = "item.stone_pickaxe";
    /// <summary>0.15: the rake of the basic kit (field work).</summary>
    public const string DefaultRake = "item.stone_rake";
    /// <summary>Fixed tool slots of a worker; slot i holds a tool of class ToolSlotClass(i) (0.15: axe, pickaxe, rake; 0.45: hammer).</summary>
    public const int ToolSlots = 4;
    /// <summary>Fixed carry slots of a worker (the load, one item kind, split evenly over them).</summary>
    public const int CarrySlots = 2;
    /// <summary>Gathering speed without a fitting tool (share of the speed with a stone tool).</summary>
    public const double NoToolFactor = 0.4;
    /// <summary>A worker gathering without a tool looks at most this often (play seconds) whether the stockpile has one.</summary>
    public const double ToolCheckSeconds = 10;
    public const string TextFetching = "Holt Werkzeug";

    /// <summary>Tool class of a slot ("axe", "pickaxe").</summary>
    public static string ToolSlotClass(int slot) => slot == 0 ? "axe" : slot == 1 ? "pickaxe" : slot == 2 ? ToolMakingRules.Rake : slot == ShopToolRules.Slot ? ShopToolRules.Class : null;

    /// <summary>Slot for a tool class, or -1.</summary>
    public static int ToolSlotOf(string toolClass) => toolClass == "axe" ? 0 : toolClass == "pickaxe" ? 1 : toolClass == ToolMakingRules.Rake ? 2 : toolClass == ShopToolRules.Class ? ShopToolRules.Slot : -1;

    /// <summary>Tool class a node kind needs.</summary>
    public static string ClassOf(ResourceKind kind) => kind == ResourceKind.Rock ? "pickaxe" : "axe";

    /// <summary>German name of a tool class for texts ("Axt", "Spitzhacke").</summary>
    public static string GameToolName(string toolClass) => toolClass switch { "axe" => "Axt", "pickaxe" => "Spitzhacke", ToolMakingRules.Rake => "Harke", ShopToolRules.Class => "Hammer", _ => toolClass ?? "" };

    /// <summary>The worker holds a tool of the class (in its slot).</summary>
    public static bool HasTool(Unit u, string toolClass)
    {
        int slot = ToolSlotOf(toolClass);
        return slot >= 0 && !string.IsNullOrEmpty(u.ToolIn(slot));
    }

    /// <summary>Carry slots in use and their counts: slot i of <see cref="CarrySlots"/> for a load of <paramref name="count"/> with this capacity.</summary>
    public static int CarryInSlot(int slot, int count, int capacity)
    {
        int per = Math.Max(1, (Math.Max(capacity, count) + CarrySlots - 1) / CarrySlots);
        return Math.Clamp(count - slot * per, 0, per);
    }

    /// <summary>Carry capacity with the team's "worker.carry" research bonus.</summary>
    public static int CarryCapacityWith(double carryModifier) => Math.Max(1, CarryCapacity + (int)Math.Round(carryModifier));

    internal static string EncodeTools(Unit u)
    {
        if (u.Tool0 == DefaultAxe && u.Wear0 == 0 && u.Tool1 == DefaultPickaxe && u.Wear1 == 0 && u.Tool2 == DefaultRake && u.Wear2 == 0 && u.Tool3 == null) return null;
        return $"{u.Tool0}:{u.Wear0},{u.Tool1}:{u.Wear1},{u.Tool2}:{u.Wear2}" + (u.Tool3 == null ? "" : $",{u.Tool3}:{u.Wear3}"); // 0.15: third slot (rake); 0.45: fourth one (hammer)
    }

    internal static void DecodeTools(Unit u, string data)
    {
        if (data == null)
        {
            u.SetTool(0, DefaultAxe, 0);
            u.SetTool(1, DefaultPickaxe, 0);
            u.SetTool(2, DefaultRake, 0); // 0.15
            u.SetTool(ShopToolRules.Slot, null, 0); // 0.45
            return;
        }
        var parts = data.Split(',');
        for (int slot = 0; slot < ToolSlots; slot++)
        {
            string item = null;
            int wear = 0;
            if (slot == 2 && parts.Length < 3) item = DefaultRake; // 0.15: 0.13/0.14 data has two slots: the worker gets the basic rake
            else if (slot < parts.Length)
            {
                string p = parts[slot];
                int colon = p.LastIndexOf(':');
                item = colon >= 0 ? p[..colon] : p;
                if (colon >= 0 && !int.TryParse(p[(colon + 1)..], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out wear)) wear = 0;
            }
            u.SetTool(slot, item, wear);
        }
    }

    /// <summary>
    /// Formation spread for a move order: slot <paramref name="index"/> of <paramref name="count"/>
    /// units around the clicked point (a filled square grid, 1.1 m apart, centred).
    /// </summary>
    public static (double X, double Z) FormationOffset(int index, int count)
    {
        if (count <= 1) return (0, 0);
        int side = (int)Math.Ceiling(Math.Sqrt(count));
        int row = index / side, col = index % side;
        int rows = (count + side - 1) / side;
        const double gap = 1.1;
        return ((col - (side - 1) * 0.5) * gap, (row - (rows - 1) * 0.5) * gap);
    }
}

/// <summary>All units of the world (authority: the truth, saved in entities/units.json; client: the mirror).</summary>
public sealed class UnitStore
{
    public const string FileName = "units.json";
    const int FileVersion = 1;

    readonly Dictionary<long, Unit> _byId = new();
    long _nextId = 1;

    public event Action<Unit> Added;
    public event Action<Unit> Removed;
    public event Action<Unit> Changed;

    public IReadOnlyCollection<Unit> All => _byId.Values;
    public int Count => _byId.Count;
    /// <summary>Changes whenever a unit is added or removed (0.12: the authority caches its unit list).</summary>
    public int Version { get; private set; }
    public long NextId => _nextId;
    /// <summary>Problem of the last Load or Save (null = fine).</summary>
    public string LastError { get; private set; }

    public Unit Get(long id) => _byId.TryGetValue(id, out var u) ? u : null;

    /// <summary>Adds a new unit with the next id (authority) and raises Added.</summary>
    public Unit Add(Unit unit)
    {
        unit.Id = _nextId++;
        _byId[unit.Id] = unit;
        Version++;
        Added?.Invoke(unit);
        return unit;
    }

    /// <summary>0.40: ids up to <paramref name="highest"/> are taken (units aboard ships are kept there).</summary>
    public void ReserveIds(long highest) => _nextId = Math.Max(_nextId, highest + 1);

    /// <summary>Takes over a unit as the authority sent it (copy into the existing object, or a new copy); raises Changed or Added.</summary>
    public Unit Upsert(Unit unit)
    {
        if (unit == null || unit.Id <= 0 || !double.IsFinite(unit.X) || !double.IsFinite(unit.Z)) return null;
        _nextId = Math.Max(_nextId, unit.Id + 1);
        if (_byId.TryGetValue(unit.Id, out var existing))
        {
            existing.CopyFrom(unit);
            Changed?.Invoke(existing);
            return existing;
        }
        var copy = unit.Clone();
        _byId[copy.Id] = copy;
        Version++;
        Added?.Invoke(copy);
        return copy;
    }

    /// <summary>Raises Changed for a unit the authority changed in place.</summary>
    public void Touch(Unit unit)
    {
        if (unit != null && _byId.ContainsKey(unit.Id)) Changed?.Invoke(unit);
    }

    /// <summary>Takes over positions (no events: views read them every frame).</summary>
    public void ApplyPoses(IEnumerable<UnitPose> poses)
    {
        foreach (var p in poses ?? Enumerable.Empty<UnitPose>())
        {
            if (!_byId.TryGetValue(p.Id, out var u) || !double.IsFinite(p.X) || !double.IsFinite(p.Z)) continue;
            u.X = p.X;
            u.Z = p.Z;
            u.Facing = p.Facing;
            u.VX = float.IsFinite(p.VX) ? p.VX : 0f;
            u.VZ = float.IsFinite(p.VZ) ? p.VZ : 0f;
            u.Activity = p.Activity;
        }
    }

    public bool Remove(long id)
    {
        if (!_byId.Remove(id, out var u)) return false;
        Version++;
        Removed?.Invoke(u);
        return true;
    }

    /// <summary>Replaces everything (snapshot on join); raises Removed/Added/Changed.</summary>
    public void ReplaceAll(IEnumerable<Unit> units)
    {
        var keep = new HashSet<long>((units ?? Enumerable.Empty<Unit>()).Where(u => u != null).Select(u => u.Id));
        foreach (var id in _byId.Keys.Where(id => !keep.Contains(id)).ToList()) Remove(id);
        foreach (var u in units ?? Enumerable.Empty<Unit>()) Upsert(u);
    }

    sealed class FileDto
    {
        public int Version { get; set; }
        public long NextId { get; set; }
        public List<Unit> Units { get; set; } = new();
    }

    /// <summary>Loads entities/units.json (missing file = none), without events. Unreadable files are skipped (LastError).</summary>
    public void Load(string entitiesFolder)
    {
        _byId.Clear();
        _nextId = 1;
        LastError = null;
        Version++;
        if (string.IsNullOrEmpty(entitiesFolder)) return;
        string path = Path.Combine(entitiesFolder, FileName);
        if (!File.Exists(path)) return;
        try
        {
            var file = JsonSerializer.Deserialize<FileDto>(GameJson.StripBom(File.ReadAllText(path)), GameJson.Read)
                       ?? throw new InvalidDataException("empty document");
            if (file.Version > FileVersion || file.Version < 1)
            {
                LastError = $"{FileName}: version {file.Version} not supported, skipped";
                return;
            }
            foreach (var u in file.Units ?? new List<Unit>())
            {
                if (u == null || u.Id <= 0 || _byId.ContainsKey(u.Id) || !double.IsFinite(u.X) || !double.IsFinite(u.Z)) continue;
                u.CarryCount = Math.Clamp(u.CarryCount, 0, UnitRules.CarryCapacity * 4 * (u.Cart ? CartRules.MaxFactor : 1)); // research bonus may raise the carry limit
                if (u.CarryCount == 0) u.Carry = null;
                u.Activity = UnitActivity.Idle;
                u.VX = u.VZ = 0f;
                _byId[u.Id] = u;
                _nextId = Math.Max(_nextId, u.Id + 1);
            }
            _nextId = Math.Max(_nextId, file.NextId);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or NotSupportedException)
        {
            _byId.Clear();
            _nextId = 1;
            SaveFile.MarkUnreadable(path);
            LastError = $"{FileName}: unreadable, skipped ({e.Message})";
        }
    }

    /// <summary>
    /// 0.20 async save: entities/units.json. Deep copies are taken now (main thread); sorting, JSON and the write run on the
    /// writer thread (<see cref="SaveWriter"/>) on the copies only.
    /// </summary>
    public SaveFile CaptureSave(string entitiesFolder)
    {
        if (string.IsNullOrEmpty(entitiesFolder)) throw new ArgumentException("no entities folder given");
        var copies = new List<Unit>(_byId.Values.Count);
        foreach (var x in _byId.Values) copies.Add(x.Clone());
        long nextId = _nextId;
        int count = copies.Count;
        return new SaveFile(Path.Combine(entitiesFolder, FileName), () =>
            {
                copies.Sort((a, b) => a.Id.CompareTo(b.Id));
                var file = new FileDto { Version = FileVersion, NextId = nextId, Units = copies };
                return GameJson.Utf8(JsonSerializer.Serialize(file, GameJson.WriteIndented));
            },
            tmp =>
            {
                var back = JsonSerializer.Deserialize<FileDto>(File.ReadAllText(tmp), GameJson.Read);
                if (back == null || back.Version != FileVersion || back.NextId != nextId || (back.Units?.Count ?? 0) != count)
                    throw new InvalidDataException("validation of the written unit file failed");
            });
    }

    /// <summary>Writes entities/units.json now (temp file → validate → replace); problems go to LastError.</summary>
    public void Save(string entitiesFolder)
    {
        LastError = null;
        try
        {
            var f = CaptureSave(entitiesFolder);
            f.WriteNow();
            f.Written?.Invoke();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or NotSupportedException or ArgumentException)
        {
            LastError = $"{FileName}: not saved ({e.Message})";
        }
    }
}
