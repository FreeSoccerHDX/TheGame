using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.52 trading ships (rules, numbers and texts: src/Game/ShipTrade.cs). ShipTradeCommand:
// - "reach": which settlements the ship can trade with. The harbour is the nearest one the ship reaches; the landing places of
//   the settlements (DockSearch) and the routes between them are searched in slices (ReachWorkPerTick), a part of its own
//   beside the routes of the boats. Every question is answered at once with what is known (ShipReachEvent); the window asks
//   again while something is missing.
// - "start": puts the ship on a trip (Boat.Trip). TickTrip sails it: harbour (unload, wait for goods, stock and room, load),
//   settlement (the carriers need their time, then FactionRules.TradeRefusal and Swap as in the hero's Trade), back again.
// - "unload": only brings the cargo to the harbour; "end": the trip ends where the ship is.
// Goods are always in one place: the village store, a hold or a settlement. What does not fit into the store stays aboard.
// An order by hand (sail, stop, helm, fetching people) ends the trip, the cargo stays aboard. A sunk ship takes it down.
public sealed partial class GameAuthority
{
    /// <summary>Points looked at for landing places and routes to settlements per tick.</summary>
    public const int ReachWorkPerTick = 600;

    /// <summary>What a trip needs besides its saved state.</summary>
    sealed class TripRun
    {
        public (double X, double Z)? Target;
        public int Tries;
        /// <summary>Seconds until the next try to sail or look for goods.</summary>
        public double Pause;
        public double SinceSent;
    }

    /// <summary>The harbour a ship trades from: tried one after the other, the nearest first.</summary>
    sealed class HomeSearch
    {
        public string Kind;
        public double X, Z;
        public int Version;
        public List<long> Harbours;
        public int At;
        public WaterRoute Route;
        public bool Done;
        public long Harbour;
    }

    sealed class ReachSearch
    {
        public (long Harbour, int Faction, string Kind) Key;
        public int Version;
        public ShoreSpot From;
        public SettlementSite Site;
        public DockSearch Docks;
        public int At;
        public WaterRoute Route;
        public ShipReach Result;
    }

    readonly Dictionary<long, TripRun> _trips = new();
    readonly Dictionary<long, HomeSearch> _shipHomes = new();
    readonly Dictionary<(long, int, string), ReachSearch> _reach = new();
    readonly List<object> _reachQueue = new();
    double _tripTick;

    /// <summary>A trading ship did something: "start", "load", "trade", "turn", "unload", "end" and a detail (tests, logs).</summary>
    public event Action<Boat, string, string> ShipTraded;

    // ---------------------------------------------------------------- commands

    bool HandleShipTrade(int netId, GameCommand command)
    {
        if (command is not ShipTradeCommand c) return false;
        var b = Boats.Get(c.Boat);
        if (b == null || !b.Spec.Orderable || b.Spec.Hold <= 0)
        {
            ShipRefuse(netId, ShipTexts.Gone);
            return true;
        }
        if (!CanControl(netId, b.Team))
        {
            ShipRefuse(netId, ShipTexts.NotYours);
            return true;
        }
        switch (c.Op)
        {
            case "reach":
                Sink?.Send(netId, ReachOf(b));
                break;
            case "start":
                if (StartTrip(b, c) is { } why) ShipRefuse(netId, why);
                break;
            case "unload":
                if (UnloadTrip(b) is { } not) ShipRefuse(netId, not);
                break;
            case "end":
                StopBoat(b.Id);
                InterruptTrip(b);
                break;
        }
        return true;
    }

    string StartTrip(Boat b, ShipTradeCommand c)
    {
        EnsureFactionStates();
        var site = Settlements?.Get(c.Faction);
        var s = FactionStates?.Get(c.Faction);
        if (site == null || s == null) return ShipTradeRules.TextGone;
        if (ShipTradeRules.Refusal(s, c.Offer, b.Team) is { } why) return why;
        var o = FactionDatabase.Archetype(s.Archetype).Offers[c.Offer];
        if (c.Count < 1 || c.Count > ShipTradeRules.MostSwaps(b.Spec, o, s)) return ShipTradeRules.TextTooMuch;
        var home = HomeOf(b);
        if (!home.Done) return ShipTradeRules.TextSearching;
        if (home.Harbour == 0 || Buildings.Get(home.Harbour) is not { } yard) return ShipTradeRules.TextNoHarbour;
        var r = ReachFrom(yard, site, b.Kind);
        if (r is not { Known: true }) return ShipTradeRules.TextSearching;
        if (!r.Reached) return ShipTradeRules.TextNoReach;
        var t = new ShipTrip
        {
            Faction = site.Id, Offer = c.Offer, Give = o.Give, Get = o.Get, Count = c.Count, Repeat = c.Repeat, Harbour = yard.Id,
            DockX = r.X, DockZ = r.Z, Shore = r.Shore, Length = r.Length,
        };
        SetTrip(b, t);
        ShipTraded?.Invoke(b, "start", FormattableString.Invariant($"{site.Name} offer {c.Offer} x{c.Count} repeat {c.Repeat} way {r.Length:0} m shore {r.Shore:0} m"));
        return null;
    }

    string UnloadTrip(Boat b)
    {
        if (ShipTradeRules.Cargo(b) == 0) return ShipTradeRules.TextNoCargo;
        if (HarbourFor(b) is not { } yard) return ShipTradeRules.TextNoHarbour;
        SetTrip(b, new ShipTrip { Harbour = yard.Id, Back = true });
        return null;
    }

    void SetTrip(Boat b, ShipTrip t)
    {
        b.Trip = t;
        _trips[b.Id] = new TripRun();
        _fetching.Remove(b.Id);
        TickTrip(b, 0);
        BoatChanged(b);
    }

    /// <summary>An order by hand: the trip is over, the cargo stays aboard.</summary>
    void InterruptTrip(Boat b)
    {
        if (b.Trip == null) return;
        EndTrip(b, string.Format(ShipTradeRules.Cargo(b) > 0 ? ShipTradeRules.TextStopped : ShipTradeRules.TextStoppedEmpty, b.Spec.TheName));
    }

    void EndTrip(Boat b, string notice)
    {
        b.Trip = null;
        _trips.Remove(b.Id);
        BoatChanged(b);
        if (notice != null) NoticeTeam(b.Team, notice);
        ShipTraded?.Invoke(b, "end", notice ?? "");
    }

    // ---------------------------------------------------------------- which settlements

    IEnumerable<Building> HarboursOf(int team) => Buildings == null ? Enumerable.Empty<Building>()
        : Buildings.All.Where(b => b.Def == HarbourRules.Harbour && b.Construction == null && VillageRules.TeamOf(b) == team && HarbourSpot(b) != null);

    double HarbourWay(Boat b, Building h) => HarbourSpot(h) is { } s ? Dist(b.X, b.Z, s.LaunchX, s.LaunchZ) : double.MaxValue;

    /// <summary>The harbour a ship reaches, searched again when it moved to another place.</summary>
    HomeSearch HomeOf(Boat b)
    {
        int version = Water.ObstacleVersion;
        var all = HarboursOf(b.Team).ToList();
        if (_shipHomes.TryGetValue(b.Id, out var h))
        {
            if (h.Version == version && Dist(h.X, h.Z, b.X, b.Z) < 150 && h.Harbours.Count == all.Count && all.All(o => h.Harbours.Contains(o.Id))) return h;
            _reachQueue.Remove(h);
        }
        h = new HomeSearch { Kind = b.Kind, X = b.X, Z = b.Z, Version = version, Harbours = all.OrderBy(o => HarbourWay(b, o)).Select(o => o.Id).ToList() };
        if (h.Harbours.Count == 0) h.Done = true;
        else if (HarbourWay(b, Buildings.Get(h.Harbours[0])) <= ShipTradeRules.Near) (h.Done, h.Harbour) = (true, h.Harbours[0]);
        else _reachQueue.Add(h);
        return _shipHomes[b.Id] = h;
    }

    /// <summary>The harbour to bring cargo to: the one the search found, the ship's own, the nearest.</summary>
    Building HarbourFor(Boat b)
    {
        var all = HarboursOf(b.Team).ToList();
        long known = _shipHomes.TryGetValue(b.Id, out var h) && h.Done ? h.Harbour : 0;
        return all.FirstOrDefault(o => o.Id == known) ?? all.FirstOrDefault(o => o.Id == b.Home) ?? all.OrderBy(o => HarbourWay(b, o)).FirstOrDefault();
    }

    /// <summary>What is known about the way from a harbour to a settlement (starts the search).</summary>
    ShipReach ReachFrom(Building yard, SettlementSite site, string kind)
    {
        if (HarbourSpot(yard) is not { } from) return null;
        var key = (yard.Id, site.Id, kind);
        int version = Water.ObstacleVersion;
        if (_reach.TryGetValue(key, out var r) && r.Version == version) return r.Result;
        double x = site.Hall?.X ?? site.X, z = site.Hall?.Z ?? site.Z;
        if (r != null) _reachQueue.Remove(r);
        _reach[key] = r = new ReachSearch
        {
            Key = key, Version = version, From = from, Site = site, Docks = new DockSearch(Water, x, z, BoatRules.Get(kind).MinDepth),
            Result = new ShipReach(site.Id, false, false, 0, 0, 0, 0),
        };
        _reachQueue.Add(r);
        return r.Result;
    }

    ShipReachEvent ReachOf(Boat b)
    {
        var list = new List<ShipReach>();
        long harbour;
        bool done;
        if (b.Trip is { Harbour: > 0 } t && Buildings?.Get(t.Harbour) != null) (harbour, done) = (t.Harbour, true); // asked under way: from there
        else if (HomeOf(b) is var h) (harbour, done) = (h.Harbour, h.Done);
        if (harbour != 0 && Buildings.Get(harbour) is { } yard && Settlements != null)
            foreach (var site in Settlements.Sites)
                if (FactionStates?.Get(site.Id) is { Abandoned: false } && ReachFrom(yard, site, b.Kind) is { } r) list.Add(r);
        return new ShipReachEvent(b.Id, harbour, !done || list.Any(r => !r.Known), list);
    }

    void TickReach()
    {
        int left = ReachWorkPerTick;
        while (left > 0 && _reachQueue.Count > 0)
        {
            bool done = _reachQueue[0] switch
            {
                HomeSearch h => StepHome(h, ref left),
                ReachSearch r => StepReach(r, ref left),
                _ => true,
            };
            if (!done) return;
            _reachQueue.RemoveAt(0);
        }
    }

    static bool StepRoute(WaterRoute route, ref int left)
    {
        int before = route.Work;
        bool done = route.Step(left);
        left -= Math.Max(1, route.Work - before);
        return done;
    }

    bool StepHome(HomeSearch h, ref int left)
    {
        if (h.Version != Water.ObstacleVersion) return h.Done = true; // asked again it starts anew
        while (h.At < h.Harbours.Count)
        {
            if (h.Route == null)
            {
                if (HarbourSpot(Buildings?.Get(h.Harbours[h.At])) is not { } s)
                {
                    h.At++;
                    continue;
                }
                h.Route = new WaterRoute(Water, h.X, h.Z, s.LaunchX, s.LaunchZ, BoatRules.Get(h.Kind).MinDepth);
            }
            if (!StepRoute(h.Route, ref left)) return false;
            bool found = h.Route.Status == RouteStatus.Found;
            h.Route = null;
            if (found)
            {
                h.Harbour = h.Harbours[h.At];
                break;
            }
            h.At++;
        }
        return h.Done = true;
    }

    bool StepReach(ReachSearch r, ref int left)
    {
        if (r.Version != Water.ObstacleVersion)
        {
            _reach.Remove(r.Key); // a pier was built: the next question starts anew
            return true;
        }
        if (!r.Docks.Done)
        {
            bool done = r.Docks.Step(left);
            left = 0; // the rest next tick
            if (!done) return false;
        }
        while (r.At < r.Docks.Docks.Count)
        {
            var (x, z) = r.Docks.Docks[r.At];
            r.Route ??= new WaterRoute(Water, r.From.LaunchX, r.From.LaunchZ, x, z, BoatRules.Get(r.Key.Kind).MinDepth);
            if (left <= 0 || !StepRoute(r.Route, ref left)) return false;
            var route = r.Route;
            r.Route = null;
            if (route.Status == RouteStatus.Found)
            {
                r.Result = new ShipReach(r.Site.Id, true, true, x, z, Math.Round(Dist(x, z, r.Site.Hall?.X ?? r.Site.X, r.Site.Hall?.Z ?? r.Site.Z)), Math.Round(Math.Max(1, route.Length)));
                return true;
            }
            r.At++;
        }
        r.Result = new ShipReach(r.Site.Id, true, false, 0, 0, 0, 0);
        return true;
    }

    // ---------------------------------------------------------------- the trip

    void TickTrades(double dt)
    {
        TickReach();
        _tripTick += dt;
        if (_tripTick < 0.5) return;
        double step = _tripTick;
        _tripTick = 0;
        foreach (var b in Boats.All.Where(b => b.Trip != null).ToList())
        {
            var t = b.Trip;
            var (stage, wait, cargo) = (t.Stage, t.Wait, ShipTradeRules.Cargo(b));
            TickTrip(b, step);
            if (b.Trip == null) continue; // ended, sent
            var run = RunOf(b);
            run.SinceSent += step;
            if (stage == t.Stage && wait == t.Wait && cargo == ShipTradeRules.Cargo(b) && (run.SinceSent < 5 || t.Eta <= 0)) continue;
            run.SinceSent = 0;
            BoatChanged(b);
        }
    }

    TripRun RunOf(Boat b)
    {
        if (!_trips.TryGetValue(b.Id, out var r)) _trips[b.Id] = r = new TripRun();
        return r;
    }

    string SiteName(int faction) => Settlements?.Get(faction)?.Name ?? "";

    void TickTrip(Boat b, double dt)
    {
        var t = b.Trip;
        var run = RunOf(b);
        run.Pause -= dt;
        switch (t.Stage)
        {
            case TripStage.Home:
                if (!HarbourReady(b, t))
                {
                    t.Wait = ShipTradeRules.TextNoHarbour;
                    if (b.Order != BoatOrder.Idle) StopBoat(b.Id);
                    run.Target = null;
                    break;
                }
                if (SailTrip(b, run, t.HomeX, t.HomeZ) is not { } home) break;
                if (!home) t.Wait = ShipTradeRules.TextNoWay; // tried again after a while
                else
                {
                    (t.Stage, t.Wait) = (TripStage.Harbour, "");
                    AtHarbour(b, t, run);
                }
                break;
            case TripStage.Harbour:
                if (Dist(b.X, b.Z, t.HomeX, t.HomeZ) > ShipTradeRules.Near * 1.5 || !HarbourReady(b, t)) t.Stage = TripStage.Home; // it drifted off, or the harbour is gone
                else AtHarbour(b, t, run);
                break;
            case TripStage.Loading:
                if ((t.Left -= dt) > 0) break;
                (t.Left, t.Stage) = (0, TripStage.Out);
                SailTrip(b, run, t.DockX, t.DockZ);
                break;
            case TripStage.Out:
                if (TripRefusal(b, t) is { } no) TurnBack(b, t, no, ending: true);
                else if (SailTrip(b, run, t.DockX, t.DockZ) is { } there)
                {
                    if (there) (t.Stage, t.Left) = (TripStage.Trading, ShipTradeRules.TradeSeconds(t.Shore));
                    else TurnBack(b, t, ShipTradeRules.TextNoWay, ending: true);
                }
                break;
            case TripStage.Trading:
                if (TripRefusal(b, t) is { } why) TurnBack(b, t, why, ending: true);
                else if (Dist(b.X, b.Z, t.DockX, t.DockZ) > ShipTradeRules.Near * 1.5) t.Stage = TripStage.Out;
                else if ((t.Left -= dt) <= 0) TradeFromShip(b, t);
                break;
        }
        if (b.Trip == t) t.Eta = t.Wait.Length > 0 ? 0 : Math.Ceiling(EtaOf(b, t));
    }

    /// <summary>Tests: the ship lies at the goal of its trip at once, and loading or trading is done.</summary>
    public void HurryTrip(long id)
    {
        if (Boats?.Get(id) is not { Trip: { } t } b) return;
        t.Left = Math.Min(t.Left, 0.1);
        if (t.Stage is not (TripStage.Home or TripStage.Out)) return;
        StopBoat(id);
        (b.X, b.Z) = t.Stage == TripStage.Home ? (t.HomeX, t.HomeZ) : (t.DockX, t.DockZ);
    }

    double EtaOf(Boat b, ShipTrip t)
    {
        double leg = ShipTradeRules.SailSeconds(b.Spec, Fleet.LeftOf(b)), back = ShipTradeRules.SailSeconds(b.Spec, t.Length), trade = ShipTradeRules.TradeSeconds(t.Shore);
        return t.Stage switch
        {
            TripStage.Home => leg,
            TripStage.Loading => t.Left + 2 * back + trade,
            TripStage.Out => leg + trade + back,
            TripStage.Trading => t.Left + back,
            _ => 0,
        };
    }

    /// <summary>The harbour of the trip stands (or another one took its place); keeps HomeX/HomeZ.</summary>
    bool HarbourReady(Boat b, ShipTrip t)
    {
        var yard = Buildings?.Get(t.Harbour);
        if (yard == null || yard.Construction != null || VillageRules.TeamOf(yard) != b.Team || HarbourSpot(yard) == null)
        {
            yard = HarbourFor(b);
            if (yard == null) return false;
            t.Harbour = yard.Id;
            t.Length = 0; // the way to the settlement is another one
            if (t.Wait == ShipTradeRules.TextNoHarbour) t.Wait = "";
        }
        var s = HarbourSpot(yard).Value;
        (t.HomeX, t.HomeZ) = (s.LaunchX, s.LaunchZ);
        return true;
    }

    /// <summary>Sails on to (x, z): true = lies there, false = no way after three tries, null = under way.</summary>
    bool? SailTrip(Boat b, TripRun run, double x, double z)
    {
        bool fresh = run.Target != (x, z);
        if (fresh) (run.Target, run.Tries, run.Pause) = ((x, z), 0, 0);
        if (b.Order == BoatOrder.Idle && Dist(b.X, b.Z, x, z) <= ShipTradeRules.Near)
        {
            run.Tries = 0;
            return true;
        }
        if (!fresh && b.Order != BoatOrder.Idle) return null;
        if (run.Pause > 0) return null;
        if (run.Tries >= 3)
        {
            (run.Tries, run.Pause) = (0, ShipTradeRules.RetryEvery);
            return false;
        }
        run.Tries++;
        if (b.Trip.Wait == ShipTradeRules.TextNoWay) b.Trip.Wait = "";
        SailTo(b.Id, x, z);
        return null;
    }

    /// <summary>Why the settlement never takes this trade now (gone, hostile, another offer), or null.</summary>
    string TripRefusal(Boat b, ShipTrip t)
    {
        var s = FactionStates?.Get(t.Faction);
        if (Settlements?.Get(t.Faction) == null) return ShipTradeRules.TextGone;
        if (ShipTradeRules.Refusal(s, t.Offer, b.Team) is { } why) return why;
        var o = FactionDatabase.Archetype(s.Archetype).Offers[t.Offer];
        return o.Give != t.Give || o.Get != t.Get ? FactionRules.TradeRefusal(s, -1, b.Team) : null;
    }

    void TurnBack(Boat b, ShipTrip t, string why, bool ending)
    {
        (t.Stage, t.Left, t.Back) = (TripStage.Home, 0, true);
        t.Ending |= ending;
        NoticeTeam(b.Team, $"{b.Spec.TheName} kehrt um ({SiteName(t.Faction)}): {why}");
        ShipTraded?.Invoke(b, "turn", why);
    }

    /// <summary>Cargo into the store as far as there is room; true = the hold is empty.</summary>
    bool UnloadCargo(Boat b)
    {
        if (b.Hold == null) return true;
        if (Village == null) return false;
        var keys = new List<string>();
        foreach (var h in b.Hold.ToList())
        {
            int n = Math.Min(h.Count, FreeOf(b.Team, h.Item, fresh: true));
            if (n <= 0) continue;
            Village.Add(b.Team, h.Item, ShipTradeRules.Take(b, h.Item, n));
            keys.Add(h.Item);
            ShipTraded?.Invoke(b, "unload", FormattableString.Invariant($"{h.Item}x{n}"));
        }
        if (keys.Count > 0) SyncVillage(b.Team, keys.ToArray());
        return b.Hold == null;
    }

    void AtHarbour(Boat b, ShipTrip t, TripRun run)
    {
        if (run.Pause > 0) return;
        run.Pause = ShipTradeRules.LookEvery;
        if (!UnloadCargo(b))
        {
            t.Wait = $"Lager voll, noch an Bord: {ShipTradeRules.CargoText(b)}";
            return;
        }
        if (t.Back)
        {
            string brought = t.Brought > 0 ? $"{b.Spec.TheName} ist zurück aus {SiteName(t.Faction)}: {FactionRules.Amount(t.Get, t.Brought)}" : t.Faction < 0 ? $"{b.Spec.TheName} hat die Ware ausgeladen" : null;
            if (t.Brought > 0) t.Runs++;
            (t.Back, t.Brought) = (false, 0);
            if (!t.Repeat || t.Ending || t.Faction < 0)
            {
                EndTrip(b, brought);
                return;
            }
        }
        if (TripRefusal(b, t) is { } no)
        {
            EndTrip(b, $"{b.Spec.TheName} beendet die Handelsfahrt nach {SiteName(t.Faction)}: {no}");
            return;
        }
        if (t.Length <= 0) // another harbour than at the start
        {
            var r = ReachFrom(Buildings.Get(t.Harbour), Settlements.Get(t.Faction), b.Kind);
            if (r is not { Known: true })
            {
                t.Wait = ShipTradeRules.TextSearching;
                return;
            }
            if (!r.Reached)
            {
                EndTrip(b, $"{b.Spec.TheName} beendet die Handelsfahrt nach {SiteName(t.Faction)}: {ShipTradeRules.TextNoReach}");
                return;
            }
            (t.DockX, t.DockZ, t.Shore, t.Length) = (r.X, r.Z, r.Shore, r.Length);
        }
        t.Wait = MissingFor(b, t);
        if (t.Wait.Length > 0) return;
        var s = FactionStates.Get(t.Faction);
        var o = FactionDatabase.Archetype(s.Archetype).Offers[t.Offer];
        ShipTradeRules.Put(b, o.Give, Village.Take(b.Team, o.Give, o.GiveCount * t.Count));
        SyncVillage(b.Team, o.Give);
        (t.Stage, t.Left) = (TripStage.Loading, ShipTradeRules.LoadSeconds(ShipTradeRules.Cargo(b)));
        ShipTraded?.Invoke(b, "load", ShipTradeRules.CargoText(b));
    }

    /// <summary>"" or what the trip waits for; what other ships of the clan are fetching there counts as taken.</summary>
    string MissingFor(Boat b, ShipTrip t)
    {
        if (Village == null) return FactionRules.TextNoRoom;
        var s = FactionStates.Get(t.Faction);
        var o = FactionDatabase.Archetype(s.Archetype).Offers[t.Offer];
        if (o.GiveCount * t.Count > b.Spec.Hold) return ShipTradeRules.TextTooMuch;
        int have = Village.Count(b.Team, o.Give), need = o.GiveCount * t.Count;
        if (have < need) return $"Wartet auf {FactionRules.Amount(o.Give, need)} ({have} im Lager)";
        int swaps = 0, coming = 0;
        foreach (var other in Boats.All)
        {
            if (other == b || other.Team != b.Team || other.Trip is not { Faction: >= 0 } x) continue;
            bool going = x.Stage is TripStage.Loading or TripStage.Out or TripStage.Trading;
            if (going && x.Faction == t.Faction && x.Offer == t.Offer) swaps += x.Count;
            if (x.Get == t.Get) coming += going && FactionStates.Get(x.Faction) is { } f && FactionDatabase.Archetype(f.Archetype).Offers.ElementAtOrDefault(x.Offer) is { } y
                ? x.Count * FactionRules.GetCount(y, FactionRules.Stance(f, b.Team)) : other.Hold?.Where(h => h.Item == t.Get).Sum(h => h.Count) ?? 0;
        }
        int stock = Math.Max(0, (t.Offer < s.Stock.Count ? s.Stock[t.Offer] : 0) - swaps);
        if (stock < t.Count) return $"Wartet auf Vorrat in {SiteName(t.Faction)} ({stock} von {t.Count})";
        long room = (long)FreeOf(b.Team, o.Get, fresh: true) - coming;
        int get = t.Count * FactionRules.GetCount(o, FactionRules.Stance(s, b.Team));
        return room < get ? $"Wartet auf Platz im Lager für {FactionRules.Amount(o.Get, get)}" : "";
    }

    /// <summary>The settlement's carriers are back at the shore: swaps as often as stock and cargo allow.</summary>
    void TradeFromShip(Boat b, ShipTrip t)
    {
        var s = FactionStates.Get(t.Faction);
        var o = FactionDatabase.Archetype(s.Archetype).Offers[t.Offer];
        int given = 0, got = 0;
        for (int i = 0; i < t.Count; i++)
        {
            int aboard = b.Hold?.Where(h => h.Item == o.Give).Sum(h => h.Count) ?? 0, get = FactionRules.GetCount(o, FactionRules.Stance(s, b.Team));
            if (aboard < o.GiveCount || FactionRules.TradeRefusal(s, t.Offer, b.Team) != null || ShipTradeRules.Cargo(b) - o.GiveCount + get > b.Spec.Hold) break;
            ShipTradeRules.Take(b, o.Give, o.GiveCount);
            ShipTradeRules.Put(b, o.Get, get);
            FactionRules.Swapped(s, t.Offer, team: b.Team);
            given += o.GiveCount;
            got += get;
        }
        if (got == 0)
        {
            TurnBack(b, t, FactionRules.TradeRefusal(s, t.Offer, b.Team) ?? FactionRules.TextNoStock, ending: false);
            return;
        }
        (t.Stage, t.Left, t.Back, t.Brought) = (TripStage.Home, 0, true, got);
        PublishFaction(s);
        ShipTraded?.Invoke(b, "trade", FormattableString.Invariant($"{o.Give}x{given} -> {o.Get}x{got}"));
        FactionChanged?.Invoke(s.Id, "trade", FormattableString.Invariant($"team {b.Team} ship {b.Id} offer {t.Offer} {o.Give}x{given} -> {o.Get}x{got} relation {FactionRules.Relation(s, b.Team):0.0}"));
    }

    void ForgetShipTrade(long boat)
    {
        _trips.Remove(boat);
        if (_shipHomes.Remove(boat, out var h)) _reachQueue.Remove(h);
    }

    /// <summary>Another world: nothing of the old searches counts.</summary>
    void ResetShipTrade()
    {
        _trips.Clear();
        _shipHomes.Clear();
        _reach.Clear();
        _reachQueue.Clear();
    }
}
