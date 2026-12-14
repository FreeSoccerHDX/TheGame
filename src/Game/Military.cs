using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

// 0.30 military (roadmap stages 51-54, "Phase 11 – Militär"). Godot-free rules shared by the authority
// (GameAuthority.Military.cs), the views, the troop window and the core tests.
//
// Soldiers are units of a player team (same UnitStore as the workers, Unit.Kind = a troop id) trained in a
// Kaserne (Krieger, Speerträger) or a Schießstand (Bogenschützen). A soldier takes a population slot (housing),
// its training costs Nahrung plus wood/stone from the team's stockpile and takes TrainSeconds; it fights
// enemies (bandits, wolves, raiders of NPC factions; units of player factions at war only with PvP on), gains
// experience per kill (ranks give small bonuses) and eats Nahrung from the stockpile as upkeep. Who may command
// a soldier is decided by the team only (every member of a faction commands its troops like the founder).

/// <summary>Numbers of one troop kind (built in; see <see cref="MilitaryRules.Kinds"/>).</summary>
public sealed class TroopDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Plural { get; init; } = "";
    /// <summary>Building type that trains it.</summary>
    public string Building { get; init; } = "";
    public float Health { get; init; } = 60f;
    /// <summary>Damage of one blow or arrow (before rank, research and target bonuses).</summary>
    public float Damage { get; init; } = 6f;
    public float AttackSeconds { get; init; } = 1.3f;
    /// <summary>Melee reach between the bodies (m).</summary>
    public float Reach { get; init; } = 0.7f;
    /// <summary>Ranged troops: shooting range in metres (0 = melee).</summary>
    public float Range { get; init; }
    /// <summary>Damage taken per hit is reduced by this (at least <see cref="MilitaryRules.MinDamage"/> stays).</summary>
    public float Armour { get; init; }
    /// <summary>Walking speed factor (1 = a worker).</summary>
    public float Speed { get; init; } = 1f;
    /// <summary>Notices enemies within this distance (stance "angriffslustig").</summary>
    public float Aggro { get; init; } = 12f;
    /// <summary>Damage factor against wolves and other beasts (spears).</summary>
    public float BeastBonus { get; init; } = 1f;
    public float TrainSeconds { get; init; } = 20f;
    /// <summary>Cost of one soldier from the team's stockpile (keys like VillageRules.Food).</summary>
    public List<BuildCost> Cost { get; init; } = new();
    /// <summary>Nahrung eaten per minute of play from the team's stockpile.</summary>
    public int Upkeep { get; init; } = 1;
    /// <summary>Weapon shown in the hand (WorkerModel: "sword", "spear", "bow").</summary>
    public string Tool { get; init; } = "sword";
    /// <summary>A short German description for the troop window.</summary>
    public string Description { get; init; } = "";
    /// <summary>0.33: tech that unlocks training this kind (null = available from the start, the Krieger).</summary>
    public string Tech { get; init; }
    /// <summary>0.33: a mounted unit (Reiter): fast, charges; spears hit it harder (<see cref="MountedBonus"/>).</summary>
    public bool Mounted { get; init; }
    /// <summary>0.33: damage factor against mounted units (spears).</summary>
    public float MountedBonus { get; init; } = 1f;
    /// <summary>0.33: damage factor of the first blow after a run of at least MilitaryRules.ChargeDistance (Reiter).</summary>
    public float ChargeBonus { get; init; } = 1f;
    /// <summary>0.33: a siege engine (Rammbock): attacks only buildings, never units; takes little from arrows, much from blades.</summary>
    public bool Siege { get; init; }
    /// <summary>0.33: damage of one blow on a building (siege engines).</summary>
    public float BuildingDamage { get; init; }

    public bool Ranged => Range > 0f;
}

/// <summary>
/// Stance of a soldier (Unit.Stance). 0.34: four stances (V cycles Angreifen → Verteidigen → Fliehen → Standhaft);
/// "Stellung halten" (G) is no stance any more but a separate flag (Unit.Holding). The value 2 is the stance
/// "Stellung halten" of saves from 0.30–0.33: it reads as Angreifen + Stellung halten (MilitaryRules.Normalize).
/// </summary>
public enum TroopStance : byte
{
    /// <summary>Angreifen (default): attacks enemies within its aggro radius and chases them a while.</summary>
    Attack = 0,
    /// <summary>Verteidigen: fights only who attacks it (and goes back to its post).</summary>
    Defend = 1,
    /// <summary>Saves 0.30–0.33 only: the old stance "Stellung halten" (= Angreifen + Unit.Holding). Never set any more.</summary>
    Hold = 2,
    /// <summary>Fliehen: runs away from whoever attacks it, never fights on its own.</summary>
    Flee = 3,
    /// <summary>Standhaft: does nothing and stays – no fighting, no running away.</summary>
    StandFast = 4,

    /// <summary>0.30–0.33 name of <see cref="Attack"/>.</summary>
    Aggressive = Attack,
    /// <summary>0.30–0.33 name of <see cref="Defend"/>.</summary>
    Defensive = Defend,
}

/// <summary>Training queue of a Kaserne or Schießstand (Building.Troops; saved, sent with the building).</summary>
public sealed class TroopQueue
{
    /// <summary>Troop ids ordered and paid, in order (the first is in training).</summary>
    public List<string> Queue { get; set; } = new();
    /// <summary>Seconds of training done on the first one.</summary>
    public double Progress { get; set; }
    /// <summary>Soldiers finished so far (counter).</summary>
    public int Trained { get; set; }
    /// <summary>"" or MilitaryRules.TextWaitingRoom while the housing limit holds the queue.</summary>
    public string Status { get; set; } = "";
    /// <summary>Rally point: new soldiers walk there (false = they stay in front of the building).</summary>
    public bool Rally { get; set; }
    public double RallyX { get; set; }
    public double RallyZ { get; set; }

    public TroopQueue Clone() => new()
    {
        Queue = new List<string>(Queue ?? new List<string>()), Progress = Progress, Trained = Trained, Status = Status,
        Rally = Rally, RallyX = RallyX, RallyZ = RallyZ,
    };
}

/// <summary>Rules, numbers and German texts of the military.</summary>
public static class MilitaryRules
{
    public const string Warrior = "troop.warrior", Spearman = "troop.spearman", Archer = "troop.archer";
    public const string Barracks = "building.barracks", ArcheryRange = "building.archery_range";
    /// <summary>0.33 (roadmap stage 54): the Reiter (Stall) and the Rammbock (Kaserne).</summary>
    public const string Cavalry = "troop.cavalry", Ram = "troop.ram", Stable = "building.stable";
    /// <summary>0.33: techs that unlock the troop kinds (each researched at the building that trains the kind).</summary>
    public const string TechSpearman = "tech.troop_spearman", TechArcher = "tech.troop_archer", TechCavalry = "tech.troop_cavalry", TechRam = "tech.troop_ram";
    /// <summary>0.33: a Reiter that ran at least this far (m) since its last blow charges (ChargeBonus).</summary>
    public const double ChargeDistance = 6;
    /// <summary>0.33: damage factors of hits on a siege engine (Rammbock): arrows and tower bolts glance off, blades and axes cut it.</summary>
    public const float SiegeRangedTaken = 0.35f, SiegeMeleeTaken = 1.5f;

    /// <summary>Most soldiers waiting in one building's queue.</summary>
    public const int MaxQueue = 10;
    /// <summary>Damage a hit on a soldier does at least (armour never makes it immune).</summary>
    public const float MinDamage = 1f;
    /// <summary>Defensive stance: fights enemies within this distance of its post.</summary>
    public const double DefensiveRadius = 8;
    /// <summary>Aggressive stance: gives up a chase this far from its post (and walks back).</summary>
    public const double AggressiveLeash = 30;
    /// <summary>An ordered attack is given up when the target is farther than this.</summary>
    public const double OrderedChaseLimit = 60;
    /// <summary>After an attack order soldiers (but Standhaft, Fliehen, held positions) clear the enemies this close to where their target ended (m).</summary>
    public const double FollowUp = 18;
    /// <summary>Seconds of play between two upkeep payments.</summary>
    public const double UpkeepSeconds = 60;
    /// <summary>Damage factor of soldiers whose team could not pay the upkeep (hungry).</summary>
    public const float HungryDamage = 0.75f;
    /// <summary>Experience per rank (index = rank): Rekrut, Soldat, Veteran, Elite.</summary>
    public static readonly int[] RankXp = { 0, 3, 8, 15 };
    public static readonly string[] RankNames = { "Rekrut", "Soldat", "Veteran", "Elite" };
    /// <summary>Damage and health bonus per rank (share).</summary>
    public const float RankBonus = 0.1f;

    /// <summary>Research modifier keys (data/techs.json): percent damage, flat armour, percent health, percent range.</summary>
    public const string KeyDamage = "troop.damage", KeyArmour = "troop.armour", KeyHealth = "troop.health", KeyRange = "troop.range";

    public const string TextNotTroopBuilding = "Hier werden keine Truppen ausgebildet";
    public const string TextWaitingRoom = "Wartet auf Wohnraum";
    public const string TextQueueFull = "Die Ausbildungs-Warteschlange ist voll";
    public const string TextNoRoom = "Kein Wohnraum mehr – baue ein Haus";
    public const string TextHungry = "Die Truppen hungern – im Lager fehlt Nahrung für den Unterhalt";
    public const string TextFed = "Die Truppen sind wieder versorgt";
    public const string TextNotYourTroops = "Diese Truppen gehören einer anderen Fraktion";
    public const string TextRallySet = "Sammelpunkt gesetzt";
    public const string TextPvpOff = "Diese Einheit ist kein Gegner";
    public const string TextNoSiegeTarget = "Der Rammbock greift nur Gebäude von Gegnern an (Krieg und PvP)";

    static readonly TroopDef[] _kinds =
    {
        new()
        {
            Id = Warrior, Name = "Krieger", Plural = "Krieger", Building = Barracks, Health = 80, Damage = 8, AttackSeconds = 1.2f, Reach = 0.7f,
            Armour = 2, Speed = 1.0f, Aggro = 12, TrainSeconds = 20, Upkeep = 1, Tool = "sword",
            Cost = new List<BuildCost> { new() { Item = VillageRules.Food, Amount = 40 }, new() { Item = "item.wood", Amount = 15 }, new() { Item = "item.stone", Amount = 10 }, new() { Item = GearRules.Sword, Amount = 1 } }, // 0.34: a sword from the Waffenschmiede
            Description = "Kämpft mit Schwert und Schild Mann gegen Mann, hält viel aus.",
        },
        new()
        {
            Id = Spearman, Name = "Speerträger", Plural = "Speerträger", Building = Barracks, Health = 70, Damage = 7, AttackSeconds = 1.3f, Reach = 2.0f, // 0.36: the long spear (was 1.5)
           
            Armour = 1, Speed = 1.0f, Aggro = 12, BeastBonus = 1.6f, MountedBonus = 2f, TrainSeconds = 22, Upkeep = 1, Tool = "spear", Tech = TechSpearman,
            Cost = new List<BuildCost> { new() { Item = VillageRules.Food, Amount = 35 }, new() { Item = "item.wood", Amount = 25 }, new() { Item = "item.stone", Amount = 5 }, new() { Item = GearRules.Spear, Amount = 1 } },
            Description = "Hält Gegner mit dem langen Speer auf Abstand, stark gegen Wölfe und Reiter.",
        },
        new()
        {
            Id = Archer, Name = "Bogenschütze", Plural = "Bogenschützen", Building = ArcheryRange, Health = 45, Damage = 6, AttackSeconds = 1.8f, Reach = 0.6f,
            Range = 16, Armour = 0, Speed = 1.05f, Aggro = 18, TrainSeconds = 20, Upkeep = 1, Tool = "bow", Tech = TechArcher,
            Cost = new List<BuildCost> { new() { Item = VillageRules.Food, Amount = 30 }, new() { Item = "item.wood", Amount = 30 }, new() { Item = GearRules.Bow, Amount = 1 } },
            Description = "Schießt Pfeile aus der Ferne wie ein Wachturm, verträgt aber wenig.",
        },
        // 0.33 (stage 54): the Reiter of the Stall and the Rammbock of the Kaserne.
        new()
        {
            Id = Cavalry, Name = "Reiter", Plural = "Reiter", Building = Stable, Health = 110, Damage = 9, AttackSeconds = 1.4f, Reach = 0.9f,
            Armour = 1, Speed = 1.75f, Aggro = 16, ChargeBonus = 2f, Mounted = true, TrainSeconds = 30, Upkeep = 2, Tool = "sword", Tech = TechCavalry,
            Cost = new List<BuildCost> { new() { Item = VillageRules.Food, Amount = 80 }, new() { Item = "item.wood", Amount = 40 }, new() { Item = "item.stone", Amount = 20 }, new() { Item = GearRules.Sword, Amount = 1 } },
            Description = "Schnell zu Pferd, der erste Hieb nach einem Anritt trifft doppelt. Schwach gegen Speerträger, frisst mehr.",
        },
        new()
        {
            Id = Ram, Name = "Rammbock", Plural = "Rammböcke", Building = Barracks, Health = 300, Damage = 0, AttackSeconds = 3f, Reach = 0.4f,
            Armour = 2, Speed = 0.55f, Aggro = 14, Siege = true, BuildingDamage = 50, TrainSeconds = 35, Upkeep = 1, Tool = "ram", Tech = TechRam,
            Cost = new List<BuildCost> { new() { Item = VillageRules.Food, Amount = 20 }, new() { Item = "item.wood", Amount = 150 }, new() { Item = "item.stone", Amount = 20 } },
            Description = "Ein überdachter Baumstamm, von Soldaten geschoben: bricht Mauern, Tore und Türme feindlicher Clans. Langsam; Pfeile prallen ab, Klingen nicht.",
        },
    };

    /// <summary>Every troop kind in window order.</summary>
    public static IReadOnlyList<TroopDef> Kinds => _kinds;

    /// <summary>The troop kind with this id, or null.</summary>
    public static TroopDef Get(string id)
    {
        if (id == null) return null;
        foreach (var k in _kinds)
            if (k.Id == id) return k;
        return null;
    }

    /// <summary>True for a soldier (a unit of a troop kind).</summary>
    public static bool IsSoldier(Unit u) => u != null && IsTroopKind(u.Kind);

    public static bool IsTroopKind(string kind) => kind != null && kind.StartsWith("troop.", StringComparison.Ordinal) && Get(kind) != null;

    /// <summary>Troop kinds a building type trains (empty = none).</summary>
    public static IEnumerable<TroopDef> TrainedAt(string buildingDef) => _kinds.Where(k => k.Building == buildingDef);

    /// <summary>True if the building type trains troops (Kaserne, Schießstand).</summary>
    public static bool TrainsTroops(BuildingDef def) => def != null && _kinds.Any(k => k.Building == def.Id);

    // ---------------------------------------------------------------- ranks

    /// <summary>Rank (0..3) for an amount of experience.</summary>
    public static int RankOf(int xp)
    {
        int r = 0;
        for (int i = 0; i < RankXp.Length; i++)
            if (xp >= RankXp[i]) r = i;
        return r;
    }

    public static string RankName(int rank) => RankNames[Math.Clamp(rank, 0, RankNames.Length - 1)];

    /// <summary>Experience a kill gives (by the kind of the fallen unit; 0.33: every bandit kind, a ram 3).</summary>
    public static int KillXp(Unit fallen) => fallen == null ? 0 : fallen.Kind == WarbandRules.BanditRam ? 3 : CombatRules.IsBanditKind(fallen.Kind) ? 2 : IsSoldier(fallen) ? 3 : 1;

    /// <summary>
    /// 0.33: "Benötigt: Forschung Speerträger (Kaserne)" while the team has not researched the kind's tech, else null.
    /// The Krieger needs nothing.
    /// </summary>
    public static string TroopLock(TroopDef def, TechTeamData t)
    {
        if (def?.Tech == null || TechDatabase.Get(def.Tech) == null || t?.Has(def.Tech) == true) return null;
        var tech = TechDatabase.Get(def.Tech);
        return $"Benötigt: Forschung {tech.Name} ({BuildingDatabase.Get(TechRules.BuildingOf(tech.Id))?.Name ?? "Kaserne"})";
    }

    /// <summary>0.33: true for a unit of a mounted kind (Reiter).</summary>
    public static bool IsMounted(Unit u) => Get(u?.Kind)?.Mounted == true;

    /// <summary>0.33: true for a siege engine (the player's Rammbock or the bandits' ram).</summary>
    public static bool IsSiege(Unit u) => u != null && (Get(u.Kind)?.Siege == true || EnemyDatabase.Get(u.Kind)?.Siege == true);

    /// <summary>Damage and health factor of a rank.</summary>
    public static float RankFactor(int rank) => 1f + RankBonus * Math.Clamp(rank, 0, RankXp.Length - 1);

    // ---------------------------------------------------------------- combat math

    /// <summary>Health multiplier stored in Unit.HealthScale: rank times the research factor (1 = none, stored as 0).</summary>
    public static float HealthScale(int xp, double researchFactor)
    {
        float s = RankFactor(RankOf(xp)) * (float)Math.Max(0.1, researchFactor);
        return Math.Abs(s - 1f) < 1e-3f ? 0f : s;
    }

    /// <summary>Full health of a soldier (its kind's health times Unit.HealthScale).</summary>
    public static float MaxHealth(Unit u)
    {
        var def = Get(u?.Kind);
        float baseHp = def?.Health ?? CombatRules.WorkerHealth;
        return Math.Max(1f, baseHp * (u != null && u.HealthScale > 0 ? u.HealthScale : 1f));
    }

    /// <summary>
    /// Damage of one blow or arrow of <paramref name="u"/> on <paramref name="target"/>: the kind's damage times the
    /// rank, the research factor ("troop.damage") and the beast bonus (spears against wolves); hungry troops hit weaker.
    /// </summary>
    public static float Blow(Unit u, Unit target, double researchFactor, bool hungry)
    {
        var def = Get(u?.Kind);
        if (def == null) return 0f;
        float dmg = def.Damage * RankFactor(RankOf(u.Xp)) * (float)Math.Max(0.1, researchFactor);
        if (target != null && target.Kind == CombatRules.Wolf) dmg *= def.BeastBonus;
        if (IsMounted(target)) dmg *= def.MountedBonus; // 0.33: spears against Reiter
        if (hungry) dmg *= HungryDamage;
        return dmg;
    }

    /// <summary>0.33: the Reiter's charge: <paramref name="blow"/> times ChargeBonus after a run of ChargeDistance since the last blow.</summary>
    public static float Charge(TroopDef def, float blow, double ranSinceLastBlow) =>
        def != null && def.ChargeBonus > 1f && ranSinceLastBlow >= ChargeDistance ? blow * def.ChargeBonus : blow;

    /// <summary>
    /// 0.33: damage a siege engine takes from a hit (<paramref name="ranged"/>: arrows and tower bolts glance off, blades
    /// cut it); other units take the hit unchanged.
    /// </summary>
    public static float SiegeTaken(Unit target, float amount, bool ranged) =>
        IsSiege(target) ? amount * (ranged ? SiegeRangedTaken : SiegeMeleeTaken) : amount;

    /// <summary>Armour of a soldier: its kind's plus the research bonus ("troop.armour", flat) plus 1 at Elite.</summary>
    public static float ArmourOf(Unit u, double researchArmour)
    {
        var def = Get(u?.Kind);
        if (def == null) return 0f;
        return Math.Max(0f, def.Armour + (float)researchArmour + (RankOf(u.Xp) >= RankXp.Length - 1 ? 1f : 0f));
    }

    /// <summary>Damage a soldier takes from a hit of <paramref name="amount"/> with this armour.</summary>
    public static float DamageTaken(float amount, float armour) => amount <= 0 ? 0f : Math.Max(Math.Min(amount, MinDamage), amount - Math.Max(0f, armour));

    /// <summary>Range or reach of an attack of <paramref name="u"/> on a target with body radius <paramref name="targetRadius"/>.</summary>
    public static double AttackReach(TroopDef def, double targetRadius, double rangeFactor = 1)
    {
        if (def == null) return 0;
        return def.Ranged ? def.Range * Math.Max(0.1, rangeFactor) : def.Reach + UnitRules.Radius + targetRadius;
    }

    /// <summary>
    /// Radius in which a soldier notices enemies on its own (by stance; holding: only what it can reach). 0.34: Verteidigen,
    /// Fliehen and Standhaft notice nobody on their own (0) – Verteidigen only turns on its attacker.
    /// </summary>
    public static double NoticeRadius(TroopDef def, TroopStance stance, double rangeFactor = 1, bool holding = false)
    {
        if (def == null) return 0;
        double reach = def.Ranged ? def.Range * rangeFactor : def.Reach + 1.0;
        if (stance == TroopStance.Hold) (stance, holding) = (TroopStance.Attack, true); // a save from 0.30–0.33
        if (stance != TroopStance.Attack) return 0;
        return holding ? reach : Math.Max(reach, def.Aggro);
    }

    /// <summary>How far an attacker may be from the post before a Verteidigen soldier lets it go (holding: what it reaches).</summary>
    public static double DefendRadius(TroopDef def, double rangeFactor = 1, bool holding = false)
    {
        if (def == null) return 0;
        double reach = def.Ranged ? def.Range * rangeFactor : def.Reach + 1.0;
        return holding ? reach : Math.Max(reach, DefensiveRadius);
    }

    /// <summary>How far from its post a soldier may chase (by stance; holding: not at all).</summary>
    public static double Leash(TroopStance stance, bool holding = false) =>
        holding || stance == TroopStance.Hold ? 0.5 : stance == TroopStance.Defend ? DefensiveRadius + 2 : AggressiveLeash;

    // ---------------------------------------------------------------- 0.34 stances, hold, patrol, towers

    /// <summary>0.34: the order V cycles through and the stance buttons of the unit panel show.</summary>
    public static readonly TroopStance[] Stances = { TroopStance.Attack, TroopStance.Defend, TroopStance.Flee, TroopStance.StandFast };

    /// <summary>0.34: how far a fleeing soldier runs from its attacker (m).</summary>
    public const double FleeDistance = 14;
    /// <summary>0.34: seconds a fleeing soldier runs at most before it stops (and looks again).</summary>
    public const double FleeSeconds = 6;
    /// <summary>0.34: most points of one patrol route.</summary>
    public const int MaxPatrolPoints = 12;
    /// <summary>0.34: patrol points closer than this to the previous one are dropped (m).</summary>
    public const double MinPatrolSpacing = 1.5;
    /// <summary>0.34: a patrol point may be at most this far from the soldier (m).</summary>
    public const double MaxPatrolReach = 400;
    /// <summary>0.34: idle archers this close (m) come when a tower calls for its crew.</summary>
    public const double GarrisonCallRange = 80;

    public const string TextArchersOnly = "Nur Bogenschützen können einen Turm besetzen";
    public const string TextTowerFull = "Der Turm ist schon voll besetzt";
    public const string TextNoArcherNear = "Kein freier Bogenschütze in der Nähe – bilde welche am Schießstand aus";

    /// <summary>0.34: the stance of a soldier (the old stance 2 "Stellung halten" of a save reads as Angreifen; unknown values too).</summary>
    public static TroopStance StanceOf(Unit u) => StanceOf(u?.Stance ?? 0);

    public static TroopStance StanceOf(byte value) => value switch
    {
        (byte)TroopStance.Defend => TroopStance.Defend,
        (byte)TroopStance.Flee => TroopStance.Flee,
        (byte)TroopStance.StandFast => TroopStance.StandFast,
        _ => TroopStance.Attack,
    };

    /// <summary>0.34: true while the soldier holds its position ("Stellung halten", G; also the old stance 2 of a save).</summary>
    public static bool Holds(Unit u) => u != null && (u.Holding || u.Stance == (byte)TroopStance.Hold);

    /// <summary>0.34: turns the old stance 2 of a 0.30–0.33 save into Angreifen + Stellung halten; true = changed.</summary>
    public static bool Normalize(Unit u)
    {
        if (u == null || u.Stance == 0) return false;
        var s = StanceOf(u.Stance);
        if (u.Stance == (byte)s) return false;
        if (u.Stance == (byte)TroopStance.Hold) u.Holding = true;
        u.Stance = (byte)s;
        return true;
    }

    /// <summary>0.34: the stance after <paramref name="s"/> (V).</summary>
    public static TroopStance NextStance(TroopStance s)
    {
        int i = Array.IndexOf(Stances, StanceOf((byte)s));
        return Stances[(Math.Max(0, i) + 1) % Stances.Length];
    }

    /// <summary>0.34: true for a stance value a command may set (0, 1, 3, 4; the old 2 is mapped by the authority).</summary>
    public static bool IsStanceValue(int value) => value is 0 or 1 or 3 or 4;

    /// <summary>0.34: the stance name of the buttons ("Angreifen").</summary>
    public static string StanceName(TroopStance s) => StanceOf((byte)s) switch
    {
        TroopStance.Defend => "Verteidigen",
        TroopStance.Flee => "Fliehen",
        TroopStance.StandFast => "Standhaft",
        _ => "Angreifen",
    };

    /// <summary>0.34: the tooltip of a stance button (several lines).</summary>
    public static string StanceTip(TroopStance s) => StanceOf((byte)s) switch
    {
        TroopStance.Defend => "Verteidigen\nGreift nur an, wer ihn selbst angreift,\nund kehrt danach auf seinen Posten zurück.\nTaste V wechselt die Haltung.",
        TroopStance.Flee => "Fliehen\nKämpft nie: Wird er angegriffen, läuft er ein Stück weg\nund bleibt dort stehen (auf Patrouille läuft er danach weiter).\nGut für Späher und verletzte Truppen.\nTaste V wechselt die Haltung.",
        TroopStance.StandFast => "Standhaft\nTut nichts und bleibt, wo er ist –\nkein Angriff, kein Weglaufen, auch nicht unter Beschuss.\nTaste V wechselt die Haltung.",
        _ => "Angreifen (Standard)\nGreift Gegner in seiner Nähe von selbst an\nund verfolgt sie ein Stück.\nTaste V wechselt die Haltung.",
    };

    public const string HoldTip = "Stellung halten (Taste G)\nDer Soldat verlässt seinen Platz nicht mehr:\nEr kämpft nur mit dem, was er von dort erreicht\n(Bogenschützen schießen so weit wie immer).\nNochmal G oder ein Klick hebt es auf.";
    /// <summary>0.34: "2 Bogenschützen oben" above a garrisoned tower (null for none).</summary>
    public static string TowerInsideText(int n) => n <= 0 ? null : n == 1 ? "1 Bogenschütze oben" : $"{n} Bogenschützen oben";
    public const string PatrolTip ="Patrouille (Taste T)\nDanach mit Linksklick die Wegpunkte setzen,\nRechtsklick oder Enter beendet die Eingabe.\nDie Soldaten laufen die Punkte im Kreis ab\nund kämpfen nach ihrer Haltung. Esc bricht ab.";

    /// <summary>0.34: may this unit garrison a tower (only Bogenschützen – workers have no bow)?</summary>
    public static bool CanGarrison(Unit u) => u != null && Get(u.Kind) is { Ranged: true, Siege: false, Mounted: false };

    /// <summary>0.34: the patrol route of a soldier as points (null = none; a route of a 0.30–0.33 save: start and goal).</summary>
    public static List<(double X, double Z)> PatrolRoute(Unit u)
    {
        if (u == null || u.Order != UnitOrder.Patrol) return null;
        var list = new List<(double, double)>();
        if (u.Patrol is { Length: >= 2 } p)
        {
            for (int i = 0; i + 1 < p.Length; i += 2) list.Add((p[i], p[i + 1]));
            return list;
        }
        list.Add((u.AnchorX, u.AnchorZ));
        list.Add((u.GoalX, u.GoalZ));
        return list;
    }

    /// <summary>
    /// 0.34: cleans the points of a patrol command (finite, at most <see cref="MaxPatrolPoints"/>, none closer than
    /// <see cref="MinPatrolSpacing"/> to the one before) as a flat x,z array; null when fewer than one point is left.
    /// </summary>
    public static double[] CleanPatrol(IReadOnlyList<double> flat)
    {
        if (flat == null || flat.Count < 2) return null;
        var outList = new List<double>();
        for (int i = 0; i + 1 < flat.Count && outList.Count < MaxPatrolPoints * 2; i += 2)
        {
            double x = flat[i], z = flat[i + 1];
            if (!double.IsFinite(x) || !double.IsFinite(z)) continue;
            int n = outList.Count;
            if (n >= 2 && Math.Abs(outList[n - 2] - x) < MinPatrolSpacing && Math.Abs(outList[n - 1] - z) < MinPatrolSpacing) continue;
            outList.Add(x);
            outList.Add(z);
        }
        return outList.Count >= 2 ? outList.ToArray() : null;
    }

    /// <summary>Upkeep of soldiers per payment (Nahrung).</summary>
    public static int Upkeep(IEnumerable<Unit> soldiers) => (soldiers ?? Enumerable.Empty<Unit>()).Sum(u => Get(u.Kind)?.Upkeep ?? 0);

    // ---------------------------------------------------------------- training

    /// <summary>Soldiers waiting in the queues of a team's buildings.</summary>
    public static int Queued(IEnumerable<Building> buildings, int team) =>
        (buildings ?? Enumerable.Empty<Building>()).Where(b => VillageRules.TeamOf(b) == team).Sum(b => b.Troops?.Queue?.Count ?? 0);

    /// <summary>
    /// Null if one more soldier of <paramref name="def"/> may be queued at a building with <paramref name="queued"/> in its queue,
    /// else the German reason: queue full, no room (population + all queues reach the housing limit), stock short.
    /// </summary>
    public static string TrainProblem(TroopDef def, int queued, int population, int allQueued, int capacity, Func<string, int> stock) =>
        TrainProblem(def, queued, population, allQueued, capacity, new PaySource(stock, null));

    /// <summary>0.39: the same with the stockpile and the player's backpack (null = free, rule tests without a village).</summary>
    public static string TrainProblem(TroopDef def, int queued, int population, int allQueued, int capacity, PaySource from)
    {
        if (def == null) return TextNotTroopBuilding;
        if (queued >= MaxQueue) return TextQueueFull;
        if (population + allQueued >= capacity) return TextNoRoom;
        return from == null ? null : PayRules.Missing(def.Cost, from);
    }

    // ---------------------------------------------------------------- texts

    /// <summary>0.34: the stance name ("Angreifen"); the old stance 2 of a save reads "Angreifen" (it holds, see <see cref="Holds"/>).</summary>
    public static string StanceText(TroopStance s) => StanceName(s);

    /// <summary>0.34: "Angreifen" or "Angreifen, hält Stellung" for a soldier.</summary>
    public static string StanceText(Unit u) => StanceName(StanceOf(u)) + (Holds(u) ? ", hält Stellung" : "");

    /// <summary>Status of a soldier for the unit panel ("Krieger (Veteran) – greift an").</summary>
    public static string StatusText(Unit u)
    {
        var def = Get(u?.Kind);
        if (def == null) return "";
        string what = u.Order switch
        {
            UnitOrder.Build => "greift ein Gebäude an", // 0.33: the Rammbock
            UnitOrder.Attack => "greift an",
            UnitOrder.Work => u.Activity == UnitActivity.Inside ? "besetzt einen Turm" : "geht in einen Turm", // 0.34
            UnitOrder.Patrol => u.Activity == UnitActivity.Work ? "kämpft auf Patrouille" : "patrouilliert",
            UnitOrder.Flee => "flieht", // 0.34
            UnitOrder.Move when u.PortalTrip != 0 => "geht durchs Portal", // 0.38
            UnitOrder.Move when u.BoatTrip > 0 => "geht an Bord", // 0.40
            _ when u.Activity == UnitActivity.Work => "kämpft",
            _ when Holds(u) => "hält Stellung",
            _ when StanceOf(u) == TroopStance.StandFast => "steht standhaft",
            _ => "bewacht",
        };
        return $"{def.Name} – {what}";
    }

    /// <summary>"Krieger · Veteran (9 EP)" for the panel.</summary>
    public static string RankText(Unit u) => $"{RankName(RankOf(u?.Xp ?? 0))} ({u?.Xp ?? 0} EP)";

    /// <summary>"40 Nahrung, 15 Holz, 10 Stein".</summary>
    public static string CostText(TroopDef def) => VillageRules.CostText(def?.Cost);

    /// <summary>One line of numbers for the troop window ("80 Leben · 8 Schaden · Rüstung 2 · Reichweite 16 m").</summary>
    public static string StatsText(TroopDef def)
    {
        if (def == null) return "";
        string s = def.Siege
            ? $"{def.Health:0} Leben · {def.BuildingDamage:0} Schaden an Gebäuden alle {def.AttackSeconds:0.0} s · Rüstung {def.Armour:0}"
            : $"{def.Health:0} Leben · {def.Damage:0} Schaden alle {def.AttackSeconds:0.0} s · Rüstung {def.Armour:0}";
        if (def.Ranged) s += $" · Reichweite {def.Range:0} m";
        else if (!def.Siege) s += $" · Angriffsreichweite {def.Reach:0.0#} m"; // 0.36: Speerträger reach farther
        if (def.BeastBonus > 1f) s += $" · +{(def.BeastBonus - 1f) * 100:0} % gegen Wölfe";
        if (def.MountedBonus > 1f) s += $" · +{(def.MountedBonus - 1f) * 100:0} % gegen Reiter"; // 0.33
        if (def.ChargeBonus > 1f) s += $" · Anritt ×{def.ChargeBonus:0}";
        if (def.Speed > 1.3f || def.Speed < 0.8f) s += $" · Tempo ×{def.Speed:0.0#}";
        return s.Replace('.', ',');
    }
}
