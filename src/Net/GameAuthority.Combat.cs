using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.14 enemies and combat (roadmap stage 33).
//
// Enemies are units of CombatRules.HostileTeam in the same UnitStore as the workers (order Roam), so the
// 30 Hz stepping, the coarse simulation far from every player (> 200 m: one step a second, straight walking,
// no fights - only wandering and raid walks), the network interest areas (UnitPosesEvent, UnitUpsertEvent
// only on change) and saving (entities/units.json) apply to them unchanged.
//
// Enemy behaviour (full simulation): wander around home (AnchorX/Z), notice heroes and workers within the
// aggro radius (larger at night for wolves), chase them while they stay within the leash of home, bite or
// club every AttackSeconds; an enemy out of its leash walks home and heals. The bandits of a camp stay
// there; raids are troops of their own (GameAuthority.Raids.cs). In the world option "Friedlich" wolves flee instead.
//
// Workers (orders Attack, Flee): 0.36 an attacked worker runs to a shelter away from the danger and comes back after
// 30 quiet seconds (GameAuthority.WorkerSafety.cs); it attacks only on the player's order.
// "Alarm" (AlarmCommand) sends every worker to the town centre (Flee with Want = "alarm") until "Entwarnung".
// Health is Unit.Damage (sent with the unit only when it changes). Heroes keep their health in PlayerVitals:
// at 0 the hero drops his non-tool items on a pile and stands again next to the town centre with
// CombatRules.RespawnHealth (HeroRespawnEvent; the server also corrects a guest's position, PlayerRespawned).
//
// 0.32 combat timing (playtest: "the troll hurt me when its swing started, not when it hit"): an enemy's attack
// starts (UnitStrikeEvent to the players near, the clients start the swing) and its damage lands
// CombatRules.WindupSeconds later, when the swing comes down (ResolveStrike) - only if the attacker still lives and
// is not far away (no fights in the coarse simulation) and the target is still there and within reach + StrikeSlack.
// Attacks on buildings (sieges) work the same. Heroes already send their hit at the strike of their swing.
public sealed partial class GameAuthority
{
    /// <summary>World option "Gegner" (set by the owner of the world from world_config.json).</summary>
    public EnemyMode EnemyMode { get; set; } = EnemyMode.Normal;
    /// <summary>Enemies appear by themselves (off in the scripted tests, which spawn them with DebugSpawnEnemyCommand).</summary>
    public bool EnemySpawning { get; set; } = true;
    /// <summary>A defeated player stands again at (x, z) (NetServer moves a guest there).</summary>
    public event Action<int, double, double> PlayerRespawned;
    /// <summary>A unit died: the unit, the attacking unit (0 = none) and the attacking player (0 = none) (tests, logs).</summary>
    public event Action<Unit, long, int> UnitKilled;
    /// <summary>An enemy appeared (spawn rules or debug command) (tests, logs).</summary>
    public event Action<Unit> EnemySpawned;

    sealed class CombatState
    {
        public double Cooldown;
        public double Scan;
        public long TargetUnit;
        public int TargetNet;
        public double LastHurt = double.NegativeInfinity;
        public double Regen;
        public double Wander;
        public double ChaseX, ChaseZ;
        public bool HasChase;
        public bool Running;
        public bool Returning;
        /// <summary>0.52.1: came home wounded while the last blow was fresh; heals there a little later.</summary>
        public bool HealsSoon;
        /// <summary>0.52.1: when its present target last hit it (an enemy turns on attackers first).</summary>
        public double TargetHitAt = double.NegativeInfinity;
        /// <summary>0.49 (GameAuthority.Targets49.cs): when it last stood in reach of its target, and whom it leaves alone for a while.</summary>
        public double LastReach, IgnoreUntil = double.NegativeInfinity;
        public long IgnoreUnit;
        public int IgnoreNet;
        /// <summary>0.40 (debug command, tests): this enemy runs from heroes in every mode.</summary>
        public bool Coward;
        /// <summary>Follow-up of an attack order (GameAuthority.FollowUp.cs): the circle to clear and an enemy out of reach.</summary>
        public double ClearX, ClearZ;
        public bool Clearing;
        public long ClearSkip;
        /// <summary>Peaceful: runs away from this point until FleeUntil.</summary>
        public double FleeFromX, FleeFromZ, FleeUntil = double.NegativeInfinity;
        /// <summary>0.32: seconds until the started attack hits (negative = none) and what it hits (unit, hero or building).</summary>
        public double StrikeLeft = -1;
        public long StrikeUnit, StrikeBuilding;
        public int StrikeNet;
    }

    readonly Dictionary<long, CombatState> _combat = new();
    readonly HashSet<long> _hurt = new();
    readonly Dictionary<int, double> _lastHit = new();
    readonly Dictionary<string, double> _attackNotice = new();
    double _combatClock, _spawnTimer, _regenTimer;
    Random _combatRng;

    CombatState CombatOf(Unit u)
    {
        if (!_combat.TryGetValue(u.Id, out var c)) _combat[u.Id] = c = new CombatState { Scan = (u.Id % 8) * 0.06 };
        return c;
    }

    Random CombatRng => _combatRng ??= new Random(unchecked(Changes.Seed * 31 + 77));

    // ---------------------------------------------------------------- commands

    bool HandleCombat(int netId, Player p, GameCommand command)
    {
        switch (command)
        {
            case HitEnemyCommand h:
                HeroHit(netId, p, h.UnitId);
                return true;
            case AlarmCommand a:
                Alarm(TeamOf(netId), a.On);
                return true;
            case DebugSpawnEnemyCommand d:
                if (!AllowDebugCommands || !double.IsFinite(d.X) || !double.IsFinite(d.Z)) return true;
                if (d.Count <= 0)
                {
                    ClearEnemies(d.X, d.Z, d.Count < 0 ? -d.Count : DebugClearRadius, d.Kind);
                    return true;
                }
                int n = Math.Clamp(d.Count, 1, 10);
                bool coward = d.Kind?.EndsWith(DebugCoward) == true; // 0.40 tests: "wolf+flee" runs away instead of fighting
                string kind = coward ? d.Kind[..^DebugCoward.Length] : d.Kind;
                for (int i = 0; i < n; i++)
                {
                    var (ox, oz) = UnitRules.FormationOffset(i, n);
                    long spawned = SpawnEnemy(kind, d.X + ox * 1.6, d.Z + oz * 1.6, d.X, d.Z);
                    if (coward && Units.Get(spawned) is { } runner) CombatOf(runner).Coward = true;
                }
                return true;
            default:
                return false;
        }
    }

    /// <summary>Spawns an enemy of a kind at (x, z) with its home at (homeX, homeZ); returns its id or 0.</summary>
    public long SpawnEnemy(string kind, double x, double z, double homeX, double homeZ, float healthFactor = 1f)
    {
        var def = EnemyDatabase.Get(kind);
        if (def == null || !double.IsFinite(x) || !double.IsFinite(z)) return 0;
        var (fx, fz) = FreeSpot(x, z);
        float scale = EnemyDatabase.Mode(EnemyMode).Health * healthFactor; // 0.45: cave levels
        var u = Units.Add(new Unit
        {
            Team = CombatRules.HostileTeam, Kind = def.Id, X = fx, Z = fz, GoalX = fx, GoalZ = fz,
            AnchorX = homeX, AnchorZ = homeZ, Order = UnitOrder.Roam, Source = (long)Math.Floor(Changes.Now),
            HealthScale = Math.Abs(scale - 1f) < 1e-3f ? 0f : scale,
        });
        Sink?.Broadcast(new UnitUpsertEvent(u.Clone()));
        EnemySpawned?.Invoke(u);
        return u.Id;
    }

    /// <summary>0.40: kind suffix of DebugSpawnEnemyCommand for an enemy that runs away from heroes (tests).</summary>
    public const string DebugCoward = "+flee";

    /// <summary>Radius of DebugSpawnEnemyCommand with Count 0 (removes the enemies around the spot; a negative Count gives the radius in metres).</summary>
    public const double DebugClearRadius = 80;

    /// <summary>Removes every enemy (or those of <paramref name="kind"/> within <paramref name="radius"/> of (x, z)); tests: a clean world after a combat step. Returns how many.</summary>
    public int ClearEnemies(double x = 0, double z = 0, double radius = double.PositiveInfinity, string kind = null)
    {
        var ids = Units.All.Where(u => CombatRules.IsHostile(u) && (kind == null || u.Kind == kind)
                                       && (double.IsPositiveInfinity(radius) || Dist(u.X, u.Z, x, z) <= radius)).Select(u => u.Id).ToList();
        foreach (long id in ids)
        {
            _combat.Remove(id);
            _hurt.Remove(id);
            RemoveUnit(id);
        }
        return ids.Count;
    }

    /// <summary>0.49 test servers: every blow a hero reports, with the distance and the time it is judged by (Main logs it).</summary>
    public Action<string> HeroBlow;

    /// <summary>The hero's swing hit an enemy: reach (weapon + slack) and rate (MinHitInterval of the swing) are checked.</summary>
    void HeroHit(int netId, Player p, long unitId)
    {
        var u = Units.Get(unitId);
        if (u == null || !CombatRules.IsHostile(u) || p.Swimming || p.Vitals.Health <= 0 || HeroIsDown(netId)) return;
        var w = CombatRules.HeroWeapon(p.Inventory);
        double reach = PlayerRadius + w.Reach + CombatRules.RadiusOf(u) + ReachSlack;
        if (u.Activity == UnitActivity.Walk) reach += ChaseRules.MovingLead; // 0.40: the hero sees a running enemy where it was a moment ago
        if (HeroBlow != null)
        {
            double since = _lastHit.TryGetValue(netId, out double before) ? Changes.Now - before : -1;
            HeroBlow(System.FormattableString.Invariant($"#{netId} on #{unitId}: {Distance(p, u.X, u.Z):0.00} m (reach {reach:0.00}), {since:0.00} s after the last (least {CombatRules.MinHitInterval * w.Seconds / HeroFactor(netId, HeroStats.AttackSpeed):0.00}), target at ({u.X:0.0}, {u.Z:0.0}) {u.Activity}"));
        }
        if (Distance(p, u.X, u.Z) > reach) return; // out of reach (latency): ignored, the next swing tries again
        double now = Changes.Now;
        if (HitsTooFast(netId, w, now)) return; // 0.52 (GameAuthority.Crossbow52.cs)
        bool ranged = HeroRanged(w);
        if (!ranged && TooHigh(netId, u)) return; // 0.46
        if (ranged && !FlightRules.Flies(u) && ShotBlocked(p.X, p.Z, u.X, u.Z, p.Up, u.Up)) { CountBlocked(netId); return; } // 0.36: no shot through walls (no arrow used)
        NoteHit(netId, w, now);
        var (ax, az, flight) = ranged ? AimAtUnit(p.X, p.Z, u) : (u.X, u.Z, 0.0);
        if (!UseArrow(netId, p, w, ax, az, u.Id)) return; // 0.34: a bow shot uses an arrow (GameAuthority.Gear.cs)
        if (w.Slot >= 0 && WearHeroGear(netId, p, w.Slot)) SyncInventory(netId, p);
        float dmg = HeroDamage(netId, w.Damage); // 0.15: "hero.damage"
        if (ranged) // 0.36: the arrow hurts when it arrives
        {
            double fx = p.X, fz = p.Z;
            LaunchAtUnit(u, ax, az, flight, hit =>
            {
                Provoke(hit, 0, netId, fx, fz);
                HurtUnit(hit, dmg, 0, netId, w.Pierce); // 0.52: a crossbow bolt goes through armour
            });
            return;
        }
        Provoke(u, 0, netId, p.X, p.Z);
        HurtUnit(u, dmg, 0, netId, w.Pierce);
        PushBack49(u, p.X, p.Z); // 0.49 (GameAuthority.Targets49.cs)
    }

    /// <summary>"Alarm": every worker of the team runs to the town centre and stays there; off: back to work.</summary>
    public void Alarm(int team, bool on)
    {
        int n = 0;
        foreach (var u in Units.All.ToList())
        {
            if (u.Team != team || u.Kind != UnitRules.Worker || u.Activity == UnitActivity.Inside) continue;
            if (on && !(u.Order == UnitOrder.Flee && u.Want == "alarm"))
            {
                StartFlee(u, alarm: true);
                n++;
            }
            else if (!on && u.Order == UnitOrder.Flee)
            {
                if (u.Want == "alarm" && CombatRules.Fraction(u) >= CombatRules.WorkerFleeBelow) SetIdle(u);
                else u.Want = null; // hurt: stays until healed
                n++;
            }
        }
        if (n > 0 || on) ClanNotice(team, on ? CombatRules.TextAlarmOn : CombatRules.TextAlarmOff, on); // 0.43: only the clan
        AlarmTowers(team, on); // 0.14: sheltering workers also man the towers (GameAuthority.Defense.cs)
        FlushUnits();
    }

    /// <summary>True while workers of the team are sheltered by the alarm.</summary>
    public bool AlarmActive(int team) => Units.All.Any(u => u.Team == team && u.Order == UnitOrder.Flee && u.Want == "alarm");

    /// <summary>Orders workers to attack an enemy unit; false if the target is no enemy.</summary>
    bool OrderAttack(List<Unit> units, long target)
    {
        var t = Units.Get(target);
        if (t == null) return false;
        bool hostile = CombatRules.IsHostile(t);
        if (!hostile && !units.Any(u => MilitaryRules.IsSoldier(u) && IsTroopTarget(u, t))) return false; // 0.30: soldiers attack units of factions at war (PvP on)
        foreach (var u in units)
        {
            if (CombatRules.IsHostile(u)) continue;
            if (!hostile && !(MilitaryRules.IsSoldier(u) && IsTroopTarget(u, t))) continue;
            if (!FlightRules.CanHit(u, t)) continue; // 0.46
            Reset(u, UnitOrder.Attack);
            NewAttackOrder(u);
            u.Target = t.Id;
            u.GoalX = t.X;
            u.GoalZ = t.Z;
        }
        return true;
    }

    void StartFlee(Unit u, bool alarm)
    {
        Reset(u, UnitOrder.Flee);
        u.Want = alarm ? "alarm" : null;
        CombatOf(u).HasChase = false;
    }

    // ---------------------------------------------------------------- damage and death

    /// <summary>Takes health from a unit and tells the players near it; at 0 it dies. Returns true if it died.</summary>
    internal bool HurtUnit(Unit u, float amount, long byUnit, int byNet, float pierce = 0f)
    {
        if (u == null || amount <= 0 || Units.Get(u.Id) != u) return false;
        AiHurt47(u, byUnit, byNet); // 0.47: relations of AI villages (VillageAi.Relations.cs)
        if (pierce < HeavyPierce) amount = MilitaryRules.SiegeTaken(u, amount, IsRangedHit(byUnit, byNet)); // 0.46: not balls and flashes;  0.33: arrows glance off a ram, blades cut it (GameAuthority.Warbands.cs)
        amount = TroopDamageTaken(u, amount, byUnit, pierce); // 0.30: armour of soldiers (GameAuthority.Military.cs)
        var c = CombatOf(u);
        c.LastHurt = _combatClock;
        c.Regen = 0;
        u.Damage = Math.Min(CombatRules.MaxHealth(u), u.Damage + amount);
        _unitsDirty.Add(u.Id);
        _hurt.Add(u.Id);
        bool dead = CombatRules.Health(u) <= 1e-3f;
        TeamHit?.Invoke(u.Team); // 0.51
        SendHit(new CombatHitEvent(u.Id, 0, byUnit, byNet, amount, dead, u.X, u.Z), u.X, u.Z);
        if (dead)
        {
            KillUnit(u, byUnit, byNet);
            return true;
        }
        if (MilitaryRules.IsSoldier(u)) OnTroopHurt(u, Units.Get(byUnit)); // 0.30 (GameAuthority.Military.cs)
        else if (!CombatRules.IsHostile(u)) OnWorkerHurt(u, Units.Get(byUnit));
        return false;
    }

    void OnWorkerHurt(Unit w, Unit attacker)
    {
        WorkerHurt36(w, attacker); // 0.36: hurt workers run out of the danger instead of fighting (GameAuthority.WorkerSafety.cs)
    }

    void KillUnit(Unit u, long byUnit, int byNet)
    {
        var drops = new List<ItemStack>();
        if (CombatRules.IsHostile(u))
        {
            drops.AddRange(CombatRules.RollLoot(EnemyDatabase.Get(u.Kind), unchecked((int)(u.Id * 7919) ^ Changes.Seed)));
            if (RuneDrop(u) is { } rune) drops.Add(new ItemStack(rune, 1)); // 0.16: rare rune (GameAuthority.Runes.cs)
            if (byNet > 0) GainXp(byNet, KillXp49(u)); // 0.16: experience for the hero who slew it (GameAuthority.HeroSkills.cs)
        }
        else
        {
            if (u.CarryCount > 0 && u.Carry != null) drops.Add(new ItemStack(u.Carry, u.CarryCount));
            JobsOnReset(u);
            ClanNotice(ClanOfUnit(u), MilitaryRules.IsSoldier(u) ? $"{MilitaryRules.Get(u.Kind).Name} ist gefallen" : CombatRules.TextWorkerKilled, topic: WarningRules.KindFallen, x: u.X, z: u.Z); // 0.30; 0.43: only the clan
        }
        TroopKill(u, byUnit); // 0.30: experience for the soldier that slew it (GameAuthority.Military.cs)
        if (drops.Count > 0)
        {
            var pile = Piles.Drop(u.X, u.Z, drops);
            if (pile != null) Sink?.Broadcast(new PileUpsertEvent(pile.Clone(), 0));
        }
        _combat.Remove(u.Id);
        _fleeInfo.Remove(u.Id); // 0.36
        _hurt.Remove(u.Id);
        _unitsDirty.Remove(u.Id);
        RemoveUnit(u.Id);
        UnitKilled?.Invoke(u, byUnit, byNet);
    }

    /// <summary>An enemy hits a hero: health from PlayerVitals; at 0 the hero is defeated.</summary>
    void HurtHero(int netId, Player p, float amount, Unit by)
    {
        if (amount <= 0 || p.Vitals.Health <= 0 || HeroIsDown(netId)) return; // 0.14: lying down
        if (HeroProtected(netId)) { HitsWarded++; return; } // 0.36: spawn protection (GameAuthority.Respawn.cs)
        if (Dodged49(netId)) return; // 0.49: he rolls aside (GameAuthority.Dodge49.cs)
        HeroHurt49(netId);
        amount = HeroDamageTaken(netId, amount); // 0.16: "Leben" and "Rüstung" (GameAuthority.Runes.cs)
        p.Vitals.Set(p.Vitals.Food, p.Vitals.Water, Math.Max(0f, p.Vitals.Health - amount));
        Portals.HeroHurt(netId); // 0.40: a hit ends the warm-up of a portal trip (PortalNetwork.Gate.cs)
        bool dead = p.Vitals.Health <= 1e-3f;
        TeamHit?.Invoke(TeamOf(netId)); // 0.51
        SendHit(new CombatHitEvent(0, netId, by?.Id ?? 0, 0, amount, dead, p.X, p.Z), p.X, p.Z);
        if (dead) DefeatHero(netId, p, KillerName49(by));
        else if (_vitalsTrack.TryGetValue(netId, out var track)) SendVitals(netId, p, track, force: true);
        else Sink?.Send(netId, new VitalsEvent(p.Vitals.Food, p.Vitals.Water, p.Vitals.Health));
    }

    /// <summary>The hero fell: his non-tool items stay on a pile where he fell; he stands again next to the town centre.</summary>
    void DefeatHero(int netId, Player p, string killer = "")
    {
        var lost = new List<ItemStack>();
        for (int i = 0; i < p.Inventory.SlotCount; i++)
        {
            var s = p.Inventory[i];
            if (s.IsEmpty) continue;
            var def = ItemDatabase.Get(s.Item);
            if (def != null && (def.IsTool || def.Damage > 0 || def.Id == GearRules.Arrows)) continue; // tools and weapons stay with him; 0.49: also his arrows
            lost.Add(p.Inventory.TakeSlot(i));
        }
        if (lost.Count > 0)
        {
            var pile = Piles.Drop(p.X, p.Z, lost);
            pile?.AddOwner(HeroKey(netId)); // 0.49: marked for him until it is gone (GameAuthority.HeroDeath49.cs)
            if (pile != null) Sink?.Broadcast(new PileUpsertEvent(pile.Clone(), 0));
            SyncInventory(netId, p);
        }
        // 0.14: the hero lies on the ground for HeroDownSeconds first (death animation for everybody, input
        // blocked); then RespawnHero stands him up at the town centre (GameAuthority.HeroDown.cs).
        foreach (var c in _combat.Values)
            if (c.TargetNet == netId) c.TargetNet = 0;
        if (_vitalsTrack.TryGetValue(netId, out var down)) down.Weakened = true; // no "Du bist geschwächt" at 0
        StartHeroDown(netId, p, killer, lost.Count > 0);
    }

    /// <summary>The end of a defeat: the hero stands again next to the town centre with RespawnHealth.</summary>
    void RespawnHero(int netId, Player p)
    {
        p.Vitals.Set(p.Vitals.Food, p.Vitals.Water, CombatRules.RespawnHealth);
        double x = p.X, z = p.Z;
        var tc = NearestTownCentre(TeamOf(netId), p.X, p.Z);
        bool safe = true;
        if (tc != null) (x, z, safe) = SafeRespawnSpot(tc); // 0.36: no enemies within 30 m (GameAuthority.Respawn.cs)
        p.X = x;
        p.Z = z;
        p.Swimming = false;
        foreach (var c in _combat.Values)
            if (c.TargetNet == netId) c.TargetNet = 0;
        if (_vitalsTrack.TryGetValue(netId, out var track)) SendVitals(netId, p, track, force: true);
        else Sink?.Send(netId, new VitalsEvent(p.Vitals.Food, p.Vitals.Water, p.Vitals.Health));
        Sink?.Send(netId, new HeroRespawnEvent(x, z));
        ProtectHero(netId, x, z, safe); // 0.36: 5 s without damage, shown on the hero
        Sink?.Broadcast(new HeroDownEvent(netId, false, x, z)); // 0.14: the others see him again there
        PlayerRespawned?.Invoke(netId, x, z);
    }

    /// <summary>A hit event to the players near the spot.</summary>
    void SendHit(CombatHitEvent e, double x, double z)
    {
        if (Sink == null) return;
        foreach (var (netId, p) in _players)
            if (PlayerSees(netId, p, x, z, CombatRules.HitEventRadius) || netId == e.TargetNet || netId == e.ByNet) Sink.Send(netId, e); // 0.37: or near the camera point
    }

    /// <summary>An enemy was hit: it turns on the attacker (aggressive modes) or runs away (peaceful).</summary>
    void Provoke(Unit enemy, long byUnit, int byNet, double fromX, double fromZ)
    {
        var c = CombatOf(enemy);
        if (!CombatRules.Aggressive(EnemyMode) && !InCaveSpace(enemy.X, enemy.Z)) // 0.16: cave monsters fight back
        {
            c.FleeFromX = fromX;
            c.FleeFromZ = fromZ;
            c.FleeUntil = _combatClock + 6;
            return;
        }
        if ((c.TargetUnit != 0 || c.TargetNet != 0) && c.TargetUnit == byUnit && c.TargetNet == byNet)
        {
            c.TargetHitAt = c.LastReach = _combatClock; // still at it: it does not let go of him
            return;
        }
        if ((c.TargetUnit != 0 || c.TargetNet != 0) && !SwitchesTo49(enemy, c, byUnit, byNet, fromX, fromZ)) return;
        if (byUnit != 0 && !FlightRules.CanHit(enemy, Units.Get(byUnit))) return; // 0.46: it cannot reach a drone: goes on with what it does
        if (c.TargetUnit != 0 || c.TargetNet != 0) TargetsSwitched++;
        SetTarget49(c, byUnit, byNet);
        c.TargetHitAt = _combatClock;
        c.IgnoreUntil = double.NegativeInfinity; // 0.52.1: whoever hits it is not left alone
        c.HasChase = false;
        c.Returning = false;
    }

    // ---------------------------------------------------------------- stepping (called from StepUnit)

    /// <summary>Walking speed factor of the combat orders (enemies run at their kind's speed, wander slower).</summary>
    double CombatSpeed(Unit u)
    {
        if (MilitaryRules.IsSoldier(u)) return MilitaryRules.Get(u.Kind).Speed * LeaderSpeed(u); // 0.30 military; 0.45: "Angriff!" of the hero
        if (u.Order == UnitOrder.Flee) return 1.15;
        if (u.Order != UnitOrder.Roam) return 1.0;
        var k = EnemyDatabase.Get(u.Kind);
        if (k == null) return 1.0;
        return _combat.TryGetValue(u.Id, out var c) && c.Running ? k.Speed : k.Speed * k.WanderSpeed;
    }

    void CombatStep(Unit u, UnitBrain b, double dt)
    {
        var c = CombatOf(u);
        if (c.Cooldown > 0) c.Cooldown -= dt;
        switch (u.Order)
        {
            case UnitOrder.Attack:
                WorkerAttackStep(u, b, c, dt);
                break;
            case UnitOrder.Flee:
                FleeStep(u, b, c, dt);
                break;
            default:
                EnemyStep(u, b, c, dt);
                break;
        }
    }

    void WorkerAttackStep(Unit u, UnitBrain b, CombatState c, double dt)
    {
        var t = Units.Get(u.Target);
        if (t == null || !CombatRules.IsHostile(t) || _unitCoarseMode)
        {
            AttackEnded(u); // target gone: the next one close by; far from every player (no fights in the coarse simulation): idle
            return;
        }
        double d = Dist(u.X, u.Z, t.X, t.Z);
        if (d > CombatRules.WorkerChaseLimit)
        {
            AttackEnded(u, t.Id);
            return;
        }
        (u.GoalX, u.GoalZ) = (t.X, t.Z); // where the order ends when it dies
        double reach = CombatRules.WorkerReach + UnitRules.Radius + CombatRules.RadiusOf(t);
        if (d <= reach)
        {
            StopWalking(b);
            c.HasChase = false;
            u.Activity = UnitActivity.Work;
            Face(u, t.X - u.X, t.Z - u.Z);
            if (c.Cooldown <= 0 && !BlowPending(u.Id))
            {
                c.Cooldown = CombatRules.WorkerAttackSeconds;
                StartBlow(u, t, CombatRules.WorkerBlow(u), reach, UnitStrikeRules.WorkerWindup, soldier: false, ranged: false); // 0.33: lands when the swing hits (GameAuthority.Blows.cs)
            }
            return;
        }
        Chase(u, b, c, t.X, t.Z, reach, dt);
    }

    void FleeStep(Unit u, UnitBrain b, CombatState c, double dt)
    {
        if (u.Want != "alarm")
        {
            SafeFleeStep(u, b, c, dt); // 0.36: to a shelter away from the danger, back after 30 quiet seconds (GameAuthority.WorkerSafety.cs)
            return;
        }
        var tc = NearestTownCentre(u.Team, u.X, u.Z);
        if (tc == null)
        {
            if (u.Want != "alarm" && CombatRules.Fraction(u) >= CombatRules.WorkerHealed) SetIdle(u);
            else u.Activity = UnitActivity.Idle;
            return;
        }
        var f = tc.GetFootprint();
        // 0.39: in front of the entrance (before: any side, spread all around it); a unit that finds no way there stays where it is near.
        int turn = DoorOf(tc)?.Rotation ?? tc.Rotation;
        var (sx, sz) = EntranceRules.ShelterSpot(f, turn, u.Id);
        if (f.DistanceTo(u.X, u.Z) <= CombatRules.ShelterRadius && (UsesSide(u, tc) || Dist(u.X, u.Z, sx, sz) <= 0.8))
        {
            StopWalking(b);
            u.Activity = UnitActivity.Idle;
            if (u.Want != "alarm" && CombatRules.Fraction(u) >= CombatRules.WorkerHealed) SetIdle(u);
            return;
        }
        c.Running = true;
        if (Walk(u, b, sx, sz, 0.6, dt) == WalkResult.Failed)
        {
            UseAnySide(b, tc);
            b.Wait = 1.0;
        }
    }

    void EnemyStep(Unit u, UnitBrain b, CombatState c, double dt)
    {
        var kind = EnemyDatabase.Get(u.Kind);
        if (kind == null) return;
        if (c.StrikeLeft >= 0) // 0.32: an attack under way lands when the swing comes down
        {
            c.StrikeLeft -= dt;
            if (_unitCoarseMode && c.StrikeBuilding == 0) c.StrikeLeft = -1; // far from every player: no fights (sieges go on, roughly)
            else if (c.StrikeLeft <= 0 || _unitCoarseMode)
            {
                c.StrikeLeft = -1;
                ResolveStrike(u, c, kind);
            }
        }
        if (BossBusy(u)) // 0.40: stands still during a special attack (GameAuthority.Caves.cs)
        {
            StopWalking(b);
            c.HasChase = false;
            u.Activity = UnitActivity.Work;
            return;
        }
        bool raiding = Raiding(u, out double rx, out double rz);
        double hx = raiding ? rx : u.AnchorX, hz = raiding ? rz : u.AnchorZ;
        double leash = kind.Leash + (raiding ? 30 : 0);
        if (_unitCoarseMode)
        {
            // Far from every player: no targets, no fights; wander or walk the raid.
            c.TargetUnit = 0;
            c.TargetNet = 0;
            c.Running = raiding;
            if (raiding && SiegeStep(u, b, c, kind, dt)) return; // 0.14: walls and buildings, roughly (GameAuthority.Defense.cs)
            if (PortalSiegeStep(u, b, c, kind, hx, hz, leash, dt)) return; // 0.37: portals near bandits; 0.38: hostile raiders, wolves (GameAuthority.PortalHost50.cs)
            WanderStep(u, b, c, kind, hx, hz, raiding ? 8 : kind.WanderRadius, dt);
            return;
        }
        if (kind.Siege) // 0.33: a ram only breaks buildings of the raided village (never units or heroes)
        {
            c.TargetUnit = 0;
            c.TargetNet = 0;
            c.Running = raiding;
            if (raiding && SiegeStep(u, b, c, kind, dt)) return;
            WanderStep(u, b, c, kind, hx, hz, raiding ? 8 : kind.WanderRadius, dt);
            return;
        }
        bool aggressive = !c.Coward && CombatRules.Aggressive(EnemyMode) || InCaveSpace(u.X, u.Z); // 0.16: cave monsters always fight
        c.Scan -= dt;
        if (!aggressive)
        {
            if (c.Scan <= 0)
            {
                c.Scan = 0.5;
                if (NearestThreat(u, kind.FleeDistance, out double fx, out double fz))
                {
                    c.FleeFromX = fx;
                    c.FleeFromZ = fz;
                    c.FleeUntil = Math.Max(c.FleeUntil, _combatClock + 2);
                }
            }
            if (_combatClock < c.FleeUntil)
            {
                // Run away from the threat (a point 10 m further along the line).
                double dx = u.X - c.FleeFromX, dz = u.Z - c.FleeFromZ, d = Math.Max(0.1, Math.Sqrt(dx * dx + dz * dz));
                c.Running = true;
                if (Walk(u, b, u.X + dx / d * 10, u.Z + dz / d * 10, 1.0, dt) == WalkResult.Failed) c.FleeUntil = _combatClock;
                return;
            }
            c.Running = false;
            WanderStep(u, b, c, kind, hx, hz, kind.WanderRadius, dt);
            return;
        }
        if (c.Scan <= 0)
        {
            c.Scan = 0.5;
            if (c.TargetUnit == 0 && c.TargetNet == 0 && !c.Returning) Acquire(u, c, kind, hx, hz, leash);
        }
        if (TargetOf(c, out double tx, out double tz, out float tr, out Unit tu, out Player tp, out int tnet))
        {
            bool angry = _combatClock - c.TargetHitAt < TargetRules49.AngrySeconds; // 0.52.1: not home at once when hit from outside the leash
            if (!CombatRules.WithinLeash(hx, hz, tx, tz, angry ? leash + TargetRules49.AngryLeash : leash))
            {
                // Out of the leash: back home (and heal there).
                c.TargetUnit = 0;
                c.TargetNet = 0;
                c.Returning = true;
                c.HasChase = false;
            }
            else
            {
                double reach = EnemyReach(u, kind, tr); // 0.33: bandit archers shoot from afar (GameAuthority.Warbands.cs)
                double d = Dist(u.X, u.Z, tx, tz);
                c.Running = true;
                bool blocked = kind.Range > 0 && d <= reach && !FlightRules.Over(u, tu) && ShotBlockedFor(u.Id, u.X, u.Z, tx, tz, u.Up, TargetUp(c)); // 0.36: a wall in the way: close in instead
                if (blocked) reach = kind.Reach + kind.Radius + tr;
                if (d <= reach && !blocked && !(kind.Range <= 0 && HeightGap(u.X, u.Z, tx, tz, u.Up, TargetUp(c)))) // 0.37: no melee up onto a wall walk
                {
                    StopWalking(b);
                    c.HasChase = false;
                    c.LastReach = _combatClock; // 0.49
                    u.Activity = UnitActivity.Work;
                    Face(u, tx - u.X, tz - u.Z);
                    if (c.Cooldown <= 0 && c.StrikeLeft < 0)
                    {
                        c.Cooldown = kind.AttackSeconds;
                        StartStrike(u, c, kind, tu?.Id ?? 0, tu == null ? tnet : 0, 0); // 0.32: the damage follows when the swing hits
                    }
                    return;
                }
                if (GivesUpChase49(c, raiding)) return; // 0.49: goes on with the raid
                if (c.Cooldown < 0.2) c.Cooldown = 0.2; // a short pause after closing in (0.32: the swing's wind-up follows)
                Chase(u, b, c, tx, tz, reach, dt);
                return;
            }
        }
        if (raiding && SiegeStep(u, b, c, kind, dt)) // 0.14: walls, gates and buildings of the raided village (GameAuthority.Defense.cs)
        {
            c.Returning = false;
            return;
        }
        if (!c.Returning && PortalSiegeStep(u, b, c, kind, hx, hz, leash, dt)) return; // 0.37: portals near bandits; 0.38: hostile raiders, wolves (GameAuthority.PortalHost50.cs)
        if (c.Returning)
        {
            c.Running = false;
            var way = Walk(u, b, hx, hz, 2.0, dt);
            if (way != WalkResult.Walking)
            {
                c.Returning = false;
                // 0.52.1: healed only near home and out of the fight (below). Before, one that could not move on (no way home, or no way
                // to whoever shot at it from a safe place) was at full health again at once.
                c.HealsSoon = u.Damage > 0;
            }
            return;
        }
        // Came home while the last blow was fresh: healed once the fight is over for RegenDelay seconds.
        if (c.HealsSoon && !raiding && _combatClock - c.LastHurt >= CombatRules.RegenDelay && Dist(u.X, u.Z, hx, hz) <= kind.WanderRadius + 2)
        {
            c.HealsSoon = false;
            if (u.Damage > 0) { u.Damage = 0; Mark(u); }
        }
        c.Running = raiding && Dist(u.X, u.Z, hx, hz) > 10;
        WanderStep(u, b, c, kind, hx, hz, raiding ? 8 : kind.WanderRadius, dt);
    }

    /// <summary>0.32: an enemy starts an attack on a unit, a hero or a building; the players near see the swing start.</summary>
    void StartStrike(Unit u, CombatState c, EnemyKindDef kind, long unit, int net, long building)
    {
        float windup = CombatRules.WindupSeconds(kind);
        c.StrikeLeft = windup;
        c.StrikeUnit = unit;
        c.StrikeNet = net;
        c.StrikeBuilding = building;
        StrikesStarted++;
        if (_unitCoarseMode)
        {
            // Far from every player (one step a second, nobody watching): a siege blow lands at once.
            c.StrikeLeft = -1;
            if (building != 0) ResolveStrike(u, c, kind);
            return;
        }
        if (Sink == null) return;
        var e = new UnitStrikeEvent(u.Id, windup);
        foreach (var (netId, p) in _players)
            if (PlayerSees(netId, p, u.X, u.Z, CombatRules.HitEventRadius) || netId == net) Sink.Send(netId, e); // 0.37: or near the camera point
    }

    /// <summary>0.32: the swing comes down: damage if the target is still there and within reach (plus a little slack).</summary>
    void ResolveStrike(Unit u, CombatState c, EnemyKindDef kind)
    {
        float dmg = kind.Damage * EnemyDatabase.Mode(EnemyMode).Damage * CaveDamageFactor(u); // 0.45: stronger in far caves
        if (c.StrikeBuilding != 0)
        {
            var bld = Buildings.Get(c.StrikeBuilding);
            if (bld == null || bld.GetFootprint().DistanceTo(u.X, u.Z) > kind.Reach + kind.Radius + 0.3 + CombatRules.StrikeSlack) { StrikesMissed++; return; }
            if (kind.BuildingDamage > 0) dmg = kind.BuildingDamage * EnemyDatabase.Mode(EnemyMode).Damage; // 0.33: the ram
            if (kind.Siege) RamBlows++;
            HurtBuilding(bld, dmg, u.Id);
            return;
        }
        if (c.StrikeUnit != 0)
        {
            var t = Units.Get(c.StrikeUnit);
            if (t == null || t.Activity == UnitActivity.Inside
                || Dist(u.X, u.Z, t.X, t.Z) > EnemyReach(u, kind, CombatRules.RadiusOf(t)) + CombatRules.StrikeSlack) { StrikesMissed++; return; }
            if (kind.Range > 0) // 0.33: the bandit archer's arrow; 0.36: no shot through walls, the damage lands when it arrives
            {
                if (ShotBlocked(u, t)) { StrikesMissed++; CountBlocked(); return; }
                var (ax, az, flight) = AimAtUnit(u.X, u.Z, t);
                SendEnemyArrow(u, t.Id, ax, az);
                long by = u.Id;
                LaunchAtUnit(t, ax, az, flight, hit => HurtUnit(hit, dmg, by, 0));
                return;
            }
            HurtUnit(t, dmg, u.Id, 0);
            return;
        }
        if (c.StrikeNet != 0)
        {
            if (!_players.TryGetValue(c.StrikeNet, out var p) || p.Swimming || p.Vitals.Health <= 0 || HeroIsDown(c.StrikeNet)
                || Dist(u.X, u.Z, p.X, p.Z) > EnemyReach(u, kind, (float)PlayerRadius) + CombatRules.StrikeSlack) { StrikesMissed++; return; }
            if (kind.Range > 0) // 0.36: aimed where the hero walks to; turning away dodges it
            {
                if (!FlightRules.Flies(u) && ShotBlocked(u.X, u.Z, p.X, p.Z, u.Up, p.Up)) { StrikesMissed++; CountBlocked(); return; }
                var (ax, az, flight) = AimAtHero(u.X, u.Z, c.StrikeNet, p);
                SendEnemyArrow(u, 0, ax, az);
                int net = c.StrikeNet;
                LaunchAtHero(net, ax, az, flight, hit => HurtHero(net, hit, dmg, u));
                return;
            }
            HurtHero(c.StrikeNet, p, dmg, u);
        }
    }

    /// <summary>0.32: enemy attacks started, and those that came down on nothing (target gone or out of reach) (tests, logs).</summary>
    public int StrikesStarted { get; private set; }
    public int StrikesMissed { get; private set; }

    void WanderStep(Unit u, UnitBrain b, CombatState c, EnemyKindDef kind, double hx, double hz, double radius, double dt)
    {
        c.Wander -= dt;
        bool far = Dist(u.X, u.Z, hx, hz) > radius + 4;
        if (c.Wander <= 0 || (far && Dist(u.GoalX, u.GoalZ, hx, hz) > radius + 1))
        {
            var rng = CombatRng;
            c.Wander = 5 + rng.NextDouble() * 9;
            double a = rng.NextDouble() * Math.Tau, r = Math.Sqrt(rng.NextDouble()) * radius;
            u.GoalX = hx + Math.Cos(a) * r;
            u.GoalZ = hz + Math.Sin(a) * r;
        }
        if (b.Wait > 0)
        {
            u.Activity = UnitActivity.Idle;
            return;
        }
        var res = Walk(u, b, u.GoalX, u.GoalZ, 0.6, dt);
        if (res != WalkResult.Walking)
        {
            b.Wait = 1.0 + CombatRng.NextDouble() * 2; // sniff around a little
            if (res == WalkResult.Failed) c.Wander = 0;
        }
    }

    /// <summary>Closes in on a moving target: straight when close and clear, else along a path to a goal that follows the target in steps.</summary>
    void Chase(Unit u, UnitBrain b, CombatState c, double tx, double tz, double reach, double dt)
    {
        double d = Dist(u.X, u.Z, tx, tz);
        if (d < 8 && !FlightRules.Flies(u) && ClearLine(u.X, u.Z, tx, tz))
        {
            StopWalking(b);
            c.HasChase = false;
            double step = Math.Min(UnitRules.Speed * SpeedOf(u) * dt, Math.Max(0, d - reach * 0.85));
            u.X += (tx - u.X) / d * step;
            u.Z += (tz - u.Z) / d * step;
            Face(u, tx - u.X, tz - u.Z);
            u.Activity = UnitActivity.Walk;
            return;
        }
        if (!c.HasChase || Dist(c.ChaseX, c.ChaseZ, tx, tz) > 2.5)
        {
            c.ChaseX = tx;
            c.ChaseZ = tz;
            c.HasChase = true;
        }
        if (Walk(u, b, c.ChaseX, c.ChaseZ, reach * 0.8, dt) == WalkResult.Failed)
        {
            // Unreachable (water, cliff): give up.
            c.HasChase = false;
            if (u.Order == UnitOrder.Attack) AttackEnded(u, u.Target);
            else
            {
                c.TargetUnit = 0;
                c.TargetNet = 0;
                c.Returning = true;
            }
        }
    }

    bool ClearLine(double ax, double az, double bx, double bz)
    {
        double d = Dist(ax, az, bx, bz);
        int n = Math.Max(1, (int)Math.Ceiling(d / 0.6));
        for (int i = 1; i < n; i++)
        {
            double t = (double)i / n, x = ax + (bx - ax) * t, z = az + (bz - az) * t;
            if (ObstacleAt(x, z, UnitRules.Radius)) return false;
        }
        foreach (var bl in Buildings.All)
        {
            var f = bl.GetFootprint();
            if (f.DistanceTo((ax + bx) * 0.5, (az + bz) * 0.5) > d * 0.5 + 1) continue;
            if (LevelRules.IsWalkable(BuildingDatabase.Get(bl.Def))) continue;
            for (int i = 1; i < n; i++)
            {
                double t = (double)i / n;
                if (f.DistanceTo(ax + (bx - ax) * t, az + (bz - az) * t) < UnitRules.Radius) return false;
            }
        }
        return true;
    }

    /// <summary>Where the current target is; false (and the target cleared) if it is gone or dead.</summary>
    bool TargetOf(CombatState c, out double x, out double z, out float radius, out Unit unit, out Player player, out int netId)
    {
        x = z = 0;
        radius = 0;
        unit = null;
        player = null;
        netId = 0;
        if (c.TargetUnit != 0)
        {
            var t = Units.Get(c.TargetUnit);
            if (t == null || t.Activity == UnitActivity.Inside)
            {
                c.TargetUnit = 0;
                return false;
            }
            (x, z, radius, unit) = (t.X, t.Z, CombatRules.RadiusOf(t), t);
            return true;
        }
        if (c.TargetNet != 0)
        {
            if (!_players.TryGetValue(c.TargetNet, out var p) || p.Swimming || p.Vitals.Health <= 0 || HeroIsDown(c.TargetNet) || HeroProtected(c.TargetNet))
            {
                c.TargetNet = 0;
                return false;
            }
            (x, z, radius, player, netId) = (p.X, p.Z, (float)PlayerRadius, p, c.TargetNet);
            return true;
        }
        return false;
    }

    /// <summary>The nearest hero or worker within the aggro radius (and within the leash of home) becomes the target.</summary>
    void Acquire(Unit u, CombatState c, EnemyKindDef kind, double hx, double hz, double leash)
    {
        double night = Clock?.Night ?? 0;
        double aggro = (kind.AggroDay + (kind.AggroNight - kind.AggroDay) * night) * SightFactor(u.X, u.Z); // 0.19: fog shortens the sight
        double best = aggro;
        int bestNet = 0;
        Unit bestUnit = null;
        foreach (var (netId, p) in _players)
        {
            if (p.Swimming || p.Vitals.Health <= 0 || HeroIsDown(netId) || HeroProtected(netId) || GuardSpares(u, TeamOf(netId)) || Ignored49(c, 0, netId)) continue; // 0.36: protected heroes are left alone; 0.49: and who got away
            double d = Dist(u.X, u.Z, p.X, p.Z);
            if (d < best && CombatRules.WithinLeash(hx, hz, p.X, p.Z, leash) && !BehindWalls(u, p.X, p.Z)) // 0.14
            {
                best = d;
                bestNet = netId;
            }
        }
        foreach (var w in WorkersNear(u.X, u.Z, aggro))
        {
            double d = Dist(u.X, u.Z, w.X, w.Z);
            if (d < best && !Ignored49(c, w.Id, 0) && FlightRules.CanHit(u, w) && !GuardSpares(u, w.Team) && CombatRules.WithinLeash(hx, hz, w.X, w.Z, leash) && !BehindWalls(u, w.X, w.Z)) // 0.14
            {
                best = d;
                bestUnit = w;
                bestNet = 0;
            }
        }
        if (bestUnit == null && bestNet == 0) return;
        SetTarget49(c, bestUnit?.Id ?? 0, bestUnit == null ? bestNet : 0);
        c.HasChase = false;
        NoticeAttack(u, kind, bestUnit != null ? ClanOfUnit(bestUnit) : TeamOf(bestNet)); // 0.43: only the attacked clan
    }

    /// <summary>"Wölfe greifen an!" to the attacked clan, at most once a minute per kind and clan.</summary>
    void NoticeAttack(Unit u, EnemyKindDef kind, int team)
    {
        string key = $"{kind.Id}:{team}";
        if (_attackNotice.TryGetValue(key, out double last) && _combatClock - last < 60) return;
        _attackNotice[key] = _combatClock;
        if (_caveOfUnit.ContainsKey(u.Id))
        {
            NoticeCave49(u, kind); // only to the heroes in the cave: nobody attacks the clan
            return;
        }
        ClanNotice(team, ThreatRules.AttackText(kind, PackAround49(u)), topic: WarningRules.KindAttack, x: u.X, z: u.Z); // 0.49: "Ein Höhlentroll greift an!"
    }

    bool NearestThreat(Unit u, double radius, out double x, out double z)
    {
        x = z = 0;
        double best = radius;
        bool found = false;
        foreach (var p in _players.Values)
        {
            double d = Dist(u.X, u.Z, p.X, p.Z);
            if (d < best)
            {
                (best, x, z, found) = (d, p.X, p.Z, true);
            }
        }
        foreach (var w in WorkersNear(u.X, u.Z, radius))
        {
            double d = Dist(u.X, u.Z, w.X, w.Z);
            if (d < best)
            {
                (best, x, z, found) = (d, w.X, w.Z, true);
            }
        }
        return found;
    }

    // Workers in 16 m cells, rebuilt at most twice a second while enemies look for targets (0.47: UnitGrid, no allocations).
    readonly UnitGrid _workerGrid = new(WorkerCell);
    double _workerGridTime = double.NegativeInfinity;
    const double WorkerCell = 16;

    UnitGrid.Query WorkersNear(double x, double z, double radius)
    {
        if (_combatClock - _workerGridTime >= 0.5 || _combatClock < _workerGridTime)
        {
            _workerGridTime = _combatClock;
            _workerGrid.Begin();
            foreach (var b in SimList())
            {
                var w = b.Unit;
                if (b.Coarse || !(w.Kind == UnitRules.Worker || MilitaryRules.IsSoldier(w)) || CombatRules.IsHostile(w) || w.Activity == UnitActivity.Inside) continue; // 0.30: enemies notice soldiers too
                _workerGrid.Add(w);
            }
            _workerGrid.End();
        }
        return _workerGrid.Near(x, z, radius, Units); // only units still in the store
    }

    /// <summary>An attacker of a raid (WarbandRules.Raids) goes for the town centre of its colony while the raid lasts. Aggressive modes only.</summary>
    bool Raiding(Unit u, out double x, out double z)
    {
        x = z = 0;
        if (!CombatRules.Aggressive(EnemyMode) || !WarbandRules.Raids(u, Changes.Now) || RaidCentre(u) is not { } tc || RaidPaused(u, tc)) return false; // 0.43: the clan is offline (GameAuthority.Combat43.cs)
        var f = tc.GetFootprint();
        (x, z) = (f.CenterX, f.CenterZ);
        return true;
    }

    /// <summary>0.40: the nearest town centre that bandits living at (x, z) reach on foot, or null.</summary>
    Building RaidTarget(double x, double z)
    {
        var near = NearestTownCentre(VillageRules.DefaultTeam, x, z, anyTeam: true);
        if (near == null || Reach == null) return near;
        bool Walk(Building b)
        {
            var f = b.GetFootprint();
            return OnFoot(x, z, f.CenterX, f.CenterZ);
        }
        if (Walk(near)) return near;
        return Buildings.All.Where(b => b != near && b.Def == VillageRules.TownCenter && b.Construction == null)
            .OrderBy(b => b.GetFootprint().DistanceTo(x, z)).FirstOrDefault(Walk);
    }

    Building NearestTownCentre(int team, double x, double z, bool anyTeam = false)
    {
        Building best = null;
        double bestD = double.MaxValue;
        foreach (var b in Buildings.All)
        {
            if (b.Def != VillageRules.TownCenter || b.Construction != null) continue;
            if (!anyTeam && VillageRules.TeamOf(b) != team) continue;
            double d = b.GetFootprint().DistanceTo(x, z);
            if (d < bestD)
            {
                bestD = d;
                best = b;
            }
        }
        return best;
    }

    // ---------------------------------------------------------------- time: regeneration and spawning

    void TickCombat(double dt)
    {
        _combatClock += dt;
        TickBlows(dt); // 0.33: blows of workers and soldiers land after their wind-up (GameAuthority.Blows.cs)
        TickCatapults(dt); // 0.45: stones leave the arm (GameAuthority.Siege45.cs)
        TickProjectiles(dt); // 0.36: arrows hurt when they arrive (GameAuthority.Projectiles.cs)
        _regenTimer += dt;
        if (_regenTimer >= 1.0)
        {
            _regenTimer = 0;
            Regenerate();
        }
        TickRaids(dt); // raids: warning, arrival, going home (GameAuthority.Raids.cs)
        TickThreat44(dt); // 0.44: the clans' threat lines (GameAuthority.Threat44.cs)
        _spawnTimer += dt;
        if (_spawnTimer < EnemyDatabase.Spawn.IntervalSeconds) return;
        _spawnTimer = 0;
        if (EnemySpawning && EnemyMode != EnemyMode.Off && _players.Count > 0) SpawnRound();
    }

    readonly List<long> _regenDone = new();

    void Regenerate()
    {
        if (_hurt.Count == 0) return;
        _regenDone.Clear();
        foreach (long id in _hurt)
        {
            var u = Units.Get(id);
            if (u == null || u.Damage <= 0)
            {
                _regenDone.Add(id);
                continue;
            }
            if (CombatRules.IsHostile(u)) continue; // enemies heal when they get home
            var c = CombatOf(u);
            if (_combatClock - c.LastHurt < CombatRules.RegenDelay) continue;
            c.Regen += 1.0;
            if (c.Regen < CombatRules.RegenStep) continue;
            c.Regen = 0;
            bool sheltered = u.Order == UnitOrder.Flee && u.Activity != UnitActivity.Walk;
            float amount = CombatRules.RegenAmount * (sheltered ? 3f : 1f);
            u.Damage = Math.Max(0f, u.Damage - amount);
            _unitsDirty.Add(u.Id);
            if (u.Damage <= 0) _regenDone.Add(id);
        }
        foreach (long id in _regenDone) _hurt.Remove(id);
    }

    /// <summary>One round of the spawn rules (EnemyDatabase.Spawn, the world option's caps): wolf packs near heroes in forests, bandit camps far from villages; far wolves vanish.</summary>
    void SpawnRound()
    {
        var rules = EnemyDatabase.Spawn;
        var mode = EnemyDatabase.Mode(EnemyMode);
        var rng = CombatRng;
        bool night = (Clock?.Night ?? 0) > 0.5;
        int total = 0;
        var wolves = new Dictionary<(long, long), int>();
        var camps = new List<(double X, double Z)>();
        var gone = new List<long>();
        foreach (var u in Units.All)
        {
            if (!CombatRules.IsHostile(u)) continue;
            total++;
            if (u.Kind == CombatRules.Wolf)
            {
                if (!NearAnyPlayer(u.X, u.Z, rules.DespawnDistance)) gone.Add(u.Id);
                var r = CombatRules.RegionOf(u.AnchorX, u.AnchorZ, rules.RegionSize); // by home: wandering does not move a wolf between caps
                wolves[r] = wolves.GetValueOrDefault(r) + 1;
            }
            else if (u.Kind == CombatRules.Bandit && !camps.Any(cp => Dist(cp.X, cp.Z, u.AnchorX, u.AnchorZ) < 5)) camps.Add((u.AnchorX, u.AnchorZ));
        }
        foreach (var lc in LivingCamps()) // 0.34: a camp whose bandits are gone still stands (GameAuthority.Conquest.cs)
            if (!camps.Any(cp => Dist(cp.X, cp.Z, lc.X, lc.Z) < 5)) camps.Add((lc.X, lc.Z));
        foreach (long id in gone)
        {
            _combat.Remove(id);
            RemoveUnit(id);
            total--;
        }
        var buildings = Buildings.All.Select(b =>
        {
            var f = b.GetFootprint();
            return (f.CenterX, f.CenterZ, b.Def == VillageRules.TownCenter);
        }).ToList();
        float Ground(double x, double z) => GroundAt?.Invoke(x, z) ?? 1f;
        // Wolf packs near heroes, in forests.
        int cap = CombatRules.WolfCap(EnemyMode, night);
        foreach (var p in _players.Values.ToList())
        {
            if (total >= mode.MaxEnemies) break;
            if (rng.NextDouble() > (night ? rules.WolfChanceNight : rules.WolfChanceDay)) continue;
            for (int attempt = 0; attempt < 6; attempt++)
            {
                double a = rng.NextDouble() * Math.Tau, d = rules.MinDistance + rng.NextDouble() * (rules.MaxDistance - rules.MinDistance);
                double x = p.X + Math.Cos(a) * d, z = p.Z + Math.Sin(a) * d;
                if (!CombatRules.SpawnAllowed(x, z, Changes.Now, buildings, Ground(x, z), WaterLevel, rules)) continue;
                if (_players.Values.Any(o => Dist(o.X, o.Z, x, z) < rules.MinDistance)) continue;
                if (!SpawnClear(x, z)) continue; // 0.42: out of sight of every hero, camera point and building (GameAuthority.SpawnSafety.cs)
                if (Ground(p.X, p.Z) > WaterLevel && !OnFoot(x, z, p.X, p.Z)) continue; // 0.40: not across the water
                var biome = BiomeHere(x, z);
                if (!BiomeRules.Wolves(biome)) continue;
                int trees = Nodes.Near(x, z, rules.ForestRadius).Count(n => n.Id.Kind == ResourceKind.Tree && !Changes.IsDepleted(n.Id));
                if (trees < rules.ForestTrees * BiomeRules.WolfCoverFactor(biome)) continue;
                var region = CombatRules.RegionOf(x, z, rules.RegionSize);
                int pack = rules.PackMin + rng.Next(Math.Max(1, rules.PackMax - rules.PackMin + 1));
                pack = Math.Min(pack, cap - wolves.GetValueOrDefault(region));
                if (pack <= 0) break;
                for (int i = 0; i < pack; i++) SpawnEnemy(CombatRules.Wolf, x + (i % 2) * 1.5, z + (i / 2) * 1.5, x, z);
                wolves[region] = wolves.GetValueOrDefault(region) + pack;
                total += pack;
                break;
            }
        }
        total += RefillCamps(rng, rules, total, mode.MaxEnemies); // 0.34: empty camps fill up again until destroyed
        // Bandit camps far from the villages.
        if (camps.Count < CombatRules.CampCap(EnemyMode) && total < mode.MaxEnemies && rng.NextDouble() < rules.CampChance)
        {
            var tcs = Buildings.All.Where(b => b.Def == VillageRules.TownCenter && b.Construction == null).ToList();
            if (tcs.Count > 0)
            {
                var tc = tcs[rng.Next(tcs.Count)].GetFootprint();
                (double X, double Z)? overSea = null; // 0.40: a place on another island (its warbands come by boat) when there is none to walk from
                const int attempts = 8;
                for (int attempt = 0; attempt <= attempts; attempt++)
                {
                    if (attempt == attempts && overSea == null) break;
                    double a = rng.NextDouble() * Math.Tau, d = rules.CampDistanceMin + rng.NextDouble() * (rules.CampDistanceMax - rules.CampDistanceMin);
                    double x = tc.CenterX + Math.Cos(a) * d, z = tc.CenterZ + Math.Sin(a) * d;
                    if (attempt == attempts) (x, z) = overSea.Value;
                    if (!CombatRules.SpawnAllowed(x, z, Changes.Now, buildings, Ground(x, z), WaterLevel, rules)) continue;
                    if (buildings.Any(bl => bl.Item3 && Dist(bl.Item1, bl.Item2, x, z) < rules.CampDistanceMin)) continue;
                    if (camps.Any(cp => Dist(cp.X, cp.Z, x, z) < 250) || _players.Values.Any(o => Dist(o.X, o.Z, x, z) < rules.MinDistance)) continue;
                    if (!SpawnClear(x, z)) continue; // 0.42: not beside an outpost, a mine or a hero
                    if (!ConquestRules.CampAllowed(CampList, x, z, Changes.Now)) break; // 0.34: not at a ruin, none for a while after a destruction
                    if (attempt < attempts && !OnFoot(x, z, tc.CenterX, tc.CenterZ)) // 0.40
                    {
                        overSea ??= (x, z);
                        continue;
                    }
                    int n = rules.CampMin + rng.Next(Math.Max(1, rules.CampMax - rules.CampMin + 1));
                    for (int i = 0; i < n; i++)
                    {
                        var (ox, oz) = UnitRules.FormationOffset(i, n);
                        SpawnEnemy(CombatRules.Bandit, x + ox * 2, z + oz * 2, x, z);
                    }
                    RegisterCamp(x, z); // 0.34: the camp itself (tents, palisade; GameAuthority.Conquest.cs)
                    break;
                }
            }
        }
    }
}
