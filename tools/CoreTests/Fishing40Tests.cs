using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.CoreTests;

/// <summary>0.40 fisher with boats: catch by depth, balance, depletion, trips on the authority and every way they can be interrupted.</summary>
public static class Fishing40Tests
{
    const int Host = NetConst.HostNetId, Guest = 2;
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("fishing 0.40: deeper water gives more up to a cap, far spots cost time, texts", Rules);
        add("fishing 0.40: jetty, berths and spots of a hut; a pond and an inland hut have none", Sites);
        add("fishing 0.40: yield - shallow about the old rate (2 a minute), deep up to about twice; the shown estimate fits", Balance);
        add("fishing 0.40: fished places give less, recover; boats use different places", Depletion);
        add("fishing 0.40: one trip - jetty, out, line, back, unload, next trip; nobody visible on the water", Trip);
        add("fishing 0.40: placing needs navigable water in reach; an old hut without it still fishes from the bank", Placing);
        add("fishing 0.40: Rausholen, dismissal and a move order at sea: he rows home, then follows the order", Interrupted);
        add("fishing 0.40: the hut is demolished while a boat is out: the worker lands, the boats go", Demolished);
        add("fishing 0.40: full store: nobody sails, the catch is not lost; room again: goes on", FullStore);
        add("fishing 0.40: hunger goes on at sea, he fetches food ashore; asleep only ashore", HungerSleep);
        add("fishing 0.40: flight from the jetty and alarm; a lost boat leaves nobody on the water", Danger);
        add("fishing 0.40: save and load in every part of the trip, capture = sync bytes, old saves", Saving);
        add("fishing 0.40: upgrade - more workers, more boats, more fish", Upgraded);
        add("fishing 0.40: far from every player about the same yield", Far);
        add("fishing 0.40: a guest sees the boats with task and worker", Mirror);
        add("fishing 0.40: generated worlds have water for the boats about where any water is", Worlds);
        add("fishing 0.40: coasts of generated worlds: lean to rich grounds, jetties of a fair length", Coasts);
        add("fishing 0.40: 60 huts stay cheap", Budget);
    }

    // ---------------------------------------------------------------- fixtures

    /// <summary>Land for x &lt; 0; the sea floor falls by slope per metre down to most.</summary>
    static Func<double, double, float> Coast(double slope, double most) => (x, z) => (float)(x < 0 ? Math.Min(2, 0.2 - x * 0.25) : -Math.Min(most, 0.1 + x * slope));

    /// <summary>A pond west of x = 0, too small for boats.</summary>
    static float Pond(double x, double z) => x is > -9 and < 0 && Math.Abs(z - 1) < 8 ? -1.5f : 2f;

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts) { facts = default; return false; }
        public IEnumerable<(ResourceId Id, NodeFacts Facts)> Near(double x, double z, double radius) => Enumerable.Empty<(ResourceId, NodeFacts)>();
    }

    sealed class World
    {
        public WorldChanges Changes = new(7) { Now = 1000 };
        public GameAuthority A;
        public WaterTests.Sink Sink = new();
        public List<(string Item, int Count)> Produced = new();
        public int Fish => Produced.Where(p => p.Item == FoodRules.Fish).Sum(p => p.Count);
    }

    static World Setup(Func<double, double, float> ground, bool far = false)
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var w = new World();
        w.A = new GameAuthority(w.Changes, new PileStore(), new NoNodes()) { Sink = w.Sink, GroundAt = ground, HostSharesUnits = true };
        if (!far) w.A.AddPlayer(Host, new Inventory(24), -10, 10);
        Food(w, true);
        w.A.FoodProduced += (b, item, n) => w.Produced.Add((item, n));
        return w;
    }

    static void Food(World w, bool on) => w.A.SetJobPriorities(Team, new Dictionary<string, int>
    { ["wood"] = 0, ["stone"] = 0, ["food"] = on ? JobRules.MaxPriority : 0, ["build"] = 0, ["transport"] = 0 });

    static (Building Hut, Unit U) Employ(World w, int x = -5, int z = 0, int tier = 0)
    {
        var hut = w.A.Buildings.Add(new Building { Def = FoodRules.Fisher, X = x, Z = z, Team = Team, Tier = tier });
        UpgradeRules.GrowStorage(hut, BuildingDatabase.Get(hut.Def));
        return (hut, Worker(w, w.A.GroundAt(x - 3, z + 1) > 0 ? x - 3 : x + 5, z + 1));
    }

    static Unit Worker(World w, double x, double z) => w.A.Units.Get(w.A.SpawnWorker(Team, x, z));

    static bool Run(World w, double seconds, Func<bool> until = null, double dt = 0.1)
    {
        for (double t = 0; t < seconds; t += dt)
        {
            w.Changes.Now += dt;
            w.A.Tick(dt);
            if (until != null && until()) return true;
        }
        return until == null;
    }

    static int Stored(Building b) => GameAuthority.StoredCount(b, FoodRules.Fish);

    static void Empty(Building b)
    {
        foreach (var s in b.Storage ?? new List<SlotData>()) (s.Item, s.Count) = ("", 0);
    }

    static List<Boat> BoatsOf(World w, Building hut) => w.A.Boats.OfHome(hut.Id).ToList();
    static Boat BoatOf(World w, Unit u) => w.A.Boats.All.FirstOrDefault(b => b.Worker == u.Id);
    static bool OnLand(World w, Unit u) => w.A.GroundAt(u.X, u.Z) > 0;
    static int Capacity(Building hut) => UpgradeRules.StorageSlots(hut, BuildingDatabase.Get(hut.Def)) * ItemDatabase.StackSizeOf(FoodRules.Fish);

    /// <summary>Runs until the worker's boat is in this part of the trip.</summary>
    static Boat Until(World w, Unit u, FishingTask task)
    {
        Assert.True(Run(w, 300, () => BoatOf(w, u)?.Task == task), $"reached {task}");
        return BoatOf(w, u);
    }

    // ---------------------------------------------------------------- rules

    static void Rules()
    {
        Assert.Near(FishingRules.ShallowCatch, FishingRules.Catch(0.5), 1e-9, "shallow");
        Assert.True(FishingRules.Catch(5) > FishingRules.Catch(2) && FishingRules.Catch(2) > FishingRules.Catch(1), "grows with the depth");
        Assert.Near(FishingRules.DeepCatch, FishingRules.Catch(9), 1e-9, "deep");
        Assert.Near(FishingRules.DeepCatch, FishingRules.Catch(200), 1e-9, "capped");
        Assert.True(FishingRules.DeepCatch < FishingRules.ShallowCatch * 2.5 && FishingRules.DeepCatch <= FishingRules.RoomForTrip, "cap about twice, fits the room he checks");
        var spots = new List<FishingSpot> { new(0, 0, 0, 0, 2, 20), new(1, 0, 0, 0, 10, 40), new(2, 0, 0, 0, 12, 600) };
        Assert.Equal(1, FishingRules.Choose(spots, null), "deep water near by: neither the shallow nor the endlessly far one");
        Assert.Equal(0, FishingRules.Choose(spots, s => s.CellX == 1 ? 0.7 : 0), "fished out: another one");
        Assert.Equal(-1, FishingRules.Choose(new List<FishingSpot>(), null), "no spots");
        Assert.Near(0.5 / Math.E, FishingRules.UsedAt(0.5, FishingRules.RecoverSeconds), 1e-9, "recovers");
        Assert.Equal("Fischgrund: gut, Ø 8 m tief", FishingRules.Text(new FishingYield(2.8, 8)), "text");
        Assert.Equal("Fischgrund: sehr gut, Ø über 12 m tief · etwa 3,6 Fische/min je Boot", FishingRules.Text(new FishingYield(3.6, 12.4), true), "text with rate");
        Assert.Equal("Fischgrund: mager, Ø 1,5 m tief", FishingRules.Text(new FishingYield(1.7, 1.5)), "shallow text");
        var s = new FoodState();
        FishingRules.Note(s, 1, 2, 0.1, 100);
        FishingRules.Note(s, 1, 2, 0.1, 100);
        var c = s.Clone();
        Assert.True(c.Fished.Count == 1 && !ReferenceEquals(c.Fished[0], s.Fished[0]) && Math.Abs(c.Fished[0].Used - 0.2) < 1e-9, "noted and cloned deep");
        FishingRules.Note(s, 5, 5, 0.1, 100 + FishingRules.RecoverSeconds * 5);
        Assert.Equal(1, s.Fished.Count, "recovered places are forgotten");
    }

    static void Sites()
    {
        var ground = Coast(0.2, 10);
        var map = new WaterMap(ground);
        for (int rot = 0; rot < 4; rot++)
        {
            var f = new Footprint(-5, 0, 3, 3);
            var site = FishingRules.SiteOf(f, rot, map, ground, out string problem);
            Assert.True(site != null && problem == null, $"rotation {rot}: {problem}");
            Assert.True(ground(site.FootX, site.FootZ) > 0.1f && f.DistanceTo(site.FootX, site.FootZ) >= 0.4, $"foot on land ({site.FootX:0.0}, {site.FootZ:0.0})");
            Assert.True(ground(site.HeadX, site.HeadZ) < -0.4f, "head in the water");
            Assert.True(site.Length is > 2 and < 16, $"jetty {site.Length:0.0} m");
            var berths = Enumerable.Range(0, 5).Select(i => site.Berth(i, map)).ToList();
            foreach (var b in berths) Assert.True(map.DepthAt(b.X, b.Z) >= 0.3f, $"berth {b.X:0.0},{b.Z:0.0} afloat");
            for (int i = 0; i < 5; i++)
            for (int j = 0; j < i; j++)
                Assert.True(Math.Sqrt(Math.Pow(berths[i].X - berths[j].X, 2) + Math.Pow(berths[i].Z - berths[j].Z, 2)) > 2.75, $"berths {i} and {j} apart");
            Assert.True(site.Spots.Count > 20 && site.Spots.All(s => map.Open(WaterMap.Index(s.X), WaterMap.Index(s.Z), 0.4f) && s.Way <= FishingRules.Range * 1.7), $"{site.Spots.Count} spots on open water in reach");
        }
        Assert.True(FishingRules.SiteOf(new Footprint(0, 0, 3, 3), 0, new WaterMap(Pond), Pond, out string small) == null && small != null, "pond: none: " + small);
        Assert.True(FishingRules.SiteOf(new Footprint(-80, 0, 3, 3), 0, map, ground, out string far) == null && far == string.Format(WaterRules.TextNoShore, 10), "inland: none");
    }

    /// <summary>Fish a minute of a hut over half an hour, after the first trips.</summary>
    static double Rate(World w, Building hut, double minutes = 30)
    {
        Run(w, 120, () => { Empty(hut); return false; });
        int before = w.Fish;
        Run(w, minutes * 60, () => { Empty(hut); return false; });
        return (w.Fish - before) / minutes;
    }

    static void Balance()
    {
        // Before 0.40: 24 fish at first, then 2 a minute for every hut.
        var rates = new List<double>();
        foreach (var (slope, most, lo, hi) in new[] { (0.05, 1.0, 1.7, 2.4), (0.1, 5.0, 2.3, 3.4), (0.35, 12.0, 3.1, 4.3) })
        {
            var w = Setup(Coast(slope, most));
            var (hut, _) = Employ(w);
            if (Environment.GetEnvironmentVariable("FISH_TRACE") != null)
                w.A.FishingChanged += b => { if (w.Changes.Now < 1200) Console.WriteLine($"    {w.Changes.Now:0.0} {b.Task} {b.X:0.0},{b.Z:0.0} goal {b.GoalX:0.0},{b.GoalZ:0.0} len {w.A.FishingSiteOf(hut).Length:0.0}"); };
            double rate = Rate(w, hut), shown = FishingRules.Expect(w.A.FishingSiteOf(hut), 1).PerMinute;
            Console.WriteLine($"    slope {slope}: {rate:0.00} a minute, shown {shown:0.00}");
            Assert.True(rate >= lo && rate <= hi, $"{most} m deep: {rate:0.00} a minute ({lo}..{hi}), shown {shown:0.00}");
            Assert.True(Math.Abs(shown - rate) < 0.15 * rate, $"{most} m deep: the estimate {shown:0.00} fits {rate:0.00}");
            rates.Add(rate);
        }
        Assert.True(rates[2] > rates[0] * 1.5 && rates[2] < rates[0] * 2.3, "deep up to about twice the shallow one");
    }

    static void Depletion()
    {
        var w = Setup(Coast(0.2, 8));
        var (hut, _) = Employ(w, tier: 2);
        for (int i = 0; i < 4; i++) Worker(w, -9, i);
        var cells = new Dictionary<(int, int), int>();
        int together = 0;
        w.A.FishCaught += (b, n, d) =>
        {
            var c = FishingRules.CellOf(b.X, b.Z);
            cells[c] = cells.GetValueOrDefault(c) + 1;
        };
        Run(w, 900, () =>
        {
            Empty(hut);
            var at = BoatsOf(w, hut).Where(b => b.Task == FishingTask.Fishing).ToList();
            foreach (var a in at)
            foreach (var o in at)
                if (a.Id < o.Id && Math.Abs(a.X - o.X) < 4 && Math.Abs(a.Z - o.Z) < 4) together++;
            return false;
        });
        Assert.True(cells.Count >= 5, $"the boats spread over {cells.Count} places");
        Assert.Equal(0, together, "never two boats at one place");
        var top = hut.Food.Fished.OrderByDescending(f => f.Used).First();
        Assert.True(top.Used is > 0.05 and < 0.6, $"light depletion ({top.Used:0.00})");
        double later = FishingRules.UsedBy(w.A.Buildings.All, top.X, top.Z, w.Changes.Now + 1200);
        Assert.True(later < 0.02, "recovered after 20 minutes");
        Assert.True(hut.Food.Fished.Count < 60, "the list stays short");
        var site = w.A.FishingSiteOf(hut);
        double fresh = FishingRules.Expect(site, 1).PerMinute, now = FishingRules.Expect(site, 1, s => 0.6).PerMinute;
        Assert.True(now < fresh, "fished water gives less");
    }

    static void Trip()
    {
        var w = Setup(Coast(0.2, 8));
        var (hut, u) = Employ(w);
        var tasks = new List<FishingTask>();
        w.A.FishingChanged += b => tasks.Add(b.Task);
        bool wet = false, hidden = true, atWork = true;
        double farthest = 0;
        Assert.True(Run(w, 3, () => BoatsOf(w, hut).Count == 1), "a boat lies at the jetty before anybody works");
        Assert.True(Run(w, 240, () =>
        {
            var b = BoatOf(w, u);
            if (b?.Task is FishingTask.Out or FishingTask.Fishing or FishingTask.Back)
            {
                wet |= !OnLand(w, u);
                hidden &= u.Activity == UnitActivity.Inside && b.Rowers == 1;
                atWork &= w.A.WorkersAt(hut.Id) == 1;
                farthest = Math.Max(farthest, b.X);
            }
            return tasks.Count(t => t == FishingTask.Moored) >= 2;
        }), "two trips: " + string.Join(",", tasks));
        var one = new[] { FishingTask.Boarding, FishingTask.Out, FishingTask.Fishing, FishingTask.Back, FishingTask.Docking, FishingTask.Landing, FishingTask.Moored };
        Assert.True(tasks.Take(7).SequenceEqual(one) && tasks.Skip(7).Take(7).SequenceEqual(one), "order of a trip: " + string.Join(",", tasks));
        Assert.True(!wet && hidden && atWork, $"hidden at sea, kept on land, counted at work ({wet} {hidden} {atWork})");
        Assert.True(farthest > 15, $"out on the water ({farthest:0} m)");
        Assert.True(Stored(hut) >= 2, $"fish in the hut: {Stored(hut)}");
        Assert.True(w.A.Units.All.Count == 1 && u.Activity != UnitActivity.Inside, "ashore again");
    }

    static void Placing()
    {
        Building Place(World w, int x, int z, int rot = 0)
        {
            w.A.UpdatePosition(Host, x - 3, z + 1, false);
            w.A.VillageDeposit(Team, "item.wood", 200);
            w.A.Handle(Host, new PlaceBuildingCommand(FoodRules.Fisher, x, z, rot));
            return w.A.Buildings.All.FirstOrDefault(b => b.X == x && b.Z == z);
        }
        var sea = Setup(Coast(0.2, 8));
        Assert.True(Place(sea, -5, 0) != null, "at the coast (the jetty goes to whatever side the water is)");
        Assert.True(Place(sea, -5, 12, 2) != null, "any rotation");
        Assert.True(Place(sea, -60, 0) == null, "inland");
        var flat = Setup(Coast(0.002, 0.3));
        Assert.True(Place(flat, -5, 0) == null && flat.Sink.Events.Any(e => e.Event.ToString().Contains(WaterRules.TextShallow)), "too shallow");
        var pond = Setup(Pond);
        Assert.True(Place(pond, 2, 0) == null, "a pond");
        // A hut that stands there since an older version.
        var (hut, _) = Employ(pond, 2);
        Assert.True(Run(pond, 60, () => Stored(hut) > 0), "fishes from the bank");
        Assert.Equal(FoodRules.FishPerTrip, Stored(hut), "the old catch");
        Assert.True(pond.A.Boats.Count == 0 && pond.A.FishingSiteOf(hut) == null, "no boat there");
    }

    // ---------------------------------------------------------------- interruptions

    static void Interrupted()
    {
        foreach (var task in new[] { FishingTask.Boarding, FishingTask.Out, FishingTask.Fishing, FishingTask.Back, FishingTask.Docking, FishingTask.Landing })
        foreach (string how in new[] { "kick", "idle", "move" })
        {
            var w = Setup(Coast(0.2, 8));
            var (hut, u) = Employ(w);
            var boat = Until(w, u, task);
            if (task is FishingTask.Out or FishingTask.Back) Run(w, 3);
            string what = $"{how} at {task}";
            Assert.True(w.A.AtSea(u), what + ": at sea");
            bool inside = u.Activity == UnitActivity.Inside;
            Food(w, false);
            if (how == "kick" && inside) w.A.Handle(Host, new KickOutCommand(hut.Id, u.Id));
            else if (how == "move") w.A.OrderUnits(Host, new UnitOrderCommand(new List<long> { u.Id }, UnitOrder.Move, -30, 5));
            else w.A.OrderUnits(Host, new UnitOrderCommand(new List<long> { u.Id }, UnitOrder.Idle, 0, 0));
            bool seen = false, dry = true;
            Assert.True(Run(w, 90, () =>
            {
                seen |= u.Activity != UnitActivity.Inside && boat.Task is FishingTask.Out or FishingTask.Fishing or FishingTask.Back;
                return !w.A.AtSea(u);
            }), what + ": came ashore");
            Assert.True(!seen || !inside, what + ": hidden until the jetty");
            Run(w, 40, () => { dry &= OnLand(w, u); return false; });
            Assert.True(dry && u.Activity != UnitActivity.Inside && u.Order == UnitOrder.Idle, $"{what}: on land, visible, {u.Order} {u.Activity}");
            if (how == "move") Assert.True(Math.Abs(u.X + 30) < 2, $"{what}: went where he was sent ({u.X:0})");
            Assert.True(boat.Task == FishingTask.Moored && boat.Worker == 0 && boat.Rowers == 0 && boat.Load == null && Math.Abs(boat.X) < 15, $"{what}: boat at its berth");
            Food(w, true);
            Assert.True(Run(w, 200, () => BoatOf(w, u)?.Task == FishingTask.Fishing), what + ": employed again he sails again");
        }
    }

    static void Demolished()
    {
        foreach (var task in new[] { FishingTask.Boarding, FishingTask.Out, FishingTask.Fishing, FishingTask.Back, FishingTask.Landing })
        {
            var w = Setup(Coast(0.2, 8));
            var (hut, u) = Employ(w, tier: 1);
            Until(w, u, task);
            w.A.Buildings.Remove(hut.Id);
            Assert.True(Run(w, 120, () => !w.A.AtSea(u)), $"{task}: ashore");
            Run(w, 3);
            Assert.True(OnLand(w, u) && u.Activity != UnitActivity.Inside && u.Order == UnitOrder.Idle, $"{task}: {u.Order} {u.Activity} at {u.X:0.0}");
            Assert.Equal(0, w.A.Boats.Count, $"{task}: no boat is left over");
        }
    }

    static void FullStore()
    {
        var w = Setup(Coast(0.2, 8));
        var (hut, u) = Employ(w);
        Until(w, u, FishingTask.Fishing);
        w.A.InsertInto(hut, FoodRules.Fish, Capacity(hut));
        Run(w, 120);
        Assert.True(!w.A.AtSea(u) && OnLand(w, u), "waits ashore");
        Assert.True(u.CarryCount > 0 && u.Carry == FoodRules.Fish && u.WaitReason == TransportRules.TextOutputFull, $"with his catch: {u.CarryCount} {u.WaitReason}");
        int carried = u.CarryCount;
        Empty(hut);
        Run(w, 10, () => Stored(hut) > 0);
        Assert.Equal(carried, Stored(hut), "then hands it in");
        if (w.A.AtSea(u)) Run(w, 120, () => !w.A.AtSea(u));
        Empty(hut);
        (u.Carry, u.CarryCount) = (null, 0);
        w.A.InsertInto(hut, FoodRules.Fish, Capacity(hut) - 3); // room for less than a catch
        Run(w, 30);
        Assert.True(!w.A.AtSea(u) && u.WaitReason == TransportRules.TextOutputFull, "does not sail for nothing: " + u.WaitReason);
        Empty(hut);
        Assert.True(Run(w, 30, () => w.A.AtSea(u)), "goes on");
    }

    static void HungerSleep()
    {
        var w = Setup(Coast(0.2, 8));
        w.A.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = -25, Z = 0, Team = Team });
        w.A.Buildings.Add(new Building { Def = VillageRules.House, X = -16, Z = 8, Team = Team });
        w.A.NeedsEnabled = true;
        var (hut, u) = Employ(w);
        w.A.VillageDeposit(Team, FoodRules.Bread, 20);
        Until(w, u, FishingTask.Fishing);
        (u.Hunger, u.FoodCount, u.FoodItem) = (WorkerFoodRules.FetchAt - 0.01f, 0, null);
        float before = u.Hunger;
        Run(w, 5);
        Assert.True(u.Hunger > before && w.A.AtSea(u), "hunger goes on, he finishes the trip first");
        bool trip = false;
        Run(w, 120, () => { trip |= u.FoodTrip; return u.FoodCount > 0; });
        Assert.True(trip && u.FoodCount > 0, "fetched food ashore");
        Assert.True(Run(w, 60, () => w.A.AtSea(u)), "and sails again");
        Assert.True(Stored(hut) >= 2, $"the catch from before the meal is not lost ({Stored(hut)})");
        // Night and nothing to do (the store is full): he goes to sleep in the house, never from the water.
        w.A.Clock = new WorldClock();
        bool asleep = false, atSea = false;
        Run(w, 900, () =>
        {
            w.A.InsertInto(hut, FoodRules.Fish, Capacity(hut));
            if (u.CarryCount > 0 && !w.A.AtSea(u)) (u.Carry, u.CarryCount) = (null, 0);
            if (u.Home != 0) atSea |= w.A.AtSea(u);
            return asleep = u.Home != 0 && u.Activity == UnitActivity.Inside;
        });
        Assert.True(asleep && !atSea, "asleep in the house while the store is full");
        Empty(hut);
        Assert.True(Run(w, 1500, () => w.A.AtSea(u)), "wakes and sails");
    }

    static void Danger()
    {
        var w = Setup(Coast(0.2, 8));
        w.A.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = -35, Z = 0, Team = Team });
        var (hut, u) = Employ(w);
        Until(w, u, FishingTask.Fishing);
        w.A.Alarm(Team, true);
        Run(w, 5);
        Assert.True(w.A.AtSea(u), "on the water he is safe");
        Until(w, u, FishingTask.Landing);
        w.A.Alarm(Team, true);
        Assert.True(Run(w, 60, () => u.Order == UnitOrder.Flee && u.X < -20), $"ashore he runs to the town centre ({u.Order}, {u.X:0})");
        Assert.True(BoatsOf(w, hut).All(b => b.Task == FishingTask.Moored), "boat moored");
        w.A.Alarm(Team, false);
        var boat = Until(w, u, FishingTask.Out);
        Run(w, 4);
        w.A.RemoveBoat(boat.Id, sunk: true);
        Assert.True(Run(w, 2, () => !w.A.AtSea(u)) && u.Activity != UnitActivity.Inside && OnLand(w, u), "boat lost: he stands on land");
        Assert.True(Run(w, 200, () => BoatOf(w, u)?.Task == FishingTask.Fishing), "a new boat, work goes on");
        // The worker vanishes: the boat comes back to the jetty.
        boat = BoatOf(w, u);
        w.A.Units.Remove(u.Id);
        Run(w, 1);
        Assert.True(boat.Task == FishingTask.Moored && boat.Worker == 0 && Math.Abs(boat.X) < 15, "boat without a worker moored");
    }

    // ---------------------------------------------------------------- saves, scale, network

    static void Saving()
    {
        string dir = Path.Combine(Program.TempRoot, "fishing_" + Guid.NewGuid().ToString("N")[..6]);
        foreach (var task in new[] { FishingTask.Boarding, FishingTask.Out, FishingTask.Fishing, FishingTask.Back, FishingTask.Docking, FishingTask.Landing })
        {
            var w = Setup(Coast(0.2, 8));
            var (hut, u) = Employ(w);
            Run(w, 200, () => Stored(hut) > 0);
            Until(w, u, task);
            string at = Path.Combine(dir, task.ToString()), again = at + "_b";
            w.A.Buildings.Save(at);
            w.A.Units.Save(at);
            w.A.Boats.Save(at);
            var batch = new SaveBatch(again);
            batch.Add(w.A.Boats.CaptureSave(again));
            batch.Add(w.A.Buildings.CaptureSave(again));
            Assert.True(SaveWriter.Run(batch).Ok, "async write");
            foreach (var name in new[] { BoatStore.FileName, "buildings.json" })
                Assert.True(File.ReadAllBytes(Path.Combine(at, name)).SequenceEqual(File.ReadAllBytes(Path.Combine(again, name))), name + ": capture = sync bytes");
            var n = Setup(Coast(0.2, 8));
            n.Changes.Now = w.Changes.Now;
            n.A.Buildings.Load(at);
            n.A.Units.Load(at);
            n.A.Boats.Load(at);
            var (hut2, u2) = (n.A.Buildings.Get(hut.Id), n.A.Units.Get(u.Id));
            Assert.True(hut2.Food?.Fished?.Count == hut.Food.Fished.Count && Math.Abs(hut2.Food.Fished[0].Used - hut.Food.Fished[0].Used) < 1e-6, "fished places saved");
            Assert.True(n.A.AtSea(u2) && BoatOf(n, u2)?.Task == task, $"{task}: still in his boat");
            Assert.True(Run(n, 150, () => n.Fish > 0), $"{task}: the trip ends with fish in the hut");
            Assert.Equal(1, BoatsOf(n, hut2).Count, "one boat");
        }
        // A save of 0.39: no boats.json, the hut with its old stock.
        var o = Setup(Coast(0.2, 8));
        string old = Path.Combine(dir, "old");
        Directory.CreateDirectory(old);
        var bs = new BuildingStore();
        var h = bs.Add(new Building { Def = FoodRules.Fisher, X = -5, Z = 0, Team = Team, Food = new FoodState { Stock = 3, StockTime = 900 } });
        bs.Save(old);
        Assert.False(File.ReadAllText(Path.Combine(old, "buildings.json")).Contains("fished", StringComparison.OrdinalIgnoreCase), "nothing new in the file of an unused hut");
        o.A.Buildings.Load(old);
        o.A.Boats.Load(old);
        Worker(o, -8, 1);
        Assert.True(Run(o, 200, () => Stored(o.A.Buildings.Get(h.Id)) > 0) && o.A.Boats.Count == 1, "an old hut at the sea gets its boat");
    }

    static void Upgraded()
    {
        var w = Setup(Coast(0.2, 8));
        var (hut, _) = Employ(w);
        var second = Worker(w, -9, 3);
        Run(w, 60);
        Assert.True(BoatsOf(w, hut).Count == 1 && !w.A.AtSea(second), "level 1: one boat, one worker");
        double one = Rate(w, hut, 20);
        hut.Tier = 2;
        UpgradeRules.GrowStorage(hut, BuildingDatabase.Get(hut.Def));
        for (int i = 0; i < 3; i++) Worker(w, -9, 5 + i);
        int slots = UpgradeRules.WorkerSlots(hut, BuildingDatabase.Get(hut.Def)), most = 0;
        Run(w, 120, () => { most = Math.Max(most, w.A.BoatsOut(hut.Id)); return most == slots; });
        Assert.True(slots > 1 && most == slots && BoatsOf(w, hut).Count == slots, $"level 3: {most} of {slots} boats out");
        double more = Rate(w, hut, 20);
        Console.WriteLine($"    1 boat {one:0.00}, {slots} boats {more:0.00} a minute");
        Assert.True(more > one * slots * 0.7, $"more boats, more fish ({one:0.00} -> {more:0.00})");
    }

    static void Far()
    {
        var near = Setup(Coast(0.2, 8));
        double a = Rate(near, Employ(near).Hut);
        var far = Setup(Coast(0.2, 8), far: true);
        double b = Rate(far, Employ(far).Hut);
        Console.WriteLine($"    near {a:0.00}, far {b:0.00}");
        Assert.True(Math.Abs(a - b) < a * 0.15, $"near {a:0.00}, far {b:0.00}");
    }

    static void Mirror()
    {
        var w = Setup(Coast(0.2, 8));
        w.A.AddPlayer(Guest, new Inventory(24), -10, 12);
        var m = w.Sink.Mirrors[Guest] = new ClientMirror(new WorldChanges(9), new PileStore(), new Inventory(24), Guest, _ => { });
        var (hut, u) = Employ(w);
        Until(w, u, FishingTask.Fishing);
        Run(w, 1);
        var b = m.Boats.Get(BoatOf(w, u).Id);
        Assert.True(b != null && b.Task == FishingTask.Fishing && b.Worker == u.Id && b.Rowers == 1 && b.Home == hut.Id, "boat with its state");
        Assert.True(Math.Abs(b.X - BoatOf(w, u).X) < 0.5, "at its place");
        Until(w, u, FishingTask.Landing);
        Run(w, 1);
        Assert.True(m.Boats.Get(b.Id).Rowers == 0, "empty again");
    }

    static void Worlds()
    {
        int places = 0;
        foreach (int seed in new[] { 1, 4711, 77, 2024, 31337, 9 })
        {
            var gen = new WorldGenerator(seed, 12000, 12000);
            var map = new WaterMap((x, z) => gen.Height(x, z), (x, z) => gen.Caves?.InCave(x, z) == true);
            double any = -1, boats = -1;
            for (double r = 0; r < 5500 && boats < 0; r += 24)
                for (int i = 0, n = Math.Max(1, (int)(r * Math.Tau / 24)); i < n; i++)
                {
                    double x = Math.Cos(i * Math.Tau / n) * r, z = Math.Sin(i * Math.Tau / n) * r;
                    if (map.DepthAt(x, z) < 0.5f) continue;
                    if (any < 0) any = r;
                    if (WaterRules.OpenArea(map, x, z, 0.4f, 1500) < 1500) continue;
                    boats = r;
                    break;
                }
            Console.WriteLine($"    world {seed}: water {any:0} m, for boats {boats:0} m from the middle");
            if (boats >= 0) places++;
        }
        Assert.Equal(6, places, "every world has water for the boats");
    }

    static void Coasts()
    {
        var def = BuildingDatabase.Get(FoodRules.Fisher);
        foreach (int seed in new[] { 1, 4711, 77 })
        {
            var gen = new WorldGenerator(seed, 12000, 12000);
            var map = new WaterMap((x, z) => gen.Height(x, z), (x, z) => gen.Caves?.InCave(x, z) == true);
            var rng = new Random(3);
            var got = new System.Collections.Generic.List<(double L, double D, double M)>();
            var refused = new System.Collections.Generic.Dictionary<string, int>();
            for (int i = 0; i < 400000 && got.Count < 150; i++)
            {
                double x = rng.NextDouble() * 10000 - 5000, z = rng.NextDouble() * 10000 - 5000;
                if (gen.Height(x, z) is < 0.2f or > 1.5f) continue;
                var site = FishingRules.SiteOf(Footprint.Of(def, (int)x, (int)z, i % 4), i % 4, map, (a, b) => gen.Height(a, b), out string no);
                if (site == null) { refused[no] = refused.GetValueOrDefault(no) + 1; continue; }
                var y = FishingRules.Expect(site, 1, _ => 0);
                got.Add((site.Length, y.Depth, y.PerMinute));
            }
            string Q(System.Collections.Generic.IEnumerable<double> v) { var l = v.OrderBy(q => q).ToList(); return string.Join(" ", new[] { 0.0, 0.1, 0.25, 0.5, 0.75, 0.9, 1 }.Select(p => l[(int)((l.Count - 1) * p)].ToString("0.0"))); }
            Console.WriteLine($"    {seed}: {got.Count} length {Q(got.Select(g => g.L))} | depth {Q(got.Select(g => g.D))} | rate {Q(got.Select(g => g.M))} | {string.Join(", ", refused.Select(r => r.Value + " " + r.Key))}");
            var rates = got.Select(g => g.M).OrderBy(m => m).ToList();
            Assert.True(got.Count == 150 && got.Max(g => g.L) <= FishingRules.LongestJetty, $"seed {seed}: {got.Count} places, longest jetty {got.Max(g => g.L):0.0}");
            Assert.True(rates[75] is > 1.8 and < 3 && rates[135] > rates[15] * 1.4 && rates[^1] < 4.3, $"seed {seed}: median {rates[75]:0.0}, poor {rates[15]:0.0}, rich {rates[135]:0.0}");
        }
    }

    static void Budget()
    {
        var w = Setup(Coast(0.2, 8), far: true);
        for (int i = 0; i < 60; i++)
        {
            w.A.Buildings.Add(new Building { Def = FoodRules.Fisher, X = -5, Z = i * 8, Team = Team });
            Worker(w, -8, i * 8 + 1);
        }
        Run(w, 120);
        Assert.True(w.A.Boats.Count == 60 && w.A.Boats.All.Count(b => b.Task != FishingTask.Moored) > 30, "everybody is out");
        // CPU time of this process, not the wall clock (it can wait for a core beside a full test run).
        var cpu0 = Process.GetCurrentProcess().TotalProcessorTime;
        Run(w, 120);
        double ms = (Process.GetCurrentProcess().TotalProcessorTime - cpu0).TotalMilliseconds / 1200;
        Console.WriteLine($"    {ms:0.000} ms CPU a tick with 60 boats (all systems)");
        Assert.True(ms < 4, $"{ms:0.00} ms CPU a tick");
    }
}
