using System;
using System.Collections.Generic;
using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.33 military (roadmap stage 54; rules and numbers in src/Game/Military.cs and src/Game/Warbands.cs).
//
// Unlocks: every troop kind but the Krieger needs its research at the building that trains it (Speerträger and
// Rammbock at the Kaserne, Bogenschützen at the Schießstand, Reiter at the Stall; TrainTroops refuses with
// "Benötigt: Forschung …"). In a world from before 0.33 (tech.json without "troopRules": TechStore.OldTroopRules) every
// team gets, once, the techs of what it could already train: Speerträger with a Kaserne, Bogenschützen with a
// Schießstand (or soldiers of the kind); then the world follows the new rules ("troopRules": 1 in tech.json).
// Soldiers already there always stay.
//
// Reiter: fast (×1.75), the first blow after a run of MilitaryRules.ChargeDistance hits double (TroopStrike in
// GameAuthority.Military.cs); spears deal ×2 to them (MilitaryRules.Blow).
//
// Rammbock (the player's troop.ram and the bandits' bandit_ram): attacks only buildings. The player's ram takes a right
// click on a building of a team at war (PvP on: DiplomacyRules.DamageProblem, like the hero's blows) as its target
// (UnitOrder.Build with Target = the building) and beats it with BuildingDamage every AttackSeconds; on its own
// (stance not "Stellung halten") it picks such buildings near its post. Arrows and tower bolts glance off a ram (×0.35),
// blades cut it (×1.5; MilitaryRules.SiegeTaken). Far from every player (coarse simulation) it only walks.
//
// Warbands: when a bandit camp's raid starts and the raided colony has reached the "Dorf" age (or 12 inhabitants), a
// Kriegstrupp (WarbandRules.Plan: warriors, archers, a ram against walls; grows with age and population) appears
// WarbandRules.SpawnDistance from the raided town centre on the camp's side and raids at once (Unit.Want = "warband",
// saved). Hostile NPC factions raid with such a troop too (GameAuthority.Factions.cs StartRaid, only when hostile).
// After WarbandRules.RaidSeconds the members walk back towards their camp and vanish there (or 3 minutes later).
// They use the bandit rules: walls and gates (SiegeStep), towers and soldiers engage them; bandit archers shoot from
// afar (UnitStrikeEvent, then TroopArrowEvent and the damage). Far simulation and interest areas as for every unit.
public sealed partial class GameAuthority
{
    /// <summary>0.33: a warband appeared: raided team, its plan, where from ("camp" or "faction") (tests, logs).</summary>
    public event Action<int, WarbandPlan, string> WarbandSent;
    /// <summary>0.33: blows of rams on buildings (player and bandit rams), Reiter charges, bandit arrows (tests, logs).</summary>
    public int RamBlows { get; private set; }
    public int TroopCharges { get; private set; }
    public int EnemyArrows { get; private set; }

    TechStore _troopRulesFor;
    double _warbandTimer;
    bool _campRaidForced;
    readonly Dictionary<(long, long), double> _campWarbandAt = new();
    const double WarbandScanSeconds = 2;

    // ---------------------------------------------------------------- unlocks (old saves)

    /// <summary>
    /// Once per research store: a world from before 0.33 (TechStore.OldTroopRules) keeps what every team could train
    /// (Speerträger with a Kaserne, Bogenschützen with a Schießstand or soldiers of the kind); then the world follows the
    /// unlock rules (saved). Returns how many teams got techs.
    /// </summary>
    public int EnsureTroopRules()
    {
        if (Tech == null || Buildings == null || Units == null || ReferenceEquals(_troopRulesFor, Tech)) return 0;
        _troopRulesFor = Tech;
        if (!Tech.OldTroopRules) return 0;
        Tech.OldTroopRules = false;
        var teams = new HashSet<int>(Tech.Teams.Select(t => t.Team));
        foreach (var b in Buildings.All)
            if (VillageRules.TeamOf(b) is var team && team > 0 && MilitaryRules.TrainsTroops(BuildingDatabase.Get(b.Def))) teams.Add(team);
        foreach (var u in Units.All)
            if (u.Team > 0 && MilitaryRules.IsSoldier(u)) teams.Add(u.Team);
        int changed = 0;
        foreach (int team in teams.OrderBy(t => t))
        {
            var mine = Buildings.All.Where(b => VillageRules.TeamOf(b) == team).Select(b => b.Def).ToHashSet();
            var grants = WarbandRules.OldSaveGrants(mine.Contains(MilitaryRules.Barracks), mine.Contains(MilitaryRules.ArcheryRange),
                Units.All.Where(u => u.Team == team && MilitaryRules.IsSoldier(u)).Select(u => u.Kind));
            grants.RemoveAll(id => TechDatabase.Get(id) == null || Tech.Of(team).Has(id));
            if (grants.Count == 0) continue;
            var t = Tech.Team(team);
            t.Researched.AddRange(grants);
            Tech.Raise(team);
            BroadcastTech(team);
            changed++;
            MilitaryChanged?.Invoke($"team {team} troop unlocks from an older save: {string.Join(", ", grants)}");
        }
        return changed;
    }

    // ---------------------------------------------------------------- warbands

    void TickWarbands(double dt)
    {
        _warbandTimer += dt;
        if (_warbandTimer < WarbandScanSeconds) return;
        _warbandTimer = 0;
        EnsureTroopRules();
        if (Units == null || Buildings == null) return;
        double after = EnemyDatabase.Mode(EnemyMode).RaidAfterSeconds;
        List<long> gone = null;
        List<(double X, double Z, long Source)> raidingCamps = null;
        var alive = new List<(double X, double Z)>();
        foreach (var u in Units.All)
        {
            if (!CombatRules.IsHostile(u)) continue;
            if (WarbandRules.IsMember(u))
            {
                double over = Changes.Now - u.Source - after - WarbandRules.RaidSeconds;
                if (over > 0 && (Dist(u.X, u.Z, u.AnchorX, u.AnchorZ) < 10 || over > 180)) (gone ??= new List<long>()).Add(u.Id);
                else alive.Add((u.AnchorX, u.AnchorZ));
                continue;
            }
            if (u.Kind != CombatRules.Bandit || _raiders.ContainsKey(u.Id) || !CombatRules.Aggressive(EnemyMode)) continue;
            double since = Changes.Now - u.Source;
            if (since >= after && since <= after + 30 && (raidingCamps == null || !raidingCamps.Any(c => Dist(c.X, c.Z, u.AnchorX, u.AnchorZ) < 5)))
                (raidingCamps ??= new List<(double, double, long)>()).Add((u.AnchorX, u.AnchorZ, u.Source));
        }
        if (gone != null)
        {
            foreach (long id in gone)
            {
                _combat.Remove(id);
                _hurt.Remove(id);
                RemoveUnit(id);
            }
            MilitaryChanged?.Invoke($"warband: {gone.Count} went home");
        }
        // Scripted runs (EnemySpawning off) send camp warbands only on the debug "camp-raid" (other tests' bandit raids stay as they were).
        if (raidingCamps == null || !(EnemySpawning || _campRaidForced)) return;
        _campRaidForced = false;
        foreach (var camp in raidingCamps)
        {
            var key = ((long)Math.Round(camp.X), (long)Math.Round(camp.Z));
            if (_campWarbandAt.TryGetValue(key, out double last) && Changes.Now - last < after && Changes.Now >= last) continue;
            if (alive.Any(a => Dist(a.X, a.Z, camp.X, camp.Z) < 5)
                || alive.Count > 0 && RaidTarget(camp.X, camp.Z) == null) continue; // this raid's warband is out already (e.g. after loading)
            _campWarbandAt[key] = Changes.Now;
            CampWarband(camp.X, camp.Z);
        }
    }

    /// <summary>A bandit camp at (x, z) starts its raid: the raided colony gets a warband if it is big enough. Returns how many came.</summary>
    int CampWarband(double campX, double campZ)
    {
        var tc = NearestTownCentre(VillageRules.DefaultTeam, campX, campZ, anyTeam: true);
        if (tc == null) return 0;
        int team = VillageRules.TeamOf(tc);
        int age = TechRules.AgeIndex(Tech?.Of(team));
        if (!WarbandRules.CampSends(age, WorkerCount(team))) return 0;
        var plan = WarbandPlanFor(team);
        int n = SpawnWarband(team, plan, campX, campZ, "camp");
        if (n > 0) Sink?.Broadcast(new NoticeEvent(WarbandRules.TextCampWarband(plan, OverSea(team, campX, campZ)), true)); // 0.40
        return n;
    }

    /// <summary>The warband against a team now (its age, population and walls; at least <paramref name="atLeast"/> units).</summary>
    WarbandPlan WarbandPlanFor(int team, int atLeast = 0) =>
        WarbandRules.Plan(TechRules.AgeIndex(Tech?.Of(team)), WorkerCount(team), EnemyMode, TeamWalled(team), atLeast);

    /// <summary>True if the team owns walls or gates (a ram comes along then).</summary>
    bool TeamWalled(int team) => Buildings.All.Any(b => VillageRules.TeamOf(b) == team && (DefenseRules.IsWall(b.Def) || DefenseRules.IsGate(b.Def)));

    /// <summary>
    /// Spawns a warband WarbandRules.SpawnDistance from the team's town centre towards (fromX, fromZ); it raids at once
    /// and goes back to (fromX, fromZ) afterwards. Returns how many came.
    /// </summary>
    public int SpawnWarband(int team, WarbandPlan plan, double fromX, double fromZ, string source)
    {
        var tc = NearestTownCentre(team, fromX, fromZ);
        if (tc == null || plan.Total <= 0) return 0;
        var f = tc.GetFootprint();
        double dx = fromX - f.CenterX, dz = fromZ - f.CenterZ, d = Math.Max(1e-3, Math.Sqrt(dx * dx + dz * dz));
        double dist = Math.Min(WarbandRules.SpawnDistance, Math.Max(20, d));
        if (AttackStart(f.CenterX, f.CenterZ, fromX, fromZ, dist) is not { } start) return 0; // 0.40: on the village's land (GameAuthority.LandReach.cs)
        var (x, z) = FreeSpot(start.X, start.Z);
        if (start.Sea) (fromX, fromZ) = (x, z); // home is where the boats lie
        double after = EnemyDatabase.Mode(EnemyMode).RaidAfterSeconds;
        var kinds = plan.Kinds();
        int came = 0;
        for (int i = 0; i < kinds.Count; i++)
        {
            var (ox, oz) = UnitRules.FormationOffset(i, kinds.Count);
            var u = Units.Get(SpawnEnemy(kinds[i], x + ox * 1.8, z + oz * 1.8, fromX, fromZ));
            if (u == null) continue;
            u.Source = (long)Math.Floor(Changes.Now - after - 1); // raids at once (Raiding, GameAuthority.Combat.cs)
            u.Want = WarbandRules.Want;
            _unitsDirty.Add(u.Id);
            came++;
        }
        WarbandSent?.Invoke(team, plan, source);
        MilitaryChanged?.Invoke(FormattableString.Invariant($"warband ({source}) against team {team}: warriors={plan.Warriors} archers={plan.Archers} rams={plan.Rams} came={came} at ({x:0}, {z:0})"));
        return came;
    }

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
        return DiplomacyRules.DamageProblem(PvpEnabled, StanceOf(team, owner), team, owner);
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
                        float dmg = def.BuildingDamage * (float)ModifierFactor(u.Team, MilitaryRules.KeyDamage) * (_troopHungry.GetValueOrDefault(u.Team) ? MilitaryRules.HungryDamage : 1f);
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
    /// DebugTroopsCommand ops of 0.33: "age" sets the team's age to Kind, "research" advances the team's research by Value seconds, "unlock" researches
    /// the tech Kind at once, "warband" sends a warband (Count warriors, Value archers, Building rams; all 0 = by the
    /// rules) from (X, Z) against the sender's team, "camp-raid" lets the bandit camp nearest (X, Z) start its raid now.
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
                    ? new WarbandPlan(Math.Clamp(d.Count, 0, 8), Math.Clamp((int)d.Value, 0, 5), (int)Math.Clamp(d.Building, 0, 2))
                    : WarbandPlanFor(team);
                SpawnWarband(team, plan, d.X, d.Z, "debug");
                break;
            }
            case "camp-raid":
            {
                if (!double.IsFinite(d.X) || !double.IsFinite(d.Z)) return;
                var camp = Units.All.Where(u => u.Kind == CombatRules.Bandit && !WarbandRules.IsMember(u)).OrderBy(u => Dist(u.AnchorX, u.AnchorZ, d.X, d.Z)).FirstOrDefault();
                if (camp == null) return;
                double after = EnemyDatabase.Mode(EnemyMode).RaidAfterSeconds;
                foreach (var u in Units.All.Where(u => u.Kind == CombatRules.Bandit && Dist(u.AnchorX, u.AnchorZ, camp.AnchorX, camp.AnchorZ) < 5))
                    u.Source = (long)Math.Floor(Changes.Now - after - 1);
                _campWarbandAt.Remove(((long)Math.Round(camp.AnchorX), (long)Math.Round(camp.AnchorZ)));
                _warbandTimer = WarbandScanSeconds; // checked with the next tick
                _campRaidForced = true;
                break;
            }
        }
    }
}
