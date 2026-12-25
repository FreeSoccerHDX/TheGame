using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.50: the portals are a class of their own (PortalNetwork); this is the only place where they and the rest of the rules meet.
// Here, too: where a portal may not stand, the fight of an attacker at a portal, and the test commands.
public sealed partial class GameAuthority
{
    PortalNetwork _portals;
    public PortalNetwork Portals => _portals ??= new PortalNetwork(new PortalHost(this));

    bool HandlePortals(int netId, GameCommand command)
    {
        switch (command)
        {
            case PortalCommand c:
                if (!Portals.Handle(netId, c) && AllowDebugCommands) PortalDebug(netId, c);
                return true;
            case PlaceBuildingCommand b when b.Def == PortalRules.Portal && BuildingDatabase.Get(b.Def) is { } def
                                             && PortalNearProblem(TeamOf(netId), Footprint.Of(def, b.X, b.Z, b.Rotation)) is { } why:
                Portals.Refuse(netId, why);
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// 0.37: why a portal of <paramref name="team"/> may not stand on this footprint (null = it may): an NPC settlement,
    /// a living bandit camp or a building of a clan at war with the team within PortalRules.EnemyRadius.
    /// </summary>
    public string PortalNearProblem(int team, Footprint f) =>
        PortalRules.NearProblem(f, team, Settlements?.Sites, id => FactionStates?.Get(id) is { Abandoned: true }, LivingCamps(),
            Buildings?.Near(f.CenterX, f.CenterZ, PortalRules.EnemyRadius + 4), (a, b) => StanceOf(a, b) == DiplomacyStance.War,
            t => Teams?.NameOf(t));

    /// <summary>0.38: the walk of a unit ended: on its way to a portal or (0.40) a ship it waits there (true); everything else idles as before.</summary>
    bool PortalWalkEnded(Unit u) => u.PortalTrip == 0 ? BoatWalkEnded(u) : Portals.WalkEnded(u);

    sealed class PortalHost : IPortalHost
    {
        readonly GameAuthority _a;
        public PortalHost(GameAuthority a) => _a = a;

        public BuildingStore Buildings => _a.Buildings;
        public UnitStore Units => _a.Units;
        public IEnumerable<int> Heroes => _a._players.Keys;

        public bool Hero(int netId, out PortalHero hero)
        {
            bool known = _a._players.TryGetValue(netId, out var p);
            hero = known ? new PortalHero(p.X, p.Z, p.Swimming, _a.HeroIsDown(netId)) : default;
            return known;
        }

        public void Send(int netId, GameEvent e) => _a.Sink?.Send(netId, e);
        public void Broadcast(GameEvent e) => _a.Sink?.Broadcast(e);
        public void Changed(Building portal, int byNet) => _a.BroadcastBuilding(portal, byNet);
        public double Modifier(int team, string key) => _a.Modifier(team, key);
        public bool MayUse(int netId, int team) => _a.CanControl(netId, team);

        public string Missing(int team, int netId, List<BuildCost> fee) =>
            _a.Village == null ? "" : PayRules.MissingList(fee, _a.PayFrom(team, _a.PlayerOf(netId))); // 0.39: a hero's trip may use his backpack too

        public bool Pay(int team, int netId, List<BuildCost> fee) =>
            _a.Village == null || _a.TryPay(netId, _a.PlayerOf(netId), team, fee, out _, out _);

        public int DoorSide(Building b) => _a.DoorOf(b)?.Rotation ?? b.Rotation;

        public bool RoomFor(double x, double z, double radius, double levelX, double levelZ)
        {
            var ground = _a.GroundAt;
            if (ground != null && (!StandSpots.Standable(ground, x, z, WaterLevel) || Math.Abs(ground(x, z) - ground(levelX, levelZ)) > 1.2f)) return false;
            return !_a.ObstacleAt(x, z, (float)radius) && !_a.InMineFill(x, z, (float)radius);
        }

        public (double X, double Z) FreeSpot(double x, double z) => _a.FreeSpot(x, z);

        public void MoveHero(PortalTravelEvent trip, string notice)
        {
            int netId = trip.NetId;
            if (_a._players.TryGetValue(netId, out var p)) (p.X, p.Z, p.Swimming) = (trip.X, trip.Z, false);
            foreach (var cs in _a._combat.Values)
                if (cs.TargetNet == netId) cs.TargetNet = 0;
            Broadcast(trip);
            Send(netId, new NoticeEvent(notice, false));
            _a.PlayerRespawned?.Invoke(netId, trip.X, trip.Z); // NetServer: the jump is no implausible move; 0.20 interest follows
        }

        public void RefreshView(int netId) => _a.RefreshInterest(netId);

        public void WalkTo(Unit u, double x, double z)
        {
            _a.Reset(u, UnitOrder.Move);
            (u.GoalX, u.GoalZ) = (x, z);
        }

        public void MoveUnit(Unit u, double x, double z)
        {
            _a.Reset(u, UnitOrder.Move);
            u.PortalTrip = 0;
            (u.X, u.Z, u.GoalX, u.GoalZ) = (x, z, x, z);
            Units.Touch(u);
            if (MilitaryRules.IsSoldier(u)) _a.TroopIdle(u);
            _a._unitsDirty.Add(u.Id);
        }

        public void TripChanged(Unit u) => _a._unitsDirty.Add(u.Id);
        public void BeginStep() => _a._portalNotices.Clear();
        public void StopTrip(Unit u, string why) => _a.StopPortalTrip(u, why);

        public void EndStep()
        {
            _a.TellStoppedTrips();
            _a.FlushUnits();
        }
    }

    // ---------------------------------------------------------------- stopped trips (portals and ships, GameAuthority.Ships.cs)

    readonly Dictionary<(int Team, string Text), int> _portalNotices = new();

    /// <summary>0.38: the trip ends where the unit is (idle; a soldier guards there); one notice per team and reason this tick.</summary>
    void StopPortalTrip(Unit u, string why)
    {
        if (u.PortalTrip != 0)
        {
            u.PortalTrip = 0;
            _unitsDirty.Add(u.Id);
        }
        if (MilitaryRules.IsSoldier(u)) TroopIdle(u);
        else SetIdle(u);
        var key = (u.Team, why);
        _portalNotices[key] = _portalNotices.TryGetValue(key, out int n) ? n + 1 : 1;
    }

    /// <summary>The notices collected by StopPortalTrip, each told once.</summary>
    void TellStoppedTrips()
    {
        foreach (var ((team, text), n) in _portalNotices) TeamNotice(team, n > 1 ? $"{text} ({n} Einheiten)" : text);
        _portalNotices.Clear();
    }

    void TeamNotice(int team, string text)
    {
        foreach (var id in _players.Keys)
            if (TeamOf(id) == team) Sink?.Send(id, new NoticeEvent(text, true));
    }

    // ---------------------------------------------------------------- attackers

    /// <summary>
    /// 0.37: a bandit with nobody to fight attacks a portal within PortalRules.AttackRadius (and within its leash of home).
    /// 0.38: also raiders of an NPC faction hostile to the portal's team (only such portals; during a raid when its own
    /// targets leave the raider free) and wild animals (wolves; aggressive enemy modes, PortalRules.AnimalAttackRadius).
    /// True = this step is handled.
    /// </summary>
    bool PortalSiegeStep(Unit u, UnitBrain b, CombatState c, EnemyKindDef kind, double hx, double hz, double leash, double dt)
    {
        if (!Portals.Any || kind.Siege) return false;
        bool bandit = CombatRules.IsBanditKind(u.Kind);
        FactionState faction = null;
        if (bandit) faction = RaidFaction(u);
        if (!bandit && (!CombatRules.Aggressive(EnemyMode) || InCaveSpace(u.X, u.Z))) return false; // 0.38: animals; Friedlich wolves never
        var target = Portals.SiegeTarget(u, faction, bandit ? PortalRules.AttackRadius : PortalRules.AnimalAttackRadius, hx, hz, leash);
        if (target == null) return false;
        var def = BuildingDatabase.Get(target.Def);
        var f = target.GetFootprint(def);
        double reach = kind.Reach + kind.Radius + 0.3;
        c.Running = true;
        if (f.DistanceTo(u.X, u.Z) <= reach)
        {
            StopWalking(b);
            u.Activity = UnitActivity.Work;
            double tx = Math.Clamp(u.X, f.X0, f.X1), tz = Math.Clamp(u.Z, f.Z0, f.Z1);
            Face(u, tx - u.X, tz - u.Z);
            if (c.Cooldown <= 0 && c.StrikeLeft < 0)
            {
                c.Cooldown = kind.AttackSeconds;
                StartStrike(u, c, kind, 0, 0, target.Id);
            }
            return true;
        }
        var (sx, sz) = StandAt(u, f);
        if (Walk(u, b, sx, sz, 0.2, dt) == WalkResult.Failed) Portals.GiveUpSiege(u);
        return true;
    }

    // ---------------------------------------------------------------- tests

    void PortalDebug(int netId, PortalCommand c)
    {
        if (c.Op == "debug-finish" && Buildings?.Get(c.BuildingId) is { Construction: not null } site && PortalRules.IsPortal(site))
            AddBuildWork(site.Id, 1e6);
        else if (c.Op == "debug-place" && BuildingDatabase.Get(PortalRules.Portal) is { } def)
        {
            int team = TeamOf(netId);
            string problem = PlacementProblem(def, c.X, c.Z, 0, GroundAt, Nodes, Changes, Buildings) ?? PortalNearProblem(team, Footprint.Of(def, c.X, c.Z, 0));
            if (problem != null) { Portals.Refuse(netId, problem); return; }
            var b = Buildings.Add(new Building { Def = def.Id, X = c.X, Z = c.Z, Team = team, Owner = _buildOwnerIds.TryGetValue(netId, out var pid) ? pid : $"net:{netId}" });
            Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), netId));
        }
        else if (c.Op == "debug-raider" && Buildings?.Get(c.BuildingId) is { } pb && FactionStates?.Get((int)c.Target) is { } fs)
        {
            // 0.38 tests: a raider of faction Target (a bandit whose raid has not started) 5 m east of portal BuildingId.
            var f = pb.GetFootprint();
            double x = f.X1 + 5, z = f.CenterZ;
            long id = SpawnEnemy(CombatRules.Bandit, x, z, x, z);
            if (id != 0)
            {
                var r = RaidOf(VillageRules.TeamOf(pb));
                (r.Source, r.SourceId, r.StartedAt, r.Plan) = ("faction", fs.Id, Math.Max(1e-3, Changes.Now), new RaidPlan { Bandits = 1 });
                r.Units.Add(id);
                _raidOf[id] = r;
            }
        }
        else if (c.Op == "debug-reload" && Units != null)
        {
            // 0.38 tests: the units go through a save and a load (units.json written and read back), and the authority
            // forgets every walker, path and brain of them, like a fresh authority after loading the world.
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "msb_portal_reload_" + Guid.NewGuid().ToString("N"));
            try
            {
                System.IO.Directory.CreateDirectory(dir);
                Units.Save(dir);
                var back = new UnitStore();
                back.Load(dir);
                foreach (var u in Units.All)
                    if (back.Get(u.Id) is { } l && (u.Kind == UnitRules.Worker || MilitaryRules.IsSoldier(u)))
                    {
                        (u.Order, u.GoalX, u.GoalZ, u.PortalTrip) = (l.Order, l.GoalX, l.GoalZ, l.PortalTrip);
                        if (_brains.TryGetValue(u.Id, out var br))
                        {
                            br.HasGoal = false;
                            br.Path = null;
                        }
                    }
                Portals.ForgetWalkers();
            }
            finally
            {
                try { System.IO.Directory.Delete(dir, true); } catch (System.IO.IOException) { }
            }
        }
    }
}
