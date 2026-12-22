using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// Bandit archers, the Rammbock and test commands of the troops (rules in src/Game/Military.cs and src/Game/Warbands.cs).
//
// Every troop kind but the Krieger needs its research at the building that trains it (TrainTroops refuses with
// "Benötigt: Forschung …"). Reiter: the first blow after a run of MilitaryRules.ChargeDistance hits double; spears deal ×2
// to them (MilitaryRules.Blow).
//
// Rammbock (the player's troop.ram and the bandits' bandit_ram): attacks only buildings. The player's ram takes a right
// click on a building of a team at war (PvP on: DiplomacyRules.DamageProblem, like the hero's blows) as its target
// (UnitOrder.Build with Target = the building) and beats it with BuildingDamage every AttackSeconds; on its own
// (stance not "Stellung halten") it picks such buildings near its post. Arrows and tower bolts glance off a ram (×0.35),
// blades cut it (×1.5; MilitaryRules.SiegeTaken). Far from every player (coarse simulation) it only walks.
//
// When and how many enemies raid: GameAuthority.Raids.cs.
public sealed partial class GameAuthority
{
    /// <summary>Blows of rams on buildings (player and bandit rams), Reiter charges, bandit arrows (tests, logs).</summary>
    public int RamBlows { get; private set; }
    public int TroopCharges { get; private set; }
    public int EnemyArrows { get; private set; }

    // ---------------------------------------------------------------- ranged enemies

    /// <summary>Reach of an enemy's attack on a target of radius <paramref name="targetRadius"/>: archers shoot from Range (fog shortens it).</summary>
    double EnemyReach(Unit u, EnemyKindDef kind, float targetRadius) =>
        kind.Range > 0 ? Math.Max(kind.Reach + kind.Radius + targetRadius, kind.Range * SightFactor(u.X, u.Z)) : kind.Reach + kind.Radius + targetRadius;

    /// <summary>A bandit archer's arrow to the players near it (the hit follows at once).</summary>
    void SendEnemyArrow(Unit u, long target, double tx, double tz)
    {
        EnemyArrows++;
        if (Sink == null) return;
        var e = new TroopArrowEvent(u.Id, target, Math.Round(u.X, 2), Math.Round(u.Z, 2), Math.Round(tx, 2), Math.Round(tz, 2));
        double r2 = DefenseRules.EventRadius * DefenseRules.EventRadius;
        foreach (var (netId, p) in _players)
        {
            double dx = p.X - u.X, dz = p.Z - u.Z;
            if (dx * dx + dz * dz <= r2 && InInterest(netId, u.X, u.Z)) Sink.Send(netId, e);
        }
    }

    /// <summary>Was a hit by this unit or hero a ranged one (archers, tower bolts: the tower's guard sits inside)?</summary>
    bool IsRangedHit(long byUnit, int byNet)
    {
        if (byUnit == 0) return byNet == 0; // a hero's blow is melee; no source at all (towers without a guard, tests): ranged
        var a = Units.Get(byUnit);
        if (a == null || a.Activity == UnitActivity.Inside) return true; // a tower's guard
        if (MilitaryRules.Get(a.Kind) is { } t) return t.Ranged;
        return EnemyDatabase.Get(a.Kind)?.Range > 0;
    }

    // ---------------------------------------------------------------- the player's Rammbock

    /// <summary>Why a team may not ram this building (German), or null: other team at war and PvP on.</summary>
    string SiegeProblem(int team, Building b)
    {
        if (b == null) return MilitaryRules.TextNoSiegeTarget;
        int owner = VillageRules.TeamOf(b);
        if (owner <= 0 || owner == team) return MilitaryRules.TextNoSiegeTarget;
        return DiplomacyRules.DamageProblem(PvpWith47(team, owner), StanceOf(team, owner), team, owner); // 0.47
    }

    /// <summary>
    /// Right click on a building with rams selected: rams of a team at war with its owner attack it (UnitOrder.Build,
    /// Target = the building). Returns the rams that took the order (empty: refused, they walk there like the others).
    /// </summary>
    List<Unit> OrderSiege(List<Unit> troops, long buildingId, int netId)
    {
        var rams = troops.Where(u => MilitaryRules.Get(u.Kind)?.Siege == true).ToList();
        if (rams.Count == 0) return rams;
        var b = Buildings?.Get(buildingId);
        string problem = SiegeProblem(rams[0].Team, b);
        if (problem != null)
        {
            if (b != null && VillageRules.TeamOf(b) != rams[0].Team && netId != 0) MilitaryRefuse(netId, problem, $"siege on #{buildingId}");
            return new List<Unit>();
        }
        foreach (var u in rams)
        {
            Reset(u, UnitOrder.Build);
            u.Target = b.Id;
            u.Activity = UnitActivity.Walk;
            TroopOf(u).Target = 0;
        }
        MilitaryChanged?.Invoke($"#{netId} team {rams[0].Team} siege {rams.Count} rams on #{b.Id} {b.Def} of team {VillageRules.TeamOf(b)}");
        return rams;
    }

    /// <summary>The Rammbock's state machine (true = this step is handled; Move falls through to the soldiers' walk).</summary>
    bool RamStep(Unit u, UnitBrain b, TroopState s, TroopDef def, double dt)
    {
        switch (u.Order)
        {
            case UnitOrder.Build:
            {
                var t = Buildings?.Get(u.Target);
                if (t == null || SiegeProblem(u.Team, t) != null)
                {
                    var next = t == null && !_unitCoarseMode ? NearSiegeTarget(u, def.Aggro * 0.6, u.X, u.Z) : null; // a wall fell: the next one beside it
                    if (next != null) Mark(u, () => u.Target = next.Id);
                    else TroopIdle(u);
                    return true;
                }
                var f = t.GetFootprint();
                double reach = def.Reach + CombatRules.RadiusOf(u) + 0.3;
                if (!_unitCoarseMode && f.DistanceTo(u.X, u.Z) <= reach)
                {
                    StopWalking(b);
                    if (u.Activity != UnitActivity.Work) _unitsDirty.Add(u.Id);
                    u.Activity = UnitActivity.Work;
                    Face(u, Math.Clamp(u.X, f.X0, f.X1) - u.X, Math.Clamp(u.Z, f.Z0, f.Z1) - u.Z);
                    if (s.Cooldown <= 0)
                    {
                        s.Cooldown = def.AttackSeconds;
                        float dmg = def.BuildingDamage * (float)TroopDamageFactor(u) * (_troopHungry.GetValueOrDefault(u.Team) ? MilitaryRules.HungryDamage : 1f);
                        RamBlows++;
                        bool destroyed = HurtBuilding(t, dmg, u.Id);
                        MilitaryChanged?.Invoke(FormattableString.Invariant($"ram #{u.Id} hit #{t.Id} {t.Def} for {dmg:0} destroyed={destroyed}"));
                    }
                    return true;
                }
                if (u.Activity == UnitActivity.Work) _unitsDirty.Add(u.Id);
                var (sx, sz) = RamRules.PushOut(f, u.X, u.Z, CombatRules.RadiusOf(u)); // 0.36: the ram's body stays outside the wall
                if (Walk(u, b, sx, sz, 0.3, dt) == WalkResult.Failed) TroopIdle(u);
                return true;
            }
            case UnitOrder.Attack: // rams attack no units
                TroopIdle(u);
                return true;
            case UnitOrder.Patrol:
                PatrolWalk(u, b, dt);
                return true;
            case UnitOrder.Idle:
            {
                if (!_unitCoarseMode && !MilitaryRules.Holds(u) && MilitaryRules.StanceOf(u) == TroopStance.Attack && PvpEnabled)
                {
                    s.Scan -= dt;
                    if (s.Scan <= 0)
                    {
                        s.Scan = 1.0;
                        if (NearSiegeTarget(u, def.Aggro, u.AnchorX, u.AnchorZ) is { } target)
                        {
                            Reset(u, UnitOrder.Build);
                            u.Target = target.Id;
                            return true;
                        }
                    }
                }
                if (!MilitaryRules.Holds(u) && Dist(u.X, u.Z, u.AnchorX, u.AnchorZ) > 1.2)
                {
                    if (Walk(u, b, u.AnchorX, u.AnchorZ, 0.8, dt) == WalkResult.Failed) Mark(u, () => (u.AnchorX, u.AnchorZ) = (u.X, u.Z));
                    return true;
                }
                StopWalking(b);
                u.Activity = UnitActivity.Idle;
                return true;
            }
            default:
                return false;
        }
    }

    /// <summary>The nearest building within <paramref name="radius"/> of (x, z) that the ram's team may attack (walls, gates, towers first).</summary>
    Building NearSiegeTarget(Unit u, double radius, double x, double z)
    {
        if (!PvpEnabled) return null;
        Building best = null;
        double bestD = double.MaxValue;
        foreach (var b in Buildings.All)
        {
            if (b.Level != 0 || VillageRules.TeamOf(b) == u.Team || VillageRules.TeamOf(b) <= 0) continue;
            var def = BuildingDatabase.Get(b.Def);
            double d = b.GetFootprint(def).DistanceTo(x, z);
            if (d > radius) continue;
            if (def?.Defense == null) d += radius; // defences first (0.37: portals count as other buildings)
            if (d >= bestD || SiegeProblem(u.Team, b) != null) continue;
            bestD = d;
            best = b;
        }
        return best;
    }

    // ---------------------------------------------------------------- debug (tests, tours)

    /// <summary>
    /// DebugTroopsCommand ops: "age" sets the team's age to Kind, "research" advances the team's research by Value seconds, "unlock" researches
    /// the tech Kind at once, "warband" sends a raid (Count warriors, Value archers, Building rams; all 0 = by the
    /// rules) from (X, Z) against the sender's team, "camp-raid" lets the bandit camp nearest (X, Z) raid now (after Value seconds of warning).
    /// </summary>
    void DebugWarbands(int netId, int team, DebugTroopsCommand d)
    {
        switch (d.Op)
        {
            case "research":
            {
                var t = Tech?.Of(team);
                if (t?.Queue == null || !double.IsFinite(d.Value)) return;
                foreach (var job in t.Queue) job.Progress += Math.Max(0, d.Value);
                break;
            }
            case "age": // the sender's team reaches the age Kind at once (tests: the Stall needs "Handwerk")
            {
                if (Tech == null || TechDatabase.GetAge(d.Kind) == null) return;
                var t = Tech.Team(team);
                if (TechDatabase.AgeIndex(d.Kind) <= TechRules.AgeIndex(t)) return;
                t.Age = d.Kind;
                Tech.Raise(team);
                BroadcastTech(team);
                MilitaryChanged?.Invoke($"#{netId} team {team} debug age {d.Kind}");
                break;
            }
            case "unlock":
            {
                if (Tech == null || TechDatabase.Get(d.Kind) == null) return;
                var t = Tech.Team(team);
                if (!t.Researched.Contains(d.Kind)) t.Researched.Add(d.Kind);
                Tech.Raise(team);
                BroadcastTech(team);
                MilitaryChanged?.Invoke($"#{netId} team {team} debug unlock {d.Kind}");
                break;
            }
            case "warband":
            {
                if (!double.IsFinite(d.X) || !double.IsFinite(d.Z)) return;
                var plan = d.Count > 0 || d.Value > 0 || d.Building > 0
                    ? new RaidPlan { Warriors = Math.Clamp(d.Count, 0, 8), Archers = Math.Clamp((int)d.Value, 0, 5), Rams = (int)Math.Clamp(d.Building, 0, 2) }
                    : RaidPlanFor(team);
                DebugRaid(team, plan, "debug", -1, d.X, d.Z, 0);
                break;
            }
            case "raid-plan": // 0.46: Kind = the RaidPlan as JSON
            {
                RaidPlan wanted = null;
                try { wanted = System.Text.Json.JsonSerializer.Deserialize<RaidPlan>(d.Kind ?? ""); }
                catch (System.Text.Json.JsonException) { }
                if (wanted is { Total: > 0 and <= 60 } && double.IsFinite(d.X) && double.IsFinite(d.Z)) DebugRaid(team, wanted, "debug", -1, d.X, d.Z, 0);
                break;
            }
            case "camp-raid": // Value = seconds of warning (0 = they are here at once)
                if (!double.IsFinite(d.X) || !double.IsFinite(d.Z)) return;
                DebugCampRaid(d.X, d.Z, Math.Max(0, d.Value));
                break;
        }
    }
}
