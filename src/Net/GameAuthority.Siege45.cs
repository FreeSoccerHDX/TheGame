using System;
using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.45 the Katapult on the authority (rules: src/Game/Siege45.cs; numbers: data/troops.json).
// - Order Build on a building of a clan at war, a bandit camp or a settlement at war: it drives to a spot in range (never
//   closer than MinRange), and throws a stone every AttackSeconds. Order Attack on a unit: the same at the unit.
// - Idle with the stance Angreifen it throws at such buildings in its range, then at enemies; it does not drive to them.
// - The throw: UnitStrikeEvent (the arm moves), after CatapultRules.WindupSeconds the stone leaves (StoneThrowEvent), and
//   it hurts when it lands (GameAuthority.Projectiles.cs). War and peace are checked again at that moment.
// - A wall or gate in the line: one it may attack takes the stone, behind any other one the target is out of reach.
// Far from every player it only drives. Stones in the air and throws in progress are not saved (under 4 seconds).
public sealed partial class GameAuthority
{
    sealed class CatapultThrow
    {
        public Unit Unit;
        public UnitStore Store;
        public double Left, AimX, AimZ;
        /// <summary>The building (id) or siege target (ConquestRules) the stone is for; 0 = only the ground there.</summary>
        public long Target;
    }

    readonly List<CatapultThrow> _throws = new();

    /// <summary>Stones thrown, and hits of stones on buildings, camps and settlements (tests, logs).</summary>
    public int StonesThrown { get; private set; }
    public int StoneHits { get; private set; }

    /// <summary>What the stone for a target would meet: the target, an enemy wall in front of it, or nothing (blocked).</summary>
    (bool Free, long Target, double X, double Z) StoneLine(Unit u, long target, Footprint f)
    {
        var (ax, az) = CatapultRules.AimAt(f, u.X, u.Z);
        RefreshLosWalls();
        Footprint? first = null;
        double best = double.MaxValue;
        foreach (var w in _losWalls)
        {
            double d = w.DistanceTo(u.X, u.Z);
            // A second line beside it: a stone does not slip through the seam between two pieces of wall.
            if (d >= best || !LineOfSight.Crosses(w, u.X, u.Z, ax, az) && !LineOfSight.Crosses(w, u.X + 0.15, u.Z + 0.15, ax + 0.15, az + 0.15)) continue;
            best = d;
            first = w;
        }
        if (first is not { } wall) return (true, target, ax, az);
        foreach (var b in Buildings.Near(wall.CenterX, wall.CenterZ, 1))
            if (b.Level == 0 && b.Construction == null && LineOfSight.Blocks(BuildingDatabase.Get(b.Def)) && b.GetFootprint().Equals(wall) && SiegeProblem(u.Team, b) == null)
            {
                var (wx, wz) = CatapultRules.AimAt(wall, u.X, u.Z);
                return (true, b.Id, wx, wz);
            }
        return (false, 0, ax, az);
    }

    /// <summary>One step of a Katapult (true = handled; driving, patrols and fleeing fall through to the other soldiers' steps).</summary>
    bool CatapultStep(Unit u, UnitBrain b, TroopState s, TroopDef def, double dt)
    {
        switch (u.Order)
        {
            case UnitOrder.Build:
                return CatapultBuilding(u, b, s, def, dt);
            case UnitOrder.Attack when !_unitCoarseMode:
            {
                var t = Units.Get(u.Target);
                if (t == null || !IsTroopTarget(u, t) || Dist(u.X, u.Z, t.X, t.Z) > MilitaryRules.OrderedChaseLimit)
                {
                    TroopIdle(u);
                    return true;
                }
                double d = Dist(u.X, u.Z, t.X, t.Z);
                if (d > def.Range || d >= def.MinRange && ShotBlockedFor(u.Id, u.X, u.Z, t.X, t.Z, false, t.Up))
                {
                    if (u.Activity == UnitActivity.Work) Mark(u, () => u.Activity = UnitActivity.Walk);
                    if (Walk(u, b, t.X, t.Z, def.MinRange + 1, dt) != WalkResult.Walking) TroopIdle(u);
                    return true;
                }
                StandAndAim(u, b, t.X, t.Z, d >= def.MinRange); // too close: it waits, helpless
                if (d >= def.MinRange && s.Cooldown <= 0) StartThrow(u, s, def, 0, t.X, t.Z);
                return true;
            }
            case UnitOrder.Idle when !_unitCoarseMode:
                return CatapultIdle(u, b, s, def, dt);
            default:
                return false;
        }
    }

    bool CatapultBuilding(Unit u, UnitBrain b, TroopState s, TroopDef def, double dt)
    {
        Footprint f;
        if (ConquestRules.IsSiegeTarget(u.Target))
        {
            if (!ConquestSpot(u.Team, u.Target, out f, out _)) return false; // ConquestStep picks the next house or ends the order
        }
        else
        {
            var t = Buildings?.Get(u.Target);
            if (t == null || SiegeProblem(u.Team, t) != null)
            {
                var next = t == null && !_unitCoarseMode ? NearStoneTarget(u, def) : null; // it fell: the next one in range
                if (next != null) Mark(u, () => u.Target = next.Id);
                else TroopIdle(u);
                return true;
            }
            f = t.GetFootprint();
        }
        if (s.SpotFor != u.Target) (s.SpotFor, s.SpotTry, s.HasSpot) = (u.Target, 0, false);

        var (free, target, ax, az) = StoneLine(u, u.Target, f);
        double d = Dist(u.X, u.Z, ax, az);
        if (!_unitCoarseMode && free && CatapultRules.InRange(def, d))
        {
            (s.HasSpot, s.SpotTry) = (false, 0);
            StandAndAim(u, b, ax, az, true);
            if (s.Cooldown <= 0) StartThrow(u, s, def, target, ax, az);
            return true;
        }
        // Not from here: drive to a spot in range - close up when an own wall is in the line, back off when it is too near.
        if (!s.HasSpot)
        {
            double away = !free && d <= def.Range ? def.MinRange + 3 : d < def.MinRange ? def.MinRange + CatapultRules.BackOffExtra : def.Range - 1.5;
            (s.SpotX, s.SpotZ) = CatapultRules.SpotAround(ax, az, u.X, u.Z, away, s.SpotTry);
            s.HasSpot = true;
        }
        if (u.Activity == UnitActivity.Work) Mark(u, () => u.Activity = UnitActivity.Walk);
        if (Walk(u, b, s.SpotX, s.SpotZ, 0.6, dt) == WalkResult.Walking) return true;
        if (_unitCoarseMode && Dist(u.X, u.Z, s.SpotX, s.SpotZ) <= 1) return true; // there; it throws when a player comes near
        s.HasSpot = false; // no way there, or no free line from there: the next spot round the target
        if (++s.SpotTry < CatapultRules.SpotTries) return true;
        s.SpotFor = 0;
        TellTeam(u.Team, u.X, u.Z, free ? CatapultRules.TextNoSpot : CatapultRules.TextBlocked);
        TroopIdle(u);
        return true;
    }

    /// <summary>Without an order: throws at what is in range (stance Angreifen), drives back to its post else.</summary>
    bool CatapultIdle(Unit u, UnitBrain b, TroopState s, TroopDef def, double dt)
    {
        if (!MilitaryRules.Holds(u) && Dist(u.X, u.Z, u.AnchorX, u.AnchorZ) > 1.2)
        {
            if (u.Activity == UnitActivity.Work) Mark(u, () => u.Activity = UnitActivity.Walk);
            if (Walk(u, b, u.AnchorX, u.AnchorZ, 0.8, dt) == WalkResult.Failed) Mark(u, () => (u.AnchorX, u.AnchorZ) = (u.X, u.Z));
            return true;
        }
        s.Scan -= dt;
        if (s.Cooldown <= 0 && s.Scan <= 0 && MilitaryRules.StanceOf(u) == TroopStance.Attack)
        {
            s.Scan = 1.0;
            if (NearStoneTarget(u, def) is { } building)
            {
                var (_, target, ax, az) = StoneLine(u, building.Id, building.GetFootprint());
                StandAndAim(u, b, ax, az, true);
                StartThrow(u, s, def, target, ax, az);
                return true;
            }
            Unit best = null;
            double bestD = def.Range;
            foreach (var t in TroopTargetsNear(u.X, u.Z, def.Range))
            {
                double d = Dist(u.X, u.Z, t.X, t.Z);
                if (d < def.MinRange || d >= bestD || !IsTroopTarget(u, t) || ShotBlocked(u.X, u.Z, t.X, t.Z, false, t.Up)) continue;
                (best, bestD) = (t, d);
            }
            if (best != null)
            {
                StandAndAim(u, b, best.X, best.Z, true);
                StartThrow(u, s, def, 0, best.X, best.Z);
                return true;
            }
            if (u.Activity == UnitActivity.Work) Mark(u, () => u.Activity = UnitActivity.Idle);
        }
        StopWalking(b);
        if (u.Activity == UnitActivity.Walk) Mark(u, () => u.Activity = UnitActivity.Idle);
        return true;
    }

    void StandAndAim(Unit u, UnitBrain b, double x, double z, bool work)
    {
        StopWalking(b);
        var activity = work ? UnitActivity.Work : UnitActivity.Idle;
        if (u.Activity != activity) _unitsDirty.Add(u.Id);
        u.Activity = activity;
        Face(u, x - u.X, z - u.Z);
    }

    /// <summary>The nearest building in range that a stone of this catapult would hit (walls, gates, towers first), or null.</summary>
    Building NearStoneTarget(Unit u, TroopDef def)
    {
        if (!PvpEnabled || Buildings == null) return null;
        Building best = null;
        double bestD = double.MaxValue;
        foreach (var b in Buildings.Near(u.X, u.Z, def.Range + 2))
        {
            if (b.Level != 0 || VillageRules.TeamOf(b) == u.Team || SiegeProblem(u.Team, b) != null) continue;
            var bd = BuildingDatabase.Get(b.Def);
            var f = b.GetFootprint(bd);
            var (ax, az) = CatapultRules.AimAt(f, u.X, u.Z);
            double d = Dist(u.X, u.Z, ax, az), rank = bd?.Defense == null ? d + def.Range : d;
            if (rank >= bestD || !CatapultRules.InRange(def, d)) continue;
            var line = StoneLine(u, b.Id, f);
            if (!line.Free || !CatapultRules.InRange(def, Dist(u.X, u.Z, line.X, line.Z))) continue;
            (best, bestD) = (b, rank);
        }
        return best;
    }

    void StartThrow(Unit u, TroopState s, TroopDef def, long target, double x, double z)
    {
        s.Cooldown = def.AttackSeconds;
        SendStrike(u, CatapultRules.WindupSeconds);
        _throws.Add(new CatapultThrow { Unit = u, Store = Units, Left = CatapultRules.WindupSeconds, AimX = x, AimZ = z, Target = target });
    }

    /// <summary>Throws in progress: the stone leaves the arm (from TickCombat).</summary>
    void TickCatapults(double dt)
    {
        for (int i = _throws.Count - 1; i >= 0; i--)
        {
            var t = _throws[i];
            t.Left -= dt;
            if (t.Left > 0) continue;
            _throws.RemoveAt(i);
            var u = t.Unit;
            if (!ReferenceEquals(t.Store, Units) || Units.Get(u.Id) != u || u.Activity != UnitActivity.Work || MilitaryRules.Get(u.Kind) is not { } def) continue; // fell or drove off
            double d = Dist(u.X, u.Z, t.AimX, t.AimZ), flight = CatapultRules.FlightSeconds(d);
            float factor = (float)TroopDamageFactor(u) * (_troopHungry.GetValueOrDefault(u.Team) ? MilitaryRules.HungryDamage : 1f);
            StonesThrown++;
            SendStone(u, t.AimX, t.AimZ, flight);
            ProjectilesLaunched++;
            _projectiles.Add(new Projectile { AimX = t.AimX, AimZ = t.AimZ, Left = flight, Store = Units, Land = () => StoneLands(u, def, factor, t.Target, t.AimX, t.AimZ) });
        }
    }

    void SendStone(Unit u, double x, double z, double flight)
    {
        if (Sink == null) return;
        var e = new StoneThrowEvent(u.Id, Math.Round(u.X, 2), Math.Round(u.Z, 2), Math.Round(x, 2), Math.Round(z, 2), Math.Round(flight, 2));
        foreach (var (id, p) in _players)
            if (PlayerSees(id, p, u.X, u.Z, DefenseRules.EventRadius) || PlayerSees(id, p, x, z, DefenseRules.EventRadius)) Sink.Send(id, e);
    }

    void StoneLands(Unit u, TroopDef def, float factor, long target, double x, double z)
    {
        float blow = def.BuildingDamage * factor;
        if (target != 0 && ConquestRules.IsSiegeTarget(target))
        {
            if (ConquestSpot(u.Team, target, out _, out _))
            {
                StoneHits++;
                if (ConquestRules.IsCampTarget(target, out int campId)) HurtCamp(FactionStates?.Camp(campId), blow, u.Team, u.Id);
                else if (ConquestRules.IsHouseTarget(target, out int site, out int index))
                    HurtSettlement(Settlements?.Get(site), FactionStates?.Get(site), index, blow, u.Team, u.Id);
            }
        }
        else if (target != 0 && Buildings?.Get(target) is { } b && SiegeProblem(u.Team, b) == null)
        {
            StoneHits++;
            bool destroyed = HurtBuilding(b, blow, u.Id);
            MilitaryChanged?.Invoke(FormattableString.Invariant($"catapult #{u.Id} hit #{b.Id} {b.Def} for {blow:0} destroyed={destroyed}"));
        }
        if (def.SplashDamage <= 0 || def.SplashRadius <= 0) return;
        float splash = def.SplashDamage * factor;
        var hurt = new List<Unit>();
        foreach (var t in TroopTargetsNear(x, z, def.SplashRadius + 2))
            if (IsTroopTarget(u, t) && CatapultRules.InSplash(def, x, z, t.X, t.Z, CombatRules.RadiusOf(t))) hurt.Add(t); // never own or allied units
        foreach (var t in hurt)
        {
            if (CombatRules.IsHostile(t)) Provoke(t, u.Id, 0, u.X, u.Z);
            HurtUnit(t, splash, u.Id, 0);
        }
        var heroes = new List<(int Id, Player P)>();
        foreach (int id in _players.Keys)
            if (IsHeroTarget(u, id, out var p) && CatapultRules.InSplash(def, x, z, p.X, p.Z, PlayerRadius)) heroes.Add((id, p));
        foreach (var (id, p) in heroes) HurtHero(id, p, Combat43Rules.HeroBlow(splash), u);
    }

    /// <summary>A short notice to the heroes of a clan who see the spot.</summary>
    void TellTeam(int team, double x, double z, string text)
    {
        foreach (var (id, p) in _players)
            if (TeamOf(id) == team && PlayerSees(id, p, x, z, DefenseRules.EventRadius)) Sink?.Send(id, new NoticeEvent(text, true));
    }
}
