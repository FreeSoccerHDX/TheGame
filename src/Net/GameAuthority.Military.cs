using System;
using System.Collections.Generic;
using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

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
                foreach (var k in def?.Cost ?? new List<BuildCost>())
                {
                    StockAdd(team, k.Item, k.Amount); // never above the capacity
                    keys.Add(k.Item);
                }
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
        EnsureTroopRules(); // 0.33: saves from before 0.33 keep what they could train (GameAuthority.Warbands.cs)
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
                VillageRules.Capacity(Buildings.All, team), item => Village?.Count(team, item) ?? int.MaxValue);
            if (problem != null) break;
            foreach (var k in kind.Cost)
            {
                Village?.Take(team, k.Item, k.Amount);
                keys.Add(k.Item);
            }
            q.Queue.Add(kind.Id);
            added++;
        }
        if (added == 0)
        {
            MilitaryRefuse(netId, problem ?? MilitaryRules.TextQueueFull, $"train {kind.Id} at #{b.Id}");
            return;
        }
        if (keys.Count > 0) SyncVillage(team, keys.ToArray());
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
        if (c.Units == null || c.Units.Count == 0 || c.Units.Count > UnitRules.MaxOrderUnits) return 0;
        var all = c.Units.Distinct().Select(Units.Get).Where(MilitaryRules.IsSoldier).ToList();
        var units = all.Where(u => MayCommandTroops(team, u.Team)).ToList();
        if (units.Count == 0)
        {
            if (all.Count > 0) MilitaryRefuse(netId, MilitaryRules.TextNotYourTroops, $"{c.Op} for {all.Count} soldiers of team {all[0].Team}");
            return 0;
        }
        switch (c.Op)
        {
            case "stance":
            {
                var stance = (TroopStance)Math.Clamp(c.Value, 0, 2);
                foreach (var u in units)
                {
                    u.Stance = (byte)stance;
                    if (stance == TroopStance.Hold && u.Order is UnitOrder.Idle or UnitOrder.Patrol) TroopIdle(u);
                    _unitsDirty.Add(u.Id);
                }
                break;
            }
            case "hold":
                foreach (var u in units)
                {
                    u.Stance = (byte)TroopStance.Hold;
                    TroopIdle(u);
                }
                break;
            case "stop":
                foreach (var u in units) TroopIdle(u);
                break;
            case "patrol":
                if (!double.IsFinite(c.X) || !double.IsFinite(c.Z)) return 0;
                for (int i = 0; i < units.Count; i++)
                {
                    var u = units[i];
                    var (ox, oz) = UnitRules.FormationOffset(i, units.Count);
                    Reset(u, UnitOrder.Patrol);
                    (u.AnchorX, u.AnchorZ) = (u.X, u.Z);
                    (u.GoalX, u.GoalZ) = (c.X + ox, c.Z + oz);
                    u.PatrolBack = false;
                    if (u.Stance == (byte)TroopStance.Hold) u.Stance = (byte)TroopStance.Aggressive; // a patrol walks
                    TroopOf(u).Target = 0;
                }
                break;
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
        if (c.Order == UnitOrder.Build && OrderSiege(troops, c.Target, netId) is { Count: > 0 } sieging) troops = troops.Except(sieging).ToList(); // 0.33: rams attack the building (GameAuthority.Warbands.cs)
        if (double.IsFinite(c.X) && double.IsFinite(c.Z))
            for (int i = 0; i < troops.Count; i++)
            {
                var (ox, oz) = UnitRules.FormationOffset(i, troops.Count);
                Reset(troops[i], UnitOrder.Move);
                (troops[i].GoalX, troops[i].GoalZ) = (c.X + ox * 1.2, c.Z + 2 + oz * 1.2);
            }
        return units.Where(u => !MilitaryRules.IsSoldier(u)).ToList();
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
            case "building": // a finished troop building (Kind = its def id) at (X, Z) for the sender's team
            {
                var bdef = BuildingDatabase.Get(d.Kind);
                if (!MilitaryRules.TrainsTroops(bdef) || !double.IsFinite(d.X) || !double.IsFinite(d.Z)) return;
                var b = Buildings.Add(new Building { Def = bdef.Id, X = (int)Math.Floor(d.X), Z = (int)Math.Floor(d.Z), Team = team, Owner = $"net:{netId}" });
                Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), netId));
                MilitaryChanged?.Invoke($"#{netId} team {team} debug {bdef.Id} #{b.Id}");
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
        u.PatrolBack = false;
        var s = TroopOf(u);
        s.Target = 0;
        s.HasPost = false;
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
            if (b.Construction != null) continue;
            var def = MilitaryRules.Get(q.Queue[0]);
            if (def == null)
            {
                q.Queue.RemoveAt(0);
                continue;
            }
            int team = VillageRules.TeamOf(b);
            if (WorkerCount(team) >= VillageRules.Capacity(Buildings.All, team))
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
            var f = b.GetFootprint();
            var u = SpawnSoldier(team, def.Id, f.CenterX, f.Z1 + 1.0);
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
    float TroopDamageTaken(Unit u, float amount) =>
        MilitaryRules.IsSoldier(u) ? MilitaryRules.DamageTaken(amount, MilitaryRules.ArmourOf(u, Modifier(u.Team, MilitaryRules.KeyArmour))) : amount;

    /// <summary>HurtUnit hook: a hurt soldier turns on its attacker (unless it fights already).</summary>
    void OnTroopHurt(Unit u, Unit attacker)
    {
        if (attacker == null || !IsTroopTarget(u, attacker)) return;
        var s = TroopOf(u);
        if (s.Target == 0 && u.Order is UnitOrder.Idle or UnitOrder.Patrol) s.Target = attacker.Id;
    }

    // ---------------------------------------------------------------- stepping (called by StepUnit)

    /// <summary>May soldier <paramref name="u"/> fight unit <paramref name="t"/>? Hostile units always; units of player factions only with PvP on and war.</summary>
    bool IsTroopTarget(Unit u, Unit t)
    {
        if (u == null || t == null || t.Id == u.Id || Units.Get(t.Id) != t || t.Activity == UnitActivity.Inside) return false;
        if (CombatRules.IsHostile(t)) return true;
        return PvpEnabled && t.Team != u.Team && t.Team > 0 && StanceOf(u.Team, t.Team) == DiplomacyStance.War;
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
        if (def.Siege && RamStep(u, b, s, def, dt)) return; // 0.33: the Rammbock attacks only buildings (GameAuthority.Warbands.cs)
        if (_unitCoarseMode)
        {
            // Far from every player: walking only, no fights.
            s.Target = 0;
            switch (u.Order)
            {
                case UnitOrder.Move:
                    if (Walk(u, b, u.GoalX, u.GoalZ, 0.25, dt) != WalkResult.Walking) TroopIdle(u);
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
        var stance = (TroopStance)u.Stance;
        switch (u.Order)
        {
            case UnitOrder.Move:
                if (Walk(u, b, u.GoalX, u.GoalZ, 0.25, dt) != WalkResult.Walking) TroopIdle(u);
                return;
            case UnitOrder.Attack:
            {
                var t = Units.Get(u.Target);
                if (t == null || !IsTroopTarget(u, t) || Dist(u.X, u.Z, t.X, t.Z) > MilitaryRules.OrderedChaseLimit)
                {
                    TroopIdle(u);
                    return;
                }
                s.Target = t.Id;
                Fight(u, b, s, def, t, canMove: true, dt);
                return;
            }
            case UnitOrder.Patrol:
            {
                double px = s.HasPost ? s.PostX : u.X, pz = s.HasPost ? s.PostZ : u.Z;
                if (EngageNearby(u, b, s, def, TroopStance.Aggressive, px, pz, dt))
                {
                    if (!s.HasPost) (s.PostX, s.PostZ, s.HasPost) = (u.X, u.Z, true);
                    return;
                }
                s.HasPost = false;
                PatrolWalk(u, b, dt);
                return;
            }
            case UnitOrder.Idle:
            {
                if (EngageNearby(u, b, s, def, stance, u.AnchorX, u.AnchorZ, dt)) return;
                if (stance != TroopStance.Hold && Dist(u.X, u.Z, u.AnchorX, u.AnchorZ) > 1.2)
                {
                    if (Walk(u, b, u.AnchorX, u.AnchorZ, 0.8, dt) == WalkResult.Failed) Mark(u, () => (u.AnchorX, u.AnchorZ) = (u.X, u.Z));
                    return;
                }
                StopWalking(b);
                u.Activity = UnitActivity.Idle;
                return;
            }
            default:
                TroopIdle(u);
                return;
        }
    }

    void PatrolWalk(Unit u, UnitBrain b, double dt)
    {
        double tx = u.PatrolBack ? u.AnchorX : u.GoalX, tz = u.PatrolBack ? u.AnchorZ : u.GoalZ;
        var r = Walk(u, b, tx, tz, 0.6, dt);
        if (r == WalkResult.Arrived) Mark(u, () => u.PatrolBack = !u.PatrolBack);
        else if (r == WalkResult.Failed) TroopIdle(u);
    }

    /// <summary>Keeps or finds an enemy near the post (by stance) and fights it; false = nothing to fight.</summary>
    bool EngageNearby(Unit u, UnitBrain b, TroopState s, TroopDef def, TroopStance stance, double postX, double postZ, double dt)
    {
        var t = s.Target != 0 ? Units.Get(s.Target) : null;
        double rf = TroopRangeFactor(u, def);
        double notice = MilitaryRules.NoticeRadius(def, stance, rf);
        if (t != null && (!IsTroopTarget(u, t) || !CombatRules.WithinLeash(postX, postZ, t.X, t.Z, MilitaryRules.Leash(stance) + notice))) t = null;
        s.Scan -= dt;
        if (t == null && s.Scan <= 0)
        {
            s.Scan = 0.4;
            t = FindTroopTarget(u, def, stance, postX, postZ, notice);
        }
        s.Target = t?.Id ?? 0;
        if (t == null) return false;
        return Fight(u, b, s, def, t, canMove: stance != TroopStance.Hold, dt);
    }

    double TroopRangeFactor(Unit u, TroopDef def) => def.Ranged ? ModifierFactor(u.Team, MilitaryRules.KeyRange) * SightFactor(u.X, u.Z) : 1.0;

    Unit FindTroopTarget(Unit u, TroopDef def, TroopStance stance, double postX, double postZ, double notice)
    {
        double radius = def.Ranged ? notice : notice * SightFactor(u.X, u.Z); // 0.19: fog shortens the sight (archers: in the range factor)
        double leash = MilitaryRules.Leash(stance);
        Unit best = null;
        double bestD = radius;
        foreach (var t in TroopTargetsNear(u.X, u.Z, radius))
        {
            if (!IsTroopTarget(u, t)) continue;
            double d = Dist(u.X, u.Z, t.X, t.Z);
            if (d > bestD) continue;
            if (stance == TroopStance.Defensive && Dist(postX, postZ, t.X, t.Z) > leash) continue;
            if (stance == TroopStance.Aggressive && !CombatRules.WithinLeash(postX, postZ, t.X, t.Z, leash)) continue;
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
        if (d <= reach)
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
        float dmg = MilitaryRules.Blow(u, t, ModifierFactor(u.Team, MilitaryRules.KeyDamage), _troopHungry.GetValueOrDefault(u.Team));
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
    void SendTroopArrow(Unit u, Unit t)
    {
        if (Sink == null) return;
        var e = new TroopArrowEvent(u.Id, t.Id, Math.Round(u.X, 2), Math.Round(u.Z, 2), Math.Round(t.X, 2), Math.Round(t.Z, 2));
        double r2 = DefenseRules.EventRadius * DefenseRules.EventRadius;
        foreach (var (netId, p) in _players)
        {
            double dx = p.X - u.X, dz = p.Z - u.Z;
            if (dx * dx + dz * dz <= r2 && InInterest(netId, u.X, u.Z)) Sink.Send(netId, e);
        }
    }

    /// <summary>Units soldiers may fight (hostile ones; with PvP on all player units) in 16 m cells, rebuilt at most twice a second.</summary>
    IEnumerable<Unit> TroopTargetsNear(double x, double z, double radius)
    {
        if (_militaryClock - _troopTargetsTime >= 0.5 || _militaryClock < _troopTargetsTime)
        {
            _troopTargetsTime = _militaryClock;
            foreach (var l in _troopTargets.Values) l.Clear();
            bool pvp = PvpEnabled;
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
            foreach (var k in MilitaryRules.Get(id)?.Cost ?? new List<BuildCost>())
            {
                StockAdd(team, k.Item, k.Amount);
                keys.Add(k.Item);
            }
        b.Troops.Queue.Clear();
    }
}
