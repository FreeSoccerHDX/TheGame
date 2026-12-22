using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.30 military (roadmap stages 51-54; rules and numbers in src/Game/Military.cs).
//
// Training: TrainTroopsCommand at a finished Kaserne or Schießstand in reach of the hero queues soldiers; each is paid at
// once from the team's stockpile (Nahrung, wood, stone) and needs a free population slot (houses): population (workers
// and soldiers) plus every queue may not exceed the housing limit. The building trains the first of its queue
// (Building.Troops, saved and sent with the building like the town centre's queue); a finished soldier appears in front
// of it and walks to the rally point if one is set (TroopCommand "rally"). Cancelling refunds.
//
// Soldiers are units of the team (UnitStore, Unit.Kind = troop id) and run their own state machine (TroopStep, called by
// StepUnit): Idle = guard the post (AnchorX/Z) and fight enemies by stance (aggressive: notice within the kind's aggro
// radius and chase up to MilitaryRules.AggressiveLeash from the post; defensive: only near the post; hold: never move),
// Move (UnitOrderCommand; enemies are ignored on the way, the arrival point becomes the post), Attack (UnitOrderCommand
// on an enemy: chase it until it falls), Patrol (between two points, fighting what it meets). Enemies are hostile units
// (wolves, bandits, raiders of NPC factions, cave monsters) and - only with PvP on and war between the factions - units
// of other player factions. Enemies notice soldiers like workers (WorkersNear) and fight back. Archers shoot like a
// watchtower (TroopArrowEvent for the arrow to the players near; 0.33: arrow and damage when the bow is drawn, GameAuthority.Blows.cs). Far from every player (coarse
// simulation) soldiers only walk, they do not fight (like workers and enemies there).
//
// Combat math (MilitaryRules): damage = kind × rank × research ("troop.damage") × beast bonus (spears vs wolves) × 0.75
// when hungry; armour (kind + "troop.armour" + 1 at Elite) reduces every hit to at least 1; health = kind × rank ×
// research ("troop.health") as Unit.HealthScale (refreshed every 2 s). A kill gives experience (Unit.Xp; bandit 2, wolf 1,
// soldier 3); ranks Rekrut/Soldat/Veteran/Elite at 0/3/8/15 add 10 % damage and health each.
//
// Upkeep: every MilitaryRules.UpkeepSeconds each team pays one Nahrung per soldier from its stockpile; if it cannot, its
// troops are hungry (weaker blows) until the next full payment.
//
// Control: who may command a soldier or a troop building is decided by the team only (unit/building team == the
// player's team): every member of a faction commands its troops like the founder; other teams are refused with a notice.
// Unit state goes to the players through the unit watchers (interest areas), the queues with the building upserts.
public sealed partial class GameAuthority
{
    /// <summary>A soldier was trained: building, soldier (tests, logs).</summary>
    public event Action<Building, Unit> TroopTrained;
    /// <summary>An archer shot: archer, target (tests).</summary>
    public event Action<Unit, Unit> TroopShot;
    /// <summary>A military rule did something or refused a command (text for the logs and tests).</summary>
    public event Action<string> MilitaryChanged;
    /// <summary>Soldiers eat Nahrung from the stockpile (off in some tests).</summary>
    public bool TroopUpkeep { get; set; } = true;

    sealed class TroopState
    {
        public long Target;
        public double Cooldown;
        public double Scan;
        /// <summary>Patrol: where the soldier met its current enemy (the leash counts from there).</summary>
        public double PostX, PostZ;
        public bool HasPost;
        /// <summary>0.33: where the Reiter dealt its last blow (a run of MilitaryRules.ChargeDistance from there charges).</summary>
        public double BlowX, BlowZ;
        public bool HasBlow;
        /// <summary>0.34: a fleeing soldier (stance Fliehen): seconds of running left.</summary>
        public bool Fleeing;
        public double FleeLeft;
        /// <summary>0.45: a Katapult drives to this spot to throw at SpotFor; how many spots it tried.</summary>
        public double SpotX, SpotZ;
        public long SpotFor;
        public int SpotTry;
        public bool HasSpot;
        /// <summary>0.34: patrol points in a row it could not reach (all of them: it stops).</summary>
        public int PatrolFails;
    }

    readonly Dictionary<long, TroopState> _troops = new();
    readonly HashSet<long> _troopBuildings = new();
    BuildingStore _troopBuildingsFor;
    readonly List<Unit> _soldiers = new();
    UnitStore _soldiersFor;
    int _soldiersVersion = -1;
    readonly Dictionary<int, bool> _troopHungry = new();
    readonly Dictionary<(int, int), List<Unit>> _troopTargets = new();
    double _militaryClock, _upkeepTimer, _troopRefresh, _troopTargetsTime = double.NegativeInfinity;
    const double TroopCell = 16;

    TroopState TroopOf(Unit u)
    {
        if (!_troops.TryGetValue(u.Id, out var s)) _troops[u.Id] = s = new TroopState { Scan = (u.Id % 8) * 0.05 };
        return s;
    }

    /// <summary>Living soldiers (cached per store version).</summary>
    public IReadOnlyList<Unit> Soldiers
    {
        get
        {
            RefreshSoldiers();
            return _soldiers;
        }
    }

    /// <summary>True while the team's troops are hungry (the last upkeep could not be paid).</summary>
    public bool TroopsHungry(int team) => _troopHungry.GetValueOrDefault(team);

    void RefreshSoldiers()
    {
        if (ReferenceEquals(_soldiersFor, Units) && _soldiersVersion == Units.Version) return;
        _soldiersFor = Units;
        _soldiersVersion = Units.Version;
        _soldiers.Clear();
        foreach (var u in Units.All)
            if (MilitaryRules.IsSoldier(u)) _soldiers.Add(u);
        if (_troops.Count > _soldiers.Count)
            foreach (long id in _troops.Keys.Where(id => Units.Get(id) == null).ToList()) _troops.Remove(id);
    }

    // ---------------------------------------------------------------- commands

    bool HandleMilitary(int netId, Player p, GameCommand command)
    {
        switch (command)
        {
            case TrainTroopsCommand c:
                TrainTroops(netId, p, c);
                return true;
            case TroopCommand c:
                CommandTroops(netId, c);
                return true;
            case DebugTroopsCommand d:
                if (AllowDebugCommands) DebugTroops(netId, d);
                return true;
            default:
                return false;
        }
    }

    // Permission checks (one place each; on merge: TeamRules.CanControl(actor, owner) with ClanRight.Use / ClanRight.Manage).
    // The team decides, never "the player who trained it".

    /// <summary>May a player of <paramref name="actorTeam"/> command soldiers of <paramref name="unitTeam"/> (move, stance, hold, patrol)?</summary>
    static bool MayCommandTroops(int actorTeam, int unitTeam) => TeamRules.CanControl(actorTeam, unitTeam); // 0.30: clan members command like the leader

    void MilitaryRefuse(int netId, string text, string log)
    {
        Sink?.Send(netId, new NoticeEvent(text, true));
        MilitaryChanged?.Invoke($"#{netId} refused {log}: {text}");
    }

    void TrainTroops(int netId, Player p, TrainTroopsCommand c)
    {
        if (c == null || c.Count == 0) return;
        var b = VillageBuildingInReach(netId, p, c.BuildingId, out var bdef);
        if (b == null) return;
        if (!MilitaryRules.TrainsTroops(bdef))
        {
            MilitaryRefuse(netId, MilitaryRules.TextNotTroopBuilding, $"train at #{b.Id}");
            return;
        }
        int team = VillageRules.TeamOf(b);
        if (!CanControl(netId, team, ClanRight.Manage)) // 0.30: clan right "Manage" (all members unless the leader restricts it)
        {
            MilitaryRefuse(netId, DiplomacyRules.TextNotYours, $"train at #{b.Id} of team {team}");
            return;
        }
        var q = b.Troops ??= new TroopQueue();
        q.Queue ??= new List<string>();
        var keys = new HashSet<string>();
        if (c.Count < 0)
        {
            int removed = 0;
            for (int i = q.Queue.Count - 1; i >= 0 && removed < -c.Count; i--)
            {
                if (c.Kind != null && q.Queue[i] != c.Kind) continue;
                var def = MilitaryRules.Get(q.Queue[i]);
                if (i == 0) q.Progress = 0;
                q.Queue.RemoveAt(i);
                removed++;
                RefundCost(b, team, def?.Cost, 1, keys); // never above the capacity; 0.39: the rest as a pile
            }
            if (removed == 0) return;
            if (q.Queue.Count == 0) (q.Progress, q.Status) = (0, "");
            if (keys.Count > 0) SyncVillage(team, keys.ToArray());
            BroadcastBuilding(b, netId);
            MilitaryChanged?.Invoke($"#{netId} cancelled {removed} at #{b.Id} queue={q.Queue.Count}");
            return;
        }
        var kind = MilitaryRules.Get(c.Kind);
        if (kind == null || kind.Building != b.Def)
        {
            MilitaryRefuse(netId, MilitaryRules.TextNotTroopBuilding, $"train {c.Kind} at #{b.Id}");
            return;
        }
        if (MilitaryRules.TroopLock(kind, Tech?.Of(team)) is { } locked) // 0.33: the kind needs its research
        {
            MilitaryRefuse(netId, locked, $"train {kind.Id} at #{b.Id} (locked)");
            return;
        }
        int added = 0;
        string problem = null;
        for (int i = 0; i < Math.Min(c.Count, MilitaryRules.MaxQueue); i++)
        {
            problem = MilitaryRules.TrainProblem(kind, q.Queue.Count, WorkerCount(team),
                VillageRules.Queued(Buildings.All, team) + MilitaryRules.Queued(Buildings.All, team),
                PopulationCap(team), Village == null ? null : PayFrom(team, p)); // 0.39: stockpile, then backpack
            if (problem != null || !TryPay(netId, p, team, kind.Cost, out _, out problem)) break;
            q.Queue.Add(kind.Id);
            added++;
        }
        if (added == 0)
        {
            MilitaryRefuse(netId, problem ?? MilitaryRules.TextQueueFull, $"train {kind.Id} at #{b.Id}");
            return;
        }
        if (problem != null) Sink?.Send(netId, new NoticeEvent(problem, true)); // only part of the order fits
        _troopBuildings.Add(b.Id);
        BroadcastBuilding(b, netId);
        MilitaryChanged?.Invoke($"#{netId} team {team} queued {added} {kind.Id} at #{b.Id} queue={q.Queue.Count}");
    }

    /// <summary>Applies a TroopCommand; returns the number of soldiers that took it (0 = refused or nothing).</summary>
    public int CommandTroops(int netId, TroopCommand c)
    {
        if (c == null || string.IsNullOrEmpty(c.Op)) return 0;
        int team = TeamOf(netId);
        if (c.Op == "rally")
        {
            var b = Buildings?.Get(c.Target);
            if (b == null || !MilitaryRules.TrainsTroops(BuildingDatabase.Get(b.Def)) || !double.IsFinite(c.X) || !double.IsFinite(c.Z)) return 0;
            if (!CanControl(netId, VillageRules.TeamOf(b), ClanRight.Manage))
            {
                MilitaryRefuse(netId, DiplomacyRules.TextNotYours, $"rally at #{b.Id} of team {VillageRules.TeamOf(b)}");
                return 0;
            }
            var q = b.Troops ??= new TroopQueue();
            (q.Rally, q.RallyX, q.RallyZ) = (true, c.X, c.Z);
            BroadcastBuilding(b, netId);
            Sink?.Send(netId, new NoticeEvent(MilitaryRules.TextRallySet, false));
            MilitaryChanged?.Invoke($"#{netId} team {team} rally #{b.Id} at ({c.X:0.0}, {c.Z:0.0})");
            return 1;
        }
        if (c.Op == "garrison") return GarrisonCommand(netId, c); // 0.34: archers into a tower (GameAuthority.TroopControl.cs)
        if (c.Op == HeroAttackRules.Op) return HeroAttackCommand(netId, c); // 0.44: against a foreign hero (GameAuthority.HeroAttack44.cs)
        if (c.Units == null || c.Units.Count == 0 || c.Units.Count > UnitRules.MaxOrderUnits) return 0;
        var all = c.Units.Distinct().Select(Units.Get).Where(MilitaryRules.IsSoldier).ToList();
        var units = all.Where(u => MayCommandTroops(team, u.Team)).ToList();
        if (units.Count == 0)
        {
            if (all.Count > 0) MilitaryRefuse(netId, MilitaryRules.TextNotYourTroops, $"{c.Op} for {all.Count} soldiers of team {all[0].Team}");
            return 0;
        }
        if (c.Op != "stance") LeaderFree(units); // 0.45
        switch (c.Op)
        {
            case "stance":
            {
                int v = c.Value;
                if (!MilitaryRules.IsStanceValue(v)) return 0;
                foreach (var u in units)
                {
                    u.Stance = (byte)v;
                    if (v is (int)TroopStance.Flee or (int)TroopStance.StandFast) TroopOf(u).Target = 0; // no more fighting on its own
                    _unitsDirty.Add(u.Id);
                }
                break;
            }
            case "hold":
                // 0.34: a flag apart from the stance (Value 1 lets go).
                foreach (var u in units)
                {
                    if (c.Value == 1)
                    {
                        u.Holding = false;
                        _unitsDirty.Add(u.Id);
                        continue;
                    }
                    u.Holding = true;
                    if (u.Order != UnitOrder.Work) TroopIdle(u); // a soldier in a tower stays there
                    else _unitsDirty.Add(u.Id);
                }
                break;
            case "stop":
                foreach (var u in units) TroopIdle(u);
                break;
            case "patrol":
            {
                // 0.34: a loop through several points (Points); one point or (X, Z): between where it stands and there.
                var route = MilitaryRules.CleanPatrol(c.Points ?? (double.IsFinite(c.X) && double.IsFinite(c.Z) ? new List<double> { c.X, c.Z } : null));
                if (route == null) return 0;
                bool withStart = route.Length == 2;
                var taken = new List<Unit>();
                for (int i = 0; i < units.Count; i++)
                {
                    var u = units[i];
                    var (ox, oz) = UnitRules.FormationOffset(i, units.Count);
                    var pts = new List<double>();
                    if (withStart) pts.AddRange(new[] { u.X, u.Z });
                    for (int k = 0; k + 1 < route.Length; k += 2) pts.AddRange(new[] { route[k] + ox, route[k + 1] + oz });
                    bool tooFar = false;
                    for (int k = 0; k + 1 < pts.Count; k += 2) tooFar |= Dist(pts[k], pts[k + 1], u.X, u.Z) > MilitaryRules.MaxPatrolReach;
                    if (tooFar) continue;
                    Reset(u, UnitOrder.Patrol);
                    (u.AnchorX, u.AnchorZ) = (u.X, u.Z);
                    (u.GoalX, u.GoalZ) = (pts[withStart ? 2 : 0], pts[withStart ? 3 : 1]);
                    u.Patrol = pts.ToArray();
                    u.PatrolIndex = withStart ? 1 : 0;
                    u.Holding = false; // a patrol walks
                    var st = TroopOf(u);
                    (st.Target, st.PatrolFails) = (0, 0);
                    taken.Add(u);
                }
                if (taken.Count == 0) return 0; // every point out of reach
                units = taken;
                break;
            }
            default:
                return 0;
        }
        FlushUnits();
        MilitaryChanged?.Invoke($"#{netId} team {team} {c.Op} {units.Count} soldiers{(all.Count > units.Count ? $" ({all.Count - units.Count} of other teams ignored)" : "")}");
        return units.Count;
    }

    /// <summary>Soldiers given a gather, build or haul order (mixed with workers) just walk to the spot.</summary>
    List<Unit> TroopsWalkInstead(List<Unit> units, UnitOrderCommand c, int netId = 0)
    {
        if (!units.Any(MilitaryRules.IsSoldier)) return units;
        var troops = units.Where(MilitaryRules.IsSoldier).ToList();
        if (c.Order == UnitOrder.Build && ConquestRules.IsSiegeTarget(c.Target)) troops = troops.Except(OrderConquest(troops, c.Target, netId)).ToList(); // 0.34: camps and settlements (GameAuthority.Conquest.cs)
        else if (c.Order == UnitOrder.Build && OrderSiege(troops, c.Target, netId) is { Count: > 0 } sieging) troops = troops.Except(sieging).ToList(); // 0.33: rams attack the building (GameAuthority.Warbands.cs)
        if (c.Order == UnitOrder.Build && GarrisonOrdered(troops, c.Target, netId) is { Count: > 0 } inTower) troops = troops.Except(inTower).ToList(); // 0.34: archers climb into an own tower (GameAuthority.TroopControl.cs)
        if (troops.Count == units.Count && ForWorkers(c)) OrderNote(netId, c.X, c.Z, OrderReasons.OnlyWorkers);
        if (double.IsFinite(c.X) && double.IsFinite(c.Z))
            for (int i = 0; i < troops.Count; i++)
            {
                var (ox, oz) = UnitRules.FormationOffset(i, troops.Count);
                Reset(troops[i], UnitOrder.Move);
                (troops[i].GoalX, troops[i].GoalZ) = (c.X + ox * 1.2, c.Z + 2 + oz * 1.2);
            }
        return units.Where(u => !MilitaryRules.IsSoldier(u)).ToList();
    }

    /// <summary>The order is work at a node, a bag or an own site or workplace (not a tower: archers have their own answer).</summary>
    bool ForWorkers(UnitOrderCommand c)
    {
        if (c.Order != UnitOrder.Build) return true;
        var b = Buildings.Get(c.Target);
        var def = BuildingDatabase.Get(b?.Def);
        return def != null && !DefenseRules.IsTower(def) && (b.Construction != null || def.WorkerSlots > 0);
    }

    void DebugTroops(int netId, DebugTroopsCommand d)
    {
        int team = TeamOf(netId);
        switch (d.Op)
        {
            case "spawn":
            {
                if (!double.IsFinite(d.X) || !double.IsFinite(d.Z) || MilitaryRules.Get(d.Kind) == null) return;
                int n = Math.Clamp(d.Count, 1, 20);
                for (int i = 0; i < n; i++)
                {
                    var (ox, oz) = UnitRules.FormationOffset(i, n);
                    SpawnSoldier(team, d.Kind, d.X + ox * 1.3, d.Z + oz * 1.3);
                }
                SyncPopulation(team, force: false);
                break;
            }
            case "advance":
                if (Buildings?.Get(d.Building)?.Troops is { } q && q.Queue.Count > 0 && double.IsFinite(d.Value)) q.Progress += Math.Max(0, d.Value);
                break;
            case "upkeep":
                PayUpkeep();
                break;
            case "requirepower": // 0.46 tests: the type Kind needs Value kW (0 = none again) and may be placed with "building"
                if (double.IsFinite(d.Value)) PowerNeedRules.SetForTest(d.Kind, (float)d.Value);
                break;
            case "building": // a finished troop building or (0.37) Kriegsakademie (Kind = its def id) at (X, Z) for the sender's team
            {
                var bdef = BuildingDatabase.Get(d.Kind);
                if (!(MilitaryRules.TrainsTroops(bdef) || PowerNeedRules.Requires(bdef) || bdef?.Id == WarAcademyRules.WarAcademy || bdef?.Id is WeaponRules.Smith or ForestryRules.WoodcutterHut or ToolMakingRules.Toolmaker or CraftRules45.Brickworks or CraftRules45.Weaving or IndustryRules46.Mechanics or IndustryRules46.BlastFurnace or IndustryRules46.Factory or VillageRules.Storehouse or SmeltRules.Smelter or SmeltRules.Kiln or VillageRules.House or PowerRules.SteamEngine or PowerRules.PowerPlant or PowerRules.Pole or FoodRules.Mill or SawmillRules.Sawmill /* 0.42 tests */ or DefenseRules.StoneWall or "building.stairs") || !double.IsFinite(d.X) || !double.IsFinite(d.Z)) return; // 0.38 tests: Waffenschmiede, Holzfällerhütte
                var b = Buildings.Add(new Building { Def = bdef.Id, X = (int)Math.Floor(d.X), Z = (int)Math.Floor(d.Z), Rotation = Math.Clamp(d.Count, 0, 3) /* 0.39 tests: turned */, Team = team, Owner = $"net:{netId}" });
                Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), netId));
                MilitaryChanged?.Invoke($"#{netId} team {team} debug {bdef.Id} #{b.Id}");
                break;
            }
            case "tower": // 0.34: a finished watchtower (Kind = its def id, default Wachturm) at (X, Z) for the sender's team
            {
                var tdef = BuildingDatabase.Get(d.Kind ?? DefenseRules.Watchtower);
                if (!DefenseRules.IsTower(tdef) || !double.IsFinite(d.X) || !double.IsFinite(d.Z)) return;
                var tb = Buildings.Add(new Building { Def = tdef.Id, X = (int)Math.Floor(d.X), Z = (int)Math.Floor(d.Z), Team = team, Owner = $"net:{netId}" });
                Sink?.Broadcast(new BuildingUpsertEvent(tb.Clone(), netId));
                MilitaryChanged?.Invoke($"#{netId} team {team} debug {tdef.Id} #{tb.Id}");
                break;
            }
            case "room": // 0.34: finished houses in a row from (X, Z) (6 m apart) until Count more residents fit (tests: training needs housing)
            {
                if (!double.IsFinite(d.X) || !double.IsFinite(d.Z) || BuildingDatabase.Get("building.house") is not { Population: > 0 }) return;
                int need = Math.Clamp(d.Count, 1, 20);
                for (int i = 0; i < 40 && VillageRules.Capacity(Buildings.All, team) < Math.Min(VillageRules.MaxPopulation, WorkerCount(team)
                    + VillageRules.Queued(Buildings.All, team) + MilitaryRules.Queued(Buildings.All, team) + need); i++)
                {
                    var hb = Buildings.Add(new Building { Def = "building.house", X = (int)Math.Floor(d.X) + 6 * i, Z = (int)Math.Floor(d.Z), Team = team, Owner = $"net:{netId}" });
                    Sink?.Broadcast(new BuildingUpsertEvent(hb.Clone(), netId));
                    MilitaryChanged?.Invoke($"#{netId} team {team} debug room house #{hb.Id}");
                }
                SyncPopulation(team, force: true);
                break;
            }
            case "clear":
                ClearTroops(team);
                break;
            case "xp":
                if (Units.Get(d.Building) is { } u && MilitaryRules.IsSoldier(u) && double.IsFinite(d.Value)) GainTroopXp(u, (int)d.Value);
                break;
            default:
                DebugWarbands(netId, team, d); // 0.33: "research", "unlock", "warband", "camp-raid" (GameAuthority.Warbands.cs)
                break;
        }
    }

    /// <summary>Removes every soldier of a team and empties its troop queues without refund (tests: a clean world after a step). Returns how many.</summary>
    public int ClearTroops(int team)
    {
        var ids = Units.All.Where(u => MilitaryRules.IsSoldier(u) && u.Team == team).Select(u => u.Id).ToList();
        foreach (long id in ids)
        {
            _troops.Remove(id);
            _combat.Remove(id);
            RemoveUnit(id);
        }
        foreach (var b in Buildings.All)
            if (VillageRules.TeamOf(b) == team && b.Troops?.Queue?.Count > 0)
            {
                b.Troops.Queue.Clear();
                b.Troops.Progress = 0;
                BroadcastBuilding(b, 0);
            }
        if (ids.Count > 0) SyncPopulation(team, force: false);
        return ids.Count;
    }

    /// <summary>Spawns a soldier of a team at (x, z) (training, tests); returns it or null.</summary>
    public Unit SpawnSoldier(int team, string kind, double x, double z)
    {
        var def = MilitaryRules.Get(kind);
        if (def == null || !double.IsFinite(x) || !double.IsFinite(z)) return null;
        var (fx, fz) = FreeSpot(x, z);
        var u = Units.Add(new Unit
        {
            Team = team, Kind = def.Id, X = fx, Z = fz, GoalX = fx, GoalZ = fz, AnchorX = fx, AnchorZ = fz,
            HealthScale = MilitaryRules.HealthScale(0, ModifierFactor(team, MilitaryRules.KeyHealth)),
        });
        Sink?.Broadcast(new UnitUpsertEvent(u.Clone()));
        return u;
    }

    /// <summary>A soldier guards where it stands (its post).</summary>
    void TroopIdle(Unit u)
    {
        Reset(u, UnitOrder.Idle);
        u.Activity = UnitActivity.Idle;
        (u.AnchorX, u.AnchorZ) = (u.X, u.Z);
        (u.Patrol, u.PatrolIndex) = (null, 0); // 0.34
        var s = TroopOf(u);
        s.Target = 0;
        s.HasPost = false;
        s.Fleeing = false;
    }

    // ---------------------------------------------------------------- tick: training, upkeep, research

    void TickMilitary(double dt)
    {
        _militaryClock += dt;
        if (Buildings == null || Units == null) return;
        TickTroopTraining(dt);
        RefreshSoldiers();
        if (_soldiers.Count == 0) return;
        _upkeepTimer += dt;
        if (_upkeepTimer >= MilitaryRules.UpkeepSeconds)
        {
            _upkeepTimer = 0;
            PayUpkeep();
        }
        _troopRefresh += dt;
        if (_troopRefresh >= 2)
        {
            _troopRefresh = 0;
            foreach (var u in _soldiers) RescaleHealth(u);
        }
    }

    void TickTroopTraining(double dt)
    {
        if (!ReferenceEquals(_troopBuildingsFor, Buildings))
        {
            _troopBuildingsFor = Buildings;
            _troopBuildings.Clear();
            foreach (var b in Buildings.All)
                if (b.Troops?.Queue?.Count > 0) _troopBuildings.Add(b.Id);
        }
        if (_troopBuildings.Count == 0) return;
        foreach (long id in _troopBuildings.ToList())
        {
            var b = Buildings.Get(id);
            var q = b?.Troops;
            if (q?.Queue == null || q.Queue.Count == 0)
            {
                _troopBuildings.Remove(id);
                continue;
            }
            if (b.Construction != null || DefenseRules.Wrecked(b)) continue; // 0.36: training pauses below 20 %
            var def = MilitaryRules.Get(q.Queue[0]);
            if (def == null)
            {
                q.Queue.RemoveAt(0);
                continue;
            }
            int team = VillageRules.TeamOf(b);
            if (WorkerCount(team) >= PopulationCap(team)) // 0.45
            {
                if (q.Status != MilitaryRules.TextWaitingRoom)
                {
                    q.Status = MilitaryRules.TextWaitingRoom;
                    MarkBuildingDirty(b);
                }
                continue;
            }
            q.Status = "";
            q.Progress += dt;
            if (q.Progress < Math.Max(0.1, def.TrainSeconds))
            {
                MarkBuildingDirty(b);
                continue;
            }
            q.Progress = 0;
            q.Queue.RemoveAt(0);
            q.Trained++;
            var (ex, ez) = DoorExit(b, q.Trained); // 0.39: out of the entrance (GameAuthority.Entrances.cs)
            var u = SpawnSoldier(team, def.Id, ex, ez);
            if (u != null && q.Rally)
            {
                var (ox, oz) = UnitRules.FormationOffset(q.Trained % 9, 9);
                Reset(u, UnitOrder.Move);
                (u.GoalX, u.GoalZ) = (q.RallyX + ox, q.RallyZ + oz);
                FlushUnits();
            }
            BroadcastBuilding(b, 0);
            if (u != null) TroopTrained?.Invoke(b, u);
            MilitaryChanged?.Invoke($"team {team} trained {def.Id} #{u?.Id ?? 0} at #{b.Id}");
            SyncPopulation(team, force: false);
        }
    }

    /// <summary>Every team pays the upkeep of its soldiers from its stockpile (Nahrung); a team that cannot is hungry.</summary>
    void PayUpkeep()
    {
        RefreshSoldiers();
        if (Village == null) return;
        foreach (var g in _soldiers.GroupBy(u => u.Team).ToList())
        {
            int team = g.Key, cost = MilitaryRules.Upkeep(g);
            if (!TroopUpkeep || cost <= 0) continue;
            int have = Village.Count(team, VillageRules.Food);
            bool was = _troopHungry.GetValueOrDefault(team);
            int paid = Math.Min(have, cost);
            if (paid > 0)
            {
                Village.Take(team, VillageRules.Food, paid);
                SyncVillage(team, VillageRules.Food);
            }
            bool hungry = paid < cost;
            _troopHungry[team] = hungry;
            if (hungry != was) NoticeTeam(team, hungry ? MilitaryRules.TextHungry : MilitaryRules.TextFed);
            MilitaryChanged?.Invoke($"team {team} upkeep {paid}/{cost} hungry={hungry}");
        }
    }

    /// <summary>Health factor of rank and research ("troop.health"); the share of health left stays.</summary>
    void RescaleHealth(Unit u)
    {
        float want = MilitaryRules.HealthScale(u.Xp, ModifierFactor(u.Team, MilitaryRules.KeyHealth));
        if (Math.Abs(want - u.HealthScale) < 1e-3f) return;
        float frac = CombatRules.Fraction(u);
        u.HealthScale = want;
        u.Damage = Math.Max(0f, CombatRules.MaxHealth(u) * (1f - frac));
        _unitsDirty.Add(u.Id);
    }

    void GainTroopXp(Unit u, int xp)
    {
        if (u == null || xp <= 0) return;
        int r0 = MilitaryRules.RankOf(u.Xp);
        u.Xp += xp;
        int r1 = MilitaryRules.RankOf(u.Xp);
        if (r1 > r0)
        {
            RescaleHealth(u);
            NoticeTeam(u.Team, $"{MilitaryRules.Get(u.Kind)?.Name} ist jetzt {MilitaryRules.RankName(r1)}");
            MilitaryChanged?.Invoke($"#{u.Id} {u.Kind} rank {MilitaryRules.RankName(r1)} xp={u.Xp}");
        }
        _unitsDirty.Add(u.Id);
    }

    /// <summary>KillUnit hook: experience for the soldier that dealt the blow.</summary>
    void TroopKill(Unit fallen, long byUnit)
    {
        _troops.Remove(fallen.Id);
        if (byUnit != 0 && Units.Get(byUnit) is { } killer && MilitaryRules.IsSoldier(killer)) GainTroopXp(killer, MilitaryRules.KillXp(fallen));
    }

    /// <summary>HurtUnit hook: armour of a soldier (research "troop.armour", Elite +1).</summary>
    float TroopDamageTaken(Unit u, float amount, long byUnit = 0, float pierce = 0f) =>
        EnemyDatabase.Get(u.Kind) is { Armour: > 0 } k ? MilitaryRules.DamageTaken(amount, k.Armour - pierce - MilitaryRules.PierceOf(Units.Get(byUnit))) : // 0.46: Panzerbandit
        MilitaryRules.IsSoldier(u) ? MilitaryRules.DamageTaken(amount, MilitaryRules.ArmourOf(u, Modifier(u.Team, MilitaryRules.KeyArmour) + LeaderArmour(u)) - pierce - MilitaryRules.PierceOf(Units.Get(byUnit)) /* 0.45: crossbows */) * (float)LeaderTaken(u) : amount; // 0.45: the leader (GameAuthority.HeroLeader45.cs)

    /// <summary>HurtUnit hook: a hurt soldier turns on its attacker (unless it fights already); 0.34: by stance – Fliehen runs away, Standhaft does nothing.</summary>
    void OnTroopHurt(Unit u, Unit attacker)
    {
        if (attacker == null || !IsTroopTarget(u, attacker) || u.Activity == UnitActivity.Inside) return;
        var s = TroopOf(u);
        switch (MilitaryRules.StanceOf(u))
        {
            case TroopStance.StandFast:
                return;
            case TroopStance.Flee:
                if (u.Order is UnitOrder.Idle or UnitOrder.Patrol or UnitOrder.Flee) TroopFlee(u, s, attacker);
                return;
            default:
                if (s.Target == 0 && u.Order is UnitOrder.Idle or UnitOrder.Patrol) s.Target = attacker.Id;
                return;
        }
    }

    // ---------------------------------------------------------------- stepping (called by StepUnit)

    /// <summary>May soldier <paramref name="u"/> fight unit <paramref name="t"/>? Hostile units always; units of player factions only with PvP on and war.</summary>
    bool IsTroopTarget(Unit u, Unit t)
    {
        if (u == null || t == null || t.Id == u.Id || Units.Get(t.Id) != t || t.Activity == UnitActivity.Inside) return false;
        if (!FlightRules.CanHit(u, t)) return false; // 0.46: blades do not reach a drone
        if (CombatRules.IsHostile(t)) return true;
        return t.Team != u.Team && t.Team > 0 && StanceOf(u.Team, t.Team) == DiplomacyStance.War && PvpWith47(u.Team, t.Team); // 0.47: AI villages need no PvP
    }

    void TroopStep(Unit u, UnitBrain b, double dt)
    {
        var def = MilitaryRules.Get(u.Kind);
        var s = TroopOf(u);
        if (s.Cooldown > 0) s.Cooldown -= dt;
        if (def == null)
        {
            u.Activity = UnitActivity.Idle;
            return;
        }
        if (CatapultRules.IsCatapult(def) && CatapultStep(u, b, s, def, dt)) return; // 0.45: the Katapult throws from afar (GameAuthority.Siege45.cs)
        if (u.Order == UnitOrder.Build && ConquestRules.IsSiegeTarget(u.Target) && ConquestStep(u, b, s, def, dt)) return; // 0.34: camps and settlements (GameAuthority.Conquest.cs)
        if (def.Siege && RamStep(u, b, s, def, dt)) return; // 0.33: the Rammbock attacks only buildings (GameAuthority.Warbands.cs)
        if (u.Order == UnitOrder.Work)
        {
            GarrisonStep(u, b, dt); // 0.34: an archer on its way into a tower (GameAuthority.TroopControl.cs)
            return;
        }
        if (u.Order == UnitOrder.Flee)
        {
            FleeStep(u, b, s, dt); // 0.34: stance Fliehen (GameAuthority.TroopControl.cs)
            return;
        }
        if (_unitCoarseMode)
        {
            // Far from every player: walking only, no fights.
            s.Target = 0;
            switch (u.Order)
            {
                case UnitOrder.Move:
                    if (Walk(u, b, u.GoalX, u.GoalZ, 0.25, dt) != WalkResult.Walking && !PortalWalkEnded(u)) TroopIdle(u); // 0.38: a portal trip waits for the step-in
                    break;
                case UnitOrder.Patrol:
                    PatrolWalk(u, b, dt);
                    break;
                case UnitOrder.Idle:
                    u.Activity = UnitActivity.Idle;
                    break;
                default:
                    TroopIdle(u);
                    break;
            }
            return;
        }
        var stance = MilitaryRules.StanceOf(u);
        bool holding = MilitaryRules.Holds(u) || LeaderHolds(u); // 0.45: "Halten!" of the hero
        switch (u.Order)
        {
            case UnitOrder.Move:
                if (Walk(u, b, u.GoalX, u.GoalZ, 0.25, dt) != WalkResult.Walking && !PortalWalkEnded(u)) TroopIdle(u); // 0.38: a portal trip waits for the step-in
                return;
            case UnitOrder.Attack:
            {
                if (HeroOrderStep(u, b, s, def, dt)) return; // 0.44: ordered against a foreign hero (GameAuthority.HeroAttack44.cs)
                var t = Units.Get(u.Target);
                if (t == null || !IsTroopTarget(u, t) || Dist(u.X, u.Z, t.X, t.Z) > MilitaryRules.OrderedChaseLimit)
                {
                    AttackEnded(u, t?.Id ?? 0); // the next enemy close by, else it guards here
                    return;
                }
                (u.GoalX, u.GoalZ) = (t.X, t.Z); // where the order ends when it dies
                s.Target = t.Id;
                Fight(u, b, s, def, t, canMove: true, dt);
                return;
            }
            case UnitOrder.Patrol:
            {
                // 0.34: a patrol fights by the stance too (Verteidigen: only who attacks it; Fliehen, Standhaft: never).
                double px = s.HasPost ? s.PostX : u.X, pz = s.HasPost ? s.PostZ : u.Z;
                if (EngageNearby(u, b, s, def, stance, false, px, pz, dt))
                {
                    if (!s.HasPost) (s.PostX, s.PostZ, s.HasPost) = (u.X, u.Z, true);
                    return;
                }
                s.HasPost = false;
                if (u.Activity == UnitActivity.Work) Mark(u, () => u.Activity = UnitActivity.Idle);
                PatrolWalk(u, b, dt);
                return;
            }
            case UnitOrder.Idle:
            {
                if (EngageNearby(u, b, s, def, stance, holding, u.AnchorX, u.AnchorZ, dt)) return;
                if (!holding && stance != TroopStance.StandFast && Dist(u.X, u.Z, u.AnchorX, u.AnchorZ) > 1.2)
                {
                    if (Walk(u, b, u.AnchorX, u.AnchorZ, 0.8, dt) == WalkResult.Failed) Mark(u, () => (u.AnchorX, u.AnchorZ) = (u.X, u.Z));
                    return;
                }
                StopWalking(b);
                if (u.Activity != UnitActivity.Idle) Mark(u, () => u.Activity = UnitActivity.Idle);
                return;
            }
            default:
                TroopIdle(u);
                return;
        }
    }

    /// <summary>Walks the patrol loop (Unit.Patrol).</summary>
    void PatrolWalk(Unit u, UnitBrain b, double dt)
    {
        if (u.Patrol is not { Length: >= 2 } p)
        {
            TroopIdle(u);
            return;
        }
        int n = p.Length / 2, i = ((u.PatrolIndex % n) + n) % n;
        var r = Walk(u, b, p[i * 2], p[i * 2 + 1], 0.6, dt);
        if (r == WalkResult.Walking || n == 1) return;
        var s = TroopOf(u);
        s.PatrolFails = r == WalkResult.Failed ? s.PatrolFails + 1 : 0;
        if (s.PatrolFails >= n)
        {
            TroopIdle(u); // no point of the loop is reachable
            return;
        }
        Mark(u, () => u.PatrolIndex = (i + 1) % n);
    }

    /// <summary>
    /// Keeps or finds an enemy near the post (by stance) and fights it; false = nothing to fight. 0.34: Angreifen looks
    /// for enemies, Verteidigen keeps only its attacker (OnTroopHurt), Fliehen and Standhaft never fight; holding = never moves.
    /// </summary>
    bool EngageNearby(Unit u, UnitBrain b, TroopState s, TroopDef def, TroopStance stance, bool holding, double postX, double postZ, double dt)
    {
        if (stance is TroopStance.Flee or TroopStance.StandFast)
        {
            s.Target = 0;
            return false;
        }
        var t = s.Target != 0 ? Units.Get(s.Target) : null;
        double rf = TroopRangeFactor(u, def);
        double notice = MilitaryRules.NoticeRadius(def, stance, rf, holding);
        double keep = stance == TroopStance.Defend ? MilitaryRules.DefendRadius(def, rf, holding) + MilitaryRules.Leash(stance, holding) : MilitaryRules.Leash(stance, holding) + notice;
        if (t != null && (!IsTroopTarget(u, t) || !CombatRules.WithinLeash(postX, postZ, t.X, t.Z, keep))) t = null;
        s.Scan -= dt;
        if (t == null && notice > 0 && s.Scan <= 0)
        {
            s.Scan = 0.4;
            t = FindTroopTarget(u, def, holding ? notice + MilitaryRules.Leash(stance, true) : MilitaryRules.Leash(stance), postX, postZ, notice);
        }
        s.Target = t?.Id ?? 0;
        if (t == null) return WarHeroStep(u, b, s, def, holding, postX, postZ, notice, keep, dt); // 0.43: foreign heroes in a war (GameAuthority.Combat43.cs)
        return Fight(u, b, s, def, t, canMove: !holding, dt);
    }

    double TroopRangeFactor(Unit u, TroopDef def) => def.Ranged ? ModifierFactor(u.Team, MilitaryRules.KeyRange) * SightFactor(u.X, u.Z) : 1.0;

    Unit FindTroopTarget(Unit u, TroopDef def, double leash, double postX, double postZ, double notice)
    {
        double radius = def.Ranged ? notice : notice * SightFactor(u.X, u.Z); // 0.19: fog shortens the sight (archers: in the range factor)
        Unit best = null;
        double bestD = radius;
        foreach (var t in TroopTargetsNear(u.X, u.Z, radius))
        {
            if (!IsTroopTarget(u, t)) continue;
            double d = Dist(u.X, u.Z, t.X, t.Z);
            if (d > bestD) continue;
            if (!CombatRules.WithinLeash(postX, postZ, t.X, t.Z, leash)) continue;
            if (def.Ranged && ShotBlocked(u, t)) continue; // 0.36: no archer picks a target behind a wall
            bestD = d;
            best = t;
        }
        return best;
    }

    /// <summary>Fights a target: strikes in reach (arrows in range), else closes in (unless it may not move). False = out of reach and standing.</summary>
    bool Fight(Unit u, UnitBrain b, TroopState s, TroopDef def, Unit t, bool canMove, double dt)
    {
        double reach = MilitaryRules.AttackReach(def, CombatRules.RadiusOf(t), TroopRangeFactor(u, def));
        double d = Dist(u.X, u.Z, t.X, t.Z);
        bool blocked = def.Ranged && d <= reach && ShotBlockedFor(u, t);
        bool gap = !def.Ranged && HeightGap(u.X, u.Z, t.X, t.Z, u.Up, t.Up); // 0.37: no strike between a wall walk and the ground below
        if (gap && (!canMove || u.Order != UnitOrder.Attack))
        {
            if (u.Activity == UnitActivity.Work) Mark(u, () => u.Activity = UnitActivity.Idle);
            s.Target = 0;
            s.Scan = 1.0;
            return false;
        }
        if (gap) blocked = true; // ordered: walk round (down the stairs) and strike there
        if (blocked)
        {
            // 0.36: a wall or gate in the way (only towers shoot over walls). Ordered: walk round it; else let it be.
            if (!canMove || u.Order != UnitOrder.Attack)
            {
                if (u.Activity == UnitActivity.Work) Mark(u, () => u.Activity = UnitActivity.Idle);
                s.Target = 0;
                s.Scan = 1.0;
                return false;
            }
            reach = def.Reach + CombatRules.RadiusOf(u) + CombatRules.RadiusOf(t);
        }
        if (d <= reach && !blocked)
        {
            StopWalking(b);
            CombatOf(u).HasChase = false;
            if (u.Activity != UnitActivity.Work) _unitsDirty.Add(u.Id); // panel text "kämpft"
            u.Activity = UnitActivity.Work;
            Face(u, t.X - u.X, t.Z - u.Z);
            if (s.Cooldown <= 0 && !BlowPending(u.Id))
            {
                s.Cooldown = def.AttackSeconds;
                TroopStrike(u, def, t, reach);
            }
            return true;
        }
        if (!canMove)
        {
            s.Target = 0;
            return false;
        }
        // 0.33: no extra pause after closing in any more - the blow's own wind-up (UnitStrikeRules) is the pause.
        var c = CombatOf(u);
        c.Returning = false;
        Chase(u, b, c, t.X, t.Z, reach, dt);
        if (c.Returning)
        {
            // Unreachable (water, cliff): give up for a while.
            c.Returning = false;
            s.Target = 0;
            s.Scan = 2;
        }
        return true;
    }

    /// <summary>0.33: starts a soldier's blow (archers: draws the bow); damage, arrow and provocation follow at its hit (GameAuthority.Blows.cs).</summary>
    void TroopStrike(Unit u, TroopDef def, Unit t, double reach)
    {
        float dmg = MilitaryRules.Blow(u, t, TroopDamageFactor(u), _troopHungry.GetValueOrDefault(u.Team));
        if (def.ChargeBonus > 1f) // 0.33: the Reiter's charge (the first blow after a run)
        {
            var st = TroopOf(u);
            double ran = st.HasBlow ? Dist(u.X, u.Z, st.BlowX, st.BlowZ) : double.MaxValue;
            float charged = MilitaryRules.Charge(def, dmg, ran);
            if (charged > dmg) TroopCharges++;
            dmg = charged;
            (st.BlowX, st.BlowZ, st.HasBlow) = (u.X, u.Z, true);
        }
        StartBlow(u, t, dmg, reach, UnitStrikeRules.TroopWindup(def), soldier: true, ranged: def.Ranged); // arrow, provocation and damage at the hit (GameAuthority.Blows.cs)
    }

    /// <summary>The arrow to the players near the archer (within their interest area).</summary>
    void SendTroopArrow(Unit u, Unit t, double aimX, double aimZ)
    {
        if (Sink == null) return;
        var e = new TroopArrowEvent(u.Id, t.Id, Math.Round(u.X, 2), Math.Round(u.Z, 2), Math.Round(aimX, 2), Math.Round(aimZ, 2)); // 0.36: to the aim point
        foreach (var (netId, p) in _players)
            if (PlayerSees(netId, p, u.X, u.Z, DefenseRules.EventRadius) && InInterest(netId, u.X, u.Z)) Sink.Send(netId, e); // 0.37: or near the camera point
    }

    /// <summary>Units soldiers may fight (hostile ones; with PvP on all player units) in 16 m cells, rebuilt at most twice a second.</summary>
    IEnumerable<Unit> TroopTargetsNear(double x, double z, double radius)
    {
        if (_militaryClock - _troopTargetsTime >= 0.5 || _militaryClock < _troopTargetsTime)
        {
            _troopTargetsTime = _militaryClock;
            foreach (var l in _troopTargets.Values) l.Clear();
            bool pvp = PvpEnabled || _aiWar47; // 0.47
            foreach (var b in SimList())
            {
                var t = b.Unit;
                if (b.Coarse || t.Activity == UnitActivity.Inside || !(CombatRules.IsHostile(t) || pvp)) continue;
                var key = ((int)Math.Floor(t.X / TroopCell), (int)Math.Floor(t.Z / TroopCell));
                if (!_troopTargets.TryGetValue(key, out var list)) _troopTargets[key] = list = new List<Unit>();
                list.Add(t);
            }
        }
        int x0 = (int)Math.Floor((x - radius) / TroopCell), x1 = (int)Math.Floor((x + radius) / TroopCell);
        int z0 = (int)Math.Floor((z - radius) / TroopCell), z1 = (int)Math.Floor((z + radius) / TroopCell);
        for (int gz = z0; gz <= z1; gz++)
        for (int gx = x0; gx <= x1; gx++)
        {
            if (!_troopTargets.TryGetValue((gx, gz), out var list)) continue;
            foreach (var t in list) yield return t;
        }
    }

    // ---------------------------------------------------------------- tear-down

    /// <summary>RefundToVillage hook: queued soldiers of a torn-down troop building go back into the stockpile.</summary>
    void RefundTroops(Building b, int team, List<string> keys)
    {
        if (b?.Troops?.Queue == null) return;
        foreach (var id in b.Troops.Queue)
            RefundCost(b, team, MilitaryRules.Get(id)?.Cost, 1, keys); // 0.39: the rest as a pile
        b.Troops.Queue.Clear();
    }
}
