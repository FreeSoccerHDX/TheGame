using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.40 ships of the players (agent W; general boat part: BoatFleet.cs, harbour: GameAuthority.Harbour.cs).
// - Orders: "sail" / "stop" for every ship of the own clan; "steer" from a hero aboard (the helm, repeated while keys are held).
// - Boarding units: Unit.BoatTrip = ship id, they walk to the landing place beside it (ShoreRules.Landing: land, pier or
//   shallows) and vanish into Boat.Crew. No way to it, or the sea between: the ship sails to the shore next to them
//   once. While aboard a unit is in no UnitStore: not simulated, not hungry, no target; it still counts as population.
// - Heroes board when they stand (or swim) beside the ship. The seat belongs to the player id (Boat.Heroes), so it
//   outlasts a disconnect and a saved world; a player whose ship is gone wakes up on the nearest shore (BoatStore.Strand).
//   The hero's position is the ship's; moves his client sends are ignored (UpdatePosition), land actions are refused.
// - Getting off needs a landing place; everybody gets a free place there. Workers that land far from their own stores wait
//   for orders (BoatTrip = Ashore) instead of swimming home. A ship that sinks puts everybody on the nearest land.
public sealed partial class GameAuthority
{
    /// <summary>Unit.BoatTrip of somebody who got off a ship far from home.</summary>
    public const long Ashore = -1;
    /// <summary>Within this distance (m) of an own store or town centre a landed worker goes back to work by himself.</summary>
    const double HomeShore = 130;
    /// <summary>Deep water (m) on the straight way that makes the ship fetch people instead.</summary>
    const double SeaGap = 14;

    sealed class Boarder
    {
        public long Ship;
        /// <summary>His walk ended (arrived or no way).</summary>
        public bool Ended;
        public int Tries;
    }

    readonly Dictionary<long, Boarder> _boarders = new();
    readonly HashSet<long> _fetching = new(), _fetched = new();
    readonly HashSet<int> _seatChecked = new();
    readonly List<long> _boardDone = new();
    readonly List<Building> _landNear = new();
    UnitStore _boardersFor;
    double _shipTick;

    /// <summary>Somebody went aboard (true) or got off (false): ship, unit id or 0, hero net id or 0 (tests, logs).</summary>
    public event Action<Boat, long, int, bool> ShipBoarded;
    /// <summary>A ship order was refused: net id, German reason (tests, logs).</summary>
    public event Action<int, string> ShipRefused;

    void RegisterShips()
    {
        RegisterHarbour();
        PlayerRespawned += (netId, _, _) => LeaveSeat(netId); // any jump (clan travel, commands) takes the hero off his ship
    }

    void ShipRefuse(int netId, string why)
    {
        if (netId != 0) Sink?.Send(netId, new NoticeEvent(why, true));
        ShipRefused?.Invoke(netId, why);
    }

    // ---------------------------------------------------------------- commands

    bool HandleBoats(int netId, Player p, GameCommand command)
    {
        if (HandleShipTrade(netId, command)) return true; // 0.52 (GameAuthority.ShipTrade.cs)
        if (command is not BoatCommand c) return Boats.Count > 0 && LandActionRefused(netId, command);
        if (!double.IsFinite(c.X) || !double.IsFinite(c.Z)) return true;
        switch (c.Op)
        {
            case "sail":
                var ships = ControlledBoats(netId, c);
                for (int i = 0; i < ships.Count; i++)
                {
                    var (ox, oz) = UnitRules.FormationOffset(i, ships.Count);
                    InterruptTrip(ships[i]);
                    SailTo(ships[i].Id, c.X + ox * 9, c.Z + oz * 9, netId);
                }
                break;
            case "stop":
                foreach (var b in ControlledBoats(netId, c))
                {
                    StopBoat(b.Id);
                    InterruptTrip(b);
                }
                break;
            case "steer":
                SteerShip(netId, c);
                break;
            case "board":
                BoardShip(netId, p, c);
                break;
            case "off":
                LeaveShip(netId, c);
                break;
            case "build" or "cancel":
                OrderShip(netId, p, c);
                break;
            case "scrap":
                ScrapShip(netId, c);
                break;
            default:
                if (AllowDebugCommands && c.Op != null && c.Op.StartsWith("debug-", StringComparison.Ordinal)) DebugBoats(netId, p, c);
                break;
        }
        return true;
    }

    /// <summary>The ships of a command the sender may order (Boats, or the one Boat).</summary>
    List<Boat> ControlledBoats(int netId, BoatCommand c)
    {
        var all = (c.Boats ?? new List<long> { c.Boat }).Distinct().Take(50).Select(Boats.Get).Where(b => b != null && b.Spec.Orderable).ToList();
        var own = all.Where(b => CanControl(netId, b.Team)).ToList();
        if (own.Count == 0 && all.Count > 0) ShipRefuse(netId, ShipTexts.NotYours);
        return own;
    }

    void SteerShip(int netId, BoatCommand c)
    {
        var b = Boats.WithHero(netId);
        if (b == null || (c.Boat != 0 && c.Boat != b.Id)) return;
        if (!CanControl(netId, b.Team))
        {
            if (c.X != 0 || c.Z != 0) ShipRefuse(netId, ShipTexts.NotHelm);
            return;
        }
        if (!Fleet.Steer(b, c.X, c.Z)) return;
        _fetching.Remove(b.Id);
        InterruptTrip(b);
    }

    void ScrapShip(int netId, BoatCommand c)
    {
        if (ControlledBoats(netId, c).FirstOrDefault() is not { } b) return;
        if (b.Aboard > 0)
        {
            ShipRefuse(netId, ShipTexts.NotEmpty);
            return;
        }
        if (b.Hold != null && (Village == null || b.Hold.Any(h => FreeOf(b.Team, h.Item, fresh: true) < h.Count)))
        {
            ShipRefuse(netId, ShipTradeRules.TextScrapFull);
            return;
        }
        UnloadCargo(b); // 0.52: before the material, which may be cut off by a full store
        if (Village != null)
        {
            foreach (var m in b.Spec.Cost) StockAdd(b.Team, m.Item, (int)Math.Floor(m.Amount * HarbourRules.ScrapShare));
            SyncVillage(b.Team, b.Spec.Cost.Select(m => m.Item).ToArray());
        }
        RemoveBoat(b.Id);
    }

    void DebugBoats(int netId, Player p, BoatCommand c)
    {
        switch (c.Op)
        {
            case "debug-spawn" when BoatRules.Known(c.Kind): // a boat of the sender's team on the navigable water nearest to (X, Z)
                if (WaterRules.NearestOpen(Water, c.X, c.Z, BoatRules.Get(c.Kind).MinDepth, WaterRoute.GoalRings) is { } at)
                    SpawnBoat(c.Kind, TeamOf(netId), WaterMap.At(at.X), WaterMap.At(at.Z));
                break;
            case "debug-remove":
                RemoveBoat(c.Boat);
                break;
            case "debug-trip": // 0.52
                HurryTrip(c.Boat);
                break;
            case "debug-hurt":
                HurtBoat(c.Boat, (float)c.X);
                break;
            case "debug-sink":
                SinkBoat(c.Boat);
                break;
            case "debug-building" when BuildingDatabase.Get(c.Kind) is { } def: // a finished building of the sender's team, origin (X, Z), rotation Index
                var made = Buildings.Add(new Building { Def = def.Id, X = (int)c.X, Z = (int)c.Z, Rotation = c.Index, Team = TeamOf(netId), Owner = HeroKey(netId) });
                BroadcastBuilding(made, netId);
                break;
            case "debug-work" when Buildings?.Get(c.Building) is { Ships.Queue.Count: > 0 } yard: // the ship being built is finished
                yard.Ships.Work = 1e6;
                LaunchShip(yard);
                break;
        }
    }

    // ---------------------------------------------------------------- heroes aboard

    /// <summary>The ship this connected hero is aboard of, or null.</summary>
    public Boat ShipOf(int netId) => Boats.Count == 0 ? null : Boats.WithHero(netId);

    /// <summary>The hero sits in a ship: no target, no hunger, no land actions.</summary>
    public bool HeroAboard(int netId) => ShipOf(netId) != null;

    /// <summary>Things a hero does with his hands on land: refused while he is aboard (true = handled).</summary>
    bool LandActionRefused(int netId, GameCommand command)
    {
        bool land = command is StrikeNodeCommand or TakePileCommand or DropSlotCommand or HeroBuildCommand or HitEnemyCommand or HitBuildingCommand
            or HeroWorkCommand { Stop: false } or PlantSaplingCommand or PullSaplingCommand or CaveCommand or PortalCommand { Op: "travel" }
            or TownDrinkCommand { Stop: false } or UseAbilityCommand or HeroOrderCommand
            || (command is PlaceBuildingCommand or PlaceWallCommand or PlaceRampCommand or LevelGroundCommand && !NoReachLimit(TeamOf(netId)));
        if (!land || !HeroAboard(netId)) return false;
        if (command is StrikeNodeCommand or HitEnemyCommand) return true; // repeated by the client: no message each time
        ShipRefuse(netId, ShipTexts.Aboard);
        return true;
    }

    bool HeroMayBoard(int netId, Boat b) => CanControl(netId, b.Team) || StanceOf(TeamOf(netId), b.Team) == DiplomacyStance.Alliance;

    void BoardHero(int netId, Player p, Boat b)
    {
        if (HeroIsDown(netId) || Boats.WithHero(netId) == b) return;
        if (b.Free <= 0)
        {
            ShipRefuse(netId, ShipTexts.Full);
            return;
        }
        if (Dist(p.X, p.Z, b.X, b.Z) > ShoreRules.Reach(b.Spec) + ReachSlack + 3 || InCaveSpace(p.X, p.Z))
        {
            ShipRefuse(netId, ShipTexts.TooFar);
            return;
        }
        LeaveSeat(netId);
        (b.Heroes ??= new List<BoatHero>()).Add(new BoatHero { Player = HeroKey(netId), Name = NameOfNet(netId), Net = netId });
        Seated(netId, p, b);
        BoatChanged(b);
        ShipBoarded?.Invoke(b, 0, netId, true);
    }

    void Seated(int netId, Player p, Boat b)
    {
        (p.X, p.Z, p.Swimming) = (b.X, b.Z, false);
        foreach (var cs in _combat.Values)
            if (cs.TargetNet == netId) cs.TargetNet = 0;
        Sink?.Send(netId, new BoatHeroEvent(netId, b.Id, b.X, b.Z));
    }

    /// <summary>Takes a hero out of his ship without putting him anywhere.</summary>
    Boat LeaveSeat(int netId)
    {
        if (ShipOf(netId) is not { } b) return null;
        b.Heroes.RemoveAll(h => h.Net == netId);
        if (b.Heroes.Count == 0) b.Heroes = null;
        BoatChanged(b);
        ShipBoarded?.Invoke(b, 0, netId, false);
        return b;
    }

    void HeroAshore(int netId, double x, double z)
    {
        LeaveSeat(netId);
        if (!_players.TryGetValue(netId, out var p)) return;
        (p.X, p.Z, p.Swimming) = (x, z, false);
        Sink?.Send(netId, new BoatHeroEvent(netId, 0, x, z));
        PlayerRespawned?.Invoke(netId, x, z); // NetServer: the jump is no implausible move; interest follows
    }

    /// <summary>
    /// A player (re)joined with his id known: back into the seat his ship kept, or to the shore his ship left him at.
    /// The caller reads his position afterwards (TryGetPosition). Safe to call again.
    /// </summary>
    public void SeatReturning(int netId)
    {
        if (!_seatChecked.Add(netId) || !_players.TryGetValue(netId, out var p)) return;
        string key = HeroKey(netId);
        if (Boats.WithPlayer(key) is { } b)
        {
            b.Heroes.First(h => string.Equals(h.Player, key, StringComparison.OrdinalIgnoreCase)).Net = netId;
            Seated(netId, p, b);
            BoatChanged(b);
        }
        else if (Boats.TakeStranded(key) is { } land)
        {
            (p.X, p.Z, p.Swimming) = (land.X, land.Z, false);
            Sink?.Send(netId, new BoatHeroEvent(netId, 0, land.X, land.Z));
            PlayerRespawned?.Invoke(netId, land.X, land.Z);
        }
    }

    /// <summary>A player leaves: his seat stays his (BoatHero.Player).</summary>
    void PlayerRemovedBoats(int netId)
    {
        Fleet.Forget(netId);
        _seatChecked.Remove(netId);
        if (ShipOf(netId) is not { } b) return;
        foreach (var h in b.Heroes)
            if (h.Net == netId) h.Net = 0;
        BoatChanged(b);
    }

    // ---------------------------------------------------------------- boarding

    /// <summary>Nothing stands at (x, z): no tree, rock or building (piers are walked on).</summary>
    bool ShoreFree(double x, double z)
    {
        if (ObstacleAt(x, z, UnitRules.Radius) || InCaveSpace(x, z)) return false;
        if (Buildings == null) return true;
        Buildings.Near(x, z, UnitRules.Radius + 0.5, _landNear);
        foreach (var b in _landNear)
        {
            var def = BuildingDatabase.Get(b.Def);
            if (!LevelRules.IsWalkable(b, def) && !WalkRules.Passes(WalkRules.TopOf(def), 0f) && b.GetFootprint(def).DistanceTo(x, z) < UnitRules.Radius) return false;
        }
        return true;
    }

    /// <summary>Where people get on and off this ship now (null = only deep water around).</summary>
    public (double X, double Z, bool Wading)? LandingOf(Boat b) => ShoreRules.Landing(b.Spec, b.X, b.Z, GroundAt, ShoreFree);

    /// <summary>More than SeaGap metres of deep water lie on the straight way between two points.</summary>
    bool SeaBetween(double ax, double az, double bx, double bz)
    {
        double d = Dist(ax, az, bx, bz), run = 0;
        for (double s = 2; s < d; s += 2)
        {
            run = GroundAt(ax + (bx - ax) * s / d, az + (bz - az) * s / d) < WaterLevel - 1.35f ? run + 2 : 0;
            if (run >= SeaGap) return true;
        }
        return false;
    }

    void BoardShip(int netId, Player p, BoatCommand c)
    {
        var b = Boats.Get(c.Boat);
        if (b == null || !b.Spec.Orderable)
        {
            ShipRefuse(netId, ShipTexts.Gone);
            return;
        }
        if (c.Hero)
        {
            if (HeroMayBoard(netId, b)) BoardHero(netId, p, b);
            else ShipRefuse(netId, ShipTexts.NotYours);
        }
        if (Units == null || c.Units == null || c.Units.Count == 0 || TooManyUnits(netId, c.Units)) return;
        if (!CanControl(netId, b.Team))
        {
            ShipRefuse(netId, ShipTexts.NotYours);
            return;
        }
        int room = b.Free - _boarders.Count(w => w.Value.Ship == b.Id && !c.Units.Contains(w.Key));
        var units = c.Units.Distinct().Select(Units.Get).Where(u => u != null && u.Team == b.Team && !CombatRules.IsHostile(u) && UnitRules.CanSail(u))
            .OrderBy(u => Dist(u.X, u.Z, b.X, b.Z)).ToList();
        if (units.Count > Math.Max(0, room)) ShipRefuse(netId, ShipTexts.Full);
        units = units.Take(Math.Max(0, room)).ToList();
        if (units.Count == 0) return;
        ClearQueues(units); // 0.49
        _fetched.Remove(b.Id);
        var landing = LandingOf(b);
        bool fetch = landing is not { } l || SeaBetween(units[0].X, units[0].Z, l.X, l.Z);
        for (int i = 0; i < units.Count; i++)
        {
            var u = units[i];
            Reset(u, UnitOrder.Move);
            u.BoatTrip = b.Id;
            var (ox, oz) = UnitRules.FormationOffset(i, units.Count);
            (u.GoalX, u.GoalZ) = fetch ? (u.X, u.Z) : (landing.Value.X + ox * 0.6, landing.Value.Z + oz * 0.6);
            _unitsDirty.Add(u.Id);
            _boarders[u.Id] = new Boarder { Ship = b.Id };
        }
        if (fetch) FetchPeople(b, units[0].X, units[0].Z, netId);
        FlushUnits();
    }

    /// <summary>The ship sails to the shore next to people who cannot reach it (once per boarding order); false = not possible.</summary>
    bool FetchPeople(Boat b, double x, double z, int askedBy = 0)
    {
        if (_fetching.Contains(b.Id)) return true;
        if (_fetched.Contains(b.Id) || b.Order != BoatOrder.Idle) return false;
        InterruptTrip(b); // 0.52: people first
        if (!SailTo(b.Id, x, z)) return false;
        _fetched.Add(b.Id);
        _fetching.Add(b.Id);
        if (askedBy != 0) Sink?.Send(askedBy, new NoticeEvent(string.Format(ShipTexts.Comes, b.Spec.TheName), false));
        return true;
    }

    void ShipCourseEnded(Boat b)
    {
        if (!_fetching.Remove(b.Id)) return;
        foreach (var w in _boarders.Values)
            if (w.Ship == b.Id) (w.Ended, w.Tries) = (true, 0); // they look for the new landing place
    }

    /// <summary>PortalWalkEnded: the walk of a unit on its way to a ship ended; it waits there (true) for TickShips.</summary>
    bool BoatWalkEnded(Unit u)
    {
        if (u.BoatTrip == 0) return false;
        if (u.BoatTrip == Ashore)
        {
            WaitAshore(u);
            return true;
        }
        if (!_boarders.TryGetValue(u.Id, out var w)) _boarders[u.Id] = w = new Boarder { Ship = u.BoatTrip };
        w.Ended = true;
        u.Activity = UnitActivity.Idle;
        return true;
    }

    void TickShips(double dt)
    {
        foreach (var b in Fleet.Afloat) // heroes go where their ship goes
            if (b.Heroes != null)
                foreach (var h in b.Heroes)
                    if (h.Net != 0 && _players.TryGetValue(h.Net, out var p)) (p.X, p.Z, p.Swimming) = (b.X, b.Z, false);
        _shipTick += dt;
        if (_shipTick < 0.25) return;
        _shipTick = 0;
        TickBoarders();
    }

    /// <summary>Every tick, also without ships: returning players, unit ids of passengers (TickBoats calls it first).</summary>
    void TickSeats()
    {
        if (_seatChecked.Count != _players.Count)
            foreach (int netId in _players.Keys.ToList()) SeatReturning(netId);
        if (Units == null || ReferenceEquals(_boardersFor, Units)) return;
        _boardersFor = Units; // a loaded world
        _boarders.Clear();
        Units.ReserveIds(Math.Max(Boats.MaxUnitId, CaveStates?.Raids.MaxUnitId ?? 0)); // 0.53: and of soldiers in a cave
        foreach (var u in Units.All)
            if (u.BoatTrip > 0) _boarders[u.Id] = new Boarder { Ship = u.BoatTrip, Ended = true };
    }

    void TickBoarders()
    {
        if (_boarders.Count == 0 || Units == null) return;
        _boardDone.Clear();
        bool changed = false;
        foreach (var (id, w) in _boarders.ToList())
        {
            var u = Units.Get(id);
            if (u == null || u.BoatTrip != w.Ship || u.Order != UnitOrder.Move) // gone, or another order (Reset clears BoatTrip)
            {
                if (u != null && u.BoatTrip == w.Ship) u.BoatTrip = 0;
                _boardDone.Add(id);
                continue;
            }
            var b = Boats.Get(w.Ship);
            string why = b == null ? ShipTexts.Gone : b.Free <= 0 ? ShipTexts.Full : null;
            if (why == null && Dist(u.X, u.Z, b.X, b.Z) <= ShoreRules.Reach(b.Spec) + 1 && b.Speed < 1.5f && !_fetching.Contains(b.Id))
            {
                _boardDone.Add(id);
                TakeAboard(u, b);
                changed = true;
                continue;
            }
            if (why == null && (!w.Ended || b.Moving)) continue; // on his way, or the ship is
            if (why == null)
            {
                var landing = ++w.Tries <= 2 ? LandingOf(b) : null;
                if (landing is { } l && !SeaBetween(u.X, u.Z, l.X, l.Z))
                {
                    w.Ended = false;
                    (u.GoalX, u.GoalZ) = (l.X, l.Z);
                    StopWalking(Brain(u));
                    _unitsDirty.Add(u.Id);
                    changed = true;
                    continue;
                }
                if (FetchPeople(b, u.X, u.Z)) continue;
                why = ShipTexts.NoWay;
            }
            _boardDone.Add(id);
            changed = true;
            StopPortalTrip(u, why); // idle where he is, one notice per clan and reason
        }
        foreach (long id in _boardDone) _boarders.Remove(id);
        TellStoppedTrips();
        if (changed) FlushUnits();
    }

    /// <summary>The unit vanishes into the ship.</summary>
    void TakeAboard(Unit u, Boat b)
    {
        Reset(u, UnitOrder.Idle);
        ReturnCart(u); // 0.45: before the copy goes aboard
        u.Activity = UnitActivity.Idle;
        (u.X, u.Z, u.WaitReason) = (b.X, b.Z, null);
        (b.Crew ??= new List<Unit>()).Add(u.Clone());
        _combat.Remove(u.Id);
        _fleeInfo.Remove(u.Id);
        _hurt.Remove(u.Id);
        _unitsDirty.Remove(u.Id);
        RemoveUnit(u.Id);
        BoatChanged(b);
        ShipBoarded?.Invoke(b, u.Id, 0, true);
    }

    // ---------------------------------------------------------------- getting off

    void LeaveShip(int netId, BoatCommand c)
    {
        var own = ShipOf(netId);
        var b = c.Boat != 0 ? Boats.Get(c.Boat) : own;
        if (b == null)
        {
            ShipRefuse(netId, ShipTexts.Gone);
            return;
        }
        bool control = CanControl(netId, b.Team), all = control && !c.Hero && (c.Units == null || c.Units.Count == 0);
        if (!control && b != own)
        {
            ShipRefuse(netId, ShipTexts.NotYours);
            return;
        }
        var units = !control || b.Crew == null ? new List<Unit>() : all ? b.Crew.ToList() : b.Crew.Where(u => c.Units?.Contains(u.Id) == true).ToList();
        var heroes = b.Heroes?.Where(h => all || ((c.Hero || !control) && h.Net == netId)).ToList() ?? new List<BoatHero>();
        if (units.Count + heroes.Count == 0) return;
        if (LandingOf(b) is not { } land)
        {
            ShipRefuse(netId, ShipTexts.FarShore);
            return;
        }
        if (b.Order != BoatOrder.Idle) StopBoat(b.Id);
        PutAshore(b, units, heroes, land.X, land.Z, land.Wading);
    }

    /// <summary>Puts people of a ship onto free places around (x, z).</summary>
    void PutAshore(Boat b, List<Unit> units, List<BoatHero> heroes, double x, double z, bool wading)
    {
        var near = Units?.All.Where(u => Dist(u.X, u.Z, x, z) < 15).ToList() ?? new List<Unit>(); // who got off before stands there
        var spots = ShoreRules.Spots(x, z, units.Count + heroes.Count, GroundAt, (px, pz) => ShoreFree(px, pz) && !near.Any(u => Dist(u.X, u.Z, px, pz) < 0.55));
        int i = 0;
        foreach (var h in heroes)
        {
            var at = spots[i++];
            if (h.Net != 0) HeroAshore(h.Net, at.X, at.Z);
            else
            {
                b.Heroes?.Remove(h);
                Boats.Strand(h.Player, at.X, at.Z); // not connected: there he wakes up
            }
        }
        if (b.Heroes is { Count: 0 }) b.Heroes = null;
        var dry = wading && units.Count > 0 ? WaterRules.NearestLand(GroundAt, x, z, ShoreRules.WadeHome + 20, ShoreFree) : null;
        bool home = NearHome(b.Team, x, z);
        foreach (var u in units)
        {
            var at = spots[i++];
            b.Crew.RemoveAll(o => o.Id == u.Id);
            (u.X, u.Z, u.GoalX, u.GoalZ, u.Team) = (at.X, at.Z, at.X, at.Z, b.Team);
            var back = Units.Upsert(u.Clone());
            Sink?.Broadcast(new UnitUpsertEvent(back.Clone()));
            if (dry is { } d)
            {
                var (ox, oz) = UnitRules.FormationOffset(i, units.Count);
                Reset(back, UnitOrder.Move);
                (back.GoalX, back.GoalZ) = (d.X + ox * 0.7, d.Z + oz * 0.7);
                if (!home) back.BoatTrip = Ashore;
            }
            else if (MilitaryRules.IsSoldier(back)) TroopIdle(back);
            else if (home) SetIdle(back);
            else WaitAshore(back);
            _unitsDirty.Add(back.Id);
            ShipBoarded?.Invoke(b, back.Id, 0, false);
        }
        if (b.Crew is { Count: 0 }) b.Crew = null;
        BoatChanged(b);
        if (units.Count > 0) FlushUnits();
    }

    /// <summary>Idle on a foreign shore: no work from the job board until the player orders something.</summary>
    void WaitAshore(Unit u)
    {
        if (MilitaryRules.IsSoldier(u))
        {
            TroopIdle(u);
            return;
        }
        SetIdle(u);
        u.BoatTrip = Ashore;
        _unitsDirty.Add(u.Id);
    }

    bool NearHome(int team, double x, double z) => Buildings != null && Buildings.All.Any(b => VillageRules.TeamOf(b) == team && DropOffCheck(b) && b.GetFootprint().DistanceTo(x, z) <= HomeShore);

    // ---------------------------------------------------------------- damage

    /// <summary>Damage to a ship (no enemy does it yet); at 0 health it sinks. True = sunk.</summary>
    public bool HurtBoat(long id, float amount)
    {
        if (Boats.Get(id) is not { } b || !float.IsFinite(amount)) return false;
        b.Damage = Math.Clamp(b.Damage + amount, 0f, b.Spec.Health);
        if (b.HealthLeft <= 0f) return SinkBoat(id);
        BoatChanged(b);
        return false;
    }

    /// <summary>The ship goes down; everybody aboard gets to the nearest land.</summary>
    public bool SinkBoat(long id)
    {
        if (Boats.Get(id) is not { } b) return false;
        bool people = b.Aboard > 0;
        if (people)
        {
            (double X, double Z) land = (b.X, b.Z);
            if (LandingOf(b) is { Wading: false } l) land = (l.X, l.Z);
            else if (WaterRules.NearestLand(GroundAt, b.X, b.Z, 12000, (x, z) => InWaterBounds(x, z) && ShoreFree(x, z)) is { } far) land = far;
            else if (Buildings?.All.FirstOrDefault(o => VillageRules.TeamOf(o) == b.Team && DropOffCheck(o)) is { } store) land = DoorExit(store);
            PutAshore(b, b.Crew?.ToList() ?? new List<Unit>(), b.Heroes?.ToList() ?? new List<BoatHero>(), land.X, land.Z, false);
        }
        NoticeTeam(b.Team, string.Format(people ? ShipTexts.Sunk : ShipTexts.SunkEmpty, b.Spec.TheName));
        if (b.Hold != null) NoticeTeam(b.Team, $"Mit dem Schiff verloren: {ShipTradeRules.CargoText(b)}"); // 0.52
        _shipRepairPaid.Remove(id);
        return RemoveBoat(id, sunk: true);
    }

    bool InWaterBounds(double x, double z) => WaterBounds is not { } w || (x > w.MinX && x < w.MaxX && z > w.MinZ && z < w.MaxZ);

    /// <summary>A clan took over another one: its ships and everybody aboard (MergeTeam).</summary>
    void MergeShips(int from, int to)
    {
        foreach (var b in Boats.All.Where(b => b.Team == from).ToList())
        {
            b.Team = to;
            foreach (var u in b.Crew ?? new List<Unit>()) u.Team = to;
            BoatChanged(b);
        }
    }
}
