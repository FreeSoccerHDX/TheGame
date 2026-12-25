using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.52 trading ships: landing places, a trip against the hero's price, refusals, waiting, and a count of all goods through everything that can go wrong.</summary>
public static class ShipTrade52Tests
{
    const int P1 = NetConst.HostNetId, P2 = 2, Team = VillageRules.DefaultTeam;
    const string Wood = "item.wood", Bread = "item.bread", Gold = OreMapRules.Gold;

    public static void Register(Action<string, Action> add)
    {
        add("shiptrade52: landing places: the nearest of every water, no ponds, none out of reach", Docks);
        add("shiptrade52: a trip swaps at the hero's price from the same stock and takes its time", OneTrip);
        add("shiptrade52: refused: unknown, hostile, unreachable, too much, no harbour, another clan", Refusals);
        add("shiptrade52: a standing route waits for goods, stock and room and says so", Waiting);
        add("shiptrade52: war or a lost settlement on the way: the ship turns round with everything", Turning);
        add("shiptrade52: an order by hand ends the trip, the cargo stays aboard and is unloaded; scrapping returns it", ByHand);
        add("shiptrade52: harbour gone: the ship waits with its cargo for another one", HarbourGone);
        add("shiptrade52: goods are neither lost nor doubled: two ships, a full store, saving under way, sinking", Ledger);
        add("shiptrade52: hold and trip are told to the own clan only; old saves load; trading needs the clan's right", Privacy);
    }

    /// <summary>Own land for x &lt; 0, 900 m of sea, the land of the settlements (4 m high) behind it.</summary>
    static float Ground(double x, double z) => (float)(x < 450 ? x < 0 ? Math.Min(4, 0.1 - x * 0.1) : Math.Max(-8, -x * 0.2) : x > 900 ? Math.Min(4, (x - 900) * 0.1) : Math.Max(-8, (x - 900) * 0.2));

    sealed class World
    {
        public GameAuthority A;
        public WaterTests.Sink S;
        public Building Yard;
        public string Why;
        public readonly List<string> Log = new();
        /// <summary>Given to and got from the settlements, and gone down with ships.</summary>
        public readonly Dictionary<string, int> Moved = new();
        public FactionState Site(int i) => A.FactionStates.Get(i);
        public int Store(string item) => A.Village.Count(Team, item);
        public int All(string item) => Store(item) + A.Boats.All.Sum(b => b.Hold?.Where(h => h.Item == item).Sum(h => h.Count) ?? 0);
        public Boat Ship(string kind = BoatRules.Large, double x = 20, double z = 12) => A.SpawnBoat(kind, Team, x, z);
        public void Send(GameCommand c, int net = P1) => A.Handle(net, c);
        public void Reach(Boat b)
        {
            for (int i = 0; i < 200; i++)
            {
                S.Events.Clear();
                Send(new ShipTradeCommand("reach", b.Id));
                if (S.Events.Select(e => e.Event).OfType<ShipReachEvent>().Last() is { Searching: false }) return;
                WaterTests.Run(A, 1);
            }
            throw new Exception("the search for landing places never ended");
        }
        public void Start(Boat b, int faction, int offer, int count, bool repeat = false)
        {
            Reach(b);
            Why = null;
            Send(new ShipTradeCommand("start", b.Id, faction, offer, count, repeat));
        }
    }

    static World Open(Func<double, double, float> ground = null)
    {
        Program.LoadRealData();
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        FactionDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "factions.json")));
        ground ??= Ground;
        var (a, s) = WaterTests.Open(ground, -30, 0);
        a.EnemySpawning = false;
        a.FactionRaids = false;
        a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = -44, Z = -4, Team = Team });
        for (int i = 0; i < 4; i++) a.Buildings.Add(new Building { Def = VillageRules.Storehouse, X = -70, Z = -30 + i * 12, Team = Team });
        a.Village = new VillageStore();
        a.Village.Add(Team, Wood, 150);
        a.Settlements = new FactionWorld(9, 1000, 1400, -700, 700, ground, () => (0, 0));
        a.EnsureFactionStates();
        foreach (var f in a.FactionStates.All)
        {
            f.Contacted.Add(Team);
            f.Relations[Team] = 0;
        }
        int east = Enumerable.Range(0, 4).First(r => LevelRules.Front(r) == (1, 0));
        var w = new World { A = a, S = s, Yard = a.Buildings.Add(new Building { Def = HarbourRules.Harbour, X = -7, Z = 10, Rotation = east, Team = Team }) };
        a.ShipRefused += (_, t) => w.Why = t;
        a.ShipTraded += (b, what, detail) => w.Log.Add($"{b.Id} {what} {detail}");
        a.FactionChanged += (_, what, detail) =>
        {
            if (what != "trade" || !detail.Contains("ship")) return;
            var part = detail.Split(' ');
            int arrow = Array.IndexOf(part, "->");
            void Count(string p, int sign) => w.Moved[p.Split('x')[0].Length > 0 ? p[..p.LastIndexOf('x')] : p] = w.Moved.GetValueOrDefault(p[..p.LastIndexOf('x')]) + sign * int.Parse(p[(p.LastIndexOf('x') + 1)..]);
            Count(part[arrow - 1], -1);
            Count(part[arrow + 1], 1);
        };
        Assert.True(a.Settlements.Sites.Count == 3, $"three settlements beyond the sea ({a.Settlements.Sites.Count})");
        return w;
    }

    static void Docks()
    {
        // A pond of 30 m beside the hall, a lake of 90 m radius behind it, sea from 600 m on.
        static float G(double x, double z)
        {
            double h = 4;
            void Hole(double cx, double r) => h = Math.Min(h, (Math.Sqrt((x - cx) * (x - cx) + z * z) - r) * 0.2);
            Hole(-60, 30);
            Hole(250, 90);
            return (float)Math.Max(-8, Math.Min(h, (600 - x) * 0.2));
        }
        var map = new WaterMap(G);
        float depth = BoatRules.Get(BoatRules.Large).MinDepth;
        var all = DockSearch.Run(map, 0, 0, depth);
        Assert.Equal(2, all.Count, "lake and sea, not the pond");
        Assert.True(all[0].X is > 155 and < 185 && Math.Abs(all[0].Z) < 20 && all[1].X is > 595 and < 620, $"the nearest point of each, the nearest first ({all[0]}, {all[1]})");
        Assert.True(all.All(d => map.OpenAt(d.X, d.Z, depth)), "navigable");
        Assert.Equal(1, DockSearch.Run(map, 0, 0, depth, 400).Count, "the sea is out of a smaller radius");
        Assert.Equal(0, DockSearch.Run(new WaterMap((_, _) => 3f), 0, 0, depth).Count, "no water");
        var slow = new DockSearch(map, 0, 0, depth);
        int steps = 0;
        while (!slow.Step(500)) steps++;
        Assert.True(steps > 20 && slow.Docks.SequenceEqual(all), "in slices the same");
    }

    static void OneTrip()
    {
        foreach (bool near in new[] { false, true })
        {
            var w = Open();
            var a = w.A;
            var ship = w.Ship();
            // The hero's price for the same swaps, in a world of its own.
            var hero = Open();
            var at = hero.A.Settlements.Get(0);
            hero.A.UpdatePosition(P1, at.X, at.Z, false);
            hero.Send(new FactionCommand(0, FactionAction.Trade, 0, 3));
            int heroGot = hero.Store(Bread), heroPaid = 150 - hero.Store(Wood);
            Assert.True(heroGot > 0 && heroPaid == 30, $"the hero trades ({heroPaid} -> {heroGot})");

            w.Start(ship, 0, 0, 3);
            Assert.True(w.Why == null && ship.Trip != null, "started: " + w.Why);
            var r = ship.Trip;
            Assert.True(r.Length is > 800 and < 1500 && r.Shore is > 80 and < 600, $"way {r.Length}, shore {r.Shore}");
            double t0 = a.Changes.Now, expected = ShipTradeRules.TripSeconds(ship.Spec, 30, r.Length, r.Shore);
            WaterTests.Run(a, 1);
            Assert.True(w.Store(Wood) == 120 && ShipTradeRules.Cargo(ship) == 30 && ship.Trip.Stage == TripStage.Loading, "goods from the store into the hold");
            Assert.True(ship.Trip.Eta > expected * 0.8 && ship.Trip.Eta < expected * 1.3, $"time told: {ship.Trip.Eta:0} of {expected:0}");
            WaterTests.Run(a, 900, () =>
            {
                if (near) a.UpdatePosition(P1, ship.X, ship.Z, false);
                return ship.Trip == null;
            });
            double took = a.Changes.Now - t0;
            Assert.True(ship.Trip == null && ship.Hold == null, "done, nothing left aboard");
            Assert.True(w.Store(Wood) == hero.Store(Wood) && w.Store(Bread) == heroGot, $"the hero's price: {150 - w.Store(Wood)} -> {w.Store(Bread)}, hero {heroPaid} -> {heroGot}");
            Assert.True(took > expected * 0.9 && took < expected * 1.6, $"took {took:0} s, planned {expected:0} s (near {near})");
            Assert.True(w.Site(0).Trades == 3 && Math.Abs(FactionRules.Relation(w.Site(0), Team)) > 0.1, "trades and relation of the settlement");
            Assert.True(w.S.Notice(P1).Contains(a.Settlements.Get(0).Name), "told: " + w.S.Notice(P1));
        }
    }

    static void Refusals()
    {
        var w = Open();
        var small = w.Ship(BoatRules.Small);
        w.Send(new ShipTradeCommand("start", small.Id, 0, 0, 1));
        Assert.Equal(ShipTradeRules.TextSearching, w.Why, "nothing known yet");
        w.Start(small, 0, 0, 4);
        Assert.Equal(ShipTradeRules.TextTooMuch, w.Why, "40 wood do not fit into the small boat");
        w.Start(small, 0, 0, 0);
        Assert.Equal(ShipTradeRules.TextTooMuch, w.Why, "nothing is no trip");
        w.Start(small, 0, 77, 1);
        Assert.True(w.Why != null && small.Trip == null, "no such offer");
        w.Start(small, 9, 0, 1);
        Assert.Equal(ShipTradeRules.TextGone, w.Why, "no such settlement");
        w.Site(0).Contacted.Clear();
        w.Start(small, 0, 0, 1);
        Assert.Equal(ShipTradeRules.TextUnknown, w.Why, "never visited");
        w.Site(1).Relations[Team] = -80;
        w.Start(small, 1, 0, 1);
        Assert.Equal(FactionRules.TextHostile, w.Why, "at war");
        w.Site(2).Relations[Team] = -80;
        w.A.Village.Add(Team, Gold, 20);
        w.Start(small, 2, 0, 1);
        Assert.True(w.Why == null && small.Trip != null, "a tribute is taken by enemies, too: " + w.Why);
        w.Send(new ShipTradeCommand("end", small.Id));
        w.Send(new ShipTradeCommand("unload", small.Id));
        w.A.Buildings.Remove(w.Yard.Id);
        w.Site(1).Relations[Team] = 0;
        w.Start(small, 1, 0, 1);
        Assert.Equal(ShipTradeRules.TextNoHarbour, w.Why, "no harbour");
        w.A.SpawnBoat(BoatRules.Fishing, Team, 30, 30);
        w.Send(new ShipTradeCommand("start", w.A.Boats.All.Last().Id, 1, 0, 1));
        Assert.Equal(ShipTexts.Gone, w.Why, "fishing boats do not trade");
        var foreign = w.A.SpawnBoat(BoatRules.Large, 66, 30, 60);
        w.Send(new ShipTradeCommand("start", foreign.Id, 1, 0, 1));
        Assert.True(w.Why == ShipTexts.NotYours && foreign.Trip == null, "a ship of others");

        var dry = Open((x, z) => x > 450 ? 4f : Ground(x, z)); // the settlements lie more than 1000 m from any water? no: nearer
        var ship = dry.Ship();
        dry.Reach(ship);
        var sites = dry.S.Events.Select(e => e.Event).OfType<ShipReachEvent>().Last().Sites;
        Assert.True(sites.Count == 3 && sites.All(r => r.Known && r.Reached == (r.Shore > 0) && (!r.Reached || r.Shore <= DockSearch.Radius)), "landing places within the radius only");
        int far = sites.FindIndex(r => !r.Reached);
        var inland = Open((x, z) => x > 40 ? 4f : Ground(x, z) is var h && x > 0 ? Math.Max(h, -8) : h);
        var stuck = inland.Ship();
        inland.Start(stuck, 0, 0, 1);
        Assert.Equal(ShipTradeRules.TextNoReach, inland.Why, "no water within reach of the hall (" + far + ")");
    }

    static void Waiting()
    {
        var w = Open();
        var a = w.A;
        var ship = w.Ship();
        a.Village.Take(Team, Wood, 140);
        w.Start(ship, 0, 0, 2, repeat: true);
        WaterTests.Run(a, 5);
        Assert.True(ship.Trip is { Stage: TripStage.Harbour } && ship.Trip.Wait.Contains("20") && ship.Hold == null, "waits for the whole load: " + ship.Trip?.Wait);
        a.Village.Add(Team, Wood, 90);
        w.Site(0).Stock[0] = 0;
        WaterTests.Run(a, 3);
        Assert.True(ship.Trip.Wait.Contains(a.Settlements.Get(0).Name) && w.Store(Wood) == 100, "waits for stock: " + ship.Trip.Wait);
        w.Site(0).Stock[0] = 3;
        a.Village.Add(Team, Bread, 100000);
        WaterTests.Run(a, 3);
        Assert.True(ship.Trip.Wait.Contains("Platz"), "waits for room: " + ship.Trip.Wait);
        a.Village.Take(Team, Bread, 100000);
        WaterTests.Run(a, 3);
        Assert.True(ship.Trip.Stage == TripStage.Loading && ship.Trip.Wait == "", "goes on by itself");
        // Bought out while it sails: it comes home with its wood and waits for new stock.
        WaterTests.Run(a, 400, () =>
        {
            w.Site(0).Stock[0] = 0;
            return ship.Trip.Stage == TripStage.Home;
        });
        Assert.True(ship.Hold?.Single() is { Item: Wood, Count: 20 } && !ship.Trip.Ending, "nothing swapped, all aboard");
        WaterTests.Run(a, 1200, () => ship.Trip.Runs >= 2);
        Assert.True(ship.Trip is { Runs: 2, Repeat: true }, "then two trips");
        // The stock limits the income: ten more minutes cannot swap more than it is refilled.
        int trades = w.Site(0).Trades;
        a.Village.Add(Team, Wood, 100);
        WaterTests.Run(a, 600);
        Assert.True(w.Site(0).Trades - trades <= 600 / FactionDatabase.Data.TickSeconds + FactionRules.MaxStock(FactionDatabase.Archetype("farmers").Offers[0], w.Site(0).Level), "no more than the settlement restocks");
    }

    static void Turning()
    {
        foreach (string how in new[] { "war", "gone", "war at the shore" })
        {
            var w = Open();
            var a = w.A;
            var ship = w.Ship();
            w.Start(ship, 0, 0, 3, repeat: true);
            var stage = how == "war at the shore" ? TripStage.Trading : TripStage.Out;
            WaterTests.Run(a, 400, () => ship.Trip.Stage == stage);
            if (stage == TripStage.Out) WaterTests.Run(a, 20);
            if (how == "gone") w.Site(0).Abandoned = true;
            else w.Site(0).Relations[Team] = -90;
            WaterTests.Run(a, 1);
            Assert.True(ship.Trip is { Stage: TripStage.Home, Ending: true } && ShipTradeRules.Cargo(ship) == 30, how + ": turns round");
            WaterTests.Run(a, 400, () => ship.Trip == null);
            Assert.True(ship.Trip == null && w.Store(Wood) == 150 && ship.Hold == null && w.Store(Bread) == 0, how + ": everything back, the route is over");
        }
    }

    static void ByHand()
    {
        foreach (string how in new[] { "sail", "stop", "steer", "end" })
        {
            var w = Open();
            var a = w.A;
            var ship = w.Ship();
            w.Start(ship, 0, 0, 3, repeat: true);
            WaterTests.Run(a, 400, () => ship.Trip.Stage == TripStage.Out);
            WaterTests.Run(a, 15);
            if (how == "steer")
            {
                (ship.Heroes ??= new()).Add(new BoatHero { Player = "p1", Net = P1 });
                w.Send(new BoatCommand("steer", ship.Id, X: 1));
            }
            else if (how == "end") w.Send(new ShipTradeCommand("end", ship.Id));
            else w.Send(new BoatCommand(how, ship.Id, 400, 100));
            Assert.True(ship.Trip == null && ShipTradeRules.Cargo(ship) == 30 && w.Store(Wood) == 120, how + ": the trip is over, the wood aboard");
            Assert.True(w.S.Notice(P1).Contains("Ware bleibt an Bord"), how + ": told");
            WaterTests.Run(a, 20);
            Assert.Equal(30, ShipTradeRules.Cargo(ship), how + ": it stays there");
            if (how == "stop")
            {
                ship.Heroes = null;
                w.Send(new BoatCommand("scrap", ship.Id));
                Assert.True(a.Boats.Get(ship.Id) == null && w.Store(Wood) == 150 + (int)(50 * HarbourRules.ScrapShare), $"scrapped: cargo and half of the material ({w.Store(Wood)})");
                continue;
            }
            w.Send(new ShipTradeCommand("unload", ship.Id));
            WaterTests.Run(a, 400, () => ship.Trip == null);
            Assert.True(ship.Hold == null && w.Store(Wood) == 150, how + ": unloaded at the harbour");
            w.Send(new ShipTradeCommand("unload", ship.Id));
            Assert.Equal(ShipTradeRules.TextNoCargo, w.Why, how + ": nothing more to unload");
        }
        var full = Open();
        var old = full.Ship();
        ShipTradeRules.Put(old, Wood, 100);
        full.A.Village.Add(Team, Wood, 100000);
        full.Send(new BoatCommand("scrap", old.Id));
        Assert.True(full.A.Boats.Get(old.Id) != null && full.Why == ShipTradeRules.TextScrapFull && ShipTradeRules.Cargo(old) == 100, "not while the store has no room for the cargo");
    }

    static void HarbourGone()
    {
        var w = Open();
        var a = w.A;
        var ship = w.Ship();
        w.Start(ship, 0, 0, 3, repeat: true);
        WaterTests.Run(a, 600, () => ship.Trip.Back);
        int bread = ShipTradeRules.Cargo(ship);
        Assert.True(bread > 0 && ship.Hold.Single().Item == Bread, "on the way home with bread");
        a.Buildings.Remove(w.Yard.Id);
        WaterTests.Run(a, 200);
        Assert.True(ship.Trip is { Wait: ShipTradeRules.TextNoHarbour } && ShipTradeRules.Cargo(ship) == bread && !ship.Moving, "waits: " + ship.Trip?.Wait);
        var other = a.Buildings.Add(new Building { Def = HarbourRules.Harbour, X = -7, Z = 200, Rotation = w.Yard.Rotation, Team = Team });
        WaterTests.Run(a, 400, () => w.Store(Bread) == bread);
        Assert.True(w.Store(Bread) == bread && ship.Trip.Harbour == other.Id && ship.Z > 150, $"unloads at the new one ({ship.Trip?.Wait})");
        WaterTests.Run(a, 900, () => ship.Trip.Runs == 2);
        Assert.Equal(2, ship.Trip.Runs, "and trades on from there");
    }

    static void Ledger()
    {
        var w = Open();
        var a = w.A;
        var items = new[] { Wood, Bread, Gold, "item.iron_ore", "item.stone", "item.apple" };
        a.Village.Add(Team, "item.stone", 100);
        a.Village.Add(Team, Gold, 30);
        var start = items.ToDictionary(i => i, w.All);
        var lost = new Dictionary<string, int>();
        void Check(string when)
        {
            foreach (string i in items)
                Assert.Equal(start[i] + w.Moved.GetValueOrDefault(i) - lost.GetValueOrDefault(i), w.All(i), $"{when}: {i}; {string.Join(" | ", w.Log.TakeLast(6))}");
        }
        void Run(double seconds, string when, Func<bool> until = null)
        {
            WaterTests.Run(a, seconds, () => { Check(when); return until?.Invoke() == true; });
        }
        // Two ships on the same route, a third one buys ore for the gold.
        var one = w.Ship(z: 0);
        var two = w.Ship(z: 40);
        var three = w.Ship(BoatRules.Small, z: 80);
        w.Start(one, 0, 0, 2, true);
        w.Start(two, 0, 0, 2, true);
        w.Start(three, 1, 1, 2, true);
        Run(900, "standing routes");
        Assert.True(w.Site(0).Trades >= 4 && w.Site(1).Trades >= 2 && one.Trip.Runs + two.Trip.Runs >= 2, "they trade");
        Assert.True(w.Site(0).Stock.Concat(w.Site(1).Stock).All(n => n >= 0), "never more than the stock");
        // The store is full when bread comes home.
        Run(900, "until bread is aboard", () => one.Hold?.Any(h => h.Item == Bread) == true || two.Hold?.Any(h => h.Item == Bread) == true);
        var bread = one.Hold?.Any(h => h.Item == Bread) == true ? one : two;
        int cap = 100000;
        a.Village.Add(Team, Bread, cap);
        start[Bread] += cap;
        Run(400, "full store", () => bread.Trip.Wait.StartsWith("Lager voll"));
        Assert.True(bread.Trip.Wait.StartsWith("Lager voll") && bread.Hold != null, "keeps it aboard: " + bread.Trip.Wait);
        a.Village.Take(Team, Bread, cap);
        start[Bread] -= cap;
        Run(5, "room again");
        // Saved and loaded with the ships at sea.
        Run(900, "until one is out", () => new[] { one, two, three }.Any(b => b.Trip.Stage == TripStage.Out && b.Hold != null));
        string dir = Path.Combine(Program.TempRoot, "trade_" + Guid.NewGuid().ToString("N")[..6]);
        a.Boats.Save(dir);
        var before = a.Boats.All.Select(b => JsonSerializer.Serialize(b)).ToList();
        var boats = new BoatStore();
        boats.Load(dir);
        Assert.True(boats.LastError == null && boats.All.Select(b => (b.Trip.Stage, b.Trip.Count, b.Trip.Left, ShipTradeRules.CargoText(b))).SequenceEqual(a.Boats.All.Select(b => (b.Trip.Stage, b.Trip.Count, b.Trip.Left, ShipTradeRules.CargoText(b)))), "the same trips and cargo");
        a.Boats = boats;
        int runs = boats.All.Sum(b => b.Trip.Runs);
        Run(1200, "after loading", () => boats.All.Sum(b => b.Trip.Runs) >= runs + 2);
        Assert.True(boats.All.Sum(b => b.Trip.Runs) >= runs + 2, $"they go on after loading ({before.Count} ships)");
        // One goes down with its cargo.
        Run(900, "until cargo is at sea", () => boats.All.Any(b => b.Trip.Stage == TripStage.Out && b.Hold != null));
        var sunk = boats.All.First(b => b.Trip.Stage == TripStage.Out && b.Hold != null);
        foreach (var h in sunk.Hold) lost[h.Item] = h.Count;
        a.SinkBoat(sunk.Id);
        Assert.True(w.S.Notice(P1).Contains(FactionRules.Amount(lost.First().Key, lost.First().Value)), "the loss is told: " + w.S.Notice(P1));
        Run(300, "after a loss");
        // All of it by hand at the end.
        foreach (var b in boats.All.ToList()) w.Send(new BoatCommand("stop", b.Id));
        foreach (var b in boats.All.Where(b => b.Hold != null).ToList()) w.Send(new ShipTradeCommand("unload", b.Id));
        Run(600, "unloading", () => boats.All.All(b => b.Trip == null));
        Assert.True(boats.All.All(b => b.Hold == null && b.Trip == null), "all holds empty");
        foreach (string i in items) Assert.Equal(w.All(i), w.Store(i), i + " lies in the store");
    }

    static void Privacy()
    {
        var w = Open();
        var a = w.A;
        a.Teams = new TeamStore();
        a.AddPlayer(P2, new Inventory(24), -20, 0);
        a.SetPlayerId(P2, "p2");
        var ship = a.SpawnBoat(BoatRules.Large, a.TeamOf(P1), 300, 12);
        ship.Hold = new List<ItemStack> { new(Wood, 5) };
        ship.Trip = new ShipTrip { Faction = 0, Give = Wood, Get = Bread, Harbour = w.Yard.Id };
        var other = a.SpawnBoat(BoatRules.Large, 66, 20, 60);
        other.Hold = new List<ItemStack> { new(Gold, 5) };
        other.Trip = new ShipTrip { Faction = -1 };
        w.S.Events.Clear();
        WaterTests.Run(a, 0.5);
        var seen = w.S.Events.Where(e => e.To == P1).Select(e => e.Event).OfType<BoatUpsertEvent>().ToList();
        Assert.True(seen.Any(e => e.Boat.Id == ship.Id && e.Boat.Hold != null) && seen.Where(e => e.Boat.Id == other.Id).ToList() is { Count: > 0 } list && list.All(e => e.Boat.Hold == null && e.Boat.Trip == null), "own ship whole, the other without its trade");
        Assert.True(other.Hold != null, "only the copy is stripped");

        var plain = JsonSerializer.Serialize(new Boat { Id = 3 });
        Assert.False(plain.Contains("Hold") || plain.Contains("Trip"), "nothing for other boats");
        var back = JsonSerializer.Deserialize<Boat>("{\"Id\":4,\"Kind\":\"boat.large\"}");
        Assert.True(back.Hold == null && back.Trip == null && back.Clone().Trip == null, "a boat of 0.51");
        var c = ship.Clone();
        ShipTradeRules.Take(c, Wood, 5);
        c.Trip.Count = 9;
        Assert.True(ShipTradeRules.Cargo(ship) == 5 && ship.Trip.Count == 1, "copies have their own hold and trip");
        var right = typeof(GameAuthority).GetMethod("RightOf", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        Assert.Equal(ClanRight.Manage, (ClanRight)right.Invoke(null, new object[] { new ShipTradeCommand("start", 1) }), "as the hero's trade");
        Assert.Equal(ClanRight.Use, (ClanRight)right.Invoke(null, new object[] { new ShipTradeCommand("end", 1) }), "stopping is an order like others");
    }
}
